using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moneta.Core;

namespace Moneta.Tests;

[TestClass]
public sealed class Mission40ForecastTests
{
    private static readonly Currency Eur = new("EUR", "Euro", 2);
    private static readonly Currency Usd = new("USD", "Dollar", 2);

    [TestMethod]
    public void ProjectionDetectsDeficitAndHandlesCombinedWithoutDoubleCounting()
    {
        var start = new DateOnly(2026, 1, 1);
        var end = CashFlowProjectionEngine.HorizonEnd(start, ForecastHorizon.Days30);
        var acc = Guid.NewGuid();
        var catHousing = new LedgerCategory(Guid.NewGuid(), "Logement");
        var catFood = new LedgerCategory(Guid.NewGuid(), "Alimentation");
        var catResto = new LedgerCategory(Guid.NewGuid(), "Restaurant", catFood.Id);
        var starting = new Dictionary<string, decimal> { ["EUR"] = 1000m };

        // 1. Matching category + account + direction => deduct residual accurately (no double counting).
        var matchedScheduled = new[]
        {
            new ForecastRow(new(2026, 1, 10), "Loyer", acc, "Courant", 800m, "EUR", false, false, ForecastValuation.Native, 800m, Category: "Logement"),
            new ForecastRow(new(2026, 1, 20), "Charges", acc, "Courant", 400m, "EUR", false, false, ForecastValuation.Native, 400m, Category: "Logement")
        };
        var housingBudget = new BudgetPlan(Guid.NewGuid(), "Logement mensuel", new(2026, 1, 1), "EUR", 100000, [acc], [catHousing.Id]);

        var scheduledOnly = CashFlowProjectionEngine.Project(start, end, Eur, starting, [Eur], matchedScheduled, [housingBudget], [catHousing],
            ForecastSourceMode.ScheduledOnly, ForecastFxMode.NativeOnly);
        Assert.AreEqual(new DateOnly(2026, 1, 20), scheduledOnly.FirstDeficitDate);
        Assert.AreEqual(-200m, scheduledOnly.FinalBalance);

        var combinedMatched = CashFlowProjectionEngine.Project(start, end, Eur, starting, [Eur], matchedScheduled, [housingBudget], [catHousing],
            ForecastSourceMode.Combined, ForecastFxMode.NativeOnly);
        Assert.AreEqual(-200m, combinedMatched.FinalBalance);
        Assert.IsTrue(combinedMatched.OverlapWarnings.Count > 0);

        // 2. Unrelated category (Rent schedule vs Food budget in same month/currency) => NO cross-deduction!
        var foodBudget = new BudgetPlan(Guid.NewGuid(), "Alimentation mensuelle", new(2026, 1, 1), "EUR", 50000, [acc], [catFood.Id]);
        var combinedUnrelated = CashFlowProjectionEngine.Project(start, end, Eur, starting, [Eur],
            [matchedScheduled[0]], [foodBudget], [catHousing, catFood, catResto],
            ForecastSourceMode.Combined, ForecastFxMode.NativeOnly);
        // 1000 - 800 (Rent) - 500 (Food) = -300 (neither deducted from the other!)
        Assert.AreEqual(-300m, combinedUnrelated.FinalBalance);

        // 3. Uncategorized scheduled row => NO invented deduction, both kept separately + uncertainty warning!
        var uncategorized = new[]
        {
            new ForecastRow(new(2026, 1, 10), "Prélèvement inconnu", acc, "Courant", 300m, "EUR", false, false, ForecastValuation.Native, 300m)
        };
        var combinedUncertain = CashFlowProjectionEngine.Project(start, end, Eur, starting, [Eur], uncategorized, [foodBudget], [catFood],
            ForecastSourceMode.Combined, ForecastFxMode.NativeOnly);
        Assert.AreEqual(200m, combinedUncertain.FinalBalance); // 1000 - 300 - 500
        Assert.IsTrue(combinedUncertain.OverlapWarnings.Count > 0);

        // 4. Income schedule never reduces an expense budget!
        var incomeScheduled = new[]
        {
            new ForecastRow(new(2026, 1, 25), "Salaire", acc, "Courant", 2000m, "EUR", true, false, ForecastValuation.Native, 2000m, Category: "Alimentation")
        };
        var combinedIncomeExpense = CashFlowProjectionEngine.Project(start, end, Eur, starting, [Eur], incomeScheduled, [foodBudget], [catFood],
            ForecastSourceMode.Combined, ForecastFxMode.NativeOnly);
        Assert.AreEqual(2500m, combinedIncomeExpense.FinalBalance); // 1000 + 2000 - 500

        // 5. Subcategory schedule matches parent budget; distinct account does NOT match!
        var otherAcc = Guid.NewGuid();
        var subSchedule = new[]
        {
            new ForecastRow(new(2026, 1, 12), "Dîner", acc, "Courant", 120m, "EUR", false, false, ForecastValuation.Native, 120m, Category: "Alimentation", Subcategory: "Restaurant")
        };
        var combinedSub = CashFlowProjectionEngine.Project(start, end, Eur, starting, [Eur], subSchedule, [foodBudget], [catFood, catResto],
            ForecastSourceMode.Combined, ForecastFxMode.NativeOnly);
        Assert.AreEqual(500m, combinedSub.FinalBalance); // 1000 - 120 - (500 - 120) = 500

        var otherAccSchedule = new[]
        {
            new ForecastRow(new(2026, 1, 12), "Dîner autre compte", otherAcc, "Autre", 120m, "EUR", false, false, ForecastValuation.Native, 120m, Category: "Alimentation")
        };
        var combinedOtherAcc = CashFlowProjectionEngine.Project(start, end, Eur, starting, [Eur], otherAccSchedule, [foodBudget], [catFood],
            ForecastSourceMode.Combined, ForecastFxMode.NativeOnly, selectedAccountIds: [acc]);
        Assert.AreEqual(500m, combinedOtherAcc.FinalBalance); // otherAcc excluded by accountScope

        // 6. Partial custom budget period prorated cleanly by exact days (Jan 15..Feb 14 = 31 days: 17 in Jan, 14 in Feb)
        var customBudget = new BudgetPlan(Guid.NewGuid(), "Séjour", new(2026, 1, 15), "EUR", 31000, [acc], [catFood.Id])
        {
            PeriodKind = BudgetPeriodKind.Custom,
            EndDate = new(2026, 2, 14)
        };
        var customProj = CashFlowProjectionEngine.Project(new(2026, 1, 1), new(2026, 2, 28), Eur, starting, [Eur], [], [customBudget], [catFood],
            ForecastSourceMode.BudgetAssumptions, ForecastFxMode.NativeOnly);
        Assert.AreEqual(690m, customProj.FinalBalance); // 1000 - 170 (Jan) - 140 (Feb)
    }

