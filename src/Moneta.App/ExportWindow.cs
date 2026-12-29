using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using Microsoft.Win32;
using Moneta.Core;
using Moneta.Infrastructure.Exports;
using Moneta.Infrastructure.Storage;

namespace Moneta.App;

internal sealed class ExportWindow : Window, ILockClosable
{
    private enum Scope { Ledger, Filtered, Page, Selected, Statement }

    private readonly string _path;
    private readonly FinancialDocument _saved;
    private readonly Func<ExportScope, CancellationToken, ExportLedger>? _readExport;
    private readonly Func<Disclosure, string?>? _disclosureWarning;
    private readonly LedgerSearchCriteria? _filter;
    private readonly IReadOnlySet<Guid>? _page;
    private readonly IReadOnlySet<Guid>? _selected;
    private readonly ComboBox _format;
    private readonly ComboBox _scope;
    private readonly CheckListPicker _accounts;
    private readonly CheckListPicker _categories;
    private readonly CheckBox _archived;
    private readonly TextBox _from;
    private readonly TextBox _through;
    private readonly ComboBox _encoding;
    private readonly ComboBox _separator;
    private readonly ComboBox _decimal;
    private readonly ComboBox _dateFormat;
    private readonly CheckBox _headers;
    private readonly CheckBox _allocations;
    private readonly CheckListPicker _columns;
    private readonly StackPanel _csv;
    private readonly StackPanel _conventions;
    private readonly StackPanel _tabular;
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Margin = new(0, 7, 0, 5) };
    private readonly ProgressBar _progress = new() { Visibility = Visibility.Collapsed, Margin = new(0, 0, 0, 8) };
    private readonly Button _prepare;
    private readonly Button _cancel;
    private readonly ScrollViewer _form;
    private CancellationTokenSource? _work;
    private bool _forceClosing;

    internal ExportWindow(string path, FinancialDocument saved, ExportFormat format, Guid? account,
        IReadOnlySet<Guid>? page, IReadOnlySet<Guid>? selected, LedgerSearchCriteria? filter = null, bool dirty = false,
        bool statement = false,
        Func<ExportScope, CancellationToken, ExportLedger>? readExport = null,
        Func<Disclosure, string?>? disclosureWarning = null)
    {
        _path = path;
        _saved = saved;
        _readExport = readExport;
        _disclosureWarning = disclosureWarning;
        _page = page;
        _selected = selected;
        _filter = filter;
        ExportUi.Configure(this, "Export.Title", 660, 760);
        _format = ExportUi.Choices(Enum.GetValues<ExportFormat>().Select(item => (item, ExportUi.FormatName(item))), format);
        var scopes = new List<(Scope, string)> { (Scope.Ledger, L.Get("Export.LedgerScope")) };
        if (filter is not null) scopes.Add((Scope.Filtered, L.Get("Export.FilteredScope")));
        if (page is { Count: > 0 }) scopes.Add((Scope.Page, L.Get("Export.PageScope")));
        if (selected is { Count: > 0 }) scopes.Add((Scope.Selected, L.Get("Export.SelectedScope")));
        scopes.Add((Scope.Statement, L.Get("Export.Statement")));
        _scope = ExportUi.Choices(scopes, format == ExportFormat.Ofx || statement ? Scope.Statement : filter is not null ? Scope.Filtered : Scope.Ledger);

        _accounts = ExportUi.Picker("Export.AllAccounts");
        _categories = ExportUi.Picker("Export.AllCategories");
        var rootNames = saved.Categories.Where(item => item.ParentId is null).ToDictionary(item => item.Id, item => item.Name);
        _categories.SetItems(saved.Categories.Select(item => new CheckListChoice(item.Id,
            item.ParentId is { } parent ? rootNames[parent] + " › " + item.Name : item.Name, item.ParentId is not null)), true, null);
        _archived = ExportUi.Check("Export.IncludeArchived", filter?.IncludeArchived == true ||
            saved.Accounts.Any(item => item.Id == account && item.IsArchived));
        RefreshAccounts();
        if (filter?.AccountIds is { } accounts) _accounts.SetSelection(false, accounts);
        else if (account.HasValue) _accounts.SetSelection(false, [account.Value]);
        _archived.Checked += (_, _) => RefreshAccounts();
        _archived.Unchecked += (_, _) => RefreshAccounts();
        _from = ExportUi.DateInput(filter?.From);
        _through = ExportUi.DateInput(filter?.Through);
        _headers = ExportUi.Check("Export.Headers", true);
        _allocations = ExportUi.Check("Export.IncludeAllocations", true);
        _encoding = ExportUi.Choices(new[] { (CsvEncoding.Utf8Bom, "UTF-8 BOM"), (CsvEncoding.Utf8, "UTF-8"),
            (CsvEncoding.Windows1252, "Windows-1252"), (CsvEncoding.Windows1251, "Windows-1251") }, CsvEncoding.Utf8Bom);
        _separator = ExportUi.Choices(new[] { (';', ";"), (',', ","), ('\t', L.Get("Export.Tab")) }, ';');
        _decimal = ExportUi.Choices(new[] { ('.', "."), (',', ",") }, '.');
        _dateFormat = ExportUi.Choices(new[] { (ExportDateStyle.Iso, "yyyy-MM-dd"), (ExportDateStyle.DayFirst, "dd/MM/yyyy"),
            (ExportDateStyle.MonthFirst, "MM/dd/yyyy") }, ExportDateStyle.Iso);
        _columns = ExportUi.Picker("Export.AllColumns");
        _columns.SetItems(Enum.GetValues<ExportColumn>().Select(column =>
            new CheckListChoice(ColumnId(column), L.Get($"Export.Column.{column}"))), false, new ExportOptions().Columns.Select(ColumnId));
        var preset = ExportUi.Button("Export.DebitCredit", (_, _) =>
            _columns.SetSelection(false, new ExportOptions().Columns.Where(column => column != ExportColumn.Amount)
                .Concat([ExportColumn.Debit, ExportColumn.Credit]).Select(ColumnId)));

        var panel = new StackPanel();
        if (dirty) panel.Children.Add(ExportUi.Note("Export.SavedOnly"));
        Add(panel, "Export.Format", _format);
        Add(panel, "Export.Scope", _scope);
        Add(panel, "Export.Accounts", _accounts);
        panel.Children.Add(_archived);
        Add(panel, "Export.Categories", _categories);
        var dates = new UniformGrid { Columns = 2 };
        dates.Children.Add(ExportUi.Field("Export.From", _from));
        dates.Children.Add(ExportUi.Field("Export.Through", _through));
        panel.Children.Add(dates);
        panel.Children.Add(ExportUi.Note("Export.DateHint"));
        _csv = new StackPanel();
        Add(_csv, "Export.Encoding", _encoding);
        Add(_csv, "Export.Separator", _separator);
        _csv.Children.Add(_headers);
        panel.Children.Add(_csv);
        _conventions = new StackPanel();
        Add(_conventions, "Export.Decimals", _decimal);
        Add(_conventions, "Export.DateStyle", _dateFormat);
        panel.Children.Add(_conventions);
        _tabular = new StackPanel();
        Add(_tabular, "Export.Columns", _columns);
        _tabular.Children.Add(preset);
        _tabular.Children.Add(_allocations);
        panel.Children.Add(_tabular);
        _format.SelectionChanged += (_, _) => RefreshFormat();
        _scope.SelectionChanged += (_, _) => RefreshFormat();
        _prepare = ExportUi.Button("Export.Review", Prepare_Click, primary: true);
        _cancel = ExportUi.Button("Common.Cancel", (_, _) => { if (_work is null) Close(); else _work.Cancel(); });
        _form = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Content = ExportUi.Frame(_form, _status, _progress, _prepare, _cancel);
        RefreshFormat();
    }

    private static Guid ColumnId(ExportColumn column) => new((int)column + 1, 0, 0, new byte[8]);
    private static void Add(Panel panel, string label, Control field) => panel.Children.Add(ExportUi.Field(label, field));

    private void RefreshAccounts() => _accounts.UpdateChoices(_saved.Accounts.Where(item => _archived.IsChecked == true || !item.IsArchived)
        .Select(item => new CheckListChoice(item.Id, item.Name + " · " + item.Currency.Code +
            (item.IsArchived ? L.Get("LedgerRow.Archived") : ""))));

    private void RefreshFormat()
    {
        var format = ExportUi.Selected<ExportFormat>(_format);
        if (format == ExportFormat.Ofx && ExportUi.Selected<Scope>(_scope) != Scope.Statement) _scope.SelectedValue = Scope.Statement;
        var statement = ExportUi.Selected<Scope>(_scope) == Scope.Statement;
        _scope.IsEnabled = format != ExportFormat.Ofx;
        _categories.IsEnabled = !statement;
        _csv.Visibility = format == ExportFormat.Csv ? Visibility.Visible : Visibility.Collapsed;
        _conventions.Visibility = format is ExportFormat.Csv or ExportFormat.Qif ? Visibility.Visible : Visibility.Collapsed;
        _tabular.Visibility = format is ExportFormat.Csv or ExportFormat.Excel ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void Prepare_Click(object sender, RoutedEventArgs args)
    {
        if (_work is not null) return;
        using var request = new CancellationTokenSource();
        _work = request;
        _form.IsEnabled = _prepare.IsEnabled = false;
        _progress.Visibility = Visibility.Visible;
        _progress.IsIndeterminate = true;
        _status.Text = L.Get("Export.Reading");
        try
        {
            var format = ExportUi.Selected<ExportFormat>(_format);
            var mode = ExportUi.Selected<Scope>(_scope);
            var culture = L.Culture;
            var basis = mode == Scope.Filtered ? _filter! : new LedgerSearchCriteria();
            var accounts = _accounts.Selection ?? _accounts.ItemIds;
            if (basis.AccountIds is { } restricted) accounts = accounts.Intersect(restricted).ToArray();
            else if (basis.AccountId is { } one) accounts = accounts.Where(id => id == one).ToArray();
            var criteria = basis with
            {
                AccountIds = accounts, IncludeArchived = _archived.IsChecked == true,
                From = ExportUi.ReadDate(_from), Through = ExportUi.ReadDate(_through)
            };
            var operations = mode == Scope.Page ? _page : mode == Scope.Selected ? _selected : null;
            var scope = new ExportScope(criteria, operations,
                mode == Scope.Statement ? null : _categories.Selection?.ToHashSet(), mode == Scope.Statement);
            var options = new ExportOptions
            {
                Encoding = ExportUi.Selected<CsvEncoding>(_encoding), Separator = ExportUi.Selected<char>(_separator),
                DecimalSeparator = ExportUi.Selected<char>(_decimal), DateStyle = ExportUi.Selected<ExportDateStyle>(_dateFormat),
                Headers = _headers.IsChecked == true, IncludeAllocations = _allocations.IsChecked == true,
                Columns = Enum.GetValues<ExportColumn>().Where(column => _columns.Selection?.Contains(ColumnId(column)) ?? true).ToArray()
            };
            var token = request.Token;
            var ledger = await Task.Run(() => _readExport is not null
                ? _readExport(scope, token)
                : MonetaFile.ReadExport(_path, _saved, scope, token), token);
            var notices = await Task.Run(() => ExportFiles.Warnings(ledger, format, options, culture), token);
            var disclosureKind = format switch
            {
                ExportFormat.Csv => Disclosure.Csv,
                ExportFormat.Excel => Disclosure.Excel,
                ExportFormat.Qif => Disclosure.Qif,
                ExportFormat.Ofx => Disclosure.Ofx,
                ExportFormat.Pdf => Disclosure.Pdf,
                _ => Disclosure.Csv
            };
            var disclosure = _disclosureWarning?.Invoke(format == ExportFormat.Pdf ? Disclosure.Preview : disclosureKind);
            if (!string.IsNullOrWhiteSpace(disclosure)) notices = [disclosure, .. notices];
            token.ThrowIfCancellationRequested();
            _progress.IsIndeterminate = false;
            _progress.Value = 0;
            var summary = L.Format("Export.Summary", ledger.Operations.Count, ledger.Accounts.Count, ((ExportUi.Choice<Scope>)_scope.SelectedItem).Name);
            _status.Text = summary;
            if (format == ExportFormat.Pdf)
            {
                if (!string.IsNullOrWhiteSpace(disclosure) &&
                    MonetaDialog.Show(this, summary + "\n\n" + string.Join("\n", notices), Title,
                        DialogButtons.ConfirmCancel, DialogKind.Warning) != DialogChoice.Confirm)
                    return;
                var printable = await Task.Run(() => PrintableContent.Ledger(ledger, culture, L.FormatCulture), token);
                token.ThrowIfCancellationRequested();
                new ExportPreviewWindow(printable, disclosureWarning: _disclosureWarning) { Owner = this }.ShowDialog();
                return;
            }
            if (MonetaDialog.Show(this, summary + "\n\n" + string.Join("\n", notices), Title,
                    DialogButtons.ConfirmCancel, DialogKind.Confirmation) != DialogChoice.Confirm) return;
            if (ExportUi.ChooseDestination(this, format) is not { } target) return;
            var progress = new Progress<ExportProgress>(value =>
            {
                _progress.Value = value.Total == 0 ? 100 : 100d * value.Completed / value.Total;
            });
            await Task.Run(() => ExportFiles.WriteLedger(target.Path, target.Overwrite, ledger, format, options, culture, progress, token), token);
            _status.Text = L.Get("Export.Completed");
        }
        catch (OperationCanceledException) { _status.Text = L.Get("Export.Cancelled"); }
        catch (Exception error) when (ExportUi.IsExportError(error)) { _status.Text = L.Diagnostic(error.Message); }
        finally
        {
            _work = null;
            _form.IsEnabled = _prepare.IsEnabled = true;
            _progress.Visibility = Visibility.Collapsed;
            RefreshFormat();
        }
    }

    public void ForceCloseForLock()
    {
        _forceClosing = true;
        try { _work?.Cancel(); } catch (ObjectDisposedException) { }
        _status.Text = string.Empty;
        try { Close(); } catch (InvalidOperationException) { }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_forceClosing && _work is not null) { _work.Cancel(); e.Cancel = true; }
        base.OnClosing(e);
    }
}

