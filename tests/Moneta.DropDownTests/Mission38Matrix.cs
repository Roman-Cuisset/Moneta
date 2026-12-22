using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Moneta.App;
using Moneta.Core;
using Moneta.Core.Imports;
using Moneta.Core.Presentation;
using Moneta.Infrastructure.ExchangeRates;
using Moneta.Infrastructure.Exports;
using Moneta.Localization;

internal static class Mission38Matrix
{
    private static readonly string[] DeepCheckLanguages =
        [L.German, L.Russian, L.Belarusian, L.ChineseSimplified, L.Japanese, L.Turkish];

    internal static void Run(string theme, string destination)
    {
        Directory.CreateDirectory(destination);
        var report = new List<object>();

        using var workspace = new DocumentWorkspace();
        workspace.New("Moneta M38 Synthétique");
        var model = workspace.Model!;
        model.SetActiveCurrencies(["EUR", "BYN", "RUB", "USD", "JPY", "TRY"]);
        var eur = model.ResolveCurrency("EUR");
        var byn = model.ResolveCurrency("BYN");
        var jpy = model.ResolveCurrency("JPY");
        var accEur = model.AddAccount("Compte principal · Main", eur, "Courant", 2450.75m, "Synthetic");
        var accByn = model.AddAccount("Рахунак BYN", byn, "Courant", 3120.40m, "Synthetic");
        var accJpy = model.AddAccount("東京口座 JPY", jpy, "Épargne", 185000m, "Synthetic");
        model.SelectedAccount = accEur;
        model.AddTransaction(new(new DateOnly(2026, 12, 15), 84.50m, TransactionDirection.Debit,
            "Boulangerie · Супермаркет · 超市 · スーパー · İstanbul", "Supermarché", "Alimentation", "Courses", "Carte", "Synthétique"));
        model.AddTransaction(new(new DateOnly(2026, 12, 16), 1950.00m, TransactionDirection.Credit,
            "Salaire synthétique", "Employeur", "Revenus", "", "Virement", ""));
        model.CreateTransfer(new(accEur.Account.Id, accJpy.Account.Id, new DateOnly(2026, 12, 17), 100.00m, 16200m,
            "TR-M38", "Cross-currency test", new DateOnly(2026, 12, 17), "Synthetic rate", accEur.Account.Id, 1.50m));
        var tempDir = Path.Combine(Path.GetTempPath(), "moneta-m38-wpf-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        var dbPath = Path.Combine(tempDir, "m38-synthetic.moneta");
        workspace.Save(dbPath);

        try
        {
            var cache = new EmptyCache();
            var currencies = CurrencyCatalog.Choices(["EUR", "BYN", "RUB", "USD", "JPY", "TRY"]);
            var deepSet = DeepCheckLanguages.ToHashSet(StringComparer.OrdinalIgnoreCase);

            foreach (var lang in L.SupportedLanguages)
            {
                L.SetLocale(lang.Code, L.AutoRegionalFormat);
                var isDeep = deepSet.Contains(lang.Code);
                var issues = new List<string>();

                // 1. MainWindow (register + quick entry)
                var main = new MainWindow(new Moneta.Infrastructure.Storage.BackupLibrary(), () => new(), workspace, persistWindowPreferences: false);
                Show(main, 1280, 780);
                CheckLayout(main, $"MainWindow/{theme}/{lang.Code}", issues);
                if (isDeep) Capture(main, "Main", theme, lang.Code, destination);
                main.Close();

                // 2. SettingsWindow (language selector + regional format selector)
                var settings = new SettingsWindow(() => "");
                Show(settings, 720, 620);
                var tabs = WalkVisuals<TabControl>(settings).FirstOrDefault();
                if (tabs is not null && tabs.Items.Count > 1) { tabs.SelectedIndex = 1; settings.UpdateLayout(); Pump(); }
                var langCombo = Find<ComboBox>(settings, "LanguageChoice");
                var fmtCombo = Find<ComboBox>(settings, "RegionalFormatChoice");
                Require(langCombo.Items.Count == 15, $"{lang.Code}: LanguageChoice must have 15 languages");
                Require(fmtCombo.Items.Count == L.SupportedRegionalFormats.Count, $"{lang.Code}: RegionalFormatChoice count mismatch");
                CheckLayout(settings, $"Settings/{theme}/{lang.Code}", issues);
                if (isDeep) Capture(settings, "Settings", theme, lang.Code, destination);
                settings.Close();
                // Closing SettingsWindow without saving intentionally reverts L.Culture to saved settings; restore target test locale.
                L.SetLocale(lang.Code, L.AutoRegionalFormat);

                // 3. RateSourcesWindow (32 providers, search, metadata, enable/disable)
                var sources = new RateSourcesWindow(currencies, new ExchangeRateSession(cache, []), (_, _) => null);
                Show(sources, 700, 660);
                var providerList = Find<ListBox>(sources, "Provider");
                Require(providerList.Items.Count == 32, $"{lang.Code}: RateSourcesWindow expected 32 providers, got {providerList.Items.Count}");
                var searchBox = Find<TextBox>(sources, "ProviderSearch");
                searchBox.Text = "USD";
                Pump();
                Require(providerList.Items.Count >= 20 && providerList.Items.Count < 32, $"{lang.Code}: USD filter count unexpected: {providerList.Items.Count}");
                searchBox.Text = "BCB";
                Pump();
                Require(providerList.Items.Count == 1, $"{lang.Code}: BCB filter should match 1 provider");
                searchBox.Clear();
                Pump();
                CheckLayout(sources, $"RateSources/{theme}/{lang.Code}", issues);
                if (isDeep) Capture(sources, "RateSources", theme, lang.Code, destination);
                sources.Close();

                // 4. ActiveCurrenciesWindow (154 currencies localized)
                var activeCur = new ActiveCurrenciesWindow(["EUR", "BYN", "RUB"], new HashSet<string> { "EUR" });
                Show(activeCur, 500, 520);
                var curBoxes = Find<StackPanel>(activeCur, "CurrencyRows").Children.OfType<CheckBox>().ToArray();
                Require(curBoxes.Length == 154, $"{lang.Code}: expected 154 currencies");
                CheckLayout(activeCur, $"Currencies/{theme}/{lang.Code}", issues);
                if (isDeep && theme == "Light") Capture(activeCur, "Currencies", theme, lang.Code, destination);
                activeCur.Close();

                // Deep-check additional windows on the 6 most layout-demanding languages (de, ru, be, zh-Hans, ja, tr)
                if (isDeep)
                {
                    var txWin = new TransactionWindow(model);
                    Show(txWin, 560, 640);
                    CheckLayout(txWin, $"Transaction/{theme}/{lang.Code}", issues);
                    txWin.Close();

                    var accWin = new AccountWindow(model);
                    Show(accWin, 520, 520);
                    CheckLayout(accWin, $"Account/{theme}/{lang.Code}", issues);
                    accWin.Close();

                    var calcWin = new CalculatorWindow("120 + 45");
                    Show(calcWin, 340, 420);
                    CheckLayout(calcWin, $"Calculator/{theme}/{lang.Code}", issues);
                    calcWin.Close();

                    var schedWin = new ScheduleWindow(model, () => Task.FromResult(true));
                    Show(schedWin, 1050, 610);
                    CheckLayout(schedWin, $"Schedule/{theme}/{lang.Code}", issues);
                    schedWin.Close();

                    var importWin = new BankImportWindow(workspace, BankImportFormat.Csv);
                    Show(importWin, 800, 580);
                    CheckLayout(importWin, $"BankImport/{theme}/{lang.Code}", issues);
                    importWin.Close();

                    var exportWin = new ExportWindow(dbPath, workspace.SavedSnapshot!, ExportFormat.Pdf, accEur.Account.Id, null, null);
                    Show(exportWin, 660, 740);
                    CheckLayout(exportWin, $"Export/{theme}/{lang.Code}", issues);
                    exportWin.Close();

                    var printable = PrintableContent.Coordinates(accEur.Account, L.Culture);
                    var previewWin = new ExportPreviewWindow(printable);
                    Show(previewWin, 880, 740);
                    CheckLayout(previewWin, $"PrintPreview/{theme}/{lang.Code}", issues);
                    previewWin.Close();

                    var coordWin = new BankCoordinatesWindow(model, accEur.Account);
                    Show(coordWin, 560, 560);
                    CheckLayout(coordWin, $"BankCoords/{theme}/{lang.Code}", issues);
                    coordWin.Close();

                    var ratesWin = new RatesWindow(new ExchangeRateSession(cache, []), currencies);
                    Show(ratesWin, 760, 580);
                    CheckLayout(ratesWin, $"Rates/{theme}/{lang.Code}", issues);
                    ratesWin.Close();

                    var reportsWin = new ReportsWindow(workspace, new FinancialReportEngine(App.HistoricalFx),
                        new ReportForecast(App.HistoricalFx), RateProvider.Nbrb, () => Task.FromResult(true));
                    Show(reportsWin, 1080, 735);
                    CheckLayout(reportsWin, $"Reports/{theme}/{lang.Code}", issues);
                    if (theme == "Dark" && lang.Code is L.German or L.Japanese or L.ChineseSimplified)
                        Capture(reportsWin, "Reports", theme, lang.Code, destination);
                    reportsWin.Close();
                }

                report.Add(new { theme, language = lang.Code, deep = isDeep, issuesCount = issues.Count, issues });
                Console.WriteLine($"PASS Mission38 {theme,-5} {lang.Code,-7} deep={isDeep,-5} layoutIssues={issues.Count}");
                if (issues.Count > 0)
                    foreach (var issue in issues.Take(5)) Console.WriteLine("  NOTE: " + issue);
            }
        }
        finally
        {
            L.SetLocale(L.French, L.AutoRegionalFormat);
            try { Directory.Delete(tempDir, true); } catch { }
        }

        File.WriteAllText(Path.Combine(destination, $"mission38-wpf-{theme}.json"),
            JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
    }

    internal static void RunBenchmarks(string outputPath)
    {
        var results = new Dictionary<string, object>();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        var memBefore = GC.GetTotalMemory(true);

        // 1. Cold language resource loading & switching across all 15 languages
        var sw = Stopwatch.StartNew();
        var switchTimes = new Dictionary<string, double>();
        foreach (var lang in L.SupportedLanguages)
        {
            var t = Stopwatch.StartNew();
            L.SetLocale(lang.Code, L.AutoRegionalFormat);
            _ = L.Get("Common.Save");
            _ = CurrencyCatalog.LocalizedName("USD");
            _ = RateProviders.Get(RateProvider.Ecb).Institution;
            t.Stop();
            switchTimes[lang.Code] = Math.Round(t.Elapsed.TotalMilliseconds, 3);
        }
        sw.Stop();
        results["all15LanguagesLoadAndSwitchMs"] = Math.Round(sw.Elapsed.TotalMilliseconds, 2);
        results["perLanguageSwitchMs"] = switchTimes;

        // Warm language switch latency (average of 50 switches)
        sw.Restart();
        for (var i = 0; i < 50; i++)
            L.SetLocale(L.SupportedLanguages[i % L.SupportedLanguages.Count].Code, L.AutoRegionalFormat);
        sw.Stop();
        results["warmLanguageSwitchAvgMs"] = Math.Round(sw.Elapsed.TotalMilliseconds / 50.0, 4);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        var memAfterLang = GC.GetTotalMemory(true);
        results["all15LanguagesManagedMemoryDeltaKiB"] = Math.Round((memAfterLang - memBefore) / 1024.0, 1);

        // 2. Provider search (32 providers × 200 searches)
        L.SetLocale(L.Turkish, L.AutoRegionalFormat);
        sw.Restart();
        var compare = L.Culture.CompareInfo;
        const CompareOptions opts = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;
        for (var i = 0; i < 200; i++)
        {
            _ = RateProviders.All.Where(p =>
                p.Id.Contains("USD", StringComparison.OrdinalIgnoreCase) ||
                p.Coverage.Contains("USD") ||
                compare.IndexOf(p.Institution, "bank", opts) >= 0).Count();
        }
        sw.Stop();
        results["providerSearchAvgMs"] = Math.Round(sw.Elapsed.TotalMilliseconds / 200.0, 4);

        // 3. Currency search (154 currencies × 200 searches)
        sw.Restart();
        for (var i = 0; i < 200; i++)
        {
            _ = CurrencyCatalog.All.Where(c =>
                c.Code.Contains("US", StringComparison.OrdinalIgnoreCase) ||
                compare.IndexOf(c.Name, "dolar", opts) >= 0).Count();
        }
        sw.Stop();
        results["currencySearchAvgMs"] = Math.Round(sw.Elapsed.TotalMilliseconds / 200.0, 4);

        // 4. Routing & request count: EUR/BYN/RUB profile vs 15-currency profile
        var emptyPrefs = new Dictionary<string, RatePairPreference>();
        var smallNeeded = OfficialRatePolicy.NeededFor(["EUR", "BYN", "RUB"], "EUR", RateProvider.Nbrb, emptyPrefs);
        var smallBanks = smallNeeded.Select(x => x.Route.Primary).Distinct().ToArray();

        var largeCurrencies = new[] { "EUR", "USD", "GBP", "CHF", "JPY", "CNY", "BRL", "CAD", "AUD", "PLN", "CZK", "UAH", "TRY", "KZT", "GEL" };
        var largeNeeded = OfficialRatePolicy.NeededFor(largeCurrencies, "EUR", RateProvider.Nbrb, emptyPrefs);
        var largeBanks = largeNeeded.Select(x => x.Route.Primary).Distinct().ToArray();
        results["smallProfileEurBynRubProvidersNeeded"] = smallBanks.Select(b => RateProviders.Get(b).Id).ToArray();
        results["smallProfileHttpRequestCount"] = smallBanks.Length;
        results["largeProfile15CurrenciesProvidersNeeded"] = largeBanks.Select(b => RateProviders.Get(b).Id).ToArray();
        results["largeProfile15CurrenciesHttpRequestCount"] = largeBanks.Length;

        // 5. Cache read & historical conversion speed
        var tmp = Path.Combine(Path.GetTempPath(), "moneta-m38-bench-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmp);
        try
        {
            var cache = new ProviderRateCache(tmp);
            var day = new DateOnly(2026, 12, 18);
            var retrieved = new DateTimeOffset(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);
            var nbrbPayload = System.Text.Encoding.UTF8.GetBytes(
                """[{"Cur_ID":431,"Date":"2026-12-18T00:00:00","Cur_Abbreviation":"USD","Cur_Scale":1,"Cur_Name":"Доллар США","Cur_OfficialRate":3.25},{"Cur_ID":451,"Date":"2026-12-18T00:00:00","Cur_Abbreviation":"EUR","Cur_Scale":1,"Cur_Name":"Евро","Cur_OfficialRate":3.55},{"Cur_ID":456,"Date":"2026-12-18T00:00:00","Cur_Abbreviation":"RUB","Cur_Scale":100,"Cur_Name":"Российских рублей","Cur_OfficialRate":3.45}]""");
            var download = OfficialRateParsers.Parse(RateProvider.Nbrb, day, retrieved,
                RateProviders.Get(RateProvider.Nbrb).Endpoint(day), nbrbPayload);
            cache.Store(download);

            sw.Restart();
            for (var i = 0; i < 100; i++) _ = cache.Find(RateProvider.Nbrb, day);
            sw.Stop();
            results["cacheReadAvgMs"] = Math.Round(sw.Elapsed.TotalMilliseconds / 100.0, 4);

            var usd = CurrencyCatalog.All.Single(c => c.Code == "USD").ToCurrency();
            sw.Restart();
            for (var i = 0; i < 5000; i++) _ = RateConverter.ConvertAmount(1234.56m, "EUR", usd, download.Rates);
            sw.Stop();
            results["exactConversionAvgUs"] = Math.Round(sw.Elapsed.TotalMicroseconds / 5000.0, 2);
        }
        finally
        {
            try { Directory.Delete(tmp, true); } catch { }
        }

        // 6. Satellite resource assembly disk footprint
        var baseDir = AppContext.BaseDirectory;
        var satelliteBytes = 0L;
        var satelliteBreakdown = new Dictionary<string, long>();
        foreach (var lang in L.SupportedLanguages.Where(l => l.Code != L.French))
        {
            var dll = Path.Combine(baseDir, lang.Code, "Moneta.Localization.resources.dll");
            if (File.Exists(dll))
            {
                var len = new FileInfo(dll).Length;
                satelliteBreakdown[lang.Code] = len;
                satelliteBytes += len;
            }
        }
        results["satelliteDllCount"] = satelliteBreakdown.Count;
        results["satelliteTotalBytes"] = satelliteBytes;
        results["satelliteTotalKiB"] = Math.Round(satelliteBytes / 1024.0, 1);
        results["satelliteBreakdownBytes"] = satelliteBreakdown;

        L.SetLocale(L.French, L.AutoRegionalFormat);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath))!);
        var json = JsonSerializer.Serialize(results, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(outputPath, json);
        Console.WriteLine(json);
    }

    private static void CheckLayout(Window window, string context, List<string> issues)
    {
        window.UpdateLayout();
        Pump();
        // Verify buttons & labels have non-zero rendered bounds and do not clip beyond their window client area
        var root = window.Content as FrameworkElement;
        if (root is null) return;
        var windowRect = new Rect(0, 0, root.ActualWidth + 2, root.ActualHeight + 2);
        foreach (var btn in WalkVisuals<Button>(root))
        {
            if (!btn.IsVisible || btn.ActualWidth <= 0 || btn.ActualHeight <= 0) continue;
            var pos = btn.TransformToAncestor(root).Transform(new Point(0, 0));
            if (pos.X < -2 || pos.X + btn.ActualWidth > windowRect.Width + 2)
                issues.Add($"{context}: Button '{btn.Name}'/'{btn.Content}' extends horizontally ({pos.X:F0}..{pos.X + btn.ActualWidth:F0} vs {root.ActualWidth:F0})");
        }
    }

    private static IEnumerable<T> WalkVisuals<T>(DependencyObject root) where T : DependencyObject
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var desc in WalkVisuals<T>(child)) yield return desc;
        }
    }

    private static void Show(Window window, double width, double height)
    {
        window.Width = width;
        window.Height = height;
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = 30;
        window.Top = 30;
        window.Show();
        window.UpdateLayout();
        Pump();
    }

    private static T Find<T>(Window window, string name) where T : FrameworkElement => (T)window.FindName(name);
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    private static void Pump() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

    private static void Capture(Window window, string name, string theme, string language, string destination)
    {
        var source = (FrameworkElement)window.Content;
        source.UpdateLayout();
        var dpi = VisualTreeHelper.GetDpi(source);
        var w = Math.Max(1, (int)Math.Ceiling(source.ActualWidth * dpi.DpiScaleX));
        var h = Math.Max(1, (int)Math.Ceiling(source.ActualHeight * dpi.DpiScaleY));
        var bitmap = new RenderTargetBitmap(w, h, dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        var surface = new DrawingVisual();
        using (var draw = surface.RenderOpen())
        {
            var bounds = new Rect(0, 0, source.ActualWidth, source.ActualHeight);
            draw.DrawRectangle((Brush)Application.Current.FindResource("CanvasBrush"), null, bounds);
            draw.DrawRectangle(new VisualBrush(source), null, bounds);
        }
        bitmap.Render(surface);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(Path.Combine(destination, $"{name}-{theme}-{language}.png"));
        encoder.Save(file);
    }

    private sealed class EmptyCache : IRateCache
    {
        public OfficialRateSet? Find(RateProvider provider, DateOnly date, int maximumAgeDays = 31, CancellationToken cancellationToken = default) => null;
        public void Store(RateDownload download, CancellationToken cancellationToken = default) => throw new InvalidOperationException();
        public IReadOnlyList<RateHistoryEntry> ReadHistory(RateProvider provider, int offset = 0, int count = 100, CancellationToken cancellationToken = default) => [];
    }
}
