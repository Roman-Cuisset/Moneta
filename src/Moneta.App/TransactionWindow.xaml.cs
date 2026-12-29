using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Moneta.Core;
using Moneta.Core.Presentation;

namespace Moneta.App;

public partial class TransactionWindow : Window, IRecoverableModal
{
    private static CultureInfo DisplayCulture => L.FormatCulture;
    private readonly MainViewModel _model;
    private readonly Guid _accountId;
    private readonly Currency _currency;
    private readonly Guid? _editingId;
    private readonly long _editingRevision;
    private readonly Guid _documentId;
    private readonly CheckNumberingPreference? _checkPreference;
    private string? _autoCheckText;
    private string? _autoRuleCategory;
    private string? _autoRuleSubcategory;
    private string? _autoRulePayee;
    private string? _autoRuleMethod;
    private bool _manualCategory;
    private bool _manualSubcategory;
    private bool _manualPayee;
    private bool _manualMethod;
    private bool _applyingRule;
    private bool _submitting;

    private readonly DocumentWorkspace? _workspace;
    private readonly AttachmentTempManager? _attachmentTemps;
    private readonly ExtraEntry _extraEntry;
    private bool _templateMode;
    private Guid? _templateId;
    internal bool CollectOnly { get; init; }
    internal TransactionDraft? Collected { get; private set; }

    public TransactionWindow(MainViewModel model, Transaction? editing = null,
        DocumentWorkspace? workspace = null, AttachmentTempManager? attachmentTemps = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (model.IsDemo)
            throw new InvalidOperationException(L.Get("TransactionWindow.SeizureOfTransactionsIsNotAvailableInThe"));
        var account = model.SelectedAccount?.Account
            ?? throw new InvalidOperationException(L.Get("TransactionWindow.SelectAnAccountToEnterATransaction"));
        if (account.IsArchived)
            throw new InvalidOperationException(L.Get("TransactionWindow.AnArchivedAccountCannotReceiveChanges"));
        if (editing is not null && (editing.AccountId != account.Id || editing.IsDeleted))
            throw new ArgumentException(L.Get("TransactionWindow.TheTransactionToBeModifiedMustBelongTo"), nameof(editing));
        if (editing?.Valuation is not null)
            throw new ArgumentException(L.Get("TransactionWindow.TheModificationOfAValuationTransactionIsNot"), nameof(editing));

        _model = model;
        _workspace = workspace;
        _attachmentTemps = attachmentTemps;
        _accountId = account.Id;
        _currency = account.Currency;
        _editingId = editing?.Id;
        _editingRevision = editing?.Revision ?? 0;
        _documentId = model.DocumentId;
        _checkPreference = _workspace?.IsProtected == true ? null : CheckNumberingSettings.Get(_documentId, _accountId);

        InitializeComponent();
        _extraEntry = new(ExtraInputs, model.ExtraFieldDefinitions);
        ExtraSection.Visibility = model.ExtraFieldDefinitions.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        _extraEntry.Load(editing?.ExtraValues);
        Title = editing is null ? L.Get("Common.NewTransaction") : L.Get("TransactionWindow.ChangeTheTransaction");
        Heading.Text = Title;
        TransactionAccount.Text = account.Name;
        NativeCurrency.Text = _currency.Code;
        UpdateAttachmentsButton();
        AmountHint.Text = L.Format("TransactionWindow.AmountIn0WithoutSignTheMeaningIndicates", (_currency.Code))
            + L.Format("TransactionWindow.Accuracy0DecimalsWithoutRoundingZeroIsAllowed", (_currency.DecimalPlaces));
        EntryDate.Text = (editing?.Date ?? DateOnly.FromDateTime(DateTime.Today)).ToString(L.DatePattern, DisplayCulture);
        EntryAmount.Text = MoneyInput.FormatForEdit(editing?.Amount ?? 0m, _currency.DecimalPlaces);
        EntryDirection.SelectedIndex = editing?.Direction switch
        {
            null or TransactionDirection.Debit => 0,
            TransactionDirection.Credit => 1,
            _ => -1
        };
        EntryLabel.Text = editing?.Label ?? string.Empty;
        EntryNotes.Text = editing?.Details ?? string.Empty;
        EntryPaymentMode.SetReferences(model.PaymentMethods.Select(item => new EntryReference(item.Id, item.Name)), editing?.PaymentMode ?? string.Empty);
        EntryPayee.SetReferences(model.Payees.Select(item => new EntryReference(item.Id, item.Name)), editing?.Payee.Name ?? string.Empty);
        new EntryCategories(EntryCategory, EntrySubcategory)
            .Reset(model.Categories, editing?.Category.Name ?? string.Empty, editing?.Category.Subcategory ?? string.Empty);
        EntryPaymentMode.EntryTextChanged += PaymentMode_TextChanged;
        if (_editingId is null && !_model.IsDemo && _model.CategoryRules.Count > 0)
        {
            EntryPayee.EntryTextChanged += RuleInput_Changed;
            EntryPaymentMode.EntryTextChanged += RuleInput_Changed;
            EntryLabel.TextChanged += RuleInput_Changed;
            EntryAmount.TextChanged += RuleInput_Changed;
            EntryDirection.SelectionChanged += RuleInput_Changed;
            EntryCategory.EntryTextChanged += ManualCategory_Changed;
            EntrySubcategory.EntryTextChanged += ManualSubcategory_Changed;
            EntryPayee.EntryTextChanged += ManualPayee_Changed;
            EntryPaymentMode.EntryTextChanged += ManualMethod_Changed;
        }
        Loaded += (_, _) =>
        {
            EntryDate.Focus();
            EntryDate.SelectAll();
        };
    }

