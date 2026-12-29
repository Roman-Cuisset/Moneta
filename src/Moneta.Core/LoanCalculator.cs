namespace Moneta.Core;

public enum LoanFrequency { Monthly = 0, Quarterly = 1, SemiAnnual = 2, Annual = 3 }

public enum LoanAmortizationKind { ConstantPayment = 0, ConstantPrincipal = 1, ZeroInterest = 2 }

public enum EarlyRepaymentMode { ReduceTerm = 0, ReducePayment = 1 }

public sealed record LoanTerms(
    Guid Id,
    string Name,
    string CurrencyCode,
    long PrincipalMinor,
    decimal AnnualRate,
    int TermMonths,
    DateOnly StartDate,
    LoanFrequency Frequency,
    LoanAmortizationKind Kind,
    long? FixedPaymentMinor = null,
    long FeesMinor = 0,
    long InsurancePerPeriodMinor = 0,
    Guid? DebtAccountId = null,
    Guid? PaymentAccountId = null,
    string? Notes = null,
    DateTimeOffset CreatedUtc = default,
    DateTimeOffset ModifiedUtc = default)
{
    public int MonthsPerPeriod => Frequency switch
    {
        LoanFrequency.Quarterly => 3,
        LoanFrequency.SemiAnnual => 6,
        LoanFrequency.Annual => 12,
        _ => 1
    };

    public int PeriodsPerYear => 12 / MonthsPerPeriod;

    public int PeriodCount => Math.Max(1, (int)Math.Ceiling(TermMonths / (decimal)MonthsPerPeriod));

    public void Validate()
    {
        if (Id == Guid.Empty || string.IsNullOrWhiteSpace(Name) || Name.Length > 120 || Name.Contains('\0'))
            throw new ArgumentException(L.Get("Loan.InvalidName"));
        if (!RateRules.IsCurrencyCode(CurrencyCode))
            throw new ArgumentException(L.Get("Loan.InvalidCurrency"));
        if (PrincipalMinor <= 0)
            throw new ArgumentException(L.Get("Loan.InvalidPrincipal"));
        if (AnnualRate < 0m || AnnualRate > 1m)
            throw new ArgumentException(L.Get("Loan.InvalidRate"));
        if (TermMonths is < 1 or > 600)
            throw new ArgumentException(L.Get("Loan.InvalidTerm"));
        if (StartDate == default)
            throw new ArgumentException(L.Get("Loan.InvalidStartDate"));
        if (!Enum.IsDefined(Frequency) || !Enum.IsDefined(Kind))
            throw new ArgumentException(L.Get("Loan.InvalidMode"));
        if (FixedPaymentMinor is < 0 || FeesMinor < 0 || InsurancePerPeriodMinor < 0)
            throw new ArgumentException(L.Get("Loan.InvalidFees"));
        if (DebtAccountId is { } d && PaymentAccountId is { } p && d == p)
            throw new ArgumentException(L.Get("Loan.SameAccountError"));
    }

    public void Validate(FinancialDocument document)
    {
        Validate();
        if (!document.Currencies.Any(c => c.Code == CurrencyCode))
            throw new ArgumentException(L.Get("Loan.InvalidCurrency"));
        if (DebtAccountId is { } debt)
        {
            var debtAccount = document.Accounts.FirstOrDefault(a => a.Id == debt)
                ?? throw new ArgumentException(L.Get("Loan.AccountNotFound"));
            if (!string.Equals(debtAccount.Currency.Code, CurrencyCode, StringComparison.Ordinal))
                throw new ArgumentException(L.Get("Loan.CurrencyMismatchError"));
        }
        if (PaymentAccountId is { } pay)
        {
            var payAccount = document.Accounts.FirstOrDefault(a => a.Id == pay)
                ?? throw new ArgumentException(L.Get("Loan.AccountNotFound"));
            if (!string.Equals(payAccount.Currency.Code, CurrencyCode, StringComparison.Ordinal))
                throw new ArgumentException(L.Get("Loan.CurrencyMismatchError"));
        }
    }
}

public sealed record LoanScheduleRow(
    int Number,
    DateOnly Date,
    decimal TotalPayment,
    decimal Principal,
    decimal Interest,
    decimal Insurance,
    decimal Fees,
    decimal RemainingPrincipal);

