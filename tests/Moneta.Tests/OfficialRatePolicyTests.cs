using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moneta.App;
using Moneta.Core;
using Moneta.Infrastructure.ExchangeRates;

namespace Moneta.Tests;

[TestClass]
public sealed class OfficialRatePolicyTests
{
    private static readonly CurrencyRegistry Currencies = new();
    private static readonly DateOnly Day = new(2026, 4, 3);
    private static OfficialRateSet Rates(RateProvider bank) => ExchangeRateSessionTests.Sample(bank).Rates;
    private static BalanceInput Row(string code, decimal value, bool archived = false) =>
        new(new Account(Guid.NewGuid(), code, Currencies.Get(code), 0) { IsArchived = archived }, value);

    [DataTestMethod]
    [DataRow("EUR", "RUB", RateProvider.Nbrb, RateProvider.Cbr, 9000)]
    [DataRow("RUB", "EUR", RateProvider.Nbrb, RateProvider.Cbr, 1)]
    [DataRow("EUR", "BYN", RateProvider.Cbr, RateProvider.Nbrb, 300)]
    [DataRow("BYN", "EUR", RateProvider.Cbr, RateProvider.Nbrb, 33)]
    [DataRow("RUB", "BYN", RateProvider.Nbrb, RateProvider.Nbrb, 5)]
    [DataRow("BYN", "RUB", RateProvider.Nbrb, RateProvider.Nbrb, 2000)]
    [DataRow("RUB", "BYN", RateProvider.Cbr, RateProvider.Cbr, 3)]
    [DataRow("BYN", "RUB", RateProvider.Cbr, RateProvider.Cbr, 3000)]
    public void QuotesUseOfficialNominalsAndInverse(string from, string to, RateProvider preference, RateProvider bank, int expected)
    {
        var total = AccountTotal.Calculate([Row(from, 1)], Currencies.Get(to), false, Day, preference, Rates);
        Assert.AreEqual(bank, total.Rows.Single().Provider);
        Assert.AreEqual(expected / 100m, total.Total);
    }

    [TestMethod]
    public void SignedTotalsRoundOnceAndDoNotFabricateMissingValues()
    {
        var items = new[] { Row("EUR", 10), Row("BYN", -1), Row("BYN", -1), Row("RUB", 90, true) };
        AccountTotal Sum(bool archived, Func<RateProvider, OfficialRateSet?> rates) =>
            AccountTotal.Calculate(items, Currencies.Get("EUR"), archived, Day, RateProvider.Nbrb, rates);
        Assert.AreEqual(9.33m, Sum(false, Rates).Total);
        Assert.AreEqual(10.33m, Sum(true, Rates).Total);
        Assert.AreEqual(-2m, Sum(true, Rates).Native.Single(row => row.CurrencyCode == "BYN").Amount);
        Assert.IsNull(Sum(true, bank => bank == RateProvider.Cbr ? null : Rates(bank)).Total);
        Assert.IsNull(Sum(true, _ => Rates(RateProvider.Nbrb)).Total);
        Assert.IsNull(Sum(true, bank => Rates(bank) with { EffectiveDate = Day.AddDays(-32) }).Total);
        Assert.IsNull(Sum(true, bank => Rates(bank) with { EffectiveDate = Day.AddDays(1) }).Total);
        Assert.IsNull(Sum(true, bank => Rates(bank) with { Quotes = [] }).Total);
    }

    [TestMethod]
    public async Task HistoricalBatchesSeparateBanksAndFrozenReportsRetainTheirOwnRules()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".sqlite");
        try
        {
            var cache = new SqliteRateCache(path);
            foreach (var bank in new[] { RateProvider.Nbrb, RateProvider.Cbr }) cache.Store(ExchangeRateSessionTests.Sample(bank));
            var account = Guid.NewGuid();
            var other = Guid.NewGuid();
            var criteria = new ReportCriteria(Day, Day, [account, other], false, null, Currencies.Get("EUR"), RateProvider.Nbrb, Day);
            ReportInput Flow(Guid id, string code, decimal amount) => new(new(id, code),
                new(HistoricalUse.Flow, Day, amount, code, Guid.NewGuid(), 1, HistoricalFlowKind.Income));
            var source = new ReportSource([Flow(account, "RUB", 90), Flow(other, "BYN", 3)], []);
            foreach (bool pairs in new[] { false, true })
            {
                var engine = new FinancialReportEngine(new(new(cache, []), byPair: pairs));
                var content = await engine.GenerateAsync(criteria, source, HistoricalRateAccess.CacheOnly);
                var frozen = FrozenReport.Create("Test", content);
                var verified = frozen.Reproduce(frozen.DraftPayload!);
                Assert.AreEqual(pairs ? 2 : 1, verified.Version);
                Assert.AreEqual(pairs ? 2m : 2.5m, verified.Totals().Income);
                Assert.AreEqual(pairs ? 2 : 1, verified.Quotations.Select(q => q.Provider).Distinct().Count());
            }
        }
        finally { File.Delete(path); }
    }

    [TestMethod]
    public async Task FutureSavedEntryReplacedByDraftDoesNotCountTwice()
    {
        var folder = Directory.CreateTempSubdirectory("MonetaFuture");
        try
        {
            using var workspace = new DocumentWorkspace();
            workspace.New("Test");
            var model = workspace.Model!;
            model.AddAccount("A", Currencies.Get("EUR"), null, 50, null);
            model.AddTransaction(new(Day.AddDays(1), 10, TransactionDirection.Credit, "Future"));
            workspace.Save(Path.Combine(folder.FullName, "test.moneta"));
            var before = await workspace.ReadBalancesAsync(Day, default);
            Assert.AreEqual(10m, before.Single().Future);
            var saved = workspace.Model!.Rows.Single().Transaction;
            workspace.Model.EditTransaction(saved.Id, saved.Revision, new(Day, 12, TransactionDirection.Credit, "Now"));
            var after = await workspace.ReadBalancesAsync(Day, default);
            Assert.AreEqual(0m, after.Single().Future);
            Assert.AreEqual(62m, after.Single().Balance);
        }
        finally { folder.Delete(true); }
    }

    [TestMethod]
    public async Task FutureDraftAndInternalTransferRemainDistinctFromTodaysNet()
    {
        using var workspace = new DocumentWorkspace();
        workspace.New("Test");
        var model = workspace.Model!;
        var euro = Currencies.Get("EUR");
        var first = model.AddAccount("A", euro, null, 100, null);
        var second = model.AddAccount("B", euro, null, -25, null);
        model.CreateTransfer(new(first.Account.Id, second.Account.Id, Day, 20, 20));
        model.SelectedAccount = first;
        model.AddTransaction(new(Day.AddDays(1), 10, TransactionDirection.Debit, "Future"));
        var rows = await workspace.ReadBalancesAsync(Day, default);
        Assert.AreEqual(65m, AccountTotal.Calculate(rows, euro, false, Day, RateProvider.Cbr, _ => null).Total);
        Assert.AreEqual(75m, rows.Sum(r => r.Balance - r.Future));
    }
}
