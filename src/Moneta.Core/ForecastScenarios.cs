namespace Moneta.Core;

public enum ForecastHorizon { Days30, Days90, Months6, Months12, Custom }

public enum ForecastSourceMode { ScheduledOnly, BudgetAssumptions, Combined }

public enum ForecastFxMode { NativeOnly, LatestOfficialHypothesis, ManualRateHypothesis }

public sealed record ScenarioOneOff(
    DateOnly Date,
    string Label,
    decimal Amount,
    string CurrencyCode,
    bool IsIncome);

public sealed record ScenarioDefinition(
    string Name,
    decimal IncomeDeltaPercent = 0m,
    decimal ExpenseDeltaPercent = 0m,
    IReadOnlyList<ScenarioOneOff>? OneOffItems = null,
    IReadOnlyDictionary<string, decimal>? ManualRatesToTarget = null,
    LoanTerms? ExtraLoan = null,
    EarlyRepaymentSpec? EarlyRepayment = null)
{
    public static ScenarioDefinition Baseline { get; } = new("Baseline");
}

public sealed record CashFlowProjectionPoint(
    DateOnly Date,
    IReadOnlyDictionary<string, decimal> NativeBalancesByCurrency,
    decimal? ConsolidatedBalance,
    bool IsDeficit,
    string EventsSummary,
    bool UsesHypotheticalFx);

public sealed record CashFlowProjectionResult(
    DateOnly StartDate,
    DateOnly EndDate,
    Currency Target,
    ForecastSourceMode SourceMode,
    ForecastFxMode FxMode,
    IReadOnlyList<CashFlowProjectionPoint> Points,
    DateOnly? FirstDeficitDate,
    decimal? MinimumBalance,
    decimal? FinalBalance,
    string FxAssumptionNote,
    IReadOnlyList<string> OverlapWarnings,
    IReadOnlyList<string> MissingCurrencies);

public sealed record ScenarioComparison(
    CashFlowProjectionResult Baseline,
    CashFlowProjectionResult Modified,
    decimal? FinalBalanceDelta,
    decimal? MinimumBalanceDelta,
    bool DeficitIntroduced,
    bool DeficitResolved);

public sealed class CashFlowProjectionEngine
{
    /// <summary>
    /// Computes the end date for a preset horizon starting from <paramref name="start"/>.
    /// </summary>
    public static DateOnly HorizonEnd(DateOnly start, ForecastHorizon horizon, DateOnly? customEnd = null) => horizon switch
    {
        ForecastHorizon.Days30 => start.AddDays(30),
        ForecastHorizon.Days90 => start.AddDays(90),
        ForecastHorizon.Months6 => start.AddMonths(6),
        ForecastHorizon.Months12 => start.AddMonths(12),
        ForecastHorizon.Custom => customEnd is { } c && c >= start ? c : start.AddDays(30),
        _ => start.AddDays(30)
    };

    /// <summary>
    /// Projects chronological cash-flow balances from starting native balances,
    /// scheduled forecast rows, optional budget assumptions (with double-counting guard),
    /// and an optional isolated what-if scenario. Never mutates real accounts or ledger data.
    /// </summary>
    public static CashFlowProjectionResult Project(
        DateOnly startDate,
        DateOnly endDate,
        Currency target,
        IReadOnlyDictionary<string, decimal> startingBalancesByCurrency,
        IReadOnlyList<Currency> currencies,
        IReadOnlyList<ForecastRow> scheduledRows,
        IReadOnlyList<BudgetPlan> budgets,
        IReadOnlyList<LedgerCategory> categories,
        ForecastSourceMode sourceMode,
        ForecastFxMode fxMode,
        IReadOnlyDictionary<string, decimal>? hypotheticalRatesToTarget = null,
        IReadOnlyDictionary<string, DateOnly>? officialQuoteDates = null,
        ScenarioDefinition? scenario = null,
        IReadOnlyList<Guid>? selectedAccountIds = null)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (endDate < startDate) endDate = startDate;
        var byCode = currencies.ToDictionary(c => c.Code, StringComparer.Ordinal);
        var activeScenario = scenario ?? ScenarioDefinition.Baseline;
        var incomeFactor = 1m + activeScenario.IncomeDeltaPercent / 100m;
        var expenseFactor = 1m + activeScenario.ExpenseDeltaPercent / 100m;
        if (incomeFactor < 0m) incomeFactor = 0m;
        if (expenseFactor < 0m) expenseFactor = 0m;

