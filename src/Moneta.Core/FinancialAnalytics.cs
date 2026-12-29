namespace Moneta.Core;

public enum ReportPeriodPreset { Month, Quarter, Year, Last12Months, Custom }

public enum ReportComparisonMode { None, PreviousPeriod, PreviousYear }

public sealed record PeriodRange(DateOnly Start, DateOnly End)
{
    public static PeriodRange ForPreset(DateOnly anchor, ReportPeriodPreset preset) => preset switch
    {
        ReportPeriodPreset.Month => new(
            new(anchor.Year, anchor.Month, 1),
            new(anchor.Year, anchor.Month, DateTime.DaysInMonth(anchor.Year, anchor.Month))),
        ReportPeriodPreset.Quarter => QuarterBounds(anchor),
        ReportPeriodPreset.Year => new(new(anchor.Year, 1, 1), new(anchor.Year, 12, 31)),
        ReportPeriodPreset.Last12Months => Last12Bounds(anchor),
        _ => new(anchor, anchor)
    };

    public static PeriodRange? ForComparison(DateOnly start, DateOnly end, ReportComparisonMode mode)
    {
        if (mode == ReportComparisonMode.None || end < start) return null;
        if (mode == ReportComparisonMode.PreviousYear)
        {
            if (start.Year <= 1 || end.Year <= 1) return null;
            var prevStart = start.AddYears(-1);
            var prevEnd = end.AddYears(-1);
            if (start.Day == 1 && end.Month == 2 && end.Day == DateTime.DaysInMonth(end.Year, 2))
                prevEnd = new DateOnly(prevEnd.Year, 2, DateTime.DaysInMonth(prevEnd.Year, 2));
            return new(prevStart, prevEnd);
        }

        // Exact full-month / quarter / year shift when boundaries align with calendar months; otherwise equal day-count shift.
        var lastDayOfEnd = DateTime.DaysInMonth(end.Year, end.Month);
        if (start.Day == 1 && end.Day == lastDayOfEnd)
        {
            if (start == DateOnly.MinValue) return null;
            var months = (end.Year - start.Year) * 12 + (end.Month - start.Month) + 1;
            var prevEnd = start.AddDays(-1);
            var prevEndTotalMonths = (prevEnd.Year - 1) * 12 + (prevEnd.Month - 1);
            if (prevEndTotalMonths < months - 1) return null;
            var prevStart = new DateOnly(prevEnd.Year, prevEnd.Month, 1).AddMonths(-(months - 1));
            return new(prevStart, prevEnd);
        }
        var days = end.DayNumber - start.DayNumber + 1;
        if (start.DayNumber - days < 0) return null;
        return new(start.AddDays(-days), start.AddDays(-1));
    }

    private static PeriodRange QuarterBounds(DateOnly anchor)
    {
        var firstMonth = (anchor.Month - 1) / 3 * 3 + 1;
        var lastMonth = firstMonth + 2;
        return new(new(anchor.Year, firstMonth, 1), new(anchor.Year, lastMonth, DateTime.DaysInMonth(anchor.Year, lastMonth)));
    }

    private static PeriodRange Last12Bounds(DateOnly anchor)
    {
        var end = new DateOnly(anchor.Year, anchor.Month, DateTime.DaysInMonth(anchor.Year, anchor.Month));
        var start = new DateOnly(end.Year, end.Month, 1).AddMonths(-11);
        return new(start, end);
    }
}

public sealed record ComparisonDelta(
    decimal? Current,
    decimal? Previous,
    decimal? Absolute,
    decimal? Percent,
    bool IsIncomplete)
{
    public static ComparisonDelta Compute(decimal? current, decimal? previous, bool incomplete = false)
    {
        if (current is not { } cur || previous is not { } prev)
            return new(current, previous, null, null, true);
        var abs = RateConverter.Difference(cur, prev);
        decimal? pct = null;
        if (prev > 0m)
        {
            try { pct = RateConverter.Percentage(abs, prev); }
            catch (OverflowException) { pct = null; }
        }
        return new(cur, prev, abs, pct, incomplete);
    }
}