internal static class ExportUi
{
    internal sealed record Choice<T>(T Value, string Name);
    internal sealed record Destination(string Path, bool Overwrite);
    internal static ComboBox Choices<T>(IEnumerable<(T Value, string Name)> choices, T selected) => new()
    {
        ItemsSource = choices.Select(item => new Choice<T>(item.Value, item.Name)).ToArray(), DisplayMemberPath = "Name",
        SelectedValuePath = "Value", SelectedValue = selected, MinWidth = 100
    };
    internal static T Selected<T>(ComboBox box) => (T)box.SelectedValue;
    internal static string FormatName(ExportFormat format) => format == ExportFormat.Excel ? "Excel (.xlsx)" : format.ToString().ToUpperInvariant();
    internal static string FormatLabel(ExportFormat format) => $"{FormatName(format)} (*{ExportFiles.Extension(format)})";
    internal static bool IsExportError(Exception error) => error is IOException or UnauthorizedAccessException or ArgumentException or
        InvalidOperationException or DocumentException or OverflowException or System.Printing.PrintSystemException;

    internal static void Configure(Window window, string title, double width, double height)
    {
        window.Title = L.Get(title);
        window.Width = width;
        window.Height = height;
        window.MinWidth = Math.Min(width, 470);
        window.MinHeight = 430;
        window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        window.ShowInTaskbar = false;
        window.Language = XmlLanguage.GetLanguage(L.Culture.Name);
        window.SetResourceReference(FrameworkElement.StyleProperty, "MonetaDialogWindow");
    }

