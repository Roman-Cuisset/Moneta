using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using Moneta.Core;
using SQLitePCL;

namespace Moneta.Infrastructure.Storage;

public sealed partial class MonetaFile
{
    public static HistoricalFlow ReadHistoricalFlow(DocumentReader path, FinancialDocument snapshot, Guid id,
        CancellationToken cancellationToken = default) => ReadHistorical(path, snapshot.Id, (connection, transaction) =>
    {
        var entry = FindTransaction(connection, id, new LedgerLookup(snapshot), transaction);
        if (entry is null || entry.IsDeleted)
            throw Error(DocumentError.InvalidData, L.Get("MonetaFile.ThisTransactionDoesNotExistInTheRegistered"));
        FinancialRules.ValidateTransaction(entry, snapshot);
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT l.transfer_id,l.role,v.is_deleted FROM TransferLegs l JOIN Transfers v ON v.transfer_id=l.transfer_id WHERE l.transaction_id=$id;";
        command.Parameters.AddWithValue("$id", id.ToString("D"));
        using var reader = command.ExecuteReader();
        if (!reader.Read()) return new HistoricalFlow(entry);
        var role = (LedgerTransferLeg)reader.GetInt32(1);
        if (!Enum.IsDefined(role) || ReadBoolean(reader, 2))
            throw Error(DocumentError.Corrupt, L.Get("MonetaFile.LinkToInvalidTransfer"));
        return new HistoricalFlow(entry, ReadGuid(reader.GetString(0)), role);
    }, cancellationToken);

    // The register already carries net balances including drafts. Read only the future
    // portion, ignoring stored versions replaced or deleted by a pending change.
    public static Dictionary<Guid, decimal> ReadFutureAmounts(DocumentReader path, FinancialDocument snapshot,
        DateOnly cutoff, IReadOnlySet<Guid> replaced, CancellationToken token = default) =>
        ReadHistorical(path, snapshot.Id, (connection, transaction) =>
        {
            var currencies = snapshot.Accounts.ToDictionary(a => a.Id, a => a.Currency);
            var totals = new Dictionary<Guid, decimal>();
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = """
                SELECT transaction_id,account_id,direction,amount_minor,native_code FROM Transactions
                WHERE is_deleted=0 AND date>$cutoff;
                """;
            command.Parameters.AddWithValue("$cutoff", cutoff.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                token.ThrowIfCancellationRequested();
                if (replaced.Contains(ReadGuid(reader.GetString(0)))) continue;
                var id = ReadGuid(reader.GetString(1));
                var direction = (TransactionDirection)reader.GetInt32(2);
                var minor = reader.GetInt64(3);
                if (!currencies.TryGetValue(id, out var currency) || currency.Code != reader.GetString(4) ||
                    !Enum.IsDefined(direction) || minor < 0)
                    throw Error(DocumentError.Corrupt, L.Get("MonetaFile.ARecordedEntryHasAnInvalidCurrencyAmount"));
                totals[id] = checked(totals.GetValueOrDefault(id) +
                    ExactMoney.FromMinorUnits(direction == TransactionDirection.Credit ? minor : -minor, currency));
            }
            return totals;
        }, token);

    public static HistoricalBalance ReadHistoricalBalance(DocumentReader path, FinancialDocument snapshot, Guid accountId, DateOnly cutoff,
        CancellationToken cancellationToken = default)
    {
        if (cutoff == default) throw new ArgumentException(L.Get("MonetaFile.ChooseAValidOrderDate"), nameof(cutoff));
        var account = snapshot.Accounts.SingleOrDefault(item => item.Id == accountId)
            ?? throw Error(DocumentError.InvalidData, L.Get("MonetaFile.ThisAccountDoesNotExistInTheRegistered"));
        return ReadHistorical(path, snapshot.Id, (connection, transaction) =>
            ReadHistoricalBalance(connection, transaction, snapshot.Id, account, cutoff, cancellationToken), cancellationToken);
    }

