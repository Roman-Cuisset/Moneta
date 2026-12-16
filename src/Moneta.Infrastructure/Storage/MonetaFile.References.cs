using Moneta.Core;
using Moneta.Core.Presentation;

namespace Moneta.Infrastructure.Storage;

public sealed partial class MonetaFile : IReferenceSource
{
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
        command.CommandText = $"SELECT {TransactionColumns} FROM Transactions WHERE {predicate}";
        command.Parameters.AddWithValue("$id", id.ToString("D"));
        var result = new List<Transaction>();
        using (var reader = command.ExecuteReader())
            while (reader.Read()) result.Add(ReadTransaction(reader, ledgerLookup));
        ValidateDraftHistoryReference();
        return result;
    }
}
