using Microsoft.Data.Sqlite;
using Moneta.Core;

namespace Moneta.Infrastructure.Storage;

public sealed partial class MonetaFile
{
    private const string AllocationSql = """
        CREATE TABLE Allocations (
            transaction_id TEXT NOT NULL REFERENCES Transactions(transaction_id),
            ordinal INTEGER NOT NULL CHECK(ordinal BETWEEN 0 AND 99),
            category_id TEXT NOT NULL REFERENCES Categories(category_id),
            subcategory_id TEXT REFERENCES Categories(category_id),
            amount_minor INTEGER NOT NULL CHECK(amount_minor>0),
            PRIMARY KEY(transaction_id,ordinal)
        ) STRICT
        """;

    internal static void UpgradeV8(SqliteConnection connection)
    {
        var original = ReadValidated(connection, true);
        if (original.SchemaVersion != 8) throw Error(DocumentError.UnsupportedVersion, L.Get("MonetaFile.UnknownDiagram"));
        using var transaction = connection.BeginTransaction();
        Execute(connection, AllocationSql + ";UPDATE Document SET schema_version=9,min_reader=9,min_writer=9; PRAGMA user_version=9;", transaction);
        InsertHistory(connection, transaction, 9, 8, "v8-to-v9", "allocations-v9");
        VerifySnapshot(original with { SchemaVersion = 9 }, ReadWithinTransaction(connection, false, transaction));
        transaction.Commit();
    }

    private static FinancialDocument ReadAllocations(SqliteConnection connection, FinancialDocument document, SqliteTransaction transaction)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT b.transaction_id,b.ordinal,b.category_id,b.subcategory_id,b.amount_minor,t.amount_minor,
                   t.category_id,t.is_deleted,l.transfer_id
            FROM Allocations b LEFT JOIN Transactions t ON t.transaction_id=b.transaction_id
            LEFT JOIN TransferLegs l ON l.transaction_id=b.transaction_id ORDER BY b.transaction_id,b.ordinal
            """;
        using var reader = command.ExecuteReader();
        var rows = new List<Allocation>();
        var categories = document.Categories.ToDictionary(x => x.Id);
        var group = new List<Allocation>();
        long total = 0;
        try
        {
            while (reader.Read())
            {
                var id = ReadGuid(reader.GetString(0));
                if (group.Count > 0 && group[0].TransactionId != id)
                {
                    Allocation.Validate(group, total, categories);
                    group.Clear();
                }
                if (reader.GetInt64(1) != group.Count || reader.IsDBNull(5) || !reader.IsDBNull(6) ||
                    reader.GetBoolean(7) || !reader.IsDBNull(8)) throw new ArgumentException();
                total = reader.GetInt64(5);
                var line = new Allocation(id, ReadGuid(reader.GetString(2)), NullableId(reader, 3), reader.GetInt64(4));
                group.Add(line);
                rows.Add(line);
            }
            if (group.Count > 0) Allocation.Validate(group, total, categories);
        }
        catch (ArgumentException ex) { throw new DocumentException(DocumentError.Corrupt, L.Get("Advanced.SplitError"), ex); }
        return document with { Allocations = rows.AsReadOnly() };
    }

    private static void WriteAllocations(SqliteConnection connection, SqliteTransaction transaction, FinancialDocument document,
        FinancialDocument? baseline, IReadOnlyCollection<TransactionChange> changes)
    {
        var before = (baseline?.Allocations ?? []).ToLookup(x => x.TransactionId);
        var after = document.Allocations.ToLookup(x => x.TransactionId);
        if (before.Count == 0 && after.Count == 0) return;
        var updates = changes.ToDictionary(x => x.Value.Id);

        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        foreach (var id in before.Select(x => x.Key).Union(after.Select(x => x.Key)))
        {
            if (before[id].SequenceEqual(after[id])) continue;
            if (!updates.TryGetValue(id, out var change) ||
                change.Value.Status == ReconciliationStatus.Reconciled)
                throw Error(DocumentError.InvalidData, L.Get("Advanced.SplitError"));
            command.Parameters.Clear();
            command.Parameters.AddWithValue("$id", id.ToString("D"));
            command.CommandText = "DELETE FROM Allocations WHERE transaction_id=$id";
            command.ExecuteNonQuery();
            int ordinal = 0;
            foreach (var row in after[id])
            {
                command.CommandText = "INSERT INTO Allocations VALUES($id,$ordinal,$root,$leaf,$amount)";
                command.Parameters.Clear();
                command.Parameters.AddWithValue("$id", id.ToString("D"));
                command.Parameters.AddWithValue("$ordinal", ordinal++);
                command.Parameters.AddWithValue("$root", row.CategoryId.ToString("D"));
                command.Parameters.AddWithValue("$leaf", SqlId(row.SubcategoryId));
                command.Parameters.AddWithValue("$amount", row.AmountMinor);
                command.ExecuteNonQuery();
            }
        }
    }
}