public sealed record LoanScheduleSummary(
    Currency Currency,
    decimal InitialPrincipal,
    decimal TotalInterest,
    decimal TotalFees,
    decimal TotalInsurance,
    decimal TotalCost,
    decimal TotalPaid,
    DateOnly EstimatedEndDate,
    decimal NominalAnnualRate,
    decimal PeriodicRate,
    decimal EffectiveAnnualRate,
    IReadOnlyList<LoanScheduleRow> Rows,
    string ConventionsNote);

public sealed record EarlyRepaymentSpec(
    int AfterInstallment,
    decimal Amount,
    EarlyRepaymentMode Mode,
    decimal? PenaltyAmount = null);

public sealed record EarlyRepaymentComparison(
    LoanScheduleSummary Before,
    LoanScheduleSummary After,
    decimal InterestSaved,
    decimal RemainingCostDelta,
    decimal PenaltyIncluded,
    bool PenaltyUnknownWarning)
{
    public DateOnly EventDate { get; init; }
    public decimal PrincipalApplied { get; init; }
    public decimal UpfrontFeesInLumpSum { get; init; }
    public decimal LumpSumTotal => RateConverter.SumRounded([PrincipalApplied, PenaltyIncluded, UpfrontFeesInLumpSum], After.Currency);
}

public static class LoanCalculator
{
    public static LoanScheduleSummary Compute(LoanTerms terms, Currency currency)
    {
        ArgumentNullException.ThrowIfNull(terms);
        ArgumentNullException.ThrowIfNull(currency);
        terms.Validate();

        var principal = ExactMoney.FromMinorUnits(terms.PrincipalMinor, currency);
        var fees = ExactMoney.FromMinorUnits(terms.FeesMinor, currency);
        var insurance = ExactMoney.FromMinorUnits(terms.InsurancePerPeriodMinor, currency);
        var periods = terms.PeriodCount;
        var effectiveKind = terms.AnnualRate == 0m ? LoanAmortizationKind.ZeroInterest : terms.Kind;
        var periodicRate = effectiveKind == LoanAmortizationKind.ZeroInterest
            ? 0m
            : terms.AnnualRate / terms.PeriodsPerYear;

        // Theoretical effective annual rate (EAR = (1 + r)^m - 1). NOT regulatory TAEG/APR.
        var effectiveAnnualRate = periodicRate == 0m
            ? 0m
            : DecimalPow(1m + periodicRate, terms.PeriodsPerYear) - 1m;

        var constantPayment = effectiveKind switch
        {
            LoanAmortizationKind.ZeroInterest => Math.Round(principal / periods, currency.DecimalPlaces, MidpointRounding.ToEven),
            LoanAmortizationKind.ConstantPayment => terms.FixedPaymentMinor is { } fixedMinor && fixedMinor > 0
                ? ExactMoney.FromMinorUnits(fixedMinor, currency)
                : ComputeAnnuity(principal, periodicRate, periods, currency),
            _ => 0m
        };

        var constantPrincipal = effectiveKind == LoanAmortizationKind.ConstantPrincipal
            ? Math.Round(principal / periods, currency.DecimalPlaces, MidpointRounding.ToEven)
            : 0m;

        var rows = new List<LoanScheduleRow>(periods);
        var remaining = principal;
        var totalInterest = 0m;
        var totalInsurance = 0m;
        var totalFees = 0m;
        var totalPaid = 0m;

        for (var i = 1; i <= periods && remaining > 0m; i++)
        {
            var date = AdvanceDate(terms.StartDate, i * terms.MonthsPerPeriod);
            var isLast = i == periods;
            var periodFees = i == 1 ? fees : 0m;
            var interest = effectiveKind == LoanAmortizationKind.ZeroInterest
                ? 0m
                : Math.Round(remaining * periodicRate, currency.DecimalPlaces, MidpointRounding.ToEven);

            decimal principalPart;
            if (isLast)
            {
                principalPart = remaining;
            }
            else if (effectiveKind == LoanAmortizationKind.ConstantPrincipal)
            {
                principalPart = Math.Min(remaining, constantPrincipal);
            }
            else
            {
                var targetPrincipal = constantPayment - interest;
                if (targetPrincipal < 0m) targetPrincipal = 0m;
                principalPart = Math.Min(remaining, targetPrincipal);
            }

            // Guarantee no negative principal and exact zero at final installment.
            if (principalPart < 0m) principalPart = 0m;
            remaining = RateConverter.Difference(remaining, principalPart);
            if (isLast && remaining != 0m)
            {
                principalPart = RateConverter.SumRounded([principalPart, remaining], currency);
                remaining = 0m;
            }

            var totalRow = RateConverter.SumRounded([principalPart, interest, insurance, periodFees], currency);
            rows.Add(new(i, date, totalRow, principalPart, interest, insurance, periodFees, remaining));

            totalInterest = RateConverter.SumRounded([totalInterest, interest], currency);
            totalInsurance = RateConverter.SumRounded([totalInsurance, insurance], currency);
            totalFees = RateConverter.SumRounded([totalFees, periodFees], currency);
            totalPaid = RateConverter.SumRounded([totalPaid, totalRow], currency);
        }

        // If a fixed payment was too small to amortize within TermMonths, append an explicit balloon final adjustment.
        if (remaining > 0m)
        {
            var n = rows.Count + 1;
            var date = AdvanceDate(terms.StartDate, n * terms.MonthsPerPeriod);
            var interest = effectiveKind == LoanAmortizationKind.ZeroInterest
                ? 0m
                : Math.Round(remaining * periodicRate, currency.DecimalPlaces, MidpointRounding.ToEven);
            var totalRow = RateConverter.SumRounded([remaining, interest, insurance], currency);
            rows.Add(new(n, date, totalRow, remaining, interest, insurance, 0m, 0m));
            totalInterest = RateConverter.SumRounded([totalInterest, interest], currency);
            totalInsurance = RateConverter.SumRounded([totalInsurance, insurance], currency);
            totalPaid = RateConverter.SumRounded([totalPaid, totalRow], currency);
        }

        var totalCost = RateConverter.SumRounded([totalInterest, totalFees, totalInsurance], currency);
        var endDate = rows.Count > 0 ? rows[^1].Date : terms.StartDate;

        return new(
            currency, principal, totalInterest, totalFees, totalInsurance, totalCost, totalPaid,
            endDate, terms.AnnualRate, periodicRate, effectiveAnnualRate, rows.AsReadOnly(),
            L.Get("Loan.ConventionsNote"));
    }