        var rateMap = activeScenario.ManualRatesToTarget is { Count: > 0 }
            ? activeScenario.ManualRatesToTarget
            : hypotheticalRatesToTarget;

        var usesHypotheticalFx = fxMode != ForecastFxMode.NativeOnly || (rateMap is { Count: > 0 });
        var events = new List<(DateOnly Date, string Currency, decimal SignedDelta, string Label)>();
        var overlapWarnings = new List<string>();
        var accountScope = selectedAccountIds is { Count: > 0 } ? selectedAccountIds.ToHashSet() : null;

        // 1. Scheduled transactions (excluded if BudgetAssumptions only)
        var scheduledByMonthCategory = new Dictionary<(int Year, int Month, string Currency), decimal>();
        if (sourceMode is ForecastSourceMode.ScheduledOnly or ForecastSourceMode.Combined)
        {
            foreach (var row in scheduledRows)
            {
                if (row.Date < startDate || row.Date > endDate) continue;
                if (row.Status is ForecastValuation.Transfer or ForecastValuation.Draft) continue;
                var amt = row.IsIncome ? row.Native * incomeFactor : -row.Native * expenseFactor;
                var cur = byCode.GetValueOrDefault(row.Currency, target);
                amt = Math.Round(amt, cur.DecimalPlaces, MidpointRounding.ToEven);
                events.Add((row.Date, row.Currency, amt, row.Label));

                var mKey = (row.Date.Year, row.Date.Month, row.Currency);
                var absAmt = Math.Abs(amt);
                scheduledByMonthCategory[mKey] = scheduledByMonthCategory.GetValueOrDefault(mKey) + absAmt;
            }
        }

        // 2. Budget assumptions (excluded if ScheduledOnly)
        if (sourceMode is ForecastSourceMode.BudgetAssumptions or ForecastSourceMode.Combined)
        {
            var overlaps = BudgetOverlap.Detect(budgets, categories);
            if (overlaps.Count > 0)
            {
                overlapWarnings.Add(L.Get("Forecast.BudgetOverlapWarning"));
            }

            var usedCombinedKeys = new HashSet<(int Year, int Month, string Currency)>();
            foreach (var budget in budgets)
            {
                if (accountScope is not null && !budget.Accounts.Any(accountScope.Contains)) continue;
                var bCur = byCode.GetValueOrDefault(budget.CurrencyCode, target);
                var cursor = new DateOnly(startDate.Year, startDate.Month, 1);
                var endMonth = new DateOnly(endDate.Year, endDate.Month, 1);
                while (cursor <= endMonth)
                {
                    var mStart = cursor;
                    var mEnd = new DateOnly(cursor.Year, cursor.Month, DateTime.DaysInMonth(cursor.Year, cursor.Month));
                    if (mEnd >= budget.Month && mStart <= budget.End)
                    {
                        var eventDate = mEnd > endDate ? endDate : (mEnd < startDate ? startDate : mEnd);
                        decimal planned;
                        if (budget.PeriodKind == BudgetPeriodKind.Annual)
                            planned = ExactMoney.FromMinorUnits(BudgetAllocation.MonthPlannedMinor(budget, cursor.Month), bCur);
                        else if (budget.PeriodKind == BudgetPeriodKind.Monthly)
                            planned = ExactMoney.FromMinorUnits(budget.PlannedMinor, bCur);
                        else
                        {
                            var months = Math.Max(1, (budget.End.Year - budget.Month.Year) * 12 + budget.End.Month - budget.Month.Month + 1);
                            planned = Math.Round(ExactMoney.FromMinorUnits(budget.PlannedMinor, bCur) / months, bCur.DecimalPlaces, MidpointRounding.ToEven);
                        }

                        var factor = budget.Kind == BudgetKind.IncomeTarget ? incomeFactor : expenseFactor;
                        planned = Math.Round(planned * factor, bCur.DecimalPlaces, MidpointRounding.ToEven);

                        if (sourceMode == ForecastSourceMode.Combined)
                        {
                            var mKey = (cursor.Year, cursor.Month, budget.CurrencyCode);
                            var scheduledAmt = scheduledByMonthCategory.GetValueOrDefault(mKey);
                            if (scheduledAmt > 0m && !usedCombinedKeys.Contains(mKey))
                            {
                                // Avoid double counting: keep only residual budget above already scheduled amount.
                                var residual = Math.Max(0m, planned - scheduledAmt);
                                usedCombinedKeys.Add(mKey);
                                overlapWarnings.Add(L.Format("Forecast.CombinedOverlapAdjusted",
                                    budget.Name, cursor.ToString("MM/yyyy")));
                                planned = residual;
                            }
                        }

                        if (planned > 0m)
                        {
                            var signed = budget.Kind == BudgetKind.IncomeTarget ? planned : -planned;
                            events.Add((eventDate, budget.CurrencyCode, signed, budget.Name));
                        }
                    }
                    if (cursor.Year == 9999 && cursor.Month == 12) break;
                    cursor = cursor.AddMonths(1);
                }
            }
        }

