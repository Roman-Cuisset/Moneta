using System.Buffers;
using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using Moneta.Core;

namespace Moneta.Infrastructure.Storage;

public sealed partial class MonetaFile
{
    private const string LegacyTransactionColumns = "transaction_id,account_id,date,label,amount_minor,native_code,direction,status,notes,payee_id,category_id,subcategory_id,payment_method_id,is_deleted,created_utc,modified_utc,revision";
    private const string TransactionColumns = LegacyTransactionColumns + ",marked_on,reconciliation_id";
    private const string TransactionColumns13 = TransactionColumns + ",extra_values";

    private sealed class LedgerLookup(FinancialDocument metadata)
    {
        public readonly bool HasExtraFields = metadata.SchemaVersion >= 13;
        public readonly FinancialRules.TransactionCatalog Catalog = new(metadata);
        public Dictionary<Guid, Account> Accounts => Catalog.Accounts;
        public Dictionary<Guid, LedgerCategory> Categories => Catalog.Categories;
        public Dictionary<Guid, LedgerPayee> Payees => Catalog.Payees;
        public Dictionary<Guid, PaymentMethod> Methods => Catalog.Methods;
        public readonly Dictionary<string, Account> AccountsByText = metadata.Accounts.ToDictionary(value => value.Id.ToString("D"), StringComparer.Ordinal);
        public readonly Dictionary<string, LedgerCategory> CategoriesByText = metadata.Categories.ToDictionary(value => value.Id.ToString("D"), StringComparer.Ordinal);
        public readonly Dictionary<string, LedgerPayee> PayeesByText = metadata.Payees.ToDictionary(value => value.Id.ToString("D"), StringComparer.Ordinal);
        public readonly Dictionary<string, PaymentMethod> MethodsByText = metadata.PaymentMethods.ToDictionary(value => value.Id.ToString("D"), StringComparer.Ordinal);
    }

    private sealed class BufferedHashWriter : IDisposable
    {
        private readonly IncrementalHash _digest;
        private readonly byte[] _buffer;
        private int _pos;

        public BufferedHashWriter(IncrementalHash digest)
        {
            _digest = digest;
            _buffer = ArrayPool<byte>.Shared.Rent(65536);
        }

        public void Flush()
        {
            if (_pos > 0)
            {
                _digest.AppendData(_buffer, 0, _pos);
                _pos = 0;
            }
        }

        public void AppendValue(string? value)
        {
            if (value is null)
            {
                if (_pos + 4 > _buffer.Length) Flush();
                BinaryPrimitives.WriteInt32LittleEndian(_buffer.AsSpan(_pos, 4), -1);
                _pos += 4;
                return;
            }
            var size = Encoding.UTF8.GetByteCount(value);
            var total = 4 + size;
            if (total <= _buffer.Length)
            {
                if (_pos + total > _buffer.Length) Flush();
                BinaryPrimitives.WriteInt32LittleEndian(_buffer.AsSpan(_pos, 4), size);
                var written = Encoding.UTF8.GetBytes(value.AsSpan(), _buffer.AsSpan(_pos + 4, size));
                _pos += 4 + written;
                return;
            }
            Flush();
            var rented = ArrayPool<byte>.Shared.Rent(total);
            try
            {
                BinaryPrimitives.WriteInt32LittleEndian(rented.AsSpan(0, 4), size);
                var written = Encoding.UTF8.GetBytes(value.AsSpan(), rented.AsSpan(4, size));
                _digest.AppendData(rented, 0, 4 + written);
            }
            finally { ArrayPool<byte>.Shared.Return(rented); }
        }

        public void AppendInt64(long value)
        {
            if (_pos + 32 > _buffer.Length) Flush();
            if (!value.TryFormat(_buffer.AsSpan(_pos + 4, 28), out var written, default, CultureInfo.InvariantCulture))
                throw new InvalidOperationException();
            BinaryPrimitives.WriteInt32LittleEndian(_buffer.AsSpan(_pos, 4), written);
            _pos += 4 + written;
        }

        public void Dispose()
        {
            Flush();
            ArrayPool<byte>.Shared.Return(_buffer);
        }
    }