    internal void Prefill(TransactionDraft draft, bool includeAmount)
    {
        _applyingRule = true;
        try
        {
            EntryDate.Text = draft.Date.ToString(L.DatePattern, DisplayCulture);
            EntryDirection.SelectedIndex = draft.Direction == TransactionDirection.Credit ? 1 : 0;
            EntryAmount.Text = includeAmount ? MoneyInput.FormatForEdit(draft.Amount, _currency.DecimalPlaces) : string.Empty;
            EntryLabel.Text = draft.Label;
            EntryPayee.Text = draft.PayeeName ?? string.Empty;
            EntryPaymentMode.Text = draft.PaymentMode ?? string.Empty;
            EntryCategory.Text = draft.CategoryName ?? string.Empty;
            EntrySubcategory.Text = draft.SubcategoryName ?? string.Empty;
            EntryNotes.Text = draft.Notes ?? string.Empty;
            _extraEntry.Load(draft.ExtraValues);
            _manualCategory = _manualSubcategory = _manualPayee = _manualMethod = true;
        }
        finally { _applyingRule = false; }
    }

    internal void EditExtraFields()
    {
        ExtraSection.IsExpanded = true;
        Loaded += (_, _) => Dispatcher.InvokeAsync(() =>
        {
            if (!IsVisible || !ExtraSection.IsExpanded) return;
            ExtraInputs.Children.OfType<CheckBox>().FirstOrDefault()?.Focus();
            var top = ExtraSection.TranslatePoint(new Point(0, 0), EntryScroller).Y;
            EntryScroller.ScrollToVerticalOffset(EntryScroller.VerticalOffset + top);
        }, System.Windows.Threading.DispatcherPriority.ContextIdle);
    }

    internal void ConfigureTemplate(Guid? id)
    {
        _templateMode = true;
        _templateId = id;
        Title = Heading.Text = L.Get("Advanced.Template");
        EntryAmount.Clear();
    }

    private void ManualCategory_Changed(object? sender, EventArgs e)
    {
        if (!_applyingRule && EntryCategory.Text != _autoRuleCategory) _manualCategory = true;
    }

    private void ManualSubcategory_Changed(object? sender, EventArgs e)
    {
        if (!_applyingRule && EntrySubcategory.Text != _autoRuleSubcategory) _manualSubcategory = true;
    }

    private void ManualPayee_Changed(object? sender, EventArgs e)
    {
        if (!_applyingRule && EntryPayee.Text != _autoRulePayee) _manualPayee = true;
    }

    private void ManualMethod_Changed(object? sender, EventArgs e)
    {
        if (!_applyingRule && EntryPaymentMode.Text != _autoRuleMethod) _manualMethod = true;
    }

