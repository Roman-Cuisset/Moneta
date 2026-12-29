using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moneta.App;
using Moneta.Core;
using Moneta.Core.Presentation;
using Moneta.Infrastructure.Storage;

namespace Moneta.WpfTests;

/// <summary>
/// Permanent isolated WPF STA non-regression suite for Mission 52:
/// AUD-007, AUD-012, AUD-037, AUD-040 UI behaviors and Light/Dark visual rendering.
/// </summary>
[TestClass]
public sealed class Mission52WpfTests
{
    private static readonly Currency Eur = WpfTestHarness.Eur;
    private static readonly Currency Kwd = CurrencyCatalog.All.Single(c => c.Code == "KWD").ToCurrency();

    private sealed class EmptyRateCache : IHistoricalRateCache
    {
        public OfficialRateSet? FindForRequestedDate(RateProvider provider, DateOnly date, CancellationToken cancellationToken = default) => null;
        public void Store(RateDownload download, CancellationToken cancellationToken = default) { }
    }

    [TestMethod]
    public void Aud007_Aud037_BudgetEditorWindow_CustomMidMonthAndFrenchDecimalThresholdsRoundTrip()
    {
        WpfTestHarness.RunOnSta(() =>
        {
            _ = WpfTestHarness.CreateIsolatedTestDir("m52-budget-ui", out _);
            L.SetLocale(L.French, L.French);
            var acc = new Account(Guid.NewGuid(), "Courant", Eur, 1500m);
            var cat = new LedgerCategory(Guid.NewGuid(), "Voyages");
            var doc = FinancialDocument.New("M52 Budget UI") with
            {
                Currencies = [Eur, Kwd],
                Accounts = [acc],
                SelectedAccountId = acc.Id,
                Categories = [cat]
            };

            var editor = new BudgetEditorWindow(doc, new DateOnly(2026, 4, 1), original: null, duplicate: false,
                currencies: [Eur, Kwd], defaultPeriod: BudgetPeriodKind.Custom)
            { ShowInTaskbar = false, Left = -20000, Top = -20000 };
            try
            {
                editor.Loaded += (_, _) => editor.Dispatcher.BeginInvoke(() =>
                {
                    editor.NameInput.Text = "Séjour Avril-Mai";
                    editor.PeriodInput.SelectedIndex = 2; // Custom
                    editor.MonthInput.Text = "15/04/2026";
                    editor.EndDateInput.Text = "14/05/2026";
                    editor.AmountInput.Text = "850,00";
                    editor.ThresholdsInput.Text = "85,5; 100";
                    editor.AccountsInput.SelectAll();
                    editor.CategoriesInput.SelectAll();
                    var apply = typeof(BudgetEditorWindow).GetMethod("Apply_Click", BindingFlags.Instance | BindingFlags.NonPublic)!;
                    apply.Invoke(editor, [editor, new RoutedEventArgs()]);
                });

                var accepted = editor.ShowDialog();
                Assert.IsTrue(accepted == true, $"Apply failed with error: {editor.ErrorText.Text}");
                Assert.IsNotNull(editor.Result, $"Apply failed with error: {editor.ErrorText.Text}");
                Assert.AreEqual(BudgetPeriodKind.Custom, editor.Result.PeriodKind);
                Assert.AreEqual(new DateOnly(2026, 4, 15), editor.Result.Month);
                Assert.AreEqual(new DateOnly(2026, 5, 14), editor.Result.EndDate);
                Assert.AreEqual(85000L, editor.Result.PlannedMinor);
                CollectionAssert.AreEqual(new[] { 85.5m, 100m }, editor.Result.AlertThresholds!.ToArray());

                // Reopen editor on the saved budget: formatted thresholds must NOT corrupt the French comma decimal
                var editAgain = new BudgetEditorWindow(doc, editor.Result.Month, original: editor.Result, duplicate: false, currencies: [Eur, Kwd])
                { ShowInTaskbar = false, Left = -20000, Top = -20000 };
                try
                {
                    editAgain.Show();
                    WpfTestHarness.PumpDispatcher();
                    Assert.AreEqual("85,5; 100", editAgain.ThresholdsInput.Text);
                }
                finally { editAgain.Close(); }
            }
            finally
            {
                if (editor.IsVisible) editor.Close();
                WpfTestHarness.PumpDispatcher();
            }
        });
    }

