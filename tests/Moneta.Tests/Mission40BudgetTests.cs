using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moneta.Core;
using Moneta.Core.Presentation;
using Moneta.Infrastructure.Exports;
using Moneta.Infrastructure.Storage;

namespace Moneta.Tests;

[TestClass]
public sealed class Mission40BudgetTests
{
    private static readonly Currency Eur = new CurrencyRegistry().Get("EUR");
    private static readonly Currency Jpy = new("JPY", "Yen", 0);
    private static readonly Currency Kwd = new("KWD", "Dinar", 3);

    [TestMethod]
    public void SplitAnnualExactPreservesTotalAcrossPrecisions()
    {
        foreach (var total in new long[] { 0, 1, 7, 11, 12, 1000, 12345, 99999 })
        {
            var split = BudgetAllocation.SplitAnnualExact(total);
            Assert.AreEqual(12, split.Length);
            Assert.AreEqual(total, split.Sum());
            Assert.IsTrue(split.Max() - split.Min() <= 1);
        }

        var (annual, months) = BudgetAllocation.ConstantMonthly(25000);
        Assert.AreEqual(300000, annual);
        Assert.IsTrue(months.All(m => m == 25000));
    }

    [TestMethod]
    public void CopyToYearCreatesIndependentCopyWithoutMutatingSource()
    {
        var acc = Guid.NewGuid();
        var cat = Guid.NewGuid();
        var src = new BudgetPlan(Guid.NewGuid(), "Courses", new(2026, 1, 1), "EUR", 600000, [acc], [cat])
        {
            Kind = BudgetKind.Expense,
            PeriodKind = BudgetPeriodKind.Annual,
            MonthlyAllocationsMinor = BudgetAllocation.SplitAnnualExact(600000),
            AlertThresholds = [70m, 90m, 100m]
        };

        var copy = BudgetAllocation.CopyToYear(src, 2027);
        Assert.AreNotEqual(src.Id, copy.Id);
        Assert.AreEqual(new DateOnly(2027, 1, 1), copy.Month);
        Assert.AreEqual(new DateOnly(2027, 12, 31), copy.End);
        Assert.AreEqual(src.PlannedMinor, copy.PlannedMinor);
        Assert.AreEqual(new DateOnly(2026, 1, 1), src.Month);
        CollectionAssert.AreEqual(src.MonthlyAllocationsMinor!.ToArray(), copy.MonthlyAllocationsMinor!.ToArray());
    }

    [TestMethod]
    public void EvaluateHandlesRefundsOverrunUncappedThresholdsAndZeroTarget()
    {
        var acc = Guid.NewGuid();
        var cat = Guid.NewGuid();
        var sub = Guid.NewGuid();
        var criteria = new ReportCriteria(new(2026, 3, 1), new(2026, 3, 31), [acc], false, null, Eur, RateProvider.Nbrb, new(2026, 3, 16));
        var subject = new ReportSubject(acc, "Courant", cat, "Achats", sub, "Vêtements");

        var flows = new[]
        {
            new ReportLine(subject, new(HistoricalUse.Flow, new(2026, 3, 5), -150m, "EUR", Guid.NewGuid(), 1, HistoricalFlowKind.Expense), -150m, null, null, null),
            new ReportLine(subject, new(HistoricalUse.Flow, new(2026, 3, 8), 25m, "EUR", Guid.NewGuid(), 1, HistoricalFlowKind.Income), 25m, null, null, null)
        };
        var report = new ReportContent(ReportContent.CurrentVersion, criteria, [], flows, []);
        var plan = new BudgetPlan(Guid.NewGuid(), "Mode", new(2026, 3, 1), "EUR", 10000, [acc], [cat]);

        // Default mode (GrossExpenseOnly): credits in same category are surfaced separately,
        // NEVER silently subtracted as refunds.
        var defaultEval = BudgetAllocation.Evaluate(plan, report, new(2026, 3, 16));
        Assert.AreEqual(150m, defaultEval.GrossActual);
        Assert.AreEqual(0m, defaultEval.RefundAmount);
        Assert.AreEqual(25m, defaultEval.SameCategoryCredits);
        Assert.AreEqual(150m, defaultEval.NetActual);
        Assert.AreEqual(-50m, defaultEval.Remaining);
        Assert.AreEqual(150.0m, defaultEval.Percent);
        Assert.IsTrue(defaultEval.IsOverrun);
        Assert.AreEqual(BudgetAlertLevel.Exceeded, defaultEval.AlertLevel);

        // Explicit refund mode: expense 150, refund 25 => net consumed 125 against 100 budget => 125% (uncapped!)
        var eval = BudgetAllocation.Evaluate(plan, report, new(2026, 3, 16), creditMode: BudgetCreditMode.TreatSameCategoryCreditsAsRefunds);

        Assert.AreEqual(150m, eval.GrossActual);
        Assert.AreEqual(25m, eval.RefundAmount);
        Assert.AreEqual(25m, eval.SameCategoryCredits);
        Assert.AreEqual(125m, eval.NetActual);
        Assert.AreEqual(-25m, eval.Remaining);
        Assert.AreEqual(125.0m, eval.Percent);
        Assert.IsTrue(eval.IsOverrun);
        Assert.AreEqual(BudgetAlertLevel.Exceeded, eval.AlertLevel);
        Assert.IsTrue(eval.TimeProgressPercent > 50m && eval.TimeProgressPercent < 55m);

        // Zero target budget
        var zeroPlan = plan with { PlannedMinor = 0 };
        var zeroEval = BudgetAllocation.Evaluate(zeroPlan, report, new(2026, 3, 16));
        Assert.IsNull(zeroEval.Percent);
        Assert.AreEqual(BudgetAlertLevel.ZeroTarget, zeroEval.AlertLevel);

        // Approaching threshold at 80% with custom threshold 75% (explicit refund mode: 125 / 156.25 = 80%)
        var biggerPlan = plan with { PlannedMinor = 15625 };
        var appr = BudgetAllocation.Evaluate(biggerPlan, report, new(2026, 3, 16), creditMode: BudgetCreditMode.TreatSameCategoryCreditsAsRefunds);
        Assert.AreEqual(BudgetAlertLevel.Approaching, appr.AlertLevel);
        Assert.AreEqual(75m, appr.TriggeredThreshold);
    }

