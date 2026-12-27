using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Moneta.App;
using Moneta.Core;
using Moneta.Core.Presentation;
using Moneta.Infrastructure.Exports;
using Moneta.Infrastructure.Storage;
using Moneta.Localization;

internal static class Mission48Matrix
{
    private static readonly Currency Eur = new CurrencyRegistry().Get("EUR");
    private static readonly DateOnly Day = new(2026, 1, 1);

    internal static void Run(string theme, string destination)
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        Directory.CreateDirectory(destination);
        foreach (var language in new[] { L.French, "de", "ja", "zh-Hans" })
        {
            L.SetLanguage(language);
            var (document, rows, _) = Fixture(14);
            using var folder = new DirectoryLease();
            var path = Path.Combine(folder.Path, "synthetic.moneta");
            MonetaFile.Create(path, document, rows).Dispose();
            using var workspace = new DocumentWorkspace();
            workspace.Open(path);
            var search = new LedgerSearchWindow(path, workspace.SavedSnapshot!, _ => Task.FromResult(true),
                () => (document.Accounts[0].Id, document.Accounts[0].Name));
            search.Open(null, advanced: true);
            ((ComboBox)search.FindName("ExtraField")).SelectedIndex = 1;
            ((ComboBox)search.FindName("ExtraMode")).SelectedIndex = 4;
            ((TextBox)search.FindName("ExtraValue")).Text = "10";
            ((Button)search.FindName("ApplySearch")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Wait(() => ((DataGrid)search.FindName("Results")).Items.Count == 4, TimeSpan.FromSeconds(10));
            Mission33BMatrix.Capture(search, "ExtraFilter", theme, language, destination, "48");

            var transfer = new TransferWindow(workspace.Model!);
            transfer.Width = 590;
            transfer.Show();
            ApplyManualRate(transfer);
            Mission33BMatrix.Capture(transfer, "Transfer", theme, language, destination, "48");

            var plot = new ReportPlots();
            plot.SetData([new("a", "Atlas", new(0, 45.50m, 1, 0)), new("b", "Meridian", new(0, 29.15m, 1, 0)),
                new("c", "Orion", new(0, 20.90m, 1, 0))], Eur, ReportPlots.ModeDonut);
            var chart = plot.CaptureForPrint(L.Get("Common.Charts"), "EUR · 2026");
            var content = new PrintableContent(L.Get("Common.Charts"), "Synthetic · EUR", L.Culture, []) { Charts = [chart] };
            var printLayout = new PrintLayout(Landscape: true);
            var printed = DocumentExport.Paginate(content, printLayout);
            if (printed.Pages.Single().Chart is not { Width: > 0, Height: > 0 }) throw new InvalidOperationException("Missing chart");
            var clock = Stopwatch.StartNew();
            ExportFiles.WriteTable(Path.Combine(destination, $"48-Charts-{language}-{theme}.pdf"), true, content, ExportFormat.Pdf,
                new ExportOptions { Layout = printLayout });
            Console.WriteLine($"PDF {language} {theme} {clock.Elapsed.TotalMilliseconds:F1} ms");
            if (language == L.French) VerifyAllChartModesAndInvestmentOverviewPdf(theme, destination);
            var preview = new ExportPreviewWindow(content, landscape: true);
            preview.Show();
            Wait(() => FindChartImage(preview), TimeSpan.FromSeconds(15));
            Mission33BMatrix.Capture(preview, "ChartPreview", theme, language, destination, "48");

            var main = new MainWindow(new BackupLibrary(), () => new BackupPolicy(), workspace, persistWindowPreferences: false);
            main.Width = 1050;
            main.Height = 690;
            main.Show();
            main.ApplySignedRegisterAmount(true);
            var signed = (DataGridTextColumn)main.FindName("RegisterDebitColumn");
            if (((System.Windows.Data.Binding)signed.Binding).Path.Path != nameof(LedgerRow.SignedAmountText))
                throw new InvalidOperationException("Signed amount binding missing");
            Mission33BMatrix.Capture(main, "SignedRegister", theme, language, destination, "48");
            Wait(() => !main.IsVisible, TimeSpan.FromSeconds(10));
        }
    }

