using System.Text.Json;
using Microsoft.Data.Sqlite;
using Moneta.Core;

namespace Moneta.Infrastructure.Storage;

public sealed partial class MonetaFile
{
    internal static void UpgradeV5(SqliteConnection connection)
    {
        var original = ReadValidated(connection, true);
        if (original.SchemaVersion != 5) throw Error(DocumentError.UnsupportedVersion, L.Get("MonetaFile.TheSourceDocumentMustBeInVersion5"));
        using var transaction = connection.BeginTransaction();
        Execute(connection, """
            ALTER TABLE Accounts ADD COLUMN bank_name TEXT;
            ALTER TABLE Accounts ADD COLUMN bank_reference TEXT;
            ALTER TABLE Accounts ADD COLUMN holder TEXT;
            UPDATE Document SET schema_version=6,min_reader=6,min_writer=6;
            PRAGMA user_version=6;
            """, transaction);
        InsertHistory(connection, transaction, 6, 5, "v5-to-v6-account-properties", "account-descriptions-v6");
        var migrated = ReadWithinTransaction(connection, true, transaction);
        VerifySnapshot(original with { SchemaVersion = 6 }, migrated);
        transaction.Commit();
    }

    public AccountHistory ReadAccountHistory(Guid accountId)
    {
        ObjectDisposedException.ThrowIf(closed, this);
        try
        {
            if (!Snapshot.Accounts.Any(account => account.Id == accountId))
                throw Error(DocumentError.InvalidData, L.Get("MonetaFile.AccountMissingFromRegisteredFile"));
            using var transaction = Connection.BeginTransaction(deferred: true);
            var imported = ImportedAccountIds(Snapshot, transaction).Contains(accountId);
            using var command = Connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = """
                SELECT count(*) FILTER (WHERE t.is_deleted=0), count(*) FILTER (WHERE t.is_deleted=1),
                       count(*) FILTER (WHERE t.is_deleted=0 AND l.role=1),
                       count(*) FILTER (WHERE t.is_deleted=0 AND l.role=0),
                       count(*) FILTER (WHERE t.is_deleted=0 AND l.role=2),
                       (SELECT count(*) FROM Reconciliations WHERE account_id=$id),
                       EXISTS(SELECT 1 FROM Transactions WHERE account_id=$id AND status=2 AND reconciliation_id IS NULL)
                FROM Transactions t LEFT JOIN TransferLegs l ON l.transaction_id=t.transaction_id
                WHERE t.account_id=$id;
                """;
            command.Parameters.AddWithValue("$id", accountId.ToString("D"));
            using var reader = command.ExecuteReader();
            if (!reader.Read()) throw Error(DocumentError.VerificationFailed, L.Get("MonetaFile.AccountMissingFromRegisteredFile"));
            var result = new AccountHistory(reader.GetInt64(0), reader.GetInt64(1), reader.GetInt64(2), reader.GetInt64(3),
                reader.GetInt64(4), reader.GetInt64(5), reader.GetInt64(6) != 0, imported);
            reader.Close();
            transaction.Commit();
            return result;
        }
        catch (Exception error) when (error is not DocumentException) { throw Translate(error, DocumentError.InvalidData); }
    }