public sealed record FinancialIndicators(
    Currency Target,
    decimal Income,
    decimal Expenses,
    decimal NetSavings,
    decimal? SavingsRate,
    decimal? MonthlyAverageIncome,
    decimal? MonthlyAverageExpenses,
    decimal? MonthlyAverageNetSavings,
    decimal? TotalAssets,
    decimal? TotalLiabilities,
    decimal? NetWorth,
    int ElapsedMonths,
    bool FlowsComplete,
    bool BalancesComplete,
    bool PeriodIncomplete,
    int MissingFlowCount,
    int MissingBalanceCount)
{
    public static FinancialIndicators Compute(ReportContent content, DateOnly observedThrough)
    {
        var target = content.Criteria.Target;
        var totals = content.Totals();
        var flowsComplete = totals.Complete;
        var periodIncomplete = content.Criteria.Through > observedThrough;
        var effectiveEnd = periodIncomplete ? observedThrough : content.Criteria.Through;

        int elapsedMonths = 0;
        if (effectiveEnd >= content.Criteria.From)
        {
            elapsedMonths = (effectiveEnd.Year - content.Criteria.From.Year) * 12 +
                            (effectiveEnd.Month - content.Criteria.From.Month) + 1;
        }

        decimal? netSavings = totals.Net;
        decimal? savingsRate = null;
        // Savings rate is only mathematically meaningful when flows are complete and income > 0.
        if (flowsComplete && totals.Income > 0m)
        {
            try { savingsRate = RateConverter.Percentage(totals.Net, totals.Income); }
            catch (OverflowException) { savingsRate = null; }
        }

        decimal? avgIncome = elapsedMonths > 0 ? RateConverter.Average(totals.Income, elapsedMonths, target) : null;
        decimal? avgExpenses = elapsedMonths > 0 ? RateConverter.Average(totals.Expense, elapsedMonths, target) : null;
        decimal? avgNet = elapsedMonths > 0 && flowsComplete ? RateConverter.Average(totals.Net, elapsedMonths, target) : null;

        var missingBalances = content.Balances.Count(line => !line.Converted.HasValue);
        var balancesComplete = content.Balances.Count > 0 && missingBalances == 0;
        decimal? totalAssets = null;
        decimal? totalLiabilities = null;
        decimal? netWorth = null;
        if (balancesComplete)
        {
            totalAssets = RateConverter.SumRounded(content.Balances.Where(l => l.Converted!.Value > 0m).Select(l => l.Converted!.Value), target);
            totalLiabilities = RateConverter.SumRounded(content.Balances.Where(l => l.Converted!.Value < 0m).Select(l => l.Converted!.Value), target);
            netWorth = RateConverter.SumRounded(content.Balances.Select(l => l.Converted!.Value), target);
        }

        return new(
            Target: target,
            Income: totals.Income,
            Expenses: totals.Expense,
            NetSavings: netSavings ?? 0m,
            SavingsRate: savingsRate,
            MonthlyAverageIncome: avgIncome,
            MonthlyAverageExpenses: avgExpenses,
            MonthlyAverageNetSavings: avgNet,
            TotalAssets: totalAssets,
            TotalLiabilities: totalLiabilities,
            NetWorth: netWorth,
            ElapsedMonths: elapsedMonths,
            FlowsComplete: flowsComplete,
            BalancesComplete: balancesComplete,
            PeriodIncomplete: periodIncomplete,
            MissingFlowCount: totals.Missing,
            MissingBalanceCount: missingBalances);
    }
}

public sealed record CumulativeFlowPoint(DateOnly Month, decimal PeriodNet, decimal CumulativeNet, bool Complete);

public sealed record AssetCurrencyBreakdown(string CurrencyCode, decimal NativeTotal, decimal? ConvertedTotal, int AccountCount, bool Complete);