    [TestMethod]
    public void OverlappingBudgetsNeverDoubleClaimSameScheduledRow()
    {
        var acc = Guid.NewGuid();
        var food = new LedgerCategory(Guid.NewGuid(), "Alimentation");
        var resto = new LedgerCategory(Guid.NewGuid(), "Restaurant", food.Id);
        var bGlobal = new BudgetPlan(Guid.NewGuid(), "Global Food", new(2026, 1, 1), "EUR", 50000, [acc], [food.Id]);
        var bResto = new BudgetPlan(Guid.NewGuid(), "Resto", new(2026, 1, 1), "EUR", 20000, [acc], [resto.Id]);
        var sched = new[]
        {
            new ForecastRow(new(2026, 1, 10), "Resto", acc, "Courant", 100m, "EUR", false, false, ForecastValuation.Native, 100m, Category: "Alimentation", Subcategory: "Restaurant")
        };
        var res = CashFlowProjectionEngine.Project(new(2026, 1, 1), new(2026, 1, 31), Eur,
            new Dictionary<string, decimal> { ["EUR"] = 1000m }, [Eur], sched, [bGlobal, bResto], [food, resto],
            ForecastSourceMode.Combined, ForecastFxMode.NativeOnly);
        Assert.IsTrue(res.OverlapWarnings.Any(w => w == L.Get("Forecast.BudgetOverlapWarning")));
        // Scheduled 100 is claimed once (by bGlobal => residual 400); bResto sees 0 remaining => keeps 200.
        // Total impact: -100 - 400 - 200 = -700 => final 300 (never -800 from claiming 100 twice? Wait: claiming 100 twice would reduce BOTH budgets leaving 400+100=500 -> final 400!).
        Assert.AreEqual(300m, res.FinalBalance);
    }

