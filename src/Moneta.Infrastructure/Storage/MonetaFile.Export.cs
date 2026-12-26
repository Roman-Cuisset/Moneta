using System.Globalization;
using Moneta.Core;
using Moneta.Infrastructure.Exports;

namespace Moneta.Infrastructure.Storage;

public sealed partial class MonetaFile
{
    private static readonly string ExportTransactionColumns =
        string.Join(",", TransactionColumns.Split(',').Select(column => "t." + column));

    public static ExportLedger ReadExport(DocumentReader path, FinancialDocument saved, ExportScope scope, CancellationToken token = default)
    {
        var criteria = scope.Criteria;
        criteria.Validate();
        if (scope.Statement && !scope.CanMakeStatement) throw new ArgumentException(L.Get("Export.StatementScope"));
        var accounts = saved.Accounts.Where(account =>
            (criteria.AccountIds?.Contains(account.Id) ?? (criteria.AccountId is null || criteria.AccountId == account.Id)) &&
            (criteria.IncludeArchived || !account.IsArchived)).ToArray();
        if (accounts.Length == 0) throw new ArgumentException(L.Get("Export.SelectAccounts"));
        var accountIds = accounts.Select(account => account.Id).ToHashSet();
        var lookup = new LedgerLookup(saved);
        var allocations = saved.Allocations.ToLookup(row => row.TransactionId);
        return ReadHistorical(path, saved.Id, (connection, transaction) =>
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "SELECT modified_utc FROM Document WHERE singleton=1";
            if (command.ExecuteScalar() is not string modified || ReadTimestamp(modified) != saved.ModifiedUtc)
                throw Error(DocumentError.InvalidData, L.Get("Export.DocumentChanged"));

            var where = ConfigureSearch(connection, command, criteria with { AccountIds = accountIds.ToArray() });
            command.CommandText = "SELECT " + ExportTransactionColumns + """
                , t.extra_values,x.transfer_id,l.role,x.reference,x.notes,x.exchange_date,x.rate_source,
                  td.transaction_id,td.account_id,td.amount_minor,tc.transaction_id,tc.account_id,tc.amount_minor
                """ + " " + SearchFrom + """
                 LEFT JOIN TransferLegs dl ON dl.transfer_id=x.transfer_id AND dl.role=0
                 LEFT JOIN TransferLegs cl ON cl.transfer_id=x.transfer_id AND cl.role=1
                 LEFT JOIN Transactions td ON td.transaction_id=dl.transaction_id
                 LEFT JOIN Transactions tc ON tc.transaction_id=cl.transaction_id
                 WHERE
                """ + " " + where + " ORDER BY a.ordinal,t.date,t.created_utc,t.transaction_id;";
            var rows = new List<ExportOperation>();
            using (var reader = command.ExecuteReader())
                while (reader.Read())
                {
                    token.ThrowIfCancellationRequested();
                    var id = ReadGuid(reader.GetString(0));
                    if (scope.Operations is { } ids && !ids.Contains(id)) continue;
                    var row = ReadTransaction(reader, lookup, hasExtraValues: true);
                    var children = allocations[id].ToArray();
                    if (scope.Categories is { } categories && !MatchesExportCategory(row, children, categories)) continue;
                    if (rows.Count == 1_000_000) throw new ArgumentException(L.Get("Export.TooManyRows"));
                    var transfer = reader.IsDBNull(20) ? null : new ExportTransfer(ReadGuid(reader.GetString(20)),
                        (LedgerTransferLeg)reader.GetInt32(21), reader.GetString(22), reader.GetString(23),
                        ReadGuid(reader.GetString(26)), ReadGuid(reader.GetString(29)),
                        lookup.Accounts[ReadGuid(reader.GetString(27))], lookup.Accounts[ReadGuid(reader.GetString(30))],
                        reader.GetInt64(28), reader.GetInt64(31), reader.IsDBNull(24) ? null : ReadDate(reader.GetString(24)),
                        reader.IsDBNull(25) ? null : reader.GetString(25));
                    rows.Add(new(row, lookup.Accounts[row.AccountId], children, transfer));
                }
            if (scope.Operations is { } expected && expected.Count != rows.Count)
                throw new ArgumentException(L.Get("Export.SelectionChanged"));
            var balances = new Dictionary<Guid, decimal>();
            if (scope.Statement)
            {
                var cutoff = criteria.Through ?? rows.Select(row => row.Entry.Date).DefaultIfEmpty(DateOnly.FromDateTime(DateTime.Today)).Max();
                foreach (var account in accounts)
                    balances.Add(account.Id, ReadHistoricalBalance(connection, transaction, saved.Id, account, cutoff, token).Amount);
            }
            return new ExportLedger(saved, scope, accounts, rows.AsReadOnly(), balances);
        }, token);
    }

    private static bool MatchesExportCategory(Transaction row, Allocation[] lines, IReadOnlySet<Guid> categories)
    {
        bool Includes(Guid? id) => id is { } value && categories.Contains(value);
        return Includes(row.CategoryId) || Includes(row.SubcategoryId) ||
            lines.Any(line => Includes(line.CategoryId) || Includes(line.SubcategoryId));
    }
}
