using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows.Controls;
using System.Windows.Threading;
using Moneta.App;
using Moneta.Core;
using Moneta.Infrastructure.Storage;
using Moneta.Localization;

internal static class Mission47Matrix
{
    internal static void BenchmarkPages(string directory)
    {
        using var baseline = MonetaFile.Open(Path.Combine(directory, "bank.moneta"));
        using var invested = MonetaFile.Open(Path.Combine(directory, "bank-and-investments.moneta"));
        var account = baseline.Snapshot.Accounts.Single();
        if (invested.Snapshot.Accounts.Single() != account || baseline.Snapshot.Investments.Trades.Count != 0 ||
            invested.Snapshot.Investments.Trades.Count != 24_000)
            throw new InvalidOperationException("Unexpected M47 benchmark fixtures.");
        var baselineTimes = new List<double>();
        var investedTimes = new List<double>();
        for (var pass = -2; pass < 12; pass++)
        {
            var offset = 100 * Math.Max(0, pass % 3);
            if (pass % 2 == 0)
            {
                Measure(baseline, baselineTimes, pass, offset);
                Measure(invested, investedTimes, pass, offset);
            }
            else
            {
                Measure(invested, investedTimes, pass, offset);
                Measure(baseline, baselineTimes, pass, offset);
            }
        }
        var json = JsonSerializer.Serialize(new { baselineTimes, investedTimes });
        File.WriteAllText(Path.Combine(directory, "benchmark-pages.json"), json);
        Console.WriteLine(json);

        void Measure(MonetaFile file, List<double> timings, int pass, int offset)
        {
            var timer = Stopwatch.StartNew();
            var page = file.ReadPage(account, offset, 100, [], newestFirst: true);
            if (pass >= 0) timings.Add(timer.Elapsed.TotalMilliseconds);
            if (page.TotalCount != 30_000 || page.AccountBalance != -59_000 || page.Transactions.Count != 100)
                throw new InvalidOperationException("Unexpected bank page in M47 benchmark.");
        }
    }

