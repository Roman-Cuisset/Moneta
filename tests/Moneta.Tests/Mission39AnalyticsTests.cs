using System.Diagnostics;
using System.Globalization;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moneta.Core;
using Moneta.Infrastructure.Exports;
using Moneta.Infrastructure.Storage;

namespace Moneta.Tests;

[TestClass]
public sealed class Mission39AnalyticsTests
{
    private static readonly Currency Eur = new("EUR", "Euro", 2);
    private static readonly Currency Usd = new("USD", "Dollar US", 2);

    private sealed class MemoryCache : IHistoricalRateCache
    {
        private readonly Dictionary<(RateProvider, DateOnly), OfficialRateSet> _sets = new();
        public void Put(OfficialRateSet set) => _sets[(set.Provider, set.RequestedDate)] = set;
        public OfficialRateSet? FindForRequestedDate(RateProvider provider, DateOnly requestedDate, CancellationToken cancellationToken = default) =>
            _sets.GetValueOrDefault((provider, requestedDate));
        public void Store(RateDownload download, CancellationToken cancellationToken = default) =>
            _sets[(download.Rates.Provider, download.Rates.RequestedDate)] = download.Rates;
    }

    private sealed class FixedClock(DateOnly today) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(today.Year, today.Month, today.Day, 12, 0, 0, TimeSpan.Zero);
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    private static OfficialRateSet EcbSet(DateOnly date, decimal usdPerEur) => new(
        Guid.NewGuid(),
        RateProvider.Ecb,
        "EUR",
        date,
        date,
        new DateTimeOffset(date.Year, date.Month, date.Day, 16, 0, 0, TimeSpan.Zero),
        RateProviders.Get(RateProvider.Ecb).Endpoint(date),
        new string('b', 64),
        [new OfficialRateQuote("USD", usdPerEur, 1, "USD", UnitsPerReference: true)]);

    [TestMethod]
    public void PeriodPresetsAndComparisonsHandleExactBoundariesAndDivisionByZero()
    {
        var anchor = new DateOnly(2026, 6, 15);
        var month = PeriodRange.ForPreset(anchor, ReportPeriodPreset.Month);
        Assert.AreEqual(new DateOnly(2026, 6, 1), month.Start);
        Assert.AreEqual(new DateOnly(2026, 6, 30), month.End);

        var quarter = PeriodRange.ForPreset(anchor, ReportPeriodPreset.Quarter);
        Assert.AreEqual(new DateOnly(2026, 4, 1), quarter.Start);
        Assert.AreEqual(new DateOnly(2026, 6, 30), quarter.End);

        var year = PeriodRange.ForPreset(anchor, ReportPeriodPreset.Year);
        Assert.AreEqual(new DateOnly(2026, 1, 1), year.Start);
        Assert.AreEqual(new DateOnly(2026, 12, 31), year.End);

        var l12 = PeriodRange.ForPreset(anchor, ReportPeriodPreset.Last12Months);
        Assert.AreEqual(new DateOnly(2025, 7, 1), l12.Start);
        Assert.AreEqual(new DateOnly(2026, 6, 30), l12.End);

        var prevMonth = PeriodRange.ForComparison(month.Start, month.End, ReportComparisonMode.PreviousPeriod)!;
        Assert.AreEqual(new DateOnly(2026, 5, 1), prevMonth.Start);
        Assert.AreEqual(new DateOnly(2026, 5, 31), prevMonth.End);

        var prevYear = PeriodRange.ForComparison(month.Start, month.End, ReportComparisonMode.PreviousYear)!;
        Assert.AreEqual(new DateOnly(2025, 6, 1), prevYear.Start);
        Assert.AreEqual(new DateOnly(2025, 6, 30), prevYear.End);

        // Division by zero / negative base MUST yield Percent = null, never 0!
        var zeroBase = ComparisonDelta.Compute(100m, 0m);
        Assert.AreEqual(100m, zeroBase.Absolute);
        Assert.IsNull(zeroBase.Percent);

        var negBase = ComparisonDelta.Compute(50m, -200m);
        Assert.AreEqual(250m, negBase.Absolute);
        Assert.IsNull(negBase.Percent);

        var missingPrev = ComparisonDelta.Compute(100m, null);
        Assert.IsTrue(missingPrev.IsIncomplete);
        Assert.IsNull(missingPrev.Absolute);
        Assert.IsNull(missingPrev.Percent);

        var normal = ComparisonDelta.Compute(125m, 100m);
        Assert.AreEqual(25m, normal.Absolute);
        Assert.AreEqual(25.0m, normal.Percent);
        Assert.IsFalse(normal.IsIncomplete);
    }