    internal static StackPanel Field(string key, FrameworkElement child)
    {
        var name = L.Get(key);
        AutomationProperties.SetName(child, name);
        return new StackPanel { Margin = new(0, 0, 8, 4), Children = { new Label { Content = name, Target = child }, child } };
    }

    internal static CheckBox Check(string key, bool value) => new() { Content = L.Get(key), IsChecked = value, Margin = new(0, 6, 6, 6) };
    internal static TextBlock Note(string key) => new() { Text = L.Get(key), TextWrapping = TextWrapping.Wrap, Margin = new(0, 5, 0, 5) };
    internal static Button Button(string key, RoutedEventHandler handler, bool primary = false)
    {
        var button = new Button { Content = L.Get(key), Margin = new(4), MinWidth = 85 };
        if (primary) button.SetResourceReference(FrameworkElement.StyleProperty, "PrimaryButton");
        button.Click += handler;
        return button;
    }
    internal static CheckListPicker Picker(string all) => new()
    {
        AllSummary = L.Get(all), NoneSummary = L.Get("Export.None"), ManySummaryFormat = L.Get("Export.SelectedCount")
    };
    internal static TextBox DateInput(DateOnly? date) => new() { Text = date?.ToString(L.DatePattern, L.FormatCulture) ?? "", MaxLength = 10 };
    internal static DateOnly? ReadDate(TextBox field) => string.IsNullOrWhiteSpace(field.Text) ? null :
        ScheduleEditorWindow.ReadDate(field.Text);