    internal static void Benchmark(string destination)
    {
        Directory.CreateDirectory(destination);
        const int bankCount = 30_000;
        const int tradeCount = 24_000;
        var date = new DateOnly(2025, 1, 1);
        var eur = new CurrencyRegistry().Get("EUR");
        var account = new Account(Guid.NewGuid(), "Synthetic bank", eur, 1000);
        var snapshot = FinancialDocument.New("Synthetic benchmark") with { Accounts = [account] };
        var bank = Enumerable.Range(0, bankCount).Select(index => new TransactionChange(
            new Transaction(Guid.NewGuid(), account.Id, date.AddDays(index / 90), "Synthetic item",
                new Payee(""), new Category(""), 2m, eur, TransactionDirection.Debit, ReconciliationStatus.Unmarked, ""), 0)).ToArray();
        var portfolio = new InvestmentPortfolio(Guid.NewGuid(), "Synthetic benchmark portfolio", "EUR", InvestmentCostMethod.Fifo, true);
        var assets = Enumerable.Range(0, 80).Select(index => new InvestmentAsset(Guid.NewGuid(),
            $"Synthetic instrument {index}", $"S{index}", InvestmentAssetKind.Stock, "EUR", 4)).ToArray();
        var trades = Enumerable.Range(0, tradeCount).Select(index =>
        {
            var buy = index / assets.Length % 2 == 0;
            return new InvestmentTrade(Guid.NewGuid(), index + 1, portfolio.Id, date.AddDays(index / assets.Length),
                buy ? InvestmentKind.Buy : InvestmentKind.Sell, assets[index % assets.Length].Id,
                buy ? 1m : 0.5m, buy ? 12m : 14m, buy ? 12m : 7m, 0.10m, "EUR", 1, 1);
        }).ToArray();
        var quotes = assets.SelectMany(asset => Enumerable.Range(0, 52).Select(week => new InvestmentQuote(
            Guid.NewGuid(), asset.Id, date.AddDays(week * 7), 15, "Synthetic close"))).ToArray();
        var invested = snapshot with { Investments = new([portfolio], assets, trades, quotes) };
        var path = Path.Combine(destination, "bank.moneta");
        var portfolioPath = Path.Combine(destination, "bank-and-investments.moneta");
        var timer = Stopwatch.StartNew();
        using (var file = MonetaFile.Create(path, snapshot, bank)) { }
        var baselineCreate = timer.ElapsedMilliseconds;
        timer.Restart();
        using (var file = MonetaFile.Create(portfolioPath, invested, bank)) { }
        var investedCreate = timer.ElapsedMilliseconds;
        var baselinePages = new List<double>();
        var investedPages = new List<double>();
        var baselineOpens = new List<double>();
        var investedOpens = new List<double>();
        var historical = new List<double>();
        for (var pass = 0; pass < 5; pass++)
        {
            Measure(path, baselinePages, baselineOpens, false);
            Measure(portfolioPath, investedPages, investedOpens, true);
        }
        var output = new
        {
            bankCount, tradeCount, quoteCount = quotes.Length, baselineCreate, investedCreate,
            baselinePages, investedPages, baselineOpens, investedOpens, historical
        };
        var json = JsonSerializer.Serialize(output, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(Path.Combine(destination, "benchmark.json"), json);
        Console.WriteLine(json);

        void Measure(string filePath, List<double> pages, List<double> opens, bool investments)
        {
            timer.Restart();
            using var file = MonetaFile.Open(filePath);
            opens.Add(timer.Elapsed.TotalMilliseconds);
            timer.Restart();
            var page = file.ReadPage(account, 0, 100, [], newestFirst: true);
            pages.Add(timer.Elapsed.TotalMilliseconds);
            if (page.TotalCount != bankCount || page.Transactions.Count != 100 || page.AccountBalance != 1000 - 2 * bankCount)
                throw new InvalidOperationException("Synthetic register does not match expected values.");
            if (!investments) return;
            timer.Restart();
            var positions = new InvestmentEngine(file.Snapshot)
                .History(Enumerable.Range(0, 52).Select(week => date.AddDays(week * 7)));
            historical.Add(timer.Elapsed.TotalMilliseconds);
            if (positions.Count != 52 || positions[^1].Positions.Count != 80 ||
                positions[^1].Positions.Sum(item => item.Quantity) != 6000m ||
                positions[^1].Positions.Sum(item => item.NativeValue) != 90000m)
                throw new InvalidOperationException("Synthetic investment replay does not match expected values.");
        }
    }

    internal static void Run(string theme, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var language in new[] { L.French, "de", "ja", "zh-Hans" })
        {
            L.SetLanguage(language);
            using var workspace = new DocumentWorkspace();
            workspace.New("Synthetic portfolio qualification");
            var portfolio = new InvestmentPortfolio(Guid.NewGuid(), "Atlas", "EUR", InvestmentCostMethod.Fifo, true);
            var second = new InvestmentPortfolio(Guid.NewGuid(), "Meridian", "EUR", InvestmentCostMethod.WeightedAverage, true);
            InvestmentAsset[] assets =
            [
                new(Guid.NewGuid(), "Orion Global", "ORI", InvestmentAssetKind.Etf, "EUR", 4, Exchange: "X01"),
                new(Guid.NewGuid(), "Altair Industrial", "ALT", InvestmentAssetKind.Stock, "EUR", 2, Exchange: "X02"),
                new(Guid.NewGuid(), "Lyra Income", "LYR", InvestmentAssetKind.Bond, "EUR", 2),
                new(Guid.NewGuid(), "Vela Metals", "VLA", InvestmentAssetKind.PreciousMetal, "EUR", 4)
            ];
            var today = DateOnly.FromDateTime(DateTime.Today);
            var trades = new List<InvestmentTrade>();
            var quotes = new List<InvestmentQuote>();
            for (var index = 0; index < assets.Length; index++)
            {
                var asset = assets[index];
                var price = 28m + 7m * index;
                var quantity = 120m - 25m * index;
                trades.Add(new(Guid.NewGuid(), trades.Count + 1, portfolio.Id, today.AddDays(-90 + index * 10),
                    InvestmentKind.Buy, asset.Id, quantity, price, quantity * price, 3.25m, "EUR", 1m, 1m));
                for (var days = 84; days >= 0; days -= 7)
                {
                    var quoteDate = today.AddDays(-days);
                    var value = price + (84 - days) / 14m * (index % 2 == 0 ? 2 : -1);
                    quotes.Add(new(Guid.NewGuid(), asset.Id, quoteDate, value, "Synthetic close", null,
                        quoteDate.ToDateTime(new(18, 0), DateTimeKind.Utc)));
                }
            }
            trades.Add(new(Guid.NewGuid(), trades.Count + 1, portfolio.Id, today.AddDays(-12), InvestmentKind.Dividend,
                assets[0].Id, Gross: 49, Fee: 2, SettlementCode: "EUR", ReferencePerSettlement: 1));
            workspace.Model!.StageInvestments(new([portfolio, second], assets, trades, quotes));

            var names = new[] { "Overview", "Positions", "Transactions", "Quotes", "Performance" };
            for (var index = 0; index < names.Length; index++)
            {
                var window = ReadyWindow(workspace, portfolio);
                ((TabControl)window.FindName("Views")).SelectedIndex = index;
                Mission33BMatrix.Capture(window, names[index], theme, language, destination, "47");
            }
            var editor = ReadyWindow(workspace, portfolio);
            editor.OpenEditor("trade", trades[0].Id);
            Mission33BMatrix.Capture(editor, "TradeEditor", theme, language, destination, "47");
        }
    }

    private static InvestmentsWindow ReadyWindow(DocumentWorkspace workspace, InvestmentPortfolio portfolio)
    {
        var window = new InvestmentsWindow(workspace, () => Task.FromResult(false), () => Task.CompletedTask);
        ((ComboBox)window.FindName("Portfolio")).SelectedValue = portfolio.Id;
        window.Show();
        var timer = Stopwatch.StartNew();
        var metric = (TextBlock)window.FindName("MetricValue");
        while (!metric.Text.Contains("EUR", StringComparison.Ordinal) && timer.Elapsed < TimeSpan.FromSeconds(8))
        {
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Thread.Sleep(15);
        }
        if (!metric.Text.Contains("EUR", StringComparison.Ordinal))
            throw new InvalidOperationException("Investment valuation did not render: " + ((TextBlock)window.FindName("Status")).Text);
        return window;
    }
}
