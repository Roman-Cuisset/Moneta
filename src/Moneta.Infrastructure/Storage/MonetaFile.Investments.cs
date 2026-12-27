using System.Text.Json;
using Microsoft.Data.Sqlite;
using Moneta.Core;

namespace Moneta.Infrastructure.Storage;

public sealed partial class MonetaFile
{
    private static readonly JsonSerializerOptions InvestmentJson = new()
    {
        UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow
    };

    private const string InvestmentIdSql = "id TEXT NOT NULL PRIMARY KEY CHECK(length(id)=36)";
    private const string InvestmentPayloadSql = "payload TEXT NOT NULL CHECK(length(payload)<=50000 AND json_valid(payload))";
    private static readonly Dictionary<string, string> InvestmentTables = new()
    {
        ["InvestmentPortfolios"] = $"CREATE TABLE InvestmentPortfolios ({InvestmentIdSql}, {InvestmentPayloadSql}) STRICT",
        ["InvestmentAssets"] = $"CREATE TABLE InvestmentAssets ({InvestmentIdSql}, {InvestmentPayloadSql}) STRICT",
        ["InvestmentQuotes"] = $"CREATE TABLE InvestmentQuotes ({InvestmentIdSql}, {InvestmentPayloadSql}) STRICT",
        ["InvestmentTrades"] = $"CREATE TABLE InvestmentTrades ({InvestmentIdSql}, {InvestmentPayloadSql}, " +
            "ledger_id TEXT UNIQUE REFERENCES Transactions(transaction_id), capital INTEGER NOT NULL CHECK(capital IN (0,1))) STRICT"
    };

    private static string InvestmentSchemaSql => string.Join(";", InvestmentTables.Values) + ";";

    private static void AddInvestmentSchema(Dictionary<string, string> tables, Dictionary<string, string> indexes)
    {
        foreach (var (name, sql) in InvestmentTables)
        {
            tables.Add(name, sql);
            indexes.Add($"sqlite_autoindex_{name}_1", name);
        }
        indexes.Add("sqlite_autoindex_InvestmentTrades_2", "InvestmentTrades");
    }

    internal static void UpgradeV13(SqliteConnection connection)
    {
        var original = ReadValidated(connection, true);
        if (original.SchemaVersion != 13) throw Error(DocumentError.UnsupportedVersion, L.Get("MonetaFile.UnknownDiagram"));
        using var transaction = connection.BeginTransaction();
        Execute(connection, InvestmentSchemaSql +
            "UPDATE Document SET schema_version=14,min_reader=14,min_writer=14; PRAGMA user_version=14;", transaction);
        InsertHistory(connection, transaction, 14, 13, "v13-to-v14", "investments-v14");
        VerifySnapshot(original with { SchemaVersion = 14 }, ReadWithinTransaction(connection, false, transaction));
        transaction.Commit();
    }

    private static InvestmentBook ReadInvestments(SqliteConnection connection, SqliteTransaction transaction) => new InvestmentBook(
        ReadInvestmentRows(connection, transaction, "InvestmentPortfolios", (InvestmentPortfolio item) => item.Id),
        ReadInvestmentRows(connection, transaction, "InvestmentAssets", (InvestmentAsset item) => item.Id),
        ReadInvestmentRows(connection, transaction, "InvestmentTrades", (InvestmentTrade item) => item.Id),
        ReadInvestmentRows(connection, transaction, "InvestmentQuotes", (InvestmentQuote item) => item.Id)).Freeze();

    // Each projection used in SQL is cross-checked against the authoritative typed record.
    private static List<T> ReadInvestmentRows<T>(SqliteConnection connection, SqliteTransaction transaction, string table, Func<T, Guid> id)
    {
        var trades = table == "InvestmentTrades";
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"SELECT id,payload{(trades ? ",ledger_id,capital" : "")} FROM {table} ORDER BY id;";
        using var reader = command.ExecuteReader();
        var result = new List<T>();
        try
        {
            while (reader.Read())
            {
                var item = JsonSerializer.Deserialize<T>(reader.GetString(1), InvestmentJson);
                if (item is null || id(item) != ReadGuid(reader.GetString(0)) ||
                    item is InvestmentTrade trade && (trade.LedgerId != NullableId(reader, 2) ||
                        InvestmentRules.IsCapitalTrade(trade.Kind) != (reader.GetInt64(3) == 1)))
                    throw new JsonException();
                result.Add(item);
            }
        }
        catch (JsonException ex)
        {
            throw new DocumentException(DocumentError.Corrupt, L.Get("Investments.Invalid"), ex);
        }
        return result;
    }