    private static void ApplyManualRate(TransferWindow transfer)
    {
        ((TextBox)transfer.FindName("DebitAmount")).Text = "10";
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(80) };
        var clock = Stopwatch.StartNew();
        var openedPrompt = false;
        var confirmed = false;
        timer.Tick += (_, _) =>
        {
            if (Application.Current.Windows.OfType<PromptWindow>().FirstOrDefault(window => window.IsLoaded) is { } prompt)
            {
                Visuals<TextBox>(prompt).Single().Text = "3";
                openedPrompt = true;
                Visuals<Button>(prompt).Single(button => button.IsDefault).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
            else if (Application.Current.Windows.OfType<MonetaDialog>().FirstOrDefault(window => window.IsLoaded) is { } confirmation &&
                Visuals<Button>(confirmation).FirstOrDefault(button => AutomationProperties.GetAutomationId(button) == "Yes") is { } yes)
            {
                confirmed = true;
                yes.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
            if (clock.Elapsed > TimeSpan.FromSeconds(10))
                foreach (Window child in transfer.OwnedWindows.Cast<Window>().ToArray()) child.Close();
        };
        timer.Start();
        try { ((Button)transfer.FindName("UseManualRate")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); }
        finally { timer.Stop(); }
        var credit = (TextBox)transfer.FindName("CreditAmount");
        if (!openedPrompt || !confirmed || !decimal.TryParse(credit.Text, L.FormatCulture, out var amount) || amount != 30m ||
            ((TextBox)transfer.FindName("RateSource")).Text != L.Get("ManualFx.Source"))
            throw new InvalidOperationException("Manual rate did not populate the draft.");
    }

    private static IEnumerable<T> Visuals<T>(DependencyObject element) where T : DependencyObject
    {
        if (element is T match) yield return match;
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(element); index++)
            foreach (var child in Visuals<T>(VisualTreeHelper.GetChild(element, index))) yield return child;
    }