public sealed record NetWorthNativeAccountHistory(
    Account Account,
    string Label,
    decimal OpeningBalance,
    IReadOnlyDictionary<DateOnly, decimal> BalancesByDate);

public sealed record NetWorthNativeHistory(
    IReadOnlyList<DateOnly> Dates,
    IReadOnlyList<NetWorthNativeAccountHistory> Accounts);

public sealed record NetWorthAccountPoint(
    Guid AccountId,
    string AccountName,
    string CurrencyCode,
    decimal NativeBalance,
    decimal? ConvertedBalance,
    HistoricalQuotation? Quotation,
    HistoricalFailure? Failure,
    string? Detail);

public sealed record NetWorthPoint(
    DateOnly Date,
    IReadOnlyList<NetWorthAccountPoint> Accounts,
    decimal? Assets,
    decimal? Liabilities,
    decimal? NetWorth,
    IReadOnlyList<string> MissingCurrencies,
    bool UsesPriorQuote,
    bool UsesFallback)
{
    public decimal? Investments { get; init; } = 0;
    public decimal? LiquidAssets { get; init; }
    public int MissingInvestmentCount { get; init; }
    public IReadOnlyList<NetWorthPortfolioPoint> Portfolios { get; init; } = [];
    public bool IsComplete => NetWorth.HasValue;
}

public sealed record NetWorthPortfolioPoint(Guid PortfolioId, string Name, decimal? Value);

/// <summary>
/// Decomposition of net-worth change between StartDate and EndDate into:
/// FlowEffect = sum((B_end - B_start) * R_end)
/// FxEffect   = sum(B_start * (R_end - R_start))
/// RoundingResidual = (EndNetWorth - StartNetWorth) - (FlowEffect + FxEffect).
/// Only computed when BOTH endpoints are 100% valued with admissible historical quotations.
/// </summary>
public sealed record FxDecomposition(
    DateOnly StartDate,
    DateOnly EndDate,
    Currency Target,
    decimal StartNetWorth,
    decimal EndNetWorth,
    decimal TotalChange,
    decimal FlowEffect,
    decimal FxEffect,
    decimal RoundingResidual,
    int AccountCount);

