using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Moneta.Core;
using Moneta.Core.Presentation;

namespace Moneta.App;

public partial class ScheduleEditorWindow : Window, IRecoverableModal
{
    private sealed record Choice<T>(T Value, string Name);
    private sealed record AccountChoice(Account? Account, string Name);
    private static CultureInfo DisplayCulture => L.FormatCulture;
    private readonly Dictionary<Guid, Account> _accounts;
    private readonly bool _posting;
    private readonly Guid? _planId;
    private readonly ScheduleOccurrence? _occurrence;

    public ScheduleTerms Terms { get; private set; } = null!;
    public ScheduleRule Rule { get; private set; } = new(ScheduleUnit.Once);
    public DateOnly Date { get; private set; }
    public DateOnly? Until { get; private set; }
    public string? RateProvenance { get; private set; }

    public ScheduleEditorWindow(MainViewModel model, SchedulePlan? plan = null, ScheduleOccurrence? occurrence = null)
    {
        _posting = occurrence is not null;
        _planId = plan?.Id ?? occurrence?.PlanId;
        _occurrence = occurrence;
        _accounts = model.Accounts.ToDictionary(item => item.Account.Id, item => item.Account);
        InitializeComponent();
        Heading.Text = _posting ? L.Get("ScheduleEditorWindow.ConfirmOccurrenceHeading") :
            plan is null ? L.Get("ScheduleEditorWindow.NewSchedule") : L.Get("ScheduleEditorWindow.EditUpcomingTransactions");
        var terms = occurrence?.Terms ?? plan?.Terms;
        Kind.ItemsSource = new Choice<ScheduleKind>[] { new(ScheduleKind.Expense, L.Get("Common.Expense")), new(ScheduleKind.Income, L.Get("Common.Income2")), new(ScheduleKind.Transfer, L.Get("Common.Transfer")) };
        Unit.ItemsSource = new Choice<ScheduleUnit>[] { new(ScheduleUnit.Once, L.Get("ScheduleEditorWindow.OnlyOnce")), new(ScheduleUnit.Day, L.Get("ScheduleEditorWindow.EveryDay")),
            new(ScheduleUnit.Week, L.Get("ScheduleEditorWindow.EveryNWeeks")), new(ScheduleUnit.Month, L.Get("ScheduleEditorWindow.EveryNMonths")), new(ScheduleUnit.Year, L.Get("ScheduleEditorWindow.EveryNYears")) };
        Kind.SelectedIndex = (int)(terms?.Kind ?? ScheduleKind.Expense);
        Unit.SelectedIndex = (int)(plan?.Rule.Unit ?? ScheduleUnit.Month);
        Interval.Text = (plan?.Rule.Interval ?? 1).ToString(DisplayCulture);
        AutoDraft.IsChecked = plan?.Automatic == true;
        LastDay.IsChecked = plan?.Rule.EndOfMonth == true;
        Date = occurrence?.Date ?? plan?.Next ?? DateOnly.FromDateTime(DateTime.Today);
        Start.Text = Date.ToString(L.DatePattern, DisplayCulture);
        End.Text = plan?.End?.ToString(L.DatePattern, DisplayCulture) ?? "";
        var options = model.Accounts.Where(item => !item.Account.IsArchived || terms?.Uses(item.Account.Id) == true)
            .Select(item => new AccountChoice(item.Account, item.DisplayName)).ToArray();
        Source.ItemsSource = Destination.ItemsSource = options;
        FeeAccount.ItemsSource = new[] { new AccountChoice(null, L.Get("ScheduleEditorWindow.FreeOfCharge")) }.Concat(options).ToArray();
        Source.SelectedItem = options.FirstOrDefault(item => item.Account?.Id == (terms?.AccountId ?? model.SelectedAccountId)) ?? options.FirstOrDefault();
        Destination.SelectedItem = options.FirstOrDefault(item => item.Account?.Id == terms?.DestinationId && terms?.DestinationId is not null);
        FeeAccount.SelectedIndex = 0;
        if (terms?.FeeAccountId is { } fee) FeeAccount.SelectedItem = options.Single(item => item.Account?.Id == fee);
        Payee.SetReferences(model.Payees.Select(item => new EntryReference(item.Id, item.Name)), terms?.Payee ?? "");
        Method.SetReferences(model.PaymentMethods.Select(item => new EntryReference(item.Id, item.Name)), terms?.Method ?? "");
        new EntryCategories(Category, Subcategory).Reset(model.Categories, terms?.Category ?? "", terms?.Subcategory ?? "");
        if (terms is not null)
        {
            LabelText.Text = terms.Label;
            Notes.Text = terms.Notes;
            Amount.Text = Format(terms.AmountMinor, _accounts[terms.AccountId].Currency);
            if (terms.DestinationId is { } target)
            {
                var currency = _accounts[target].Currency;
                if (terms.DestinationMinor is { } received) Received.Text = Format(received, currency);
                else if (_posting && currency.Code == _accounts[terms.AccountId].Currency.Code)
                    Received.Text = Format(terms.AmountMinor, currency);
            }
            if (terms.FeeAccountId is { } feeId) Fee.Text = Format(terms.FeeMinor, _accounts[feeId].Currency);
        }
        if (_posting)
        {
            Kind.IsEnabled = Source.IsEnabled = Destination.IsEnabled = false;
            EndFields.Visibility = FrequencyFields.Visibility = Visibility.Collapsed;
            Accept.Content = L.Get("ScheduleEditorWindow.StageTransaction");
            StartLabel.Content = L.Get("ScheduleEditorWindow.DateToBeRecordedMmDdYyyy");
        }
        else if (plan is not null) StartLabel.Content = L.Get("ScheduleEditorWindow.NextDateMmDdYyyy");
        RefreshFields();
        Loaded += (_, _) => { LabelText.Focus(); LabelText.SelectAll(); };
    }