    internal static DockPanel Frame(UIElement body, TextBlock status, ProgressBar? progress, params Button[] buttons)
    {
        var frame = new DockPanel { Margin = new(18) };
        var footer = new StackPanel();
        DockPanel.SetDock(footer, Dock.Bottom);
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        footer.Children.Add(status);
        if (progress is not null) footer.Children.Add(progress);
        var actions = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
        foreach (var button in buttons) actions.Children.Add(button);
        footer.Children.Add(actions);
        frame.Children.Add(footer);
        frame.Children.Add(body);
        return frame;
    }

    internal static Destination? ChooseDestination(Window owner, ExportFormat format)
    {
        var extension = ExportFiles.Extension(format);
        var dialog = new SaveFileDialog { Filter = $"{FormatLabel(format)}|*{extension}", DefaultExt = extension,
            FileName = "Moneta" + extension, OverwritePrompt = false, AddExtension = true };
        if (dialog.ShowDialog(owner) != true) return null;
        var overwrite = File.Exists(dialog.FileName);
        if (overwrite && MonetaDialog.Show(owner, L.Get("Export.Overwrite"), owner.Title,
                DialogButtons.ConfirmCancel, DialogKind.Confirmation) != DialogChoice.Confirm) return null;
        return new(dialog.FileName, overwrite);
    }
}