    [TestMethod]
    public async Task FxDecompositionSeparatesFlowAndExchangeRateEffectsExactly()
    {
        // Account holds 1,000 USD at t0 (rate: 1 EUR = 1.00 USD => 1,000.00 EUR).
        // Between t0 and t1, net inflow is +200 USD (so B1 = 1,200 USD).
        // At t1, USD weakens to 1 EUR = 1.20 USD => EndNetWorth = 1,200 / 1.20 = 1,000.00 EUR.
        // Hand calculation:
        //   TotalChange = 1000 - 1000 = 0.00 EUR
        //   FlowEffect  = (1200 - 1000) / 1.20 = +166.6666... => +166.67 EUR (ToEven)
        //   FxEffect    = 1000 * (1/1.20 - 1/1.00) = -166.6666... => -166.67 EUR (ToEven)
        //   RoundingResidual = 0.00 - (166.67 - 166.67) = 0.00 EUR
        var t0 = new DateOnly(2026, 1, 1);
        var t1 = new DateOnly(2026, 2, 1);
        var cache = new MemoryCache();
        cache.Put(EcbSet(t0, 1.00m));
        cache.Put(EcbSet(t1, 1.20m));
        var engine = new NetWorthEngine(new HistoricalValuation(new HistoricalRateResolver(cache, []), new FixedClock(t1)));

        var acc = new Account(Guid.NewGuid(), "Compte USD", Usd, 1000m);
        var history = new NetWorthNativeHistory(
            [t0, t1],
            [new NetWorthNativeAccountHistory(acc, "1. Compte USD", 1000m,
                new Dictionary<DateOnly, decimal> { [t0] = 1000m, [t1] = 1200m })]);

        var prefs = new Dictionary<string, RatePairPreference>
        {
            [OfficialRatePolicy.PairKey("USD", "EUR")] = new(RateProvider.Ecb)
        };
        var series = await engine.ComputeAsync(history, Eur, RateProvider.Ecb, prefs, HistoricalRateAccess.CacheOnly);
        Assert.AreEqual(2, series.Points.Count);
        Assert.IsFalse(series.HasMissingPoints);
        Assert.AreEqual(1000.00m, series.Points[0].NetWorth);
        Assert.AreEqual(1000.00m, series.Points[1].NetWorth);
        Assert.IsNotNull(series.Decomposition);
        Assert.AreEqual(0.00m, series.Decomposition.TotalChange);
        Assert.AreEqual(166.67m, series.Decomposition.FlowEffect);
        Assert.AreEqual(-166.67m, series.Decomposition.FxEffect);
        Assert.AreEqual(0.00m, series.Decomposition.RoundingResidual);

        // Missing quote on t0 MUST mark point incomplete (null, never 0) and disable FxDecomposition (null)!
        var partialCache = new MemoryCache();
        partialCache.Put(EcbSet(t1, 1.20m));
        var partialEngine = new NetWorthEngine(new HistoricalValuation(new HistoricalRateResolver(partialCache, []), new FixedClock(t1)));
        var partial = await partialEngine.ComputeAsync(history, Eur, RateProvider.Ecb, prefs, HistoricalRateAccess.CacheOnly);
        Assert.IsTrue(partial.HasMissingPoints);
        Assert.IsNull(partial.Points[0].NetWorth);
        Assert.IsNull(partial.Decomposition);
        CollectionAssert.Contains(partial.Points[0].MissingCurrencies.ToList(), "USD");
    }

