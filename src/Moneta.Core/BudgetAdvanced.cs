namespace Moneta.Core;

public enum BudgetKind { Expense = 0, IncomeTarget = 1 }

public enum BudgetPeriodKind { Monthly = 0, Annual = 1, Custom = 2 }

/// <summary>
/// Controls how positive inflows recorded under an expense budget's categories are treated.
/// Because transactions do not carry a dedicated refund flag, <see cref="GrossExpenseOnly"/>
/// is the safe default matching <see cref="ReportContent.Budget"/>: ordinary income is never
/// silently reclassified as a refund.
/// </summary>
public enum BudgetCreditMode { GrossExpenseOnly = 0, TreatSameCategoryCreditsAsRefunds = 1 }

public enum BudgetAlertLevel
{
    None,
    Future,
    OnTrack,
    Approaching,
    Reached,
    Exceeded,
    IncomeShortfall,
    InsufficientData,
    ZeroTarget
}

public sealed record BudgetEvaluation(
    BudgetPlan Plan,
    Currency Currency,
    decimal Planned,
    decimal GrossActual,
    decimal RefundAmount,
    decimal NetActual,
    decimal? Remaining,
    decimal? Variance,
    decimal? Percent,
    decimal TimeProgressPercent,
    int MissingCount,
    bool HasPastDates,
    BudgetAlertLevel AlertLevel,
    decimal? TriggeredThreshold,
    IReadOnlyList<DateOnly> QuoteDates,
    IReadOnlyList<RateProvider> QuoteProviders,
    bool UsesFallback,
    IReadOnlyList<Guid> OverlappingBudgetIds)
{
    public bool IsOverrun => Plan.Kind == BudgetKind.Expense && NetActual > Planned;
    public decimal OverrunAmount => Plan.Kind == BudgetKind.Expense && MissingCount == 0 && NetActual > Planned
        ? RateConverter.Difference(NetActual, Planned)
        : 0m;
    public bool IsComplete => MissingCount == 0;
    public decimal SameCategoryCredits { get; init; }
}

public sealed record BudgetMonthlyCell(
    int Month,
    decimal Planned,
    decimal Actual,
    decimal? Remaining,
    decimal? Variance,
    decimal? Percent,
    int MissingCount,
    bool IsFuture);

public sealed record AnnualBudgetRow(
    BudgetPlan Plan,
    Currency Currency,
    IReadOnlyList<BudgetMonthlyCell> Months,
    decimal TotalPlanned,
    decimal TotalActual,
    decimal? TotalRemaining,
    decimal? TotalVariance,
    decimal? TotalPercent,
    int TotalMissing,
    BudgetAlertLevel AlertLevel);

public static class BudgetAllocation
{
    /// <summary>
    /// Splits an exact annual minor-unit envelope across 12 months so that the sum
    /// equals <paramref name="annualMinor"/> exactly at the native currency precision.
    /// Remainder units (0..11) are assigned deterministically to the earliest months.
    /// </summary>
    public static long[] SplitAnnualExact(long annualMinor)
    {
        if (annualMinor < 0) throw new ArgumentOutOfRangeException(nameof(annualMinor));
        var baseAmount = annualMinor / 12;
        var remainder = (int)(annualMinor % 12);
        var result = new long[12];
        for (var i = 0; i < 12; i++)
            result[i] = baseAmount + (i < remainder ? 1L : 0L);
        return result;
    }

    /// <summary>
    /// Builds an annual envelope from a constant monthly minor-unit amount.
    /// </summary>
    public static (long AnnualMinor, long[] MonthlyAllocations) ConstantMonthly(long monthlyMinor)
    {
        if (monthlyMinor < 0) throw new ArgumentOutOfRangeException(nameof(monthlyMinor));
        var annual = checked(monthlyMinor * 12);
        var result = new long[12];
        Array.Fill(result, monthlyMinor);
        return (annual, result);
    }

    /// <summary>
    /// Returns the exact minor-unit allocation for a specific 1-based month of an annual budget.
    /// </summary>
    public static long MonthPlannedMinor(BudgetPlan plan, int month)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(month, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(month, 12);
        if (plan.PeriodKind != BudgetPeriodKind.Annual) return plan.PlannedMinor;
        if (plan.MonthlyAllocationsMinor is { Count: 12 } allocs) return allocs[month - 1];
        return SplitAnnualExact(plan.PlannedMinor)[month - 1];
    }