    private static void VerifyAllChartModesAndInvestmentOverviewPdf(string theme, string destination)
    {
        var groups = new ReportGroup[]
        {
            new("2026-01", "Jan 2026", new(120m, 45.50m, 2, 0)),
            new("2026-02", "Feb 2026", new(95m, 62.10m, 2, 0)),
            new("2026-03", "Mar 2026", new(150m, 38.90m, 2, 0))
        };
        var netWorth = new NetWorthPoint[]
        {
            new(new(2026, 1, 1), [], null, null, 1000m, [], false, false),
            new(new(2026, 2, 1), [], null, null, 1080m, [], false, false),
            new(new(2026, 3, 1), [], null, null, 1190m, [], false, false)
        };
        var comparison = new NetWorthPoint[]
        {
            new(new(2026, 1, 1), [], null, null, 950m, [], false, false),
            new(new(2026, 2, 1), [], null, null, 990m, [], false, false),
            new(new(2026, 3, 1), [], null, null, 1020m, [], false, false)
        };
        var cumulative = new CumulativeFlowPoint[]
        {
            new(new(2026, 1, 1), 74.50m, 74.50m, true),
            new(new(2026, 2, 1), 32.90m, 107.40m, true),
            new(new(2026, 3, 1), 111.10m, 218.50m, true)
        };
        var balances = new NetWorthAccountPoint[]
        {
            new(Guid.NewGuid(), "Atlas", "EUR", 1400m, 1400m, null, null, null),
            new(Guid.NewGuid(), "Meridian", "EUR", -210m, -210m, null, null, null)
        };

        var allCharts = new List<PrintableChart>();
        var plot = new ReportPlots();
        foreach (var mode in new[] { ReportPlots.ModeDonut, ReportPlots.ModeExpenseBars, ReportPlots.ModeIncomeExpenseBars })
        {
            plot.SetData(groups, Eur, mode);
            allCharts.Add(plot.CaptureForPrint($"Mode {mode}", "EUR · 2026"));
        }
        plot.SetNetWorthData(netWorth, Eur, comparison, "Value", "Cost");
        allCharts.Add(plot.CaptureForPrint("Net worth", "EUR · 2026"));
        plot.SetCumulativeData(cumulative, Eur);
        allCharts.Add(plot.CaptureForPrint("Cumulative", "EUR · 2026"));
        plot.SetAssetsLiabilitiesData(balances, Eur);
        allCharts.Add(plot.CaptureForPrint("Assets/Liabilities", "EUR · 2026"));

        var layout = new PrintLayout(Landscape: true);
        var allDoc = DocumentExport.Paginate(new PrintableContent("All modes", "Synthetic", L.Culture, []) { Charts = allCharts }, layout);
        if (allDoc.Pages.Count != 6 || allDoc.Pages.Any(page => page.Chart is not { Width: > 0, Height: > 0 }))
            throw new InvalidOperationException("Not all 6 chart modes paginated properly.");

        var historyChart = allCharts[3];
        var allocationChart = allCharts[0];
        var investmentContent = new PrintableContent(L.Get("Investments.Title"), "Synthetic · 2026 · EUR", L.Culture, [])
        {
            FormatCulture = L.FormatCulture,
            Charts = [historyChart, allocationChart]
        };
        var investmentDoc = DocumentExport.Paginate(investmentContent, layout);
        if (investmentDoc.Pages.Count != 2 || investmentDoc.Pages.Any(page => page.Chart is not { Width: > 0, Height: > 0 }))
            throw new InvalidOperationException("Two-page investment overview PDF did not paginate properly.");
        var investmentPdf = Path.Combine(destination, $"48-InvestmentCharts-fr-{theme}.pdf");
        ExportFiles.WriteTable(investmentPdf, true, investmentContent, ExportFormat.Pdf, new ExportOptions { Layout = layout });
        if (new FileInfo(investmentPdf).Length < 500)
            throw new InvalidOperationException("Two-page investment overview PDF is unexpectedly small.");
    }

    private static bool FindChartImage(DependencyObject element)
    {
        if (element is Image { Source: not null }) return true;
        for (var index = 0; index < System.Windows.Media.VisualTreeHelper.GetChildrenCount(element); index++)
            if (FindChartImage(System.Windows.Media.VisualTreeHelper.GetChild(element, index))) return true;
        return false;
    }