    [TestMethod]
    public void Aud012_Aud007_ReportsWindow_DisplaysOverlappingMonthlyAnnualAndCustomBudgetsInMonthView()
    {
        WpfTestHarness.RunOnSta(() =>
        {
            var dir = WpfTestHarness.CreateIsolatedTestDir("m52-reports-ui", out _);
            L.SetLocale(L.French, L.French);
            var path = Path.Combine(dir, "budgets.moneta");
            var acc = new Account(Guid.NewGuid(), "Courant", Eur, 3000m);
            var cat = new LedgerCategory(Guid.NewGuid(), "Vie");
            var monthly = new BudgetPlan(Guid.NewGuid(), "Mensuel Avril", new(2026, 4, 1), "EUR", 50000, [acc.Id], [cat.Id]);
            var custom = new BudgetPlan(Guid.NewGuid(), "Custom Mi-Avril", new(2026, 4, 15), "EUR", 30000, [acc.Id], [cat.Id])
            {
                PeriodKind = BudgetPeriodKind.Custom,
                EndDate = new(2026, 5, 14)
            };
            var annual = new BudgetPlan(Guid.NewGuid(), "Annuel 2026", new(2026, 1, 1), "EUR", 600000, [acc.Id], [cat.Id])
            {
                PeriodKind = BudgetPeriodKind.Annual
            };
            var doc = FinancialDocument.New("M52 Budgets") with
            {
                Accounts = [acc],
                SelectedAccountId = acc.Id,
                Categories = [cat],
                Budgets = [monthly, custom, annual]
            };
            MonetaFile.Create(path, doc).Dispose();

            using var ws = new DocumentWorkspace();
            ws.Open(path);
            var valuation = new HistoricalValuation(new HistoricalRateResolver(new EmptyRateCache(), []));
            var reports = new ReportsWindow(ws, new FinancialReportEngine(valuation), new ReportForecast(valuation),
                RateProvider.Nbrb, () => Task.FromResult(true))
            { ShowInTaskbar = false, Left = -20000, Top = -20000 };
            try
            {
                reports.Show();
                reports.BudgetMonth.Text = "04/2026";
                var updateRows = typeof(ReportsWindow).GetMethod("UpdateBudgetRows", BindingFlags.Instance | BindingFlags.NonPublic)!;
                updateRows.Invoke(reports, [Array.Empty<BudgetUsage>()]);
                WpfTestHarness.PumpDispatcher();

                Assert.AreEqual(3, reports.BudgetGrid.Items.Count,
                    "Monthly, Custom (Apr 15..May 14), and Annual (2026) budgets overlapping April 2026 must all appear.");
            }
            finally
            {
                reports.Close();
                WpfTestHarness.PumpDispatcher();
            }
        });
    }