    private static FinancialDocument ReadCatalog(SqliteConnection connection, FinancialDocument metadata, SqliteTransaction transaction)
    {
        var categories = new List<LedgerCategory>();
        var payees = new List<LedgerPayee>();
        var methods = new List<PaymentMethod>();
        foreach (var table in new[] { "Categories", "Payees", "PaymentMethods" })
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            var idColumn = table == "Categories" ? "category_id" : table == "Payees" ? "payee_id" : "payment_method_id";
            command.CommandText = $"SELECT {idColumn},name,name_key,ordinal," + (table == "Categories" ? "parent_id" : "NULL") + $" FROM {table} ORDER BY ordinal;";
            using var reader = command.ExecuteReader();
            var ordinal = 0;
            while (reader.Read())
            {
                var id = ReadGuid(reader.GetString(0));
                var name = reader.GetString(1);
                if (reader.GetString(2) != FinancialRules.NameKey(name) || reader.GetInt64(3) != ordinal++)
                    throw Error(DocumentError.Corrupt, L.Get("MonetaFile.StandardizedKeyOrInvalidCatalogOrder"));
                if (table == "Categories") categories.Add(new(id, name, reader.IsDBNull(4) ? null : ReadGuid(reader.GetString(4))));
                else if (table == "Payees") payees.Add(new(id, name));
                else methods.Add(new(id, name));
            }
        }
        return metadata with { Categories = categories.AsReadOnly(), Payees = payees.AsReadOnly(), PaymentMethods = methods.AsReadOnly() };
    }

    private static void WriteCatalog(SqliteConnection connection, FinancialDocument metadata, SqliteTransaction transaction, FinancialDocument? baseline = null)
    {
        var writeCategories = baseline is null || !metadata.Categories.SequenceEqual(baseline.Categories);
        var writePayees = baseline is null || !metadata.Payees.SequenceEqual(baseline.Payees);
        var writeMethods = baseline is null || !metadata.PaymentMethods.SequenceEqual(baseline.PaymentMethods);
        if (!writeCategories && !writePayees && !writeMethods) return;
        // Names and ordinals can be reordered without transient unique-key collisions.
        if (writeCategories)
        {
            ShiftCatalogTable(connection, transaction, "Categories", "category_id", metadata.Categories.Count);
            foreach (var item in metadata.Categories.Select((value, index) => (value, index)).OrderBy(item => item.value.ParentId.HasValue))
                WriteReference(connection, transaction, "Categories", "category_id", item.value.Id, item.value.Name, item.index, item.value.ParentId);
        }
        if (writePayees)
        {
            ShiftCatalogTable(connection, transaction, "Payees", "payee_id", metadata.Payees.Count);
            for (var index = 0; index < metadata.Payees.Count; index++)
                WriteReference(connection, transaction, "Payees", "payee_id", metadata.Payees[index].Id, metadata.Payees[index].Name, index);
        }
        if (writeMethods)
        {
            ShiftCatalogTable(connection, transaction, "PaymentMethods", "payment_method_id", metadata.PaymentMethods.Count);
            for (var index = 0; index < metadata.PaymentMethods.Count; index++)
                WriteReference(connection, transaction, "PaymentMethods", "payment_method_id", metadata.PaymentMethods[index].Id, metadata.PaymentMethods[index].Name, index);
        }
    }

    private static void ShiftCatalogTable(SqliteConnection connection, SqliteTransaction transaction, string table, string idColumn, int count)
    {
        using var shift = connection.CreateCommand();
        shift.Transaction = transaction;
        shift.CommandText = $"UPDATE {table} SET ordinal=ordinal+$count+(SELECT COUNT(*) FROM {table}),name_key='~temporary:'||{idColumn};";
        shift.Parameters.AddWithValue("$count", count);
        shift.ExecuteNonQuery();
    }

    private static void WriteReference(SqliteConnection connection, SqliteTransaction transaction, string table, string idColumn, Guid id, string name, int ordinal, Guid? parent = null)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"INSERT INTO {table}({idColumn},name,name_key,ordinal" + (table == "Categories" ? ",parent_id" : "") + ") VALUES($id,$name,$key,$ordinal" +
            (table == "Categories" ? ",$parent" : "") + $") ON CONFLICT({idColumn}) DO UPDATE SET name=excluded.name,name_key=excluded.name_key,ordinal=excluded.ordinal" +
            (table == "Categories" ? ",parent_id=excluded.parent_id;" : ";");
        command.Parameters.AddWithValue("$id", id.ToString("D"));
        command.Parameters.AddWithValue("$name", name);
        command.Parameters.AddWithValue("$key", FinancialRules.NameKey(name));
        command.Parameters.AddWithValue("$ordinal", ordinal);
        if (table == "Categories") command.Parameters.AddWithValue("$parent", (object?)parent?.ToString("D") ?? DBNull.Value);
        command.ExecuteNonQuery();
    }

    private static FinancialDocument ReadLedgerMetadata(SqliteConnection connection, FinancialDocument metadata, SqliteTransaction transaction)
    {
        try
        {
            var lookup = new LedgerLookup(metadata);
            var balances = metadata.Accounts.ToDictionary(value => value.Id, value => value.OpeningBalance);
            var pointed = metadata.Accounts.ToDictionary(value => value.Id, value => value.OpeningBalance);
            using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            using (var hasher = new BufferedHashWriter(digest))
            {
                hasher.AppendValue(metadata.SchemaVersion >= 4 ? "Moneta-normalized-ledger-v4" : "Moneta-normalized-ledger-v3");
                foreach (var value in metadata.Categories.OrderBy(value => value.Id.ToString("D"), StringComparer.Ordinal))
                {
                    hasher.AppendValue("category"); hasher.AppendValue(value.Id.ToString("D")); hasher.AppendValue(value.Name);
                    hasher.AppendValue(FinancialRules.NameKey(value.Name)); hasher.AppendValue(value.ParentId?.ToString("D"));
                }
                foreach (var value in metadata.Payees.OrderBy(value => value.Id.ToString("D"), StringComparer.Ordinal))
                {
                    hasher.AppendValue("payee"); hasher.AppendValue(value.Id.ToString("D")); hasher.AppendValue(value.Name); hasher.AppendValue(FinancialRules.NameKey(value.Name));
                }
                foreach (var value in metadata.PaymentMethods.OrderBy(value => value.Id.ToString("D"), StringComparer.Ordinal))
                {
                    hasher.AppendValue("method"); hasher.AppendValue(value.Id.ToString("D")); hasher.AppendValue(value.Name); hasher.AppendValue(FinancialRules.NameKey(value.Name));
                }
                long count = 0;
                using var command = connection.CreateCommand();
                command.Transaction = transaction;
                var hasV4 = metadata.SchemaVersion >= 4;
                var hasExtra = metadata.SchemaVersion >= 13;
                var columns = hasExtra ? TransactionColumns13 : hasV4 ? TransactionColumns : LegacyTransactionColumns;
                command.CommandText = $"SELECT {columns} FROM Transactions ORDER BY transaction_id COLLATE BINARY;";
                using var reader = command.ExecuteReader();
                var extraDefinitions = lookup.Catalog.Extra;
                while (reader.Read())
                {
                    var txIdText = reader.GetString(0);
                    _ = ReadGuid(txIdText);
                    var accountIdText = reader.GetString(1);
                    if (!lookup.AccountsByText.TryGetValue(accountIdText, out var account))
                    {
                        _ = ReadGuid(accountIdText);
                        throw new ArgumentException(L.Get("FinancialRules.TheAccountOfTheTransactionIsMissingFrom"));
                    }
                    var currencyText = reader.GetString(5);
                    if (currencyText != account.Currency.Code)
                        throw Error(DocumentError.Corrupt, L.Get("MonetaFile.IncoherentTransactionNativeCurrency"));
                    var dateText = reader.GetString(2);
                    _ = ReadDate(dateText);
                    var label = reader.GetString(3);
                    if (string.IsNullOrWhiteSpace(label) || label.Length > 240)
                        throw new ArgumentException(L.Format("FinancialRules.TheNameOf0IsMandatoryAndLimited", L.Get("FinancialRules.Field.Label"), 240));
                    var amountMinor = reader.GetInt64(4);
                    if (amountMinor < 0)
                        throw new ArgumentOutOfRangeException("value", L.Get("FinancialRules.TheAmountMustBePositiveOrZero"));
                    var amount = ExactMoney.FromMinorUnits(amountMinor, account.Currency);
                    var directionLong = reader.GetInt64(6);
                    var direction = (TransactionDirection)checked((int)directionLong);
                    var statusLong = reader.GetInt64(7);
                    var status = (ReconciliationStatus)checked((int)statusLong);
                    if (!Enum.IsDefined(direction) || !Enum.IsDefined(status))
                        throw new ArgumentException(L.Get("FinancialRules.DateMeaningOrConditionOfTransactionInvalid"));
                    var notes = reader.GetString(8);
                    if (notes.Length > 2000)
                        throw new ArgumentException(L.Get("FinancialRules.NotesAreLimitedTo2000Characters"));

                    string? payeeText = null;
                    if (!reader.IsDBNull(9))
                    {
                        payeeText = reader.GetString(9);
                        if (!lookup.PayeesByText.TryGetValue(payeeText, out var payee))
                        {
                            _ = ReadGuid(payeeText);
                            throw new ArgumentException(L.Get("FinancialRules.PayeePartyMissingFromTheCatalogue"));
                        }
                        if (string.IsNullOrWhiteSpace(payee.Name) || payee.Name.Length > 120)
                            throw new ArgumentException(L.Format("FinancialRules.TheNameOf0IsMandatoryAndLimited", L.Get("FinancialRules.Field.Payee"), 120));
                    }

                    string? categoryText = null;
                    LedgerCategory? rootCategory = null;
                    if (!reader.IsDBNull(10))
                    {
                        categoryText = reader.GetString(10);
                        if (!lookup.CategoriesByText.TryGetValue(categoryText, out rootCategory) || rootCategory.ParentId is not null)
                        {
                            if (rootCategory is null) _ = ReadGuid(categoryText);
                            throw new ArgumentException(L.Get("FinancialRules.RootCategoryAbsentFromTheCatalogue"));
                        }
                        if (string.IsNullOrWhiteSpace(rootCategory.Name) || rootCategory.Name.Length > 120)
                            throw new ArgumentException(L.Format("FinancialRules.TheNameOf0IsMandatoryAndLimited", L.Get("FinancialRules.Field.Category"), 120));
                    }

                    string? subcategoryText = null;
                    if (!reader.IsDBNull(11))
                    {
                        subcategoryText = reader.GetString(11);
                        if (!lookup.CategoriesByText.TryGetValue(subcategoryText, out var leaf) || leaf.ParentId is null || leaf.ParentId != rootCategory?.Id)
                        {
                            if (leaf is null) _ = ReadGuid(subcategoryText);
                            throw new ArgumentException(L.Get("FinancialRules.SubcategoryIncompatibleWithTheChosenCategory"));
                        }
                        if (string.IsNullOrWhiteSpace(leaf.Name) || leaf.Name.Length > 120)
                            throw new ArgumentException(L.Format("FinancialRules.TheNameOf0IsMandatoryAndLimited", L.Get("FinancialRules.Field.Subcategory"), 120));
                    }

                    string? methodText = null;
                    if (!reader.IsDBNull(12))
                    {
                        methodText = reader.GetString(12);
                        if (!lookup.MethodsByText.TryGetValue(methodText, out var method))
                        {
                            _ = ReadGuid(methodText);
                            throw new ArgumentException(L.Get("FinancialRules.PaymentMethodMissingFromTheCatalogue"));
                        }
                        if (string.IsNullOrWhiteSpace(method.Name) || method.Name.Length > 80)
                            throw new ArgumentException(L.Format("FinancialRules.TheNameOf0IsMandatoryAndLimited", L.Get("FinancialRules.Field.PaymentMethod"), 80));
                    }

                    var isDeletedLong = reader.GetInt64(13);
                    var isDeleted = isDeletedLong switch
                    {
                        0 => false,
                        1 => true,
                        _ => throw Error(DocumentError.Corrupt, L.Get("MonetaFile.InvalidBoolean"))
                    };
                    var createdText = reader.GetString(14);
                    var createdUtc = ReadTimestamp(createdText);
                    var modifiedText = reader.GetString(15);
                    var modifiedUtc = string.Equals(modifiedText, createdText, StringComparison.Ordinal) ? createdUtc : ReadTimestamp(modifiedText);
                    var revision = reader.GetInt64(16);
                    if (modifiedUtc < createdUtc || revision < 1)
                        throw new ArgumentException(L.Get("FinancialRules.InvalidUtcDatesOrRevisionOfTransaction"));

                    string? markedOnText = null;
                    string? reconciliationIdText = null;
                    if (hasV4)
                    {
                        if (!reader.IsDBNull(17))
                        {
                            markedOnText = reader.GetString(17);
                            _ = ReadDate(markedOnText);
                            if (status == ReconciliationStatus.Unmarked)
                                throw new ArgumentException(L.Get("FinancialRules.IncoherentDateOrReconciliationReference"));
                        }
                        if (!reader.IsDBNull(18))
                        {
                            reconciliationIdText = reader.GetString(18);
                            _ = ReadGuid(reconciliationIdText);
                            if (status != ReconciliationStatus.Reconciled || isDeleted)
                                throw new ArgumentException(L.Get("FinancialRules.IncoherentDateOrReconciliationReference"));
                        }
                    }

                    string? extra = hasExtra && !reader.IsDBNull(19) ? reader.GetString(19) : null;
                    if (extra is not null)
                        ExtraFields.ValidateValues(extra, extraDefinitions);

                    hasher.AppendValue("transaction");
                    hasher.AppendValue(txIdText);
                    hasher.AppendValue(accountIdText);
                    hasher.AppendValue(dateText);
                    hasher.AppendValue(label);
                    hasher.AppendInt64(amountMinor);
                    hasher.AppendValue(currencyText);
                    hasher.AppendInt64(directionLong);
                    hasher.AppendInt64(statusLong);
                    hasher.AppendValue(notes);
                    hasher.AppendValue(payeeText);
                    hasher.AppendValue(categoryText);
                    hasher.AppendValue(subcategoryText);
                    hasher.AppendValue(methodText);
                    hasher.AppendInt64(isDeletedLong);
                    hasher.AppendValue(createdText);
                    hasher.AppendValue(modifiedText);
                    hasher.AppendInt64(revision);
                    if (hasV4)
                    {
                        hasher.AppendValue(markedOnText);
                        hasher.AppendValue(reconciliationIdText);
                    }
                    if (extra is not null)
                    {
                        hasher.AppendValue("extra-values");
                        hasher.AppendValue(extra);
                    }

                    if (!isDeleted)
                    {
                        var signed = direction == TransactionDirection.Debit ? -amount : amount;
                        balances[account.Id] = checked(balances[account.Id] + signed);
                        if (status != ReconciliationStatus.Unmarked) pointed[account.Id] = checked(pointed[account.Id] + signed);
                    }
                    count = checked(count + 1);
                }
                reader.Close();
                hasher.Flush();
                var historyCounts = metadata.SchemaVersion >= 4 ? ValidateAndHashReconciliations(connection, metadata, lookup, digest, transaction) : (Sessions: 0L, Events: 0L);
                var transferCount = metadata.SchemaVersion >= 5 ? ValidateAndHashTransfers(connection, metadata, lookup, digest, transaction) : 0L;
                return metadata with
                {
                    LedgerDigest = Convert.ToHexString(digest.GetHashAndReset()), OperationCount = count,
                    AccountBalances = new System.Collections.ObjectModel.ReadOnlyDictionary<Guid, decimal>(balances),
                    AccountPointedBalances = metadata.SchemaVersion >= 4 ? new System.Collections.ObjectModel.ReadOnlyDictionary<Guid, decimal>(pointed) : null,
                    ReconciliationCount = historyCounts.Sessions, ReconciliationEventCount = historyCounts.Events,
                    TransferCount = transferCount
                };
            }
        }
        catch (Exception exception) when (exception is ArgumentException or OverflowException or KeyNotFoundException)
        {
            throw new DocumentException(DocumentError.Corrupt, L.Get("MonetaFile.ARegisteredTransactionViolatesFinancialInvariants"), exception);
        }
    }

    private static void HashValue(IncrementalHash digest, string? value)
    {
        if (value is null)
        {
            Span<byte> nullLength = stackalloc byte[4];
            BinaryPrimitives.WriteInt32LittleEndian(nullLength, -1);
            digest.AppendData(nullLength);
            return;
        }
        var size = Encoding.UTF8.GetByteCount(value);
        var total = 4 + size;
        byte[]? rented = null;
        Span<byte> bytes = total <= 516 ? stackalloc byte[total] : (rented = ArrayPool<byte>.Shared.Rent(total));
        try
        {
            BinaryPrimitives.WriteInt32LittleEndian(bytes, size);
            var written = Encoding.UTF8.GetBytes(value.AsSpan(), bytes[4..]);
            digest.AppendData(bytes[..(4 + written)]);
        }
        finally { if (rented is not null) ArrayPool<byte>.Shared.Return(rented); }
    }

    private static void HashInt64(IncrementalHash digest, long value)
    {
        Span<byte> buffer = stackalloc byte[32];
        if (!value.TryFormat(buffer[4..], out var written, default, CultureInfo.InvariantCulture))
            throw new InvalidOperationException();
        BinaryPrimitives.WriteInt32LittleEndian(buffer, written);
        digest.AppendData(buffer[..(4 + written)]);
    }

    private static void HashColumn(IncrementalHash digest, SqliteDataReader reader, int index)
    {
        if (reader.IsDBNull(index)) { HashValue(digest, null); return; }
        var fieldType = reader.GetFieldType(index);
        if (fieldType == typeof(string)) HashValue(digest, reader.GetString(index));
        else if (fieldType == typeof(long)) HashInt64(digest, reader.GetInt64(index));
        else HashValue(digest, Convert.ToString(reader.GetValue(index), CultureInfo.InvariantCulture));
    }

    private static Transaction ReadTransaction(SqliteDataReader reader, LedgerLookup lookup, bool hasExtraValues = false)
    {
        var account = lookup.Accounts[ReadGuid(reader.GetString(1))];
        if (reader.GetString(5) != account.Currency.Code) throw Error(DocumentError.Corrupt, L.Get("MonetaFile.IncoherentTransactionNativeCurrency"));
        var date = ReadDate(reader.GetString(2));
        Guid? OptionalId(int index) => reader.IsDBNull(index) ? null : ReadGuid(reader.GetString(index));
        var payee = OptionalId(9); var category = OptionalId(10); var subcategory = OptionalId(11); var method = OptionalId(12);
        return new Transaction(ReadGuid(reader.GetString(0)), account.Id, date, reader.GetString(3),
            new Payee(payee.HasValue ? lookup.Payees[payee.Value].Name : ""),
            new Category(category.HasValue ? lookup.Categories[category.Value].Name : "") { Subcategory = subcategory.HasValue ? lookup.Categories[subcategory.Value].Name : null },
            ExactMoney.FromMinorUnits(reader.GetInt64(4), account.Currency), account.Currency,
            (TransactionDirection)checked((int)reader.GetInt64(6)), (ReconciliationStatus)checked((int)reader.GetInt64(7)), reader.GetString(8))
        {
            PayeeId = payee, CategoryId = category, SubcategoryId = subcategory, PaymentMethodId = method,
            PaymentMode = method.HasValue ? lookup.Methods[method.Value].Name : null,
            IsDeleted = ReadBoolean(reader, 13), CreatedUtc = ReadTimestamp(reader.GetString(14)),
            ModifiedUtc = ReadTimestamp(reader.GetString(15)), Revision = reader.GetInt64(16),
            MarkedOn = reader.FieldCount > 17 && !reader.IsDBNull(17) ? ReadDate(reader.GetString(17)) : null,
            ReconciliationId = reader.FieldCount > 18 ? OptionalId(18) : null,
            ExtraValues = hasExtraValues && !reader.IsDBNull(19) ? reader.GetString(19) : null
        };
    }

    public Transaction? GetTransaction(Guid id, bool includeDeleted = false)
    {
        ObjectDisposedException.ThrowIf(closed, this);
        try
        {
            using var transaction = Connection.BeginTransaction(deferred: true);
            var value = FindTransaction(Connection, id, ledgerLookup, transaction);
            if (value is not null) FinancialRules.ValidateTransaction(value, Snapshot, ledgerLookup.Catalog);
            transaction.Commit();
            return value is { IsDeleted: true } && !includeDeleted ? null : value;
        }
        catch (Exception exception) when (exception is not DocumentException) { throw Translate(exception); }
    }

    private static Transaction? FindTransaction(SqliteConnection connection, Guid id, LedgerLookup lookup, SqliteTransaction transaction)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"SELECT {(lookup.HasExtraFields ? TransactionColumns13 : TransactionColumns)} FROM Transactions WHERE transaction_id=$id;";
        command.Parameters.AddWithValue("$id", id.ToString("D"));
        using var reader = command.ExecuteReader();
        return reader.Read() ? ReadTransaction(reader, lookup, lookup.HasExtraFields) : null;
    }

    private static Dictionary<Guid, Transaction> FindTransactionsByIds(SqliteConnection connection, IReadOnlyList<Guid> ids, LedgerLookup lookup, SqliteTransaction transaction)
    {
        var result = new Dictionary<Guid, Transaction>(ids.Count);
        if (ids.Count == 0) return result;
        var columns = lookup.HasExtraFields ? TransactionColumns13 : TransactionColumns;
        foreach (var chunk in ids.Chunk(128))
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            var names = new string[chunk.Length];
            for (var i = 0; i < chunk.Length; i++)
            {
                var paramName = "$id" + i.ToString(CultureInfo.InvariantCulture);
                names[i] = paramName;
                command.Parameters.AddWithValue(paramName, chunk[i].ToString("D"));
            }
            command.CommandText = $"SELECT {columns} FROM Transactions WHERE transaction_id IN ({string.Join(',', names)});";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                var value = ReadTransaction(reader, lookup, lookup.HasExtraFields);
                result[value.Id] = value;
            }
        }
        return result;
    }

    private static void ApplyChanges(SqliteConnection connection, FinancialDocument metadata, IReadOnlyCollection<TransactionChange> changes, SqliteTransaction transaction, bool creating, FinancialDocument? baseline = null)
    {
        try
        {
            var lookup = new LedgerLookup(baseline ?? metadata);
            var accounts = metadata.Accounts.ToDictionary(x => x.Id);
            var ids = new HashSet<Guid>();
            foreach (var change in changes)
            {
                if (change is null || change.Value is null || !ids.Add(change.Value.Id) || change.ExpectedRevision < 0 || (creating && change.ExpectedRevision != 0))
                    throw new ArgumentException(L.Get("MonetaFile.SetOfInvalidOrDuplicatedRevisions"));
            }
            if (changes.Count == 0) return;
            FinancialRules.ValidateTransactions(changes.Select(change => change.Value), metadata);
            using (var conflict = connection.CreateCommand())
            {
                conflict.Transaction = transaction;
                foreach (var chunk in changes.Where(change => change.ExpectedRevision == 0).Select(change => change.Value.Id).Chunk(256))
                {
                    conflict.Parameters.Clear();
                    var names = chunk.Select((id, index) => conflict.Parameters.AddWithValue(
                        "$id" + index.ToString(CultureInfo.InvariantCulture), id.ToString("D")).ParameterName);
                    conflict.CommandText = $"SELECT 1 FROM Transactions WHERE transaction_id IN ({string.Join(',', names)}) LIMIT 1;";
                    if (conflict.ExecuteScalar() is not null) throw new ArgumentException(L.Get("MonetaFile.InsertAlreadyPresentOrDeleted"));
                }
            }
            using var write = PrepareTransactionWrite(connection, transaction);
            foreach (var change in changes)
            {
                var value = change.Value;
                if (value.Revision != checked(change.ExpectedRevision + 1)) throw new ArgumentException(L.Get("MonetaFile.NextRevisionRequired"));
                if (change.ExpectedRevision == 0)
                {
                    if (value.IsDeleted) throw new ArgumentException(L.Get("MonetaFile.InsertAlreadyPresentOrDeleted"));
                }
                else
                {
                    var previous = FindTransaction(connection, value.Id, lookup, transaction);
                    if (previous is null || previous.IsDeleted || previous.Revision != change.ExpectedRevision ||
                        previous.AccountId != value.AccountId || previous.Currency.Code != value.Currency.Code ||
                        previous.CreatedUtc != value.CreatedUtc || value.ModifiedUtc < previous.ModifiedUtc)
                        throw new ArgumentException(L.Get("MonetaFile.ObsoleteRevisionDeletedTransactionOrModifiedFinancialIdentity"));
                }
                if (accounts[value.AccountId].IsArchived) throw new ArgumentException(L.Get("MonetaFile.AnArchivedAccountCannotReceiveATransactionChange"));
                WriteTransaction(write, value);
            }
        }
        catch (Exception exception) when (exception is ArgumentException or OverflowException)
        {
            throw new DocumentException(DocumentError.InvalidData, L.Get("MonetaFile.InvalidTransactionModification") + exception.Message, exception);
        }
    }

    private static SqliteCommand PrepareTransactionWrite(SqliteConnection connection, SqliteTransaction transaction)
    {
        var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "INSERT INTO Transactions(" + TransactionColumns13 + ") VALUES($id,$account,$date,$label,$minor,$currency,$direction,$status,$notes,$payee,$category,$subcategory,$method,$deleted,$created,$modified,$revision,$marked,$reconciliation,$extra) ON CONFLICT(transaction_id) DO UPDATE SET date=excluded.date,label=excluded.label,amount_minor=excluded.amount_minor,direction=excluded.direction,status=excluded.status,notes=excluded.notes,payee_id=excluded.payee_id,category_id=excluded.category_id,subcategory_id=excluded.subcategory_id,payment_method_id=excluded.payment_method_id,is_deleted=excluded.is_deleted,modified_utc=excluded.modified_utc,revision=excluded.revision,marked_on=excluded.marked_on,reconciliation_id=excluded.reconciliation_id,extra_values=excluded.extra_values;";
        foreach (var name in new[] { "$id", "$account", "$date", "$label", "$currency", "$notes", "$payee", "$category",
            "$subcategory", "$method", "$created", "$modified", "$marked", "$reconciliation", "$extra" })
            command.Parameters.Add(name, SqliteType.Text);
        foreach (var name in new[] { "$minor", "$direction", "$status", "$deleted", "$revision" })
            command.Parameters.Add(name, SqliteType.Integer);
        return command;
    }

    private static void WriteTransaction(SqliteCommand command, Transaction value)
    {
        command.Parameters["$id"].Value = value.Id.ToString("D"); command.Parameters["$account"].Value = value.AccountId.ToString("D");
        command.Parameters["$date"].Value = value.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture); command.Parameters["$label"].Value = value.Label;
        command.Parameters["$minor"].Value = ExactMoney.ToMinorUnits(value.Amount, value.Currency); command.Parameters["$currency"].Value = value.Currency.Code;
        command.Parameters["$direction"].Value = (int)value.Direction; command.Parameters["$status"].Value = (int)value.Status; command.Parameters["$notes"].Value = value.Details;
        command.Parameters["$payee"].Value = (object?)value.PayeeId?.ToString("D") ?? DBNull.Value; command.Parameters["$category"].Value = (object?)value.CategoryId?.ToString("D") ?? DBNull.Value;
        command.Parameters["$subcategory"].Value = (object?)value.SubcategoryId?.ToString("D") ?? DBNull.Value; command.Parameters["$method"].Value = (object?)value.PaymentMethodId?.ToString("D") ?? DBNull.Value;
        command.Parameters["$deleted"].Value = value.IsDeleted ? 1 : 0; command.Parameters["$created"].Value = value.CreatedUtc.ToString("O", CultureInfo.InvariantCulture);
        command.Parameters["$modified"].Value = value.ModifiedUtc.ToString("O", CultureInfo.InvariantCulture); command.Parameters["$revision"].Value = value.Revision;
        command.Parameters["$marked"].Value = (object?)value.MarkedOn?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? DBNull.Value;
        command.Parameters["$reconciliation"].Value = (object?)value.ReconciliationId?.ToString("D") ?? DBNull.Value;
        command.Parameters["$extra"].Value = (object?)value.ExtraValues ?? DBNull.Value;
        command.ExecuteNonQuery();
    }
}
