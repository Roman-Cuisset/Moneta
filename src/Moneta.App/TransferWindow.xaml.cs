using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Moneta.Core;
using Moneta.Core.Presentation;

namespace Moneta.App;

public partial class TransferWindow : Window, IRecoverableModal
{
    private static string DefaultRateSource => L.Get("TransferWindow.DefaultRateSource");
    private static CultureInfo DisplayCulture => L.FormatCulture;
    private readonly MainViewModel _model;
    private readonly TransferDetails? _editing;
    private readonly bool _readOnly;
    private bool _ready;
    private bool _updating;
    private bool _submitting;
    private bool _sameCurrency;
    private bool _exchangeDateFollowsTransfer;
    private string _independentCredit = string.Empty;
    private decimal? _declaredRate;

    private Transaction? _conversion;

    internal void ConvertFrom(Transaction row)
    {
        _conversion = row;
        EntryDate.Text = FormatDate(row.Date);
        EntryDate.IsReadOnly = true;
        EntryReference.Text = row.Label;
        EntryNotes.Text = row.Details;
        if (row.Direction == TransactionDirection.Credit)
        {
            var other = DestinationAccount.SelectedItem;
            DestinationAccount.SelectedItem = SourceAccount.SelectedItem;
            SourceAccount.SelectedItem = other;
            DestinationAccount.IsEnabled = false;
            CreditAmount.Text = FormatAmount(row);
        }
        else
        {
            SourceAccount.IsEnabled = false;
            DebitAmount.Text = FormatAmount(row);
            DebitAmount.IsReadOnly = true;
        }
        RefreshAccounts();
    }

    public TransferWindow(MainViewModel model, TransferDetails? editing = null, bool readOnly = false)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (model.IsDemo)
            throw new InvalidOperationException(L.Get("TransferWindow.TransfersAreNotAvailableInTheDemonstration"));
        var archived = editing is not null && model.HasArchivedTransferAccount(editing);
        var consultation = editing is not null && (readOnly || archived || editing.HasReconciledLeg || !model.PendingReconciliations.IsEmpty);
        if (!consultation && !model.PendingReconciliations.IsEmpty)
            throw new InvalidOperationException(L.Get("TransferWindow.RecordTheReconciliationOrReopeningCtrlSBefore"));
        if (editing?.Value.IsDeleted == true)
            throw new ArgumentException(L.Get("TransferWindow.ACancelledTransferCannotBeChanged"), nameof(editing));
        if (readOnly && editing is null)
            throw new ArgumentException(L.Get("TransferWindow.ConsultationRequiresAnExistingTransfer"), nameof(editing));

        _model = model;
        _editing = editing;
        _readOnly = consultation;
        var accounts = model.Accounts.Where(item => consultation || !item.Account.IsArchived).ToArray();
        if (accounts.Length < 2)
            throw new InvalidOperationException(L.Get("TransferWindow.CreateAtLeastTwoActiveAccountsInThe"));

