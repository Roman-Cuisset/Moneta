using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Moneta.Core;
using Moneta.Core.Imports;
using Moneta.Core.Presentation;
using Moneta.Infrastructure.Imports;

namespace Moneta.App;

public partial class BankImportWindow : Window, ILockClosable
{
    private readonly DocumentWorkspace _workspace;
    private readonly Dictionary<string, BankImportDestination?> _mappings = new(StringComparer.Ordinal);
    private readonly List<ImportReferenceRule> _references = [];
    private readonly Column[] _columns;
    private BankImportStatement? _statement;
    private BankImportOptions? _parsedOptions;
    private BankImportPreview? _preview;
    private PreviewRow[] _reviewRows = [];
    private string? _path;
    private CancellationTokenSource? _work;
    private bool _ready;
    private bool _forceClosing;

    private sealed record Choice<T>(T Value, string Label);
    private sealed record DestinationChoice(Account? Account, bool Create, string Label);
    private sealed record Column(string Label) { public string Value { get; set; } = ""; }

    public BankImportWindow(DocumentWorkspace workspace, BankImportFormat format)
    {
        _workspace = workspace;
        InitializeComponent();
        Format.ItemsSource = Enum.GetValues<BankImportFormat>()
            .Select(value => new Choice<BankImportFormat>(value, value.ToString().ToUpperInvariant())).ToArray();
        Format.DisplayMemberPath = "Label";
        Format.SelectedValuePath = "Value";
        EncodingChoice.ItemsSource = new Choice<ImportEncoding>[]
        {
            new(ImportEncoding.Automatic, Text("Auto")), new(ImportEncoding.Utf8, "UTF-8"),
            new(ImportEncoding.Windows1252, "Windows-1252"), new(ImportEncoding.Windows1251, "Windows-1251")
        };
        Separator.ItemsSource = new Choice<string>[]
        {
            new("", Text("Auto")), new(",", Text("Comma")), new(";", Text("Semicolon")), new("\t", Text("Tab"))
        };
        DateFormat.ItemsSource = new[] { "dd/MM/yyyy", "d/M/yyyy", "MM/dd/yyyy", "M/d/yyyy", "M/d/yy", "d/M/yy", "dd.MM.yyyy", "yyyy-MM-dd", "yyyyMMdd" };
        DecimalSeparator.ItemsSource = new[] { ".", "," };
        _columns = new[] { "DateLabel", "LabelLabel", "AmountLabel", "Debit", "Credit", "CurrencyLabel", "Payee",
            "Category", "Subcategory", "Payment", "BankReference", "Comment", "Accounts" }.Select(key => new Column(Text(key))).ToArray();
        Columns.ItemsSource = _columns;
        NativeCurrency.ItemsSource = workspace.Model!.CurrencyChoicesForNewUse();
        ReferenceKind.ItemsSource = Enum.GetValues<ImportReferenceKind>().Select(kind => new Choice<ImportReferenceKind>(kind, Text(kind.ToString()))).ToArray();
        SupplyProfiles(null);
        _ready = true;
        var defaultDateFormat = L.DatePattern is "dd/MM/yyyy" or "MM/dd/yyyy" or "dd.MM.yyyy" or "yyyy-MM-dd" ? L.DatePattern : "dd/MM/yyyy";
        SetOptions(new(format, DateFormat: defaultDateFormat));
        ReferenceKind.SelectedIndex = 0;
        Loaded += (_, _) => Browse.Focus();
        Closing += (_, args) =>
        {
            if (_forceClosing || _work is null) return;
            _work.Cancel();
            args.Cancel = true;
        };
    }

    public void ForceCloseForLock()
    {
        _forceClosing = true;
        try { _work?.Cancel(); } catch (ObjectDisposedException) { }
        ClearStatement();
        _references.Clear();
        ShowReferences();
        SourcePath.Text = string.Empty;
        StatusText.Text = string.Empty;
        PreviewDetail.Text = string.Empty;
        Summary.Text = string.Empty;
        try { Close(); } catch (InvalidOperationException) { }
    }

    private static string Text(string key) => L.Get("BankImport." + key);