    [TestMethod]
    public void EvaluateDistinguishesIncomeTargetShortfallAndReached()
    {
        var acc = Guid.NewGuid();
        var cat = Guid.NewGuid();
        var criteria = new ReportCriteria(new(2026, 3, 1), new(2026, 3, 31), [acc], false, null, Eur, RateProvider.Nbrb, new(2026, 3, 31));
        var subject = new ReportSubject(acc, "Courant", cat, "Revenus");
        var flows = new[]
        {
            new ReportLine(subject, new(HistoricalUse.Flow, new(2026, 3, 1), 1800m, "EUR", Guid.NewGuid(), 1, HistoricalFlowKind.Income), 1800m, null, null, null)
        };
        var report = new ReportContent(ReportContent.CurrentVersion, criteria, [], flows, []);
        var plan = new BudgetPlan(Guid.NewGuid(), "Salaire", new(2026, 3, 1), "EUR", 200000, [acc], [cat])
        {
            Kind = BudgetKind.IncomeTarget
        };

        var shortfall = BudgetAllocation.Evaluate(plan, report, new(2026, 3, 31));
        Assert.AreEqual(BudgetAlertLevel.IncomeShortfall, shortfall.AlertLevel);
        Assert.AreEqual(90.0m, shortfall.Percent);

        var reached = BudgetAllocation.Evaluate(plan with { PlannedMinor = 180000 }, report, new(2026, 3, 31));
        Assert.AreEqual(BudgetAlertLevel.Reached, reached.AlertLevel);
    }

    [TestMethod]
    public void OverlapDetectionFindsParentChildAndSharedAccounts()
    {
        var acc = Guid.NewGuid();
        var parent = Guid.NewGuid();
        var child = Guid.NewGuid();
        var categories = new[] { new LedgerCategory(parent, "Alimentation"), new LedgerCategory(child, "Restaurants", parent) };
        var b1 = new BudgetPlan(Guid.NewGuid(), "Global", new(2026, 1, 1), "EUR", 50000, [acc], [parent]);
        var b2 = new BudgetPlan(Guid.NewGuid(), "Restos", new(2026, 1, 1), "EUR", 15000, [acc], [child]);
        var b3 = new BudgetPlan(Guid.NewGuid(), "Autre année", new(2027, 1, 1), "EUR", 15000, [acc], [child]);

        var overlaps = BudgetOverlap.Detect([b1, b2, b3], categories);
        Assert.IsTrue(overlaps.ContainsKey(b1.Id));
        CollectionAssert.Contains(overlaps[b1.Id].ToArray(), b2.Id);
        Assert.IsFalse(overlaps.ContainsKey(b3.Id));
    }