        InitializeComponent();
        Title = consultation ? L.Get("TransferWindow.SeeTheTransfer") : editing is null ? L.Get("TransferWindow.NewTransfer") : L.Get("TransferWindow.ChangeTheTransfer");
        Heading.Text = Title;
        SourceAccount.ItemsSource = accounts;
        DestinationAccount.ItemsSource = accounts;
        FeeAccount.ItemsSource = accounts;
        SourceAccount.SelectedItem = accounts.FirstOrDefault(item => item.Account.Id == (editing?.Debit.AccountId ?? model.SelectedAccountId)) ?? accounts[0];
        DestinationAccount.SelectedItem = editing is null
            ? accounts.First(item => item != SourceAccount.SelectedItem)
            : accounts.Single(item => item.Account.Id == editing.Credit.AccountId);
        FeeAccount.SelectedItem = editing?.Fee is { } fee
            ? accounts.Single(item => item.Account.Id == fee.AccountId) : null;
        SourceAccount.IsEnabled = DestinationAccount.IsEnabled = editing is null;
        EntryDate.Text = FormatDate(editing?.Value.Date ?? DateOnly.FromDateTime(DateTime.Today));
        ExchangeDate.Text = FormatDate(editing?.Value.ExchangeDate ?? editing?.Value.Date ?? DateOnly.FromDateTime(DateTime.Today));
        EntryDate.ToolTip = ExchangeDate.ToolTip = FormatDate(new DateOnly(2026, 12, 31));
        _exchangeDateFollowsTransfer = editing is null;
        RateSource.Text = editing?.Value.RateSource ?? DefaultRateSource;
        _declaredRate = editing?.Value.DeclaredRate;
        DebitAmount.Text = editing is null ? string.Empty : FormatAmount(editing.Debit);
        CreditAmount.Text = editing is null ? string.Empty : FormatAmount(editing.Credit);
        _independentCredit = CreditAmount.Text;
        HasFee.IsChecked = editing?.Fee is not null;
        HasFee.IsEnabled = editing?.Fee is null;
        FeeAmount.Text = editing?.Fee is { } existingFee ? FormatAmount(existingFee) : string.Empty;
        EntryReference.Text = editing?.Value.Reference ?? string.Empty;
        EntryNotes.Text = editing?.Value.Notes ?? string.Empty;
        AccountNotice.Text = editing is null
            ? L.Get("TransferWindow.TwoSeparateTransactionsDebitAndCreditTheirNp")
            : L.Get("TransferWindow.SourceAccountsRecipientAndExistingFixedFeesTo");
        _ready = true;
        RefreshAccounts();
        RefreshFee();
        if (consultation)
        {
            DraftNotice.Text = L.Get("TransferWindow.ConsultationNoMovementIsChangedFromThisWindow");
            SourceAccount.IsEnabled = DestinationAccount.IsEnabled = FeeAccount.IsEnabled = HasFee.IsEnabled = false;
            foreach (var field in new[] { EntryDate, DebitAmount, CreditAmount, ExchangeDate, RateSource, FeeAmount, EntryReference, EntryNotes })
                field.IsReadOnly = true;
            ConfirmTransfer.IsEnabled = false;
            CancelTransfer.Content = L.Get("Common.Close");
            ErrorText.Text = archived ? L.Get("TransferWindow.ReactivateTheTransferAccountsIncludingFeesToFind")
                : editing!.HasReconciledLeg ? ReconciledMessage
                : !model.PendingReconciliations.IsEmpty
                    ? L.Get("TransferWindow.ConsultationAloneSaveTheReconciliationOrItsReopening")
                    : L.Get("TransferWindow.ConsultationAloneTheChangeInTheTransferIs");
        }
        Closed += (_, _) => _estimate?.Cancel();
        Loaded += (_, _) =>
        {
            if (editing is null) SourceAccount.Focus();
            else { EntryDate.Focus(); EntryDate.SelectAll(); }
        };
    }

    private static string ReconciledMessage => L.Get("TransferWindow.ReconciledTransfer");

    private static string FormatDate(DateOnly date) => date.ToString(L.DatePattern, DisplayCulture);
    private static string FormatAmount(Transaction value) => MoneyInput.FormatForEdit(value.Amount, value.Currency.DecimalPlaces);
    private static bool TryDate(string text, out DateOnly date) => DateOnly.TryParseExact(text.Trim(), L.DatePattern, DisplayCulture, DateTimeStyles.None, out date) && date != default;

    private void Account_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready) return;
        if (e.RemovedItems.OfType<AccountSummary>().FirstOrDefault()?.CurrencyCode !=
            e.AddedItems.OfType<AccountSummary>().FirstOrDefault()?.CurrencyCode)
        {
            _declaredRate = null;
            if (sender == SourceAccount && _conversion?.Direction != TransactionDirection.Debit) DebitAmount.Clear();
            if (sender == DestinationAccount && _conversion?.Direction != TransactionDirection.Credit)
            {
                CreditAmount.Clear();
                _independentCredit = "";
            }
        }
        RefreshAccounts();
    }

    private void RefreshAccounts()
    {
        var source = (SourceAccount.SelectedItem as AccountSummary)?.Account;
        var destination = (DestinationAccount.SelectedItem as AccountSummary)?.Account;
        var same = source is not null && destination is not null && source.Currency.Code == destination.Currency.Code;
        _updating = true;
        try
        {
            if (same && !_sameCurrency) _independentCredit = CreditAmount.Text;
            if (!same && _sameCurrency) CreditAmount.Text = _independentCredit;
            var wasSame = _sameCurrency;
            _sameCurrency = same;
            if (_conversion is { Direction: TransactionDirection.Credit } original)
            {
                if (wasSame != same || same) DebitAmount.Text = same ? FormatAmount(original) : "";
                CreditAmount.Text = FormatAmount(original);
                DebitAmount.IsReadOnly = same;
            }
            CreditAmount.IsReadOnly = same || _conversion?.Direction == TransactionDirection.Credit;
            if (same) CreditAmount.Text = DebitAmount.Text;
            DebitCurrency.Text = source?.Currency.Code ?? L.Get("Common.SourceCurrency");
            CreditCurrency.Text = destination?.Currency.Code ?? L.Get("TransferWindow.DestinationCurrency");
            ExchangeFields.Visibility = same ? Visibility.Collapsed : Visibility.Visible;
            UseManualRate.Visibility = _readOnly || _conversion?.Direction == TransactionDirection.Credit
                ? Visibility.Collapsed : Visibility.Visible;
            AmountHint.Text = same
                ? L.Get("TransferWindow.TheSameCurrencyTheCreditCopyExactlyThe")
                : L.Get("TransferWindow.DifferentCurrenciesFreelyEnterBothNativeAmountsWithout");
            if (source is not null && destination is not null)
                AmountHint.Text += L.Format("TransferWindow.Accuracy0123DecimalsWithoutRounding", (source.Currency.Code), (source.Currency.DecimalPlaces), (destination.Currency.Code), (destination.Currency.DecimalPlaces));
        }
        finally { _updating = false; }
        RefreshPreview();
    }

    private void Amount_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_ready || _updating) return;
        _declaredRate = null;
        if (_sameCurrency && ReferenceEquals(sender, DebitAmount))
        {
            _updating = true;
            try { CreditAmount.Text = DebitAmount.Text; }
            finally { _updating = false; }
        }
        else if (!_sameCurrency && ReferenceEquals(sender, CreditAmount))
            _independentCredit = CreditAmount.Text;
        RefreshPreview();
    }

    private void Date_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_ready || _updating) return;
        if (_exchangeDateFollowsTransfer)
        {
            _updating = true;
            try { ExchangeDate.Text = EntryDate.Text; }
            finally { _updating = false; }
        }
        RefreshPreview();
    }

    private void ExchangeDate_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_ready || _updating) return;
        _exchangeDateFollowsTransfer = string.IsNullOrWhiteSpace(ExchangeDate.Text);
        RefreshPreview();
    }

    private void Preview_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_ready && !_updating) RefreshPreview();
    }

    private void Fee_Changed(object sender, RoutedEventArgs e)
    {
        if (_ready) RefreshFee();
    }

    private void FeeAccount_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready) return;
        if (e.RemovedItems.OfType<AccountSummary>().FirstOrDefault()?.CurrencyCode !=
            e.AddedItems.OfType<AccountSummary>().FirstOrDefault()?.CurrencyCode) FeeAmount.Clear();
        RefreshFee();
    }

    private void RefreshFee()
    {
        var included = HasFee.IsChecked == true;
        FeeFields.IsEnabled = included;
        FeeAccount.IsEnabled = included && _editing?.Fee is null;
        var account = (FeeAccount.SelectedItem as AccountSummary)?.Account;
        FeeCurrency.Text = account?.Currency.Code ?? L.Get("TransferWindow.FeeAccountCurrency");
        FeeHint.Text = _editing?.Fee is not null
            ? L.Get("TransferWindow.ExistingFeesFixedAccountAndRetainedTransactionPlease")
            : L.Get("TransferWindow.OptionalFeesStrictlyPositiveToTheAdditionChoose");
        if (included && account is not null)
            FeeHint.Text += L.Format("TransferWindow.Accuracy0DecimalPlaceSWithoutRoundingExpenses", (account.Currency.DecimalPlaces));
    }

    private CancellationTokenSource? _estimate;

    private async Task ShowEstimateAsync(decimal debit, Currency source, Currency target, DateOnly date)
    {
        using var pending = new CancellationTokenSource();
        _estimate = pending;
        try
        {
            // A preview never initiates a network request or modifies the entered amounts.
            await Task.Delay(250, pending.Token);
            var bank = App.SelectedRateProvider;
            var result = await App.HistoricalFx.ValueAsync(new(HistoricalUse.Conversion, date, debit, source.Code),
                target, bank, HistoricalRateAccess.CacheOnly, pending.Token);
            if (pending.IsCancellationRequested || !IsLoaded) return;
            var detail = result.Proof is { Quotation: { } quote } proof
                ? MoneyFormatter.Format(proof.Value, target) + " · " + FormatDate(quote.EffectiveDate) +
                    (quote.EffectiveDate < date ? " · " + L.Get("Fx.Old") : "") + " · " +
                    string.Join(" · ", new[] { quote.Source, quote.Target }.OfType<OfficialRateQuote>()
                        .Select(q => RateRules.DescribeQuote(q, quote.ReferenceCurrency, DisplayCulture)))
                : L.Get("Fx.Missing");
            RateDescription.Text += "\n" + L.Get("Fx.Bank") + " · " + RateRules.ProviderName(result.Proof?.Quotation?.Provider ??
                OfficialRatePolicy.Route(source.Code, target.Code, bank, App.Settings.Current.RatePairs, App.DisabledRateProviders()).Primary) + " · " + detail +
                (result.Proof?.Quotation?.FallbackFor is not null ? " · " + L.Get("RateSources.Fallback") : "");
        }
        catch (OperationCanceledException) when (pending.IsCancellationRequested) { }
        finally { if (_estimate == pending) _estimate = null; }
    }

    private void RefreshPreview()
    {
        _estimate?.Cancel();
        if (SourceAccount.SelectedItem is not AccountSummary { Account: var source } ||
            DestinationAccount.SelectedItem is not AccountSummary { Account: var destination })
        {
            RateDescription.Text = L.Get("TransferWindow.ChooseBothAccountsToViewTheExchangeReport");
            return;
        }
        if (source.Id == destination.Id)
        {
            RateDescription.Text = L.Get("TransferWindow.TheSourceAndRecipientAccountsMustBeSeparate");
            return;
        }
        try
        {
            var debit = MoneyInput.ParseLocalized(DebitAmount.Text, source.Currency);
            var credit = MoneyInput.ParseLocalized(CreditAmount.Text, destination.Currency);
            if (debit <= 0 || credit <= 0)
            {
                RateDescription.Text = L.Get("TransferWindow.BothAmountsMustBeStrictlyPositiveToDisplay");
                return;
            }
            if (!TryDate(EntryDate.Text, out var date))
            {
                RateDescription.Text = L.Get("TransferWindow.EnterAValidTransferDateMmDdYyyy");
                return;
            }
            DateOnly? exchangeDate = null;
            if (!_sameCurrency)
            {
                if (string.IsNullOrWhiteSpace(ExchangeDate.Text)) exchangeDate = date;
                else if (TryDate(ExchangeDate.Text, out var entered)) exchangeDate = entered;
                else
                {
                    RateDescription.Text = L.Get("TransferWindow.EnterAValidCurrencyExchangeDateMmDd");
                    return;
                }
            }
            var lines = new List<string>();
            if (!_sameCurrency && _declaredRate is { } declared)
            {
                lines.Add(L.Format("TransferWindow.DeclaredRateLine", source.Currency.Code,
                    declared.ToString("G29", DisplayCulture), destination.Currency.Code));
            }
            lines.Add(TransferRules.FormatEffectiveRate(debit, source.Currency, credit, destination.Currency)
                + (_sameCurrency ? L.Get("TransferWindow.SeparateCostsExcludedFromTheReport")
                    : L.Format("TransferWindow.DateOfExchange0SourceDeclaredNotVerified", (FormatDate(exchangeDate!.Value)), (ReadRateSource()))));
            if (!_sameCurrency && _declaredRate is { } declaredForDiff &&
                TransferRules.ComputeRoundingDifference(debit, credit, declaredForDiff) is { } diff && diff != 0m)
            {
                var sign = diff > 0 ? "+" : "";
                lines.Add(L.Format("TransferWindow.RoundingDifference", sign + diff.ToString("G29", DisplayCulture) + " " + destination.Currency.Code));
            }
            RateDescription.Text = string.Join("\n", lines);
            if (exchangeDate is { } day) _ = ShowEstimateAsync(debit, source.Currency, destination.Currency, day);
        }
        catch (ArgumentException error)
        {
            RateDescription.Text = L.Get("TransferWindow.PendingReview") + error.Message;
        }
    }

    private string ReadRateSource() => string.IsNullOrWhiteSpace(RateSource.Text) ? DefaultRateSource : RateSource.Text.Trim();

    private void ManualRate_Click(object sender, RoutedEventArgs e)
    {
        if (_readOnly || _sameCurrency || _conversion?.Direction == TransactionDirection.Credit ||
            SourceAccount.SelectedItem is not AccountSummary { Account.Currency: var source } ||
            DestinationAccount.SelectedItem is not AccountSummary { Account.Currency: var target }) return;
        if (!TryDate(string.IsNullOrWhiteSpace(ExchangeDate.Text) ? EntryDate.Text : ExchangeDate.Text, out var date) ||
            !CurrencyHistory.ExistsOn(source.Code, date) || !CurrencyHistory.ExistsOn(target.Code, date))
        {
            ShowError($"{L.Get("ExchangeRateSession.ChooseAValidDate")} ({FormatDate(new DateOnly(2026, 12, 31))})", ExchangeDate);
            return;
        }
        if (!TryAmount(DebitAmount, source, false, out var debit)) return;

        var title = L.Get("ManualFx.EnterRate");
        decimal credited = 0, rate = 0;
        var raw = PromptWindow.Ask(this, title, $"{FormatDate(date)} · 1 {source.Code} → ? {target.Code}", validate: input =>
        {
            try { rate = LedgerSearchCriteria.ParseAmount(input, DisplayCulture) ?? 0; }
            catch (ArgumentException) { return L.Get("ManualFx.PositiveRate"); }
            if (rate <= 0)
                return L.Get("ManualFx.PositiveRate");
            try
            {
                credited = RateConverter.ConvertManual(debit, target, rate);
                if (credited <= 0) return L.Get("TransferRules.TheMainAmountsMustBeStrictlyPositive");
                _ = ExactMoney.ToMinorUnits(credited, target);
                return null;
            }
            catch (Exception error) when (error is OverflowException or ArgumentException)
            {
                return L.Get("Money.InvalidInput");
            }
        });
        if (raw is null || !IsLoaded) return;
        var details = $"1 {source.Code} = {rate.ToString("G29", DisplayCulture)} {target.Code}\n"
            + TransferRules.FormatEffectiveRate(rate, target, 1m, source) + "\n"
            + $"{MoneyFormatter.Format(debit, source)} → {MoneyFormatter.Format(credited, target)}";
        if (MonetaDialog.Show(this, details, title, DialogButtons.YesNo, DialogKind.Question) != DialogChoice.Yes || !IsLoaded) return;

        _updating = true;
        try
        {
            _declaredRate = TransferRules.NormalizeRate(rate);
            CreditAmount.Text = _independentCredit = MoneyInput.FormatForEdit(credited, target.DecimalPlaces);
            RateSource.Text = L.Get("ManualFx.Source");
            ErrorText.Text = "";
        }
        finally { _updating = false; }
        RefreshPreview();
        CreditAmount.Focus();
    }

    private void Confirm_Click(object sender, RoutedEventArgs e)
    {
        if (_submitting || _readOnly) return;
        _submitting = true;
        ConfirmTransfer.IsEnabled = false;
        ErrorText.Text = string.Empty;
        var staged = false;
        try
        {
            if (!_model.PendingReconciliations.IsEmpty)
                throw new InvalidOperationException(L.Get("TransferWindow.RecordTheReconciliationOrReopeningCtrlSBefore"));
            var current = _editing is null ? null : _model.GetTransfer(_editing.Value.Id);
            if (current?.HasReconciledLeg == true) throw new InvalidOperationException(ReconciledMessage);
            if (!TryBuildDraft(out var draft)) return;
            if (current is not null && ChangesMarkedFinancialData(current, draft)
                && MonetaDialog.Show(this,
                    L.Get("TransferWindow.APClearedLegWillChangeDateOr"),
                    L.Get("TransferWindow.MonetaCorrectAClearedTransfer"), DialogButtons.YesNo,
                    DialogKind.Question) != DialogChoice.Yes) return;
            if (_conversion != null) _model.ConvertToTransfer(new(_conversion.Id, _conversion.Revision), draft);
            else if (_editing is null) _model.CreateTransfer(draft);
            else _model.EditTransfer(_editing.Value.Id, _editing.Value.Revision, draft);
            staged = true;
            DialogResult = true;
        }
        catch (Exception error)
        {
            ErrorText.Text = L.Get("Common.TheDraftCouldNotBeValidatedYourFields") + error.Message;
            ErrorText.BringIntoView();
        }
        finally
        {
            if (!staged)
            {
                _submitting = false;
                ConfirmTransfer.IsEnabled = true;
            }
        }
    }

    private static bool ChangesMarkedFinancialData(TransferDetails current, TransferDraft draft) =>
        current.Debit.Status == ReconciliationStatus.Marked && (current.Debit.Date != draft.Date || current.Debit.Amount != draft.DebitedAmount)
        || current.Credit.Status == ReconciliationStatus.Marked && (current.Credit.Date != draft.Date || current.Credit.Amount != draft.CreditedAmount)
        || current.Fee is { Status: ReconciliationStatus.Marked } fee && (fee.Date != draft.Date || fee.Amount != draft.FeeAmount);

    private bool TryBuildDraft(out TransferDraft draft)
    {
        draft = null!;
        if (SourceAccount.SelectedItem is not AccountSummary { Account: var source })
            return ShowError(L.Get("TransferWindow.ChooseAnActiveSourceAccount"), SourceAccount);
        if (DestinationAccount.SelectedItem is not AccountSummary { Account: var destination })
            return ShowError(L.Get("TransferWindow.ChooseAnActiveRecipientAccount"), DestinationAccount);
        if (source.Id == destination.Id)
            return ShowError(L.Get("TransferWindow.TheSourceAndRecipientAccountsMustBeSeparate"), DestinationAccount);
        if (!TryDate(EntryDate.Text, out var date))
            return ShowError(L.Get("TransferWindow.InvalidDateEnterADateInMmDd"), EntryDate);
        if (!TryAmount(DebitAmount, source.Currency, false, out var debit)) return false;
        if (!TryAmount(CreditAmount, destination.Currency, false, out var credit)) return false;
        if (_sameCurrency && debit != credit)
            return ShowError(L.Get("TransferWindow.InTheSameCurrencyTheCreditMustBe"), DebitAmount);
        DateOnly? exchangeDate = null;
        if (!_sameCurrency)
        {
            if (string.IsNullOrWhiteSpace(ExchangeDate.Text)) exchangeDate = date;
            else if (TryDate(ExchangeDate.Text, out var entered)) exchangeDate = entered;
            else return ShowError(L.Get("TransferWindow.InvalidExchangeDateUseMmDdYyyy"), ExchangeDate);
        }
        Guid? feeAccountId = null;
        decimal feeAmount = 0;
        if (HasFee.IsChecked == true)
        {
            if (FeeAccount.SelectedItem is not AccountSummary { Account: var feeAccount })
                return ShowError(L.Get("TransferWindow.ChooseExplicitlyTheActiveAccountChargedForFees"), FeeAccount);
            feeAccountId = feeAccount.Id;
            if (!TryAmount(FeeAmount, feeAccount.Currency, _editing?.Fee is not null, out feeAmount)) return false;
        }
        if (EntryReference.Text.Length > 120)
            return ShowError(L.Get("TransferWindow.TheReferenceShallNotExceed120Characters"), EntryReference);
        if (EntryNotes.Text.Length > 2000)
            return ShowError(L.Get("TransferWindow.NotesMustNotExceed2000Characters"), EntryNotes);
        draft = new TransferDraft(source.Id, destination.Id, date, debit, credit,
            EntryReference.Text.Trim(), EntryNotes.Text, exchangeDate, _sameCurrency ? null : ReadRateSource(), feeAccountId, feeAmount,
            _sameCurrency ? null : _declaredRate);
        return true;
    }

    private bool TryAmount(TextBox field, Currency currency, bool allowZero, out decimal amount)
    {
        amount = 0;
        try
        {
            amount = MoneyInput.ParseLocalized(field.Text, currency);
            if (amount == 0 && !allowZero)
                return ShowError(L.Get("TransferWindow.EnterAStrictlyPositiveAmountZeroIsAllowed"), field);
            return true;
        }
        catch (ArgumentException error) { return ShowError(error.Message, field); }
    }

    private bool ShowError(string message, Control field)
    {
        ErrorText.Text = message;
        field.BringIntoView();
        field.Focus();
        if (field is TextBox text) text.SelectAll();
        return false;
    }

    public ModalDraftState? CaptureDraftState()
    {
        if (_readOnly || _submitting) return null;
        return new ModalDraftState(
            ModalDraftState.TransferKind,
            _editing?.Value.Id,
            new Dictionary<string, string?>
            {
                ["sourceAccountId"] = (SourceAccount.SelectedItem as AccountSummary)?.Account.Id.ToString("D"),
                ["destinationAccountId"] = (DestinationAccount.SelectedItem as AccountSummary)?.Account.Id.ToString("D"),
                ["feeAccountId"] = (FeeAccount.SelectedItem as AccountSummary)?.Account.Id.ToString("D"),
                ["hasFee"] = HasFee.IsChecked == true ? "1" : "0",
                ["date"] = EntryDate.Text,
                ["exchangeDate"] = ExchangeDate.Text,
                ["debit"] = DebitAmount.Text,
                ["credit"] = CreditAmount.Text,
                ["fee"] = FeeAmount.Text,
                ["rateSource"] = RateSource.Text,
                ["declaredRate"] = _declaredRate is { } dr ? TransferRules.FormatCanonicalRate(dr) : null,
                ["reference"] = EntryReference.Text,
                ["notes"] = EntryNotes.Text,
                ["conversionId"] = _conversion?.Id.ToString("D"),
                ["conversionAccountId"] = _conversion?.AccountId.ToString("D"),
                ["conversionRevision"] = _conversion?.Revision.ToString(CultureInfo.InvariantCulture)
            });
    }

    public void RestoreDraftState(ModalDraftState state)
    {
        if (state.Kind != ModalDraftState.TransferKind || _readOnly) return;
        var f = state.Fields;
        if (f.TryGetValue("conversionId", out var convText) && Guid.TryParse(convText, out var convId))
        {
            if (_conversion is null)
            {
                var found = _model.PendingChanges.FirstOrDefault(c => c.Value.Id == convId && !c.Value.IsDeleted)?.Value
                    ?? _model.Rows.FirstOrDefault(r => r.Transaction.Id == convId && !r.Transaction.IsDeleted)?.Transaction;
                if (found is null || found.Status != ReconciliationStatus.Unmarked)
                    throw new InvalidOperationException(L.Get("Advanced.Incompatible"));
                ConvertFrom(found);
            }
            else if (_conversion.Id != convId)
            {
                throw new InvalidOperationException(L.Get("Advanced.Incompatible"));
            }
        }
        _updating = true;
        try
        {
            if (_conversion?.Direction != TransactionDirection.Debit &&
                f.TryGetValue("sourceAccountId", out var sId) && Guid.TryParse(sId, out var sg))
                SourceAccount.SelectedItem = SourceAccount.Items.OfType<AccountSummary>().FirstOrDefault(a => a.Account.Id == sg) ?? SourceAccount.SelectedItem;
            if (_conversion?.Direction != TransactionDirection.Credit &&
                f.TryGetValue("destinationAccountId", out var dId) && Guid.TryParse(dId, out var dg))
                DestinationAccount.SelectedItem = DestinationAccount.Items.OfType<AccountSummary>().FirstOrDefault(a => a.Account.Id == dg) ?? DestinationAccount.SelectedItem;
            if (f.TryGetValue("hasFee", out var hf)) HasFee.IsChecked = hf == "1";
            if (f.TryGetValue("feeAccountId", out var fId) && Guid.TryParse(fId, out var fg))
                FeeAccount.SelectedItem = FeeAccount.Items.OfType<AccountSummary>().FirstOrDefault(a => a.Account.Id == fg);
            if (_conversion is null && f.TryGetValue("date", out var d) && d is not null) EntryDate.Text = d;
            if (f.TryGetValue("exchangeDate", out var ed) && ed is not null) ExchangeDate.Text = ed;
            if (_conversion?.Direction != TransactionDirection.Debit && f.TryGetValue("debit", out var db) && db is not null) DebitAmount.Text = db;
            if (_conversion?.Direction != TransactionDirection.Credit && f.TryGetValue("credit", out var cr) && cr is not null) { CreditAmount.Text = cr; _independentCredit = cr; }
            if (f.TryGetValue("fee", out var fe) && fe is not null) FeeAmount.Text = fe;
            if (f.TryGetValue("rateSource", out var rs) && rs is not null) RateSource.Text = rs;
            if (f.TryGetValue("declaredRate", out var drText) && !string.IsNullOrWhiteSpace(drText))
                _declaredRate = TransferRules.ParseCanonicalRate(drText);
            if (f.TryGetValue("reference", out var rf) && rf is not null) EntryReference.Text = rf;
            if (f.TryGetValue("notes", out var n) && n is not null) EntryNotes.Text = n;
        }
        finally { _updating = false; }
        RefreshAccounts();
        RefreshFee();
    }
}
