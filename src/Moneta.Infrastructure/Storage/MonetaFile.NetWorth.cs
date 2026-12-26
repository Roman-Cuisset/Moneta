using System.Globalization;
using System.Numerics;
using Moneta.Core;

namespace Moneta.Infrastructure.Storage;

public sealed partial class MonetaFile
{
    /// <summary>
    /// Computes native balances for all requested accounts at every snapshot date in a SINGLE chronological SQLite pass.
    /// Complexity: O(N + P * A) — handles 50,000–100,000+ operations without recalculating from scratch per point.
    /// Never invents account opening or closing dates absent from the document.
    /// </summary>
    public static NetWorthNativeHistory ReadNetWorthHistory(
        DocumentReader path,
        FinancialDocument snapshot,
        IReadOnlyList<Guid> accountIds,
        bool includeArchived,
        IReadOnlyList<DateOnly> dates,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(accountIds);
        ArgumentNullException.ThrowIfNull(dates);

        var sortedDates = dates.Where(d => d != default).Distinct().Order().ToArray();
        if (sortedDates.Length == 0 || accountIds.Count == 0)
            return new(sortedDates, []);

        if (accountIds.Count > ReportContent.MaximumBalanceAccounts)
            throw new ArgumentException(L.Get("MonetaFile.LimitTheReportTo1000Accounts"));

        var requested = accountIds.ToHashSet();
        var accounts = snapshot.Accounts.Where(a => requested.Contains(a.Id)).ToArray();
        if (accounts.Length != requested.Count || (!includeArchived && accounts.Any(a => a.IsArchived)))
            throw new ArgumentException(L.Get("MonetaFile.ThePerimeterRequiresAnAccountThatIsMissing"));

        var labels = snapshot.Accounts.Select((a, i) => (a.Id, Text: $"{i + 1}. {a.Name}"))
            .ToDictionary(x => x.Id, x => x.Text);

        return ReadHistorical(path, snapshot.Id, (connection, transaction) =>
        {
            var running = new Dictionary<Guid, BigInteger>(accounts.Length);
            var openings = new Dictionary<Guid, decimal>(accounts.Length);
            var byId = new Dictionary<Guid, Account>(accounts.Length);
            var captured = new Dictionary<Guid, Dictionary<DateOnly, decimal>>(accounts.Length);

            using var headerCmd = connection.CreateCommand();
            headerCmd.Transaction = transaction;
            var accountParams = accounts.Select((_, i) => "$a" + i.ToString(CultureInfo.InvariantCulture)).ToArray();
            for (var i = 0; i < accountParams.Length; i++)
                headerCmd.Parameters.AddWithValue(accountParams[i], accounts[i].Id.ToString("D"));
            var inClause = string.Join(',', accountParams);

            headerCmd.CommandText = $"SELECT a.account_id,a.opening_minor,a.native_code,c.decimal_places FROM Accounts a JOIN Currencies c ON c.code=a.native_code WHERE a.account_id IN ({inClause});";
            using (var header = headerCmd.ExecuteReader())
            {
                var lookup = accounts.ToDictionary(a => a.Id);
                while (header.Read())
                {
                    var id = ReadGuid(header.GetString(0));
                    var acc = lookup[id];
                    if (header.GetString(2) != acc.Currency.Code || header.GetInt32(3) != acc.Currency.DecimalPlaces)
                        throw Error(DocumentError.InvalidData, L.Get("MonetaFile.TheRegisteredAccountHasChangedReopenTheFile"));
                    var openMinor = header.GetInt64(1);
                    running[id] = openMinor;
                    openings[id] = ExactMoney.FromMinorUnits(openMinor, acc.Currency);
                    byId[id] = acc;
                    captured[id] = new Dictionary<DateOnly, decimal>(sortedDates.Length);
                }
            }

            if (running.Count != accounts.Length)
                throw Error(DocumentError.InvalidData, L.Get("MonetaFile.TheRegisteredAccountHasChangedReopenTheFile"));

            void FlushUpTo(ref int dateIndex, DateOnly beforeDateInclusive)
            {
                while (dateIndex < sortedDates.Length && sortedDates[dateIndex] <= beforeDateInclusive)
                {
                    var snapDate = sortedDates[dateIndex];
                    foreach (var acc in accounts)
                        captured[acc.Id][snapDate] = ExactMoney.FromMinorUnits(running[acc.Id], acc.Currency);
                    dateIndex++;
                }
            }

            var maxDate = sortedDates[^1];
            using var query = connection.CreateCommand();
            query.Transaction = transaction;
            for (var i = 0; i < accountParams.Length; i++)
                query.Parameters.AddWithValue(accountParams[i], accounts[i].Id.ToString("D"));
            query.Parameters.AddWithValue("$max", maxDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            query.CommandText = $"""
                SELECT account_id,date,direction,amount_minor,native_code
                FROM Transactions
                WHERE is_deleted=0 AND date<=$max AND account_id IN ({inClause})
                ORDER BY date,transaction_id;
                """;

            var nextDateIdx = 0;
            using (var reader = query.ExecuteReader())
            {
                while (reader.Read())
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var txDate = DateOnly.ParseExact(reader.GetString(1), "yyyy-MM-dd", CultureInfo.InvariantCulture);
                    if (nextDateIdx < sortedDates.Length && txDate > sortedDates[nextDateIdx])
                        FlushUpTo(ref nextDateIdx, txDate.AddDays(-1));

                    var accountId = ReadGuid(reader.GetString(0));
                    var acc = byId[accountId];
                    var direction = (TransactionDirection)reader.GetInt32(2);
                    var minor = reader.GetInt64(3);
                    if (!Enum.IsDefined(direction) || minor < 0 || reader.GetString(4) != acc.Currency.Code)
                        throw Error(DocumentError.Corrupt, L.Get("MonetaFile.ARecordedEntryHasAnInvalidCurrencyAmount"));
                    running[accountId] += direction == TransactionDirection.Debit ? -minor : minor;
                }
            }

            // Record all remaining snapshot dates with final accumulated balances.
            while (nextDateIdx < sortedDates.Length)
            {
                var snapDate = sortedDates[nextDateIdx];
                foreach (var acc in accounts)
                    captured[acc.Id][snapDate] = ExactMoney.FromMinorUnits(running[acc.Id], acc.Currency);
                nextDateIdx++;
            }

            var accountHistories = accounts
                .Select(acc => new NetWorthNativeAccountHistory(acc, labels[acc.Id], openings[acc.Id], captured[acc.Id]))
                .ToArray();
            return new NetWorthNativeHistory(sortedDates, accountHistories);
        }, cancellationToken);
    }
}
