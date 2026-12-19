using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Moneta.App;
using Moneta.Core;
using Moneta.Core.Imports;
using Moneta.Localization;

internal static class Mission35Matrix
{
    internal static void Run(string theme, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var language in new[] { L.French, L.English })
        {
            L.SetLanguage(language);
            var active = new ActiveCurrenciesWindow(CurrencyCatalog.DefaultCodes, new HashSet<string> { "JPY" });
            Show(active, 440, 450);
            var search = Find<TextBox>(active, "Search");
            Require(ReferenceEquals(Keyboard.FocusedElement, search), "Currency search focus");
            var boxes = Find<StackPanel>(active, "CurrencyRows").Children.OfType<CheckBox>().ToArray();
            Require(boxes.Length == 154 && boxes.Count(box => box.IsChecked == true) == 3, "Initial ISO list");
            search.Text = language == L.French ? "koweit" : "kuwait";
            Pump();
            Require(boxes.Count(box => box.Visibility == Visibility.Visible) == 1, "Accented and English search");
            Click(active, "SelectAllCurrencies");
            Require(boxes.All(box => box.IsChecked == true), "Global check across filter");
            Click(active, "ClearAllCurrencies");
            Require(boxes.All(box => box.IsChecked == false), "Global uncheck across filter");
            search.Text = "JPY";
            var japan = boxes.Single(box => box.Visibility == Visibility.Visible);
            japan.IsChecked = true;
            Require(japan.Content.ToString()!.Contains(L.Format("ActiveCurrencies.InUse", "").Trim()), "Existing account indicator");
            search.Clear();
            Capture(active, "Devises", theme, language, destination);
            active.Close();

            var cache = new EmptyCache();
            var currencies = CurrencyCatalog.Choices(["EUR", "USD", "JPY"]);
            var providers = new RateSourcesWindow(currencies, new ExchangeRateSession(cache, []), (_, _) => null);
            Show(providers, 500, 530);
            var choices = Find<ComboBox>(providers, "Primary");
            Require(choices.Items.Count >= 4, "Compatible official sources");
            Find<ComboBox>(providers, "Target").SelectedIndex = 0;
            Pump();
            Require(choices.Items.Count == 0 && !Find<Button>(providers, "SavePair").IsEnabled, "Same currency is not a provider pair");
            Find<ComboBox>(providers, "Target").SelectedIndex = 1;
            Pump();
            Capture(providers, "Sources", theme, language, destination);
            providers.Close();

            using var workspace = new DocumentWorkspace();
            workspace.New("Qualification synthétique");
            workspace.Model!.SetActiveCurrencies(["EUR"]);
            var eur = workspace.Model.CurrencyChoicesForNewUse().Single();
            workspace.Model.AddAccount("Compte fictif", eur, null, 0m, null);
            var csv = Path.Combine(destination, "mission-35-synthetic.csv");
            File.WriteAllText(csv, "date;label;amount;currency\n2026-12-17;Test synthétique;12.50;EUR\n2026-12-18;Ligne invalide;??;EUR");
            var import = new BankImportWindow(workspace, BankImportFormat.Csv);
            Show(import, 770, 565);
            import.SelectSourceFile(csv);
            Find<ComboBox>(import, "DateFormat").Text = "yyyy-MM-dd";
            Click(import, "Analyze");
            Wait(() => Find<Button>(import, "Analyze").IsEnabled);
            Require(Find<ListBox>(import, "SourceAccounts").Items.Count == 1, Find<TextBlock>(import, "StatusText").Text);
            Find<ComboBox>(import, "Destination").SelectedIndex = 2;
            Click(import, "ApplyMapping");
            Click(import, "Review");
            Wait(() => Find<Button>(import, "Review").IsEnabled);
            Require(Find<DataGrid>(import, "Rows").Items.Count == 2, Find<TextBlock>(import, "StatusText").Text);
            Require(workspace.Model.PendingChanges.Count == 0, "Preview did not touch draft");
            Capture(import, "Import", theme, language, destination);
            Click(import, "Import");
            Wait(() => Find<Button>(import, "Review").IsEnabled);
            Require(workspace.Model.PendingChanges.Count == 1, Find<TextBlock>(import, "StatusText").Text);
            Require(workspace.Model.UndoDraft() && workspace.Model.PendingChanges.Count == 0, "Draft import undo");
            import.Close();
            File.Delete(csv);
            Console.WriteLine($"PASS Mission35 {theme} {language}: currencies, sources, CSV preview/draft/undo");
        }
    }

    private static void Show(Window window, double width, double height)
    {
        window.Width = width;
        window.Height = height;
        window.Show();
        window.Activate();
        window.UpdateLayout();
        Pump();
    }

    private static T Find<T>(Window window, string name) where T : FrameworkElement => (T)window.FindName(name);
    private static void Click(Window window, string name) => window.Dispatcher.Invoke(
        () => Find<Button>(window, name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)), DispatcherPriority.Input);
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static void Wait(Func<bool> done)
    {
        var clock = Stopwatch.StartNew();
        while (!done() && clock.Elapsed < TimeSpan.FromSeconds(10)) Pump();
        Require(done(), "WPF import timed out");
        Pump();
    }

    private static void Pump() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

    private static void Capture(Window window, string name, string theme, string language, string destination)
    {
        var source = (FrameworkElement)window.Content;
        source.UpdateLayout();
        var dpi = VisualTreeHelper.GetDpi(source);
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(source.ActualWidth * dpi.DpiScaleX),
            (int)Math.Ceiling(source.ActualHeight * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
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
        public OfficialRateSet? Find(RateProvider provider, DateOnly date, int maximumAgeDays = 31,
            CancellationToken cancellationToken = default) => null;
        public void Store(RateDownload download, CancellationToken cancellationToken = default) => throw new InvalidOperationException();
        public IReadOnlyList<RateHistoryEntry> ReadHistory(RateProvider provider, int offset = 0, int count = 100,
            CancellationToken cancellationToken = default) => [];
    }
}
