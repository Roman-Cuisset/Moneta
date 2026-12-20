using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Windows.Xps.Packaging;
using Moneta.App;
using Moneta.Core;
using Moneta.Infrastructure.Exports;
using Moneta.Infrastructure.Storage;
using Moneta.Localization;
using Moneta.Updates;

internal static class Mission36Matrix
{
    internal static void Run(string theme, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var language in new[] { L.French, L.English })
        {
            L.SetLanguage(language);
            var folder = Directory.CreateTempSubdirectory("Moneta36-");
            try
            {
                var path = Path.Combine(folder.FullName, "qualification.moneta");
                BuildFixture(path);
                using var workspace = new DocumentWorkspace();
                var main = new MainWindow(new BackupLibrary(), () => new BackupPolicy { DirectoryPath = folder.FullName },
                    workspace, persistWindowPreferences: false);
                Show(main);
                var selector = Find<FrameworkElement>(main, "ToolbarDocumentSelector");
                Require(selector.Visibility == Visibility.Collapsed && Find<FrameworkElement>(main, "StartPanel").IsVisible, "empty toolbar state");
                Capture(main, "Barre-sans-dossier");
                main.Dispatcher.Invoke(() => workspace.Open(path), DispatcherPriority.Input);
                var model = workspace.Model!;
                Pump();
                Require(selector.IsVisible && Find<ComboBox>(main, "AccountsSelector").IsVisible, "account selector did not return");
                Capture(main, "Barre-dossier-ouvert");
                Console.WriteLine($"Mission36 {theme} {language}: open register");

                var saved = workspace.SavedSnapshot!;
                var account = saved.Accounts.Single();
                main.Dispatcher.Invoke(workspace.Close, DispatcherPriority.Input);
                Pump();
                Require(selector.Visibility == Visibility.Collapsed && Find<FrameworkElement>(main, "StartPanel").IsVisible, "close document transition");
                main.Close();
                WaitFor(() => !main.IsVisible, "main window close");
                var settings = new ExportWindow(path, saved, ExportFormat.Csv, account.Id, null, null);
                Show(settings);
                Require(Descendants<ComboBox>(settings).Any(box => box.SelectedValue is ExportFormat.Csv), "export format selector");
                Capture(settings, "Export");
                settings.Close();

                var coordinates = new BankCoordinatesWindow(model, account);
                Show(coordinates);
                Require(Descendants<TextBox>(coordinates).Any(box => box.Text == "0000123"), "RIB lost leading zeroes");
                Capture(coordinates, "Coordonnees");
                coordinates.Close();

                var ledger = MonetaFile.ReadExport(path, saved, new(new LedgerSearchCriteria(), Statement: true));
                var content = PrintableContent.Ledger(ledger, L.Culture);
                var preview = new ExportPreviewWindow(content);
                Show(preview);
                WaitFor(() => Descendants<Canvas>(preview).Any(canvas => canvas.Children.OfType<TextBlock>()
                    .Any(text => text.Text.Contains("Платёж ₽", StringComparison.Ordinal))) &&
                    Descendants<Button>(preview).Any(button => Equals(button.Content, L.Get("Export.Print")) && button.IsEnabled), "print preview");
                Capture(preview, "Apercu-impression");
                Console.WriteLine($"Mission36 {theme} {language}: export and preview");
                if (theme == "Light" && language == L.French)
                {
                    var printed = DocumentExport.Paginate(content, new(ExportPaper.Letter, Landscape: true));
                    var xpsPath = Path.Combine(destination, "Releve-synthetique.xps");
                    if (File.Exists(xpsPath)) File.Delete(xpsPath);
                    using (var xps = new XpsDocument(xpsPath, FileAccess.ReadWrite))
                        XpsDocument.CreateXpsDocumentWriter(xps).Write(new PrintedPaginator(printed, new Size(1000, 736), 0, 1));
                    using var reopened = new XpsDocument(xpsPath, FileAccess.Read);
                    var paginator = reopened.GetFixedDocumentSequence().DocumentPaginator;
                    paginator.ComputePageCount();
                    Require(paginator.PageCount == 1, "XPS selected page range");
                    var pdf = Path.Combine(destination, "Releve-synthetique.pdf");
                    ExportFiles.WritePdf(pdf, File.Exists(pdf), printed);
                }
                preview.Close();

                using var client = new UpdateClient(UpdateChannel.Current);
                var notes = new UpdateWindow(client, new UpdateOffer(new UpdateManifest(1, "8.0.0", "win-x64", "fixture.msi",
                    1, "qualification", "# Notes de qualification\n\n**Gras** et *italique*\n\n- Première ligne\n- Deuxième ligne\n\n1. Numéroté\n\n" +
                    "[Moneta](https://example.com) [Local](file:///C:/Windows/notepad.exe) ![Image](https://example.com/image.png)"), []),
                    new Version(7, 0, 0));
                var viewer = Find<FlowDocumentScrollViewer>(notes, "Notes");
                var paragraphs = viewer.Document.Blocks.OfType<Paragraph>().ToArray();
                Require(paragraphs.SelectMany(line => line.Inlines.OfType<Hyperlink>()).Single().NavigateUri.Scheme == "https",
                    "only web links may be clickable");
                Require(paragraphs.SelectMany(line => line.Inlines.OfType<Bold>()).Any() &&
                    paragraphs.SelectMany(line => line.Inlines.OfType<Italic>()).Any() && viewer.Document.Blocks.OfType<System.Windows.Documents.List>().Count() == 2,
                    "Markdown formatting");
                Show(notes);
                Capture(notes, "Notes-Markdown");
                var progress = Find<ProgressBar>(notes, "DownloadProgress");
                progress.Visibility = Visibility.Visible;
                foreach (var ratio in new[] { 0d, 1d, 50d, 100d })
                {
                    progress.Value = ratio;
                    Pump();
                    var indicator = (FrameworkElement)progress.Template.FindName("PART_Indicator", progress);
                    Require(Math.Abs(indicator.ActualWidth - progress.ActualWidth * ratio / 100) < 1, "progress width at " + ratio);
                }
                progress.Value = 50;
                Pump();
                Capture(notes, "Progression");
                progress.IsIndeterminate = true;
                Pump();
                Require(((FrameworkElement)progress.Template.FindName("Pulse", progress)).IsVisible, "indeterminate progress");
                notes.Close();

                var calculator = new CalculatorWindow("12");
                Show(calculator);
                var backspace = Descendants<Button>(calculator).Single(button => Equals(button.Tag, "B"));
                var icon = (System.Windows.Shapes.Path)backspace.Content;
                var diagonals = icon.Data.GetFlattenedPathGeometry().Figures.Skip(1).ToArray();
                Require(diagonals.Length == 2 && diagonals.All(figure =>
                {
                    var end = figure.Segments[0] switch
                    {
                        LineSegment line => line.Point,
                        PolyLineSegment line => line.Points[^1],
                        _ => throw new InvalidOperationException("unexpected Backspace cross geometry")
                    };
                    return Math.Abs((figure.StartPoint.X + end.X) / 2 - 11) < .001 &&
                        Math.Abs((figure.StartPoint.Y + end.Y) / 2 - 6.5) < .001;
                }), "backspace cross is centered");
                Capture(calculator, "Calculatrice");
                calculator.Close();
                Console.WriteLine($"PASS Mission36 {theme} {language}: export, print preview, RIB, Markdown, progress, Backspace, toolbar");
            }
            finally
            {
                foreach (var file in folder.EnumerateFiles()) file.Delete();
                folder.Delete();
            }

            void Capture(Window window, string label)
            {
                window.UpdateLayout();
                var dpi = VisualTreeHelper.GetDpi(window);
                var bitmap = new RenderTargetBitmap((int)Math.Ceiling(window.ActualWidth * dpi.DpiScaleX),
                    (int)Math.Ceiling(window.ActualHeight * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
                bitmap.Render(window);
                var png = new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(bitmap));
                using var output = File.Create(Path.Combine(destination, $"{label}-{language}-{theme}.png"));
                png.Save(output);
            }
        }
    }