    private void RuleInput_Changed(object? sender, EventArgs e)
    {
        if (_applyingRule || _templateMode || _editingId is not null || _model.IsDemo || _model.CategoryRules.Count == 0)
            return;

        long amountMinor = 0;
        if (!string.IsNullOrWhiteSpace(EntryAmount.Text))
        {
            try { amountMinor = ExactMoney.ToMinorUnits(MoneyInput.ParseLocalized(EntryAmount.Text, _currency), _currency); }
            catch (Exception error) when (error is ArgumentException or OverflowException) { amountMinor = 0; }
        }

        var direction = EntryDirection.SelectedIndex == 1 ? TransactionDirection.Credit : TransactionDirection.Debit;
        var candidate = new RuleCandidate(
            _accountId,
            _currency.Code,
            direction,
            amountMinor,
            EntryPayee.Text,
            EntryLabel.Text,
            EntryPaymentMode.Text);

        var match = _model.MatchRule(candidate);
        if (match is null) return;

        var doc = _model.CaptureDocument();
        _applyingRule = true;
        try
        {
            if (!_manualCategory && (string.IsNullOrWhiteSpace(EntryCategory.Text) || EntryCategory.Text == _autoRuleCategory) &&
                match.CategoryId is { } catId && doc.Categories.FirstOrDefault(c => c.Id == catId) is { } cat)
            {
                _autoRuleCategory = cat.Name;
                EntryCategory.Text = cat.Name;
                if (!_manualSubcategory && (string.IsNullOrWhiteSpace(EntrySubcategory.Text) || EntrySubcategory.Text == _autoRuleSubcategory))
                {
                    var subName = match.SubcategoryId is { } subId ? doc.Categories.FirstOrDefault(c => c.Id == subId)?.Name : null;
                    _autoRuleSubcategory = subName;
                    EntrySubcategory.Text = subName ?? string.Empty;
                }
            }
            if (!_manualPayee && (string.IsNullOrWhiteSpace(EntryPayee.Text) || EntryPayee.Text == _autoRulePayee) &&
                match.PayeeId is { } pId && doc.Payees.FirstOrDefault(p => p.Id == pId) is { } payee)
            {
                _autoRulePayee = payee.Name;
                EntryPayee.Text = payee.Name;
            }
            if (!_manualMethod && (string.IsNullOrWhiteSpace(EntryPaymentMode.Text) || EntryPaymentMode.Text == _autoRuleMethod) &&
                match.PaymentMethodId is { } mId && doc.PaymentMethods.FirstOrDefault(m => m.Id == mId) is { } method)
            {
                _autoRuleMethod = method.Name;
                EntryPaymentMode.Text = method.Name;
            }
        }
        finally
        {
            _applyingRule = false;
        }
    }

    private void PaymentMode_TextChanged(object? sender, EventArgs e)
    {
        if (_templateMode || _applyingRule || _checkPreference is not { Enabled: true } preference) return;
        if (!CheckNumberingSettings.MatchesMethod(EntryPaymentMode.Text, preference.PaymentMethod))
        {
            if (_autoCheckText is not null && EntryNotes.Text == _autoCheckText)
            {
                EntryNotes.Text = string.Empty;
                _autoCheckText = null;
            }
            return;
        }
        if (_editingId is not null) return;
        if (EntryNotes.Text.Length > 0 && EntryNotes.Text != _autoCheckText) return;
        try
        {
            var text = CheckNumbering.Format(_model.NextCheckNumber(_accountId, preference.StartNumber));
            if (EntryNotes.Text == text) return;
            _autoCheckText = text;
            EntryNotes.Text = text;
        }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException or OverflowException)
        {
            ErrorText.Text = error.Message;
        }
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

    private void Confirm_Click(object sender, RoutedEventArgs e)
    {
        if (_submitting)
            return;
        _submitting = true;
        ConfirmTransaction.IsEnabled = false;
        ErrorText.Text = string.Empty;
        var staged = false;
        try
        {
            var includeAmount = !_templateMode || !string.IsNullOrWhiteSpace(EntryAmount.Text);
            var draft = new TransactionEntry(EntryDate.Text, EntryDirection.SelectedIndex, includeAmount ? EntryAmount.Text : "0",
                EntryLabel.Text, EntryPaymentMode.Text, EntryPayee.Text, EntryCategory.Text, EntrySubcategory.Text,
                EntryNotes.Text).CreateDraft(_currency, DisplayCulture) with { ExtraValues = _extraEntry.Read(), ReplacesExtraValues = true };
            if (_model.SelectedAccountId != _accountId)
                throw new InvalidOperationException(L.Get("ReconciliationWindow.TheSelectedAccountHasChangedCloseThisWindow"));
            if (!_templateMode && _checkPreference is { Enabled: true } check && CheckNumbering.TryParse(EntryNotes.Text, out var checkNumber) &&
                _model.IsCheckNumberUsed(_accountId, checkNumber, _editingId))
                throw new ArgumentException(L.Format("CheckNumbering.DuplicateNumber", checkNumber));
            if (_templateMode) _model.SavePayeeTemplate(_templateId, draft, includeAmount);
            else if (CollectOnly) Collected = draft;
            else if (_editingId is { } id)
            {
                var previous = _model.Rows.FirstOrDefault(row => row.Transaction.Id == id)?.Transaction;
                if (previous is { Status: ReconciliationStatus.Marked } &&
                    (previous.Date != draft.Date || previous.Amount != draft.Amount || previous.Direction != draft.Direction) &&
                    MonetaDialog.Show(this,
                        L.Get("TransactionWindow.ThisTransactionIsMarkedItsDateAmountOr"),
                        L.Get("TransactionWindow.MonetaCorrectAClearedTransaction"), DialogButtons.YesNo,
                        DialogKind.Question) != DialogChoice.Yes) return;
                _model.EditTransaction(id, _editingRevision, draft);
            }
            else
                _model.AddTransaction(draft);
            staged = true;
            DialogResult = true;
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or DocumentException or OverflowException)
        {
            ErrorText.Text = L.Get("Common.TheDraftCouldNotBeValidatedYourFields") + error.Message;
            ErrorText.BringIntoView();
        }
        finally
        {
            if (!staged)
            {
                _submitting = false;
                ConfirmTransaction.IsEnabled = true;
            }
        }
    }