    public static EarlyRepaymentComparison CompareEarlyRepayment(
        LoanTerms terms, Currency currency, EarlyRepaymentSpec spec)
    {
        ArgumentNullException.ThrowIfNull(terms);
        ArgumentNullException.ThrowIfNull(currency);
        ArgumentNullException.ThrowIfNull(spec);
        var before = Compute(terms, currency);

        var penaltyUnknown = !spec.PenaltyAmount.HasValue;
        var penalty = Math.Round(spec.PenaltyAmount ?? 0m, currency.DecimalPlaces, MidpointRounding.ToEven);
        if (penalty < 0m) throw new ArgumentException(L.Get("Loan.InvalidFees"));
        if (spec.Amount <= 0m) throw new ArgumentException(L.Get("Loan.InvalidEarlyAmount"));

        var idx = Math.Clamp(spec.AfterInstallment, 0, before.Rows.Count);
        var paidRows = before.Rows.Take(idx).ToList();
        var balanceAfter = idx == 0 ? before.InitialPrincipal : before.Rows[idx - 1].RemainingPrincipal;
        var eventDate = idx == 0 ? terms.StartDate : before.Rows[idx - 1].Date;
        var applied = Math.Min(balanceAfter, Math.Round(spec.Amount, currency.DecimalPlaces, MidpointRounding.ToEven));
        var newBalance = RateConverter.Difference(balanceAfter, applied);
        var fees = ExactMoney.FromMinorUnits(terms.FeesMinor, currency);
        var insurance = ExactMoney.FromMinorUnits(terms.InsurancePerPeriodMinor, currency);
        var periodicRate = terms.AnnualRate == 0m || terms.Kind == LoanAmortizationKind.ZeroInterest
            ? 0m
            : terms.AnnualRate / terms.PeriodsPerYear;

        var afterRows = new List<LoanScheduleRow>(paidRows);
        var totalInterest = RateConverter.SumRounded(paidRows.Select(r => r.Interest), currency);
        var totalInsurance = RateConverter.SumRounded(paidRows.Select(r => r.Insurance), currency);
        var totalFees = RateConverter.SumRounded([fees, penalty], currency);
        var upfrontFeesInLumpSum = idx == 0 && newBalance == 0m ? fees : 0m;
        var totalPaid = RateConverter.SumRounded(paidRows.Select(r => r.TotalPayment).Concat([applied, penalty, upfrontFeesInLumpSum]), currency);

        if (newBalance > 0m)
        {
            var remainingPeriods = Math.Max(1, before.Rows.Count - idx);
            var effectiveKind = terms.AnnualRate == 0m ? LoanAmortizationKind.ZeroInterest : terms.Kind;
            var origPayment = before.Rows.Count > idx ? before.Rows[idx].Principal + before.Rows[idx].Interest : 0m;
            var newPayment = spec.Mode == EarlyRepaymentMode.ReduceTerm && origPayment > 0m
                ? origPayment
                : effectiveKind == LoanAmortizationKind.ZeroInterest
                    ? Math.Round(newBalance / remainingPeriods, currency.DecimalPlaces, MidpointRounding.ToEven)
                    : ComputeAnnuity(newBalance, periodicRate, remainingPeriods, currency);
            var origConstantPrincipal = Math.Round(before.InitialPrincipal / terms.PeriodCount, currency.DecimalPlaces, MidpointRounding.ToEven);
            var newConstantPrincipal = spec.Mode == EarlyRepaymentMode.ReduceTerm && origConstantPrincipal > 0m
                ? origConstantPrincipal
                : Math.Round(newBalance / remainingPeriods, currency.DecimalPlaces, MidpointRounding.ToEven);

            var rem = newBalance;
            for (var k = 1; rem > 0m && k <= remainingPeriods; k++)
            {
                var number = idx + k;
                var date = AdvanceDate(terms.StartDate, number * terms.MonthsPerPeriod);
                var periodFees = idx == 0 && k == 1 ? fees : 0m;
                var interest = periodicRate == 0m ? 0m : Math.Round(rem * periodicRate, currency.DecimalPlaces, MidpointRounding.ToEven);
                var isLast = k == remainingPeriods;

                decimal principalPart;
                if (isLast)
                {
                    principalPart = rem;
                }
                else if (effectiveKind == LoanAmortizationKind.ConstantPrincipal)
                {
                    principalPart = Math.Min(rem, newConstantPrincipal);
                }
                else
                {
                    var targetP = newPayment - interest;
                    if (targetP < 0m) targetP = 0m;
                    principalPart = Math.Min(rem, targetP);
                }
                rem = RateConverter.Difference(rem, principalPart);
                if (isLast && rem != 0m)
                {
                    principalPart = RateConverter.SumRounded([principalPart, rem], currency);
                    rem = 0m;
                }
                var rowTotal = RateConverter.SumRounded([principalPart, interest, insurance, periodFees], currency);
                afterRows.Add(new(number, date, rowTotal, principalPart, interest, insurance, periodFees, rem));
                totalInterest = RateConverter.SumRounded([totalInterest, interest], currency);
                totalInsurance = RateConverter.SumRounded([totalInsurance, insurance], currency);
                totalPaid = RateConverter.SumRounded([totalPaid, rowTotal], currency);
            }
        }

        var totalCost = RateConverter.SumRounded([totalInterest, totalFees, totalInsurance], currency);
        var endDate = afterRows.Count > 0 ? afterRows[^1].Date : terms.StartDate;
        var after = new LoanScheduleSummary(
            currency, before.InitialPrincipal, totalInterest, totalFees, totalInsurance, totalCost, totalPaid,
            endDate, terms.AnnualRate, periodicRate, before.EffectiveAnnualRate, afterRows.AsReadOnly(),
            before.ConventionsNote);

        var interestSaved = RateConverter.Difference(before.TotalInterest, after.TotalInterest);
        var costDelta = RateConverter.Difference(after.TotalCost, before.TotalCost);
        return new(before, after, interestSaved, costDelta, penalty, penaltyUnknown)
        {
            EventDate = eventDate,
            PrincipalApplied = applied,
            UpfrontFeesInLumpSum = upfrontFeesInLumpSum
        };
    }