    private static void WriteInvestments(SqliteConnection connection, SqliteTransaction transaction, InvestmentBook current, InvestmentBook baseline)
    {
        Sync("InvestmentPortfolios", current.Portfolios, baseline.Portfolios, item => item.Id);
        Sync("InvestmentAssets", current.Assets, baseline.Assets, item => item.Id);
        Sync("InvestmentTrades", current.Trades, baseline.Trades, item => item.Id);
        Sync("InvestmentQuotes", current.Quotes, baseline.Quotes, item => item.Id);

        void Sync<T>(string table, IReadOnlyList<T> next, IReadOnlyList<T> before, Func<T, Guid> id)
        {
            if (ReferenceEquals(next, before) || next.SequenceEqual(before)) return;
            var old = before.ToDictionary(id);
            var revised = next.ToDictionary(id);
            var comparer = EqualityComparer<T>.Default;
            using var delete = connection.CreateCommand();
            delete.Transaction = transaction;
            delete.CommandText = $"DELETE FROM {table} WHERE id=$id;";
            var deleteId = delete.Parameters.Add("$id", SqliteType.Text);
            foreach (var (key, item) in old)
                if (!revised.TryGetValue(key, out var replacement) || !comparer.Equals(item, replacement))
                {
                    deleteId.Value = SqlId(key);
                    delete.ExecuteNonQuery();
                }

            var trades = table == "InvestmentTrades";
            using var insert = connection.CreateCommand();
            insert.Transaction = transaction;
            insert.CommandText = trades
                ? "INSERT INTO InvestmentTrades(id,payload,ledger_id,capital) VALUES($id,$payload,$ledger,$capital);"
                : $"INSERT INTO {table}(id,payload) VALUES($id,$payload);";
            var insertId = insert.Parameters.Add("$id", SqliteType.Text);
            var payload = insert.Parameters.Add("$payload", SqliteType.Text);
            var ledger = trades ? insert.Parameters.Add("$ledger", SqliteType.Text) : null;
            var capital = trades ? insert.Parameters.Add("$capital", SqliteType.Integer) : null;
            foreach (var (key, item) in revised)
            {
                if (old.TryGetValue(key, out var previous) && comparer.Equals(item, previous)) continue;
                insertId.Value = SqlId(key);
                payload.Value = JsonSerializer.Serialize(item, InvestmentJson);
                if (item is InvestmentTrade trade)
                {
                    ledger!.Value = trade.LedgerId is { } linked ? SqlId(linked) : DBNull.Value;
                    capital!.Value = InvestmentRules.IsCapitalTrade(trade.Kind) ? 1 : 0;
                }
                insert.ExecuteNonQuery();
            }
        }
    }

    private static void ValidateInvestmentLinks(SqliteConnection connection, SqliteTransaction transaction, FinancialDocument document)
    {
        var linked = document.Investments.Trades.Where(item => item.LedgerId.HasValue).ToArray();
        if (linked.Length == 0) return;
        var portfolios = document.Investments.Portfolios.ToDictionary(item => item.Id);
        var lookup = new LedgerLookup(document);
        using var role = connection.CreateCommand();
        role.Transaction = transaction;
        role.CommandText = "SELECT role FROM TransferLegs WHERE transaction_id=$id;";
        var parameter = role.Parameters.Add("$id", SqliteType.Text);
        try
        {
            foreach (var item in linked)
            {
                var id = item.LedgerId!.Value;
                parameter.Value = SqlId(id);
                var value = role.ExecuteScalar();
                InvestmentRules.ValidateLink(item, portfolios[item.PortfolioId], FindTransaction(connection, id, lookup, transaction),
                    value is long number ? checked((int)number) : null);
            }
        }
        catch (ArgumentException ex)
        {
            throw new DocumentException(DocumentError.InvalidData, L.Get("Investments.LinkInvalid"), ex);
        }
    }

    private static void ValidateInvestmentEdit(SqliteConnection connection, SqliteTransaction transaction, FinancialDocument persisted,
        InvestmentBook current)
    {
        if (persisted.Investments.ContentEquals(current)) return;
        InvestmentRules.ValidateIdentityEdits(persisted.Investments, current);
        var before = persisted.Investments.Trades.ToDictionary(item => item.Id);
        var after = current.Trades.ToDictionary(item => item.Id);
        var lookup = new LedgerLookup(persisted);
        try
        {
            foreach (var id in before.Keys.Union(after.Keys))
            {
                var old = before.GetValueOrDefault(id);
                var revised = after.GetValueOrDefault(id);
                if (old == revised) continue;
                if (old?.LedgerId is { } oldId)
                    InvestmentRules.ValidateEdit(old, revised, FindTransaction(connection, oldId, lookup, transaction));
                if (revised?.LedgerId is { } newId && newId != old?.LedgerId)
                    InvestmentRules.ValidateEdit(null, revised, FindTransaction(connection, newId, lookup, transaction));
            }
        }
        catch (ArgumentException ex)
        {
            throw new DocumentException(DocumentError.InvalidData, ex.Message, ex);
        }
    }
}