        // 3. One-off scenario events
        if (activeScenario.OneOffItems is { Count: > 0 } oneOffs)
        {
            foreach (var item in oneOffs)
            {
                if (item.Date < startDate || item.Date > endDate) continue;
                var signed = item.IsIncome ? item.Amount : -item.Amount;
                events.Add((item.Date, item.CurrencyCode, signed, item.Label));
            }
        }

        // 4. Optional simulated new loan
        if (activeScenario.ExtraLoan is { } loan)
        {
            var loanCur = byCode.GetValueOrDefault(loan.CurrencyCode, target);
            var schedule = LoanCalculator.Compute(loan, loanCur);
            if (loan.StartDate >= startDate && loan.StartDate <= endDate)
            {
                events.Add((loan.StartDate, loan.CurrencyCode, ExactMoney.FromMinorUnits(loan.PrincipalMinor, loanCur),
                    loan.Name));
            }
            if (activeScenario.EarlyRepayment is { } er)
            {
                var comparison = LoanCalculator.CompareEarlyRepayment(loan, loanCur, er);
                foreach (var row in comparison.After.Rows)
                {
                    if (row.Date >= startDate && row.Date <= endDate)
                        events.Add((row.Date, loan.CurrencyCode, -row.TotalPayment, loan.Name));
                }
            }
            else
            {
                foreach (var row in schedule.Rows)
                {
                    if (row.Date >= startDate && row.Date <= endDate)
                        events.Add((row.Date, loan.CurrencyCode, -row.TotalPayment, loan.Name));
                }
            }
        }

        // Build chronological points
        var balances = new Dictionary<string, decimal>(startingBalancesByCurrency, StringComparer.Ordinal);
        var missingCurrencies = new SortedSet<string>(StringComparer.Ordinal);
        var points = new List<CashFlowProjectionPoint>();

        decimal? Consolidate(IReadOnlyDictionary<string, decimal> map)
        {
            if (map.Count == 0) return 0m;
            if (fxMode == ForecastFxMode.NativeOnly)
            {
                if (map.Keys.All(k => k == target.Code))
                    return map.GetValueOrDefault(target.Code);
                foreach (var k in map.Keys.Where(k => k != target.Code))
                    missingCurrencies.Add(k);
                return null;
            }

            var sum = 0m;
            foreach (var (code, amount) in map)
            {
                if (code == target.Code)
                {
                    sum = RateConverter.SumRounded([sum, amount], target);
                    continue;
                }
                if (rateMap is not null && rateMap.TryGetValue(code, out var rate) && rate > 0m)
                {
                    var converted = Math.Round(amount * rate, target.DecimalPlaces, MidpointRounding.ToEven);
                    sum = RateConverter.SumRounded([sum, converted], target);
                }
                else
                {
                    missingCurrencies.Add(code);
                    return null;
                }
            }
            return sum;
        }

        var grouped = events.GroupBy(e => e.Date).OrderBy(g => g.Key).ToArray();
        var startConsolidated = Consolidate(balances);
        points.Add(new(startDate, new Dictionary<string, decimal>(balances, StringComparer.Ordinal),
            startConsolidated, startConsolidated is < 0m, L.Get("Forecast.StartingBalance"), usesHypotheticalFx));