    private static decimal ComputeAnnuity(decimal principal, decimal periodicRate, int periods, Currency currency)
    {
        if (periodicRate == 0m)
            return Math.Round(principal / periods, currency.DecimalPlaces, MidpointRounding.ToEven);
        var factor = DecimalPow(1m + periodicRate, periods);
        var denominator = 1m - 1m / factor;
        if (denominator <= 0m)
            return Math.Round(principal / periods, currency.DecimalPlaces, MidpointRounding.ToEven);
        return Math.Round(principal * periodicRate / denominator, currency.DecimalPlaces, MidpointRounding.ToEven);
    }

    private static decimal DecimalPow(decimal value, int exponent)
    {
        var result = 1m;
        for (var i = 0; i < exponent; i++)
            result *= value;
        return result;
    }

    /// <summary>
    /// Advances a date by <paramref name="months"/> while clamping to end-of-month
    /// when the original anchor day does not exist in the target month.
    /// </summary>
    public static DateOnly AdvanceDate(DateOnly anchor, int months)
    {
        var total = (anchor.Year - 1) * 12 + (anchor.Month - 1) + months;
        var year = Math.Clamp(total / 12 + 1, 1, 9999);
        var month = total % 12 + 1;
        var day = Math.Min(anchor.Day, DateTime.DaysInMonth(year, month));
        return new DateOnly(year, month, day);
    }
}