    [TestMethod]
    public void EvaluateIncompleteForeignCurrencyReportsInsufficientDataAndMissingCount()
    {
        var acc = Guid.NewGuid();
        var cat = Guid.NewGuid();
        var criteria = new ReportCriteria(new(2026, 3, 1), new(2026, 3, 31), [acc], false, null, Eur, RateProvider.Nbrb, new(2026, 3, 31));
        var subject = new ReportSubject(acc, "USD", cat, "Voyages");
        var flows = new[]
        {
            new ReportLine(subject, new(HistoricalUse.Flow, new(2026, 3, 2), -100m, "USD", Guid.NewGuid(), 1, HistoricalFlowKind.Expense),
                null, null, HistoricalFailure.MissingRate, "missing rate")
        };
        var report = new ReportContent(ReportContent.CurrentVersion, criteria, [], flows, []);
        var plan = new BudgetPlan(Guid.NewGuid(), "Voyage", new(2026, 3, 1), "EUR", 50000, [acc], [cat]);
        var eval = BudgetAllocation.Evaluate(plan, report, new(2026, 3, 31));

        Assert.AreEqual(1, eval.MissingCount);
        Assert.IsNull(eval.Remaining);
        Assert.AreEqual(BudgetAlertLevel.InsufficientData, eval.AlertLevel);
    }

    [TestMethod]
    public void AnnualBudgetRoundTripsThroughCurrentSchemaAndExport()
    {
        var dir = Directory.CreateTempSubdirectory("MonetaBudgetM40-").FullName;
        try
        {
            var path = Path.Combine(dir, "doc.moneta");
            var backupPath = Path.Combine(dir, "doc.bak.moneta");
            var restoredPath = Path.Combine(dir, "restored.moneta");
            var doc = FinancialDocument.New("M40");
            var acc = new Account(Guid.NewGuid(), "Courant", Eur, 1000m);
            var cat = new LedgerCategory(Guid.NewGuid(), "Vie");
            var budget = new BudgetPlan(Guid.NewGuid(), "Annuel Vie", new(2026, 1, 1), "EUR", 120001, [acc.Id], [cat.Id])
            {
                Kind = BudgetKind.Expense,
                PeriodKind = BudgetPeriodKind.Annual,
                MonthlyAllocationsMinor = BudgetAllocation.SplitAnnualExact(120001),
                AlertThresholds = [70m, 85m, 100m],
                AlertsEnabled = true
            };
            doc = doc with { Accounts = [acc], Categories = [cat], Budgets = [budget] };

            using (var file = MonetaFile.Create(path, doc))
            {
                Assert.AreEqual(MonetaFile.CurrentSchemaVersion, file.Snapshot.SchemaVersion);
                Assert.AreEqual(1, file.Snapshot.Budgets.Count);
                var loaded = file.Snapshot.Budgets[0];
                Assert.AreEqual(BudgetPeriodKind.Annual, loaded.PeriodKind);
                Assert.AreEqual(120001, loaded.MonthlyAllocationsMinor!.Sum());
                MonetaBackup.Create(file, backupPath);
            }

            using (var restored = MonetaBackup.Restore(backupPath, restoredPath))
            {
                Assert.AreEqual(MonetaFile.CurrentSchemaVersion, restored.Snapshot.SchemaVersion);
                Assert.AreEqual(BudgetPeriodKind.Annual, restored.Snapshot.Budgets[0].PeriodKind);
                CollectionAssert.AreEqual(budget.MonthlyAllocationsMinor!.ToArray(), restored.Snapshot.Budgets[0].MonthlyAllocationsMinor!.ToArray());
            }

            var empty = new ReportContent(ReportContent.CurrentVersion,
                new ReportCriteria(new(2026, 1, 1), new(2026, 12, 31), [acc.Id], false, null, Eur, RateProvider.Nbrb, new(2026, 1, 1)), [], [], []);
            var annualRow = BudgetAllocation.EvaluateAnnual(budget, empty, new(2026, 1, 1));
            var printable = PrintableContent.BudgetAnnual(2026, [annualRow], L.Culture, L.FormatCulture);
            Assert.AreEqual(1, printable.Sections.Count);
            Assert.AreEqual(1, printable.Sections[0].Rows.Count());
        }
        finally { Directory.Delete(dir, recursive: true); }
    }
}
