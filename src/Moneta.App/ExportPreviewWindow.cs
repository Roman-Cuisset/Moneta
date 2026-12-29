using System.ComponentModel;
using System.Globalization;
using System.Printing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Moneta.Infrastructure.Exports;
using Moneta.Infrastructure.Storage;

namespace Moneta.App;

internal sealed class ExportPreviewWindow : Window, ILockClosable
{
    private readonly PrintableContent _content;
    private readonly Func<Disclosure, string?>? _disclosureWarning;
    private readonly ComboBox _paper = ExportUi.Choices(new[] { (ExportPaper.A4, "A4"), (ExportPaper.Letter, "Letter") }, ExportPaper.A4);
    private readonly CheckBox _landscape = ExportUi.Check("Export.Landscape", false);
    private readonly TextBox _margin = new() { Text = "38", MaxLength = 6, MinWidth = 65 };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Margin = new(0, 5, 0, 4) };
    private readonly ProgressBar _progress = new() { IsIndeterminate = true, Visibility = Visibility.Collapsed };
    private readonly Viewbox _view = new() { Stretch = Stretch.Uniform, Margin = new(12) };
    private readonly TextBlock _number = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new(6) };
    private readonly Button _previous;
    private readonly Button _next;
    private readonly Button _pdf;
    private readonly Button _print;
    private readonly Button _refresh;
    private readonly Button? _csv;
    private readonly Button? _excel;
    private PrintedDocument? _document;
    private PrintLayout _layout = new();
    private CancellationTokenSource? _work;
    private int _page;
    private bool _forceClosing;

    internal ExportPreviewWindow(PrintableContent content, bool exportTable = false, bool landscape = false,
        Func<Disclosure, string?>? disclosureWarning = null)
    {
        _content = content;
        _disclosureWarning = disclosureWarning;
        _landscape.IsChecked = landscape;
        ExportUi.Configure(this, "Export.PrintPreview", 900, 800);
        _previous = ExportUi.Button("Export.PreviousPage", (_, _) => RenderPage(_page - 1));
        _next = ExportUi.Button("Export.NextPage", (_, _) => RenderPage(_page + 1));
        _refresh = ExportUi.Button("Export.UpdatePreview", async (_, _) => await PrepareAsync());
        _pdf = ExportUi.Button("Export.SavePdf", async (_, _) => await SaveAsync(ExportFormat.Pdf));
        _print = ExportUi.Button("Export.Print", Print_Click, primary: true);
        var close = ExportUi.Button("Common.Close", (_, _) => { if (_work is null) Close(); else _work.Cancel(); });
        var header = new WrapPanel { Margin = new(0, 0, 0, 8) };
        header.Children.Add(ExportUi.Field("Export.Paper", _paper));
        header.Children.Add(ExportUi.Field("Export.Margin", _margin));
        header.Children.Add(_landscape);
        header.Children.Add(_refresh);
        header.Children.Add(_previous);
        header.Children.Add(_number);
        header.Children.Add(_next);
        var body = new DockPanel();
        DockPanel.SetDock(header, Dock.Top);
        body.Children.Add(header);
        var surface = new Border { Child = _view, CornerRadius = new(6) };
        surface.SetResourceReference(Border.BackgroundProperty, "SubtleBrush");
        body.Children.Add(surface);
        var actions = new List<Button>();
        if (exportTable)
        {
            _csv = ExportUi.Button("Export.SaveCsv", async (_, _) => await SaveAsync(ExportFormat.Csv));
            _excel = ExportUi.Button("Export.SaveExcel", async (_, _) => await SaveAsync(ExportFormat.Excel));
            actions.AddRange([_csv, _excel]);
        }
        actions.AddRange([_pdf, _print, close]);
        Content = ExportUi.Frame(body, _status, _progress, actions.ToArray());
        _paper.SelectionChanged += (_, _) => LayoutChanged();
        _landscape.Checked += (_, _) => LayoutChanged();
        _landscape.Unchecked += (_, _) => LayoutChanged();
        _margin.TextChanged += (_, _) => LayoutChanged();
        SetActions();
        Loaded += async (_, _) => await PrepareAsync();
    }

    private void LayoutChanged()
    {
        _document = null;
        _work?.Cancel();
        _view.Child = null;
        _status.Text = L.Get("Export.UpdateLayout");
        SetActions();
    }

    private async Task PrepareAsync()
    {
        if (_work is not null) return;
        if (!double.TryParse(_margin.Text, NumberStyles.Number, L.FormatCulture, out var margin) || !double.IsFinite(margin) || margin is < 18 or > 90)
        {
            _status.Text = L.Get("Export.InvalidMargins");
            return;
        }
        _layout = new(ExportUi.Selected<ExportPaper>(_paper), _landscape.IsChecked == true, margin);
        await RunAsync(async token =>
        {
            var pagination = await Task.Run(() => DocumentExport.Paginate(_content, _layout, token), token);
            token.ThrowIfCancellationRequested();
            _document = pagination;
            RenderPage(0);
            _status.Text = pagination.Pages.Count == 1 ? "" : L.Format("Export.Pages", pagination.Pages.Count);
        });
    }

    private void RenderPage(int index)
    {
        if (_document is not { } document) return;
        _page = Math.Clamp(index, 0, document.Pages.Count - 1);
        _number.Text = $"{_page + 1} / {document.Pages.Count}";
        _view.Child = PrintedPaginator.Page(document, _page);
        SetActions();
    }

    internal bool ConfirmDisclosure(Disclosure destination, Func<Window?, string, string, DialogChoice>? confirmOverride = null) =>
        DisclosureGuard.Confirm(this, _disclosureWarning, destination, Title, confirmOverride);

    private async Task SaveAsync(ExportFormat format)
    {
        var disclosure = format switch
        {
            ExportFormat.Pdf => Disclosure.Pdf,
            ExportFormat.Csv => Disclosure.Csv,
            ExportFormat.Excel => Disclosure.Excel,
            _ => Disclosure.Report
        };
        if (!ConfirmDisclosure(disclosure)) return;
        if (ExportUi.ChooseDestination(this, format) is not { } target) return;
        var document = _document;
        await RunAsync(async token =>
        {
            await Task.Run(() =>
            {
                if (format == ExportFormat.Pdf && document is not null) ExportFiles.WritePdf(target.Path, target.Overwrite, document, token);
                else ExportFiles.WriteTable(target.Path, target.Overwrite, _content, format, new ExportOptions(), token);
            }, token);
            _status.Text = L.Get("Export.Completed");
        });
    }

    private async Task RunAsync(Func<CancellationToken, Task> action)
    {
        if (_work is not null) return;
        using var request = new CancellationTokenSource();
        _work = request;
        _progress.Visibility = Visibility.Visible;
        _status.Text = L.Get("Export.Preparing");
        SetActions();
        try { await action(request.Token); }
        catch (OperationCanceledException) { _status.Text = L.Get("Export.Cancelled"); }
        catch (Exception error) when (ExportUi.IsExportError(error)) { _status.Text = L.Diagnostic(error.Message); }
        finally { _work = null; _progress.Visibility = Visibility.Collapsed; SetActions(); }
    }

    private void SetActions()
    {
        var allowed = _work is null;
        var ready = allowed && _document is not null;
        _refresh.IsEnabled = allowed;
        _paper.IsEnabled = _margin.IsEnabled = _landscape.IsEnabled = allowed;
        _previous.IsEnabled = ready && _page > 0;
        _next.IsEnabled = ready && _page + 1 < _document!.Pages.Count;
        _pdf.IsEnabled = _print.IsEnabled = ready;
        if (_csv is not null) _csv.IsEnabled = allowed;
        if (_excel is not null) _excel.IsEnabled = allowed;
    }

    private void Print_Click(object sender, RoutedEventArgs args)
    {
        if (_document is not { } document) return;
        if (!ConfirmDisclosure(Disclosure.Printing)) return;
        try
        {
            var printer = new PrintDialog
            {
                MinPage = 1, MaxPage = (uint)document.Pages.Count,
                UserPageRangeEnabled = true, CurrentPageEnabled = true
            };
            if (printer.PrintTicket is { } ticket)
            {
                ticket.PageMediaSize = new(_layout.Paper == ExportPaper.A4 ? PageMediaSizeName.ISOA4 : PageMediaSizeName.NorthAmericaLetter);
                ticket.PageOrientation = _layout.Landscape ? PageOrientation.Landscape : PageOrientation.Portrait;
            }
            if (printer.ShowDialog() != true) return;
            var start = printer.PageRangeSelection switch
            {
                PageRangeSelection.UserPages => Math.Clamp(printer.PageRange.PageFrom - 1, 0, document.Pages.Count - 1),
                PageRangeSelection.CurrentPage => _page,
                _ => 0
            };
            var finish = printer.PageRangeSelection switch
            {
                PageRangeSelection.UserPages => Math.Clamp(printer.PageRange.PageTo - 1, start, document.Pages.Count - 1),
                PageRangeSelection.CurrentPage => _page,
                _ => document.Pages.Count - 1
            };
            var size = new Size(printer.PrintableAreaWidth, printer.PrintableAreaHeight);
            printer.PrintDocument(new PrintedPaginator(document, size, start, finish - start + 1), document.Title);
            _status.Text = L.Get("Export.SubmittedToPrinter");
        }
        catch (Exception error) when (ExportUi.IsExportError(error)) { _status.Text = L.Diagnostic(error.Message); }
    }

    public void ForceCloseForLock()
    {
        _forceClosing = true;
        try { _work?.Cancel(); } catch (ObjectDisposedException) { }
        _document = null;
        _view.Child = null;
        _status.Text = string.Empty;
        try { Close(); } catch (InvalidOperationException) { }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_forceClosing && _work is not null) { _work.Cancel(); e.Cancel = true; }
        base.OnClosing(e);
    }
}