    private static HistoricalBalance ReadHistoricalBalance(SqliteConnection connection, SqliteTransaction transaction,
        Guid documentId, Account account, DateOnly cutoff, CancellationToken cancellationToken)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.Parameters.AddWithValue("$account", account.Id.ToString("D"));
        command.CommandText = "SELECT a.opening_minor,a.native_code,c.decimal_places FROM Accounts a JOIN Currencies c ON c.code=a.native_code WHERE a.account_id=$account;";
        long opening;
        using (var header = command.ExecuteReader())
        {
            if (!header.Read() || header.GetString(1) != account.Currency.Code || header.GetInt32(2) != account.Currency.DecimalPlaces)
                throw Error(DocumentError.InvalidData, L.Get("MonetaFile.TheRegisteredAccountHasChangedReopenTheFile"));
            opening = header.GetInt64(0);
        }

        using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        HashValue(digest, "Moneta-historical-balance-v1");
        HashValue(digest, documentId.ToString("D"));
        HashValue(digest, account.Id.ToString("D"));
        HashValue(digest, account.Currency.Code);
        HashValue(digest, account.Currency.DecimalPlaces.ToString(CultureInfo.InvariantCulture));
        HashValue(digest, opening.ToString(CultureInfo.InvariantCulture));
        var date = cutoff.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        HashValue(digest, date);
        command.Parameters.AddWithValue("$cutoff", date);
        command.CommandText = """
            SELECT transaction_id,revision,date,direction,amount_minor,native_code FROM Transactions
            WHERE account_id=$account AND is_deleted=0 AND date<=$cutoff
            ORDER BY date,transaction_id;
            """;
        using var reader = command.ExecuteReader();
        BigInteger total = opening;
        long count = 0;
        while (reader.Read())
        {
            cancellationToken.ThrowIfCancellationRequested();
            var direction = (TransactionDirection)reader.GetInt32(3);
            var amount = reader.GetInt64(4);
            if (!Enum.IsDefined(direction) || amount < 0 || reader.GetString(5) != account.Currency.Code)
                throw Error(DocumentError.Corrupt, L.Get("MonetaFile.ARecordedEntryHasAnInvalidCurrencyAmount"));
            var signed = direction == TransactionDirection.Debit ? -amount : amount;
            total += signed;
            count++;
            HashValue(digest, reader.GetString(0));
            HashValue(digest, reader.GetInt64(1).ToString(CultureInfo.InvariantCulture));
            HashValue(digest, reader.GetString(2));
            HashValue(digest, signed.ToString(CultureInfo.InvariantCulture));
        }
        var amountAtDate = ExactMoney.FromMinorUnits(total, account.Currency);
        return new HistoricalBalance(account.Id, cutoff, account.Currency, amountAtDate, count, Convert.ToHexString(digest.GetHashAndReset()));
    }

    private static T ReadHistorical<T>(DocumentReader path, Guid documentId, Func<SqliteConnection, SqliteTransaction, T> read,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var lease = OpenSearchConnection(path, cancellationToken);
        var connection = lease.Connection;
        raw.sqlite3_progress_handler(connection.Handle!, 1000, _ => cancellationToken.IsCancellationRequested ? 1 : 0, null);
        try
        {
            using var transaction = connection.BeginTransaction(deferred: true);
            using var check = connection.CreateCommand();
            check.Transaction = transaction;
            check.CommandText = "SELECT document_id FROM Document WHERE singleton=1 AND format='Moneta' AND schema_version=$version;";
            check.Parameters.AddWithValue("$version", CurrentSchemaVersion);
            if (check.ExecuteScalar() is not string id || id != documentId.ToString("D"))
                throw Error(DocumentError.InvalidData, L.Get("MonetaFile.TheSavedDocumentNoLongerCorrespondsToThe"));
            var result = read(connection, transaction);
            cancellationToken.ThrowIfCancellationRequested();
            transaction.Commit();
            return result;
        }
        catch (SqliteException) when (cancellationToken.IsCancellationRequested) { throw new OperationCanceledException(cancellationToken); }
        catch (SqliteException error) { throw Translate(error); }
        finally
        {
            raw.sqlite3_progress_handler(connection.Handle!, 0, null, null);
            ClearSearchFunctions(connection);
        }
    }
}
