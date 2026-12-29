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
        var eligibleScheduled = new List<(DateOnly Date, string Currency, Guid AccountId, bool IsIncome, bool IsFee, decimal AbsAmount, string Label, string? Category, string? Subcategory)>();
        if (sourceMode is ForecastSourceMode.ScheduledOnly or ForecastSourceMode.Combined)
        {
            foreach (var row in scheduledRows)
            {
                if (row.Date < startDate || row.Date > endDate) continue;
                if (row.Status == ForecastValuation.Draft) continue;
                if (row.Status == ForecastValuation.Transfer)
                {
                    // Same-currency internal transfers are net-zero; cross-currency internal transfers with a confirmed
                    // credit amount shift balances between native currencies.
                    if (row.TransferCurrency is { } targetCurrency &&
                        !string.Equals(targetCurrency, row.Currency, StringComparison.Ordinal) &&
                        row.TransferCredit is { } credit)
                    {
                        events.Add((row.Date, row.Currency, -row.Native, row.Label));
                        events.Add((row.Date, targetCurrency, credit, row.Label));
                    }
                    continue;
                }
                if (accountScope is not null && !accountScope.Contains(row.AccountId)) continue;
                var amt = row.IsIncome ? row.Native * incomeFactor : -row.Native * expenseFactor;
                var cur = byCode.GetValueOrDefault(row.Currency, target);
                amt = Math.Round(amt, cur.DecimalPlaces, MidpointRounding.ToEven);
                events.Add((row.Date, row.Currency, amt, row.Label));
                eligibleScheduled.Add((row.Date, row.Currency, row.AccountId, row.IsIncome, row.IsFee, Math.Abs(amt), row.Label, row.Category, row.Subcategory));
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

            // Build lookup for matching category/subcategory names to IDs inside budgets (including parent -> child expansion).
            var childrenByParent = categories.Where(c => c.ParentId.HasValue)
                .ToLookup(c => c.ParentId!.Value, c => c.Id);
            var catById = categories.ToDictionary(c => c.Id);
            var remainingByRow = eligibleScheduled.Select(r => r.AbsAmount).ToArray();

            HashSet<Guid> ExpandBudgetCategories(BudgetPlan b)
            {
                var set = new HashSet<Guid>(b.Categories);
                foreach (var id in b.Categories)
                    foreach (var child in childrenByParent[id])
                        set.Add(child);
                return set;
            }

            bool CategoryMatches(string? rowCat, string? rowSub, HashSet<Guid> expandedIds)
            {
                if (string.IsNullOrWhiteSpace(rowCat)) return false;
                var catKey = FinancialRules.NameKey(rowCat);
                var subKey = string.IsNullOrWhiteSpace(rowSub) ? null : FinancialRules.NameKey(rowSub);
                foreach (var id in expandedIds)
                {
                    if (!catById.TryGetValue(id, out var cat)) continue;
                    if (subKey is not null)
                    {
                        if (cat.ParentId is { } parentId && catById.TryGetValue(parentId, out var parent) &&
                            FinancialRules.NameKey(parent.Name) == catKey &&
                            FinancialRules.NameKey(cat.Name) == subKey)
                            return true;
                        if (cat.ParentId is null && FinancialRules.NameKey(cat.Name) == catKey)
                            return true;
                    }
                    else if (cat.ParentId is null && FinancialRules.NameKey(cat.Name) == catKey)
                    {
                        return true;
                    }
                }
                return false;
            }

            foreach (var budget in budgets)
            {
                if (accountScope is not null)
                {
                    if (!budget.Accounts.Any(accountScope.Contains)) continue;
                    if (!budget.Accounts.All(accountScope.Contains))
                    {
                        // A multi-account budget partially outside the selected account scope cannot be split arbitrarily.
                        overlapWarnings.Add(L.Format("Forecast.CombinedOverlapUncertain",
                            budget.Name, startDate.ToString("MM/yyyy", System.Globalization.CultureInfo.InvariantCulture)));
                        continue;
                    }
                }
                if (budget.End < startDate || budget.Month > endDate) continue;
                var bCur = byCode.GetValueOrDefault(budget.CurrencyCode, target);
                var bAccountSet = budget.Accounts.ToHashSet();
                var bCatSet = ExpandBudgetCategories(budget);
                var bIsIncome = budget.Kind == BudgetKind.IncomeTarget;
                var totalBudgetDays = Math.Max(1, budget.End.DayNumber - budget.Month.DayNumber + 1);
                var cursor = new DateOnly(startDate.Year, startDate.Month, 1);
                var endMonth = new DateOnly(endDate.Year, endDate.Month, 1);
                while (cursor <= endMonth)
                {
                    var mStart = cursor;
                    var mEnd = new DateOnly(cursor.Year, cursor.Month, DateTime.DaysInMonth(cursor.Year, cursor.Month));
                    var monthBudgetStart = mStart > budget.Month ? mStart : budget.Month;
                    var monthBudgetEnd = mEnd < budget.End ? mEnd : budget.End;
                    var overlapStart = monthBudgetStart > startDate ? monthBudgetStart : startDate;
                    var overlapEnd = monthBudgetEnd < endDate ? monthBudgetEnd : endDate;
                    if (overlapEnd >= overlapStart)
                    {
                        var eventDate = overlapEnd;
                        var monthDays = mEnd.DayNumber - mStart.DayNumber + 1;
                        var overlapDays = overlapEnd.DayNumber - overlapStart.DayNumber + 1;
                        decimal planned;
                        if (budget.PeriodKind == BudgetPeriodKind.Annual)
                        {
                            var fullMonth = ExactMoney.FromMinorUnits(BudgetAllocation.MonthPlannedMinor(budget, cursor.Year, cursor.Month), bCur);
                            planned = overlapDays == monthDays
                                ? fullMonth
                                : Math.Round(fullMonth * overlapDays / monthDays, bCur.DecimalPlaces, MidpointRounding.ToEven);
                        }
                        else if (budget.PeriodKind == BudgetPeriodKind.Monthly)
                        {
                            var fullMonth = ExactMoney.FromMinorUnits(budget.PlannedMinor, bCur);
                            planned = overlapDays == monthDays
                                ? fullMonth
                                : Math.Round(fullMonth * overlapDays / monthDays, bCur.DecimalPlaces, MidpointRounding.ToEven);
                        }
                        else if (overlapStart == monthBudgetStart && overlapEnd == monthBudgetEnd)
                        {
                            // Exact minor-unit apportionment guarantees sum across months equals PlannedMinor with zero drift.
                            planned = ExactMoney.FromMinorUnits(BudgetAllocation.MonthPlannedMinor(budget, cursor.Year, cursor.Month), bCur);
                        }
                        else
                        {
                            planned = Math.Round(ExactMoney.FromMinorUnits(budget.PlannedMinor, bCur) * overlapDays / totalBudgetDays,
                                bCur.DecimalPlaces, MidpointRounding.ToEven);
                        }

                        var factor = bIsIncome ? incomeFactor : expenseFactor;
                        planned = Math.Round(planned * factor, bCur.DecimalPlaces, MidpointRounding.ToEven);

                        if (sourceMode == ForecastSourceMode.Combined)
                        {
                            // Only deduct scheduled rows that can be reliably matched by period, currency, direction, account, AND category.
                            var matchedScheduled = 0m;
                            var hasUncertain = false;
                            for (var idx = 0; idx < eligibleScheduled.Count; idx++)
                            {
                                var r = eligibleScheduled[idx];
                                if (r.Date < overlapStart || r.Date > overlapEnd) continue;
                                if (!string.Equals(r.Currency, budget.CurrencyCode, StringComparison.Ordinal)) continue;
                                if (r.IsIncome != bIsIncome) continue;
                                if (!bAccountSet.Contains(r.AccountId)) continue;
                                if (string.IsNullOrWhiteSpace(r.Category))
                                {
                                    hasUncertain = true;
                                    continue;
                                }
                                if (!CategoryMatches(r.Category, r.Subcategory, bCatSet)) continue;
                                var available = remainingByRow[idx];
                                if (available <= 0m) continue;
                                var take = Math.Min(available, Math.Max(0m, planned - matchedScheduled));
                                if (take > 0m)
                                {
                                    remainingByRow[idx] = RateConverter.Difference(available, take);
                                    matchedScheduled = RateConverter.SumRounded([matchedScheduled, take], bCur);
                                }
                            }

                            if (matchedScheduled > 0m)
                            {
                                var residual = Math.Max(0m, RateConverter.Difference(planned, matchedScheduled));
                                overlapWarnings.Add(L.Format("Forecast.CombinedOverlapAdjusted",
                                    budget.Name, cursor.ToString("MM/yyyy")));
                                planned = residual;
                            }
                            else if (hasUncertain)
                            {
                                // Never invent a correspondence for uncategorized scheduled rows; keep both and flag uncertainty.
                                overlapWarnings.Add(L.Format("Forecast.CombinedOverlapUncertain",
                                    budget.Name, cursor.ToString("MM/yyyy")));
                            }
                        }

                        if (planned > 0m)
                        {
                            var signed = bIsIncome ? planned : -planned;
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
                if (comparison.EventDate >= startDate && comparison.EventDate <= endDate && comparison.LumpSumTotal > 0m)
                {
                    events.Add((comparison.EventDate, loan.CurrencyCode, -comparison.LumpSumTotal, loan.Name));
                }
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
            var hasMissing = false;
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
                    hasMissing = true;
                }
            }
            return hasMissing ? null : sum;
        }

        static bool IsPointDeficit(decimal? consolidated, IReadOnlyDictionary<string, decimal> map) =>
            consolidated.HasValue ? consolidated.Value < 0m : map.Values.Any(v => v < 0m);

        var grouped = events.GroupBy(e => e.Date).OrderBy(g => g.Key).ToArray();
        var startConsolidated = Consolidate(balances);
        points.Add(new(startDate, new Dictionary<string, decimal>(balances, StringComparer.Ordinal),
            startConsolidated, IsPointDeficit(startConsolidated, balances), L.Get("Forecast.StartingBalance"), usesHypotheticalFx));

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
                    consolidated, IsPointDeficit(consolidated, balances), summary, usesHypotheticalFx);
            }
            else
            {
                points.Add(new(group.Key, new Dictionary<string, decimal>(balances, StringComparer.Ordinal),
                    consolidated, IsPointDeficit(consolidated, balances), summary, usesHypotheticalFx));
            }
        }

        if (points[^1].Date < endDate)
        {
            var endConsolidated = Consolidate(balances);
            points.Add(new(endDate, new Dictionary<string, decimal>(balances, StringComparer.Ordinal),
                endConsolidated, IsPointDeficit(endConsolidated, balances), string.Empty, usesHypotheticalFx));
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
