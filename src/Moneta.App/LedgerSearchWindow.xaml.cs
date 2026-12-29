using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Moneta.Core;
using Moneta.Infrastructure.Exports;
using Moneta.Infrastructure.Storage;

namespace Moneta.App;

public partial class LedgerSearchWindow : Window, ILockClosable
{
    private sealed record Choice<T>(T Value, string Label);
    private sealed record RefChoice(Guid Id, string Label);

    private sealed record Result(LedgerSearchRow Row)
    {
        public string Date => Row.Date.ToString(L.DatePattern, DisplayCulture);
        public string Account => $"{Row.AccountOrdinal + 1}. {(Row.Archived ? L.Get("Search.ArchivedPrefix") : "")}{Row.AccountName}";
        public string Amount => $"{Row.SignedAmount.ToString($"N{Row.DecimalPlaces}", DisplayCulture)} {Row.CurrencyCode}";
        public string Category => Row.Subcategory.Length == 0 ? Row.Category : $"{Row.Category} / {Row.Subcategory}";
        public string Status => Row.Status switch { ReconciliationStatus.Marked => "P", ReconciliationStatus.Reconciled => "R", _ => "NP" };
        public string Kind => Row.TransferRole switch
        {
            LedgerTransferLeg.Fee => L.Get("LedgerSearchWindow.LinkedFee"),
            LedgerTransferLeg.Debit or LedgerTransferLeg.Credit => L.Get("Common.Transfer"),
            _ => Row.Direction == TransactionDirection.Credit ? L.Get("Common.Income2") : L.Get("Common.Expense")
        };
    }

    private static CultureInfo DisplayCulture => L.FormatCulture;
    private readonly string _path;
    private readonly Guid _documentId;
    private readonly Func<LedgerSearchRow, Task<bool>> _navigate;
    private readonly Func<(Guid? Id, string? Name)> _registerAccount;
    private FinancialDocument _document;
    private CancellationTokenSource? _request;
    private LedgerSearchCriteria? _applied;
    internal LedgerSearchCriteria? AppliedExportFilter => _applied;
    private LedgerSearchPage? _page;
    private int _requestedPage;
    private Guid? _selectedResultId;
    private Guid _accountId;
    private string _accountName = "";
    private bool _periodUpdating;
    private readonly Func<Func<DocumentReader, CancellationToken, LedgerSearchPage>, CancellationToken, LedgerSearchPage>? _readPage;
    private readonly bool _isProtected;
    private readonly Func<FinancialDocument, ExportScope, CancellationToken, ExportLedger>? _readExport;
    private readonly Func<Disclosure, string?>? _disclosureWarning;
    private readonly Func<IEnumerable<Currency>>? _currencyChoices;
    private bool _navigating;
    private bool _refreshOnShow;
    private bool _closed;
    private bool _localizing;
    private bool _loadingFilters;
    private CultureInfo _inputCulture = L.FormatCulture;
    private Guid? _payeeId, _categoryId, _subcategoryId, _methodId;

