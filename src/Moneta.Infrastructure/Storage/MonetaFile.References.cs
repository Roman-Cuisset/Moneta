using Moneta.Core;
using Moneta.Core.Presentation;
using Microsoft.Data.Sqlite;

namespace Moneta.Infrastructure.Storage;

public sealed partial class MonetaFile : IReferenceSource, ICheckNumberSource
{
    private void ValidateCategoryParentChanges(FinancialDocument baseline, IReadOnlyDictionary<Guid, LedgerCategory> categories,
        SqliteTransaction transaction)
    {
        foreach (var previous in baseline.Categories)
        {
            if (!categories.TryGetValue(previous.Id, out var next) || next.ParentId == previous.ParentId) continue;
            using var command = Connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = """
                SELECT EXISTS(SELECT 1 FROM Transactions WHERE category_id=$id OR subcategory_id=$id)
                    OR EXISTS(SELECT 1 FROM ReconciliationEntries
                        WHERE json_extract(snapshot_json,'$.CategoryId')=$id OR json_extract(snapshot_json,'$.SubcategoryId')=$id)
                    OR EXISTS(SELECT 1 FROM ReconciliationHistory
                        WHERE json_extract(snapshot_json,'$.CategoryId')=$id OR json_extract(snapshot_json,'$.SubcategoryId')=$id)
                """;
            command.Parameters.AddWithValue("$id", previous.Id.ToString("D"));
            if ((long)command.ExecuteScalar()! != 0 ||
                baseline.Allocations.Any(item => item.CategoryId == previous.Id || item.SubcategoryId == previous.Id) ||
                baseline.Budgets.Any(item => item.Categories.Contains(previous.Id)) ||
                baseline.CategoryRules.Any(item => item.CategoryId == previous.Id || item.SubcategoryId == previous.Id))
                throw Error(DocumentError.InvalidData, L.Get("MonetaFile.RegisteredReferencesCannotBeDeletedOrChangedParent"));
        }
    }

    public IReadOnlyList<(Guid Id, string Label, string Notes)> CheckTexts(Guid accountId)
    {
        ValidateDraftHistoryReference();
        using var command = Connection.CreateCommand();
        command.CommandText = """
            SELECT transaction_id,label,coalesce(notes,'')
            FROM Transactions
            WHERE account_id=$account AND is_deleted=0
              AND (ltrim(label, ' ' || char(9, 10, 13, 160)) LIKE 'n°%'
                OR ltrim(coalesce(notes,''), ' ' || char(9, 10, 13, 160)) LIKE 'n°%'
                OR ltrim(label, ' ' || char(9, 10, 13, 160)) LIKE 'N°%'
                OR ltrim(coalesce(notes,''), ' ' || char(9, 10, 13, 160)) LIKE 'N°%'
                OR ltrim(label, ' ' || char(9, 10, 13, 160)) LIKE 'no%'
                OR ltrim(coalesce(notes,''), ' ' || char(9, 10, 13, 160)) LIKE 'no%');
            """;
        command.Parameters.AddWithValue("$account", accountId.ToString("D"));
        var result = new List<(Guid Id, string Label, string Notes)>();
        using (var reader = command.ExecuteReader())
            while (reader.Read())
                result.Add((ReadGuid(reader.GetString(0)), reader.GetString(1), reader.GetString(2)));
        ValidateDraftHistoryReference();
        return result;
    }

    public bool HasHistoricalReference(ReferenceKind kind, Guid id)
    {
        ValidateDraftHistoryReference();
        using var command = Connection.CreateCommand();
        var predicate = kind switch
        {
            ReferenceKind.Category => "json_extract(snapshot_json,'$.CategoryId')=$id OR json_extract(snapshot_json,'$.SubcategoryId')=$id",
            ReferenceKind.Payee => "json_extract(snapshot_json,'$.PayeeId')=$id",
            ReferenceKind.PaymentMethod => "json_extract(snapshot_json,'$.PaymentMethodId')=$id",
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
        command.CommandText = $"SELECT EXISTS(SELECT 1 FROM ReconciliationEntries WHERE {predicate}) " +
            $"OR EXISTS(SELECT 1 FROM ReconciliationHistory WHERE {predicate})";
        command.Parameters.AddWithValue("$id", id.ToString("D"));
        return (long)command.ExecuteScalar()! != 0;
    }

    public IReadOnlyList<Transaction> Referencing(ReferenceKind kind, Guid id)
    {
        ValidateDraftHistoryReference();
        using var command = Connection.CreateCommand();
        var predicate = kind switch
        {
            ReferenceKind.Category => "category_id=$id OR subcategory_id=$id OR transaction_id IN (SELECT transaction_id FROM Allocations WHERE category_id=$id OR subcategory_id=$id)",
            ReferenceKind.Payee => "payee_id=$id",
            ReferenceKind.PaymentMethod => "payment_method_id=$id",
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
        command.CommandText = $"SELECT {TransactionColumns13} FROM Transactions WHERE {predicate}";
        command.Parameters.AddWithValue("$id", id.ToString("D"));
        var result = new List<Transaction>();
        using (var reader = command.ExecuteReader())
            while (reader.Read()) result.Add(ReadTransaction(reader, ledgerLookup, hasExtraValues: true));
        ValidateDraftHistoryReference();
        return result;
    }
}
