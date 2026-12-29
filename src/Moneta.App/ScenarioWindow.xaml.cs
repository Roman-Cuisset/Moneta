using System.Globalization;
using System.Windows;
using Moneta.Core;
using Moneta.Infrastructure.Exports;
using Moneta.Infrastructure.Storage;

namespace Moneta.App;

public partial class ScenarioWindow : Window
{
    private sealed record RowView(string DateText, string BaseBalance, string ModBalance, string Events);

    private readonly DateOnly _startDate;
    private readonly DateOnly _endDate;
    private readonly Currency _target;
    private readonly IReadOnlyDictionary<string, decimal> _startingBalances;
    private readonly IReadOnlyList<Currency> _currencies;
    private readonly IReadOnlyList<ForecastRow> _scheduledRows;
    private readonly IReadOnlyList<BudgetPlan> _budgets;
    private readonly IReadOnlyList<LedgerCategory> _categories;
    private readonly ForecastSourceMode _sourceMode;
    private readonly ForecastFxMode _fxMode;
    private readonly IReadOnlyDictionary<string, decimal>? _rates;
    private readonly IReadOnlyDictionary<string, DateOnly>? _quoteDates;
    private readonly Func<Disclosure, string?>? _disclosureWarning;
    private readonly List<ScenarioOneOff> _oneOffs = [];
    private ScenarioComparison? _lastComparison;

    public ScenarioWindow(
        DateOnly startDate, DateOnly endDate, Currency target,
        IReadOnlyDictionary<string, decimal> startingBalances,
        IReadOnlyList<Currency> currencies,
        IReadOnlyList<ForecastRow> scheduledRows,
        IReadOnlyList<BudgetPlan> budgets,
        IReadOnlyList<LedgerCategory> categories,
        ForecastSourceMode sourceMode, ForecastFxMode fxMode,
        IReadOnlyDictionary<string, decimal>? rates,
        IReadOnlyDictionary<string, DateOnly>? quoteDates,
        Func<Disclosure, string?>? disclosureWarning = null)
    {
        _startDate = startDate;
        _endDate = endDate;
        _target = target;
        _startingBalances = startingBalances;
        _currencies = currencies;
        _scheduledRows = scheduledRows;
        _budgets = budgets;
        _categories = categories;
        _sourceMode = sourceMode;
        _fxMode = fxMode;
        _rates = rates;
        _quoteDates = quoteDates;
        _disclosureWarning = disclosureWarning;
        InitializeComponent();
        OneOffDate.Text = startDate.AddDays(15).ToString(L.DatePattern, L.FormatCulture);
        RunSimulation();
    }

    private void AddOneOff_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var date = ScheduleEditorWindow.ReadDate(OneOffDate.Text);
            var label = string.IsNullOrWhiteSpace(OneOffLabel.Text) ? L.Get("Scenario.OneOffDefault") : OneOffLabel.Text.Trim();
            var amount = MoneyInput.ParseLocalized(OneOffAmount.Text, _target);
            _oneOffs.Add(new(date, label, Math.Abs(amount), _target.Code, IsIncome: false));
            OneOffLabel.Clear();
            OneOffAmount.Clear();
            RunSimulation();
        }
        catch (Exception ex) when (ex is ArgumentException or OverflowException)
        {
            ScenarioStatus.Text = ex.Message;
        }
    }

    private void Run_Click(object sender, RoutedEventArgs e) => RunSimulation();

    private void RunSimulation()
    {
        try
        {
            var incDelta = ParsePct(IncomeDeltaBox.Text);
            var expDelta = ParsePct(ExpenseDeltaBox.Text);
            var scenario = new ScenarioDefinition(L.Get("Scenario.WindowTitle"), incDelta, expDelta, _oneOffs.ToArray());
            var cmp = CashFlowProjectionEngine.Compare(_startDate, _endDate, _target, _startingBalances,
                _currencies, _scheduledRows, _budgets, _categories, _sourceMode, _fxMode, scenario, _rates, _quoteDates);
            _lastComparison = cmp;
            string Amt(decimal? v) => v is { } x ? $"{x.ToString("N" + _target.DecimalPlaces, L.FormatCulture)} {_target.Code}" : L.Get("ReportsWindow.NotAvailable");
            BaseFinalText.Text = Amt(cmp.Baseline.FinalBalance);
            ModFinalText.Text = Amt(cmp.Modified.FinalBalance);
            DeltaFinalText.Text = Amt(cmp.FinalBalanceDelta);
            DeficitStatusText.Text = cmp.Modified.FirstDeficitDate is { } d ? d.ToString(L.DatePattern, L.FormatCulture) : L.Get("Forecast.NoDeficit");

            var baseMap = cmp.Baseline.Points.ToDictionary(p => p.Date);
            var modMap = cmp.Modified.Points.ToDictionary(p => p.Date);
            var dates = baseMap.Keys.Union(modMap.Keys).Order().ToArray();
            ComparisonGrid.ItemsSource = dates.Select(d => new RowView(
                d.ToString(L.DatePattern, L.FormatCulture),
                baseMap.TryGetValue(d, out var b) ? Amt(b.ConsolidatedBalance) : "—",
                modMap.TryGetValue(d, out var m) ? Amt(m.ConsolidatedBalance) : "—",
                modMap.TryGetValue(d, out var m2) ? m2.EventsSummary : "")).ToArray();
            ScenarioStatus.Text = cmp.Modified.FxAssumptionNote;
        }
        catch (Exception ex) when (ex is ArgumentException or OverflowException)
        {
            ScenarioStatus.Text = ex.Message;
        }
    }

    private void Export_Click(object sender, RoutedEventArgs e)
    {
        if (_lastComparison is null) return;
        new ExportPreviewWindow(PrintableContent.Forecast(_lastComparison.Modified, _lastComparison, L.Culture, L.FormatCulture),
            exportTable: true, disclosureWarning: _disclosureWarning) { Owner = this }.ShowDialog();
    }

    private static decimal ParsePct(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return 0m;
        var s = text.Trim().Replace("%", "").Trim();
        const NumberStyles style = NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign;
        return decimal.TryParse(s, style, L.FormatCulture, out var v) ? v
            : decimal.TryParse(s, style, CultureInfo.InvariantCulture, out var v2) ? v2
            : 0m;
    }
}