    public Guid? FindAccountOperation(Guid accountId, string query, Guid? afterId, bool newestFirst = false)
    {
        ObjectDisposedException.ThrowIf(closed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(query);
        using var command = Connection.CreateCommand();
        var direction = newestFirst ? "DESC" : "ASC";
        command.CommandText = $"""
            SELECT t.transaction_id,t.label,t.notes,COALESCE(p.name,''),t.extra_values
            FROM Transactions t LEFT JOIN Payees p ON p.payee_id=t.payee_id
            WHERE t.account_id=$id AND t.is_deleted=0
            ORDER BY t.date {direction},t.created_utc {direction},t.transaction_id COLLATE BINARY {direction};
            """;
        command.Parameters.AddWithValue("$id", accountId.ToString("D"));
        using var reader = command.ExecuteReader();
        Guid? first = null;
        var after = afterId is null;
        while (reader.Read())
        {
            var id = ReadGuid(reader.GetString(0));
            if (reader.GetString(1).Contains(query, StringComparison.OrdinalIgnoreCase) ||
                reader.GetString(2).Contains(query, StringComparison.OrdinalIgnoreCase) ||
                reader.GetString(3).Contains(query, StringComparison.OrdinalIgnoreCase) ||
                !reader.IsDBNull(4) && ExtraFields.Decode(reader.GetString(4)).Values.Any(value => value.Contains(query, StringComparison.OrdinalIgnoreCase)))
            {
                if (after) return id;
                first ??= id;
            }
            if (id == afterId) after = true;
        }
        return first;
    }

    private void ValidateAccountChanges(FinancialDocument persisted, FinancialDocument desired, Dictionary<Guid, Account> target,
        IReadOnlyCollection<TransactionChange> changes, ReconciliationBatch reconciliation, SqliteTransaction transaction)
    {
        HashSet<Guid>? imported = null;
        bool IsImported(Guid id) => (imported ??= ImportedAccountIds(persisted, transaction)).Contains(id);
        bool HasProof(Guid id) => persisted.FrozenAccountUses?.ContainsKey(id) == true ||
            desired.FrozenReports.Any(report => report.DraftPayload is { } payload && report.Reproduce(payload).Criteria.Accounts.Contains(id));
        bool HasReconciliationDraft(Guid id) => reconciliation.Sessions.Any(change => change.Value.AccountId == id) ||
            reconciliation.Events.Any(change => change.OperationBefore?.AccountId == id);
        foreach (var previous in persisted.Accounts)
        {
            var id = previous.Id;
            if (target.TryGetValue(id, out var current))
            {
                var currencyChanged = previous.Currency.Code != current.Currency.Code;
                if (!currencyChanged && previous.OpeningBalance == current.OpeningBalance) continue;
                if (previous.IsArchived && current.IsArchived)
                    throw Error(DocumentError.InvalidData, L.Get("AccountManagement.ReactivateToEdit"));
                if (HasReconciliationDraft(id) || HasAccountRecords(id, transaction, reconciliationOnly: true))
                    throw Error(DocumentError.InvalidData, L.Get("AccountManagement.OpeningLocked"));
                if (currencyChanged && (HasAccountRecords(id, transaction, reconciliationOnly: false) ||
                    IsImported(id) || HasProof(id) || persisted.Budgets.Any(budget => budget.Accounts.Contains(id)) ||
                    persisted.Schedules.Any(plan => plan.Terms.Uses(id)) || persisted.ScheduleHistory.Any(decision => decision.Terms.Uses(id)) ||
                    persisted.Investments.Portfolios.Any(p => p.CashAccountId == id) ||
                    desired.Investments.Portfolios.Any(p => p.CashAccountId == id) ||
                    persisted.Loans.Any(l => l.DebtAccountId == id || l.PaymentAccountId == id) ||
                    desired.Loans.Any(l => l.DebtAccountId == id || l.PaymentAccountId == id) ||
                    persisted.CategoryRules.Any(r => r.Conditions.AccountIds?.Contains(id) == true) ||
                    desired.CategoryRules.Any(r => r.Conditions.AccountIds?.Contains(id) == true)))
                    throw Error(DocumentError.InvalidData, L.Get("AccountManagement.CurrencyLocked"));
                continue;
            }
            if (previous.OpeningBalance != 0 || HasAccountRecords(id, transaction, reconciliationOnly: false) ||
                IsImported(id) || HasProof(id) || changes.Any(change => change.Value.AccountId == id) || HasReconciliationDraft(id) ||
                desired.Budgets.Any(b => b.Accounts.Contains(id)) ||
                desired.Schedules.Any(p => p.Terms.Uses(id)) || desired.ScheduleHistory.Any(d => d.Terms.Uses(id)) ||
                desired.Investments.Portfolios.Any(p => p.CashAccountId == id) ||
                desired.Loans.Any(l => l.DebtAccountId == id || l.PaymentAccountId == id) ||
                desired.CategoryRules.Any(r => r.Conditions.AccountIds?.Contains(id) == true))
                throw Error(DocumentError.InvalidData, L.Get("MonetaFile.TheAccountHasAnInitialBalanceOrHistory"));
            using var command = Connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "DELETE FROM Accounts WHERE account_id=$id;";
            command.Parameters.AddWithValue("$id", previous.Id.ToString("D"));
            if (command.ExecuteNonQuery() != 1)
                throw Error(DocumentError.VerificationFailed, L.Get("MonetaFile.TheAccountToBeDeletedHasChanged"));
        }
    }

    private bool HasAccountRecords(Guid accountId, SqliteTransaction transaction, bool reconciliationOnly)
    {
        // Deliberately includes tombstones. Transfer legs, including fees, all refer to transactions.
        using var command = Connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = reconciliationOnly ? """
            SELECT EXISTS(SELECT 1 FROM Transactions WHERE account_id=$id AND status=2) OR
                   EXISTS(SELECT 1 FROM Reconciliations WHERE account_id=$id);
            """ : """
            SELECT EXISTS(SELECT 1 FROM Transactions WHERE account_id=$id) OR
                   EXISTS(SELECT 1 FROM Reconciliations WHERE account_id=$id);
            """;
        command.Parameters.AddWithValue("$id", accountId.ToString("D"));
        return (long)command.ExecuteScalar()! != 0;
    }

    private HashSet<Guid> ImportedAccountIds(FinancialDocument persisted, SqliteTransaction transaction)
    {
        if (persisted.BankPerfectProvenanceHash is not { } expected) return [];
        if (VerifyBankPerfectProvenance(Connection, transaction) != expected)
            throw Error(DocumentError.VerificationFailed, L.Get("MonetaFile.TheImportReportHasChanged"));
        using var command = Connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT payload FROM BankPerfectProvenance WHERE singleton=1;";
        try
        {
            using var audit = JsonDocument.Parse((byte[])command.ExecuteScalar()!);
            var root = audit.RootElement;
            if (root.GetProperty("version").GetInt32() != 1 || root.GetProperty("documentId").GetGuid() != persisted.Id)
                throw new FormatException();
            var ids = root.GetProperty("objects").EnumerateArray()
                .Where(item => item.GetProperty("type").GetString() == "account")
                .Select(item => item.GetProperty("targetId").GetGuid()).ToHashSet();
            if (ids.Count == 0 || !ids.IsSubsetOf(persisted.Accounts.Select(account => account.Id)))
                throw new FormatException();
            return ids;
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or FormatException or KeyNotFoundException)
        {
            throw new DocumentException(DocumentError.VerificationFailed, L.Get("MonetaFile.AccountsProtectedByProvenanceCannotBeDetermined"), error);
        }
    }
}
