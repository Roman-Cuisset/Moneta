using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Moneta.Core;

namespace Moneta.App;

public partial class BudgetEditorWindow : Window, IRecoverableModal
{
    private readonly FinancialDocument _document;
    private readonly Guid _id;
    private readonly TextBox[] _monthBoxes = new TextBox[12];
    internal sealed record Choice(Guid Id, string Label);

    public BudgetPlan? Result { get; private set; }

    public BudgetEditorWindow(FinancialDocument document, DateOnly month, BudgetPlan? original = null, bool duplicate = false,
        IReadOnlyList<Currency>? currencies = null, BudgetPeriodKind? defaultPeriod = null)
    {
        _document = document;
        _id = original is null || duplicate ? Guid.NewGuid() : original.Id;
        InitializeComponent();
        BuildMonthlyCells();
        Heading.Text = duplicate ? L.Get("BudgetEditorWindow.DuplicateBudget") : original is null ? L.Get("BudgetEditorWindow.NewBudget") : L.Get("BudgetEditorWindow.ChangeBudget");
        NameInput.Text = original?.Name ?? "";
        KindInput.SelectedIndex = original?.Kind == BudgetKind.IncomeTarget ? 1 : 0;
        var periodKind = original?.PeriodKind ?? defaultPeriod ?? BudgetPeriodKind.Monthly;
        PeriodInput.SelectedIndex = periodKind switch { BudgetPeriodKind.Annual => 1, BudgetPeriodKind.Custom => 2, _ => 0 };
        var choices = currencies ?? document.Currencies;
        CurrencyInput.ItemsSource = choices;
        var currency = choices.FirstOrDefault(item => item.Code == (original?.CurrencyCode ?? "EUR")) ?? choices.FirstOrDefault();
        CurrencyInput.SelectedItem = currency;
        AmountInput.Text = original is null || currency is null ? "" : MoneyInput.FormatForEdit(ExactMoney.FromMinorUnits(original.PlannedMinor, currency));
        CurrencyInput.SelectionChanged += (_, _) => AmountInput.Clear();

        if (periodKind == BudgetPeriodKind.Annual)
            MonthInput.Text = month.Year.ToString(CultureInfo.InvariantCulture);
        else if (periodKind == BudgetPeriodKind.Custom)
        {
            MonthInput.Text = month.ToString(L.DatePattern, L.FormatCulture);
            EndDateInput.Text = (original?.EndDate ?? month.AddMonths(1).AddDays(-1)).ToString(L.DatePattern, L.FormatCulture);
        }
        else
            MonthInput.Text = month.ToString("MM/yyyy", CultureInfo.InvariantCulture);

        if (original?.MonthlyAllocationsMinor is { Count: 12 } allocs && currency is not null)
        {
            for (var i = 0; i < 12; i++)
                _monthBoxes[i].Text = MoneyInput.FormatForEdit(ExactMoney.FromMinorUnits(allocs[i], currency));
        }
        AlertsEnabledInput.IsChecked = original?.AlertsEnabled ?? true;
        ThresholdsInput.Text = string.Join(", ", (original?.EffectiveThresholds ?? BudgetPlan.DefaultThresholds)
            .Select(t => t.ToString("G29", CultureInfo.InvariantCulture)));

        AccountsInput.ItemsSource = AccountChoices(document);
        CategoriesInput.ItemsSource = CategoryChoices(document);
        if (original is not null)
        {
            foreach (var item in AccountsInput.Items.Cast<Choice>().Where(choice => original.Accounts.Contains(choice.Id))) AccountsInput.SelectedItems.Add(item);
            foreach (var item in CategoriesInput.Items.Cast<Choice>().Where(choice => original.Categories.Contains(choice.Id))) CategoriesInput.SelectedItems.Add(item);
        }
        UpdatePeriodFields();
        UpdateAllocationSum();
        Loaded += (_, _) => { if (duplicate) MonthInput.Focus(); else NameInput.Focus(); };
    }