    internal static void Benchmark(string destination)
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        Directory.CreateDirectory(destination);
        L.SetLanguage(L.French);
        foreach (var count in new[] { 50_000, 100_000 })
        {
            using var folder = new DirectoryLease();
            var (doc, rows, field) = Fixture(count);
            var path = Path.Combine(folder.Path, "search.moneta");
            MonetaFile.Create(path, doc, rows).Dispose();
            foreach (var mode in new[] { ExtraFilterMode.Present, ExtraFilterMode.AtLeast })
            {
                var criteria = new LedgerSearchCriteria
                {
                    AccountId = doc.Accounts[0].Id, Descending = false,
                    Extra = new(field.Id, mode, mode == ExtraFilterMode.AtLeast ? "90" : null, Sort: true)
                };
                var times = Enumerable.Range(0, 3).Select(_ =>
                {
                    var clock = Stopwatch.StartNew();
                    var page = MonetaFile.SearchOperations(path, doc.Id, criteria, 0);
                    if (page.Total != (mode == ExtraFilterMode.Present ? count : count / 10) || page.Rows.Count != 100)
                        throw new InvalidOperationException("Unexpected search scope");
                    return clock.Elapsed.TotalMilliseconds;
                }).Order().ToArray();
                Console.WriteLine(FormattableString.Invariant($"{count} Extra {mode}: {times[1]:F1} ms"));
            }
            if (count != 100_000) continue;
            var protectedPath = Path.Combine(folder.Path, "protected.moneta");
            const string password = "Synthetic M48 fixture passphrase";
            MonetaFile.CreateProtected(protectedPath, doc, password, rows).Dispose();
            using var workspace = new DocumentWorkspace();
            workspace.OpenProtected(protectedPath, password);
            var model = workspace.Model!;
            var added = model.AddTransaction(new(Day, 1.23m, TransactionDirection.Credit, "Synthetic save test"));
            var main = new MainWindow(new BackupLibrary(), () => new BackupPolicy(), workspace, persistWindowPreferences: false);
            main.Show();
            var progress = (ProgressBar)main.FindName("DocumentActivityProgress");
            var save = Stopwatch.StartNew();
            WindowCommands.Save.Execute(null, main);
            if (!progress.IsVisible || !progress.IsIndeterminate || WindowCommands.Save.CanExecute(null, main))
                throw new InvalidOperationException("Save activity or command guard missing");
            var dispatcherRan = false;
            main.Dispatcher.BeginInvoke(() =>
            {
                dispatcherRan = progress.IsVisible;
                if (!dispatcherRan) return;
                var image = new RenderTargetBitmap((int)main.ActualWidth, (int)main.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                image.Render(main);
                var png = new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(image));
                using var output = File.Create(Path.Combine(destination, "48-ProtectedSave-fr-Light.png"));
                png.Save(output);
            }, DispatcherPriority.Background);
            Wait(() => !progress.IsVisible, TimeSpan.FromMinutes(2));
            Console.WriteLine(FormattableString.Invariant($"100000 protected WPF save: {save.Elapsed.TotalMilliseconds:F1} ms"));
            if (!dispatcherRan || workspace.HasUnsavedChanges) throw new InvalidOperationException("Save did not complete responsively");
            main.Close();
            Wait(() => !main.IsVisible, TimeSpan.FromSeconds(12));
            using var reopened = MonetaFile.OpenProtected(protectedPath, password);
            if (reopened.GetTransaction(added.Id)?.Amount != 1.23m)
                throw new InvalidOperationException("Protected save did not persist the synthetic entry");
        }
    }

    private static (FinancialDocument Document, TransactionChange[] Rows, ExtraFieldDefinition Field) Fixture(int count)
    {
        var account = new Account(Guid.NewGuid(), "Atlas", Eur, 123m);
        var target = new Account(Guid.NewGuid(), "Meridian", new CurrencyRegistry().Get("BYN"), 0m);
        var field = new ExtraFieldDefinition(Guid.NewGuid(), "Synthetic number", ExtraFieldKind.Number);
        var payee = new LedgerPayee(Guid.NewGuid(), "Atlas");
        var category = new LedgerCategory(Guid.NewGuid(), "Logistics");
        var document = FinancialDocument.New("Moneta · Synthetic") with
        {
            Accounts = [account, target], SelectedAccountId = account.Id, ExtraFieldDefinitions = [field],
            Payees = [payee], Categories = [category]
        };
        var rows = Enumerable.Range(0, count).Select(index => new TransactionChange(new Transaction(
            Guid.NewGuid(), account.Id, Day.AddDays(index % 365), "Synthetic " + index, new(payee.Name), new(category.Name), 2m, Eur,
            index % 3 == 0 ? TransactionDirection.Credit : TransactionDirection.Debit, ReconciliationStatus.Unmarked, "")
        {
            PayeeId = payee.Id, CategoryId = category.Id,
            ExtraValues = ExtraFields.Encode(new Dictionary<Guid, string> { [field.Id] = (index % 100).ToString(CultureInfo.InvariantCulture) })
        }, 0)).ToArray();
        return (document, rows, field);
    }

    private static void Wait(Func<bool> ready, TimeSpan timeout)
    {
        var clock = Stopwatch.StartNew();
        do
        {
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            if (ready()) return;
            Thread.Sleep(15);
        } while (clock.Elapsed < timeout);
        throw new TimeoutException("The WPF qualification did not reach its expected state.");
    }

    private sealed class DirectoryLease : IDisposable
    {
        public string Path { get; } = Directory.CreateTempSubdirectory("moneta-m48-").FullName;
        public void Dispose() => Directory.Delete(Path, recursive: true);
    }
}