    [TestMethod]
    public void Aud040_InvestmentEditor_DisablesCurrencyAndCostMethodOnlyWhenPortfolioHasTrades()
    {
        WpfTestHarness.RunOnSta(() =>
        {
            var dir = WpfTestHarness.CreateIsolatedTestDir("m52-inv-ui", out _);
            L.SetLocale(L.French, L.French);
            var path = Path.Combine(dir, "inv.moneta");
            var cash = new Account(Guid.NewGuid(), "Espèces", Eur, 2000m);
            var usedPortfolio = new InvestmentPortfolio(Guid.NewGuid(), "PEA Actif", "EUR", InvestmentCostMethod.Fifo, true, cash.Id);
            var emptyPortfolio = new InvestmentPortfolio(Guid.NewGuid(), "CTO Vide", "EUR", InvestmentCostMethod.WeightedAverage, false, null);
            var asset = new InvestmentAsset(Guid.NewGuid(), "ETF World", "CW8", InvestmentAssetKind.Etf, "EUR", 0);
            var buy = new InvestmentTrade(Guid.NewGuid(), 1, usedPortfolio.Id, new(2026, 2, 1), InvestmentKind.Buy,
                AssetId: asset.Id, Quantity: 2m, UnitPrice: 500m, Gross: 1000m, Fee: 0m,
                SettlementCode: "EUR", SettlementPerQuote: 1m, ReferencePerSettlement: 1m);
            var doc = FinancialDocument.New("M52 Inv") with
            {
                Accounts = [cash],
                SelectedAccountId = cash.Id,
                Investments = new InvestmentBook([usedPortfolio, emptyPortfolio], [asset], [buy], [])
            };
            MonetaFile.Create(path, doc).Dispose();

            using var ws = new DocumentWorkspace();
            ws.Open(path);
            var win = new InvestmentsWindow(ws, () => Task.FromResult(true), () => Task.CompletedTask)
            { ShowInTaskbar = false, Left = -20000, Top = -20000 };
            try
            {
                win.Show();
                WpfTestHarness.PumpDispatcher();

                var fieldsProp = typeof(InvestmentEditor).GetField("_fields", BindingFlags.Instance | BindingFlags.NonPublic)!;

                win.OpenEditor("portfolio", usedPortfolio.Id);
                WpfTestHarness.PumpDispatcher();
                var usedEditor = (InvestmentEditor)win.EditorHost.Content;
                var usedFields = (Dictionary<string, Control>)fieldsProp.GetValue(usedEditor)!;
                Assert.IsFalse(usedFields["currency"].IsEnabled, "Used portfolio currency must be disabled.");
                Assert.IsFalse(usedFields["method"].IsEnabled, "Used portfolio CostMethod must be disabled.");

                win.OpenEditor("portfolio", emptyPortfolio.Id);
                WpfTestHarness.PumpDispatcher();
                var emptyEditor = (InvestmentEditor)win.EditorHost.Content;
                var emptyFields = (Dictionary<string, Control>)fieldsProp.GetValue(emptyEditor)!;
                Assert.IsTrue(emptyFields["currency"].IsEnabled, "Empty portfolio currency must remain editable.");
                Assert.IsTrue(emptyFields["method"].IsEnabled, "Empty portfolio CostMethod must remain editable.");
            }
            finally
            {
                win.Close();
                WpfTestHarness.PumpDispatcher();
            }
        });
    }