        foreach (var group in grouped)
        {
            foreach (var ev in group)
            {
                var cur = byCode.GetValueOrDefault(ev.Currency, target);
                balances[ev.Currency] = RateConverter.SumRounded([balances.GetValueOrDefault(ev.Currency), ev.SignedDelta], cur);
            }
            var consolidated = Consolidate(balances);
            var summary = string.Join(", ", group.Select(e => e.Label).Distinct().Take(3));
            if (group.Count() > 3) summary += " …";
            if (group.Key == startDate && points.Count == 1)
            {
                points[0] = new(startDate, new Dictionary<string, decimal>(balances, StringComparer.Ordinal),
                    consolidated, consolidated is < 0m, summary, usesHypotheticalFx);
            }
            else
            {
                points.Add(new(group.Key, new Dictionary<string, decimal>(balances, StringComparer.Ordinal),
                    consolidated, consolidated is < 0m, summary, usesHypotheticalFx));
            }
        }

        if (points[^1].Date < endDate)
        {
            var endConsolidated = Consolidate(balances);
            points.Add(new(endDate, new Dictionary<string, decimal>(balances, StringComparer.Ordinal),
                endConsolidated, endConsolidated is < 0m, string.Empty, usesHypotheticalFx));
        }

        var firstDeficit = points.FirstOrDefault(p => p.IsDeficit)?.Date;
        var minBal = points.All(p => p.ConsolidatedBalance.HasValue)
            ? points.Min(p => p.ConsolidatedBalance!.Value)
            : (decimal?)null;
        var finalBal = points[^1].ConsolidatedBalance;

        var fxNote = fxMode switch
        {
            ForecastFxMode.NativeOnly => L.Get("Forecast.FxNativeNote"),
            ForecastFxMode.ManualRateHypothesis => L.Get("Forecast.FxManualNote"),
            _ => officialQuoteDates is { Count: > 0 }
                ? L.Format("Forecast.FxLatestOfficialNote", officialQuoteDates.Values.Max().ToString(L.DatePattern, L.FormatCulture))
                : L.Get("Forecast.FxHypothesisNote")
        };

        return new(startDate, endDate, target, sourceMode, fxMode, points.AsReadOnly(),
            firstDeficit, minBal, finalBal, fxNote, overlapWarnings.Distinct().ToArray(), missingCurrencies.ToArray());
    }

    public static ScenarioComparison Compare(
        DateOnly startDate,
        DateOnly endDate,
        Currency target,
        IReadOnlyDictionary<string, decimal> startingBalancesByCurrency,
        IReadOnlyList<Currency> currencies,
        IReadOnlyList<ForecastRow> scheduledRows,
        IReadOnlyList<BudgetPlan> budgets,
        IReadOnlyList<LedgerCategory> categories,
        ForecastSourceMode sourceMode,
        ForecastFxMode fxMode,
        ScenarioDefinition modified,
        IReadOnlyDictionary<string, decimal>? hypotheticalRatesToTarget = null,
        IReadOnlyDictionary<string, DateOnly>? officialQuoteDates = null,
        IReadOnlyList<Guid>? selectedAccountIds = null)
    {
        var baseline = Project(startDate, endDate, target, startingBalancesByCurrency, currencies, scheduledRows,
            budgets, categories, sourceMode, fxMode, hypotheticalRatesToTarget, officialQuoteDates,
            ScenarioDefinition.Baseline, selectedAccountIds);
        var variant = Project(startDate, endDate, target, startingBalancesByCurrency, currencies, scheduledRows,
            budgets, categories, sourceMode, fxMode, hypotheticalRatesToTarget, officialQuoteDates,
            modified, selectedAccountIds);

        var finalDelta = baseline.FinalBalance.HasValue && variant.FinalBalance.HasValue
            ? RateConverter.Difference(variant.FinalBalance.Value, baseline.FinalBalance.Value)
            : (decimal?)null;
        var minDelta = baseline.MinimumBalance.HasValue && variant.MinimumBalance.HasValue
            ? RateConverter.Difference(variant.MinimumBalance.Value, baseline.MinimumBalance.Value)
            : (decimal?)null;
        var deficitIntroduced = !baseline.FirstDeficitDate.HasValue && variant.FirstDeficitDate.HasValue;
        var deficitResolved = baseline.FirstDeficitDate.HasValue && !variant.FirstDeficitDate.HasValue;

        return new(baseline, variant, finalDelta, minDelta, deficitIntroduced, deficitResolved);
    }
}