public static class LoanIntegration
{
    private static string LoanNoteMarker(Guid loanId) => $"LoanId:{loanId:D}";

    /// <summary>
    /// Finds active (non-retired) schedule plans previously generated for <paramref name="terms"/>
    /// (matched either by explicit <c>LoanId:</c> provenance marker or by legacy account/label/kind match).
    /// Retired plans and posted decision history are never included.
    /// </summary>
    public static IReadOnlyList<SchedulePlan> FindExistingSchedules(
        LoanTerms terms,
        IReadOnlyList<SchedulePlan> existingPlans)
    {
        ArgumentNullException.ThrowIfNull(terms);
        ArgumentNullException.ThrowIfNull(existingPlans);
        var marker = LoanNoteMarker(terms.Id);
        var expectedLabels = new HashSet<string>(StringComparer.Ordinal)
        {
            L.Format("Loan.SchedulePrincipalLabel", terms.Name),
            L.Format("Loan.ScheduleInterestLabel", terms.Name),
            L.Format("Loan.ScheduleInsuranceLabel", terms.Name),
            L.Format("Loan.ScheduleFeesLabel", terms.Name)
        };
        return existingPlans
            .Where(p => !p.Retired && !p.IsTemplate &&
                ((!string.IsNullOrEmpty(p.Terms.Notes) && p.Terms.Notes.Contains(marker, StringComparison.Ordinal)) ||
                 (terms.PaymentAccountId is { } payId && p.Terms.AccountId == payId &&
                  (p.Terms.Kind == ScheduleKind.Transfer ? p.Terms.DestinationId == terms.DebtAccountId : true) &&
                  expectedLabels.Contains(p.Terms.Label))))
            .ToArray();
    }

    /// <summary>
    /// Returns true when <paramref name="existing"/> already covers every proposed plan with
    /// identical kind, accounts, amounts, recurrence rule, anchor, and end date.
    /// </summary>
    public static bool SchedulesMatch(
        IReadOnlyList<SchedulePlan> existing,
        IReadOnlyList<SchedulePlan> proposed)
    {
        if (existing.Count != proposed.Count) return false;
        static (ScheduleKind, Guid, Guid?, long, long?, ScheduleRule, DateOnly, DateOnly?, string, ScheduleAmountSeries?, ScheduleAmountSeries?) Key(SchedulePlan p) =>
            (p.Terms.Kind, p.Terms.AccountId, p.Terms.DestinationId, p.Terms.AmountMinor, p.Terms.DestinationMinor,
             p.Rule, p.Anchor, p.End, p.Terms.Label, p.AmountSchedule, p.DestinationSchedule);
        return existing.Select(Key).OrderBy(k => k.Item1).ThenBy(k => k.Item9, StringComparer.Ordinal)
            .SequenceEqual(proposed.Select(Key).OrderBy(k => k.Item1).ThenBy(k => k.Item9, StringComparer.Ordinal));
    }

