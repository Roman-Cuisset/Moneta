using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Moneta.Core;
using Moneta.Core.Presentation;
using Moneta.Infrastructure.Exports;
using Moneta.Infrastructure.Storage;

namespace Moneta.App;

public partial class LoanWindow : Window, IRecoverableModal
{
    private sealed record AccountChoice(Guid? Id, string Label);
    private sealed record RowView(int Number, string DateText, string Payment, string Principal, string Interest, string Insurance, string Fees, string Remaining);

    private readonly MainViewModel? _model;
    private readonly Func<Disclosure, string?>? _disclosureWarning;
    private Guid _editingId = Guid.NewGuid();
    private LoanTerms? _currentTerms;
    private LoanScheduleSummary? _currentSummary;
    private EarlyRepaymentComparison? _currentEarly;

    public LoanWindow(MainViewModel? model = null, Func<Disclosure, string?>? disclosureWarning = null)
    {
        _model = model;
        _disclosureWarning = disclosureWarning;
        InitializeComponent();
        IReadOnlyList<Currency> currencies = model is not null ? model.CurrencyChoicesForNewUse() : new CurrencyRegistry().Currencies;
        LoanCurrency.ItemsSource = currencies;
        LoanCurrency.SelectedItem = currencies.FirstOrDefault(c => c.Code == "EUR") ?? currencies.FirstOrDefault();
        LoanFrequency.SelectedIndex = 0;
        LoanKind.SelectedIndex = 0;
        EarlyMode.SelectedIndex = 0;
        LoanStart.Text = DateOnly.FromDateTime(DateTime.Today).ToString(L.DatePattern, L.FormatCulture);
        LoanRate.Text = (3.5m).ToString("G29", L.FormatCulture);

        var accounts = new List<AccountChoice> { new(null, "—") };
        if (model is not null)
        {
            accounts.AddRange(model.Accounts.Where(a => !a.Account.IsArchived)
                .Select(a => new AccountChoice(a.Account.Id, $"{a.Name} ({a.CurrencyCode})")));
            RefreshSavedList();
        }
        else
        {
            SaveLoanBtn.IsEnabled = DeleteLoanBtn.IsEnabled = GenerateSchedulesBtn.IsEnabled = false;
        }
        PaymentAccountBox.ItemsSource = accounts;
        DebtAccountBox.ItemsSource = accounts;
        PaymentAccountBox.SelectedIndex = 0;
        DebtAccountBox.SelectedIndex = 0;
        LoanName.Text = L.Get("Loan.DefaultName");
        ComputeCurrent();
    }