public sealed record NetWorthSeries(
    Currency Target,
    IReadOnlyList<NetWorthPoint> Points,
    FxDecomposition? Decomposition,
    IReadOnlyList<string> MissingCurrencies,
    IReadOnlyList<AssetCurrencyBreakdown> LatestCurrencyBreakdown)
{
    public bool HasMissingPoints => Points.Any(p => !p.IsComplete);
    public NetWorthPoint? Latest => Points.Count > 0 ? Points[^1] : null;
    public NetWorthPoint? Earliest => Points.Count > 0 ? Points[0] : null;

    public static DateOnly[] BuildSnapshotDates(DateOnly from, DateOnly through, DateOnly observedThrough, int maxPoints = 120)
    {
        if (through < from || from == default) return [];
        var end = through > observedThrough ? observedThrough : through;
        if (end < from) return [];

        var totalDays = end.DayNumber - from.DayNumber;
        var dates = new SortedSet<DateOnly> { from, end };

        if (totalDays <= 31)
        {
            // Daily snapshots up to a month (capped cleanly).
            for (var d = from; d <= end && dates.Count < maxPoints; d = d.AddDays(1))
                dates.Add(d);
        }
        else if (totalDays <= 120)
        {
            // Weekly checkpoints for 1–4 month spans.
            for (var d = from.AddDays(7); d < end && dates.Count < maxPoints; d = d.AddDays(7))
                dates.Add(d);
        }
        else
        {
            // Month-end checkpoints for multi-month / annual / multi-year spans.
            var cursor = new DateOnly(from.Year, from.Month, 1);
            while (cursor <= end && dates.Count < maxPoints)
            {
                var monthEnd = new DateOnly(cursor.Year, cursor.Month, DateTime.DaysInMonth(cursor.Year, cursor.Month));
                if (monthEnd >= from && monthEnd <= end) dates.Add(monthEnd);
                if (cursor.Year == 9999 && cursor.Month == 12) break;
                cursor = cursor.AddMonths(1);
            }
        }

        // If still over maxPoints (e.g. very long multi-year span), stride deterministically while preserving endpoints.
        var list = dates.ToList();
        if (list.Count <= maxPoints) return list.ToArray();
        var sampled = new SortedSet<DateOnly> { list[0], list[^1] };
        var step = (double)(list.Count - 1) / (maxPoints - 1);
        for (var i = 1; i < maxPoints - 1; i++)
            sampled.Add(list[(int)Math.Round(i * step)]);
        return sampled.ToArray();
    }

    public static IReadOnlyList<CumulativeFlowPoint> BuildCumulativeCashFlow(ReportContent content)
    {
        var monthly = content.Group(ReportGrouping.Month);
        var points = new List<CumulativeFlowPoint>(monthly.Count);
        var running = 0m;
        var allComplete = true;
        foreach (var group in monthly)
        {
            if (!DateOnly.TryParseExact(group.Key + "-01", "yyyy-MM-dd",
                    System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var month))
                continue;
            var complete = group.Total.Complete;
            if (!complete) allComplete = false;
            running = RateConverter.SumRounded([running, group.Total.Net], content.Criteria.Target);
            points.Add(new(month, group.Total.Net, running, allComplete && complete));
        }
        return points.AsReadOnly();
    }

    public static FxDecomposition? ComputeDecomposition(NetWorthPoint? start, NetWorthPoint? end, Currency target)
    {
        if (start is null || end is null || !start.IsComplete || !end.IsComplete || start.Date >= end.Date)
            return null;
        if (start.Accounts.Count == 0 || start.Accounts.Count != end.Accounts.Count)
            return null;
        var endByAccount = end.Accounts.ToDictionary(a => a.AccountId);
        var tuples = new List<(decimal StartNative, decimal EndNative, HistoricalQuotation? StartQuote, HistoricalQuotation? EndQuote)>(start.Accounts.Count);
        foreach (var a0 in start.Accounts)
        {
            if (!endByAccount.TryGetValue(a0.AccountId, out var a1) || a0.CurrencyCode != a1.CurrencyCode)
                return null;
            tuples.Add((a0.NativeBalance, a1.NativeBalance, a0.Quotation, a1.Quotation));
        }

        try
        {
            var (flowEffect, fxEffect) = RateConverter.DecomposeNetWorthChange(tuples, target);
            var totalChange = RateConverter.Difference(end.NetWorth!.Value, start.NetWorth!.Value);
            var sumEffects = RateConverter.SumRounded([flowEffect, fxEffect], target);
            var residual = RateConverter.Difference(totalChange, sumEffects);
            return new(start.Date, end.Date, target, start.NetWorth.Value, end.NetWorth.Value,
                totalChange, flowEffect, fxEffect, residual, tuples.Count);
        }
        catch (OverflowException) { return null; }
    }
}