    private static void BuildFixture(string path)
    {
        using var workspace = new DocumentWorkspace();
        workspace.New("Qualification synthétique");
        var model = workspace.Model!;
        var currency = model.CurrencyChoicesForNewUse().First(item => item.Code == "EUR");
        model.AddAccount("Compte fictif", currency, null, 0m, null);
        model.EditBankCoordinates(model.SelectedAccountId!.Value, "Titulaire fictif", "Banque fictive",
            new(Iban: "FR1420041010050500013M02606", Bic: "PSSTFRPPMON", NationalAccount: "0000123",
                BankCode: "00101", BranchCode: "00002", RibKey: "06", BankAddress: "1 rue de l’Exemple\nПариж"));
        model.AddTransaction(new(new DateOnly(2026, 12, 12), 12.34m, TransactionDirection.Debit,
            "Épicerie • Платёж ₽", "Magasin fictif", "Catégorie fictive", "", "Carte", "Commentaire"));
        workspace.Save(path);
    }

    private static T Find<T>(Window window, string name) where T : FrameworkElement => (T)window.FindName(name);
    private static void Show(Window window) { window.Show(); window.Activate(); window.UpdateLayout(); Pump(); }
    private static void Pump()
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(DispatcherPriority.Send) { Interval = TimeSpan.FromMilliseconds(20) };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }
    private static void WaitFor(Func<bool> done, string action)
    {
        var clock = Stopwatch.StartNew();
        while (!done() && clock.Elapsed < TimeSpan.FromSeconds(15)) Pump();
        Require(done(), action);
    }
    private static void Require(bool good, string action)
    {
        if (!good) throw new InvalidOperationException(action);
    }
    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T match) yield return match;
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
            foreach (var item in Descendants<T>(VisualTreeHelper.GetChild(root, index))) yield return item;
    }
}