    private void PresentationChanged(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded && e.RemovedItems.OfType<AccountChoice>().FirstOrDefault()?.Account?.Currency.Code !=
            e.AddedItems.OfType<AccountChoice>().FirstOrDefault()?.Account?.Currency.Code)
        {
            if (sender == Source) Amount.Clear();
            if (sender == Destination) Received.Clear();
            if (sender == FeeAccount) Fee.Clear();
        }
        if (RateNotice is not null && FrequencyFields is not null) RefreshFields();
    }

    private void RefreshFields()
    {
        var transfer = (Kind.SelectedItem as Choice<ScheduleKind>)?.Value == ScheduleKind.Transfer;
        OrdinaryFields.Visibility = transfer ? Visibility.Collapsed : Visibility.Visible;
        TransferFields.Visibility = transfer ? Visibility.Visible : Visibility.Collapsed;
        var source = Selected(Source)?.Currency.Code;
        var destination = Selected(Destination)?.Currency.Code;
        var cross = source is not null && destination is not null && source != destination;
        SourceLabel.Content = source is null ? L.Get("Common.Amount") : L.Format("ScheduleEditorWindow.Amount0", (source));
        ReceivedLabel.Content = destination is null ? L.Get("ScheduleEditorWindow.AmountReceived") : L.Format("ScheduleEditorWindow.AmountReceived0", (destination));
        FeeLabel.Content = Selected(FeeAccount) is { } fee ? L.Format("ScheduleEditorWindow.FeeAmount0", (fee.Currency.Code)) : L.Get("ScheduleEditorWindow.FeeAmount");
        Fee.IsEnabled = Selected(FeeAccount) is not null;
        RateNotice.Text = cross
            ? (_posting ? L.Get("ScheduleEditorWindow.ConfirmTheTwoActualAmountsTheExactReport")
                : L.Get("ScheduleEditorWindow.TheAmountReceivedMayRemainEmptyUntilConfirmation"))
            : L.Get("ScheduleEditorWindow.ForTwoAccountsInTheSameCurrencyThe");
        RateFields.Visibility = _posting && cross ? Visibility.Visible : Visibility.Collapsed;
        var unit = (Unit.SelectedItem as Choice<ScheduleUnit>)?.Value ?? ScheduleUnit.Once;
        Interval.IsEnabled = unit != ScheduleUnit.Once;
        LastDay.IsEnabled = unit is ScheduleUnit.Month or ScheduleUnit.Year;
    }

    private void Accept_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var source = Selected(Source) ?? throw new ArgumentException(L.Get("ScheduleEditorWindow.ChooseTheAccount"));
            var kind = ((Choice<ScheduleKind>)Kind.SelectedItem).Value;
            var date = ReadDate(Start.Text);
            var end = _posting || string.IsNullOrWhiteSpace(End.Text) ? (DateOnly?)null : ReadDate(End.Text);
            if (end < date) throw new ArgumentException(L.Get("ScheduleEditorWindow.TheEndDateMustBeAfterOrEqual"));
            var unit = ((Choice<ScheduleUnit>)Unit.SelectedItem).Value;
            var interval = 1;
            if (!_posting && unit != ScheduleUnit.Once && !int.TryParse(Interval.Text, NumberStyles.None, DisplayCulture, out interval))
                throw new ArgumentException(L.Get("ScheduleEditorWindow.EnterAnEntireIntervalBetween1And366"));
            var rule = new ScheduleRule(unit, interval, LastDay.IsEnabled && LastDay.IsChecked == true);
            rule.Validate();
            var amount = Parse(Amount.Text, source);
            var terms = kind == ScheduleKind.Transfer ? ReadTransfer(source, amount)
                : new ScheduleTerms(kind, source.Id, amount, LabelText.Text.Trim(), Notes.Text,
                    Optional(Payee.Text), Optional(Category.Text), Optional(Subcategory.Text), Optional(Method.Text));
            terms.Validate(_accounts, active: _posting, posting: _posting);
            Terms = terms;
            Date = date;
            Until = end;
            Rule = rule;
            RateProvenance = RateFields.Visibility == Visibility.Visible ? Optional(RateSource.Text) : null;
            DialogResult = true;
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or OverflowException)
        {
            ErrorText.Text = error.Message;
        }
    }

    private ScheduleTerms ReadTransfer(Account source, long amount)
    {
        var destination = Selected(Destination) ?? throw new ArgumentException(L.Get("ScheduleEditorWindow.ChooseTheRecipientAccount"));
        var fee = Selected(FeeAccount);
        long? received = string.IsNullOrWhiteSpace(Received.Text) ? null : Parse(Received.Text, destination);
        return new(ScheduleKind.Transfer, source.Id, amount, LabelText.Text.Trim(), Notes.Text,
            DestinationId: destination.Id, DestinationMinor: received, FeeAccountId: fee?.Id,
            FeeMinor: fee is null ? 0L : Parse(Fee.Text, fee));
    }

    private static Account? Selected(ComboBox control) => (control.SelectedItem as AccountChoice)?.Account;
    private static long Parse(string value, Account account) => ExactMoney.ToMinorUnits(MoneyInput.ParseLocalized(value, account.Currency), account.Currency);
    private static string Format(long value, Currency currency) => MoneyInput.FormatForEdit(ExactMoney.FromMinorUnits(value, currency), currency.DecimalPlaces);
    private static string? Optional(string text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
    internal static DateOnly ReadDate(string value) => DateOnly.TryParseExact(value.Trim(), L.DatePattern, DisplayCulture, DateTimeStyles.None, out var date) && date != default
        ? date : throw new ArgumentException(L.Get("ScheduleEditorWindow.EnterADateInMmDdYyyyFormat"));

    public ModalDraftState? CaptureDraftState()
    {
        var mode = _posting ? "posting" : (_planId.HasValue ? "edit" : "new");
        return new ModalDraftState(
            ModalDraftState.ScheduleKind,
            _planId,
            new Dictionary<string, string?>
            {
                ["mode"] = mode,
                ["posting"] = _posting ? "1" : "0",
                ["occurrenceNumber"] = _occurrence?.Number.ToString(CultureInfo.InvariantCulture),
                ["rateSource"] = RateSource.Text,
                ["kind"] = Kind.SelectedIndex.ToString(CultureInfo.InvariantCulture),
                ["unit"] = Unit.SelectedIndex.ToString(CultureInfo.InvariantCulture),
                ["interval"] = Interval.Text,
                ["autoDraft"] = AutoDraft.IsChecked == true ? "1" : "0",
                ["lastDay"] = LastDay.IsChecked == true ? "1" : "0",
                ["start"] = Start.Text,
                ["end"] = End.Text,
                ["sourceAccountId"] = Selected(Source)?.Id.ToString("D"),
                ["destinationAccountId"] = Selected(Destination)?.Id.ToString("D"),
                ["feeAccountId"] = Selected(FeeAccount)?.Id.ToString("D"),
                ["label"] = LabelText.Text,
                ["notes"] = Notes.Text,
                ["amount"] = Amount.Text,
                ["received"] = Received.Text,
                ["fee"] = Fee.Text,
                ["payee"] = Payee.Text,
                ["method"] = Method.Text,
                ["category"] = Category.Text,
                ["subcategory"] = Subcategory.Text
            });
    }

    public void RestoreDraftState(ModalDraftState state)
    {
        if (state.Kind != ModalDraftState.ScheduleKind) return;
        var f = state.Fields;
        if (f.TryGetValue("kind", out var k) && int.TryParse(k, NumberStyles.Integer, CultureInfo.InvariantCulture, out var ki) && ki is >= 0 and <= 2)
            Kind.SelectedIndex = ki;
        if (f.TryGetValue("unit", out var u) && int.TryParse(u, NumberStyles.Integer, CultureInfo.InvariantCulture, out var ui) && ui is >= 0 and <= 4)
            Unit.SelectedIndex = ui;
        if (f.TryGetValue("interval", out var iv) && iv is not null) Interval.Text = iv;
        if (f.TryGetValue("autoDraft", out var ad)) AutoDraft.IsChecked = ad == "1";
        if (f.TryGetValue("lastDay", out var ld)) LastDay.IsChecked = ld == "1";
        if (f.TryGetValue("start", out var st) && st is not null) Start.Text = st;
        if (f.TryGetValue("end", out var en) && en is not null) End.Text = en;
        if (f.TryGetValue("sourceAccountId", out var sId) && Guid.TryParse(sId, out var sg))
            Source.SelectedItem = Source.Items.OfType<AccountChoice>().FirstOrDefault(a => a.Account?.Id == sg) ?? Source.SelectedItem;
        if (f.TryGetValue("destinationAccountId", out var dId) && Guid.TryParse(dId, out var dg))
            Destination.SelectedItem = Destination.Items.OfType<AccountChoice>().FirstOrDefault(a => a.Account?.Id == dg);
        if (f.TryGetValue("feeAccountId", out var fId) && Guid.TryParse(fId, out var fg))
            FeeAccount.SelectedItem = FeeAccount.Items.OfType<AccountChoice>().FirstOrDefault(a => a.Account?.Id == fg);
        if (f.TryGetValue("label", out var l) && l is not null) LabelText.Text = l;
        if (f.TryGetValue("notes", out var n) && n is not null) Notes.Text = n;
        if (f.TryGetValue("amount", out var a) && a is not null) Amount.Text = a;
        if (f.TryGetValue("received", out var rv) && rv is not null) Received.Text = rv;
        if (f.TryGetValue("fee", out var fe) && fe is not null) Fee.Text = fe;
        if (f.TryGetValue("payee", out var p) && p is not null) Payee.Text = p;
        if (f.TryGetValue("method", out var m) && m is not null) Method.Text = m;
        if (f.TryGetValue("category", out var c) && c is not null) Category.Text = c;
        if (f.TryGetValue("subcategory", out var sc) && sc is not null) Subcategory.Text = sc;
        if (f.TryGetValue("rateSource", out var rs) && rs is not null) RateSource.Text = rs;
        RefreshFields();
    }
}
