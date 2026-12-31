using System.Globalization;
using Microsoft.Data.Sqlite;
using Moneta.Core;
using Moneta.Core.Imports;
using SQLitePCL;

namespace Moneta.Infrastructure.Storage;

public sealed partial class MonetaFile
{
    public static IBankImportLedger ImportLedger(DocumentReader path, FinancialDocument snapshot) => new ImportReader(path, snapshot);

    private sealed class ImportReader(DocumentReader path, FinancialDocument snapshot) : IBankImportLedger
    {
        public IReadOnlyList<Transaction> ReadImportCandidates(IReadOnlyCollection<Guid> ids, IReadOnlySet<Guid> accountIds,
            DateOnly from, DateOnly through, CancellationToken token)
        {
            using var lease = OpenSearchConnection(path, token);
            var connection = lease.Connection;
            raw.sqlite3_progress_handler(connection.Handle!, 1000, _ => token.IsCancellationRequested ? 1 : 0, null);
            try
            {
                using var transaction = connection.BeginTransaction(deferred: true);
                using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = "SELECT document_id,modified_utc FROM Document WHERE singleton=1 AND schema_version=$version;";
                command.Parameters.AddWithValue("$version", CurrentSchemaVersion);
                using (var reader = command.ExecuteReader())
                    if (!reader.Read() || ReadGuid(reader.GetString(0)) != snapshot.Id || ReadTimestamp(reader.GetString(1)) != snapshot.ModifiedUtc)
                        throw Error(DocumentError.InvalidData, L.Get("BankImport.DocumentChanged"));

                var lookup = new LedgerLookup(snapshot);
                var rows = new Dictionary<Guid, Transaction>();
                void ReadRows()
                {
                    using var reader = command.ExecuteReader();
                    while (reader.Read())
                    {
                        token.ThrowIfCancellationRequested();
                        var row = ReadTransaction(reader, lookup, hasExtraValues: true);
                        rows.TryAdd(row.Id, row);
                        if (rows.Count > 250_000) throw Error(DocumentError.InvalidData, L.Get("BankImport.CandidatesLimit"));
                    }
                }

                foreach (var chunk in accountIds.Where(lookup.Accounts.ContainsKey).Chunk(128))
                {
                    ConfigureIds(command, chunk);
                    command.Parameters.AddWithValue("$from", from.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                    command.Parameters.AddWithValue("$through", through.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                    command.CommandText = $"SELECT {TransactionColumns13} FROM Transactions WHERE account_id IN ({IdParameters(chunk.Length)}) AND date BETWEEN $from AND $through;";
                    ReadRows();
                }
                // A matching FITID or file identity still matters after an existing entry's date has changed.
                foreach (var chunk in ids.Where(id => !rows.ContainsKey(id)).Chunk(256))
                {
                    ConfigureIds(command, chunk);
                    command.CommandText = $"SELECT {TransactionColumns13} FROM Transactions WHERE transaction_id IN ({IdParameters(chunk.Length)});";
                    ReadRows();
                }
                return rows.Values.ToArray();
            }
            catch (SqliteException) when (token.IsCancellationRequested) { throw new OperationCanceledException(token); }
            catch (Exception error) when (error is not (DocumentException or OperationCanceledException))
            {
                throw Translate(error, DocumentError.InvalidData);
            }
            finally { raw.sqlite3_progress_handler(connection.Handle!, 0, null, null); }
        }

        private static string IdParameters(int count) => string.Join(',', Enumerable.Range(0, count).Select(index => "$id" + index));
        private static void ConfigureIds(SqliteCommand command, Guid[] ids)
        {
            command.Parameters.Clear();
            for (var index = 0; index < ids.Length; index++) command.Parameters.AddWithValue("$id" + index, ids[index].ToString("D"));
        }
    }
}
