using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Moneta.Core;
using Moneta.Core.Presentation;

namespace Moneta.App;

public partial class TransactionWindow : Window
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
    private bool _submitting;

    internal bool CollectOnly { get; init; }
    internal TransactionDraft? Collected { get; private set; }

    public TransactionWindow(MainViewModel model, Transaction? editing = null)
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
        _accountId = account.Id;
        _currency = account.Currency;
        _editingId = editing?.Id;
        _editingRevision = editing?.Revision ?? 0;
        _documentId = model.DocumentId;
        _checkPreference = CheckNumberingSettings.Get(_documentId, _accountId);

        InitializeComponent();
        Title = editing is null ? L.Get("Common.NewTransaction") : L.Get("TransactionWindow.ChangeTheTransaction");
        Heading.Text = Title;
        TransactionAccount.Text = account.Name;
        NativeCurrency.Text = _currency.Code;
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
        Loaded += (_, _) =>
        {
            EntryDate.Focus();
            EntryDate.SelectAll();
        };
    }

    private void PaymentMode_TextChanged(object? sender, EventArgs e)
    {
        if (_checkPreference is not { Enabled: true } preference) return;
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
            var draft = new TransactionEntry(EntryDate.Text, EntryDirection.SelectedIndex, EntryAmount.Text,
                EntryLabel.Text, EntryPaymentMode.Text, EntryPayee.Text, EntryCategory.Text, EntrySubcategory.Text,
                EntryNotes.Text).CreateDraft(_currency, DisplayCulture);
            if (_model.SelectedAccountId != _accountId)
                throw new InvalidOperationException(L.Get("ReconciliationWindow.TheSelectedAccountHasChangedCloseThisWindow"));
            if (_checkPreference is { Enabled: true } check && CheckNumbering.TryParse(EntryNotes.Text, out var checkNumber) &&
                _model.IsCheckNumberUsed(_accountId, checkNumber, _editingId))
                throw new ArgumentException(L.Format("CheckNumbering.DuplicateNumber", checkNumber));
            if (CollectOnly) Collected = draft;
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

}