    private BankImportOptions ReadOptions()
    {
        int Read(int index)
        {
            if (string.IsNullOrWhiteSpace(_columns[index].Value)) return 0;
            return int.TryParse(_columns[index].Value, out var value) ? value : throw new ArgumentException(Text("OptionsInvalid"));
        }
        var format = (BankImportFormat)Format.SelectedValue;
        var columns = format == BankImportFormat.Csv
            ? new CsvColumns(Read(0), Read(1), Read(2), Read(3), Read(4), Read(5), Read(6), Read(7), Read(8), Read(9), Read(10), Read(11), Read(12)) : null;
        var options = new BankImportOptions(format, (ImportEncoding)EncodingChoice.SelectedValue,
            (string)Separator.SelectedValue, HasHeader.IsChecked == true, DateFormat.Text.Trim(),
            (string)DecimalSeparator.SelectedItem, columns);
        options.Validate();
        return options;
    }

    private void SetOptions(BankImportOptions options)
    {
        Format.SelectedValue = options.Format;
        EncodingChoice.SelectedValue = options.Encoding;
        Separator.SelectedValue = options.Separator;
        HasHeader.IsChecked = options.Header;
        DateFormat.Text = options.DateFormat;
        DecimalSeparator.SelectedItem = options.DecimalSeparator;
        var mapping = options.Mapping;
        var values = new[] { mapping.Date, mapping.Label, mapping.Amount, mapping.Debit, mapping.Credit, mapping.Currency,
            mapping.Payee, mapping.Category, mapping.Subcategory, mapping.Payment, mapping.BankReference, mapping.Comment, mapping.Account };
        for (var index = 0; index < _columns.Length; index++) _columns[index].Value = values[index].ToString();
        Columns.Items.Refresh();
    }