    private void RefreshSavedList()
    {
        if (_model is null) return;
        SavedLoansList.ItemsSource = _model.Loans.OrderBy(l => l.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
        DeleteLoanBtn.IsEnabled = SavedLoansList.SelectedItem is not null;
    }

    private void SavedLoan_Selected(object sender, SelectionChangedEventArgs e)
    {
        if (SavedLoansList.SelectedItem is not LoanTerms loan)
        {
            DeleteLoanBtn.IsEnabled = false;
            return;
        }
        _editingId = loan.Id;
        LoanName.Text = loan.Name;
        var currencies = (IEnumerable<Currency>)LoanCurrency.ItemsSource;
        var cur = currencies.FirstOrDefault(c => c.Code == loan.CurrencyCode);
        if (cur is not null) LoanCurrency.SelectedItem = cur;
        var activeCur = cur ?? new CurrencyRegistry().Get("EUR");
        LoanPrincipal.Text = MoneyInput.FormatForEdit(ExactMoney.FromMinorUnits(loan.PrincipalMinor, activeCur));
        LoanRate.Text = (loan.AnnualRate * 100m).ToString("G29", L.FormatCulture);
        LoanTerm.Text = loan.TermMonths.ToString(CultureInfo.InvariantCulture);
        LoanStart.Text = loan.StartDate.ToString(L.DatePattern, L.FormatCulture);
        LoanFrequency.SelectedIndex = (int)loan.Frequency;
        LoanKind.SelectedIndex = (int)loan.Kind;
        LoanFees.Text = MoneyInput.FormatForEdit(ExactMoney.FromMinorUnits(loan.FeesMinor, activeCur));
        LoanInsurance.Text = MoneyInput.FormatForEdit(ExactMoney.FromMinorUnits(loan.InsurancePerPeriodMinor, activeCur));
        PaymentAccountBox.SelectedValue = null;
        PaymentAccountBox.SelectedItem = ((IEnumerable<AccountChoice>)PaymentAccountBox.ItemsSource).FirstOrDefault(a => a.Id == loan.PaymentAccountId) ?? ((IEnumerable<AccountChoice>)PaymentAccountBox.ItemsSource).First();
        DebtAccountBox.SelectedItem = ((IEnumerable<AccountChoice>)DebtAccountBox.ItemsSource).FirstOrDefault(a => a.Id == loan.DebtAccountId) ?? ((IEnumerable<AccountChoice>)DebtAccountBox.ItemsSource).First();
        DeleteLoanBtn.IsEnabled = true;
        ComputeCurrent();
    }

    private void NewLoan_Click(object sender, RoutedEventArgs e)
    {
        SavedLoansList.SelectedItem = null;
        _editingId = Guid.NewGuid();
        LoanName.Text = L.Get("Loan.DefaultName");
        LoanStatus.Text = string.Empty;
        LoanName.Focus();
    }

    private (LoanTerms Terms, Currency Currency) ReadTerms()
    {
        if (LoanCurrency.SelectedItem is not Currency currency)
            throw new ArgumentException(L.Get("Loan.InvalidCurrency"));
        var principal = ExactMoney.ToMinorUnits(MoneyInput.ParseLocalized(LoanPrincipal.Text, currency), currency);
        if (!TryParseDecimal(LoanRate.Text, out var ratePct))
            throw new ArgumentException(L.Get("Loan.InvalidRate"));
        if (!int.TryParse(LoanTerm.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var term))
            throw new ArgumentException(L.Get("Loan.InvalidTerm"));
        var start = ScheduleEditorWindow.ReadDate(LoanStart.Text);
        var fees = string.IsNullOrWhiteSpace(LoanFees.Text) ? 0L : ExactMoney.ToMinorUnits(MoneyInput.ParseLocalized(LoanFees.Text, currency), currency);
        var insurance = string.IsNullOrWhiteSpace(LoanInsurance.Text) ? 0L : ExactMoney.ToMinorUnits(MoneyInput.ParseLocalized(LoanInsurance.Text, currency), currency);
        var payId = (PaymentAccountBox.SelectedItem as AccountChoice)?.Id;
        var debtId = (DebtAccountBox.SelectedItem as AccountChoice)?.Id;
        var terms = new LoanTerms(_editingId, LoanName.Text.Trim(), currency.Code, principal, ratePct / 100m,
            term, start, (LoanFrequency)LoanFrequency.SelectedIndex, (LoanAmortizationKind)LoanKind.SelectedIndex,
            FeesMinor: fees, InsurancePerPeriodMinor: insurance, PaymentAccountId: payId, DebtAccountId: debtId);
        terms.Validate();
        return (terms, currency);
    }

    private void Compute_Click(object sender, RoutedEventArgs e) => ComputeCurrent();

    private void ComputeCurrent()
    {
        try
        {
            var (terms, cur) = ReadTerms();
            var summary = LoanCalculator.Compute(terms, cur);
            _currentTerms = terms;
            _currentSummary = summary;
            _currentEarly = null;
            string Amt(decimal v) => $"{v.ToString("N" + cur.DecimalPlaces, L.FormatCulture)} {cur.Code}";
            KpiInterest.Text = Amt(summary.TotalInterest);
            KpiTotalCost.Text = Amt(summary.TotalCost);
            KpiTotalPaid.Text = Amt(summary.TotalPaid);
            KpiFees.Text = Amt(summary.TotalFees);
            KpiInsurance.Text = Amt(summary.TotalInsurance);
            KpiEndDate.Text = summary.EstimatedEndDate.ToString(L.DatePattern, L.FormatCulture);
            RatesSummaryText.Text = L.Format("Loan.RatesBreakdown",
                (summary.NominalAnnualRate * 100m).ToString("N3", L.FormatCulture),
                (summary.PeriodicRate * 100m).ToString("N4", L.FormatCulture),
                (summary.EffectiveAnnualRate * 100m).ToString("N3", L.FormatCulture));
            ScheduleGrid.ItemsSource = summary.Rows.Select(r => new RowView(
                r.Number,
                r.Date.ToString(L.DatePattern, L.FormatCulture),
                Amt(r.TotalPayment), Amt(r.Principal), Amt(r.Interest), Amt(r.Insurance), Amt(r.Fees), Amt(r.RemainingPrincipal))).ToArray();
            LoanStatus.Text = string.Empty;
        }
        catch (Exception ex) when (ex is ArgumentException or OverflowException)
        {
            LoanStatus.Text = ex.Message;
        }
    }

    private void SimulateEarly_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var (terms, cur) = ReadTerms();
            if (!int.TryParse(EarlyAfter.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var after))
                throw new ArgumentException(L.Get("Loan.InvalidTerm"));
            var amount = MoneyInput.ParseLocalized(EarlyAmount.Text, cur);
            decimal? penalty = string.IsNullOrWhiteSpace(EarlyPenalty.Text) ? null : MoneyInput.ParseLocalized(EarlyPenalty.Text, cur);
            var mode = EarlyMode.SelectedIndex == 1 ? EarlyRepaymentMode.ReducePayment : EarlyRepaymentMode.ReduceTerm;
            var cmp = LoanCalculator.CompareEarlyRepayment(terms, cur, new(after, amount, mode, penalty));
            _currentEarly = cmp;
            string Amt(decimal v) => $"{v.ToString("N" + cur.DecimalPlaces, L.FormatCulture)} {cur.Code}";
            var msg = L.Format("Loan.EarlySummary",
                Amt(cmp.Before.TotalInterest), Amt(cmp.After.TotalInterest), Amt(cmp.InterestSaved),
                cmp.After.EstimatedEndDate.ToString(L.DatePattern, L.FormatCulture));
            if (cmp.PenaltyUnknownWarning)
                msg += "\n" + L.Get("Loan.PenaltyUnknownWarning");
            EarlyResultText.Text = msg;
            LoanStatus.Text = string.Empty;
        }
        catch (Exception ex) when (ex is ArgumentException or OverflowException)
        {
            LoanStatus.Text = ex.Message;
        }
    }

    private void SaveLoan_Click(object sender, RoutedEventArgs e)
    {
        if (_model is null) return;
        try
        {
            var (terms, _) = ReadTerms();
            _model.PutLoan(terms);
            RefreshSavedList();
            LoanStatus.Text = L.Get("Loan.SavedDraftNotice");
        }
        catch (Exception ex) when (ex is ArgumentException or OverflowException)
        {
            LoanStatus.Text = ex.Message;
        }
    }

    private void DeleteLoan_Click(object sender, RoutedEventArgs e)
    {
        if (_model is null || SavedLoansList.SelectedItem is not LoanTerms loan) return;
        if (MonetaDialog.Show(this, L.Format("Loan.DeleteConfirm", loan.Name), L.Get("Loan.WindowTitle"),
                DialogButtons.YesNo, DialogKind.Destructive) != DialogChoice.Yes) return;
        _model.RemoveLoan(loan.Id);
        _editingId = Guid.NewGuid();
        RefreshSavedList();
        LoanStatus.Text = L.Get("ReportsWindow.DraftRemovalCtrlSSavesTheDocument");
    }

    private void GenerateSchedules_Click(object sender, RoutedEventArgs e)
    {
        if (_model is null) return;
        ComputeCurrent();
        if (_currentTerms is null || _currentSummary is null) return;
        if (_currentTerms.PaymentAccountId is not { } payId || _currentTerms.DebtAccountId is not { } debtId)
        {
            LoanStatus.Text = L.Get("Loan.LinkAccountsFirst");
            return;
        }
        try
        {
            var payAccount = _model.Accounts.Single(a => a.Account.Id == payId).Account;
            var debtAccount = _model.Accounts.Single(a => a.Account.Id == debtId).Account;
            var existing = LoanIntegration.FindExistingSchedules(_currentTerms, _model.Schedules);
            var existingIds = existing.Select(p => p.Id).ToHashSet();
            DateOnly? lastHandled = null;
            if (existingIds.Count > 0)
            {
                var handledDates = _model.ScheduleHistory
                    .Where(h => existingIds.Contains(h.PlanId) && h.Outcome is ScheduleOutcome.Posted or ScheduleOutcome.Skipped)
                    .Select(h => h.OriginalDate)
                    .ToArray();
                if (handledDates.Length > 0) lastHandled = handledDates.Max();
            }
            var plans = LoanIntegration.BuildSchedulePlans(_currentTerms, _currentSummary, payAccount, debtAccount,
                excludeOnOrBefore: lastHandled);
            if (plans.Count == 0)
            {
                LoanStatus.Text = L.Get("Loan.SchedulesAlreadyUpToDate");
                return;
            }

            if (existing.Count > 0 && LoanIntegration.SchedulesMatch(existing, plans))
            {
                LoanStatus.Text = L.Get("Loan.SchedulesAlreadyUpToDate");
                return;
            }

            string FormatAmount(long minor) =>
                $"{ExactMoney.FromMinorUnits(minor, payAccount.Currency).ToString("N" + payAccount.Currency.DecimalPlaces, L.FormatCulture)} {payAccount.Currency.Code}";
            var preview = string.Join("\n", plans.Select(p =>
                p.AmountSchedule is { } series
                    ? $"• {p.Terms.Label} ({p.Terms.Kind}, {series.Count}) — {FormatAmount(series[0])} → {FormatAmount(series[^1])} (Σ {FormatAmount(series.Sum())})"
                    : $"• {p.Terms.Label} ({p.Terms.Kind}) — {FormatAmount(p.Terms.AmountMinor)}"));

            if (existing.Count > 0)
            {
                if (MonetaDialog.Show(this, L.Format("Loan.ConfirmReplaceSchedules", existing.Count, plans.Count, preview),
                        L.Get("Loan.IntegrationTitle"), DialogButtons.YesNo, DialogKind.Question) != DialogChoice.Yes)
                    return;
                var replaced = _model.ReplaceLoanSchedulePlans(existing.Select(p => p.Id).ToArray(), plans);
                LoanStatus.Text = L.Format("Loan.SchedulesGenerated", replaced);
                return;
            }

            if (MonetaDialog.Show(this, L.Format("Loan.ConfirmGenerateSchedules", plans.Count, preview),
                    L.Get("Loan.IntegrationTitle"), DialogButtons.YesNo, DialogKind.Question) != DialogChoice.Yes)
                return;
            var added = _model.AddLoanSchedulePlans(plans);
            LoanStatus.Text = L.Format("Loan.SchedulesGenerated", added);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            LoanStatus.Text = ex.Message;
        }
    }

    private void ExportLoan_Click(object sender, RoutedEventArgs e)
    {
        if (_currentTerms is null || _currentSummary is null) return;
        new ExportPreviewWindow(PrintableContent.LoanSchedule(_currentTerms, _currentSummary, _currentEarly, L.Culture, L.FormatCulture),
            exportTable: true, disclosureWarning: _disclosureWarning) { Owner = this }.ShowDialog();
    }

    private static bool TryParseDecimal(string text, out decimal value)
    {
        var trimmed = text.Trim().Replace("%", "").Trim();
        // Never allow thousands grouping on rate inputs so "3.5" in de-DE can NEVER become "35"!
        const NumberStyles style = NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign;
        return decimal.TryParse(trimmed, style, L.FormatCulture, out value) ||
               decimal.TryParse(trimmed, style, CultureInfo.InvariantCulture, out value);
    }

    public ModalDraftState? CaptureDraftState()
    {
        return new ModalDraftState(
            ModalDraftState.LoanKind,
            _editingId,
            new Dictionary<string, string?>
            {
                ["name"] = LoanName.Text,
                ["currency"] = (LoanCurrency.SelectedItem as Currency)?.Code,
                ["principal"] = LoanPrincipal.Text,
                ["rate"] = LoanRate.Text,
                ["term"] = LoanTerm.Text,
                ["start"] = LoanStart.Text,
                ["frequency"] = LoanFrequency.SelectedIndex.ToString(CultureInfo.InvariantCulture),
                ["kind"] = LoanKind.SelectedIndex.ToString(CultureInfo.InvariantCulture),
                ["fees"] = LoanFees.Text,
                ["insurance"] = LoanInsurance.Text,
                ["paymentAccountId"] = (PaymentAccountBox.SelectedItem as AccountChoice)?.Id?.ToString("D"),
                ["debtAccountId"] = (DebtAccountBox.SelectedItem as AccountChoice)?.Id?.ToString("D")
            });
    }

    public void RestoreDraftState(ModalDraftState state)
    {
        if (state.Kind != ModalDraftState.LoanKind) return;
        if (state.TargetId is { } tid) _editingId = tid;
        var f = state.Fields;
        if (f.TryGetValue("name", out var n) && n is not null) LoanName.Text = n;
        if (f.TryGetValue("currency", out var cc) && cc is not null)
            LoanCurrency.SelectedItem = LoanCurrency.Items.OfType<Currency>().FirstOrDefault(c => c.Code == cc) ?? LoanCurrency.SelectedItem;
        if (f.TryGetValue("principal", out var pr) && pr is not null) LoanPrincipal.Text = pr;
        if (f.TryGetValue("rate", out var r) && r is not null) LoanRate.Text = r;
        if (f.TryGetValue("term", out var tm) && tm is not null) LoanTerm.Text = tm;
        if (f.TryGetValue("start", out var st) && st is not null) LoanStart.Text = st;
        if (f.TryGetValue("frequency", out var fr) && int.TryParse(fr, out var fri) && fri >= 0 && fri < LoanFrequency.Items.Count) LoanFrequency.SelectedIndex = fri;
        if (f.TryGetValue("kind", out var k) && int.TryParse(k, out var ki) && ki >= 0 && ki < LoanKind.Items.Count) LoanKind.SelectedIndex = ki;
        if (f.TryGetValue("fees", out var fe) && fe is not null) LoanFees.Text = fe;
        if (f.TryGetValue("insurance", out var ins) && ins is not null) LoanInsurance.Text = ins;
        if (f.TryGetValue("paymentAccountId", out var pa) && Guid.TryParse(pa, out var pag))
            PaymentAccountBox.SelectedItem = PaymentAccountBox.Items.OfType<AccountChoice>().FirstOrDefault(a => a.Id == pag) ?? PaymentAccountBox.SelectedItem;
        if (f.TryGetValue("debtAccountId", out var da) && Guid.TryParse(da, out var dag))
            DebtAccountBox.SelectedItem = DebtAccountBox.Items.OfType<AccountChoice>().FirstOrDefault(a => a.Id == dag) ?? DebtAccountBox.SelectedItem;
        ComputeCurrent();
    }
}
