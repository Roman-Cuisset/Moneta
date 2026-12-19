using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Moneta.Core;
using Moneta.Core.Presentation;

namespace Moneta.App;

public partial class AccountWindow : Window
{
    private readonly MainViewModel _model;
    private readonly Account? _editing;
    private readonly AccountUsage? _usage;
    private readonly string? _currencyBlocker;
    private readonly string? _openingBlocker;
    private bool _ready;

    public AccountWindow(MainViewModel model, Account? editing = null)
        : this(model, editing, unvalidatedEntry: false) { }

    internal AccountWindow(MainViewModel model, Account? editing, bool unvalidatedEntry)
    {
        _model = model;
        _editing = editing;
        InitializeComponent();
        DataContext = model;
        NativeCurrency.ItemsSource = model.CurrencyChoicesForNewUse(editing?.Currency);
        NativeCurrency.SelectedIndex = 0;
        Title = model.IsDemo ? L.Get("AccountWindow.AddADemoAccount") : L.Get("Common.AddAccount");
        Heading.Text = Title;
        ModeNotice.Text = model.IsDemo
            ? L.Get("AccountWindow.InMemoryOnlyThisAccountWillDisappearUpon")
            : L.Get("AccountWindow.TheAccountWillBeAddedToTheDocument");
        ConfirmAccount.Content = model.IsDemo ? L.Get("AccountWindow.AddInMemory") : L.Get("AccountWindow.AddToDocument");
        if (model.IsDemo) BankFields.Visibility = Visibility.Collapsed;
        if (editing is not null)
        {
            _usage = model.DescribeAccount(editing.Id);
            Heading.Text = Title = L.Get("Common.AccountProperties");
            ConfirmAccount.Content = L.Get("Common.Apply");
            ModeNotice.Text = L.Get("AccountManagement.EditNotice");
            AccountName.Text = editing.Name;
            AccountType.Text = editing.Type ?? string.Empty;
            NativeCurrency.SelectedItem = editing.Currency;
            _currencyBlocker = editing.IsArchived ? L.Get("AccountManagement.ReactivateToEdit")
                : unvalidatedEntry ? L.Get("AccountManagement.QuickEntryLock") : _usage.CurrencyBlocker;
            _openingBlocker = editing.IsArchived ? L.Get("AccountManagement.ReactivateToEdit") : _usage.OpeningBlocker;
            NativeCurrency.IsEnabled = _currencyBlocker is null;
            OpeningBalance.Text = MoneyInput.FormatForEdit(editing.OpeningBalance, editing.Currency.DecimalPlaces);
            OpeningBalance.IsReadOnly = _openingBlocker is not null;
            CurrentOpening.Text = L.Format("AccountManagement.CurrentOpening", MoneyFormatter.Format(editing.OpeningBalance, editing.Currency));
            CurrentOpening.Visibility = Visibility.Visible;
            BankName.Text = editing.BankName ?? string.Empty;
            BankReference.Text = editing.BankReference ?? string.Empty;
            Holder.Text = editing.Holder ?? string.Empty;
            Notes.Text = editing.Notes ?? string.Empty;
        }
        _ready = true;
        UpdateMonetaryNotice();
        OpeningBalance.TextChanged += (_, _) => UpdateOpeningDelta();
        AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler((_, _) => ErrorText.Text = string.Empty));
        Loaded += (_, _) =>
        {
            AccountName.Focus();
        };
    }

    private void NativeCurrency_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready) return;
        if (_editing is { } account)
            OpeningBalance.Text = Equals(NativeCurrency.SelectedItem, account.Currency)
                ? MoneyInput.FormatForEdit(account.OpeningBalance, account.Currency.DecimalPlaces) : string.Empty;
        UpdateMonetaryNotice();
        UpdateOpeningDelta();
    }

    private void UpdateOpeningDelta()
    {
        OpeningDelta.Visibility = Visibility.Collapsed;
        if (_editing is not { } account || !Equals(NativeCurrency.SelectedItem, account.Currency))
            return;

        try
        {
            var amount = MoneyInput.ParseLocalized(OpeningBalance.Text, account.Currency, allowNegative: true);
            if (amount == account.OpeningBalance) return;
            OpeningDelta.Text = L.Format("AccountManagement.OpeningDelta",
                MoneyFormatter.Format(amount - account.OpeningBalance, account.Currency));
            OpeningDelta.Visibility = Visibility.Visible;
        }
        catch (ArgumentException)
        {
            // The form validates the amount when submitted.
        }
    }

    private void UpdateMonetaryNotice()
    {
        if (NativeCurrency.SelectedItem is not Currency currency) return;
        OpeningLabel.Content = L.Format("AccountManagement.OpeningWithCurrency", currency.Code);
        var notice = _editing is { } account && account.Currency != currency
            ? L.Get("AccountManagement.ExplicitOpening")
            : string.Join("\n", new[] { _currencyBlocker, _openingBlocker }.OfType<string>().Distinct());
        MonetaryNotice.Text = notice;
        MonetaryNotice.Visibility = notice.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Add_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var input = new AccountProperties(AccountName.Text, AccountType.Text, Notes.Text, BankName.Text, BankReference.Text, Holder.Text);
            if (NativeCurrency.SelectedItem is not Currency currency) throw new ArgumentException(L.Get("AccountWindow.ChooseANativeCurrency"));
            if (_editing is { } account)
            {
                var amount = OpeningBalance.IsReadOnly ? account.OpeningBalance
                    : MoneyInput.ParseLocalized(OpeningBalance.Text, currency, allowNegative: true);
                var currencyChanged = account.Currency != currency;
                var oldAmount = MoneyFormatter.Format(account.OpeningBalance, account.Currency);
                var newAmount = MoneyFormatter.Format(amount, currency);
                var confirmation = currencyChanged ? L.Format("AccountManagement.ConfirmCurrency", oldAmount, newAmount)
                    : amount != account.OpeningBalance && (_usage!.History.HasLedger || _usage.DraftEntries != 0)
                    ? L.Format("AccountManagement.ConfirmOpening", oldAmount, newAmount,
                        MoneyFormatter.Format(amount - account.OpeningBalance, currency))
                    : null;
                if (confirmation is not null && MonetaDialog.Show(this, confirmation, Title,
                    DialogButtons.ConfirmCancel, DialogKind.Confirmation) != DialogChoice.Confirm) return;
                _model.EditAccount(account.Id, input, currency, amount);
            }
            else
            {
                var amount = MoneyInput.ParseLocalized(OpeningBalance.Text, currency, allowNegative: true);
                if (_model.IsDemo) _model.AddDemoAccount(input.Name, currency, input.Type, amount, input.Notes);
                else _model.AddAccount(input, currency, amount);
            }
            DialogResult = true;
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or DocumentException or OverflowException)
        {
            ErrorText.Text = error.Message;
        }
    }
}
