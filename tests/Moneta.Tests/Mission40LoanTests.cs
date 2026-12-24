using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moneta.Core;
using Moneta.Infrastructure.Exports;
using Moneta.Infrastructure.Storage;

namespace Moneta.Tests;

[TestClass]
public sealed class Mission40LoanTests
{
    private static readonly Currency Eur = new CurrencyRegistry().Get("EUR");
    private static readonly Currency Jpy = new("JPY", "Yen", 0);
    private static readonly Currency Kwd = new("KWD", "Dinar", 3);

    [TestMethod]
    public void ZeroInterestLoanAmortizesExactlyToZero()
    {
        var terms = new LoanTerms(Guid.NewGuid(), "PTZ", "EUR", 100000, 0m, 12,
            new(2026, 1, 1), LoanFrequency.Monthly, LoanAmortizationKind.ZeroInterest);
        var summary = LoanCalculator.Compute(terms, Eur);

        Assert.AreEqual(12, summary.Rows.Count);
        Assert.AreEqual(0m, summary.TotalInterest);
        Assert.AreEqual(0m, summary.Rows[^1].RemainingPrincipal);
        Assert.AreEqual(1000.00m, summary.Rows.Sum(r => r.Principal));
        Assert.IsTrue(summary.Rows.All(r => r.Principal >= 0m));
    }

    [TestMethod]
    public void ConstantPaymentMatchesIndependentAnnuityReference()
    {
        // Reference: 100 000 EUR at 6% nominal annual (0.5%/month) for 12 months
        // Exact annuity formula: P * r / (1 - (1+r)^(-12)) = 8606.64297... => 8606.64 EUR
        var terms = new LoanTerms(Guid.NewGuid(), "Auto", "EUR", 10_000_000, 0.06m, 12,
            new(2026, 1, 1), LoanFrequency.Monthly, LoanAmortizationKind.ConstantPayment,
            FeesMinor: 25000, InsurancePerPeriodMinor: 1500);
        var summary = LoanCalculator.Compute(terms, Eur);

        Assert.AreEqual(12, summary.Rows.Count);
        Assert.AreEqual(8606.64m, summary.Rows[1].Principal + summary.Rows[1].Interest);
        Assert.AreEqual(0m, summary.Rows[^1].RemainingPrincipal);
        Assert.AreEqual(100000.00m, summary.Rows.Sum(r => r.Principal));
        Assert.AreEqual(250.00m, summary.TotalFees);
        Assert.AreEqual(180.00m, summary.TotalInsurance);
        Assert.AreEqual(summary.TotalInterest + 250m + 180m, summary.TotalCost);
        Assert.IsTrue(summary.EffectiveAnnualRate > 0.0616m && summary.EffectiveAnnualRate < 0.0618m);
    }

    [TestMethod]
    public void ConstantPrincipalClampsMonthEndDatesAndZeroBalance()
    {
        var terms = new LoanTerms(Guid.NewGuid(), "Eq", "EUR", 1200000, 0.04m, 4,
            new(2024, 1, 31), LoanFrequency.Monthly, LoanAmortizationKind.ConstantPrincipal);
        var summary = LoanCalculator.Compute(terms, Eur);

        Assert.AreEqual(new DateOnly(2024, 2, 29), summary.Rows[0].Date); // leap year!
        Assert.AreEqual(new DateOnly(2024, 3, 31), summary.Rows[1].Date);
        Assert.AreEqual(new DateOnly(2024, 4, 30), summary.Rows[2].Date);
        Assert.AreEqual(new DateOnly(2024, 5, 31), summary.Rows[3].Date);
        Assert.AreEqual(0m, summary.Rows[^1].RemainingPrincipal);
        Assert.AreEqual(12000m, summary.Rows.Sum(r => r.Principal));
    }

    [TestMethod]
    public void SupportsZeroAndThreeDecimalCurrencies()
    {
        var jpy = LoanCalculator.Compute(new LoanTerms(Guid.NewGuid(), "JPY Loan", "JPY", 1_000_000, 0.02m, 12,
            new(2026, 1, 1), LoanFrequency.Monthly, LoanAmortizationKind.ConstantPayment), Jpy);
        Assert.AreEqual(0m, jpy.Rows[^1].RemainingPrincipal);
        Assert.AreEqual(1_000_000m, jpy.Rows.Sum(r => r.Principal));

        var kwd = LoanCalculator.Compute(new LoanTerms(Guid.NewGuid(), "KWD Loan", "KWD", 50_000_000, 0.03m, 12,
            new(2026, 1, 1), LoanFrequency.Monthly, LoanAmortizationKind.ConstantPayment), Kwd);
        Assert.AreEqual(0m, kwd.Rows[^1].RemainingPrincipal);
        Assert.AreEqual(50_000.000m, kwd.Rows.Sum(r => r.Principal));
    }