    /// <summary>
    /// Builds previewable <see cref="SchedulePlan"/> definitions for a loan linked to a
    /// payment account and a debt account. Principal repayments are modeled as internal
    /// transfers (neutral in consolidated expense flows), while interest, fees, and insurance
    /// are modeled as expenses in their respective categories.
    /// Each generated schedule stores exact per-installment amounts matching the amortization
    /// table rather than repeating the first installment.
    /// Never writes directly to the document without explicit user confirmation.
    /// </summary>
    public static IReadOnlyList<SchedulePlan> BuildSchedulePlans(
        LoanTerms terms,
        LoanScheduleSummary summary,
        Account paymentAccount,
        Account debtAccount,
        string? interestCategory = null,
        string? insuranceCategory = null,
        string? feesCategory = null,
        DateOnly? excludeOnOrBefore = null)
    {
        ArgumentNullException.ThrowIfNull(terms);
        ArgumentNullException.ThrowIfNull(summary);
        ArgumentNullException.ThrowIfNull(paymentAccount);
        ArgumentNullException.ThrowIfNull(debtAccount);
        if (paymentAccount.Currency.Code != debtAccount.Currency.Code ||
            paymentAccount.Currency.Code != terms.CurrencyCode)
            throw new ArgumentException(L.Get("Loan.CurrencyMismatchError"));
        if (summary.Rows.Count == 0) return [];

        var rows = excludeOnOrBefore is { } cutoff
            ? summary.Rows.Where(r => r.Date > cutoff).ToArray()
            : summary.Rows.ToArray();
        if (rows.Length == 0) return [];

        var marker = LoanNoteMarker(terms.Id);
        var baseRule = terms.Frequency switch
        {
            LoanFrequency.Quarterly => new ScheduleRule(ScheduleUnit.Month, 3),
            LoanFrequency.SemiAnnual => new ScheduleRule(ScheduleUnit.Month, 6),
            LoanFrequency.Annual => new ScheduleRule(ScheduleUnit.Year, 1),
            _ => new ScheduleRule(ScheduleUnit.Month, 1)
        };
        var plans = new List<SchedulePlan>();

        // Builds a SchedulePlan whose generated calendar dates match LoanCalculator.AdvanceDate exactly
        // (including end-of-month anchor days 29/30/31 and leap years without drifting to the 28th).
        SchedulePlan BuildSegmentPlan(ScheduleTerms segTerms, LoanScheduleRow firstRow, LoanScheduleRow lastRow, long[] segAmounts, bool includeDestinationSeries)
        {
            var isVariable = segAmounts.Length > 1 && segAmounts.Any(a => a != segAmounts[0]);
            if (segAmounts.Length == 1)
            {
                return new SchedulePlan(Guid.NewGuid(), segTerms, new ScheduleRule(ScheduleUnit.Once), firstRow.Date, firstRow.Date);
            }

            ScheduleRule effectiveRule;
            DateOnly anchor;
            int cursor;
            ScheduleAmountSeries? series;

            if (terms.StartDate.Day == 31)
            {
                effectiveRule = baseRule with { EndOfMonth = true };
                anchor = firstRow.Date;
                cursor = 0;
                series = isVariable ? new ScheduleAmountSeries(segAmounts) : null;
            }
            else if (firstRow.Date.Day < terms.StartDate.Day)
            {
                // Anchor day is 29 or 30 and the first installment fell in February (28/29):
                // anchor one period earlier (preserving day 29/30) and start at Cursor = 1.
                effectiveRule = baseRule;
                anchor = LoanCalculator.AdvanceDate(terms.StartDate, (firstRow.Number - 1) * terms.MonthsPerPeriod);
                cursor = 1;
                series = isVariable ? new ScheduleAmountSeries(new[] { segAmounts[0] }.Concat(segAmounts)) : null;
            }
            else
            {
                effectiveRule = baseRule;
                anchor = firstRow.Date;
                cursor = 0;
                series = isVariable ? new ScheduleAmountSeries(segAmounts) : null;
            }

            return new SchedulePlan(Guid.NewGuid(), segTerms, effectiveRule, anchor, lastRow.Date, Cursor: cursor)
            {
                AmountSchedule = series,
                DestinationSchedule = includeDestinationSeries ? series : null
            };
        }

        var principalAmounts = rows.Select(r => ExactMoney.ToMinorUnits(r.Principal, paymentAccount.Currency)).ToArray();
        if (principalAmounts.Any(a => a > 0))
        {
            // Keep transfer schedule contiguous from first positive principal row through last positive row.
            var startIdx = Array.FindIndex(principalAmounts, a => a > 0);
            var endIdx = Array.FindLastIndex(principalAmounts, a => a > 0);
            var slice = principalAmounts[startIdx..(endIdx + 1)];
            if (slice.All(a => a > 0))
            {
                var transferTerms = new ScheduleTerms(
                    ScheduleKind.Transfer,
                    paymentAccount.Id,
                    slice[0],
                    L.Format("Loan.SchedulePrincipalLabel", terms.Name),
                    Notes: marker,
                    DestinationId: debtAccount.Id,
                    DestinationMinor: slice[0]);
                plans.Add(BuildSegmentPlan(transferTerms, rows[startIdx], rows[endIdx], slice, includeDestinationSeries: true));
            }
            else
            {
                // Non-contiguous positive principal installments: emit one exact plan per contiguous segment.
                var idx = startIdx;
                while (idx <= endIdx)
                {
                    while (idx <= endIdx && principalAmounts[idx] <= 0) idx++;
                    if (idx > endIdx) break;
                    var segStart = idx;
                    while (idx <= endIdx && principalAmounts[idx] > 0) idx++;
                    var segEnd = idx - 1;
                    var seg = principalAmounts[segStart..(segEnd + 1)];
                    var transferTerms = new ScheduleTerms(
                        ScheduleKind.Transfer,
                        paymentAccount.Id,
                        seg[0],
                        L.Format("Loan.SchedulePrincipalLabel", terms.Name),
                        Notes: marker,
                        DestinationId: debtAccount.Id,
                        DestinationMinor: seg[0]);
                    plans.Add(BuildSegmentPlan(transferTerms, rows[segStart], rows[segEnd], seg, includeDestinationSeries: true));
                }
            }
        }

        var interestAmounts = rows.Select(r => ExactMoney.ToMinorUnits(r.Interest, paymentAccount.Currency)).ToArray();
        if (interestAmounts.Any(a => a > 0))
        {
            var startIdx = Array.FindIndex(interestAmounts, a => a > 0);
            var endIdx = Array.FindLastIndex(interestAmounts, a => a > 0);
            var slice = interestAmounts[startIdx..(endIdx + 1)];
            var interestTerms = new ScheduleTerms(
                ScheduleKind.Expense,
                paymentAccount.Id,
                slice[0],
                L.Format("Loan.ScheduleInterestLabel", terms.Name),
                Notes: marker,
                Category: interestCategory);
            plans.Add(BuildSegmentPlan(interestTerms, rows[startIdx], rows[endIdx], slice, includeDestinationSeries: false));
        }

        var insuranceAmounts = rows.Select(r => ExactMoney.ToMinorUnits(r.Insurance, paymentAccount.Currency)).ToArray();
        if (insuranceAmounts.Any(a => a > 0))
        {
            var startIdx = Array.FindIndex(insuranceAmounts, a => a > 0);
            var endIdx = Array.FindLastIndex(insuranceAmounts, a => a > 0);
            var slice = insuranceAmounts[startIdx..(endIdx + 1)];
            var insTerms = new ScheduleTerms(
                ScheduleKind.Expense,
                paymentAccount.Id,
                slice[0],
                L.Format("Loan.ScheduleInsuranceLabel", terms.Name),
                Notes: marker,
                Category: insuranceCategory);
            plans.Add(BuildSegmentPlan(insTerms, rows[startIdx], rows[endIdx], slice, includeDestinationSeries: false));
        }

        var feeAmounts = rows.Select(r => ExactMoney.ToMinorUnits(r.Fees, paymentAccount.Currency)).ToArray();
        if (feeAmounts.Any(a => a > 0))
        {
            var startIdx = Array.FindIndex(feeAmounts, a => a > 0);
            var endIdx = Array.FindLastIndex(feeAmounts, a => a > 0);
            var slice = feeAmounts[startIdx..(endIdx + 1)];
            var feeTerms = new ScheduleTerms(
                ScheduleKind.Expense,
                paymentAccount.Id,
                slice[0],
                L.Format("Loan.ScheduleFeesLabel", terms.Name),
                Notes: marker,
                Category: feesCategory);
            plans.Add(BuildSegmentPlan(feeTerms, rows[startIdx], rows[endIdx], slice, includeDestinationSeries: false));
        }

        return plans.AsReadOnly();
    }
}