internal sealed class PrintedPaginator(PrintedDocument document, Size area, int start, int count) : DocumentPaginator
{
    private const double Dip = 96d / 72;
    public override bool IsPageCountValid => true;
    public override int PageCount => count;
    public override Size PageSize { get; set; } = area;
    public override IDocumentPaginatorSource? Source => null;
    public override DocumentPage GetPage(int pageNumber)
    {
        if (pageNumber < 0 || pageNumber >= count) return DocumentPage.Missing;
        var canvas = Page(document, start + pageNumber);
        var view = new Viewbox { Child = canvas, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly };
        var rect = new Rect(PageSize);
        view.Measure(PageSize);
        view.Arrange(rect);
        return new DocumentPage(view, PageSize, rect, rect);
    }

    internal static Canvas Page(PrintedDocument document, int index)
    {
        var canvas = new Canvas { Width = document.Width * Dip, Height = document.Height * Dip, Background = Brushes.White };
        if (document.Pages[index].Chart is { } chart)
        {
            using var stream = new System.IO.MemoryStream(chart.Png, writable: false);
            var image = new Image
            {
                Source = System.Windows.Media.Imaging.BitmapFrame.Create(stream,
                    System.Windows.Media.Imaging.BitmapCreateOptions.None, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad),
                Width = chart.Width * Dip,
                Height = chart.Height * Dip
            };
            Canvas.SetLeft(image, chart.X * Dip);
            Canvas.SetTop(image, chart.Y * Dip);
            canvas.Children.Add(image);
        }
        foreach (var rule in document.Pages[index].Rules)
        {
            var line = new System.Windows.Shapes.Line { X1 = rule.X * Dip, X2 = (rule.X + rule.Width) * Dip,
                Y1 = rule.Y * Dip, Y2 = rule.Y * Dip, Stroke = Brushes.LightGray, StrokeThickness = .5 };
            canvas.Children.Add(line);
        }
        foreach (var item in document.Pages[index].Text)
        {
            var family = item.FontFamily ?? document.FontFamily;
            var fallback = family switch
            {
                DocumentExport.MicrosoftYaHei => "Microsoft YaHei UI, Segoe UI",
                DocumentExport.YuGothic => "Yu Gothic UI, Segoe UI",
                _ => "Segoe UI, Microsoft YaHei UI, Yu Gothic UI"
            };
            var label = new TextBlock { Text = item.Text, FontFamily = new(fallback), FontSize = item.Size * Dip, Foreground = Brushes.Black,
                FontWeight = item.Bold ? FontWeights.Bold : FontWeights.Normal };
            Canvas.SetLeft(label, item.X * Dip);
            Canvas.SetTop(label, item.Y * Dip);
            canvas.Children.Add(label);
        }
        return canvas;
    }
}