    [TestMethod]
    public void IndicatorsHandleZeroIncomeMissingRatesNegativeBalancesAndExportParity()
    {
        var accPos = Guid.NewGuid();
        var accNeg = Guid.NewGuid();
        var criteria = new ReportCriteria(new(2026, 1, 1), new(2026, 3, 31), [accPos, accNeg], false, null, Eur, RateProvider.Ecb, new(2026, 2, 15));

        // Zero income -> SavingsRate MUST be null (never 0!).
        var zeroIncomeReport = new ReportContent(
            ReportContent.CurrentVersion,
            criteria,
            [],
            [new ReportLine(new(accPos, "1. A"), new(HistoricalUse.Flow, new(2026, 1, 10), -50m, "EUR", Guid.NewGuid(), 1, HistoricalFlowKind.Expense), -50m, null, null, null)],
            [
                new ReportLine(new(accPos, "1. A"), new(HistoricalUse.BalanceAtDate, new(2026, 3, 31), 500m, "EUR", accPos, BalanceOperationCount: 1, BalanceSha256: new('0', 64)), 500m, null, null, null),
                new ReportLine(new(accNeg, "2. B"), new(HistoricalUse.BalanceAtDate, new(2026, 3, 31), -120m, "EUR", accNeg, BalanceOperationCount: 0, BalanceSha256: new('0', 64)), -120m, null, null, null)
            ]);
        var ind = FinancialIndicators.Compute(zeroIncomeReport, new(2026, 2, 15));
        Assert.AreEqual(0m, ind.Income);
        Assert.AreEqual(50m, ind.Expenses);
        Assert.AreEqual(-50m, ind.NetSavings);
        Assert.IsNull(ind.SavingsRate, "SavingsRate with 0 income must be null.");
        Assert.IsTrue(ind.PeriodIncomplete);
        Assert.AreEqual(2, ind.ElapsedMonths); // Jan + Feb elapsed
        Assert.AreEqual(500m, ind.TotalAssets);
        Assert.AreEqual(-120m, ind.TotalLiabilities);
        Assert.AreEqual(380m, ind.NetWorth);

        // Export parity: PrintableContent carries exact same totals, assets, liabilities, net worth!
        var printable = PrintableContent.Report(zeroIncomeReport, "Test", CultureInfo.GetCultureInfo("fr-FR"), CultureInfo.GetCultureInfo("fr-FR"), indicators: ind);
        Assert.IsTrue(printable.Sections.Count >= 4);
        var dashRow = printable.Sections[1].TypedRows!.First();
        Assert.AreEqual(500m, dashRow[0].Value);
        Assert.AreEqual(-120m, dashRow[1].Value);
        Assert.AreEqual(380m, dashRow[2].Value);
        Assert.IsNull(dashRow[3].Value);

        // Payee & PaymentMethod groupings work without double-counting.
        var payeeId = Guid.NewGuid();
        var methodId = Guid.NewGuid();
        var groupedReport = zeroIncomeReport with
        {
            Flows =
            [
                new ReportLine(new(accPos, "1. A") { PayeeId = payeeId, Payee = "Boulangerie", PaymentMethodId = methodId, PaymentMethod = "Carte" },
                    new(HistoricalUse.Flow, new(2026, 1, 10), -12m, "EUR", Guid.NewGuid(), 1, HistoricalFlowKind.Expense), -12m, null, null, null),
                new ReportLine(new(accPos, "1. A"),
                    new(HistoricalUse.Flow, new(2026, 1, 11), -8m, "EUR", Guid.NewGuid(), 1, HistoricalFlowKind.Expense), -8m, null, null, null)
            ]
        };
        var byPayee = groupedReport.Group(ReportGrouping.Payee);
        Assert.AreEqual(2, byPayee.Count);
        Assert.AreEqual(20m, byPayee.Sum(g => g.Total.Expense));
        var byMethod = groupedReport.Group(ReportGrouping.PaymentMethod);
        Assert.AreEqual(2, byMethod.Count);
        Assert.AreEqual(20m, byMethod.Sum(g => g.Total.Expense));
    }

