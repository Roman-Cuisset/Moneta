using System.Globalization;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moneta.App;
using Moneta.Core;
using Moneta.Core.Imports;
using Moneta.Core.Presentation;
using Moneta.Infrastructure.ExchangeRates;
using Moneta.Infrastructure.Exports;
using Moneta.Infrastructure.Imports;
using Moneta.Infrastructure.Storage;

namespace Moneta.Tests;

[TestClass]
public sealed class Mission52FinancialAccuracyTests
{
    private static readonly Currency Eur = new CurrencyRegistry().Get("EUR");
    private static readonly Currency Byn = new CurrencyRegistry().Get("BYN");
    private static readonly Currency Rub = new CurrencyRegistry().Get("RUB");
    private static readonly Currency Usd = CurrencyCatalog.All.Single(c => c.Code == "USD").ToCurrency();
    private static readonly Currency Jpy = CurrencyCatalog.All.Single(c => c.Code == "JPY").ToCurrency();
    private static readonly Currency Kwd = CurrencyCatalog.All.Single(c => c.Code == "KWD").ToCurrency();
    private static readonly Currency Bhd = CurrencyCatalog.All.Single(c => c.Code == "BHD").ToCurrency();
    private static readonly Currency Tnd = CurrencyCatalog.All.Single(c => c.Code == "TND").ToCurrency();