    [TestMethod]
    public void Mission52_VisualAudit_ModifiedFinancialWindows_RenderCleanlyInLightAndDark()
    {
        WpfTestHarness.RunOnSta(() =>
        {
            var dir = WpfTestHarness.CreateIsolatedTestDir("m52-visual", out _);
            var captureDir = Environment.GetEnvironmentVariable("MONETA_M52_CAPTURES_DIR");
            if (!string.IsNullOrWhiteSpace(captureDir))
                Directory.CreateDirectory(captureDir);

            var path = Path.Combine(dir, "visual.moneta");
            var acc = new Account(Guid.NewGuid(), "Compte Courant", Eur, 4500m);
            var cat = new LedgerCategory(Guid.NewGuid(), "Voyages");
            var monthly = new BudgetPlan(Guid.NewGuid(), "Budget Mensuel", new(2026, 4, 1), "EUR", 50000, [acc.Id], [cat.Id]);
            var custom = new BudgetPlan(Guid.NewGuid(), "Séjour Printemps", new(2026, 4, 15), "EUR", 85000, [acc.Id], [cat.Id])
            {
                PeriodKind = BudgetPeriodKind.Custom,
                EndDate = new(2026, 5, 14),
                AlertThresholds = [85.5m, 100m]
            };
            var annual = new BudgetPlan(Guid.NewGuid(), "Enveloppe Annuelle", new(2026, 1, 1), "EUR", 600000, [acc.Id], [cat.Id])
            {
                PeriodKind = BudgetPeriodKind.Annual
            };
            var portfolio = new InvestmentPortfolio(Guid.NewGuid(), "PEA Synthétique", "EUR", InvestmentCostMethod.Fifo, true, acc.Id);
            var asset = new InvestmentAsset(Guid.NewGuid(), "ETF Monde", "CW8", InvestmentAssetKind.Etf, "EUR", 0);
            var buy = new InvestmentTrade(Guid.NewGuid(), 1, portfolio.Id, new(2026, 2, 1), InvestmentKind.Buy,
                AssetId: asset.Id, Quantity: 4m, UnitPrice: 500m, Gross: 2000m, Fee: 0m,
                SettlementCode: "EUR", SettlementPerQuote: 1m, ReferencePerSettlement: 1m);
            var doc = FinancialDocument.New("M52 Visual") with
            {
                Currencies = [Eur, Kwd],
                Accounts = [acc],
                SelectedAccountId = acc.Id,
                Categories = [cat],
                Budgets = [monthly, custom, annual],
                Investments = new InvestmentBook([portfolio], [asset], [buy], [])
            };
            MonetaFile.Create(path, doc).Dispose();

            try
            {
                foreach (var (theme, lang) in new[] { ("Light", L.French), ("Dark", L.English) })
                {
                    WpfTestHarness.SetTheme(theme);
                    L.SetLocale(lang, lang);

                    // 1. BudgetEditorWindow (Custom period + decimal alert thresholds)
                    var editor = new BudgetEditorWindow(doc, custom.Month, original: custom, duplicate: false, currencies: [Eur, Kwd])
                    { ShowInTaskbar = false, Left = -20000, Top = -20000 };
                    try
                    {
                        editor.Show();
                        WpfTestHarness.PumpDispatcher();
                        Assert.IsTrue(editor.ActualWidth > 400 && editor.ActualHeight > 300);
                        SaveShot(editor, captureDir, $"BudgetEditorWindow_Custom_{theme}.png");
                    }
                    finally { editor.Close(); }

                    using var ws = new DocumentWorkspace();
                    ws.Open(path);
                    var valuation = new HistoricalValuation(new HistoricalRateResolver(new EmptyRateCache(), []));

                    // 2. ReportsWindow (Budgets tab with Monthly + Custom + Annual)
                    var reports = new ReportsWindow(ws, new FinancialReportEngine(valuation), new ReportForecast(valuation),
                        RateProvider.Nbrb, () => Task.FromResult(true))
                    { ShowInTaskbar = false, Left = -20000, Top = -20000, Width = 1040, Height = 680 };
                    try
                    {
                        reports.Show();
                        reports.Views.SelectedItem = reports.BudgetsTab;
                        reports.BudgetMonth.Text = "04/2026";
                        typeof(ReportsWindow).GetMethod("UpdateBudgetRows", BindingFlags.Instance | BindingFlags.NonPublic)!
                            .Invoke(reports, [Array.Empty<BudgetUsage>()]);
                        WpfTestHarness.PumpDispatcher();
                        Assert.AreEqual(3, reports.BudgetGrid.Items.Count);
                        SaveShot(reports, captureDir, $"ReportsWindow_Budgets_{theme}.png");
                    }
                    finally { reports.Close(); }

                    // 3. InvestmentsWindow (Portfolio editor with locked CostMethod)
                    var invWin = new InvestmentsWindow(ws, () => Task.FromResult(true), () => Task.CompletedTask)
                    { ShowInTaskbar = false, Left = -20000, Top = -20000, Width = 1040, Height = 680 };
                    try
                    {
                        invWin.Show();
                        invWin.OpenEditor("portfolio", portfolio.Id);
                        WpfTestHarness.PumpDispatcher();
                        Assert.IsTrue(invWin.ActualWidth > 600 && invWin.ActualHeight > 400);
                        SaveShot(invWin, captureDir, $"InvestmentsWindow_LockedMethod_{theme}.png");
                    }
                    finally { invWin.Close(); }
                }
            }
            finally
            {
                WpfTestHarness.SetTheme("Light");
                L.SetLocale(L.French, L.French);
            }
        }, timeoutSeconds: 45);
    }

    private static void SaveShot(Window window, string? captureDir, string fileName)
    {
        if (string.IsNullOrWhiteSpace(captureDir)) return;
        window.UpdateLayout();
        var root = window.Content as FrameworkElement ?? window;
        var w = Math.Max(1, (int)Math.Ceiling(root.ActualWidth));
        var h = Math.Max(1, (int)Math.Ceiling(root.ActualHeight));
        var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            var bg = window.Background ?? Brushes.White;
            dc.DrawRectangle(bg, null, new Rect(0, 0, w, h));
            dc.DrawRectangle(new VisualBrush(root), null, new Rect(0, 0, w, h));
        }
        rtb.Render(dv);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(rtb));
        using var fs = File.Create(Path.Combine(captureDir, fileName));
        encoder.Save(fs);
    }
}