    [TestMethod]
    public void ReadNetWorthHistorySinglePassMatchesDirectBalancesAndScalesTo50kOperations()
    {
        var dir = Path.Combine(Path.GetTempPath(), "moneta-m39-nw-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "synthetic50k.moneta");
        try
        {
            using var ws = new Moneta.App.DocumentWorkspace();
            ws.New("Synthétique 50k");
            var model = ws.Model!;
            var eur = model.CurrencyChoicesForNewUse().First(c => c.Code == "EUR");
            var accSummary = model.AddAccount("Courant EUR", eur, null, 1000m, null);
            var acc = accSummary.Account;
            ws.Save(path);
            var doc = MonetaFile.Inspect(path);

            // Seed 50,000 synthetic operations directly in SQLite (fast bulk insert matching schema 10).
            using (var conn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={path}"))
            {
                conn.Open();
                using var tx = conn.BeginTransaction();
                using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = """
                    INSERT INTO Transactions (transaction_id,account_id,native_code,date,amount_minor,direction,status,label,notes,is_deleted,created_utc,modified_utc,revision)
                    VALUES ($id,$acc,'EUR',$date,$minor,$dir,0,$label,'',0,'2025-01-01T00:00:00.0000000+00:00','2025-01-01T00:00:00.0000000+00:00',1);
                    """;
                var pId = cmd.Parameters.Add("$id", Microsoft.Data.Sqlite.SqliteType.Text);
                cmd.Parameters.AddWithValue("$acc", acc.Id.ToString("D"));
                var pDate = cmd.Parameters.Add("$date", Microsoft.Data.Sqlite.SqliteType.Text);
                var pMinor = cmd.Parameters.Add("$minor", Microsoft.Data.Sqlite.SqliteType.Integer);
                var pDir = cmd.Parameters.Add("$dir", Microsoft.Data.Sqlite.SqliteType.Integer);
                var pLabel = cmd.Parameters.Add("$label", Microsoft.Data.Sqlite.SqliteType.Text);
                var start = new DateOnly(2025, 1, 1);
                for (var i = 0; i < 50_000; i++)
                {
                    var d = start.AddDays(i % 365);
                    var isCredit = i % 5 == 0;
                    pId.Value = Guid.NewGuid().ToString("D");
                    pDate.Value = d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                    pMinor.Value = isCredit ? 1000L : 100L; // 10.00 EUR credit, 1.00 EUR debit
                    pDir.Value = isCredit ? 1 : 0;
                    pLabel.Value = $"Op {i}";
                    cmd.ExecuteNonQuery();
                }
                tx.Commit();
            }

            var dates = NetWorthSeries.BuildSnapshotDates(new(2025, 1, 1), new(2025, 12, 31), new(2026, 1, 1));
            var sw = Stopwatch.StartNew();
            var history = MonetaFile.ReadNetWorthHistory(path, doc, [acc.Id], includeArchived: false, dates);
            sw.Stop();

            Assert.AreEqual(dates.Length, history.Dates.Count);
            // Independent check on final balance: 10,000 credits * 10 - 40,000 debits * 1 + 1,000 opening = +61,000 EUR
            var finalBalance = history.Accounts[0].BalancesByDate[dates[^1]];
            Assert.AreEqual(61_000m, finalBalance);
            // Cross-check against existing MonetaFile.ReadHistoricalBalance
            var direct = MonetaFile.ReadHistoricalBalance(path, doc, acc.Id, dates[^1]);
            Assert.AreEqual(direct.Amount, finalBalance);
            Console.WriteLine($"Single-pass ReadNetWorthHistory (50,000 ops, {dates.Length} snapshots): {sw.ElapsedMilliseconds} ms");
            Assert.IsTrue(sw.ElapsedMilliseconds < 5000, $"Expected fast single-pass scan, took {sw.ElapsedMilliseconds} ms");
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }
}