    private void UpdateAttachmentsButton()
    {
        if (_workspace is null || _attachmentTemps is null || _editingId is null || _workspace.IsLocked)
        {
            AttachmentsButton.Visibility = Visibility.Collapsed;
            return;
        }
        AttachmentsButton.Visibility = Visibility.Visible;
        var count = _workspace.GetAttachmentCount(_editingId.Value);
        AttachmentsButton.Content = count > 0
            ? L.Format("Attachments.ButtonCount", count)
            : L.Get("Attachments.ShortButton");
    }

    private void Attachments_Click(object sender, RoutedEventArgs e)
    {
        if (_workspace is null || _attachmentTemps is null || _editingId is null || _workspace.IsLocked) return;
        var summary = $"{EntryLabel.Text.Trim()} · {EntryDate.Text.Trim()}";
        new AttachmentsWindow(_workspace, _attachmentTemps, _editingId.Value, summary, readOnly: false) { Owner = this }.ShowDialog();
        UpdateAttachmentsButton();
    }

    public ModalDraftState? CaptureDraftState()
    {
        if (CollectOnly || _submitting) return null;
        var state = new ModalDraftState(
            ModalDraftState.TransactionKind,
            _editingId,
            new Dictionary<string, string?>
            {
                ["accountId"] = _accountId.ToString("D"),
                ["editingRevision"] = _editingRevision.ToString(CultureInfo.InvariantCulture),
                ["date"] = EntryDate.Text,
                ["direction"] = EntryDirection.SelectedIndex.ToString(CultureInfo.InvariantCulture),
                ["amount"] = EntryAmount.Text,
                ["label"] = EntryLabel.Text,
                ["notes"] = EntryNotes.Text,
                ["mode"] = EntryPaymentMode.Text,
                ["payee"] = EntryPayee.Text,
                ["category"] = EntryCategory.Text,
                ["subcategory"] = EntrySubcategory.Text,
                ["extraExpanded"] = ExtraSection.IsExpanded ? "1" : null,
                ["template"] = _templateMode ? "1" : null,
                ["templateId"] = _templateId?.ToString("D")
            });
        _extraEntry.Capture(state.Fields);
        return state;
    }

    public void RestoreDraftState(ModalDraftState state)
    {
        if (state.Kind != ModalDraftState.TransactionKind) return;
        var f = state.Fields;
        _applyingRule = true;
        try
        {
            if (f.GetValueOrDefault("template") == "1")
                ConfigureTemplate(Guid.TryParse(f.GetValueOrDefault("templateId"), out var templateId) ? templateId : null);
            if (f.TryGetValue("date", out var d) && d is not null) EntryDate.Text = d;
            if (f.TryGetValue("direction", out var dir) && int.TryParse(dir, NumberStyles.Integer, CultureInfo.InvariantCulture, out var di) && di is 0 or 1)
                EntryDirection.SelectedIndex = di;
            if (f.TryGetValue("amount", out var a) && a is not null) EntryAmount.Text = a;
            if (f.TryGetValue("label", out var l) && l is not null) EntryLabel.Text = l;
            if (f.TryGetValue("notes", out var n) && n is not null) EntryNotes.Text = n;
            if (f.TryGetValue("mode", out var m) && m is not null) EntryPaymentMode.Text = m;
            if (f.TryGetValue("payee", out var p) && p is not null) EntryPayee.Text = p;
            if (f.TryGetValue("category", out var c) && c is not null) EntryCategory.Text = c;
            if (f.TryGetValue("subcategory", out var sc) && sc is not null) EntrySubcategory.Text = sc;
            if (f.ContainsKey("extraExpanded")) _extraEntry.Restore(f);
            if (f.GetValueOrDefault("extraExpanded") == "1") EditExtraFields();
        }
        finally { _applyingRule = false; }
    }
}