    private void Format_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready) return;
        var format = (BankImportFormat)Format.SelectedValue;
        ColumnSettings.Visibility = HasHeader.Visibility = format == BankImportFormat.Csv ? Visibility.Visible : Visibility.Collapsed;
        Separator.IsEnabled = format == BankImportFormat.Csv;
        DateFormat.IsEnabled = DecimalSeparator.IsEnabled = format != BankImportFormat.Ofx;
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = Text("Browse"),
            Filter = Text("Filter") + "|*.csv;*.tsv;*.txt;*.qif;*.ofx;*.qfx|CSV (*.csv;*.tsv)|*.csv;*.tsv|QIF (*.qif)|*.qif|OFX/QFX (*.ofx;*.qfx)|*.ofx;*.qfx",
            CheckFileExists = true
        };
        if (dialog.ShowDialog(this) != true) return;
        SelectSourceFile(dialog.FileName);
    }

    internal void SelectSourceFile(string path)
    {
        _path = path;
        SourcePath.Text = Path.GetFileName(path);
        Format.SelectedValue = Path.GetExtension(_path).ToUpperInvariant() switch
        {
            ".QIF" => BankImportFormat.Qif,
            ".OFX" or ".QFX" => BankImportFormat.Ofx,
            _ => BankImportFormat.Csv
        };
        ClearStatement();
    }

    private void ClearStatement()
    {
        _statement = null;
        _mappings.Clear();
        Steps.SelectedIndex = 0;
        SourceAccounts.ItemsSource = null;
        AccountsTab.IsEnabled = Review.IsEnabled = false;
        ClearPreview();
    }

    private void ClearPreview()
    {
        _preview = null;
        _reviewRows = [];
        Rows.ItemsSource = null;
        PreviewTab.IsEnabled = Import.IsEnabled = false;
    }

    private async void Analyze_Click(object sender, RoutedEventArgs e)
    {
        if (_path is not { } path) { StatusText.Text = Text("ChooseFile"); return; }
        ClearStatement();
        await RunAsync("Reading", async token =>
        {
            var options = ReadOptions();
            _statement = await Task.Run(() => BankStatementReader.Read(path, options, token), token);
            _parsedOptions = options;
            SourceAccounts.ItemsSource = _statement.Accounts.Select(account => new Choice<BankImportAccount>(account, AccountLabel(account))).ToArray();
            AccountsTab.IsEnabled = Review.IsEnabled = true;
            Steps.SelectedItem = AccountsTab;
            SourceAccounts.SelectedIndex = 0;
            StatusText.Text = L.Format("BankImport.Parsed", _statement.Rows.Count, _statement.Accounts.Count, _statement.Sha256);
        });
    }

    private string AccountLabel(BankImportAccount account)
    {
        var mapping = _mappings.TryGetValue(account.Key, out var destination) ?
            destination is null ? Text("Exclude") : Text("Mapped") : Text("Unmapped");
        var description = account.Label + (account.CurrencyCode is { } code ? $" · {code}" : "") + " · " + mapping;
        if (account.StatementBalance is decimal balance)
            description += " · " + L.Format("BankImport.StatementBalance", balance, account.BalanceDate);
        return description;
    }

    private void Account_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (SourceAccounts.SelectedItem is not Choice<BankImportAccount> choice) return;
        var source = choice.Value;
        var accounts = _workspace.Model!.Accounts.Select(summary => summary.Account);
        var choices = new[]
        {
            new DestinationChoice(null, false, Text("Exclude")),
            new DestinationChoice(null, true, Text("CreateAccount"))
        }.Concat(accounts.Select(account => new DestinationChoice(account, false,
            $"{account.Name} · {account.Currency.Code}" + (account.IsArchived ? L.Get("LedgerRow.Archived") : "")))).ToArray();
        Destination.ItemsSource = choices;
        var mapped = _mappings.TryGetValue(source.Key, out var previous);
        Destination.SelectedItem = !mapped ? null : previous is null ? choices[0] :
            previous.NewAccount is not null ? choices[1] : choices.FirstOrDefault(item => item.Account?.Id == previous.AccountId);
        NewName.Text = previous?.NewAccount?.Name ?? source.Label;
        NativeCurrency.SelectedValue = previous?.Currency?.Code ?? source.CurrencyCode;
        if (NativeCurrency.SelectedIndex < 0 && source.CurrencyCode is null) NativeCurrency.SelectedIndex = 0;
        Opening.Text = previous is null ? "0" : MoneyInput.FormatForEdit(previous.OpeningBalance);
    }

    private void Destination_Changed(object sender, SelectionChangedEventArgs e) =>
        NewAccountFields.Visibility = Destination.SelectedItem is DestinationChoice { Create: true } ? Visibility.Visible : Visibility.Collapsed;

    private void ApplyMapping_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (SourceAccounts.SelectedItem is not Choice<BankImportAccount> source ||
                Destination.SelectedItem is not DestinationChoice choice) throw new ArgumentException(Text("Account"));
            var value = source.Value;
            var index = SourceAccounts.SelectedIndex;
            BankImportDestination? mapping = null;
            if (choice.Create)
            {
                if (NativeCurrency.SelectedItem is not Currency currency) throw new ArgumentException(L.Get("ActiveCurrencies.Required"));
                if (value.CurrencyCode is { } required && required != currency.Code) throw new ArgumentException(Text("CurrencyMismatch"));
                var opening = MoneyInput.ParseLocalized(Opening.Text, currency, allowNegative: true);
                var existing = _mappings.GetValueOrDefault(value.Key);
                var id = existing?.NewAccount is not null ? existing.AccountId : Guid.NewGuid();
                mapping = new(value.Key, id, new(NewName.Text, null, null), currency, opening);
            }
            else if (choice.Account is { } account)
            {
                if (account.IsArchived) throw new ArgumentException(Text("ArchivedAccount"));
                if (value.CurrencyCode is { } code && code != account.Currency.Code) throw new ArgumentException(Text("CurrencyMismatch"));
                mapping = new(value.Key, account.Id);
            }
            _mappings[value.Key] = mapping;
            SourceAccounts.ItemsSource = _statement!.Accounts.Select(item => new Choice<BankImportAccount>(item, AccountLabel(item))).ToArray();
            SourceAccounts.SelectedIndex = index;
            ClearPreview();
            StatusText.Text = AccountLabel(value);
        }
        catch (ArgumentException error) { StatusText.Text = L.Diagnostic(error.Message); }
    }

    private void RequireCurrentOptions()
    {
        if (_parsedOptions != ReadOptions()) throw new ArgumentException(Text("Reanalyze"));
    }

    private async void Preview_Click(object sender, RoutedEventArgs e)
    {
        if (_statement is not { } statement) return;
        ClearPreview();
        await RunAsync("BuildingPreview", async token =>
        {
            RequireCurrentOptions();
            if (statement.Accounts.Any(account => !_mappings.ContainsKey(account.Key)))
                throw new ArgumentException(Text("MapAll"));
            var mappings = _mappings.Values.OfType<BankImportDestination>().ToArray();
            _preview = await _workspace.PreviewBankImportAsync(statement with { References = _references.ToArray() }, mappings, token);
            _reviewRows = _preview.Rows.Select(item => new PreviewRow(item)).ToArray();
            Rows.ItemsSource = _reviewRows;
            Rows.SelectedItem = _reviewRows.FirstOrDefault(row => row.Item.State == ImportDuplicate.Invalid) ?? _reviewRows.FirstOrDefault();
            Summary.Text = L.Format("BankImport.PreviewSummary", _reviewRows.Count(row => row.Item.State == ImportDuplicate.New),
                _reviewRows.Count(row => row.Item.State is ImportDuplicate.Probable or ImportDuplicate.Ambiguous),
                _reviewRows.Count(row => !row.CanInclude));
            PreviewTab.IsEnabled = true;
            Import.IsEnabled = _reviewRows.Any(row => row.CanInclude);
            Steps.SelectedItem = PreviewTab;
            StatusText.Text = Text("ReviewHint");
        });
    }

    private void SelectNew_Click(object sender, RoutedEventArgs e)
    {
        foreach (var row in _reviewRows) row.Include = row.Item.State == ImportDuplicate.New;
    }

    private void PreviewRow_Changed(object sender, SelectionChangedEventArgs e)
    {
        PreviewDetail.Text = Rows.SelectedItem is PreviewRow row
            ? string.Join(" · ", new[] { row.Line.ToString(L.FormatCulture), row.Date, row.Label, row.Account, row.Amount, row.Status, row.Detail }
                .Where(value => !string.IsNullOrEmpty(value)))
            : "";
    }

    private void ClearSelection_Click(object sender, RoutedEventArgs e)
    {
        foreach (var row in _reviewRows) row.Include = false;
    }

    private async void Import_Click(object sender, RoutedEventArgs e)
    {
        if (_preview is not { } preview) return;
        await RunAsync("Staging", async token =>
        {
            RequireCurrentOptions();
            if (!(preview.Statement.References ?? []).SequenceEqual(_references)) throw new ArgumentException(Text("Repreview"));
            var selected = _reviewRows.Where(row => row.Include && row.CanInclude).Select(row => row.Item.Id).ToHashSet();
            token.ThrowIfCancellationRequested();
            await System.Windows.Threading.Dispatcher.Yield();
            token.ThrowIfCancellationRequested();
            var count = await _workspace.StageBankImportAsync(preview, selected, token);
            Import.IsEnabled = false;
            StatusText.Text = L.Format("BankImport.Result", count, _reviewRows.Length - count, preview.Statement.Sha256);
        });
    }

    private async Task RunAsync(string status, Func<CancellationToken, Task> action)
    {
        if (_work is not null) return;
        using var request = new CancellationTokenSource();
        _work = request;
        ActivityProgress.Visibility = Visibility.Visible;
        CancelWork.IsEnabled = true;
        Analyze.IsEnabled = Review.IsEnabled = Import.IsEnabled = Steps.IsEnabled = false;
        StatusText.Text = Text(status);
        try { await action(request.Token); }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            StatusText.Text = Text("Cancelled");
            Import.IsEnabled = _preview is not null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or FormatException or ArgumentException or
                                      InvalidOperationException or DocumentException or OverflowException)
        {
            StatusText.Text = L.Diagnostic(error.Message);
            Import.IsEnabled = _preview is not null;
        }
        finally
        {
            _work = null;
            ActivityProgress.Visibility = Visibility.Collapsed;
            CancelWork.IsEnabled = false;
            Analyze.IsEnabled = Steps.IsEnabled = true;
            Review.IsEnabled = _statement is not null;
        }
    }

    private void CancelWork_Click(object sender, RoutedEventArgs e) => _work?.Cancel();

    private void SupplyProfiles(Guid? selected)
    {
        var profiles = App.Settings.Current.BankImportProfiles.OrderBy(profile => profile.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
        Profiles.ItemsSource = profiles;
        Profiles.SelectedItem = profiles.FirstOrDefault(profile => profile.Id == selected);
    }

    private void Profile_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready || Profiles.SelectedItem is not BankImportProfile profile) return;
        ProfileName.Text = profile.Name;
        SetOptions(profile.Options);
        _references.Clear();
        _references.AddRange(profile.References ?? []);
        ClearPreview();
        ShowReferences();
    }

    private void NewProfile_Click(object sender, RoutedEventArgs e)
    {
        Profiles.SelectedIndex = -1;
        ProfileName.Clear();
        ProfileName.Focus();
    }

    private void SaveProfile_Click(object sender, RoutedEventArgs e) => SaveProfile((Profiles.SelectedItem as BankImportProfile)?.Id ?? Guid.NewGuid());
    private void DuplicateProfile_Click(object sender, RoutedEventArgs e) => SaveProfile(Guid.NewGuid());

    internal void SaveProfile(Guid id)
    {
        if (_workspace.IsProtected)
        {
            StatusText.Text = L.Get("Security.PreferencesProtectedNotice");
            return;
        }
        try
        {
            var profile = new BankImportProfile(id, ProfileName.Text.Trim(), ReadOptions(), _references.ToArray());
            var settings = App.Settings.Current;
            if (App.SaveSettings(settings with { BankImportProfiles = [.. settings.BankImportProfiles.Where(item => item.Id != id), profile] }, this))
                SupplyProfiles(id);
        }
        catch (ArgumentException error) { StatusText.Text = L.Diagnostic(error.Message); }
    }

    private void DeleteProfile_Click(object sender, RoutedEventArgs e)
    {
        if (_workspace.IsProtected)
        {
            StatusText.Text = L.Get("Security.PreferencesProtectedNotice");
            return;
        }
        if (Profiles.SelectedItem is not BankImportProfile profile) return;
        if (MonetaDialog.Show(this, profile.Name, L.Get("BankImport.DeleteProfile"),
                DialogButtons.YesNo, DialogKind.Destructive) != DialogChoice.Yes)
            return;
        var settings = App.Settings.Current;
        if (App.SaveSettings(settings with { BankImportProfiles = settings.BankImportProfiles.Where(item => item.Id != profile.Id).ToArray() }, this))
        {
            SupplyProfiles(null);
            ProfileName.Clear();
        }
    }

    private void ReferenceKind_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (ReferenceKind.SelectedValue is not ImportReferenceKind kind || _workspace.Model is not { } model) return;
        var document = model.CaptureDocument();
        IEnumerable<Choice<Guid>> items = kind switch
        {
            ImportReferenceKind.Payee => document.Payees.Select(item => new Choice<Guid>(item.Id, item.Name)),
            ImportReferenceKind.Payment => document.PaymentMethods.Select(item => new Choice<Guid>(item.Id, item.Name)),
            _ => BudgetEditorWindow.CategoryChoices(document).Join(document.Categories.Where(item =>
                (item.ParentId is null) == (kind == ImportReferenceKind.Category)), item => item.Id, item => item.Id,
                (item, _) => new Choice<Guid>(item.Id, item.Label))
        };
        ReferenceTarget.ItemsSource = items.OrderBy(item => item.Label, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    private void AddReference_Click(object sender, RoutedEventArgs e)
    {
        if (ReferenceKind.SelectedValue is not ImportReferenceKind kind || ReferenceTarget.SelectedValue is not Guid id ||
            string.IsNullOrWhiteSpace(ReferenceSource.Text)) { StatusText.Text = Text("ReferenceMissing"); return; }
        var name = ReferenceSource.Text.Trim();
        _references.RemoveAll(rule => rule.Kind == kind && FinancialRules.NameKey(rule.Source) == FinancialRules.NameKey(name));
        _references.Add(new(kind, name, id));
        ClearPreview();
        ShowReferences();
    }

    private void RemoveReference_Click(object sender, RoutedEventArgs e)
    {
        if (ReferenceRules.SelectedItem is not Choice<ImportReferenceRule> choice) return;
        _references.Remove(choice.Value);
        ClearPreview();
        ShowReferences();
    }

    private void ShowReferences() => ReferenceRules.ItemsSource =
        _references.Select(rule => new Choice<ImportReferenceRule>(rule, Text(rule.Kind.ToString()) + " · " + rule.Source)).ToArray();

    private sealed class PreviewRow(BankImportPreviewRow item) : INotifyPropertyChanged
    {
        private bool _include = item.State == ImportDuplicate.New;
        public BankImportPreviewRow Item { get; } = item;
        public int Line => Item.Source.Line;
        public bool CanInclude => Item.CanInclude;
        public string Date => Item.Source.Draft?.Date.ToString(L.DatePattern, L.FormatCulture) ?? "";
        public string Label => Item.Source.Draft?.Label ?? "";
        public string Account => Item.Destination?.Name ?? "";
        public string Status => Text("State" + Item.State);
        public string? Detail => Item.Detail;
        public string Amount => Item.Source.Draft is not { } draft ? "" :
            ((draft.Direction == TransactionDirection.Debit ? -1 : 1) * draft.Amount).ToString("G29", L.FormatCulture) +
            " " + (Item.Source.CurrencyCode ?? Item.Destination?.Currency.Code ?? "");
        public bool Include
        {
            get => _include;
            set
            {
                if (_include == value) return;
                _include = value;
                PropertyChanged?.Invoke(this, new(nameof(Include)));
            }
        }
        public event PropertyChangedEventHandler? PropertyChanged;
    }
}