    /// <summary>
    /// Creates an independent copy of a budget targeted at <paramref name="targetYear"/>
    /// without mutating the source plan or any historical data.
    /// </summary>
    public static BudgetPlan CopyToYear(BudgetPlan source, int targetYear)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (targetYear is < 1 or > 9999) throw new ArgumentOutOfRangeException(nameof(targetYear));
        DateOnly newStart;
        DateOnly? newEnd = null;
        if (source.PeriodKind == BudgetPeriodKind.Annual)
        {
            newStart = new DateOnly(targetYear, 1, 1);
        }
        else if (source.PeriodKind == BudgetPeriodKind.Monthly)
        {
            newStart = new DateOnly(targetYear, source.Month.Month, 1);
        }
        else
        {
            var startDay = Math.Min(source.Month.Day, DateTime.DaysInMonth(targetYear, source.Month.Month));
            newStart = new DateOnly(targetYear, source.Month.Month, startDay);
            var spanDays = source.End.DayNumber - source.Month.DayNumber;
            newEnd = DateOnly.FromDayNumber(Math.Min(DateOnly.MaxValue.DayNumber, newStart.DayNumber + spanDays));
        }

        return source with
        {
            Id = Guid.NewGuid(),
            Month = newStart,
            EndDate = newEnd,
            MonthlyAllocationsMinor = source.MonthlyAllocationsMinor is { } a ? a.ToArray() : null,
            AlertThresholds = source.AlertThresholds is { } t ? t.ToArray() : null
        };
    }

    /// <summary>
    /// Returns the elapsed percentage (0..100) of the budget period as of <paramref name="asOf"/>.
    /// </summary>
    public static decimal TimeProgressPercent(DateOnly start, DateOnly end, DateOnly asOf)
    {
        if (asOf < start) return 0m;
        if (asOf >= end) return 100m;
        var totalDays = end.DayNumber - start.DayNumber + 1;
        var elapsedDays = asOf.DayNumber - start.DayNumber + 1;
        return totalDays <= 0 ? 0m : Math.Round(elapsedDays * 100m / totalDays, 1, MidpointRounding.ToEven);
    }

    /// <summary>
    /// Evaluates a budget plan against a <see cref="ReportContent"/> covering its period and accounts.
    /// By default (<see cref="BudgetCreditMode.GrossExpenseOnly"/>), credits sharing an expense
    /// category are surfaced separately in <see cref="BudgetEvaluation.SameCategoryCredits"/> and
    /// never silently subtracted as refunds. Pass <see cref="BudgetCreditMode.TreatSameCategoryCreditsAsRefunds"/>
    /// only when all credits in the scope are explicitly known to be refunds.
    /// Consumption percentage is never artificially capped at 100%.
    /// </summary>
    public static BudgetEvaluation Evaluate(
        BudgetPlan plan,
        ReportContent report,
        DateOnly asOf,
        IReadOnlyDictionary<Guid, IReadOnlyList<Guid>>? overlaps = null,
        BudgetCreditMode creditMode = BudgetCreditMode.GrossExpenseOnly)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(report);
        var currency = report.Criteria.Target;
        var planned = ExactMoney.FromMinorUnits(plan.PlannedMinor, currency);
        var start = plan.Month;
        var end = plan.End;
        var hasPastDates = start <= asOf;
        var timePct = TimeProgressPercent(start, end, asOf);
        var accountSet = plan.Accounts.ToHashSet();
        var categorySet = plan.Categories.ToHashSet();

        var matched = report.Flows.Where(row =>
            row.Input.Date >= start &&
            row.Input.Date <= end &&
            row.Input.Date <= asOf &&
            accountSet.Contains(row.Subject.AccountId) &&
            ((row.Subject.CategoryId is { } root && categorySet.Contains(root)) ||
             (row.Subject.SubcategoryId is { } leaf && categorySet.Contains(leaf))))
            .ToArray();

        var grossIncome = new List<decimal>();
        var grossExpense = new List<decimal>();
        var missing = 0;
        var quoteDates = new SortedSet<DateOnly>();
        var quoteProviders = new SortedSet<RateProvider>();
        var usesFallback = false;

        foreach (var row in matched)
        {
            if (row.Converted is not { } value)
            {
                missing++;
                continue;
            }
            if (row.Input.FlowKind == HistoricalFlowKind.Income) grossIncome.Add(value);
            else grossExpense.Add(-value);

            if (report.QuoteFor(row) is { } quote)
            {
                quoteDates.Add(quote.EffectiveDate);
                quoteProviders.Add(quote.Provider);
                if (quote.FallbackFor is not null) usesFallback = true;
            }
        }

        var sumIncome = RateConverter.SumRounded(grossIncome, currency);
        var sumExpense = RateConverter.SumRounded(grossExpense, currency);

        decimal grossActual;
        decimal refundAmount;
        decimal netActual;
        decimal sameCategoryCredits = 0m;
        if (plan.Kind == BudgetKind.Expense)
        {
            grossActual = sumExpense;
            sameCategoryCredits = sumIncome;
            if (creditMode == BudgetCreditMode.TreatSameCategoryCreditsAsRefunds)
            {
                refundAmount = sumIncome;
                netActual = RateConverter.Difference(sumExpense, sumIncome);
            }
            else
            {
                refundAmount = 0m;
                netActual = sumExpense;
            }
        }
        else
        {
            grossActual = sumIncome;
            refundAmount = 0m;
            netActual = sumIncome;
        }

        decimal? remaining = missing == 0 && hasPastDates ? RateConverter.Difference(planned, netActual) : null;
        decimal? variance = missing == 0 && hasPastDates ? RateConverter.Difference(netActual, planned) : null;
        decimal? percent = null;
        if (planned > 0m && hasPastDates)
        {
            try { percent = RateConverter.Percentage(netActual, planned); }
            catch (OverflowException) { percent = null; }
        }

        var (alert, triggered) = ClassifyAlert(plan, planned, netActual, percent, missing, hasPastDates, asOf);
        var overlapping = overlaps is not null && overlaps.TryGetValue(plan.Id, out var list) ? list : [];

        return new(
            plan, currency, planned, grossActual, refundAmount, netActual,
            remaining, variance, percent, timePct, missing, hasPastDates,
            alert, triggered, quoteDates.ToArray(), quoteProviders.ToArray(), usesFallback, overlapping)
        {
            SameCategoryCredits = sameCategoryCredits
        };
    }

    public static AnnualBudgetRow EvaluateAnnual(BudgetPlan plan, ReportContent report, DateOnly asOf,
        BudgetCreditMode creditMode = BudgetCreditMode.GrossExpenseOnly)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(report);
        var currency = report.Criteria.Target;
        var accountSet = plan.Accounts.ToHashSet();
        var categorySet = plan.Categories.ToHashSet();
        var year = plan.Month.Year;

        var cells = new List<BudgetMonthlyCell>(12);
        var totalPlanned = 0m;
        var totalActual = 0m;
        var totalMissing = 0;

        for (var m = 1; m <= 12; m++)
        {
            var mStart = new DateOnly(year, m, 1);
            var mEnd = new DateOnly(year, m, DateTime.DaysInMonth(year, m));
            var isFuture = mStart > asOf;
            var plannedMinor = MonthPlannedMinor(plan, m);
            var planned = ExactMoney.FromMinorUnits(plannedMinor, currency);

            var matched = report.Flows.Where(row =>
                row.Input.Date >= mStart && row.Input.Date <= mEnd && row.Input.Date <= asOf &&
                accountSet.Contains(row.Subject.AccountId) &&
                ((row.Subject.CategoryId is { } root && categorySet.Contains(root)) ||
                 (row.Subject.SubcategoryId is { } leaf && categorySet.Contains(leaf))))
                .ToArray();

            var inc = new List<decimal>();
            var exp = new List<decimal>();
            var missing = 0;
            foreach (var row in matched)
            {
                if (row.Converted is not { } v) { missing++; continue; }
                if (row.Input.FlowKind == HistoricalFlowKind.Income) inc.Add(v);
                else exp.Add(-v);
            }
            var sInc = RateConverter.SumRounded(inc, currency);
            var sExp = RateConverter.SumRounded(exp, currency);
            var actual = plan.Kind == BudgetKind.Expense
                ? (creditMode == BudgetCreditMode.TreatSameCategoryCreditsAsRefunds ? RateConverter.Difference(sExp, sInc) : sExp)
                : sInc;

            decimal? rem = missing == 0 && !isFuture ? RateConverter.Difference(planned, actual) : null;
            decimal? varc = missing == 0 && !isFuture ? RateConverter.Difference(actual, planned) : null;
            decimal? pct = null;
            if (planned > 0m && !isFuture)
            {
                try { pct = RateConverter.Percentage(actual, planned); }
                catch (OverflowException) { pct = null; }
            }

            cells.Add(new(m, planned, actual, rem, varc, pct, missing, isFuture));
            totalPlanned = RateConverter.SumRounded([totalPlanned, planned], currency);
            totalActual = RateConverter.SumRounded([totalActual, actual], currency);
            totalMissing += missing;
        }

        var hasPast = new DateOnly(year, 1, 1) <= asOf;
        decimal? totalRem = totalMissing == 0 && hasPast ? RateConverter.Difference(totalPlanned, totalActual) : null;
        decimal? totalVar = totalMissing == 0 && hasPast ? RateConverter.Difference(totalActual, totalPlanned) : null;
        decimal? totalPct = null;
        if (totalPlanned > 0m && hasPast)
        {
            try { totalPct = RateConverter.Percentage(totalActual, totalPlanned); }
            catch (OverflowException) { totalPct = null; }
        }
        var (alert, _) = ClassifyAlert(plan, totalPlanned, totalActual, totalPct, totalMissing, hasPast, asOf);
        return new(plan, currency, cells.AsReadOnly(), totalPlanned, totalActual, totalRem, totalVar, totalPct, totalMissing, alert);
    }

    private static (BudgetAlertLevel Level, decimal? Triggered) ClassifyAlert(
        BudgetPlan plan, decimal planned, decimal netActual, decimal? percent,
        int missing, bool hasPastDates, DateOnly asOf)
    {
        if (!hasPastDates) return (BudgetAlertLevel.Future, null);
        if (planned == 0m) return (missing > 0 ? BudgetAlertLevel.InsufficientData : BudgetAlertLevel.ZeroTarget, null);
        if (!plan.AlertsEnabled)
            return missing > 0 ? (BudgetAlertLevel.InsufficientData, null) : (BudgetAlertLevel.None, null);

        if (plan.Kind == BudgetKind.IncomeTarget)
        {
            if (missing > 0) return (BudgetAlertLevel.InsufficientData, null);
            if (netActual >= planned) return (BudgetAlertLevel.Reached, 100m);
            return asOf > plan.End || percent < 100m ? (BudgetAlertLevel.IncomeShortfall, null) : (BudgetAlertLevel.OnTrack, null);
        }

        // Expense budget alerts
        if (missing > 0)
        {
            // Even with missing rates, an already-confirmed overrun is flagged clearly.
            if (netActual > planned) return (BudgetAlertLevel.Exceeded, 100m);
            return (BudgetAlertLevel.InsufficientData, null);
        }

        if (netActual > planned) return (BudgetAlertLevel.Exceeded, 100m);
        if (netActual == planned) return (BudgetAlertLevel.Reached, 100m);

        var thresholds = plan.EffectiveThresholds.Where(t => t < 100m).OrderDescending().ToArray();
        if (percent is { } pct)
        {
            foreach (var threshold in thresholds)
            {
                if (pct >= threshold) return (BudgetAlertLevel.Approaching, threshold);
            }
        }
        return (BudgetAlertLevel.OnTrack, null);
    }
}

