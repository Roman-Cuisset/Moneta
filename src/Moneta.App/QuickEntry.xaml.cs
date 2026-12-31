using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Moneta.Core;
using Moneta.Core.Presentation;

namespace Moneta.App;

public partial class QuickEntry : UserControl
{
    private static readonly DependencyPropertyKey IsCompactPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(IsCompact), typeof(bool), typeof(QuickEntry), new PropertyMetadata(true));
    public static readonly DependencyProperty IsCompactProperty = IsCompactPropertyKey.DependencyProperty;

    public bool IsCompact => (bool)GetValue(IsCompactProperty);

    private sealed record Buffer(TransactionEntry Fields, TransactionEntry Baseline, CultureInfo Culture);
    private sealed class PrefillGuard(QuickEntry owner) : IDisposable
    {
        public void Dispose() => owner._suppressPrefillCount = Math.Max(0, owner._suppressPrefillCount - 1);
    }

    private readonly Dictionary<Guid, Buffer> _buffers = new();
    private MainViewModel? _model;
    private Account? _account;
    private readonly EntryCategories _categories;
    private TransactionEntry _baseline = BlankEntry();
    private TransactionEntry? _prefilledSnapshot;
    private Guid? _prefilledFrom;
    private string _noticeMessage = string.Empty;
    private CultureInfo _inputCulture = L.FormatCulture;
    private bool _isProtected;
    private bool _staging;
    private int _suppressPrefillCount;

    public QuickEntry()
    {
        InitializeComponent();
        _categories = new EntryCategories(EntryCategory, EntrySubcategory, requireSuggestions: true);
    }

    private void EntryViewport_SizeChanged(object sender, SizeChangedEventArgs e) =>
        SetValue(IsCompactPropertyKey, e.NewSize.Width < 880);

    private bool HasCurrentDraft() => _prefilledSnapshot is { } snap ? ReadFields() != snap : ReadFields() != _baseline;

    internal bool HasUnvalidatedInput => _buffers.Count > 0 || _account is not null && HasCurrentDraft();

    internal bool HasUnvalidatedInputFor(Guid id) => _buffers.ContainsKey(id) || _account?.Id == id && HasCurrentDraft();

    internal bool IsPrefilled => _prefilledFrom.HasValue;

    internal Guid? PrefilledSourceId => _prefilledFrom;

    internal IDisposable SuppressPrefill()
    {
        _suppressPrefillCount++;
        return new PrefillGuard(this);
    }

    internal void SetDocument(MainViewModel? model, bool isProtected = false)
    {
        if (_model is not null) PropertyChangedEventManager.RemoveHandler(_model, ModelChanged, string.Empty);
        _model = model;
        _isProtected = isProtected;
        _account = null;
        _buffers.Clear();
        _prefilledFrom = null;
        _prefilledSnapshot = null;
        _noticeMessage = string.Empty;
        if (model is not null) PropertyChangedEventManager.AddHandler(model, ModelChanged, string.Empty);
        if (model is not { IsDemo: false, SelectedAccount: not null }) SetFields(_baseline = BlankEntry());
        RefreshContext();
    }

    internal void RefreshLanguage()
    {
        if (_account is not null)
        {
            var previous = _inputCulture;
            var translatedDate = TranslateDate(EntryDate.Text, previous);
            var translatedAmount = TranslateAmount(EntryAmount.Text, previous, _account.Currency);
            EntryDate.Text = translatedDate;
            EntryAmount.Text = translatedAmount;
            _baseline = _baseline with { Date = TranslateDate(_baseline.Date, previous) };
            if (_prefilledSnapshot is { } snap)
                _prefilledSnapshot = snap with
                {
                    Date = TranslateDate(snap.Date, previous),
                    Amount = TranslateAmount(snap.Amount, previous, _account.Currency)
                };
        }
        _inputCulture = L.FormatCulture;
        ErrorText.Text = string.Empty;
        RefreshLabels();
    }

    internal void RefreshSuggestions()
    {
        if (_account is null) return;
        var current = ReadFields();
        var wasUntouchedPrefill = _prefilledSnapshot is { } snap && current == snap;
        SetFields(current, keepSelection: true);
        if (wasUntouchedPrefill) _prefilledSnapshot = ReadFields();
    }

    /// <summary>
    /// BankPerfect-style single-click prefill into the quick-entry bar.
    /// Never writes financial data, never copies identifiers/links/reconciliation states,
    /// and never overwrites a user-edited draft in progress.
    /// </summary>
    internal void PrefillFromRow(LedgerRow? row)
    {
        if (_suppressPrefillCount > 0 || _staging || !IsEnabled || _model is not { IsDemo: false } || _account is null)
            return;

        if (row is null)
        {
            if (_prefilledFrom.HasValue && !HasCurrentDraft())
                ResetToBlank();
            return;
        }

        if (row.Transaction.AccountId != _account.Id || row.Transaction.IsDeleted)
            return;

        if (HasCurrentDraft())
        {
            SetNotice(L.Get("QuickEntry.ProtectedDraft"));
            return;
        }

        if (row.TransferId.HasValue || row.IsSplit)
        {
            ResetToBlank();
            SetNotice(L.Get("QuickEntry.ComplexNotPrefilled"));
            return;
        }

        var tx = row.Transaction;
        _inputCulture = L.FormatCulture;
        var entry = new TransactionEntry(
            tx.Date.ToString(L.DatePattern, _inputCulture),
            tx.Direction == TransactionDirection.Debit ? 0 : 1,
            tx.Amount.ToString($"F{_account.Currency.DecimalPlaces}", _inputCulture),
            string.Empty,
            tx.PaymentMode ?? string.Empty,
            tx.Payee.Name,
            tx.Category.Name,
            tx.Category.Subcategory ?? string.Empty);

        _baseline = BlankEntry();
        SetFields(entry, keepSelection: false);
        _prefilledFrom = tx.Id;
        _prefilledSnapshot = ReadFields();

        var missingRef = false;
        if (!string.IsNullOrEmpty(tx.Category.Subcategory) && !EntrySubcategory.IsEnabled)
            missingRef = true;
        SetNotice(missingRef ? L.Get("QuickEntry.PrefilledWithMissingSubcategory") : string.Empty);
    }

    internal void ResetToBlank()
    {
        _prefilledFrom = null;
        _prefilledSnapshot = null;
        _inputCulture = L.FormatCulture;
        _baseline = BlankEntry();
        SetFields(_baseline, keepSelection: false);
        SetNotice(string.Empty);
    }

    private void SetNotice(string message)
    {
        _noticeMessage = message;
        RefreshLabels();
    }

    private void ModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(MainViewModel.SelectedAccount) or nameof(MainViewModel.PendingReconciliations))) return;
        if (Dispatcher.CheckAccess()) RefreshContext();
        else Dispatcher.BeginInvoke(RefreshContext);
    }

    private void RefreshContext()
    {
        var selected = _model is { IsDemo: false } ? _model.SelectedAccount?.Account : null;
        IsEnabled = selected is { IsArchived: false } && _model!.PendingReconciliations.IsEmpty;
        if (selected?.Id == _account?.Id)
        {
            _account = selected;
            RefreshLabels();
            return;
        }

        if (_account is not null && HasCurrentDraft())
            _buffers[_account.Id] = new(ReadFields(), _baseline, _inputCulture);
        _account = selected;
        _inputCulture = L.FormatCulture;
        _baseline = BlankEntry();
        _prefilledFrom = null;
        _prefilledSnapshot = null;
        _noticeMessage = string.Empty;
        var next = _baseline;
        if (selected is not null && _buffers.Remove(selected.Id, out var buffer))
        {
            _baseline = buffer.Baseline with { Date = TranslateDate(buffer.Baseline.Date, buffer.Culture) };
            next = buffer.Fields with
            {
                Date = TranslateDate(buffer.Fields.Date, buffer.Culture),
                Amount = TranslateAmount(buffer.Fields.Amount, buffer.Culture, selected.Currency)
            };
        }
        SetFields(next);
        RefreshLabels();
    }

    private void RefreshLabels()
    {
        AmountCaption.Text = _account is null ? L.Get("QuickEntry.Amount") : L.Format("QuickEntry.NativeAmount", _account.Currency.Code);
        var parts = new List<string>(2);
        if (_buffers.Count > 0) parts.Add(L.Format("QuickEntry.OtherAccounts", _buffers.Count));
        if (_noticeMessage.Length > 0) parts.Add(_noticeMessage);
        Notice.Visibility = parts.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        Notice.Text = string.Join(" · ", parts);
    }

    private static TransactionEntry BlankEntry() => new(DateOnly.FromDateTime(DateTime.Today).ToString(L.DatePattern, L.FormatCulture),
        0, "", "", "", "", "", "");

    private static string TranslateDate(string text, CultureInfo previous) =>
        previous.Name != L.FormatCulture.Name && DateOnly.TryParseExact(text.Trim(), TransactionEntry.DatePattern(previous),
            previous, DateTimeStyles.None, out var date) ? date.ToString(L.DatePattern, L.FormatCulture) : text;

    private static string TranslateAmount(string text, CultureInfo previous, Currency currency)
    {
        if (previous.Name == L.FormatCulture.Name || string.IsNullOrWhiteSpace(text)) return text;
        var oldSeparator = previous.NumberFormat.NumberDecimalSeparator;
        var newSeparator = L.FormatCulture.NumberFormat.NumberDecimalSeparator;
        if (oldSeparator == newSeparator) return text;
        return decimal.TryParse(text.Trim(), NumberStyles.AllowDecimalPoint, previous, out var amount)
            ? amount.ToString($"F{currency.DecimalPlaces}", L.FormatCulture)
            : text;
    }

    private TransactionEntry ReadFields() => new(EntryDate.Text, EntryDirection.SelectedIndex, EntryAmount.Text,
        "", EntryMode.Text, EntryPayee.Text, EntryCategory.Text, EntrySubcategory.Text);

    private void SetFields(TransactionEntry fields, bool keepSelection = false)
    {
        var catalog = _model is { IsDemo: false } ? _model : null;
        EntryMode.SetReferences(catalog?.PaymentMethods.Select(item => new EntryReference(item.Id, item.Name)) ?? [], fields.PaymentMode, keepSelection);
        EntryPayee.SetReferences(catalog?.Payees.Select(item => new EntryReference(item.Id, item.Name)) ?? [], fields.Payee, keepSelection);
        _categories.Reset(catalog?.Categories ?? [], fields.Category, fields.Subcategory, keepSelection);
        EntryDate.Text = fields.Date;
        EntryDirection.SelectedIndex = fields.Direction;
        EntryAmount.Text = fields.Amount;
        ErrorText.Text = string.Empty;
    }

    private void AmountCalculator_Click(object sender, RoutedEventArgs e)
    {
        var calculator = new CalculatorWindow(EntryAmount.Text, value =>
        {
            EntryAmount.Text = value;
            EntryAmount.Focus();
            EntryAmount.SelectAll();
        }) { Owner = Window.GetWindow(this) };
        calculator.ShowDialog();
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        if (!IsEnabled) return;
        if (HasCurrentDraft() && MonetaDialog.Show(Window.GetWindow(this), L.Get("QuickEntry.DiscardEntry"),
                L.Get("QuickEntry.Name"), DialogButtons.YesNo, DialogKind.Question) != DialogChoice.Yes)
            return;
        ResetToBlank();
        EntryDate.Focus();
    }

    private void Entry_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.None || e.Key is not (Key.Enter or Key.Escape) ||
            EntryCalendar.IsOpen || (e.Key == Key.Enter && EntryCalendar.IsKeyboardFocusWithin) ||
            EntryMode.IsCompleting || EntryPayee.IsCompleting || EntryCategory.IsCompleting ||
            EntrySubcategory.IsCompleting || EntryDirection.IsDropDownOpen) return;
        e.Handled = true;
        if (e.IsRepeat) return;
        if (e.Key == Key.Enter) Stage();
        else if (HasCurrentDraft())
        {
            if (MonetaDialog.Show(Window.GetWindow(this), L.Get("QuickEntry.DiscardEntry"),
                    L.Get("QuickEntry.Name"), DialogButtons.YesNo, DialogKind.Question) == DialogChoice.Yes)
                ResetToBlank();
        }
        else if (_prefilledFrom.HasValue || _noticeMessage.Length > 0)
        {
            ResetToBlank();
        }
    }

    private void Stage_Click(object sender, RoutedEventArgs e) => Stage();

    private void Stage()
    {
        if (_staging || !IsEnabled || _model is null || _account is null || _model.SelectedAccountId != _account.Id) return;
        var fields = ReadFields();
        // Allow voluntary identical duplication when prefilled from an existing ledger row.
        if (_prefilledFrom is null && fields == _baseline) return;
        _staging = true;
        try
        {
            var draft = fields.CreateQuickDraft(_account.Currency, _inputCulture, L.Culture);
            // Apply automatic categorization rules only on fresh entries (never overwrite a manual
            // choice or a category intentionally prefilled from a BankPerfect single-click row).
            if (_prefilledFrom is null && !_model.IsDemo && _model.CategoryRules.Count > 0)
            {
                var doc = _model.CaptureDocument();
                var match = _model.MatchRule(new RuleCandidate(
                    _account.Id, _account.Currency.Code, draft.Direction,
                    ExactMoney.ToMinorUnits(draft.Amount, _account.Currency),
                    draft.PayeeName, draft.Label, draft.PaymentMode));
                if (match is not null)
                    draft = RuleEngine.ApplyToDraft(draft, match, doc);
            }
            var preference = _model.IsDemo || _isProtected ? null : CheckNumberingSettings.Get(_model.DocumentId, _account.Id);
            if (preference is { Enabled: true } check && fields.Notes.Length == 0 &&
                CheckNumberingSettings.MatchesMethod(fields.PaymentMode, check.PaymentMethod))
                draft = draft with { Notes = CheckNumbering.Format(_model.NextCheckNumber(_account.Id, check.StartNumber)) };
            using (SuppressPrefill())
                _model.AddTransaction(draft);
            _prefilledFrom = null;
            _prefilledSnapshot = null;
            _noticeMessage = string.Empty;
            _baseline = BlankEntry() with { Date = fields.Date, Direction = fields.Direction };
            SetFields(_baseline);
            RefreshLabels();
            EntryMode.Focus();
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or DocumentException or OverflowException)
        {
            ErrorText.Text = L.Get("Common.TheDraftCouldNotBeValidatedYourFields") + error.Message;
        }
        finally { _staging = false; }
    }

    internal QuickEntryDraftState? CaptureDraftState()
    {
        var otherBuffers = _buffers.Count == 0
            ? null
            : _buffers.Select(pair =>
            {
                var accCurrency = _model?.Accounts.FirstOrDefault(a => a.Account.Id == pair.Key)?.Account.Currency;
                var dateText = TranslateDate(pair.Value.Fields.Date, pair.Value.Culture);
                var amountText = accCurrency is not null
                    ? TranslateAmount(pair.Value.Fields.Amount, pair.Value.Culture, accCurrency)
                    : pair.Value.Fields.Amount;
                return new QuickEntryDraftState(
                    dateText,
                    pair.Value.Fields.Payee,
                    pair.Value.Fields.Category,
                    pair.Value.Fields.Subcategory,
                    pair.Value.Fields.PaymentMode,
                    amountText,
                    pair.Value.Fields.Notes,
                    pair.Value.Fields.Direction == 1,
                    pair.Key);
            }).ToArray();

        if (_account is not null && HasCurrentDraft())
        {
            var fields = ReadFields();
            return new QuickEntryDraftState(
                fields.Date,
                fields.Payee,
                fields.Category,
                fields.Subcategory,
                fields.PaymentMode,
                fields.Amount,
                fields.Notes,
                fields.Direction == 1,
                _account.Id,
                otherBuffers);
        }

        if (otherBuffers is { Length: > 0 })
        {
            return new QuickEntryDraftState(null, null, null, null, null, null, null, false, null, otherBuffers);
        }

        return null;
    }

    internal void RestoreDraftState(QuickEntryDraftState? state)
    {
        if (state is null || _model is null) return;

        void ApplyEntry(QuickEntryDraftState entry)
        {
            if (entry.AccountId is not { } id) return;
            var txEntry = new TransactionEntry(
                entry.DateText ?? _baseline.Date,
                entry.IsIncome ? 1 : 0,
                entry.Amount ?? string.Empty,
                string.Empty,
                entry.Method ?? string.Empty,
                entry.Payee ?? string.Empty,
                entry.Category ?? string.Empty,
                entry.Subcategory ?? string.Empty,
                entry.Details ?? string.Empty);

            if (_account is not null && _account.Id == id)
            {
                SetFields(txEntry);
            }
            else if (_model.Accounts.Any(a => a.Account.Id == id && !a.Account.IsArchived))
            {
                _buffers[id] = new(txEntry, BlankEntry(), L.FormatCulture);
            }
        }

        if (state.OtherAccounts is { Length: > 0 } others)
        {
            foreach (var other in others) ApplyEntry(other);
        }
        if (state.AccountId is not null)
        {
            ApplyEntry(state);
        }
        RefreshLabels();
    }

    internal void ClearSensitiveState()
    {
        _buffers.Clear();
        _prefilledFrom = null;
        _prefilledSnapshot = null;
        _noticeMessage = string.Empty;
        _account = null;
        _model = null;
        EntryMode.ItemsSource = null;
        EntryPayee.ItemsSource = null;
        EntryCategory.ItemsSource = null;
        EntrySubcategory.ItemsSource = null;
        SetFields(_baseline = BlankEntry());
        ErrorText.Text = string.Empty;
    }
}