    [TestMethod]
    public void EarlyRepaymentComparesCostsAndWarnsWhenPenaltyUnknown()
    {
        var terms = new LoanTerms(Guid.NewGuid(), "Immo", "EUR", 10_000_000, 0.04m, 120,
            new(2026, 1, 1), LoanFrequency.Monthly, LoanAmortizationKind.ConstantPayment);

        var unknown = LoanCalculator.CompareEarlyRepayment(terms, Eur, new(12, 20000m, EarlyRepaymentMode.ReduceTerm));
        Assert.IsTrue(unknown.PenaltyUnknownWarning);
        Assert.IsTrue(unknown.InterestSaved > 0m);
        Assert.IsTrue(unknown.After.Rows.Count < unknown.Before.Rows.Count);

        var full = LoanCalculator.CompareEarlyRepayment(terms, Eur, new(0, 100000m, EarlyRepaymentMode.ReducePayment, 500m));
        Assert.IsFalse(full.PenaltyUnknownWarning);
        Assert.AreEqual(500m, full.PenaltyIncluded);
        Assert.AreEqual(0m, full.After.TotalInterest);
    }

    [TestMethod]
    public void LoanIntegrationSeparatesPrincipalTransferFromInterestExpenseAndPersists()
    {
        var pay = new Account(Guid.NewGuid(), "Courant", Eur, 5000m);
        var debt = new Account(Guid.NewGuid(), "Dette", Eur, -10000m);
        var terms = new LoanTerms(Guid.NewGuid(), "Travaux", "EUR", 1_000_000, 0.03m, 24,
            new(2026, 1, 1), LoanFrequency.Monthly, LoanAmortizationKind.ConstantPayment,
            FeesMinor: 10000, InsurancePerPeriodMinor: 1000, PaymentAccountId: pay.Id, DebtAccountId: debt.Id);
        var summary = LoanCalculator.Compute(terms, Eur);
        var plans = LoanIntegration.BuildSchedulePlans(terms, summary, pay, debt);

        Assert.AreEqual(4, plans.Count);
        Assert.AreEqual(1, plans.Count(p => p.Terms.Kind == ScheduleKind.Transfer));
        Assert.AreEqual(3, plans.Count(p => p.Terms.Kind == ScheduleKind.Expense));

        // Duplicate detection: identical regeneration must match and create zero duplicates
        var regenerated = LoanIntegration.BuildSchedulePlans(terms, summary, pay, debt);
        var existing = LoanIntegration.FindExistingSchedules(terms, plans);
        Assert.AreEqual(4, existing.Count);
        Assert.IsTrue(LoanIntegration.SchedulesMatch(existing, regenerated));

        // Modified terms must be detected as different from existing active plans
        var modifiedTerms = terms with { AnnualRate = 0.05m };
        var modifiedPlans = LoanIntegration.BuildSchedulePlans(modifiedTerms, LoanCalculator.Compute(modifiedTerms, Eur), pay, debt);
        Assert.IsFalse(LoanIntegration.SchedulesMatch(existing, modifiedPlans));

        // Retired schedules are excluded from active match (history preserved)
        var retired = plans.Select(p => p with { Retired = true }).ToArray();
        Assert.AreEqual(0, LoanIntegration.FindExistingSchedules(terms, retired).Count);

        var dir = Directory.CreateTempSubdirectory("MonetaLoanM40-").FullName;
        try
        {
            var path = Path.Combine(dir, "loans.moneta");
            var doc = FinancialDocument.New("Loans") with { Accounts = [pay, debt], Loans = [terms] };
            using (var file = MonetaFile.Create(path, doc))
            {
                Assert.AreEqual(1, file.Snapshot.Loans.Count);
                Assert.AreEqual(0.03m, file.Snapshot.Loans[0].AnnualRate);
            }
            var printable = PrintableContent.LoanSchedule(terms, summary, null, L.Culture, L.FormatCulture);
            Assert.AreEqual(2, printable.Sections.Count);
        }
        finally { Directory.Delete(dir, recursive: true); }
    }
}
