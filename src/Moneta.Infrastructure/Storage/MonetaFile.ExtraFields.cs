using Microsoft.Data.Sqlite;
using Moneta.Core;
using Moneta.Core.Presentation;

namespace Moneta.Infrastructure.Storage;

public sealed partial class MonetaFile : IExtraFieldUsage
{
    private const string ExtraValuesColumnSql = "extra_values TEXT CHECK(extra_values IS NULL OR (length(extra_values)<=48000 AND json_valid(extra_values)))";
    private static string TransactionsSql13 => TransactionsSql4.Replace(ReconciliationIdColumnSql, ReconciliationIdColumnSql + ", " + ExtraValuesColumnSql, StringComparison.Ordinal);
    private const string ExtraDefinitionsSql = """
        CREATE TABLE ExtraFieldDefinitions (
            field_id TEXT NOT NULL PRIMARY KEY CHECK(length(field_id)=36),
            name TEXT NOT NULL CHECK(length(name) BETWEEN 1 AND 120),
            kind INTEGER NOT NULL CHECK(kind BETWEEN 0 AND 3),
            ordinal INTEGER NOT NULL UNIQUE CHECK(ordinal BETWEEN 0 AND 31),
            formula TEXT CHECK(formula IS NULL OR length(formula) BETWEEN 1 AND 256)
        ) STRICT
        """;

    internal static void UpgradeV12(SqliteConnection connection)
    {
        var original = ReadValidated(connection, true);
        if (original.SchemaVersion != 12) throw Error(DocumentError.UnsupportedVersion, L.Get("MonetaFile.UnknownDiagram"));
        using var transaction = connection.BeginTransaction();
        Execute(connection, ExtraDefinitionsSql + ";ALTER TABLE Transactions ADD COLUMN " + ExtraValuesColumnSql +
            ";UPDATE Document SET schema_version=13,min_reader=13,min_writer=13; PRAGMA user_version=13;", transaction);
        InsertHistory(connection, transaction, 13, 12, "v12-to-v13", "extra-fields-v13");
        VerifySnapshot(original with { SchemaVersion = 13 }, ReadWithinTransaction(connection, true, transaction));
        transaction.Commit();
    }

    private static IReadOnlyList<ExtraFieldDefinition> ReadExtraDefinitions(SqliteConnection connection, SqliteTransaction transaction)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT field_id,name,kind,ordinal,formula FROM ExtraFieldDefinitions ORDER BY ordinal;";
        using var reader = command.ExecuteReader();
        var definitions = new List<ExtraFieldDefinition>();
        while (reader.Read())
        {
            if (reader.GetInt64(3) != definitions.Count) throw Error(DocumentError.Corrupt, L.Get("ExtraFields.Invalid"));
            definitions.Add(new(ReadGuid(reader.GetString(0)), reader.GetString(1), (ExtraFieldKind)reader.GetInt32(2),
                reader.IsDBNull(4) ? null : reader.GetString(4)));
        }
        return definitions.AsReadOnly();
    }

    public bool ExtraFieldInUse(Guid id)
    {
        ValidateDraftHistoryReference();
        var used = ExtraFieldInUse(Connection, null, id);
        ValidateDraftHistoryReference();
        return used;
    }

    private static bool ExtraFieldInUse(SqliteConnection connection, SqliteTransaction? transaction, Guid id)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT EXISTS(SELECT 1 FROM Transactions, json_each(Transactions.extra_values) WHERE key=$field)
                OR EXISTS(SELECT 1 FROM ReconciliationEntries, json_each(json_extract(snapshot_json,'$.ExtraValues')) WHERE key=$field)
                OR EXISTS(SELECT 1 FROM ReconciliationHistory, json_each(json_extract(snapshot_json,'$.ExtraValues')) WHERE key=$field)
                OR EXISTS(SELECT 1 FROM SchedulePlans, json_each(json_extract(payload,'$.TemplateExtraValues')) WHERE key=$field);
            """;
        command.Parameters.AddWithValue("$field", id.ToString("D"));
        return (long)command.ExecuteScalar()! != 0;
    }

    private static void WriteExtraDefinitions(SqliteConnection connection, SqliteTransaction transaction, FinancialDocument current,
        FinancialDocument? baseline = null)
    {
        var definitions = current.ExtraFieldDefinitions;
        if (definitions.SequenceEqual(baseline?.ExtraFieldDefinitions ?? [])) return;
        if (baseline is not null)
        {
            var byId = definitions.ToDictionary(item => item.Id);
            foreach (var old in baseline.ExtraFieldDefinitions)
                if ((!byId.TryGetValue(old.Id, out var replacement) || replacement.Kind != old.Kind || replacement.Formula != old.Formula) &&
                    ExtraFieldInUse(connection, transaction, old.Id))
                    throw Error(DocumentError.InvalidData, L.Get("ExtraFields.InUse"));
        }
        Execute(connection, "DELETE FROM ExtraFieldDefinitions;", transaction);
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "INSERT INTO ExtraFieldDefinitions(field_id,name,kind,ordinal,formula) VALUES($id,$name,$kind,$index,$formula);";
        var id = command.Parameters.Add("$id", SqliteType.Text);
        var name = command.Parameters.Add("$name", SqliteType.Text);
        var kind = command.Parameters.Add("$kind", SqliteType.Integer);
        var ordinal = command.Parameters.Add("$index", SqliteType.Integer);
        var formula = command.Parameters.Add("$formula", SqliteType.Text);
        for (var index = 0; index < definitions.Count; index++)
        {
            id.Value = definitions[index].Id.ToString("D");
            name.Value = definitions[index].Name;
            kind.Value = (int)definitions[index].Kind;
            ordinal.Value = index;
            formula.Value = (object?)definitions[index].Formula ?? DBNull.Value;
            command.ExecuteNonQuery();
        }
    }
}