    public LedgerSearchWindow(string path, FinancialDocument document, Func<LedgerSearchRow, Task<bool>> navigate,
        Func<(Guid? Id, string? Name)> registerAccount, Func<IEnumerable<Currency>>? currencyChoices = null,
        Func<Func<DocumentReader, CancellationToken, LedgerSearchPage>, CancellationToken, LedgerSearchPage>? readPage = null,
        bool isProtected = false, Func<FinancialDocument, ExportScope, CancellationToken, ExportLedger>? readExport = null,
        Func<Disclosure, string?>? disclosureWarning = null)
    {
        _path = path;
        _documentId = document.Id;
        _document = document;
        _navigate = navigate;
        _registerAccount = registerAccount;
        _currencyChoices = currencyChoices;
        _readPage = readPage;
        _isProtected = isProtected;
        _readExport = readExport;
        _disclosureWarning = disclosureWarning;
        InitializeComponent();
        AccountPicker.AllSummary = L.Get("LedgerSearchWindow.AllAccounts");
        AccountPicker.NoneSummary = L.Get("LedgerSearchWindow.NoAccountsSelected");
        AccountPicker.ManySummaryFormat = L.Get("LedgerSearchWindow.AccountCount");
        AccountPicker.AllowEmptySelection = true;
        RefreshChoices();
        UpdateCurrencies(document);
        PropertyChangedEventManager.AddHandler(L.Current, LanguageChanged, nameof(L.CultureName));
        Results.SelectionChanged += (_, _) => OpenResult.IsEnabled = Results.SelectedItem is Result;
        foreach (var box in ReferenceBoxes)
            box.AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler(ReferenceTextChanged));
        Closed += (_, _) => { _closed = true; CancelSearch(); };
    }

    private ComboBox[] ReferenceBoxes => [Payee, Category, Subcategory, Method];

    private void RefreshChoices()
    {
        FromDate.ToolTip = ThroughDate.ToolTip = DateFormatExample;
        Bind(Kind, new Choice<LedgerSearchKind>[] { new(LedgerSearchKind.All, L.Get("LedgerSearchWindow.AllTypes")), new(LedgerSearchKind.Income, L.Get("Common.Income")), new(LedgerSearchKind.Expense, L.Get("Common.Expenses")), new(LedgerSearchKind.Transfers, L.Get("LedgerSearchWindow.TransfersAndFees")), new(LedgerSearchKind.Fees, L.Get("Common.TransferFees")) });
        Bind(Pointing, new Choice<LedgerSearchStatus>[] { new(LedgerSearchStatus.All, L.Get("LedgerSearchWindow.AllStates")), new(LedgerSearchStatus.Unmarked, "NP"), new(LedgerSearchStatus.Marked, "P"), new(LedgerSearchStatus.Reconciled, "R"),
            new(LedgerSearchStatus.Unmarked | LedgerSearchStatus.Marked, "NP + P"), new(LedgerSearchStatus.Marked | LedgerSearchStatus.Reconciled, "P + R") });
        Bind(SortOrder, new Choice<LedgerSearchSort>[] { new(LedgerSearchSort.Date, L.Get("Common.Date")), new(LedgerSearchSort.Amount, L.Get("Common.Amount")), new(LedgerSearchSort.Label, L.Get("Common.Description")),
            new(LedgerSearchSort.Account, L.Get("Common.Account")), new(LedgerSearchSort.Category, L.Get("Common.Category")), new(LedgerSearchSort.Payee, L.Get("Common.Payee")), new(LedgerSearchSort.Status, L.Get("Common.ClearedStatus")) });
        RefreshExtraSearchChoices();
    }

    private void RefreshExtraSearchChoices(Guid? requested = null)
    {
        var selected = requested ?? (ExtraField.SelectedItem as Choice<ExtraFieldDefinition?>)?.Value?.Id;
        var choices = new List<Choice<ExtraFieldDefinition?>> { new(null, "—") };
        choices.AddRange(_document.ExtraFieldDefinitions.Select(item => new Choice<ExtraFieldDefinition?>(item, item.Name)));
        if (selected is { } id && choices.All(item => item.Value?.Id != id))
            choices.Add(new(new(id, "", ExtraFieldKind.Text), L.Get("LedgerSearchWindow.MissingReference")));
        Bind(ExtraField, choices);
        ExtraField.SelectedIndex = Math.Max(0, choices.FindIndex(item => item.Value?.Id == selected));
        ExtraFilters.Visibility = choices.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        Bind(ExtraMode, new Choice<ExtraFilterMode>[] { new(ExtraFilterMode.Any, "—"),
            new(ExtraFilterMode.Present, L.Get("ExtraFields.Present")), new(ExtraFilterMode.Missing, L.Get("ExtraFields.Missing")),
            new(ExtraFilterMode.Equal, L.Get("ExtraFields.Equal")),
            new(ExtraFilterMode.AtLeast, "≥"), new(ExtraFilterMode.AtMost, "≤"),
            new(ExtraFilterMode.Contains, L.Get("Rules.OpContains")) });
    }

    private static void Bind<T>(ComboBox control, IEnumerable<Choice<T>> items)
    {
        var index = Math.Max(0, control.SelectedIndex);
        control.ItemsSource = items.ToArray();
        control.DisplayMemberPath = nameof(Choice<T>.Label);
        control.SelectedIndex = Math.Min(index, control.Items.Count - 1);
    }

    private static T Value<T>(ComboBox control) => ((Choice<T>)control.SelectedItem).Value;

    internal void Open(string? words, bool advanced, bool returning = false, bool all = false)
    {
        if (!returning)
        {
            if (!advanced) ResetFields();
            if (words is not null) Words.Text = words;
            if (all) AccountPicker.SetAllMode();
            else if (!advanced) SelectRegisterAccount();
            Advanced.IsExpanded = advanced;
        }
        if (!IsVisible) Show();
        Activate();
        if (returning && _page is not null)
            Results.Focus();
        else
        {
            Words.Focus();
            Words.SelectAll();
        }
        if (!returning) _ = ApplyAsync(useRegisterAccount: true);
        else if (_refreshOnShow) _ = RefreshAsync();
    }

    private void SelectRegisterAccount()
    {
        var (id, _) = _registerAccount();
        if (id is { } account && AccountPicker.ItemIds.Contains(account))
            AccountPicker.SetSelection(false, [account]);
        else
            AccountPicker.SetAllMode();
    }

    internal void UpdateCurrencies(FinancialDocument document)
    {
        _document = document;
        RefreshExtraSearchChoices();
        RefreshCurrencyChoices((CountryCurrency.SelectedItem as Choice<string?>)?.Value);
        RefreshAccounts();
        RefreshReferenceChoices();
        var saved = (SavedFilters.SelectedItem as SavedLedgerFilter)?.Id;
        RefreshSavedFilters(saved);
    }

    private void RefreshCurrencyChoices(string? selection)
    {
        var currencies = (_currencyChoices?.Invoke() ?? _document.Currencies).Select(currency => currency.Code)
            .Distinct(StringComparer.Ordinal).ToList();
        if (selection is not null && !currencies.Contains(selection, StringComparer.Ordinal))
            currencies.Add(selection);
        Bind(CountryCurrency, new[] { new Choice<string?>(null, L.Get("Search.EachCurrency")) }
            .Concat(currencies.Select(code => new Choice<string?>(code, code))));
        CountryCurrency.SelectedItem = CountryCurrency.Items.Cast<Choice<string?>>().Single(item => item.Value == selection);
    }

    private void RefreshAccounts()
    {
        var choices = _document.Accounts.Select((account, index) => new CheckListChoice(account.Id,
            $"{index + 1}. {account.Name} · {account.Currency.Code}" + (account.IsArchived ? " · " + L.Get("BudgetEditorWindow.Archived") : ""),
            false, !account.IsArchived || Archives.IsChecked == true)).ToArray();
        AccountPicker.UpdateChoices(choices);
    }

    private void Archives_Changed(object sender, RoutedEventArgs e)
    {
        if (AccountPicker is null || _document is null) return;
        RefreshAccounts();
    }

    private void RefreshReferenceChoices()
    {
        _loadingFilters = true;
        try
        {
            BindReference(Payee, _document.Payees.OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase)
                .Select(item => new RefChoice(item.Id, item.Name)));
            BindReference(Category, _document.Categories.Where(item => item.ParentId is null)
                .OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase)
                .Select(item => new RefChoice(item.Id, item.Name)));
            var roots = _document.Categories.Where(item => item.ParentId is null).ToDictionary(item => item.Id, item => item.Name);
            BindReference(Subcategory, _document.Categories.Where(item => item.ParentId is not null)
                .Select(item => new RefChoice(item.Id, $"{roots.GetValueOrDefault(item.ParentId!.Value, "?")} › {item.Name}"))
                .OrderBy(item => item.Label, StringComparer.CurrentCultureIgnoreCase));
            BindReference(Method, _document.PaymentMethods.OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase)
                .Select(item => new RefChoice(item.Id, item.Name)));
        }
        finally { _loadingFilters = false; }
    }

    private static void BindReference(ComboBox box, IEnumerable<RefChoice> items)
    {
        var text = box.Text ?? string.Empty;
        var choices = items.ToArray();
        var selected = box.SelectedItem as RefChoice;
        var current = selected is not null && selected.Label == text ? Array.Find(choices, item => item.Id == selected.Id) : null;
        box.ItemsSource = choices;
        box.DisplayMemberPath = nameof(RefChoice.Label);
        box.SelectedItem = current;
        box.Text = current?.Label ?? text;
    }

    private void ReferenceTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_loadingFilters || _localizing) return;
        if (e.OriginalSource is not TextBox source) return;
        if (Payee.IsAncestorOf(source)) _payeeId = null;
        else if (Category.IsAncestorOf(source)) _categoryId = null;
        else if (Subcategory.IsAncestorOf(source)) _subcategoryId = null;
        else if (Method.IsAncestorOf(source)) _methodId = null;
    }

    private static Guid? ResolveId(string? text, IEnumerable<(Guid Id, string Name)> catalog)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        try
        {
            var key = FinancialRules.NameKey(text);
            foreach (var item in catalog)
                if (FinancialRules.NameKey(item.Name) == key) return item.Id;
        }
        catch (ArgumentException) { }
        return null;
    }

    private void LanguageChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (_closed) return;
        _localizing = _periodUpdating = true;
        try
        {
            RefreshChoices();
            var choices = CountryCurrency.Items.Cast<Choice<string?>>().ToArray();
            choices[0] = new(null, L.Get("Search.EachCurrency"));
            Bind(CountryCurrency, choices);
            foreach (var field in new[] { FromDate, ThroughDate })
            {
                string pattern = L.DatePatternFor(_inputCulture);
                if (DateOnly.TryParseExact(field.Text.Trim(), pattern, _inputCulture, DateTimeStyles.None, out var date))
                    field.Text = date.ToString(L.DatePattern, L.FormatCulture);
            }
            foreach (var field in new[] { ExactAmount, MinAmount, MaxAmount })
            {
                try
                {
                    if (LedgerSearchCriteria.ParseAmount(field.Text, _inputCulture) is { } amount)
                        field.Text = MoneyInput.FormatForEdit(amount);
                }
                catch (ArgumentException) { /* Keep malformed input available for correction. */ }
            }
            _inputCulture = L.FormatCulture;
            RefreshAccounts();
            RefreshReferenceChoices();
            RefreshSavedFilters((SavedFilters.SelectedItem as SavedLedgerFilter)?.Id);
            if (_page is { } page && _applied is { } criteria)
            {
                _selectedResultId = (Results.SelectedItem as Result)?.Row.Id;
                var (id, name) = _registerAccount();
                if (id == criteria.AccountId && name is not null) _accountName = name;
                RenderPage(page, criteria);
            }
            else if (_request is not null)
                SearchStatus.Text = L.Get("LedgerSearchWindow.SearchingRecordedTransactions");
        }
        finally { _localizing = _periodUpdating = false; }
    }

    internal void RefreshAfterSave()
    {
        _refreshOnShow = true;
        CancelSearch();
        if (IsVisible && _applied is not null) _ = RefreshAsync();
    }

    private Task RefreshAsync() => _applied is { } criteria
        ? RunAsync(criteria, _requestedPage) : ApplyAsync();

    private LedgerSearchCriteria ReadCriteria()
    {
        var (payeeId, payee) = ReadReference(Payee, _payeeId, _document.Payees.Select(item => ((Guid, string))(item.Id, item.Name)));
        var (categoryId, category) = ReadReference(Category, _categoryId,
            _document.Categories.Where(item => item.ParentId is null).Select(item => (item.Id, item.Name)));
        var (subcategoryId, subcategory) = ReadReference(Subcategory, _subcategoryId,
            _document.Categories.Where(item => item.ParentId is not null).Select(item => (item.Id, item.Name)));
        var (methodId, method) = ReadReference(Method, _methodId,
            _document.PaymentMethods.Select(item => (item.Id, item.Name)));
        return new LedgerSearchCriteria
        {
            AccountIds = AccountPicker.Selection,
            IncludeArchived = Archives.IsChecked == true,
            Text = Words.Text.Trim(),
            PayeeId = payeeId, CategoryId = categoryId, SubcategoryId = subcategoryId, PaymentMethodId = methodId,
            Payee = payee, Category = category, Subcategory = subcategory, PaymentMethod = method,
            CurrencyCode = Value<string?>(CountryCurrency),
            From = ReadDate(FromDate.Text), Through = ReadDate(ThroughDate.Text),
            Exact = LedgerSearchCriteria.ParseAmount(ExactAmount.Text),
            Minimum = LedgerSearchCriteria.ParseAmount(MinAmount.Text), Maximum = LedgerSearchCriteria.ParseAmount(MaxAmount.Text),
            Kind = Value<LedgerSearchKind>(Kind), Status = Value<LedgerSearchStatus>(Pointing),
            Sort = Value<LedgerSearchSort>(SortOrder), Descending = Descending.IsChecked == true,
            Extra = ReadExtraSearch()
        };
    }

    private LedgerExtraSearch? ReadExtraSearch()
    {
        if (Value<ExtraFieldDefinition?>(ExtraField) is not { } field) return null;
        var mode = Value<ExtraFilterMode>(ExtraMode);
        if (!_document.ExtraFieldDefinitions.Any(item => item.Id == field.Id))
            throw new ArgumentException(L.Get("LedgerSearchWindow.MissingReference"));
        if (!LedgerExtraSearch.Supports(mode, field.Kind))
            throw new ArgumentException(L.Get("ExtraFields.Invalid"));
        var raw = ExtraValue.Text;
        if (field.Kind == ExtraFieldKind.Boolean)
        {
            if (CultureInfo.CurrentCulture.CompareInfo.Compare(raw, L.Get("Dialog.Yes").Replace("_", ""), CompareOptions.IgnoreCase) == 0) raw = "true";
            if (CultureInfo.CurrentCulture.CompareInfo.Compare(raw, L.Get("Dialog.No").Replace("_", ""), CompareOptions.IgnoreCase) == 0) raw = "false";
        }
        return new(field.Id, mode, LedgerExtraSearch.RequiresValue(mode) ? ExtraFields.Canonicalize(field.Kind, raw, DisplayCulture) : null,
            ExtraSort.IsChecked == true);
    }

    private (Guid? Id, string? Text) ReadReference(ComboBox box, Guid? storedId, IEnumerable<(Guid Id, string Name)> catalog)
    {
        var items = catalog.ToArray();
        var text = box.Text.Trim();
        if (box.SelectedItem is RefChoice selected && selected.Label == text)
            return (selected.Id, null);
        if (storedId is { } id)
            return items.Any(item => item.Id == id) ? (id, null) : (id, text.Length == 0 ? null : text);
        var resolved = ResolveId(text, items);
        return resolved is { } found ? (found, null) : (null, text.Length == 0 ? null : text);
    }

    private static string DateFormatExample => new DateOnly(2026, 12, 31).ToString(L.DatePattern, DisplayCulture);

    private static DateOnly? ReadDate(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        return DateOnly.TryParseExact(text.Trim(), L.DatePattern, DisplayCulture, DateTimeStyles.None, out var date)
            ? date : throw new ArgumentException($"{L.Get("ExchangeRateSession.ChooseAValidDate")} ({DateFormatExample})");
    }

    private Task ApplyAsync(bool useRegisterAccount = false)
    {
        CancelSearch();
        try
        {
            if (useRegisterAccount)
            {
                var (id, name) = _registerAccount();
                _accountId = id ?? Guid.Empty;
                _accountName = name ?? L.Get("Common.NoAccountSelected");
            }
            var criteria = ReadCriteria();
            criteria.Validate();
            return RunAsync(criteria, 0);
        }
        catch (ArgumentException error)
        {
            _applied = null;
            _requestedPage = 0;
            _selectedResultId = null;
            _refreshOnShow = false;
            ResetPage();
            SearchStatus.Text = error.Message;
            return Task.CompletedTask;
        }
    }

    private async Task RunAsync(LedgerSearchCriteria criteria, int index)
    {
        CancelSearch();
        using var request = new CancellationTokenSource();
        _request = request;
        // A replacement request can arrive while the result grid is already empty.
        if (_page is not null) _selectedResultId = (Results.SelectedItem as Result)?.Row.Id;
        _requestedPage = index;
        var token = request.Token;
        _applied = criteria;
        _refreshOnShow = false;
        ResetPage();
        SearchStatus.Text = L.Get("LedgerSearchWindow.SearchingRecordedTransactions");
        try
        {
            var page = await Task.Run(() => _readPage is not null
                ? _readPage((reader, ct) => MonetaFile.SearchOperations(reader, _documentId, criteria, index, ct), token)
                : MonetaFile.SearchOperations(_path, _documentId, criteria, index, token), token);
            if (_request != request) return;
            _page = page;
            _requestedPage = page.Index;
            RenderPage(page, criteria);
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception error) when (error is DocumentException or IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            if (_request == request) SearchStatus.Text = error is DocumentException or ArgumentException ? error.Message : L.Get("LedgerSearchWindow.SearchInterruptedTryAgain");
        }
        finally { if (_request == request) _request = null; }
    }

    private void RenderPage(LedgerSearchPage page, LedgerSearchCriteria criteria)
    {
        var rows = page.Rows.Select(row => new Result(row)).ToArray();
        Results.ItemsSource = rows;
        if (_selectedResultId is { } id) Results.SelectedItem = rows.FirstOrDefault(row => row.Row.Id == id);
        Previous.IsEnabled = page.Index > 0;
        var pages = (page.Total + LedgerSearchCriteria.PageSize - 1) / LedgerSearchCriteria.PageSize;
        Next.IsEnabled = page.Index + 1 < pages;
        PageStatus.Text = pages == 0 ? "" : L.Format("LedgerSearchWindow.Page01", page.Index + 1, pages);
        var filtered = criteria.HasFilters;
        string scope;
        if (criteria.AccountIds is { } accounts)
            scope = accounts.Count == 0 ? L.Get("LedgerSearchWindow.NoAccountsSelected")
                : accounts.Count == 1 ? _document.Accounts.FirstOrDefault(item => item.Id == accounts[0])?.Name ?? _accountName
                : L.Format("LedgerSearchWindow.AccountCount", accounts.Count);
        else
            scope = L.Get(criteria.IncludeArchived ? "LedgerSearchWindow.AllAccountsWithArchive" : "LedgerSearchWindow.ActiveAccounts");
        SearchStatus.Text = $"{scope} · " + (page.Total == 0
            ? L.Get(filtered ? "LedgerSearchWindow.NoResultsForAppliedFilters" : "LedgerSearchWindow.NoTransactionsRecorded")
            : L.Format("LedgerSearchWindow.0N0ResultS1", page.Total, filtered ? L.Get("Search.FiltersApplied") : ""));
    }

    private void ResetPage()
    {
        _page = null;
        Results.ItemsSource = null;
        Previous.IsEnabled = Next.IsEnabled = false;
        PageStatus.Text = "";
    }

    public void ForceCloseForLock()
    {
        CancelSearch();
        ResetPage();
        Words.Clear();
        ExactAmount.Clear();
        MinAmount.Clear();
        MaxAmount.Clear();
        FromDate.Clear();
        ThroughDate.Clear();
        ExtraValue.Clear();
        SearchStatus.Text = string.Empty;
        try { Close(); } catch (InvalidOperationException) { }
    }

    private void CancelSearch()
    {
        var pending = _request;
        _request = null;
        pending?.Cancel();
    }

    private void Period_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (FromDate is null || ThroughDate is null || Period.SelectedIndex == 4) return;
        var today = DateOnly.FromDateTime(DateTime.Today);
        var month = new DateOnly(today.Year, today.Month, 1);
        (DateOnly?, DateOnly?) dates = Period.SelectedIndex switch
        {
            1 => (month, month.AddMonths(1).AddDays(-1)),
            2 => (month.AddMonths(-1), month.AddDays(-1)),
            3 => (new DateOnly(today.Year, 1, 1), new DateOnly(today.Year, 12, 31)),
            _ => (null, null)
        };
        _periodUpdating = true;
        FromDate.Text = dates.Item1?.ToString(L.DatePattern, DisplayCulture) ?? "";
        ThroughDate.Text = dates.Item2?.ToString(L.DatePattern, DisplayCulture) ?? "";
        _periodUpdating = false;
    }

    private void Date_Edited(object sender, TextChangedEventArgs e)
    {
        if (!_periodUpdating) Period.SelectedIndex = 4;
    }

    private async void Sort_Changed(object sender, RoutedEventArgs e)
    {
        if (IsLoaded && !_localizing && _applied is { } criteria)
            await RunAsync(criteria with { Sort = Value<LedgerSearchSort>(SortOrder), Descending = Descending.IsChecked == true }, 0);
    }

    internal Task ClearAsync()
    {
        ResetFields();
        return ApplyAsync();
    }

    private void ExportSearch_Click(object sender, RoutedEventArgs args)
    {
        if (_applied is null || _page is null)
        {
            SearchStatus.Text = L.Get("Export.ApplySearch");
            return;
        }
        var page = _page.Rows.Select(row => row.Id).ToHashSet();
        var selected = Results.SelectedItems.OfType<Result>().Select(row => row.Row.Id).ToHashSet();
        var saved = _document;
        new ExportWindow(_path, saved, ExportFormat.Csv, null, page, selected, _applied,
            readExport: _readExport is null ? null : (scope, token) => _readExport(saved, scope, token),
            disclosureWarning: _disclosureWarning) { Owner = this }.ShowDialog();
    }

    private void ResetFields()
    {
        _loadingFilters = true;
        try
        {
            Words.Clear();
            ExactAmount.Clear();
            MinAmount.Clear();
            MaxAmount.Clear();
            FromDate.Clear();
            ThroughDate.Clear();
            ExtraField.SelectedIndex = ExtraMode.SelectedIndex = 0;
            ExtraValue.Clear();
            ExtraSort.IsChecked = false;
            Period.SelectedIndex = Kind.SelectedIndex = Pointing.SelectedIndex = CountryCurrency.SelectedIndex = 0;
            foreach (var box in ReferenceBoxes)
            {
                box.SelectedIndex = -1;
                box.Text = string.Empty;
            }
            _payeeId = _categoryId = _subcategoryId = _methodId = null;
            SavedFilters.SelectedItem = null;
        }
        finally { _loadingFilters = false; }
    }

    private async Task OpenSelectedAsync()
    {
        if (_navigating || Results.SelectedItem is not Result result) return;
        _navigating = true;
        IsEnabled = false;
        try
        {
            if (await _navigate(result.Row))
            {
                if (!_closed) Hide();
            }
            else SearchStatus.Text = L.Get("LedgerSearchWindow.TheTransactionIsNoLongerAvailableInThe");
        }
        finally { _navigating = false; IsEnabled = true; }
    }

    // Saved display filters are stored in local preferences, keyed by document identity.
    private string DocumentKey => _document.Id.ToString("D");

    private IReadOnlyList<SavedLedgerFilter> CurrentSavedFilters() =>
        _isProtected ? [] : (App.Settings.Current.SavedLedgerFilters.TryGetValue(DocumentKey, out var list) ? list : []);

    private bool PersistSavedFilters(IReadOnlyList<SavedLedgerFilter> list)
    {
        if (_isProtected)
        {
            SearchStatus.Text = L.Get("Security.PreferencesProtectedNotice");
            return false;
        }
        var updated = new Dictionary<string, IReadOnlyList<SavedLedgerFilter>>(App.Settings.Current.SavedLedgerFilters)
        {
            [DocumentKey] = list.ToArray()
        };
        return App.SaveSettings(App.Settings.Current with { SavedLedgerFilters = updated }, this);
    }

    private void RefreshSavedFilters(Guid? select = null)
    {
        _loadingFilters = true;
        try
        {
            var list = CurrentSavedFilters().ToArray();
            SavedFilters.ItemsSource = list;
            SavedFilters.SelectedItem = select is { } id ? list.FirstOrDefault(item => item.Id == id) : null;
        }
        finally { _loadingFilters = false; }
        UpdateFilterActions();
    }

    private void UpdateFilterActions()
    {
        if (RenameFilter is null || DeleteFilter is null) return;
        var selected = SavedFilters.SelectedItem is SavedLedgerFilter;
        RenameFilter.IsEnabled = DeleteFilter.IsEnabled = selected;
    }

    private void SavedFilters_Changed(object sender, SelectionChangedEventArgs e)
    {
        UpdateFilterActions();
        if (_loadingFilters || SavedFilters.SelectedItem is not SavedLedgerFilter filter) return;
        ApplySavedFilter(filter.Criteria);
        _ = ApplyAsync(useRegisterAccount: true);
    }

    private void ApplySavedFilter(LedgerSearchCriteria criteria)
    {
        _loadingFilters = true;
        _localizing = true;
        try
        {
            Words.Text = criteria.Text ?? string.Empty;
            ExactAmount.Text = criteria.Exact is { } exact ? MoneyInput.FormatForEdit(exact) : string.Empty;
            MinAmount.Text = criteria.Minimum is { } minimum ? MoneyInput.FormatForEdit(minimum) : string.Empty;
            MaxAmount.Text = criteria.Maximum is { } maximum ? MoneyInput.FormatForEdit(maximum) : string.Empty;
            FromDate.Text = criteria.From?.ToString(L.DatePattern, DisplayCulture) ?? string.Empty;
            ThroughDate.Text = criteria.Through?.ToString(L.DatePattern, DisplayCulture) ?? string.Empty;
            Period.SelectedIndex = criteria.From is not null || criteria.Through is not null ? 4 : 0;
            Kind.SelectedItem = Kind.Items.Cast<Choice<LedgerSearchKind>>().First(item => item.Value == criteria.Kind);
            Pointing.SelectedItem = Pointing.Items.Cast<Choice<LedgerSearchStatus>>().First(item => item.Value == criteria.Status);
            RefreshCurrencyChoices(criteria.CurrencyCode);
            SortOrder.SelectedItem = SortOrder.Items.Cast<Choice<LedgerSearchSort>>().First(item => item.Value == criteria.Sort);
            Descending.IsChecked = criteria.Descending;
            if (criteria.Extra is { } savedExtra) RefreshExtraSearchChoices(savedExtra.FieldId);
            else ExtraField.SelectedIndex = 0;
            ExtraMode.SelectedItem = ExtraMode.Items.Cast<Choice<ExtraFilterMode>>()
                .First(item => item.Value == (criteria.Extra?.Mode ?? ExtraFilterMode.Any));
            ExtraSort.IsChecked = criteria.Extra?.Sort == true;
            ExtraValue.Text = RestoreExtraValue(criteria.Extra);
            Archives.IsChecked = criteria.IncludeArchived;
            RefreshAccounts();
            var accounts = criteria.AccountIds ?? (criteria.AccountId is { } account ? [account] : null);
            AccountPicker.SetSelection(accounts is null, accounts);
            _payeeId = criteria.PayeeId;
            _categoryId = criteria.CategoryId;
            _subcategoryId = criteria.SubcategoryId;
            _methodId = criteria.PaymentMethodId;
            SetReferenceText(Payee, _payeeId, criteria.Payee, _document.Payees.Select(item => (item.Id, item.Name)));
            SetReferenceText(Category, _categoryId, criteria.Category,
                _document.Categories.Where(item => item.ParentId is null).Select(item => (item.Id, item.Name)));
            SetReferenceText(Subcategory, _subcategoryId, criteria.Subcategory,
                _document.Categories.Where(item => item.ParentId is not null).Select(item => (item.Id, item.Name)));
            SetReferenceText(Method, _methodId, criteria.PaymentMethod,
                _document.PaymentMethods.Select(item => (item.Id, item.Name)));
        }
        finally
        {
            _loadingFilters = false;
            _localizing = false;
        }
    }

    private string RestoreExtraValue(LedgerExtraSearch? criterion)
    {
        if (criterion?.Value is not { } value) return "";
        var field = _document.ExtraFieldDefinitions.FirstOrDefault(item => item.Id == criterion.FieldId);
        if (field is null) return value;
        try
        {
            var canonical = ExtraFields.Canonicalize(field.Kind, value, CultureInfo.InvariantCulture);
            return ExtraFields.FormatValue(field.Kind, canonical, DisplayCulture);
        }
        catch (ArgumentException) { return value; }
    }

    private static void SetReferenceText(ComboBox box, Guid? id, string? storedName, IEnumerable<(Guid Id, string Name)> catalog)
    {
        var items = catalog.ToArray();
        box.SelectedIndex = -1;
        box.Text = id is { } key && items.FirstOrDefault(item => item.Id == key) is { Name: { } current } && current.Length > 0
            ? current
            : storedName is { Length: > 0 } ? storedName : id is not null ? L.Get("LedgerSearchWindow.MissingReference") : string.Empty;
    }

    private void SaveFilter_Click(object sender, RoutedEventArgs e)
    {
        if (_isProtected)
        {
            SearchStatus.Text = L.Get("Security.PreferencesProtectedNotice");
            return;
        }
        try
        {
            var criteria = ReadCriteria();
            criteria.Validate();
            var name = PromptWindow.Ask(this, L.Get("LedgerSearchWindow.SaveFilterTitle"), L.Get("LedgerSearchWindow.FilterNamePrompt"));
            if (name is null) return;
            var list = CurrentSavedFilters().ToList();
            if (list.Any(item => FinancialRules.NameKey(item.Name) == FinancialRules.NameKey(name)))
            {
                SearchStatus.Text = L.Get("LedgerSearchWindow.FilterNameDuplicated");
                return;
            }
            var created = new SavedLedgerFilter(Guid.NewGuid(), name.Trim(), criteria);
            list.Add(created);
            if (!PersistSavedFilters(list)) return;
            RefreshSavedFilters(created.Id);
            SearchStatus.Text = L.Get("LedgerSearchWindow.FilterSaved");
        }
        catch (ArgumentException error) { SearchStatus.Text = error.Message; }
    }

    private void RenameFilter_Click(object sender, RoutedEventArgs e)
    {
        if (_isProtected)
        {
            SearchStatus.Text = L.Get("Security.PreferencesProtectedNotice");
            return;
        }
        if (SavedFilters.SelectedItem is not SavedLedgerFilter filter) return;
        var name = PromptWindow.Ask(this, L.Get("LedgerSearchWindow.RenameFilter"), L.Get("LedgerSearchWindow.FilterNamePrompt"), filter.Name);
        if (name is null) return;
        var list = CurrentSavedFilters().ToList();
        if (list.Any(item => item.Id != filter.Id && FinancialRules.NameKey(item.Name) == FinancialRules.NameKey(name)))
        {
            SearchStatus.Text = L.Get("LedgerSearchWindow.FilterNameDuplicated");
            return;
        }
        var index = list.FindIndex(item => item.Id == filter.Id);
        if (index < 0) return;
        list[index] = filter with { Name = name.Trim() };
        if (!PersistSavedFilters(list)) return;
        RefreshSavedFilters(filter.Id);
        SearchStatus.Text = L.Get("LedgerSearchWindow.FilterRenamed");
    }

    private void DeleteFilter_Click(object sender, RoutedEventArgs e)
    {
        if (_isProtected)
        {
            SearchStatus.Text = L.Get("Security.PreferencesProtectedNotice");
            return;
        }
        if (SavedFilters.SelectedItem is not SavedLedgerFilter filter) return;
        if (MonetaDialog.Show(this, L.Format("LedgerSearchWindow.DeleteFilterConfirm", filter.Name),
            L.Get("LedgerSearchWindow.DeleteFilterTitle"), DialogButtons.YesNo, DialogKind.Destructive) != DialogChoice.Yes) return;
        var list = CurrentSavedFilters().Where(item => item.Id != filter.Id).ToArray();
        if (!PersistSavedFilters(list)) return;
        RefreshSavedFilters();
        SearchStatus.Text = L.Get("LedgerSearchWindow.FilterDeleted");
    }

    private async void Apply_Click(object sender, RoutedEventArgs e) => await ApplyAsync(useRegisterAccount: true);
    private async void Clear_Click(object sender, RoutedEventArgs e) => await ClearAsync();
    private async void Previous_Click(object sender, RoutedEventArgs e)
    {
        if (_applied is { } criteria && _page is { Index: > 0 } page) await RunAsync(criteria, page.Index - 1);
    }
    private async void Next_Click(object sender, RoutedEventArgs e)
    {
        if (_applied is { } criteria && _page is { } page && Next.IsEnabled) await RunAsync(criteria, page.Index + 1);
    }
    private async void Words_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        await ApplyAsync(useRegisterAccount: true);
    }
    private async void Results_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        await OpenSelectedAsync();
    }
    private async void Results_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source && ItemsControl.ContainerFromElement(Results, source) is DataGridRow)
            await OpenSelectedAsync();
    }
    private async void OpenResult_Click(object sender, RoutedEventArgs e) => await OpenSelectedAsync();
    private async void SearchWindow_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { Hide(); e.Handled = true; }
        if (e.Key == Key.F7 && Keyboard.Modifiers == ModifierKeys.Shift) { e.Handled = true; await ClearAsync(); }
    }

    private void SearchWindow_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (SearchInputs is not null)
            SearchInputs.MaxHeight = ExtraFilters?.Visibility == Visibility.Visible
                ? Math.Clamp(ActualHeight * 0.49, 160, 390)
                : Math.Clamp(ActualHeight * 0.40, 160, 340);
    }
}