    private sealed class FixedTimeProvider(DateTimeOffset utcNow, TimeZoneInfo localTimeZone) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
        public override TimeZoneInfo LocalTimeZone => localTimeZone;
    }

    private sealed class InMemoryHistoricalCache : IHistoricalRateCache
    {
        private readonly Dictionary<(RateProvider, DateOnly), OfficialRateSet> _store = [];
        public void Put(OfficialRateSet set) => _store[(set.Provider, set.RequestedDate)] = set;
        public OfficialRateSet? FindForRequestedDate(RateProvider provider, DateOnly requestedDate, CancellationToken cancellationToken = default) =>
            _store.GetValueOrDefault((provider, requestedDate));
        public void Store(RateDownload download, CancellationToken cancellationToken = default) => Put(download.Rates);
    }

    private static string TempDir(string prefix) => Directory.CreateTempSubdirectory(prefix).FullName;

    // -------------------------------------------------------------------------
    // AUD-007 : Custom budgets not starting on day 1 must save, reopen, backup
    // -------------------------------------------------------------------------

    [DataTestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Aud007_CustomBudgetStartingMidMonth_PersistsReopensAndBacksUp(bool isProtected)
    {
        var dir = TempDir("MonetaM52Aud007-");
        try
        {
            var path = Path.Combine(dir, isProtected ? "custom-protected.moneta" : "custom-plain.moneta");
            const string password = "synthetic-m52-custom-budget-pass";
            var customId = Guid.NewGuid();
            using (var ws = new DocumentWorkspace())
            {
                if (isProtected) ws.NewProtected("M52 Custom", path, password);
                else ws.New("M52 Custom");

                var model = ws.Model!;
                var acc = model.AddAccount("Courant", Eur, null, 2000m, null).Account;
                var catId = model.AddReference(ReferenceKind.Category, "Vacances");
                var custom = new BudgetPlan(customId, "Séjour printemps", new DateOnly(2026, 4, 15), "EUR", 85000, [acc.Id], [catId])
                {
                    Kind = BudgetKind.Expense,
                    PeriodKind = BudgetPeriodKind.Custom,
                    EndDate = new DateOnly(2026, 5, 14),
                    AlertThresholds = [75m, 90m, 100m],
                    AlertsEnabled = true
                };
                model.PutBudget(custom);

                if (isProtected) ws.Save();
                else ws.Save(path);
            }

            // Reopen from disk and verify exact round-trip, edit, undo/redo, and save
            using (var reopened = new DocumentWorkspace())
            {
                if (isProtected) reopened.OpenProtected(path, password);
                else reopened.Open(path);

                Assert.AreEqual(1, reopened.Model!.Budgets.Count);
                var loaded = reopened.Model.Budgets[0];
                Assert.AreEqual(customId, loaded.Id);
                Assert.AreEqual(BudgetPeriodKind.Custom, loaded.PeriodKind);
                Assert.AreEqual(new DateOnly(2026, 4, 15), loaded.Month);
                Assert.AreEqual(new DateOnly(2026, 5, 14), loaded.EndDate);
                Assert.AreEqual(new DateOnly(2026, 5, 14), loaded.End);
                Assert.AreEqual(85000L, loaded.PlannedMinor);

                var edited = loaded with { PlannedMinor = 92500, EndDate = new DateOnly(2026, 5, 20) };
                reopened.Model.PutBudget(edited);
                Assert.IsTrue(reopened.Model.UndoDraft());
                Assert.AreEqual(85000L, reopened.Model.Budgets[0].PlannedMinor);
                Assert.IsTrue(reopened.Model.RedoDraft());
                Assert.AreEqual(92500L, reopened.Model.Budgets[0].PlannedMinor);
                reopened.Save();
            }

            using (var afterEdit = new DocumentWorkspace())
            {
                if (isProtected) afterEdit.OpenProtected(path, password);
                else afterEdit.Open(path);
                Assert.AreEqual(92500L, afterEdit.Model!.Budgets[0].PlannedMinor);
                Assert.AreEqual(new DateOnly(2026, 5, 20), afterEdit.Model.Budgets[0].End);
            }
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    // -------------------------------------------------------------------------
    // AUD-008 : Cash-flow projections with loan early repayment deduct lump sum
    // -------------------------------------------------------------------------

    [TestMethod]
    public void Aud008_CashFlowProjectionWithEarlyRepayment_DeductsPrincipalAndPenaltyAndDetectsDeficit()
    {
        var start = new DateOnly(2026, 1, 1);
        var end = new DateOnly(2026, 6, 30);
        var loan = new LoanTerms(
            Guid.NewGuid(), "Prêt travaux", "EUR",
            10_000_000, // 100 000.00 EUR
            0.04m,      // 4% nominal annual
            120,
            start,
            LoanFrequency.Monthly,
            LoanAmortizationKind.ConstantPayment);

        var early = new EarlyRepaymentSpec(AfterInstallment: 2, Amount: 50_000m, Mode: EarlyRepaymentMode.ReducePayment, PenaltyAmount: 1_500m);

        var loanOnly = CashFlowProjectionEngine.Project(
            start, end, Eur,
            new Dictionary<string, decimal> { ["EUR"] = 10_000m }, [Eur],
            [], [], [], ForecastSourceMode.ScheduledOnly, ForecastFxMode.NativeOnly,
            scenario: new ScenarioDefinition("LoanOnly", ExtraLoan: loan));

        var withEarly = CashFlowProjectionEngine.Project(
            start, end, Eur,
            new Dictionary<string, decimal> { ["EUR"] = 10_000m }, [Eur],
            [], [], [], ForecastSourceMode.ScheduledOnly, ForecastFxMode.NativeOnly,
            scenario: new ScenarioDefinition("LoanWithEarly", ExtraLoan: loan, EarlyRepayment: early));

        // Independent check:
        // Disbursing 100 000 + paying 6 installments is around +104k.
        // Paying 50 000 principal + 1 500 penalty at month 2 MUST leave the balance ~50 000 lower than loanOnly!
        Assert.IsNotNull(loanOnly.FinalBalance);
        Assert.IsNotNull(withEarly.FinalBalance);
        Assert.IsTrue(withEarly.FinalBalance!.Value < loanOnly.FinalBalance!.Value - 45_000m,
            $"Early repayment balance ({withEarly.FinalBalance}) must be ~50k below loanOnly ({loanOnly.FinalBalance}).");

        // Overdraft test: start with 0 EUR, loan starts BEFORE horizon (2025-12-01), early repayment of 50 000 + 1 500 triggers immediate deficit!
        var existingLoan = loan with { StartDate = new DateOnly(2025, 12, 1) };
        var deficitProj = CashFlowProjectionEngine.Project(
            new DateOnly(2026, 1, 1), new DateOnly(2026, 6, 30), Eur,
            new Dictionary<string, decimal> { ["EUR"] = 20_000m }, [Eur],
            [], [], [], ForecastSourceMode.ScheduledOnly, ForecastFxMode.NativeOnly,
            scenario: new ScenarioDefinition("DeficitEarly", ExtraLoan: existingLoan, EarlyRepayment: early));

        Assert.IsNotNull(deficitProj.FirstDeficitDate, "Early repayment exceeding cash balance must flag a deficit date.");
        Assert.IsTrue(deficitProj.FinalBalance < 0m);
    }

    // -------------------------------------------------------------------------
    // AUD-012 : EvaluateAnnual respects Monthly vs Annual vs Custom semantics
    // -------------------------------------------------------------------------

    [TestMethod]
    public void Aud012_EvaluateAnnual_DistinguishesMonthlyAnnualAndCustomBudgets()
    {
        var acc = Guid.NewGuid();
        var cat = Guid.NewGuid();
        var subject = new ReportSubject(acc, "Courant", cat, "Alimentation");
        var criteria = new ReportCriteria(new(2026, 1, 1), new(2026, 12, 31), [acc], false, null, Eur, RateProvider.Nbrb, new(2026, 12, 31));
        var flows = new[]
        {
            new ReportLine(subject, new(HistoricalUse.Flow, new(2026, 1, 10), -100m, "EUR", Guid.NewGuid(), 1, HistoricalFlowKind.Expense), -100m, null, null, null),
            new ReportLine(subject, new(HistoricalUse.Flow, new(2026, 3, 15), -200m, "EUR", Guid.NewGuid(), 1, HistoricalFlowKind.Expense), -200m, null, null, null),
            new ReportLine(subject, new(HistoricalUse.Flow, new(2026, 4, 10), -50m, "EUR", Guid.NewGuid(), 1, HistoricalFlowKind.Expense), -50m, null, null, null),
            new ReportLine(subject, new(HistoricalUse.Flow, new(2026, 4, 20), -120m, "EUR", Guid.NewGuid(), 1, HistoricalFlowKind.Expense), -120m, null, null, null),
            new ReportLine(subject, new(HistoricalUse.Flow, new(2026, 5, 10), -80m, "EUR", Guid.NewGuid(), 1, HistoricalFlowKind.Expense), -80m, null, null, null),
            new ReportLine(subject, new(HistoricalUse.Flow, new(2026, 5, 25), -70m, "EUR", Guid.NewGuid(), 1, HistoricalFlowKind.Expense), -70m, null, null, null)
        };
        var report = new ReportContent(ReportContent.CurrentVersion, criteria, [], flows, []);

        // 1. Single-month Monthly budget for March 2026 (500 EUR): must ONLY cover March, NEVER 12 * 500 = 6000!
        var marchBudget = new BudgetPlan(Guid.NewGuid(), "Courses Mars", new(2026, 3, 1), "EUR", 50000, [acc], [cat])
        {
            PeriodKind = BudgetPeriodKind.Monthly
        };
        var marchEval = BudgetAllocation.EvaluateAnnual(marchBudget, report, new(2026, 12, 31));
        Assert.AreEqual(500m, marchEval.TotalPlanned);
        Assert.AreEqual(200m, marchEval.TotalActual);
        Assert.AreEqual(500m, marchEval.Months[2].Planned);
        Assert.AreEqual(200m, marchEval.Months[2].Actual);
        Assert.IsTrue(marchEval.Months.Where(m => m.Month != 3).All(m => m.Planned == 0m && m.Actual == 0m));

        // 2. Annual budget created as 12 * 500 EUR = 6 000 EUR: MUST evaluate to 6 000 EUR across 12 months!
        var (annualMinor, allocs) = BudgetAllocation.ConstantMonthly(50000);
        var annualBudget = new BudgetPlan(Guid.NewGuid(), "Courses Annuel", new(2026, 1, 1), "EUR", annualMinor, [acc], [cat])
        {
            PeriodKind = BudgetPeriodKind.Annual,
            MonthlyAllocationsMinor = allocs
        };
        var annualEval = BudgetAllocation.EvaluateAnnual(annualBudget, report, new(2026, 12, 31));
        Assert.AreEqual(6000m, annualEval.TotalPlanned);
        Assert.AreEqual(620m, annualEval.TotalActual); // 100 + 200 + 50 + 120 + 80 + 70
        Assert.IsTrue(annualEval.Months.All(m => m.Planned == 500m));

        // 3. Custom budget 2026-04-15..2026-05-14 (30 days: 16 in Apr, 14 in May) of 300 EUR:
        // Exact minor allocation: Apr = 160.00 EUR, May = 140.00 EUR, all other months = 0.
        // Flows strictly inside [Apr 15, May 14]: Apr 20 (120) + May 10 (80) = 200 EUR (excludes Apr 10 and May 25!).
        var customBudget = new BudgetPlan(Guid.NewGuid(), "Séjour", new(2026, 4, 15), "EUR", 30000, [acc], [cat])
        {
            PeriodKind = BudgetPeriodKind.Custom,
            EndDate = new(2026, 5, 14)
        };
        var customEval = BudgetAllocation.EvaluateAnnual(customBudget, report, new(2026, 12, 31));
        Assert.AreEqual(300m, customEval.TotalPlanned);
        Assert.AreEqual(200m, customEval.TotalActual);
        Assert.AreEqual(160m, customEval.Months[3].Planned);
        Assert.AreEqual(120m, customEval.Months[3].Actual);
        Assert.AreEqual(140m, customEval.Months[4].Planned);
        Assert.AreEqual(80m, customEval.Months[4].Actual);
        Assert.IsTrue(customEval.Months.Where(m => m.Month is not (4 or 5)).All(m => m.Planned == 0m && m.Actual == 0m));
    }

    // -------------------------------------------------------------------------
    // AUD-013 : BudgetAllocation.Evaluate & EvaluateAnnual enforce currency & scope
    // -------------------------------------------------------------------------

    [TestMethod]
    public void Aud013_BudgetEvaluateAndEvaluateAnnual_RejectCurrencyPeriodAccountAndCategoryMismatches()
    {
        var acc1 = Guid.NewGuid();
        var acc2 = Guid.NewGuid();
        var cat = Guid.NewGuid();
        var eurPlan = new BudgetPlan(Guid.NewGuid(), "Courses", new(2026, 3, 1), "EUR", 50000, [acc1], [cat]);
        var annualEurPlan = new BudgetPlan(Guid.NewGuid(), "Annuel", new(2026, 1, 1), "EUR", 600000, [acc1], [cat])
        {
            PeriodKind = BudgetPeriodKind.Annual
        };

        ReportContent MakeReport(DateOnly from, DateOnly through, Currency target, Guid[] accounts, Guid? catFilter = null) =>
            new(ReportContent.CurrentVersion, new ReportCriteria(from, through, accounts, false, catFilter, target, RateProvider.Nbrb, through), [], [], []);

        // 1. Currency mismatch: EUR budget evaluated against JPY (0 dec) or KWD (3 dec) MUST throw!
        Assert.ThrowsException<ArgumentException>(() => BudgetAllocation.Evaluate(eurPlan, MakeReport(new(2026, 3, 1), new(2026, 3, 31), Jpy, [acc1]), new(2026, 3, 31)));
        Assert.ThrowsException<ArgumentException>(() => BudgetAllocation.Evaluate(eurPlan, MakeReport(new(2026, 3, 1), new(2026, 3, 31), Kwd, [acc1]), new(2026, 3, 31)));
        Assert.ThrowsException<ArgumentException>(() => BudgetAllocation.EvaluateAnnual(annualEurPlan, MakeReport(new(2026, 1, 1), new(2026, 12, 31), Jpy, [acc1]), new(2026, 12, 31)));

        // 2. Partial period: report covers only Mar 1..Mar 15 while budget covers Mar 1..Mar 31
        Assert.ThrowsException<ArgumentException>(() => BudgetAllocation.Evaluate(eurPlan, MakeReport(new(2026, 3, 1), new(2026, 3, 15), Eur, [acc1]), new(2026, 3, 15)));
        Assert.ThrowsException<ArgumentException>(() => BudgetAllocation.EvaluateAnnual(annualEurPlan, MakeReport(new(2026, 1, 1), new(2026, 6, 30), Eur, [acc1]), new(2026, 6, 30)));

        // 3. Missing account: budget covers acc1, report only covers acc2
        Assert.ThrowsException<ArgumentException>(() => BudgetAllocation.Evaluate(eurPlan, MakeReport(new(2026, 3, 1), new(2026, 3, 31), Eur, [acc2]), new(2026, 3, 31)));
        Assert.ThrowsException<ArgumentException>(() => BudgetAllocation.EvaluateAnnual(annualEurPlan, MakeReport(new(2026, 1, 1), new(2026, 12, 31), Eur, [acc2]), new(2026, 12, 31)));

        // 4. Category filter active on report
        Assert.ThrowsException<ArgumentException>(() => BudgetAllocation.Evaluate(eurPlan, MakeReport(new(2026, 3, 1), new(2026, 3, 31), Eur, [acc1], cat), new(2026, 3, 31)));
        Assert.ThrowsException<ArgumentException>(() => BudgetAllocation.EvaluateAnnual(annualEurPlan, MakeReport(new(2026, 1, 1), new(2026, 12, 31), Eur, [acc1], cat), new(2026, 12, 31)));
    }

    // -------------------------------------------------------------------------
    // AUD-019 : UTC vs local timezone in HistoricalValuation.ValidateDate
    // -------------------------------------------------------------------------

    [DataTestMethod]
    [DataRow(2, 22, 30)]  // Paris UTC+2: 2026-04-11 00:30 local = 2026-04-10 22:30 UTC
    [DataRow(9, 16, 0)]   // Tokyo UTC+9: 2026-04-11 01:00 local = 2026-04-10 16:00 UTC
    [DataRow(14, 10, 30)] // Kiritimati UTC+14: 2026-04-12 00:30 local = 2026-04-11 10:30 UTC (for date 2026-04-12)
    public async Task Aud019_PositiveTimezoneMidnight_AllowsPriorEffectiveRateWhenUtcIsPreviousDay(int utcOffsetHours, int utcHour, int utcMinute)
    {
        var tz = TimeZoneInfo.CreateCustomTimeZone($"UTC+{utcOffsetHours}", TimeSpan.FromHours(utcOffsetHours), $"UTC+{utcOffsetHours}", $"UTC+{utcOffsetHours}");
        var utcInstant = new DateTimeOffset(2026, 4, 10, utcHour, utcMinute, 0, TimeSpan.Zero);
        var localToday = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(utcInstant, tz).DateTime);
        var effectiveFriday = localToday.AddDays(-1); // CBR weekend / prior publication

        var cache = new InMemoryHistoricalCache();
        cache.Put(new OfficialRateSet(
            Guid.NewGuid(),
            RateProvider.Cbr,
            "RUB",
            RequestedDate: localToday,
            EffectiveDate: effectiveFriday,
            RetrievedUtc: utcInstant,
            Endpoint: RateProviders.Get(RateProvider.Cbr).Endpoint(localToday),
            PayloadSha256: new string('a', 64),
            Quotes: [new OfficialRateQuote("EUR", 100.00m, 1, "R01239", "978", "Euro")]));

        var clock = new FixedTimeProvider(utcInstant, tz);
        var valuation = new HistoricalValuation(new HistoricalRateResolver(cache, []), clock: clock, byPair: false);
        var result = await valuation.ValueAsync(new HistoricalInput(HistoricalUse.Conversion, localToday, 50m, "EUR"), Rub, RateProvider.Cbr, HistoricalRateAccess.CacheOnly);

        Assert.IsNull(result.Failure, $"Expected valid valuation in UTC+{utcOffsetHours}, got failure {result.Failure}: {result.Detail}");
        Assert.IsNotNull(result.Proof);
        Assert.AreEqual(5000.00m, result.Proof.Value);
    }

    // -------------------------------------------------------------------------
    // AUD-020 : 3-decimal currencies (KWD, BHD, TND) standard input parsing
    // -------------------------------------------------------------------------

    [DataTestMethod]
    [DataRow("KWD", "en-US", "1.235", "1.235")]
    [DataRow("KWD", "fr-FR", "250,375", "250.375")]
    [DataRow("BHD", "en-US", "999.999", "999.999")]
    [DataRow("TND", "fr-FR", "12,500", "12.5")]
    [DataRow("KWD", "fr-FR", "1 250,375", "1250.375")]
    public void Aud020_ThreeDecimalCurrencies_AcceptStandardAmountsInMatchingCulture(string code, string cultureName, string raw, string expectedText)
    {
        var currency = CurrencyCatalog.All.Single(c => c.Code == code).ToCurrency();
        var expected = decimal.Parse(expectedText, CultureInfo.InvariantCulture);
        var prevLang = L.Culture.Name;
        var prevFmt = L.RegionalFormat;
        try
        {
            L.SetRegionalFormat(cultureName);
            var parsed = MoneyInput.ParseLocalized(raw, currency);
            Assert.AreEqual(expected, parsed);
        }
        finally
        {
            L.SetRegionalFormat(prevFmt);
            L.SetLanguage(prevLang);
        }
    }

    [TestMethod]
    public void Aud020_ThreeDecimalCurrencies_StillRejectWrongSeparatorAmbiguityAndPreserveTwoZeroDecimalRules()
    {
        var prevFmt = L.RegionalFormat;
        try
        {
            // In en-US (decimal '.'), "1,235" is ambiguous (looks like 1,235 thousands) -> MUST remain rejected!
            L.SetRegionalFormat("en-US");
            Assert.ThrowsException<ArgumentException>(() => MoneyInput.ParseLocalized("1,235", Kwd));
            Assert.ThrowsException<ArgumentException>(() => MoneyInput.ParseLocalized("1.235", Eur));
            Assert.ThrowsException<ArgumentException>(() => MoneyInput.ParseLocalized("1.235", Jpy));

            // In fr-FR (decimal ','), "1.235" is ambiguous -> MUST remain rejected!
            L.SetRegionalFormat("fr-FR");
            Assert.ThrowsException<ArgumentException>(() => MoneyInput.ParseLocalized("1.235", Kwd));
            Assert.ThrowsException<ArgumentException>(() => MoneyInput.ParseFrench("1,235", Eur));
            Assert.ThrowsException<ArgumentException>(() => MoneyInput.ParseFrench("1,235", Jpy));
        }
        finally { L.SetRegionalFormat(prevFmt); }
    }

    // -------------------------------------------------------------------------
    // AUD-022 : LoanCalculator ConstantPrincipal+ReduceTerm, idx=0 fees, month-end drift
    // -------------------------------------------------------------------------

    [TestMethod]
    public void Aud022_ConstantPrincipalEarlyRepayment_ReduceTermDistinctFromReducePaymentAndConservesTotals()
    {
        // Independent reference:
        // 120 000 EUR, 4% annual (1/3% per month), 120 months, ConstantPrincipal => 1 000 EUR principal/month.
        // After 12 installments: remaining = 108 000 EUR.
        // Early repayment of 48 000 EUR => new balance = 60 000 EUR.
        // ReduceTerm keeps 1 000 EUR/month principal => 60 remaining rows => 72 total rows!
        // ReducePayment spreads 60 000 EUR over 108 months => 555.56 EUR/month => 120 total rows!
        var terms = new LoanTerms(Guid.NewGuid(), "Pro", "EUR", 12_000_000, 0.04m, 120,
            new(2026, 1, 1), LoanFrequency.Monthly, LoanAmortizationKind.ConstantPrincipal,
            FeesMinor: 50000, InsurancePerPeriodMinor: 1000);

        var reduceTerm = LoanCalculator.CompareEarlyRepayment(terms, Eur, new(12, 48_000m, EarlyRepaymentMode.ReduceTerm, 500m));
        var reducePayment = LoanCalculator.CompareEarlyRepayment(terms, Eur, new(12, 48_000m, EarlyRepaymentMode.ReducePayment, 500m));

        Assert.AreEqual(72, reduceTerm.After.Rows.Count, "ConstantPrincipal + ReduceTerm must shorten duration to 72 months.");
        Assert.AreEqual(120, reducePayment.After.Rows.Count, "ConstantPrincipal + ReducePayment must keep 120 months.");
        Assert.IsTrue(reduceTerm.InterestSaved > reducePayment.InterestSaved, "ReduceTerm must save strictly more interest than ReducePayment.");

        // Exact accounting conservation on both modes
        foreach (var cmp in new[] { reduceTerm, reducePayment })
        {
            Assert.AreEqual(0m, cmp.After.Rows[^1].RemainingPrincipal);
            Assert.AreEqual(cmp.After.InitialPrincipal, cmp.After.Rows.Sum(r => r.Principal) + 48_000m);
            Assert.AreEqual(cmp.After.InitialPrincipal + cmp.After.TotalCost, cmp.After.TotalPaid);
        }
    }

    [DataTestMethod]
    [DataRow(20000, false)] // Partial early repayment before 1st installment
    [DataRow(120000, true)] // Full early repayment before 1st installment
    public void Aud022_EarlyRepaymentBeforeFirstInstallment_PreservesFeesInTotalPaidAndTotalCost(int amountInt, bool fullPayoff)
    {
        var terms = new LoanTerms(Guid.NewGuid(), "Immo", "EUR", 12_000_000, 0.04m, 120,
            new(2026, 1, 1), LoanFrequency.Monthly, LoanAmortizationKind.ConstantPayment,
            FeesMinor: 50000); // 500.00 EUR origination fees

        var cmp = LoanCalculator.CompareEarlyRepayment(terms, Eur, new(0, amountInt, EarlyRepaymentMode.ReduceTerm, 100m));
        Assert.AreEqual(600m, cmp.After.TotalFees); // 500 fees + 100 penalty
        Assert.AreEqual(cmp.After.InitialPrincipal + cmp.After.TotalCost, cmp.After.TotalPaid,
            "InitialPrincipal + TotalCost must equal TotalPaid even at AfterInstallment == 0.");
        if (fullPayoff)
        {
            Assert.AreEqual(0, cmp.After.Rows.Count);
            Assert.AreEqual(120_600m, cmp.After.TotalPaid);
        }
        else
        {
            Assert.AreEqual(500m, cmp.After.Rows[0].Fees);
            Assert.AreEqual(0m, cmp.After.Rows[^1].RemainingPrincipal);
        }
    }

    [DataTestMethod]
    [DataRow(2026, 1, 31)]
    [DataRow(2026, 1, 30)]
    [DataRow(2024, 1, 31)] // leap year
    public void Aud022_LoanIntegrationSchedules_DoNotDriftOnMonthEndAnchorDates(int year, int month, int day)
    {
        var pay = new Account(Guid.NewGuid(), "Courant", Eur, 10000m);
        var debt = new Account(Guid.NewGuid(), "Dette", Eur, -12000m);
        var start = new DateOnly(year, month, day);
        var terms = new LoanTerms(Guid.NewGuid(), "EndMonth", "EUR", 1_200_000, 0.04m, 6,
            start, LoanFrequency.Monthly, LoanAmortizationKind.ConstantPayment,
            PaymentAccountId: pay.Id, DebtAccountId: debt.Id);

        var summary = LoanCalculator.Compute(terms, Eur);
        var plans = LoanIntegration.BuildSchedulePlans(terms, summary, pay, debt);
        var principalPlan = plans.Single(p => p.Terms.Kind == ScheduleKind.Transfer);

        var calendar = new ScheduleCalendar([principalPlan], []);
        var occurrences = calendar.Between(start, start.AddYears(2)).ToArray();

        Assert.AreEqual(summary.Rows.Count, occurrences.Length);
        for (var i = 0; i < summary.Rows.Count; i++)
        {
            Assert.AreEqual(summary.Rows[i].Date, occurrences[i].Date, $"Installment {i + 1} date drifted.");
            Assert.AreEqual(ExactMoney.ToMinorUnits(summary.Rows[i].Principal, Eur), occurrences[i].Terms.AmountMinor, $"Installment {i + 1} principal mismatched.");
        }
    }

    // -------------------------------------------------------------------------
    // AUD-027 : Forecast bounds, boundary-crossing transfers, NativeOnly deficit, IncomeTarget
    // -------------------------------------------------------------------------

    [TestMethod]
    public void Aud027_ForecastProjection_ExcludesOutOfHorizonBudgetsProratesPartialMonthsAndDetectsNativeDeficit()
    {
        var acc = Guid.NewGuid();
        var cat = new LedgerCategory(Guid.NewGuid(), "Vie");
        var start = new DateOnly(2026, 4, 16); // 15 remaining days in April (Apr 16..30 out of 30 days = 50%)
        var end = new DateOnly(2026, 4, 30);

        var expiredCustom = new BudgetPlan(Guid.NewGuid(), "Expiré", new(2026, 4, 1), "EUR", 50000, [acc], [cat.Id])
        {
            PeriodKind = BudgetPeriodKind.Custom,
            EndDate = new(2026, 4, 10)
        };
        var futureCustom = new BudgetPlan(Guid.NewGuid(), "Hors horizon", new(2026, 5, 10), "EUR", 50000, [acc], [cat.Id])
        {
            PeriodKind = BudgetPeriodKind.Custom,
            EndDate = new(2026, 5, 20)
        };
        var aprilMonthly = new BudgetPlan(Guid.NewGuid(), "Avril", new(2026, 4, 1), "EUR", 30000, [acc], [cat.Id]);

        var proj = CashFlowProjectionEngine.Project(
            start, end, Eur,
            new Dictionary<string, decimal> { ["EUR"] = 1000m }, [Eur],
            [], [expiredCustom, futureCustom, aprilMonthly], [cat],
            ForecastSourceMode.BudgetAssumptions, ForecastFxMode.NativeOnly);

        // Expired (0) + Future (0) + April prorated 15/30 * 300 = 150 => Final = 850 EUR!
        Assert.AreEqual(850m, proj.FinalBalance);

        // NativeOnly multicurrency deficit detection + collecting ALL missing currencies
        var nativeDeficit = CashFlowProjectionEngine.Project(
            start, end, Eur,
            new Dictionary<string, decimal> { ["EUR"] = -200m, ["USD"] = 500m, ["JPY"] = 10000m }, [Eur, Usd, Jpy],
            [], [], [], ForecastSourceMode.ScheduledOnly, ForecastFxMode.NativeOnly);

        Assert.IsNull(nativeDeficit.FinalBalance);
        Assert.AreEqual(start, nativeDeficit.FirstDeficitDate, "NativeOnly with negative EUR must still flag deficit.");
        Assert.IsTrue(nativeDeficit.Points[0].IsDeficit);
        CollectionAssert.Contains(nativeDeficit.MissingCurrencies.ToArray(), "USD");
        CollectionAssert.Contains(nativeDeficit.MissingCurrencies.ToArray(), "JPY");

        // ManualRateHypothesis with multiple missing currencies must collect ALL of them (not stop at first!)
        var multiMissing = CashFlowProjectionEngine.Project(
            start, end, Eur,
            new Dictionary<string, decimal> { ["EUR"] = 100m, ["USD"] = 50m, ["JPY"] = 1000m }, [Eur, Usd, Jpy],
            [], [], [], ForecastSourceMode.ScheduledOnly, ForecastFxMode.ManualRateHypothesis);
        CollectionAssert.Contains(multiMissing.MissingCurrencies.ToArray(), "USD");
        CollectionAssert.Contains(multiMissing.MissingCurrencies.ToArray(), "JPY");
    }

    [TestMethod]
    public async Task Aud027_ReportForecast_BoundaryCrossingTransferCountsAsCashFlow()
    {
        var checking = new Account(Guid.NewGuid(), "Courant", Eur, 5000m);
        var debt = new Account(Guid.NewGuid(), "Dette prêt", Eur, -10000m);
        var today = new DateOnly(2026, 4, 1);
        var plan = new SchedulePlan(Guid.NewGuid(),
            new ScheduleTerms(ScheduleKind.Transfer, checking.Id, 80000, "Remboursement capital", DestinationId: debt.Id, DestinationMinor: 80000),
            new ScheduleRule(ScheduleUnit.Once), new DateOnly(2026, 4, 10));
        var doc = FinancialDocument.New("TransferScope") with { Accounts = [checking, debt], Schedules = [plan] };

        var forecast = new ReportForecast(new HistoricalValuation(new HistoricalRateResolver(new InMemoryHistoricalCache(), [])));

        // Scope = checking ONLY (debt excluded) => outgoing transfer is a REAL cash outflow!
        var singleScope = new ReportCriteria(today, new(2026, 4, 30), [checking.Id], false, null, Eur, RateProvider.Nbrb, today);
        var rows = await forecast.GenerateAsync(doc, singleScope, today, false, HistoricalRateAccess.CacheOnly);
        Assert.AreEqual(1, rows.Count);
        Assert.AreEqual(ForecastValuation.Native, rows[0].Status);
        Assert.IsFalse(rows[0].IsIncome);
        Assert.AreEqual(800m, rows[0].Native);

        var proj = CashFlowProjectionEngine.Project(today, new(2026, 4, 30), Eur,
            new Dictionary<string, decimal> { ["EUR"] = 5000m }, [Eur],
            rows, [], [], ForecastSourceMode.ScheduledOnly, ForecastFxMode.NativeOnly, selectedAccountIds: [checking.Id]);
        Assert.AreEqual(4200m, proj.FinalBalance);
    }

    [TestMethod]
    public void Aud027_IncomeTarget_IsOnTrackBeforePeriodEndAndShortfallAtOrAfterEnd()
    {
        var acc = Guid.NewGuid();
        var cat = Guid.NewGuid();
        var criteria = new ReportCriteria(new(2026, 3, 1), new(2026, 3, 31), [acc], false, null, Eur, RateProvider.Nbrb, new(2026, 3, 31));
        var report = new ReportContent(ReportContent.CurrentVersion, criteria, [], [], []);
        var plan = new BudgetPlan(Guid.NewGuid(), "Salaire", new(2026, 3, 1), "EUR", 300_000, [acc], [cat])
        {
            Kind = BudgetKind.IncomeTarget
        };

        // Day 1 of the month (before payday): must be OnTrack, NOT IncomeShortfall!
        var day1 = BudgetAllocation.Evaluate(plan, report, new(2026, 3, 1));
        Assert.AreEqual(BudgetAlertLevel.OnTrack, day1.AlertLevel);

        // Mid-month: still OnTrack!
        var mid = BudgetAllocation.Evaluate(plan, report, new(2026, 3, 15));
        Assert.AreEqual(BudgetAlertLevel.OnTrack, mid.AlertLevel);

        // End of month with 0 income received: IncomeShortfall!
        var end = BudgetAllocation.Evaluate(plan, report, new(2026, 3, 31));
        Assert.AreEqual(BudgetAlertLevel.IncomeShortfall, end.AlertLevel);
    }

    // -------------------------------------------------------------------------
    // AUD-030 : Pre-introduction currency in Inforeuro / Fed must not reject whole batch
    // -------------------------------------------------------------------------

    [TestMethod]
    public void Aud030_InforeuroAndFedParsers_SkipPreIntroductionQuotesInsteadOfRejectingEntireBatch()
    {
        // Inforeuro March 2025 (effective = 2025-03-01) contains XCG (introduced 2025-03-31) alongside USD & GBP
        var inforeuroJson = Encoding.UTF8.GetBytes("""
            [
              {"isoA3Code":"USD","value":1.0815,"currency":"US Dollar"},
              {"isoA3Code":"GBP","value":0.8350,"currency":"Pound Sterling"},
              {"isoA3Code":"XCG","value":1.9358,"currency":"Caribbean Guilder"}
            ]
            """);
        var inforeuroDate = new DateOnly(2025, 3, 31);
        var inforeuro = OfficialRateParsers.Parse(
            RateProvider.Inforeuro, inforeuroDate,
            new DateTimeOffset(2025, 4, 1, 12, 0, 0, TimeSpan.Zero),
            RateProviders.Get(RateProvider.Inforeuro).Endpoint(inforeuroDate),
            inforeuroJson);

        Assert.IsTrue(inforeuro.Rates.Quotes.Any(q => q.CurrencyCode == "USD"));
        Assert.IsTrue(inforeuro.Rates.Quotes.Any(q => q.CurrencyCode == "GBP"));
        Assert.IsFalse(inforeuro.Rates.Quotes.Any(q => q.CurrencyCode == "XCG"), "Pre-introduction XCG must be filtered out of 2025-03-01 table.");

        // Fed H.10 on 2017-06-15 contains VEB/RXI_N.B.VES (VES introduced 2018-08-20) alongside EUR
        var fedXml = Encoding.UTF8.GetBytes("""
            <message:MessageGroup xmlns:message="http://www.SDMX.org/resources/SDMXML/schemas/v1_0/message"
                                  xmlns:frb="http://www.federalreserve.gov/structure/compact/H10_H10">
              <frb:Series FX="EUR" SERIES_NAME="RXI$US_N.B.EU">
                <frb:Obs TIME_PERIOD="2017-06-15" OBS_VALUE="1.1150" />
              </frb:Series>
              <frb:Series FX="VEB" SERIES_NAME="RXI_N.B.VES">
                <frb:Obs TIME_PERIOD="2017-06-15" OBS_VALUE="9.9750" />
              </frb:Series>
            </message:MessageGroup>
            """);
        var fedDate = new DateOnly(2017, 6, 15);
        var fed = OfficialRateParsers.Parse(
            RateProvider.Fed, fedDate,
            new DateTimeOffset(2017, 6, 16, 12, 0, 0, TimeSpan.Zero),
            RateProviders.Get(RateProvider.Fed).Endpoint(fedDate),
            fedXml);

        Assert.IsTrue(fed.Rates.Quotes.Any(q => q.CurrencyCode == "EUR"));
        Assert.IsFalse(fed.Rates.Quotes.Any(q => q.CurrencyCode == "VES"), "Pre-2018-08-20 VEB/VES must be skipped without rejecting EUR.");
    }

    // -------------------------------------------------------------------------
    // AUD-038 : Real-world OFX 1.x SGML, CSV negative debits & thousands, QIF
    // -------------------------------------------------------------------------

    [TestMethod]
    public void Aud038_BankStatementReader_HandlesEmptyOfxLeafTagsCsvNegativeDebitThousandsAndQifCase()
    {
        // 1. OFX 1.x SGML with empty unclosed leaf tags <CHECKNUM> and <MEMO>
        var ofxSgml = """
            OFXHEADER:100
            DATA:OFXSGML
            VERSION:102

            <OFX>
            <BANKMSGSRSV1>
            <STMTTRNRS>
            <STMTRS>
            <CURDEF>EUR
            <BANKACCTFROM>
            <BANKID>30004
            <ACCTID>FR7600001
            </BANKACCTFROM>
            <BANKTRANLIST>
            <STMTTRN>
            <TRNTYPE>DEBIT
            <DTPOSTED>20260401
            <TRNAMT>-42.50
            <FITID>TX-1
            <CHECKNUM>
            <NAME>BOULANGERIE
            <MEMO>
            </STMTTRN>
            </BANKTRANLIST>
            </STMTRS>
            </STMTTRNRS>
            </BANKMSGSRSV1>
            </OFX>
            """;
        var ofxResult = BankStatementReader.Read(Encoding.UTF8.GetBytes(ofxSgml), new BankImportOptions(BankImportFormat.Ofx));
        Assert.AreEqual(1, ofxResult.Rows.Count);
        Assert.IsNull(ofxResult.Rows[0].Issue);
        Assert.AreEqual(42.50m, ofxResult.Rows[0].Draft!.Amount);
        Assert.AreEqual("BOULANGERIE", ofxResult.Rows[0].Draft!.Label);

        // 2. CSV with negative number in dedicated Debit column + thousands separators (space & dot)
        var csv = "Date;Libellé;Débit;Crédit;Devise\r\n" +
                  "01/04/2026;Loyer;-1 250,50;;EUR\r\n" +
                  "02/04/2026;Salaire;;3.450,25;EUR\r\n";
        var csvResult = BankStatementReader.Read(Encoding.UTF8.GetBytes(csv),
            new BankImportOptions(BankImportFormat.Csv, Separator: ";", DecimalSeparator: ",",
                Columns: new(Amount: 0, Debit: 3, Credit: 4, Currency: 5)));
        Assert.AreEqual(2, csvResult.Rows.Count);
        Assert.IsNull(csvResult.Rows[0].Issue);
        Assert.AreEqual(TransactionDirection.Debit, csvResult.Rows[0].Draft!.Direction);
        Assert.AreEqual(1250.50m, csvResult.Rows[0].Draft!.Amount);
        Assert.IsNull(csvResult.Rows[1].Issue);
        Assert.AreEqual(TransactionDirection.Credit, csvResult.Rows[1].Draft!.Direction);
        Assert.AreEqual(3450.25m, csvResult.Rows[1].Draft!.Amount);

        // 3. CSV malformed header throws FormatException (not raw MalformedLineException)
        var badHeaderCsv = "\"Unclosed header;Col2\r\n01/04/2026;Test;10.00\r\n";
        Assert.ThrowsException<FormatException>(() =>
            BankStatementReader.Read(Encoding.UTF8.GetBytes(badHeaderCsv), new BankImportOptions(BankImportFormat.Csv, Separator: ";")));

        // 4. QIF with thousands separator and lowercase 'c'/'r' cleared statuses
        var qif = "!Type:Bank\nD04/01/2026\nT-1,234.56\nPLoyer\nCc\n^\nD04/02/2026\nT2,500.00\nPSalaire\nCr\n^\n";
        var qifResult = BankStatementReader.Read(Encoding.UTF8.GetBytes(qif),
            new BankImportOptions(BankImportFormat.Qif, DateFormat: "MM/dd/yyyy", DecimalSeparator: "."));
        Assert.AreEqual(2, qifResult.Rows.Count);
        Assert.IsNull(qifResult.Rows[0].Issue);
        Assert.AreEqual(1234.56m, qifResult.Rows[0].Draft!.Amount);
        Assert.AreEqual(ReconciliationStatus.Marked, qifResult.Rows[0].Status);
        Assert.AreEqual(2500.00m, qifResult.Rows[1].Draft!.Amount);
        Assert.AreEqual(ReconciliationStatus.Marked, qifResult.Rows[1].Status);
    }

    // -------------------------------------------------------------------------
    // AUD-039 : PrintableContent.Report TypedRows preserves subcategories
    // -------------------------------------------------------------------------

    [TestMethod]
    public void Aud039_PrintableReportTypedRows_PreservesSubcategoryLikePdfRows()
    {
        var acc = Guid.NewGuid();
        var cat = Guid.NewGuid();
        var sub = Guid.NewGuid();
        var criteria = new ReportCriteria(new(2026, 3, 1), new(2026, 3, 31), [acc], false, null, Eur, RateProvider.Nbrb, new(2026, 3, 31));
        var subject = new ReportSubject(acc, "Courant", cat, "Alimentation", sub, "Restaurant");
        var line = new ReportLine(subject, new(HistoricalUse.Flow, new(2026, 3, 5), -45m, "EUR", Guid.NewGuid(), 1, HistoricalFlowKind.Expense), -45m, null, null, null);
        var report = new ReportContent(ReportContent.CurrentVersion, criteria, [], [line], []);

        var printable = PrintableContent.Report(report, "Rapport", CultureInfo.GetCultureInfo("fr-FR"));
        var movements = printable.Sections.Single(s => s.TypedRows is not null && s.Rows.Any(r => r.Contains("Alimentation / Restaurant")));
        var typedRow = movements.TypedRows!.Single();

        Assert.AreEqual("Alimentation / Restaurant", typedRow[2].Value);
    }

    // -------------------------------------------------------------------------
    // AUD-040 : Investment CostMethod lock, LatestCurrencyBreakdown & stale quote
    // -------------------------------------------------------------------------

    [TestMethod]
    public async Task Aud040_Investments_LockCostMethodWhenUsedAndIncludeInNetWorthBreakdownAndPriorQuoteFlag()
    {
        var cash = new Account(Guid.NewGuid(), "Espèces", Eur, 1000m);
        var portfolio = new InvestmentPortfolio(Guid.NewGuid(), "PEA", "EUR", InvestmentCostMethod.Fifo, IncludeInNetWorth: true, CashAccountId: cash.Id);
        var asset = new InvestmentAsset(Guid.NewGuid(), "ETF World", "CW8", InvestmentAssetKind.Etf, "USD", 0);
        var buy = new InvestmentTrade(Guid.NewGuid(), 1, portfolio.Id, new(2026, 1, 10), InvestmentKind.Buy,
            AssetId: asset.Id, Quantity: 10m, UnitPrice: 100m, Gross: 1000m, Fee: 0m,
            SettlementCode: "USD", SettlementPerQuote: 1m, ReferencePerSettlement: 0.90m, RateSource: "Manual");
        var staleQuote = new InvestmentQuote(Guid.NewGuid(), asset.Id, new(2026, 1, 10), 110m, "Manual");

        var book = new InvestmentBook([portfolio], [asset], [buy], [staleQuote]);

        // 1. Changing CostMethod on a portfolio with trades MUST be rejected!
        var changedBook = book with { Portfolios = [portfolio with { CostMethod = InvestmentCostMethod.WeightedAverage }] };
        Assert.ThrowsException<ArgumentException>(() => InvestmentRules.ValidateIdentityEdits(book, changedBook));

        // 2. IncludeInNetWorthAsync must include USD investment in LatestCurrencyBreakdown AND set UsesPriorQuote = true!
        var doc = FinancialDocument.New("InvM52") with { Currencies = [Eur, Usd], Accounts = [cash], Investments = book };
        var valDate = new DateOnly(2026, 1, 20); // quote is from 2026-01-10 (< valDate!)
        var cache = new InMemoryHistoricalCache();
        cache.Put(new OfficialRateSet(
            Guid.NewGuid(), RateProvider.Ecb, "EUR", valDate, valDate,
            new DateTimeOffset(2026, 1, 20, 16, 0, 0, TimeSpan.Zero),
            RateProviders.Get(RateProvider.Ecb).Endpoint(valDate),
            new string('b', 64),
            [new OfficialRateQuote("USD", 1.10m, 1, "USD", UnitsPerReference: true)]));

        var fx = new HistoricalValuation(new HistoricalRateResolver(cache, []), byPair: false);
        var bankPoint = new NetWorthPoint(valDate,
            [new NetWorthAccountPoint(cash.Id, cash.Name, "EUR", 1000m, 1000m, null, null, null)],
            1000m, 0m, 1000m, [], UsesPriorQuote: false, UsesFallback: false);
        var bankSeries = new NetWorthSeries(Eur, [bankPoint], null, [], [new AssetCurrencyBreakdown("EUR", 1000m, 1000m, 1, true)]);

        var combined = await new InvestmentValuation(fx).IncludeInNetWorthAsync(
            doc, bankSeries, [valDate], Eur, RateProvider.Ecb, HistoricalRateAccess.CacheOnly);

        Assert.IsTrue(combined.Points[0].UsesPriorQuote, "Stale asset quote (Jan 10 for Jan 20) must set UsesPriorQuote = true.");
        var usdBreakdown = combined.LatestCurrencyBreakdown.FirstOrDefault(b => b.CurrencyCode == "USD");
        Assert.IsNotNull(usdBreakdown, "LatestCurrencyBreakdown must include USD investment exposure.");
        Assert.AreEqual(1100m, usdBreakdown.NativeTotal); // 10 * 110 USD
        Assert.AreEqual(1000m, usdBreakdown.ConvertedTotal); // 1100 / 1.10 = 1000.00 EUR
        Assert.IsTrue(usdBreakdown.Complete);
    }

    // -------------------------------------------------------------------------
    // AUD-041 : Feb 29 comparison, year 0001 guard, ExpenseDistribution others, orphan subcategory rule
    // -------------------------------------------------------------------------

    [TestMethod]
    public void Aud041_AnalyticsLeapYearUnderflowOthersMissingAndOrphanRuleSubcategory()
    {
        // 1. Feb 2025 vs PreviousYear -> must include Feb 29, 2024!
        var prevFeb = PeriodRange.ForComparison(new(2025, 2, 1), new(2025, 2, 28), ReportComparisonMode.PreviousYear);
        Assert.AreEqual(new PeriodRange(new(2024, 2, 1), new(2024, 2, 29)), prevFeb);

        // 2. Near year 0001 must return null cleanly without throwing ArgumentOutOfRangeException
        var underflow = PeriodRange.ForComparison(new(1, 3, 1), new(1, 5, 31), ReportComparisonMode.PreviousPeriod);
        Assert.IsNull(underflow);

        // 3. ExpenseDistribution "others" must preserve Eligible and Missing counts from tail categories
        var acc = Guid.NewGuid();
        var criteria = new ReportCriteria(new(2026, 3, 1), new(2026, 3, 31), [acc], false, null, Eur, RateProvider.Nbrb, new(2026, 3, 31));
        var lines = new List<ReportLine>();
        for (var i = 1; i <= 4; i++)
        {
            var catId = Guid.NewGuid();
            var subj = new ReportSubject(acc, "Courant", catId, $"Cat{i}");
            lines.Add(new ReportLine(subj, new(HistoricalUse.Flow, new(2026, 3, i), -(100m - i * 10m), "EUR", Guid.NewGuid(), 1, HistoricalFlowKind.Expense), -(100m - i * 10m), null, null, null));
            if (i == 4) // tail category has a missing FX line
                lines.Add(new ReportLine(subj, new(HistoricalUse.Flow, new(2026, 3, i), -20m, "USD", Guid.NewGuid(), 1, HistoricalFlowKind.Expense), null, null, HistoricalFailure.MissingRate, "missing"));
        }
        var report = new ReportContent(ReportContent.CurrentVersion, criteria, [], lines, []);
        var dist = report.ExpenseDistribution(maxCategories: 3);
        var others = dist.Single(g => g.Key == "others");
        Assert.AreEqual(3, others.Total.Eligible); // Cat3 (1) + Cat4 (2)
        Assert.AreEqual(1, others.Total.Missing);  // Cat4 missing USD line
        Assert.IsFalse(others.Total.Complete);

        // 4. CategoryRule.Validate rejects orphan SubcategoryId without CategoryId
        var rootCat = new LedgerCategory(Guid.NewGuid(), "Transport");
        var subCat = new LedgerCategory(Guid.NewGuid(), "Train", rootCat.Id);
        var doc = FinancialDocument.New("RuleOrphan") with { Categories = [rootCat, subCat] };
        var orphanRule = new CategoryRule(Guid.NewGuid(), "Orphan", 1, true, new RuleConditions(LabelValue: "SNCF"),
            CategoryId: null, SubcategoryId: subCat.Id);
        Assert.ThrowsException<ArgumentException>(() => orphanRule.Validate(doc));
    }

    // -------------------------------------------------------------------------
    // AUD-042 : Extra field formula validation (/0, /3) & lock when in use
    // -------------------------------------------------------------------------

    [TestMethod]
    public void Aud042_ExtraFields_RejectDivByZeroAndNonTerminatingDivisorAtDefinitionAndBlockFormulaChangeInUse()
    {
        var fDivZero = new ExtraFieldDefinition(Guid.NewGuid(), "Div0", ExtraFieldKind.Number, "{amount} / 0");
        var fDivThree = new ExtraFieldDefinition(Guid.NewGuid(), "Div3", ExtraFieldKind.Number, "{amount} / 3");
        var fDivTwo = new ExtraFieldDefinition(Guid.NewGuid(), "Half", ExtraFieldKind.Number, "{amount} / 2");
        var fConstExact = new ExtraFieldDefinition(Guid.NewGuid(), "ConstExact", ExtraFieldKind.Number, "{amount} + 6 / 3");

        Assert.ThrowsException<ArgumentException>(() => ExtraFields.ValidateDefinitions([fDivZero]));
        Assert.ThrowsException<ArgumentException>(() => ExtraFields.ValidateDefinitions([fDivThree]));
        ExtraFields.ValidateDefinitions([fDivTwo, fConstExact]);

        // Formula modification on a field already in use must be rejected in MainViewModel and MonetaFile
        var dir = TempDir("MonetaM52Aud042-");
        try
        {
            var path = Path.Combine(dir, "extra.moneta");
            using var ws = new DocumentWorkspace();
            ws.New("ExtraM52");
            var model = ws.Model!;
            model.AddAccount("Courant", Eur, null, 100m, null);
            model.SelectedAccount = model.Accounts[0];
            model.SetExtraFieldDefinitions([fDivTwo]);
            model.AddTransaction(new TransactionDraft(new(2026, 4, 1), 100m, TransactionDirection.Debit, "Test"));
            ws.Save(path);

            Assert.ThrowsException<InvalidOperationException>(() =>
                model.SetExtraFieldDefinitions([fDivTwo with { Formula = "{amount} / 4" }]));
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    // -------------------------------------------------------------------------
    // AUD-049 : ScheduleTerms.Method max 80, ReportCalendarCell.Average(0), InvestmentQuoteCsv BOM & Z
    // -------------------------------------------------------------------------

    [TestMethod]
    public void Aud049_ScheduleMethodLengthCalendarAverageZeroAndQuoteCsvBomAndZulu()
    {
        // 1. ScheduleTerms.Method max length must match FinancialRules (80, not 120)
        var acc = new Account(Guid.NewGuid(), "Courant", Eur, 0m);
        var accounts = new Dictionary<Guid, Account> { [acc.Id] = acc };
        var validTerms = new ScheduleTerms(ScheduleKind.Expense, acc.Id, 1000, "Test", Method: new string('A', 80));
        validTerms.Validate(accounts);
        var tooLongTerms = new ScheduleTerms(ScheduleKind.Expense, acc.Id, 1000, "Test", Method: new string('A', 81));
        Assert.ThrowsException<ArgumentException>(() => tooLongTerms.Validate(accounts));

        // 2. ReportCalendarCell.Average(0, Eur) throws ArgumentOutOfRangeException (not RateException)
        var cell = new ReportCalendarCell(100m, 1, 0);
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => cell.Average(0, Eur));

        // 3. InvestmentQuoteCsv accepts UTF-8 BOM and 'Z' ISO-8601 observed_at suffix
        var asset = new InvestmentAsset(Guid.NewGuid(), "Action", "ACT", InvestmentAssetKind.Stock, "EUR", 0);
        var book = new InvestmentBook([], [asset], [], []);
        var csvBody = $"asset_id,date,currency,price,source,observed_at\r\n{asset.Id:D},2026-04-01,EUR,123.45,Excel,2026-04-01T15:30:00Z\r\n";
        var withBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true).GetPreamble()
            .Concat(Encoding.UTF8.GetBytes(csvBody)).ToArray();
        using var ms = new MemoryStream(withBom);
        var quotes = InvestmentQuoteCsv.Parse(ms, book);
        Assert.AreEqual(1, quotes.Count);
        Assert.AreEqual(123.45m, quotes[0].Price);
        Assert.AreEqual(new DateTimeOffset(2026, 4, 1, 15, 30, 0, TimeSpan.Zero), quotes[0].ObservedAt);
    }

    // -------------------------------------------------------------------------
    // AUD-014 : Exact official forecast FX rate (never derived from rounded 0.01)
    //           and coverage of foreign accounts without scheduled rows
    // -------------------------------------------------------------------------

    [TestMethod]
    public async Task Aud014_ReportForecastResolveLatestRates_UsesExactOfficialQuoteEvenWithTinyScheduleOrNoSchedule()
    {
        var today = new DateOnly(2026, 4, 10);
        var cache = new InMemoryHistoricalCache();
        // ECB quote: 1 EUR = 1.1234 USD => 1 USD = 1 / 1.1234 EUR = 0.8901548869503294...
        // Note: 0.01 USD converts to 0.01 EUR (rounded), whose naive ratio 0.01 / 0.01 = 1.00 would create a +12.34% error!
        cache.Put(new OfficialRateSet(
            Guid.NewGuid(), RateProvider.Ecb, "EUR", today, today,
            new DateTimeOffset(2026, 4, 10, 16, 0, 0, TimeSpan.Zero),
            RateProviders.Get(RateProvider.Ecb).Endpoint(today),
            new string('c', 64),
            [
                new OfficialRateQuote("USD", 1.1234m, 1, "USD", UnitsPerReference: true),
                new OfficialRateQuote("JPY", 162.50m, 1, "JPY", UnitsPerReference: true)
            ]));

        var valuation = new HistoricalValuation(new HistoricalRateResolver(cache, []), byPair: false);
        var forecast = new ReportForecast(valuation);

        // Both USD (tiny 0.01 schedule) and JPY (foreign account with ZERO schedules!) must get exact unit rates.
        var (rates, dates) = await forecast.ResolveLatestRatesAsync(["EUR", "USD", "JPY"], Eur, RateProvider.Ecb, today, HistoricalRateAccess.CacheOnly);

        Assert.AreEqual(2, rates.Count);
        Assert.AreEqual(today, dates["USD"]);
        Assert.AreEqual(today, dates["JPY"]);

        // Independent reference: 10 000 USD / 1.1234 = 8901.5488695... => 8901.55 EUR (NOT 10 000.00 EUR!)
        // 162 500 JPY / 162.50 = 1000.00 EUR
        var proj = CashFlowProjectionEngine.Project(
            today, today.AddDays(30), Eur,
            new Dictionary<string, decimal> { ["USD"] = 10_000m, ["JPY"] = 162_500m },
            [Eur, Usd, Jpy], [], [], [],
            ForecastSourceMode.ScheduledOnly, ForecastFxMode.LatestOfficialHypothesis,
            rates, dates);

        Assert.AreEqual(9901.55m, proj.FinalBalance);
        Assert.AreEqual(0, proj.MissingCurrencies.Count);
    }

    // -------------------------------------------------------------------------
    // AUD-037 : Budget alert thresholds parsing & formatting across locales
    // -------------------------------------------------------------------------

    [DataTestMethod]
    [DataRow("fr-FR", "85,5; 100", new[] { "85.5", "100" })]
    [DataRow("fr-FR", "75; 90; 100", new[] { "75", "90", "100" })]
    [DataRow("fr-FR", "75, 90, 100", new[] { "75", "90", "100" })]
    [DataRow("fr-FR", "85,5, 100", new[] { "85.5", "100" })]
    [DataRow("fr-FR", "85,5", new[] { "85.5" })]
    [DataRow("de-DE", "70,25; 85,5; 100", new[] { "70.25", "85.5", "100" })]
    [DataRow("ru-RU", "80,5; 95,5", new[] { "80.5", "95.5" })]
    [DataRow("en-US", "75.5, 90, 100", new[] { "75.5", "90", "100" })]
    [DataRow("en-US", "85.5; 100", new[] { "85.5", "100" })]
    public void Aud037_BudgetAlertThresholds_ParseAndRoundTripWithoutLocaleCorruption(string cultureName, string input, string[] expectedStrings)
    {
        var culture = CultureInfo.GetCultureInfo(cultureName);
        var expected = expectedStrings.Select(s => decimal.Parse(s, CultureInfo.InvariantCulture)).ToArray();

        var parsed = BudgetAllocation.ParseAlertThresholds(input, culture);
        CollectionAssert.AreEqual(expected, parsed);

        // Round-trip Format -> Parse must be exact
        var formatted = BudgetAllocation.FormatAlertThresholds(parsed, culture);
        var reparsed = BudgetAllocation.ParseAlertThresholds(formatted, culture);
        CollectionAssert.AreEqual(expected, reparsed);
    }

    // -------------------------------------------------------------------------
    // Parameterized Multicurrency Invariants (0, 2, 3 decimals: JPY, EUR, BYN, RUB, KWD, BHD, TND)
    // -------------------------------------------------------------------------

    [DataTestMethod]
    [DataRow("JPY", 1_000_000L, "0.02", 24, 6, "200000")]
    [DataRow("EUR", 10_000_000L, "0.045", 60, 12, "25000")]
    [DataRow("BYN", 5_000_000L, "0.12", 36, 6, "10000")]
    [DataRow("RUB", 50_000_000L, "0.15", 48, 12, "100000")]
    [DataRow("KWD", 50_000_000L, "0.035", 36, 6, "10000")]
    [DataRow("BHD", 25_000_000L, "0.05", 24, 4, "5000")]
    [DataRow("TND", 30_000_000L, "0.08", 36, 6, "6000")]
    public void MulticurrencyInvariants_LoanAmortizationAndEarlyRepaymentConserveExactPrincipalAndCost(
        string code, long principalMinor, string annualRateText, int termMonths, int afterInstallment, string earlyAmountText)
    {
        var currency = CurrencyCatalog.All.Single(c => c.Code == code).ToCurrency();
        var rate = decimal.Parse(annualRateText, CultureInfo.InvariantCulture);
        var earlyAmt = decimal.Parse(earlyAmountText, CultureInfo.InvariantCulture);

        foreach (var kind in new[] { LoanAmortizationKind.ConstantPayment, LoanAmortizationKind.ConstantPrincipal })
        {
            var terms = new LoanTerms(Guid.NewGuid(), $"Loan-{code}-{kind}", code, principalMinor, rate, termMonths,
                new(2026, 1, 31), LoanFrequency.Monthly, kind, FeesMinor: 500, InsurancePerPeriodMinor: 100);
            var baseSchedule = LoanCalculator.Compute(terms, currency);

            Assert.AreEqual(0m, baseSchedule.Rows[^1].RemainingPrincipal);
            Assert.AreEqual(baseSchedule.InitialPrincipal, baseSchedule.Rows.Sum(r => r.Principal));
            Assert.AreEqual(baseSchedule.InitialPrincipal + baseSchedule.TotalCost, baseSchedule.TotalPaid);
            Assert.AreEqual(baseSchedule.TotalPaid, baseSchedule.Rows.Sum(r => r.TotalPayment));

            var cmpTerm = LoanCalculator.CompareEarlyRepayment(terms, currency, new(afterInstallment, earlyAmt, EarlyRepaymentMode.ReduceTerm, 0m));
            var cmpPay = LoanCalculator.CompareEarlyRepayment(terms, currency, new(afterInstallment, earlyAmt, EarlyRepaymentMode.ReducePayment, 0m));

            Assert.IsTrue(cmpTerm.After.Rows.Count < cmpPay.After.Rows.Count, $"{code}/{kind}: ReduceTerm must shorten duration vs ReducePayment.");
            foreach (var cmp in new[] { cmpTerm, cmpPay })
            {
                Assert.AreEqual(0m, cmp.After.Rows[^1].RemainingPrincipal);
                Assert.AreEqual(cmp.After.InitialPrincipal, cmp.After.Rows.Sum(r => r.Principal) + cmp.PrincipalApplied);
                Assert.AreEqual(cmp.After.InitialPrincipal + cmp.After.TotalCost, cmp.After.TotalPaid);
                Assert.AreEqual(cmp.After.TotalPaid, cmp.After.Rows.Sum(r => r.TotalPayment) + cmp.LumpSumTotal);
            }
        }
    }

    [DataTestMethod]
    [DataRow("JPY", 10001L)]
    [DataRow("EUR", 100001L)]
    [DataRow("KWD", 1000001L)]
    [DataRow("TND", 333333L)]
    public void MulticurrencyInvariants_CustomBudgetApportionmentConservesExactMinorUnits(string code, long plannedMinor)
    {
        var acc = Guid.NewGuid();
        var cat = Guid.NewGuid();
        // Cross-year custom budget: 2026-11-15 .. 2027-02-14 (touches 4 calendar months across 2 years)
        var plan = new BudgetPlan(Guid.NewGuid(), $"Custom-{code}", new(2026, 11, 15), code, plannedMinor, [acc], [cat])
        {
            PeriodKind = BudgetPeriodKind.Custom,
            EndDate = new(2027, 2, 14)
        };
        long sum = 0;
        for (var m = 1; m <= 12; m++)
        {
            sum += BudgetAllocation.MonthPlannedMinor(plan, 2026, m);
            sum += BudgetAllocation.MonthPlannedMinor(plan, 2027, m);
        }
        Assert.AreEqual(plannedMinor, sum, "Exact day apportionment across months must conserve PlannedMinor to the last minor unit.");
        Assert.AreEqual(0L, BudgetAllocation.MonthPlannedMinor(plan, 2026, 10));
        Assert.AreEqual(0L, BudgetAllocation.MonthPlannedMinor(plan, 2027, 3));
    }

    [TestMethod]
    public async Task TimezoneAndDstInvariants_NegativeAndDstTransitionsDoNotCorruptLocalFinancialDates()
    {
        // Negative offset UTC-5 (2026-04-10 23:30-05:00 = 2026-04-11 04:30 UTC): local today is Apr 10, UTC is Apr 11
        var tzNeg = TimeZoneInfo.CreateCustomTimeZone("UTC-5", TimeSpan.FromHours(-5), "UTC-5", "UTC-5");
        var utcNeg = new DateTimeOffset(2026, 4, 11, 4, 30, 0, TimeSpan.Zero);
        var localNeg = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(utcNeg, tzNeg).DateTime);
        Assert.AreEqual(new DateOnly(2026, 4, 10), localNeg);

        async Task<HistoricalResult> RunWithCache(DateOnly effective, DateTimeOffset retrievedUtc)
        {
            var cache = new InMemoryHistoricalCache();
            cache.Put(new OfficialRateSet(
                Guid.NewGuid(), RateProvider.Cbr, "RUB", localNeg, effective, retrievedUtc,
                RateProviders.Get(RateProvider.Cbr).Endpoint(localNeg), new string('d', 64),
                [new OfficialRateQuote("EUR", 98.50m, 1, "R01239", "978", "Euro")]));
            var valuation = new HistoricalValuation(new HistoricalRateResolver(cache, []), clock: new FixedTimeProvider(utcNeg, tzNeg), byPair: false);
            return await valuation.ValueAsync(new HistoricalInput(HistoricalUse.Conversion, localNeg, 10m, "EUR"), Rub, RateProvider.Cbr, HistoricalRateAccess.CacheOnly);
        }

        // Valid prior effective rate in negative offset timezone
        var ok = await RunWithCache(localNeg.AddDays(-1), utcNeg);
        Assert.IsNull(ok.Failure);
        Assert.AreEqual(985.00m, ok.Proof!.Value);

        // Stale cache retrieved 2 full UTC days earlier MUST still be rejected!
        var tooOld = await RunWithCache(localNeg.AddDays(-1), new DateTimeOffset(2026, 4, 8, 12, 0, 0, TimeSpan.Zero));
        Assert.AreEqual(HistoricalFailure.InvalidRate, tooOld.Failure);

        // Future effective date MUST always be rejected!
        var futureEff = await RunWithCache(localNeg.AddDays(1), utcNeg);
        Assert.AreEqual(HistoricalFailure.InvalidRate, futureEff.Failure);
    }
}