public sealed class NetWorthEngine(HistoricalValuation valuation)
{
    public async Task<NetWorthSeries> ComputeAsync(
        NetWorthNativeHistory history,
        Currency target,
        RateProvider defaultProvider,
        IReadOnlyDictionary<string, RatePairPreference>? preferences,
        HistoricalRateAccess access,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(history);
        ArgumentNullException.ThrowIfNull(target);
        if (history.Dates.Count == 0 || history.Accounts.Count == 0)
            return new(target, [], null, [], []);

        // Deduplicate all (Date, SourceCurrency) pairs into a SINGLE batch call — never N*P network queries.
        var inputs = new List<HistoricalInput>();
        var keyIndex = new Dictionary<(DateOnly Date, string Code), int>();
        var perPointKeys = new List<(DateOnly Date, NetWorthNativeAccountHistory Account, int BatchIdx)>(history.Dates.Count * history.Accounts.Count);
        foreach (var date in history.Dates)
        {
            foreach (var account in history.Accounts)
            {
                var native = account.BalancesByDate.GetValueOrDefault(date, account.OpeningBalance);
                var key = (date, account.Account.Currency.Code);
                // Use unit amount 1m? No — pass exact native balance for each unique (date, account) or evaluate per account directly.
                // Actually HistoricalValuation deduplicates publications by (Bank, Date) internally!
                // So passing one Conversion input per (date, account) deduplicates ALL HTTP/cache reads cleanly while keeping exact rounding per account.
                var idx = inputs.Count;
                inputs.Add(new(HistoricalUse.Conversion, date, native, account.Account.Currency.Code));
                keyIndex.TryAdd(key, idx);
                perPointKeys.Add((date, account, idx));
            }
        }

        var results = await valuation.ValueBatchAsync(
            inputs, target, defaultProvider, access, HistoricalValuation.MaximumBatchSize, cancellationToken, preferences)
            .ConfigureAwait(false);

        var points = new List<NetWorthPoint>(history.Dates.Count);
        var allMissingCurrencies = new SortedSet<string>(StringComparer.Ordinal);
        var accountCount = history.Accounts.Count;
        for (var d = 0; d < history.Dates.Count; d++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var date = history.Dates[d];
            var accountPoints = new List<NetWorthAccountPoint>(accountCount);
            var missing = new SortedSet<string>(StringComparer.Ordinal);
            var usesPrior = false;
            var usesFallback = false;
            var offset = d * accountCount;

            for (var a = 0; a < accountCount; a++)
            {
                var (_, account, idx) = perPointKeys[offset + a];
                var result = results[idx];
                var quote = result.Proof?.Quotation;
                if (quote is not null)
                {
                    if (quote.EffectiveDate < date) usesPrior = true;
                    if (quote.FallbackFor is not null) usesFallback = true;
                }
                if (result.Proof is null)
                {
                    missing.Add(account.Account.Currency.Code);
                    allMissingCurrencies.Add(account.Account.Currency.Code);
                }
                accountPoints.Add(new(
                    account.Account.Id,
                    account.Label,
                    account.Account.Currency.Code,
                    result.Input.NativeAmount,
                    result.Proof?.Value,
                    quote,
                    result.Failure,
                    result.Detail));
            }

            decimal? assets = null, liabilities = null, netWorth = null;
            if (missing.Count == 0)
            {
                assets = RateConverter.SumRounded(accountPoints.Where(p => p.ConvertedBalance!.Value > 0m).Select(p => p.ConvertedBalance!.Value), target);
                liabilities = RateConverter.SumRounded(accountPoints.Where(p => p.ConvertedBalance!.Value < 0m).Select(p => p.ConvertedBalance!.Value), target);
                netWorth = RateConverter.SumRounded(accountPoints.Select(p => p.ConvertedBalance!.Value), target);
            }
            points.Add(new(date, accountPoints.AsReadOnly(), assets, liabilities, netWorth, missing.ToArray(), usesPrior, usesFallback));
        }

        var decomposition = points.Count >= 2
            ? NetWorthSeries.ComputeDecomposition(points[0], points[^1], target)
            : null;

        var currencyBreakdown = points.Count == 0
            ? []
            : points[^1].Accounts
                .GroupBy(a => a.CurrencyCode, StringComparer.Ordinal)
                .OrderBy(g => g.Key, StringComparer.Ordinal)
                .Select(g =>
                {
                    var complete = g.All(a => a.ConvertedBalance.HasValue);
                    var nativeTotal = RateConverter.SumRounded(g.Select(a => a.NativeBalance),
                        history.Accounts.First(h => h.Account.Currency.Code == g.Key).Account.Currency);
                    decimal? converted = complete
                        ? RateConverter.SumRounded(g.Select(a => a.ConvertedBalance!.Value), target)
                        : null;
                    return new AssetCurrencyBreakdown(g.Key, nativeTotal, converted, g.Count(), complete);
                })
                .ToArray();

        return new(target, points.AsReadOnly(), decomposition, allMissingCurrencies.ToArray(), currencyBreakdown);
    }
}
