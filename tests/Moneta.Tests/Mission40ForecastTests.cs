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
        var cat = Guid.NewGuid();
        var starting = new Dictionary<string, decimal> { ["EUR"] = 1000m };

        var scheduled = new[]
        {
            new ForecastRow(new(2026, 1, 10), "Loyer", acc, "Courant", 800m, "EUR", false, false, ForecastValuation.Native, 800m),
            new ForecastRow(new(2026, 1, 20), "Facture", acc, "Courant", 400m, "EUR", false, false, ForecastValuation.Native, 400m)
        };
        var budgets = new[]
        {
            new BudgetPlan(Guid.NewGuid(), "Dépenses mensuelles", new(2026, 1, 1), "EUR", 100000, [acc], [cat])
        };

        var scheduledOnly = CashFlowProjectionEngine.Project(start, end, Eur, starting, [Eur], scheduled, budgets, [],
            ForecastSourceMode.ScheduledOnly, ForecastFxMode.NativeOnly);
        Assert.AreEqual(new DateOnly(2026, 1, 20), scheduledOnly.FirstDeficitDate);
        Assert.AreEqual(-200m, scheduledOnly.FinalBalance);

        // Combined must NOT double-count 1000 budget on top of 1200 scheduled => final still -200, warning raised.
        var combined = CashFlowProjectionEngine.Project(start, end, Eur, starting, [Eur], scheduled, budgets, [],
            ForecastSourceMode.Combined, ForecastFxMode.NativeOnly);
        Assert.AreEqual(-200m, combined.FinalBalance);
        Assert.IsTrue(combined.OverlapWarnings.Count > 0);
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