    [TestMethod]
    public void MulticurrencyForecastExposesNativeOnlyAndManualHypotheses()
    {
        var start = new DateOnly(2026, 1, 1);
        var end = new DateOnly(2026, 2, 1);
        var starting = new Dictionary<string, decimal> { ["EUR"] = 500m, ["USD"] = 200m };

        var nativeOnly = CashFlowProjectionEngine.Project(start, end, Eur, starting, [Eur, Usd], [], [], [],
            ForecastSourceMode.ScheduledOnly, ForecastFxMode.NativeOnly);
        Assert.IsNull(nativeOnly.FinalBalance);
        CollectionAssert.Contains(nativeOnly.MissingCurrencies.ToArray(), "USD");

        var manual = CashFlowProjectionEngine.Project(start, end, Eur, starting, [Eur, Usd], [], [], [],
            ForecastSourceMode.ScheduledOnly, ForecastFxMode.ManualRateHypothesis,
            new Dictionary<string, decimal> { ["USD"] = 0.90m });
        Assert.AreEqual(680m, manual.FinalBalance);
        Assert.IsTrue(manual.Points[0].UsesHypotheticalFx);
    }

    [TestMethod]
    public void ScenarioComparisonSimulatesIncomeDropOneOffAndLoanWithoutMutatingInputs()
    {
        var start = new DateOnly(2026, 1, 1);
        var end = new DateOnly(2026, 3, 31);
        var acc = Guid.NewGuid();
        var starting = new Dictionary<string, decimal> { ["EUR"] = 1000m };
        var scheduled = new[]
        {
            new ForecastRow(new(2026, 1, 28), "Salaire", acc, "Courant", 2000m, "EUR", true, false, ForecastValuation.Native, 2000m)
        };
        var scenario = new ScenarioDefinition(
            "Test",
            IncomeDeltaPercent: -25m,
            OneOffItems: [new ScenarioOneOff(new(2026, 2, 15), "Voiture", 1800m, "EUR", IsIncome: false)]);

        var cmp = CashFlowProjectionEngine.Compare(start, end, Eur, starting, [Eur], scheduled, [], [],
            ForecastSourceMode.ScheduledOnly, ForecastFxMode.NativeOnly, scenario);

        Assert.AreEqual(3000m, cmp.Baseline.FinalBalance);
        Assert.AreEqual(700m, cmp.Modified.FinalBalance); // 1000 + 1500 - 1800
        Assert.AreEqual(-2300m, cmp.FinalBalanceDelta);
        Assert.AreEqual(1000m, starting["EUR"]); // untouched
    }

    [TestMethod]
    public void ForecastIgnoresTransfersAndDraftRows()
    {
        var start = new DateOnly(2026, 1, 1);
        var end = new DateOnly(2026, 1, 31);
        var acc = Guid.NewGuid();
        var starting = new Dictionary<string, decimal> { ["EUR"] = 1000m };
        var scheduled = new[]
        {
            new ForecastRow(new(2026, 1, 5), "Transfer", acc, "A -> B", 500m, "EUR", false, false, ForecastValuation.Transfer),
            new ForecastRow(new(2026, 1, 6), "Draft", acc, "A", 300m, "EUR", false, false, ForecastValuation.Draft)
        };
        var res = CashFlowProjectionEngine.Project(start, end, Eur, starting, [Eur], scheduled, [], [],
            ForecastSourceMode.ScheduledOnly, ForecastFxMode.NativeOnly);
        Assert.AreEqual(1000m, res.FinalBalance);
    }
}