public static class BudgetOverlap
{
    /// <summary>
    /// Detects overlapping budgets that share at least one account, overlapping dates,
    /// and an intersecting category/subcategory tree. Overlapping budgets must never be
    /// summed as independent consumptions.
    /// </summary>
    public static IReadOnlyDictionary<Guid, IReadOnlyList<Guid>> Detect(
        IReadOnlyList<BudgetPlan> plans,
        IReadOnlyList<LedgerCategory> categories)
    {
        var children = categories.Where(c => c.ParentId.HasValue)
            .ToLookup(c => c.ParentId!.Value, c => c.Id);
        var expanded = plans.ToDictionary(
            p => p.Id,
            p =>
            {
                var set = new HashSet<Guid>(p.Categories);
                foreach (var id in p.Categories)
                    foreach (var child in children[id])
                        set.Add(child);
                return set;
            });
        var accounts = plans.ToDictionary(p => p.Id, p => p.Accounts.ToHashSet());
        var result = new Dictionary<Guid, List<Guid>>();

        for (var i = 0; i < plans.Count; i++)
        {
            var a = plans[i];
            for (var j = i + 1; j < plans.Count; j++)
            {
                var b = plans[j];
                if (a.Kind != b.Kind) continue;
                if (a.End < b.Month || b.End < a.Month) continue;
                if (!accounts[a.Id].Overlaps(accounts[b.Id])) continue;
                if (!expanded[a.Id].Overlaps(expanded[b.Id])) continue;

                if (!result.TryGetValue(a.Id, out var la)) result[a.Id] = la = [];
                if (!result.TryGetValue(b.Id, out var lb)) result[b.Id] = lb = [];
                la.Add(b.Id);
                lb.Add(a.Id);
            }
        }

        return result.ToDictionary(k => k.Key, v => (IReadOnlyList<Guid>)v.Value.AsReadOnly());
    }
}