    private void BuildMonthlyCells()
    {
        for (var i = 0; i < 12; i++)
        {
            var stack = new StackPanel { Margin = new Thickness(0, 0, 6, 4) };
            stack.Children.Add(new TextBlock { Text = L.Culture.DateTimeFormat.GetAbbreviatedMonthName(i + 1), FontSize = 11 });
            var box = new TextBox { MaxLength = 24 };
            box.TextChanged += (_, _) => UpdateAllocationSum();
            _monthBoxes[i] = box;
            stack.Children.Add(box);
            MonthlyCellsGrid.Children.Add(stack);
        }
    }

    private void PeriodKind_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (AnnualAllocationPanel is null) return;
        UpdatePeriodFields();
    }

    private void UpdatePeriodFields()
    {
        var pk = SelectedPeriodKind();
        EndDatePanel.Visibility = pk == BudgetPeriodKind.Custom ? Visibility.Visible : Visibility.Collapsed;
        AnnualAllocationPanel.Visibility = pk == BudgetPeriodKind.Annual ? Visibility.Visible : Visibility.Collapsed;
        MonthLabel.Content = pk switch
        {
            BudgetPeriodKind.Annual => L.Get("ReportsWindow.Year"),
            BudgetPeriodKind.Custom => L.Get("Budget.StartDate"),
            _ => L.Get("BudgetEditorWindow.MonthMmYyyyAccessKey")
        };
    }

    private BudgetPeriodKind SelectedPeriodKind() => PeriodInput.SelectedIndex switch
    {
        1 => BudgetPeriodKind.Annual,
        2 => BudgetPeriodKind.Custom,
        _ => BudgetPeriodKind.Monthly
    };

    private void SplitAnnual_Click(object sender, RoutedEventArgs e)
    {
        if (CurrencyInput.SelectedItem is not Currency currency) return;
        try
        {
            var annualMinor = ExactMoney.ToMinorUnits(MoneyInput.ParseLocalized(AmountInput.Text, currency), currency);
            var split = BudgetAllocation.SplitAnnualExact(annualMinor);
            for (var i = 0; i < 12; i++)
                _monthBoxes[i].Text = MoneyInput.FormatForEdit(ExactMoney.FromMinorUnits(split[i], currency));
            ErrorText.Text = string.Empty;
        }
        catch (ArgumentException ex) { ErrorText.Text = ex.Message; }
    }

    private void ConstantMonthly_Click(object sender, RoutedEventArgs e)
    {
        if (CurrencyInput.SelectedItem is not Currency currency) return;
        try
        {
            var monthlyMinor = ExactMoney.ToMinorUnits(MoneyInput.ParseLocalized(AmountInput.Text, currency), currency);
            var (annual, split) = BudgetAllocation.ConstantMonthly(monthlyMinor);
            AmountInput.Text = MoneyInput.FormatForEdit(ExactMoney.FromMinorUnits(annual, currency));
            for (var i = 0; i < 12; i++)
                _monthBoxes[i].Text = MoneyInput.FormatForEdit(ExactMoney.FromMinorUnits(split[i], currency));
            ErrorText.Text = string.Empty;
        }
        catch (Exception ex) when (ex is ArgumentException or OverflowException) { ErrorText.Text = ex.Message; }
    }

    private void UpdateAllocationSum()
    {
        if (AllocationSumText is null || CurrencyInput.SelectedItem is not Currency currency) return;
        long sum = 0;
        var anyFilled = false;
        foreach (var box in _monthBoxes)
        {
            if (string.IsNullOrWhiteSpace(box.Text)) continue;
            anyFilled = true;
            try { sum = checked(sum + ExactMoney.ToMinorUnits(MoneyInput.ParseLocalized(box.Text, currency), currency)); }
            catch { AllocationSumText.Text = L.Get("Budget.InvalidAllocation"); return; }
        }
        AllocationSumText.Text = anyFilled
            ? L.Format("Budget.AllocationSum", ExactMoney.FromMinorUnits(sum, currency).ToString("N" + currency.DecimalPlaces, L.FormatCulture), currency.Code)
            : string.Empty;
    }

    internal static Choice[] AccountChoices(FinancialDocument document) => document.Accounts.Select((item, index) =>
        new Choice(item.Id, $"{index + 1}. {item.Name} · {item.Currency.Code}" + (item.IsArchived ? L.Get("BudgetEditorWindow.Archived") : ""))).ToArray();

    internal static Choice[] CategoryChoices(FinancialDocument document)
    {
        var names = document.Categories.ToDictionary(item => item.Id, item => item.Name);
        return document.Categories.Select(item => new Choice(item.Id, item.ParentId is { } parent ? $"{names[parent]} › {item.Name}" : item.Name))
            .OrderBy(item => item.Label, StringComparer.CurrentCultureIgnoreCase).ThenBy(item => item.Id).ToArray();
    }

    private void Apply_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (CurrencyInput.SelectedItem is not Currency currency)
                throw new ArgumentException(L.Get("ActiveCurrencies.Required"));
            var periodKind = SelectedPeriodKind();
            DateOnly start;
            DateOnly? end = null;
            if (periodKind == BudgetPeriodKind.Annual)
            {
                if (!int.TryParse(MonthInput.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var year) || year is < 1 or > 9999)
                    throw new ArgumentException(L.Get("ReportCalendar.ValidYear"));
                start = new DateOnly(year, 1, 1);
            }
            else if (periodKind == BudgetPeriodKind.Custom)
            {
                start = ScheduleEditorWindow.ReadDate(MonthInput.Text);
                end = ScheduleEditorWindow.ReadDate(EndDateInput.Text);
            }
            else
            {
                start = ReadMonth(MonthInput.Text);
            }

            long plannedMinor;
            long[]? allocations = null;
            if (periodKind == BudgetPeriodKind.Annual && _monthBoxes.Any(b => !string.IsNullOrWhiteSpace(b.Text)))
            {
                allocations = new long[12];
                long sum = 0;
                for (var i = 0; i < 12; i++)
                {
                    var v = string.IsNullOrWhiteSpace(_monthBoxes[i].Text) ? 0L : ExactMoney.ToMinorUnits(MoneyInput.ParseLocalized(_monthBoxes[i].Text, currency), currency);
                    allocations[i] = v;
                    sum = checked(sum + v);
                }
                plannedMinor = sum;
            }
            else
            {
                plannedMinor = ExactMoney.ToMinorUnits(MoneyInput.ParseLocalized(AmountInput.Text, currency), currency);
            }

            decimal[]? thresholds = null;
            if (!string.IsNullOrWhiteSpace(ThresholdsInput.Text))
            {
                thresholds = ThresholdsInput.Text
                    .Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Select(s => decimal.TryParse(s, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var t) ? t
                        : decimal.TryParse(s, NumberStyles.AllowDecimalPoint, L.FormatCulture, out var t2) ? t2
                        : throw new ArgumentException(L.Get("Budget.InvalidThreshold")))
                    .Distinct()
                    .Order()
                    .ToArray();
            }

            var result = new BudgetPlan(_id, NameInput.Text.Trim(), start, currency.Code, plannedMinor,
                AccountsInput.SelectedItems.Cast<Choice>().Select(item => item.Id).ToArray(),
                CategoriesInput.SelectedItems.Cast<Choice>().Select(item => item.Id).ToArray())
            {
                Kind = KindInput.SelectedIndex == 1 ? BudgetKind.IncomeTarget : BudgetKind.Expense,
                PeriodKind = periodKind,
                EndDate = end,
                MonthlyAllocationsMinor = allocations,
                AlertThresholds = thresholds,
                AlertsEnabled = AlertsEnabledInput.IsChecked == true
            };
            result.Validate(_document.Currencies.Any(item => item.Code == currency.Code) ? _document
                : _document with { Currencies = [.. _document.Currencies, currency] });
            Result = result;
            DialogResult = true;
        }
        catch (Exception error) when (error is ArgumentException or OverflowException) { ErrorText.Text = error.Message; }
    }

    internal static DateOnly ReadMonth(string text)
    {
        var normalized = text.Trim().Replace('.', '/').Replace('-', '/');
        return DateOnly.TryParseExact("01/" + normalized, "dd/MM/yyyy", CultureInfo.InvariantCulture,
            DateTimeStyles.None, out var month) && month != default
            ? month
            : throw new ArgumentException(L.Get("BudgetEditorWindow.EnterTheMonthInMmYyyyFormat"));
    }

    public ModalDraftState? CaptureDraftState()
    {
        var fields = new Dictionary<string, string?>
        {
            ["name"] = NameInput.Text,
            ["kind"] = KindInput.SelectedIndex.ToString(CultureInfo.InvariantCulture),
            ["period"] = PeriodInput.SelectedIndex.ToString(CultureInfo.InvariantCulture),
            ["currency"] = (CurrencyInput.SelectedItem as Currency)?.Code,
            ["amount"] = AmountInput.Text,
            ["month"] = MonthInput.Text,
            ["endDate"] = EndDateInput.Text,
            ["alertsEnabled"] = AlertsEnabledInput.IsChecked == true ? "1" : "0",
            ["thresholds"] = ThresholdsInput.Text
        };
        for (var i = 0; i < 12; i++) fields[$"m{i}"] = _monthBoxes[i]?.Text;
        var ids = new List<Guid>();
        foreach (var item in AccountsInput.SelectedItems.Cast<Choice>()) ids.Add(item.Id);
        // Pack category IDs in Fields as CSV to keep accounts/categories unambiguous.
        fields["accountIds"] = string.Join(",", AccountsInput.SelectedItems.Cast<Choice>().Select(c => c.Id.ToString("D")));
        fields["categoryIds"] = string.Join(",", CategoriesInput.SelectedItems.Cast<Choice>().Select(c => c.Id.ToString("D")));
        return new ModalDraftState(ModalDraftState.BudgetKind, _id, fields, ids.ToArray());
    }

    public void RestoreDraftState(ModalDraftState state)
    {
        if (state.Kind != ModalDraftState.BudgetKind) return;
        var f = state.Fields;
        if (f.TryGetValue("name", out var n) && n is not null) NameInput.Text = n;
        if (f.TryGetValue("kind", out var k) && int.TryParse(k, NumberStyles.Integer, CultureInfo.InvariantCulture, out var ki) && ki is 0 or 1)
            KindInput.SelectedIndex = ki;
        if (f.TryGetValue("period", out var p) && int.TryParse(p, NumberStyles.Integer, CultureInfo.InvariantCulture, out var pi) && pi is >= 0 and <= 2)
            PeriodInput.SelectedIndex = pi;
        if (f.TryGetValue("currency", out var cc) && cc is not null)
            CurrencyInput.SelectedItem = CurrencyInput.Items.OfType<Currency>().FirstOrDefault(c => c.Code == cc) ?? CurrencyInput.SelectedItem;
        if (f.TryGetValue("amount", out var a) && a is not null) AmountInput.Text = a;
        if (f.TryGetValue("month", out var m) && m is not null) MonthInput.Text = m;
        if (f.TryGetValue("endDate", out var ed) && ed is not null) EndDateInput.Text = ed;
        if (f.TryGetValue("alertsEnabled", out var ae)) AlertsEnabledInput.IsChecked = ae == "1";
        if (f.TryGetValue("thresholds", out var th) && th is not null) ThresholdsInput.Text = th;
        for (var i = 0; i < 12; i++)
            if (f.TryGetValue($"m{i}", out var mv) && mv is not null && _monthBoxes[i] is not null)
                _monthBoxes[i].Text = mv;
        if (f.TryGetValue("accountIds", out var accs) && !string.IsNullOrEmpty(accs))
        {
            var set = accs.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(Guid.Parse).ToHashSet();
            AccountsInput.SelectedItems.Clear();
            foreach (var item in AccountsInput.Items.Cast<Choice>().Where(c => set.Contains(c.Id)))
                AccountsInput.SelectedItems.Add(item);
        }
        if (f.TryGetValue("categoryIds", out var cats) && !string.IsNullOrEmpty(cats))
        {
            var set = cats.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(Guid.Parse).ToHashSet();
            CategoriesInput.SelectedItems.Clear();
            foreach (var item in CategoriesInput.Items.Cast<Choice>().Where(c => set.Contains(c.Id)))
                CategoriesInput.SelectedItems.Add(item);
        }
        UpdatePeriodFields();
        UpdateAllocationSum();
    }
}
