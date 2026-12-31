using System.Globalization;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Moneta.Core;
using Moneta.Core.Presentation;
using Moneta.Infrastructure.Exports;
using Moneta.Infrastructure.Storage;

namespace Moneta.App;

public partial class ReportsWindow : Window
{
    public const int DashboardView = -2;
    public const int CalendarView = -1;
    public const int AnnualBudgetView = -3;
    public const int PayeeDistributionView = -4;
    private static CultureInfo DisplayCulture => L.FormatCulture;
    private readonly DocumentWorkspace _workspace;
    private readonly MainViewModel _model;
    private readonly FinancialReportEngine _engine;
    private readonly ReportForecast _forecast;
    private readonly NetWorthEngine _netWorthEngine;
    private readonly Func<Task<bool>> _save;
    private CancellationTokenSource? _operation;
    private RenderedReport? _report;
    private Guid? _predecessor;
    private bool _fromArchive;
    private bool _closed;

    private void ExportReport_Click(object sender, RoutedEventArgs args)
    {
        if (_report is not { Content: var content } rendered)
        {
            Status.Text = L.Get("Export.GenerateReport");
            return;
        }
        new ExportPreviewWindow(PrintableContent.Report(content, L.Get("ReportsWindow.ReportsAndBudgets"), L.Culture, L.FormatCulture,
            rendered.NetWorth, rendered.Indicators),
            exportTable: true, disclosureWarning: _workspace.DisclosureWarning) { Owner = this }.ShowDialog();
    }
    private readonly System.Windows.Threading.DispatcherTimer _categorySaveTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private readonly System.Windows.Threading.DispatcherTimer _categoryRefreshTimer = new() { Interval = TimeSpan.FromMilliseconds(350) };

    public ReportsWindow(DocumentWorkspace workspace, FinancialReportEngine engine, ReportForecast forecast,
        RateProvider provider, Func<Task<bool>> save, int tab = 0)
    {
        _workspace = workspace;
        _model = workspace.Model!;
        _engine = engine;
        _forecast = forecast;
        _netWorthEngine = new NetWorthEngine(App.HistoricalFx);
        _save = save;
        InitializeComponent();
        ChartTemplatesButton.Visibility = workspace.IsProtected ? Visibility.Collapsed : Visibility.Visible;
        GlobalBalance.Connect(workspace, compact: true);
        var snapshot = Saved;
        Target.ItemsSource = _model.DisplayCurrencies;
        Target.SelectedItem = _model.DisplayCurrency ?? _model.DisplayCurrencies.FirstOrDefault();
        CategoryFilter.AllSummary = L.Get("ReportsWindow.AllCategories");
        CategoryFilter.NoneSummary = L.Get("ReportsWindow.NoCategories");
        CategoryFilter.ManySummaryFormat = L.Get("ReportsWindow.CategoryCount");
        PopulateCategories(snapshot);
        CategoryFilter.SelectionChanged += CategoryFilter_Changed;
        _categorySaveTimer.Tick += (_, _) => { _categorySaveTimer.Stop(); SaveCategoryFilter(); };
        _categoryRefreshTimer.Tick += async (_, _) => await RefreshForCategoryChangeAsync();
        Provider.SelectedIndex = provider == RateProvider.Cbr ? 1 : 0;
        var hasRubOrByn = snapshot.Accounts.Any(a => a.Currency.Code is "RUB" or "BYN");
        ProviderPanel.Visibility = hasRubOrByn ? Visibility.Visible : Visibility.Collapsed;
        var dashboard = tab == DashboardView;
        var calendar = tab == CalendarView;
        var annualBudget = tab == AnnualBudgetView;
        var payeeDist = tab == PayeeDistributionView;
        PeriodMonth.ItemsSource = Enumerable.Range(1, 12).Select(L.Culture.DateTimeFormat.GetMonthName).ToArray();
        Period.SelectedIndex = dashboard ? 3 : (calendar || annualBudget) ? 2 : 0;
        CompareMode.SelectedIndex = dashboard ? 1 : 0;
        SetPeriod(Today);
        Grouping.SelectedIndex = payeeDist ? (int)ReportGrouping.Payee : 0;
        PlotMode.SelectedIndex = 0;
        CalendarGrouping.SelectedIndex = CalendarAverage.SelectedIndex = 0;
        PopulateAccounts(selectAll: true);
        BudgetMonth.Text = Today.ToString("MM/yyyy", CultureInfo.InvariantCulture);
        if (annualBudget) BudgetViewModeBox.SelectedIndex = 1;
        UpdateBudgetRows([]);
        UpdateArchives();
        Views.SelectedIndex = dashboard ? 0 : calendar ? 1 : annualBudget ? 8 : payeeDist ? 4 : Math.Clamp(tab + 2, 2, Views.Items.Count - 1);
        ScopePanel.IsExpanded = !calendar && !dashboard && !annualBudget;
        if (calendar) ReportTitle.Text = L.Get("ReportCalendar.Title");
        if (dashboard) ReportTitle.Text = L.Get("Reports.Dashboard");
        if (annualBudget) ReportTitle.Text = L.Get("Budget.AnnualTitle");
        Status.Text = L.Get("ReportsWindow.ChooseThePerimeterThenGenerateTheReportSaved");
        BuildCalendarColumns(ReportContent.CalendarMonths(ScheduleEditorWindow.ReadDate(StartDate.Text),
            ScheduleEditorWindow.ReadDate(EndDate.Text)));
        Loaded += (_, _) =>
        {
            if (calendar || dashboard) Generate_Click(Generate, new RoutedEventArgs());
            else Generate.Focus();
        };
        Closed += (_, _) =>
        {
            _closed = true;
            _operation?.Cancel();
            _categoryRefreshTimer.Stop();
            if (_categorySaveTimer.IsEnabled) { _categorySaveTimer.Stop(); SaveCategoryFilter(); }
        };
        UpdateActions();
    }

    private static string CategoryPreferenceKey(Guid documentId) => documentId.ToString("D");

    private void PopulateCategories(FinancialDocument snapshot)
    {
        var roots = snapshot.Categories.Where(item => item.ParentId is null)
            .OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(item => item.Id).ToArray();
        var choices = new List<CheckListChoice>();
        foreach (var root in roots)
        {
            choices.Add(new(root.Id, root.Name));
            foreach (var child in snapshot.Categories.Where(item => item.ParentId == root.Id)
                         .OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(item => item.Id))
                choices.Add(new(child.Id, child.Name, IsChild: true));
        }
        if (!_workspace.IsProtected && App.Settings.Current.ReportCategoryFilters.TryGetValue(CategoryPreferenceKey(snapshot.Id), out var preference))
            CategoryFilter.SetItems(choices, preference.All, preference.Ids);
        else
            CategoryFilter.SetItems(choices, allMode: true, selection: null);
    }

    private void CategoryFilter_Changed(object? sender, EventArgs e)
    {
        _categorySaveTimer.Stop();
        _categorySaveTimer.Start();
        if (!IsLoaded || _report is null || _fromArchive) return;
        _categoryRefreshTimer.Stop();
        _categoryRefreshTimer.Start();
    }

    private async Task RefreshForCategoryChangeAsync()
    {
        _categoryRefreshTimer.Stop();
        if (_closed) return;
        if (_operation is not null)
        {
            _categoryRefreshTimer.Start();
            return;
        }
        if (_report is null || _fromArchive || !IsLoaded) return;
        await Run(L.Get("ReportsWindow.ReportGeneration"), async token =>
        {
            var criteria = ReadCriteria();
            if (criteria.Accounts.Count == 0 && Views.SelectedItem == CalendarTab)
            {
                if (_calendar is null) ClearCalendar(criteria);
                Status.Text = L.Get("ReportCalendar.ChooseAccounts");
                return;
            }
            // Reuse the existing generation path with cached quotations only: no repetitive network queries.
            await GenerateReport(criteria, HistoricalRateAccess.CacheOnly, null, token);
        });
    }

    private void SaveCategoryFilter()
    {
        if (_workspace.IsProtected) return;
        var key = CategoryPreferenceKey(Saved.Id);
        var selection = CategoryFilter.Selection;
        var preference = new CategoryFilterPreference(selection is null, selection ?? Array.Empty<Guid>());
        var previous = App.Settings.Current.ReportCategoryFilters;
        if (previous.TryGetValue(key, out var existing) && existing.All == preference.All &&
            existing.Ids.Order().SequenceEqual(preference.Ids.Order())) return;
        var updated = new Dictionary<string, CategoryFilterPreference>(previous) { [key] = preference };
        App.SaveSettings(App.Settings.Current with { ReportCategoryFilters = updated }, this);
    }

    private FinancialDocument Saved => _workspace.SavedSnapshot!;
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);
    private RateProvider SelectedProvider => Provider.SelectedIndex == 1 ? RateProvider.Cbr : RateProvider.Nbrb;
    private HistoricalRateAccess Access => Network.IsChecked == true ? HistoricalRateAccess.FetchMissing : HistoricalRateAccess.CacheOnly;

    private void PopulateAccounts(bool selectAll)
    {
        var selected = Accounts.SelectedItems.Cast<BudgetEditorWindow.Choice>().Select(item => item.Id).ToHashSet();
        var snapshot = Saved;
        var visible = snapshot.Accounts.Where(item => Archived.IsChecked == true || !item.IsArchived).Select(item => item.Id).ToHashSet();
        Accounts.ItemsSource = BudgetEditorWindow.AccountChoices(snapshot).Where(item => visible.Contains(item.Id)).ToArray();
        foreach (var item in Accounts.Items.Cast<BudgetEditorWindow.Choice>().Where(item => selectAll || selected.Contains(item.Id)))
            Accounts.SelectedItems.Add(item);
    }

    private void Archived_Changed(object sender, RoutedEventArgs e) { if (Accounts is not null) PopulateAccounts(false); }
    private void AllAccounts_Click(object sender, RoutedEventArgs e) => PopulateAccounts(true);
    private void Period_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (StartDate is null || EndDate is null) return;
        var isCustom = Period.SelectedIndex == 4;
        var selected = ReadKnownDate();
        if (e.RemovedItems.Count > 0 && !ReferenceEquals(e.RemovedItems[0], Period.Items[4]) &&
            TryPresetDate(out var preset))
        {
            var oldIndex = Period.Items.IndexOf(e.RemovedItems[0]);
            var previous = PresetBounds(preset, oldIndex);
            selected = previous.End;
            if (isCustom) ShowPeriod(previous.Start, previous.End);
        }
        if (!isCustom) SetPeriod(selected);
        CustomPeriod.Visibility = isCustom ? Visibility.Visible : Visibility.Collapsed;
        PresetPeriod.Visibility = isCustom ? Visibility.Collapsed : Visibility.Visible;
        PeriodMonthPicker.Visibility = Period.SelectedIndex == 2 ? Visibility.Collapsed : Visibility.Visible;
    }

    private DateOnly ReadKnownDate() => DateOnly.TryParseExact(StartDate.Text, L.DatePattern, DisplayCulture,
        DateTimeStyles.None, out var parsed) ? parsed : Today;

    private bool TryPresetDate(out DateOnly date)
    {
        date = default;
        if (!int.TryParse(PeriodYear.Text, NumberStyles.None, DisplayCulture, out var year) || year is < 1 or > 9999) return false;
        date = new(year, Math.Max(1, PeriodMonth.SelectedIndex + 1), 1);
        return true;
    }

    private void PeriodYear_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        Generate_Click(Generate, new RoutedEventArgs());
    }
    private void PreviousPeriod_Click(object sender, RoutedEventArgs e) => ShiftPeriod(-1);
    private void NextPeriod_Click(object sender, RoutedEventArgs e) => ShiftPeriod(1);
    private void ShiftPeriod(int step)
    {
        if (_operation is not null) return;
        try
        {
            var (start, end) = PeriodBounds();
            if (Period.SelectedIndex == 4)
            {
                var length = end.DayNumber - start.DayNumber + 1;
                if (length < 1) throw new ArgumentException(L.Get("ReportsWindow.CheckTheOrderOfTheDatesOfThe"));
                ShowPeriod(start.AddDays(step * length), end.AddDays(step * length));
            }
            else SetPeriod(start.AddMonths(step * (Period.SelectedIndex is 2 or 3 ? 12 : Period.SelectedIndex == 1 ? 3 : 1)));
            if (Views.SelectedItem == CalendarTab || Views.SelectedItem == DashboardTab) Generate_Click(Generate, new RoutedEventArgs());
        }
        catch (ArgumentException error) { Status.Text = error.Message; }
    }

    private void SetPeriod(DateOnly date)
    {
        var (start, end) = PresetBounds(date, Period.SelectedIndex);
        PeriodYear.Text = end.Year.ToString(DisplayCulture);
        PeriodMonth.SelectedIndex = end.Month - 1;
        ShowPeriod(start, end);
    }

    private static (DateOnly Start, DateOnly End) PresetBounds(DateOnly date, int index)
    {
        var preset = index switch
        {
            0 => ReportPeriodPreset.Month,
            1 => ReportPeriodPreset.Quarter,
            2 => ReportPeriodPreset.Year,
            3 => ReportPeriodPreset.Last12Months,
            _ => ReportPeriodPreset.Custom
        };
        var range = PeriodRange.ForPreset(date, preset);
        return (range.Start, range.End);
    }

    private void ShowPeriod(DateOnly start, DateOnly end)
    {
        StartDate.Text = start.ToString(L.DatePattern, DisplayCulture);
        EndDate.Text = end.ToString(L.DatePattern, DisplayCulture);
    }

    private (DateOnly Start, DateOnly End) PeriodBounds()
    {
        if (Period.SelectedIndex == 4)
            return (ScheduleEditorWindow.ReadDate(StartDate.Text), ScheduleEditorWindow.ReadDate(EndDate.Text));
        if (!TryPresetDate(out var date)) throw new ArgumentException(L.Get("ReportCalendar.ValidYear"));
        return PresetBounds(date, Period.SelectedIndex);
    }

    private ReportComparisonMode SelectedComparison => CompareMode.SelectedIndex switch
    {
        1 => ReportComparisonMode.PreviousPeriod,
        2 => ReportComparisonMode.PreviousYear,
        _ => ReportComparisonMode.None
    };

    private ReportCriteria ReadCriteria()
    {
        var period = PeriodBounds();
        var criteria = new ReportCriteria(period.Start, period.End,
            Accounts.SelectedItems.Cast<BudgetEditorWindow.Choice>().Select(item => item.Id).Order().ToArray(),
            Archived.IsChecked == true, null, (Target.SelectedItem as Currency) ?? throw new ArgumentException(L.Get("ActiveCurrencies.Required")), SelectedProvider);
        return criteria with { CategoryIds = CategoryFilter.Selection };
    }

    private async void Generate_Click(object sender, RoutedEventArgs e) => await Run(L.Get("ReportsWindow.ReportGeneration"), async token =>
    {
        var criteria = ReadCriteria();
        if (criteria.Accounts.Count == 0 && Views.SelectedItem == CalendarTab)
        {
            if (_calendar is null) ClearCalendar(criteria);
            Status.Text = L.Get("ReportCalendar.ChooseAccounts");
            return;
        }
        await GenerateReport(criteria, Access, null, token, fetchComparison: Access == HistoricalRateAccess.FetchMissing);
    });

    private async void DashFetchComparison_Click(object sender, RoutedEventArgs e) => await Run(L.Get("ReportsWindow.ReportGeneration"), async token =>
    {
        var criteria = ReadCriteria();
        await GenerateReport(criteria, HistoricalRateAccess.FetchMissing, null, token, fetchComparison: true);
    });

    private async Task GenerateReport(ReportCriteria criteria, HistoricalRateAccess access, Guid? predecessor, CancellationToken token, bool fetchComparison = false)
    {
        var snapshot = Saved;
        var observed = Today;
        criteria = criteria with { ObservedThrough = observed };
        var drafts = DraftPostings();
        var grouping = (ReportGrouping)CalendarGrouping.SelectedIndex;
        var comparisonMode = SelectedComparison;
        var comparisonRange = PeriodRange.ForComparison(criteria.From, criteria.Through, comparisonMode);
        var data = await Task.Run(async () =>
        {
            var source = _workspace.WithReader((reader, ct) =>
                MonetaFile.ReadReport(reader, snapshot, criteria, cancellationToken: ct, includeFutureBookedFlows: true), token);
            var future = ReportContent.CalendarFutureFlows(source.Flows.Where(row => row.Input.Date > criteria.ObservedThrough), criteria.Target);
            if (future.Length > 0)
                source = source with { Flows = source.Flows.Where(row => row.Input.Date <= criteria.ObservedThrough).ToArray() };
            var report = await _engine.GenerateAsync(criteria, source, access, token).ConfigureAwait(false);

            // Historical net worth series (single chronological SQLite pass + batched FX lookup).
            var snapDates = NetWorthSeries.BuildSnapshotDates(criteria.From, criteria.Through, observed);
            NetWorthSeries? netWorth = null;
            if (snapDates.Length > 0)
            {
                var nativeHistory = _workspace.WithReader((reader, ct) =>
                    MonetaFile.ReadNetWorthHistory(reader, snapshot, criteria.Accounts, criteria.IncludeArchived, snapDates, ct), token);
                netWorth = await _netWorthEngine.ComputeAsync(nativeHistory, criteria.Target, criteria.Provider,
                    report.Criteria.RatePairs, access == HistoricalRateAccess.Refresh ? HistoricalRateAccess.FetchMissing : access, token)
                    .ConfigureAwait(false);
                netWorth = await new InvestmentValuation(App.HistoricalFx).IncludeInNetWorthAsync(snapshot, netWorth, snapDates,
                    criteria.Target, criteria.Provider, access == HistoricalRateAccess.Refresh ? HistoricalRateAccess.FetchMissing : access, token)
                    .ConfigureAwait(false);
            }

            // Optional period comparison (cached rates only by default to avoid doubling network requests;
            // only fetches missing quotes when the user explicitly requests online completion).
            ReportContent? comparisonReport = null;
            NetWorthSeries? comparisonNetWorth = null;
            if (comparisonRange is not null && comparisonRange.Start <= observed)
            {
                var compAccess = fetchComparison ? HistoricalRateAccess.FetchMissing : HistoricalRateAccess.CacheOnly;
                var compCriteria = criteria with { From = comparisonRange.Start, Through = comparisonRange.End, ObservedThrough = observed };
                var compSource = _workspace.WithReader((reader, ct) =>
                    MonetaFile.ReadReport(reader, snapshot, compCriteria, cancellationToken: ct), token);
                comparisonReport = await _engine.GenerateAsync(compCriteria, compSource, compAccess, token).ConfigureAwait(false);
                var compDates = NetWorthSeries.BuildSnapshotDates(comparisonRange.Start, comparisonRange.End, observed);
                if (compDates.Length > 0)
                {
                    var compHistory = _workspace.WithReader((reader, ct) =>
                        MonetaFile.ReadNetWorthHistory(reader, snapshot, criteria.Accounts, criteria.IncludeArchived, compDates, ct), token);
                    comparisonNetWorth = await _netWorthEngine.ComputeAsync(compHistory, criteria.Target, criteria.Provider,
                        report.Criteria.RatePairs, compAccess, token).ConfigureAwait(false);
                    comparisonNetWorth = await new InvestmentValuation(App.HistoricalFx).IncludeInNetWorthAsync(snapshot, comparisonNetWorth,
                        compDates, criteria.Target, criteria.Provider, compAccess, token).ConfigureAwait(false);
                }
            }

            return RenderedReport.Create(report, future, grouping, observed, token, netWorth, comparisonReport, comparisonNetWorth, comparisonMode);
        }, token);
        token.ThrowIfCancellationRequested();
        ShowReport(data, predecessor, false);
        var month = new DateOnly(criteria.From.Year, criteria.From.Month, 1);
        BudgetMonth.Text = month.ToString("MM/yyyy", CultureInfo.InvariantCulture);
        var budgets = await CalculateBudgets(month, access == HistoricalRateAccess.Refresh ? HistoricalRateAccess.FetchMissing : access, token, data.Content);
        var forecast = await ProjectForecast(snapshot, criteria, false, HistoricalRateAccess.CacheOnly, drafts, token);
        token.ThrowIfCancellationRequested();
        UpdateBudgetRows(budgets);
        ShowForecast(forecast);
        Status.Text = predecessor is null ? L.Get("ReportsWindow.ReportGeneratedFromTheSavedDocument") : L.Get("ReportsWindow.RecalculationReadyFigTheResultsToKeepThis");
    }

    private void ShowReport(RenderedReport value, Guid? predecessor, bool frozen)
    {
        _report = value;
        _fromArchive = frozen;
        _predecessor = predecessor;
        ShowCalendar(value.Calendar);
        ShowDashboard(value, frozen);
        FutureFlowsNotice.Visibility = value.Future.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        FutureFlowsNotice.Text = L.Get("ReportCalendar.FutureDetails");
        var criteria = value.Content.Criteria;
        var target = criteria.Target;
        var total = value.Total;
        var missingStock = value.Content.Balances.Count(row => !row.Converted.HasValue);
        ScopeText.Text = L.Format("ReportsWindow.0MmDdYyyyTo1MmDd", (criteria.From), (criteria.Through), (criteria.Accounts.Count), (target.Code), (value.Content.Version == 1 ? RateRules.ProviderName(criteria.Provider) : L.Get("Fx.Sources") + " · RUB/BYN " + RateRules.ProviderName(criteria.Provider)));
        var coverage = total.Eligible == 0 ? L.Get("ReportsWindow.NoEligibleFlows") :
            L.Format("ReportsWindow.0N01N0ValuedFlow2N1", (total.Valued), (total.Eligible), ((decimal)total.Valued * 100 / total.Eligible)) +
            (total.Missing == 0 ? "" : L.Format("ReportsWindow.0N0NoValueSeeFlowAndPrice", (total.Missing)));
        var complete = total.Complete && missingStock == 0;
        CoverageCard.SetResourceReference(System.Windows.Controls.Border.BackgroundProperty, complete ? "AccentSoftBrush" : "WarningSurfaceBrush");
        Coverage.SetResourceReference(ForegroundProperty, complete ? "TextBrush" : "WarningBrush");
        CoverageCard.Visibility = Visibility.Visible;
        Coverage.Text = (complete ? L.Get("ReportsWindow.FullReport") : L.Get("ReportsWindow.IncompleteReportKnownAmountsOnly")) +
            coverage + (missingStock == 0 ? "" : L.Format("ReportsWindow.0N0BalanceSWithoutConversionSeeBalances", (missingStock)));
        IncomeText.Text = Money(total.Income, target);
        ExpenseText.Text = Money(total.Expense, target);
        NetText.Text = total.Complete ? Money(total.Net, target) : L.Get("ReportsWindow.NotAvailable");
        TopCategories.Text = string.Join(Environment.NewLine, value.Groups[ReportGrouping.Category].Where(row => row.Total.Expense > 0)
            .OrderByDescending(row => row.Total.Expense).Take(4).Select(row => $"{row.Label} · {Money(row.Total.Expense, target)}"));
        if (TopCategories.Text.Length == 0) TopCategories.Text = L.Get("ReportsWindow.NoExpenditureValuedOverThePeriod");
        BalanceSummary.Text = value.Consolidated is { } stock ? L.Format("ReportsWindow.ConsolidatedBalanceAt0MmDdYyyy1", (criteria.Through), (Money(stock, target)))
            : L.Format("ReportsWindow.ConsolidatedBalanceNotAvailableOn0MmDd", (criteria.Through), (missingStock));
        BalanceSummary.Text += L.Get("ReportsWindow.TheCategoryFilterCoversOnlyFlows");
        Balances.ItemsSource = value.Content.Balances.Select(line => new LineView(value.Content, line)).ToArray();
        ShowFlows();
        ShowGroups();
        ShowPlot();
        if (frozen)
        {
            Forecasts.ItemsSource = null;
            ForecastMonths.ItemsSource = null;
            ForecastSummary.Text = L.Get("ReportsWindow.TheProofFreezesTheFlowsAndBalancesThe");
            UpcomingText.Text = L.Get("ReportsWindow.FixedReportForecastsAreSeparated");
            BudgetAlert.Text = L.Get("ReportsWindow.FixedReportMonthlyBudgetsRemainSearchableSeparately");
        }
        UpdateActions();
    }

    private void ShowDashboard(RenderedReport value, bool frozen)
    {
        var criteria = value.Content.Criteria;
        var target = criteria.Target;
        var ind = value.Indicators;
        DashboardScope.Text = $"{criteria.From.ToString("d", DisplayCulture)} – {criteria.Through.ToString("d", DisplayCulture)}  ·  {target.Code}  ·  {criteria.Accounts.Count:N0}";
        DashboardPeriodBadge.Visibility = ind.PeriodIncomplete ? Visibility.Visible : Visibility.Collapsed;
        DashboardPeriodBadge.Text = ind.PeriodIncomplete ? L.Get("Reports.IncompletePeriod") : string.Empty;

        var na = L.Get("ReportsWindow.NotAvailable");
        // For an in-progress period (Through > ObservedThrough), display the latest observed historical net worth (as of today)
        // instead of failing on the future end date; missing real rates still strictly show Not Available.
        var latest = value.NetWorth?.Latest;
        var useObservedSnapshot = !frozen && latest is not null && (ind.PeriodIncomplete || latest.Portfolios.Count != 0);
        var nwValue = useObservedSnapshot ? value.NetWorth!.Latest!.NetWorth : ind.NetWorth;
        var assetsValue = useObservedSnapshot ? latest!.Portfolios.Count != 0 ? latest.LiquidAssets : latest.Assets : ind.TotalAssets;
        var liabilitiesValue = useObservedSnapshot ? value.NetWorth!.Latest!.Liabilities : ind.TotalLiabilities;
        var consolidatedValue = useObservedSnapshot ? value.NetWorth!.Latest!.NetWorth : value.Consolidated;
        var balancesComplete = useObservedSnapshot ? value.NetWorth!.Latest!.IsComplete : ind.BalancesComplete;
        var missingBalanceCount = useObservedSnapshot ? latest!.MissingCurrencies.Count : ind.MissingBalanceCount;
        var balanceAsOf = useObservedSnapshot ? value.NetWorth!.Latest!.Date : criteria.Through;

        DashNetWorth.Text = nwValue is { } nw ? Money(nw, target) : na;
        DashAssets.Text = assetsValue is { } assets ? Money(assets, target) : na;
        DashInvestments.Text = frozen ? na : latest?.Investments is { } investments ? Money(investments, target) : na;
        DashLiabilities.Text = liabilitiesValue is { } liab ? Money(liab, target) : na;
        DashConsolidated.Text = consolidatedValue is { } cons ? Money(cons, target) : na;

        DashAssetsNote.Text = assetsValue.HasValue ? L.Get("Reports.PositiveBalances") : L.Format("Reports.MissingBalancesCount", missingBalanceCount);
        DashLiabilitiesNote.Text = liabilitiesValue.HasValue ? L.Get("Reports.NegativeBalances") : na;
        DashBalanceWarning.Text = balancesComplete ? L.Format("Reports.AsOfDate", balanceAsOf.ToString("d", DisplayCulture)) : L.Format("Reports.MissingBalancesCount", missingBalanceCount);
        if (latest is { MissingInvestmentCount: > 0 })
            DashBalanceWarning.Text = L.Format("Investments.MissingPositions", latest.MissingInvestmentCount);

        DashIncome.Text = Money(ind.Income, target);
        DashExpense.Text = Money(ind.Expenses, target);
        DashNetSavings.Text = ind.FlowsComplete ? Money(ind.NetSavings, target) : na;
        DashSavingsRate.Text = ind.SavingsRate is { } sr ? $"{sr.ToString("N1", DisplayCulture)} %" : na;
        DashSavingsNote.Text = ind.SavingsRate.HasValue
            ? L.Format("Reports.MonthsCount", ind.ElapsedMonths)
            : !ind.FlowsComplete ? L.Format("Reports.MissingFlowsCount", ind.MissingFlowCount) : L.Get("Reports.SavingsRateUnavailable");

        // Comparison deltas (only when comparison mode is active and not replaying a frozen report).
        string FormatDelta(ComparisonDelta? delta)
        {
            if (frozen || delta is null || delta.Absolute is not { } abs) return string.Empty;
            var sign = abs > 0 ? "+" : "";
            var pct = delta.Percent is { } p ? $" ({sign}{p.ToString("N1", DisplayCulture)} %)" : "";
            return $"{sign}{Money(abs, target)}{pct}" + (delta.IsIncomplete ? " *" : "");
        }

        if (value.Comparison is { } comp && !frozen)
        {
            var prevInd = FinancialIndicators.Compute(comp, Today);
            var prevNw = value.ComparisonNetWorth?.Latest is { } compLatest ? compLatest.NetWorth : prevInd.NetWorth;
            DashNetWorthDelta.Text = FormatDelta(ComparisonDelta.Compute(nwValue, prevNw, ind.PeriodIncomplete || prevInd.PeriodIncomplete));
            DashIncomeDelta.Text = FormatDelta(ComparisonDelta.Compute(ind.Income, prevInd.Income, !ind.FlowsComplete || !prevInd.FlowsComplete));
            DashExpenseDelta.Text = FormatDelta(ComparisonDelta.Compute(ind.Expenses, prevInd.Expenses, !ind.FlowsComplete || !prevInd.FlowsComplete));
            DashNetDelta.Text = FormatDelta(ComparisonDelta.Compute(ind.FlowsComplete ? ind.NetSavings : null, prevInd.FlowsComplete ? prevInd.NetSavings : null));
        }
        else
        {
            DashNetWorthDelta.Text = DashIncomeDelta.Text = DashExpenseDelta.Text = DashNetDelta.Text = string.Empty;
        }

        // Mini charts on dashboard.
        DashNetWorthPlot.SetNetWorthData(value.NetWorth?.Points ?? [], target, value.ComparisonNetWorth?.Points);
        DashExpensePlot.SetData(value.Donut, target, ReportPlots.ModeDonut);

        // Monthly averages text.
        DashAveragesText.Text = string.Join(Environment.NewLine,
            $"{L.Get("Reports.MonthlyAvgIncome")}: {(ind.MonthlyAverageIncome is { } ai ? Money(ai, target) : na)}",
            $"{L.Get("Reports.MonthlyAvgExpense")}: {(ind.MonthlyAverageExpenses is { } ae ? Money(ae, target) : na)}",
            $"{L.Get("Reports.MonthlyAvgNet")}: {(ind.MonthlyAverageNetSavings is { } an ? Money(an, target) : na)}");

        // FX Decomposition text.
        if (value.NetWorth?.Decomposition is { } dec)
        {
            DashFxText.Text = string.Join(Environment.NewLine,
                $"{L.Get("Reports.FlowEffect")}: {Money(dec.FlowEffect, target)}",
                $"{L.Get("Reports.FxEffect")}: {Money(dec.FxEffect, target)}",
                $"{L.Get("Reports.TotalChange")}: {Money(dec.TotalChange, target)}",
                $"{L.Get("Reports.RoundingResidual")}: {Money(dec.RoundingResidual, target)}",
                L.Get("Reports.FlowEffectNote"));
        }
        else
        {
            DashFxText.Text = frozen ? L.Get("ReportsWindow.TheProofFreezesTheFlowsAndBalancesThe") : L.Get("Reports.FxDecompositionUnavailable");
        }

        // Surface explicit CacheOnly missing rates for the comparison period (currencies + dates) with an explicit fetch action.
        var compMissing = !frozen && value.ComparisonNetWorth is { HasMissingPoints: true };
        var compFlowMissing = !frozen && value.Comparison is { } cmp && !cmp.Totals().Complete;
        if (compMissing || compFlowMissing)
        {
            var missingCodes = new SortedSet<string>(StringComparer.Ordinal);
            if (value.ComparisonNetWorth is { } cnw)
                foreach (var c in cnw.MissingCurrencies) missingCodes.Add(c);
            if (value.Comparison is { } cmp2)
                foreach (var f in cmp2.Flows.Where(r => !r.Converted.HasValue)) missingCodes.Add(f.Input.SourceCode);
            var dateSpan = value.Comparison is { } cr
                ? $"{cr.Criteria.From.ToString("d", DisplayCulture)} – {cr.Criteria.Through.ToString("d", DisplayCulture)}"
                : string.Empty;
            DashFxText.Text += Environment.NewLine + L.Format("Reports.ComparisonCacheMissing",
                $"{string.Join(", ", missingCodes)} · {dateSpan}");
        }
        if (DashFetchComparisonBtn is not null)
            DashFetchComparisonBtn.Visibility = (compMissing || compFlowMissing) ? Visibility.Visible : Visibility.Collapsed;

        // Assets by currency grid.
        DashCurrencyGrid.ItemsSource = (value.NetWorth?.LatestCurrencyBreakdown ?? [])
            .Select(item => new
            {
                item.CurrencyCode,
                Native = item.NativeTotal.ToString("G29", DisplayCulture),
                Converted = item.ConvertedTotal is { } cv ? Money(cv, target) : na,
                item.AccountCount
            }).ToArray();
        var portfolios = latest?.Portfolios ?? [];
        DashPortfolioBreakdown.Visibility = !frozen && portfolios.Count != 0 ? Visibility.Visible : Visibility.Collapsed;
        DashPortfolioGrid.ItemsSource = portfolios.Select(item => new
        {
            item.Name,
            Value = item.Value is { } amount ? Money(amount, target) : na
        }).ToArray();

        if (DashBudgetSummary is not null)
        {
            var budgetCount = _model.Budgets.Count;
            var overlaps = BudgetOverlap.Detect(_model.Budgets, _model.Categories).Count;
            DashBudgetSummary.Text = budgetCount == 0
                ? L.Get("Budget.NoneConfigured")
                : L.Format("Budget.DashboardLine", budgetCount, overlaps);
        }
        if (DashLoanSummary is not null)
        {
            var loans = _model.Loans;
            if (loans.Count == 0) DashLoanSummary.Text = L.Get("Loan.NoneConfigured");
            else
            {
                var cur = loans.GroupBy(l => l.CurrencyCode).Select(g =>
                {
                    var c = _model.ResolveCurrency(g.Key);
                    var sum = g.Sum(l => ExactMoney.FromMinorUnits(l.PrincipalMinor, c));
                    return $"{sum.ToString("N" + c.DecimalPlaces, DisplayCulture)} {c.Code}";
                });
                DashLoanSummary.Text = L.Format("Loan.DashboardLine", loans.Count, string.Join(" · ", cur));
            }
        }
    }

    private void ShowFlows()
    {
        if (_report is not { } view || Flows is null) return;
        Flows.ItemsSource = MissingOnly.IsChecked == true ? view.Missing : view.Lines;
    }
    private void Missing_Changed(object sender, RoutedEventArgs e) => ShowFlows();
    private void Grouping_Changed(object sender, SelectionChangedEventArgs e) => ShowGroups();
    private void ShowGroups()
    {
        if (_report is not { } view || Groups is null || Grouping.SelectedIndex < 0) return;
        Groups.ItemsSource = view.Groups[(ReportGrouping)Grouping.SelectedIndex].Select(row => new GroupView(row, view.Content.Criteria.Target)).ToArray();
    }
    private void Plot_Changed(object sender, SelectionChangedEventArgs e) => ShowPlot();
    private void PrintChart_Click(object sender, RoutedEventArgs e)
    {
        if (_report is not { Content.Criteria: var criteria } || PlotMode.SelectedItem is not ComboBoxItem { Content: string title })
        {
            Status.Text = L.Get("Export.GenerateReport");
            return;
        }
        if (!DisclosureGuard.Confirm(this, _workspace.DisclosureWarning, Disclosure.Preview, L.Get("Export.PrintPreview"))) return;
        if (_closed || _workspace.IsLocked) return;
        var context = $"{criteria.From.ToString(L.DatePattern, DisplayCulture)} – {criteria.Through.ToString(L.DatePattern, DisplayCulture)} · {criteria.Target.Code}";
        var content = new PrintableContent(L.Get("Common.Charts"), context, L.Culture, [])
        {
            FormatCulture = DisplayCulture,
            Charts = [Plots.CaptureForPrint(title, ChartNotice.Text)]
        };
        new ExportPreviewWindow(content, landscape: true, disclosureWarning: _workspace.DisclosureWarning) { Owner = this }.ShowDialog();
    }
    private void ShowPlot()
    {
        if (_report is not { } view || Plots is null || PlotMode.SelectedIndex < 0) return;
        var mode = PlotMode.SelectedIndex;
        var target = view.Content.Criteria.Target;
        switch (mode)
        {
            case ReportPlots.ModeNetWorthLine:
                Plots.SetNetWorthData(view.NetWorth?.Points ?? [], target, view.ComparisonNetWorth?.Points);
                ChartNotice.Text = view.NetWorth is { HasMissingPoints: true } nw
                    ? L.Format("Reports.NetWorthMissingNotice", string.Join(", ", nw.MissingCurrencies))
                    : L.Get("Reports.NetWorthChartNote");
                break;
            case ReportPlots.ModeCumulativeFlow:
                Plots.SetCumulativeData(view.Cumulative, target);
                ChartNotice.Text = !view.Total.Complete
                    ? L.Get("ReportsWindow.IncompleteReportGraphsOfKnownAmountsOnlyMonth")
                    : L.Get("Reports.CumulativeChartNote");
                break;
            case ReportPlots.ModeAssetsLiabilities:
                Plots.SetAssetsLiabilitiesData(view.NetWorth?.Latest?.Accounts ?? [], target);
                ChartNotice.Text = view.Indicators.BalancesComplete
                    ? L.Get("Reports.AssetsLiabilitiesChartNote")
                    : L.Format("Reports.MissingBalancesCount", view.Indicators.MissingBalanceCount);
                break;
            default:
                var groups = mode == ReportPlots.ModeDonut ? view.Donut : view.Groups[ReportGrouping.Month];
                Plots.SetData(groups, target, mode);
                ChartNotice.Text = !view.Total.Complete
                    ? L.Get("ReportsWindow.IncompleteReportGraphsOfKnownAmountsOnlyMonth")
                    : L.Get("ReportsWindow.TheGraphsShowTheRoundedLinesOfThe");
                break;
        }
    }

    private void Detail_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (sender is not DataGrid grid) return;
        var label = ReferenceEquals(grid, Flows) ? FlowEvidence : BalanceEvidence;
        if (label is not null) label.Text = (grid.SelectedItem as LineView)?.Evidence ?? L.Get("ReportsWindow.SelectALineToSeeItsOrigin");
    }

    private ForecastDisplay? _lastForecastDisplay;
    private CashFlowProjectionResult? _lastProjection;
    private IReadOnlyList<ForecastRow> _lastForecastRows = [];
    private IReadOnlyDictionary<string, decimal>? _lastForecastRates;
    private IReadOnlyDictionary<string, DateOnly>? _lastForecastQuoteDates;
    private IReadOnlyList<AnnualBudgetRow> _lastAnnualBudgets = [];
    private int? _lastAnnualBudgetsYear;

    private async void Project_Click(object sender, RoutedEventArgs e) => await Run(L.Get("ReportsWindow.CalculationOfTheForecast"), async token =>
    {
        var criteria = ReadCriteria();
        var horizon = (ForecastHorizon)Math.Max(0, ForecastHorizonBox.SelectedIndex);
        var endDate = CashFlowProjectionEngine.HorizonEnd(Today, horizon, criteria.Through);
        var effectiveCriteria = horizon == ForecastHorizon.Custom ? criteria : criteria with { From = Today, Through = endDate };
        var snapshot = Saved;
        var drafts = DraftPostings();
        var estimate = Estimate.IsChecked == true;
        var access = Access;
        var sourceMode = (ForecastSourceMode)Math.Max(0, ForecastSourceBox.SelectedIndex);
        var fxMode = estimate ? ForecastFxMode.LatestOfficialHypothesis : ForecastFxMode.NativeOnly;

        var rows = await ProjectForecast(snapshot, effectiveCriteria, estimate, access, drafts, token);
        token.ThrowIfCancellationRequested();
        var startBalances = snapshot.Accounts
            .Where(a => effectiveCriteria.Accounts.Contains(a.Id))
            .GroupBy(a => a.Currency.Code, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Sum(a => _model.Accounts.FirstOrDefault(x => x.Account.Id == a.Id)?.Balance ?? a.OpeningBalance), StringComparer.Ordinal);
        IReadOnlyDictionary<string, decimal>? quoteRates = null;
        IReadOnlyDictionary<string, DateOnly>? quoteDates = null;
        if (estimate)
        {
            var neededCurrencies = startBalances.Keys
                .Concat(rows.RawRows.Select(r => r.Currency))
                .Concat(rows.RawRows.Select(r => r.TransferCurrency).OfType<string>())
                .Concat(_model.Budgets.Select(b => b.CurrencyCode));
            var (resolvedRates, resolvedDates) = await _forecast.ResolveLatestRatesAsync(
                neededCurrencies, effectiveCriteria.Target, effectiveCriteria.Provider, Today, access, token);
            token.ThrowIfCancellationRequested();
            if (resolvedRates.Count > 0) quoteRates = resolvedRates;
            if (resolvedDates.Count > 0) quoteDates = resolvedDates;
        }
        _lastForecastRows = rows.RawRows;
        _lastForecastRates = quoteRates;
        _lastForecastQuoteDates = quoteDates;
        _lastProjection = CashFlowProjectionEngine.Project(Today, endDate, effectiveCriteria.Target, startBalances,
            snapshot.Currencies, rows.RawRows, _model.Budgets, snapshot.Categories, sourceMode, fxMode,
            quoteRates, quoteDates, selectedAccountIds: effectiveCriteria.Accounts);
        _lastForecastDisplay = rows;
        ShowForecast(rows);
        if (_lastProjection.FirstDeficitDate is { } deficit)
            ForecastSummary.Text += " · " + L.Format("Forecast.DeficitAlert", deficit.ToString(L.DatePattern, DisplayCulture));
        Status.Text = L.Get("ReportsWindow.RecalculatedForecastTheDatesAndRecordsRecordedAre");
    });

    private void OpenScenarios_Click(object sender, RoutedEventArgs e)
    {
        var criteria = ReadCriteria();
        var horizon = (ForecastHorizon)Math.Max(0, ForecastHorizonBox.SelectedIndex);
        var endDate = CashFlowProjectionEngine.HorizonEnd(Today, horizon, criteria.Through);
        var snapshot = Saved;
        var startBalances = snapshot.Accounts
            .Where(a => criteria.Accounts.Contains(a.Id))
            .GroupBy(a => a.Currency.Code, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Sum(a => _model.Accounts.FirstOrDefault(x => x.Account.Id == a.Id)?.Balance ?? a.OpeningBalance), StringComparer.Ordinal);
        var sourceMode = (ForecastSourceMode)Math.Max(0, ForecastSourceBox.SelectedIndex);
        var fxMode = Estimate.IsChecked == true ? ForecastFxMode.LatestOfficialHypothesis : ForecastFxMode.NativeOnly;
        new ScenarioWindow(Today, endDate, criteria.Target, startBalances, snapshot.Currencies, _lastForecastRows,
            _model.Budgets, snapshot.Categories, sourceMode, fxMode,
            fxMode == ForecastFxMode.LatestOfficialHypothesis ? _lastForecastRates : null,
            fxMode == ForecastFxMode.LatestOfficialHypothesis ? _lastForecastQuoteDates : null,
            _workspace.DisclosureWarning) { Owner = this }.ShowDialog();
    }

    private void ExportForecast_Click(object sender, RoutedEventArgs e)
    {
        if (_lastProjection is null)
        {
            Status.Text = L.Get("ReportsWindow.CalculationOfTheForecast");
            return;
        }
        new ExportPreviewWindow(PrintableContent.Forecast(_lastProjection, null, L.Culture, L.FormatCulture),
            exportTable: true, disclosureWarning: _workspace.DisclosureWarning) { Owner = this }.ShowDialog();
    }

    private ScheduleDecision[] DraftPostings() => _model.ScheduleHistory.Where(item => item.Outcome == ScheduleOutcome.Posted &&
        !_model.IsScheduleDecisionSaved(item)).ToArray();

    private Task<ForecastDisplay> ProjectForecast(FinancialDocument snapshot, ReportCriteria criteria, bool estimate,
        HistoricalRateAccess access, IReadOnlyList<ScheduleDecision> drafts, CancellationToken token) => Task.Run(async () =>
    {
        var rows = await _forecast.GenerateAsync(snapshot, criteria, Today, estimate, access, token, drafts).ConfigureAwait(false);
        var monthly = ReportForecast.Monthly(rows, snapshot.Currencies, criteria.Target, estimate);
        return new ForecastDisplay(criteria.Target, rows, rows.Select(row => new ForecastView(row, criteria.Target)).ToArray(),
            monthly.Select(row => new ForecastMonthView(row)).ToArray());
    }, token);

    private void ShowForecast(ForecastDisplay value)
    {
        Forecasts.ItemsSource = value.Lines;
        ForecastMonths.ItemsSource = value.Months;
        ForecastSummary.Text = value.Lines.Length == 0 ? L.Get("ReportsWindow.NoFutureScheduledTransactionInThePerimeter") :
            L.Format("ReportsWindow.0N0FutureLineSOnAMaximum", (value.Lines.Length), (value.Target.Code)) +
            L.Get("ReportsWindow.TheEstimatesUseTheCalculationDateAndRemain");
        UpcomingText.Text = L.Format("ReportsWindow.DueDatesInThePeriod0N0Line", (value.Lines.Length));
    }

    private void PreviousBudget_Click(object sender, RoutedEventArgs e) => ShiftBudget(-1);
    private void NextBudget_Click(object sender, RoutedEventArgs e) => ShiftBudget(1);
    private void ShiftBudget(int step)
    {
        if (_operation is not null) return;
        try
        {
            var month = BudgetEditorWindow.ReadMonth(BudgetMonth.Text).AddMonths(step);
            BudgetMonth.Text = month.ToString("MM/yyyy", CultureInfo.InvariantCulture);
            UpdateBudgetRows([]);
        }
        catch (ArgumentException error) { Status.Text = error.Message; }
    }

    private void BudgetViewMode_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (BudgetGrid is null || AnnualBudgetGrid is null) return;
        var isAnnual = BudgetViewModeBox.SelectedIndex == 1;
        BudgetGrid.Visibility = isAnnual ? Visibility.Collapsed : Visibility.Visible;
        AnnualBudgetGrid.Visibility = isAnnual ? Visibility.Visible : Visibility.Collapsed;
        if (isAnnual) BuildAnnualBudgetColumns();
        UpdateBudgetRows([]);
    }

    private void BuildAnnualBudgetColumns()
    {
        AnnualBudgetGrid.Columns.Clear();
        AnnualBudgetGrid.Columns.Add(new DataGridTextColumn { Header = L.Get("Common.Budget"), Binding = new System.Windows.Data.Binding("Name"), Width = new DataGridLength(170) });
        for (var m = 1; m <= 12; m++)
        {
            var col = new DataGridTextColumn
            {
                Header = L.Culture.DateTimeFormat.GetAbbreviatedMonthName(m),
                Binding = new System.Windows.Data.Binding($"Months[{m - 1}]"),
                Width = new DataGridLength(72),
                ElementStyle = (Style)FindResource("NumberCell")
            };
            AnnualBudgetGrid.Columns.Add(col);
        }
        AnnualBudgetGrid.Columns.Add(new DataGridTextColumn { Header = L.Get("ReportCalendar.Total"), Binding = new System.Windows.Data.Binding("TotalPlanned"), Width = new DataGridLength(96), ElementStyle = (Style)FindResource("NumberCell") });
        AnnualBudgetGrid.Columns.Add(new DataGridTextColumn { Header = L.Get("ReportsWindow.KnownAchievement"), Binding = new System.Windows.Data.Binding("TotalActual"), Width = new DataGridLength(96), ElementStyle = (Style)FindResource("NumberCell") });
        AnnualBudgetGrid.Columns.Add(new DataGridTextColumn { Header = L.Get("ReportsWindow.Stay"), Binding = new System.Windows.Data.Binding("TotalRemaining"), Width = new DataGridLength(96), ElementStyle = (Style)FindResource("NumberCell") });
        AnnualBudgetGrid.Columns.Add(new DataGridTextColumn { Header = L.Get("ReportsWindow.Use"), Binding = new System.Windows.Data.Binding("TotalPercent"), Width = new DataGridLength(80), ElementStyle = (Style)FindResource("NumberCell") });
    }

    private void CopyYearBudget_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var year = BudgetEditorWindow.ReadMonth(BudgetMonth.Text).Year;
            var nextYear = year + 1;
            if (MonetaDialog.Show(this, L.Format("Budget.CopyYearConfirm", year, nextYear), L.Get("Common.Budget"),
                    DialogButtons.YesNo, DialogKind.Question) != DialogChoice.Yes) return;
            var copied = _model.CopyBudgetsToYear(year, nextYear);
            Status.Text = L.Format("Budget.CopyYearDone", copied, nextYear);
            UpdateBudgetRows([]);
        }
        catch (ArgumentException ex) { Status.Text = ex.Message; }
    }

    private async void ExportBudget_Click(object sender, RoutedEventArgs e) => await Run(L.Get("ReportsWindow.CalculationOfTheBudgetaryAchievement"), async token =>
    {
        var year = BudgetEditorWindow.ReadMonth(BudgetMonth.Text).Year;
        if (_lastAnnualBudgetsYear != year || _lastAnnualBudgets.Count == 0)
        {
            var annualRows = await CalculateAnnualBudgets(year, Access, token);
            token.ThrowIfCancellationRequested();
            _lastAnnualBudgets = annualRows;
            _lastAnnualBudgetsYear = year;
        }
        new ExportPreviewWindow(PrintableContent.BudgetAnnual(year, _lastAnnualBudgets, L.Culture, L.FormatCulture),
            exportTable: true, disclosureWarning: _workspace.DisclosureWarning) { Owner = this }.ShowDialog();
    });

    private async void Budgets_Click(object sender, RoutedEventArgs e) => await Run(L.Get("ReportsWindow.CalculationOfTheBudgetaryAchievement"), async token =>
    {
        var month = BudgetEditorWindow.ReadMonth(BudgetMonth.Text);
        if (BudgetViewModeBox.SelectedIndex == 1)
        {
            var annualRows = await CalculateAnnualBudgets(month.Year, Access, token);
            token.ThrowIfCancellationRequested();
            _lastAnnualBudgets = annualRows;
            _lastAnnualBudgetsYear = month.Year;
            AnnualBudgetGrid.ItemsSource = annualRows.Select(r => new
            {
                Name = r.Plan.Name,
                Months = r.Months.Select(c => c.Planned.ToString("N" + r.Currency.DecimalPlaces, DisplayCulture)).ToArray(),
                TotalPlanned = Money(r.TotalPlanned, r.Currency),
                TotalActual = Money(r.TotalActual, r.Currency),
                TotalRemaining = r.TotalRemaining is { } rem ? Money(rem, r.Currency) : L.Get("ReportsWindow.NotAvailable"),
                TotalPercent = r.TotalPercent is { } pct ? $"{pct:N1} %" : "—"
            }).ToArray();
            Status.Text = L.Format("Budget.AnnualCalculated", annualRows.Count, month.Year);
            return;
        }
        var values = await CalculateBudgets(month, Access, token);
        token.ThrowIfCancellationRequested();
        UpdateBudgetRows(values);
        Status.Text = L.Get("ReportsWindow.BudgetsCalculatedBasedOnExpendituresRecordedToDate");
    });

    private Task<IReadOnlyList<AnnualBudgetRow>> CalculateAnnualBudgets(int year, HistoricalRateAccess access, CancellationToken token)
    {
        var snapshot = Saved;
        var today = Today;
        var provider = SelectedProvider;
        var yearStart = new DateOnly(year, 1, 1);
        var yearEnd = new DateOnly(year, 12, 31);
        var plans = _model.Budgets.Where(b => b.Month <= yearEnd && b.End >= yearStart && b.Accounts.All(id => snapshot.Accounts.Any(a => a.Id == id))).ToArray();
        var currencies = plans.Select(p => p.CurrencyCode).Distinct(StringComparer.Ordinal)
            .ToDictionary(code => code, _model.ResolveCurrency, StringComparer.Ordinal);
        return Task.Run<IReadOnlyList<AnnualBudgetRow>>(async () =>
        {
            var result = new List<AnnualBudgetRow>();
            foreach (var group in plans.GroupBy(p => p.CurrencyCode))
            {
                var currency = currencies[group.Key];
                var criterion = new ReportCriteria(yearStart, yearEnd, group.SelectMany(p => p.Accounts).Distinct().Order().ToArray(), true, null, currency, provider, today);
                var source = yearStart > today ? new ReportSource([], []) : _workspace.WithReader((reader, ct) =>
                    MonetaFile.ReadReport(reader, snapshot, criterion, balances: false, cancellationToken: ct), token);
                var report = await _engine.GenerateAsync(criterion, source, access, token).ConfigureAwait(false);
                foreach (var plan in group)
                    result.Add(BudgetAllocation.EvaluateAnnual(plan, report, today, year: year));
            }
            return result.AsReadOnly();
        }, token);
    }

    private Task<IReadOnlyList<BudgetUsage>> CalculateBudgets(DateOnly month, HistoricalRateAccess access, CancellationToken token,
        ReportContent? shared = null)
    {
        var snapshot = Saved;
        var today = Today;
        var provider = SelectedProvider;
        var monthEnd = month.AddMonths(1).AddDays(-1);
        var plans = _model.Budgets.Where(item => item.Month <= monthEnd && item.End >= month && item.Accounts.All(id => snapshot.Accounts.Any(account => account.Id == id))).ToArray();
        var currencies = plans.Select(p => p.CurrencyCode).Distinct(StringComparer.Ordinal)
            .ToDictionary(code => code, _model.ResolveCurrency, StringComparer.Ordinal);
        return Task.Run<IReadOnlyList<BudgetUsage>>(async () =>
        {
            var values = new List<BudgetUsage>();
            foreach (var currencyGroup in plans.GroupBy(item => item.CurrencyCode))
            {
                var currency = currencies[currencyGroup.Key];
                var groupFrom = currencyGroup.Min(p => p.Month);
                var groupThrough = currencyGroup.Max(p => p.End);
                var canBatch = (groupThrough.Year - groupFrom.Year) * 12 + groupThrough.Month - groupFrom.Month < ReportCriteria.MaximumMonths;
                if (canBatch)
                {
                    var criterion = new ReportCriteria(groupFrom, groupThrough, currencyGroup.SelectMany(plan => plan.Accounts).Distinct().Order().ToArray(),
                        true, null, currency, provider, today);
                    ReportContent report;
                    if (shared is { Version: ReportContent.CurrentVersion } && !shared.Criteria.HasCategoryFilter && shared.Criteria.Provider == criterion.Provider &&
                        shared.Criteria.Target == currency && shared.Criteria.From <= groupFrom && shared.Criteria.Through >= groupThrough &&
                        !criterion.Accounts.Except(shared.Criteria.Accounts).Any())
                        report = shared with { Flows = shared.Flows.Where(row => row.Input.Date >= groupFrom && row.Input.Date <= groupThrough).ToArray() };
                    else
                    {
                        var source = groupFrom > today ? new ReportSource([], []) : _workspace.WithReader((reader, ct) =>
                            MonetaFile.ReadReport(reader, snapshot, criterion, balances: false, cancellationToken: ct), token);
                        report = await _engine.GenerateAsync(criterion, source, access, token).ConfigureAwait(false);
                    }
                    foreach (var plan in currencyGroup)
                    {
                        var accounts = plan.Accounts.ToHashSet();
                        var slice = report with
                        {
                            Criteria = criterion with { From = plan.Month, Through = plan.End, Accounts = plan.Accounts },
                            Flows = report.Flows.Where(row => row.Input.Date >= plan.Month && row.Input.Date <= plan.End && accounts.Contains(row.Subject.AccountId)).ToArray()
                        };
                        values.Add(slice.Budget(plan, today));
                    }
                }
                else
                {
                    foreach (var plan in currencyGroup)
                    {
                        var criterion = new ReportCriteria(plan.Month, plan.End, plan.Accounts, true, null, currency, provider, today);
                        var source = plan.Month > today ? new ReportSource([], []) : _workspace.WithReader((reader, ct) =>
                            MonetaFile.ReadReport(reader, snapshot, criterion, balances: false, cancellationToken: ct), token);
                        var report = await _engine.GenerateAsync(criterion, source, access, token).ConfigureAwait(false);
                        values.Add(report.Budget(plan, today));
                    }
                }
            }
            return values.AsReadOnly();
        }, token);
    }

    private void UpdateBudgetRows(IReadOnlyList<BudgetUsage> values)
    {
        if (values.Count == 0)
        {
            _lastAnnualBudgets = [];
            _lastAnnualBudgetsYear = null;
        }
        var month = BudgetEditorWindow.ReadMonth(BudgetMonth.Text);
        var monthEnd = month.AddMonths(1).AddDays(-1);
        var usages = values.ToDictionary(item => item.Plan.Id);
        var selected = (BudgetGrid.SelectedItem as BudgetView)?.Plan.Id;
        var rows = _model.Budgets.Where(plan => plan.Month <= monthEnd && plan.End >= month).OrderBy(plan => plan.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(plan => new BudgetView(plan, _model.ResolveCurrency(plan.CurrencyCode), usages.GetValueOrDefault(plan.Id))).ToArray();
        BudgetGrid.ItemsSource = rows;
        BudgetGrid.SelectedItem = rows.FirstOrDefault(row => row.Plan.Id == selected);
        BudgetSummary.Text = rows.Length == 0 ? L.Get("ReportsWindow.NoBudgetForThisMonth") :
            L.Format("ReportsWindow.0MmmmYyyy1BudgetSAmountsOf", (month), (rows.Length));
        BudgetAlert.Text = values.Count == 0 ? L.Get("ReportsWindow.BudgetsOfTheMonthSeeBudgetsTab") :
            L.Format("ReportsWindow.BudgetsOf0MmmmYyyy1ConfirmedOverrun", (month), (values.Count(item => item.Overrun)), (values.Count(item => item.Missing > 0)));
        UpdateActions();
    }

    private void EditBudget_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var original = ReferenceEquals(sender, NewBudget) ? null : (BudgetGrid.SelectedItem as BudgetView)?.Plan;
            var duplicate = ReferenceEquals(sender, DuplicateBudget);
            var month = original?.Month ?? BudgetEditorWindow.ReadMonth(BudgetMonth.Text);
            if (duplicate) month = month.AddMonths(1);
        var defaultPeriod = BudgetViewModeBox.SelectedIndex == 1 ? BudgetPeriodKind.Annual : BudgetPeriodKind.Monthly;
        var editor = new BudgetEditorWindow(_model.CaptureDocument(), month, original, duplicate,
            _model.CurrencyChoicesForNewUse(original is null ? null : _model.ResolveCurrency(original.CurrencyCode)), defaultPeriod) { Owner = this };
            if (editor.ShowDialog() != true || editor.Result is not { } value) return;
            _model.PutBudget(value);
            BudgetMonth.Text = value.Month.ToString("MM/yyyy", CultureInfo.InvariantCulture);
            UpdateBudgetRows([]);
            Status.Text = L.Get("ReportsWindow.BudgetInDraftCtrlSSavesTheDocument");
        }
        catch (ArgumentException error) { Status.Text = error.Message; }
    }

    private void DeleteBudget_Click(object sender, RoutedEventArgs e)
    {
        if (BudgetGrid.SelectedItem is not BudgetView row || MonetaDialog.Show(this, L.Format("ReportsWindow.DeleteBudget0", (row.Plan.Name)),
            L.Get("Common.Budget"), DialogButtons.YesNo, DialogKind.Destructive) != DialogChoice.Yes) return;
        _model.RemoveBudget(row.Plan.Id);
        UpdateBudgetRows([]);
        Status.Text = L.Get("ReportsWindow.DraftRemovalCtrlSSavesTheDocument");
    }

    private async void Freeze_Click(object sender, RoutedEventArgs e) => await Run(L.Get("ReportsWindow.VerificationOfTheEvidenceOfTheReport"), async token =>
    {
        if (_report is not { } view || _fromArchive) return;
        var label = string.IsNullOrWhiteSpace(ReportName.Text) ? L.Format("ReportsWindow.ReportFrom0MmDdYyyyTo1", (view.Content.Criteria.From), (view.Content.Criteria.Through)) : ReportName.Text;
        var version = await Task.Run(() => FrozenReport.Create(label, view.Content, _predecessor), token);
        token.ThrowIfCancellationRequested();
        _model.AddFrozenReport(version);
        _fromArchive = true;
        UpdateArchives(version.Id);
        ArchiveSummary.Text = view.Total.Complete && view.Content.Balances.All(row => row.Converted.HasValue)
            ? L.Get("ReportsWindow.ProofFrozenInDraft") : L.Get("ReportsWindow.IncompleteRatioFrozenWithReasonsForAbsenceIn");
        Status.Text = L.Get("ReportsWindow.CtrlSRecordsTheReportAndItsFootprint");
    });

    private async void Replay_Click(object sender, RoutedEventArgs e) => await Run(L.Get("ReportsWindow.ReplayOfTheFrozenReport"), async token =>
    {
        if (ArchiveGrid.SelectedItem is not ArchiveView archive) return;
        var stored = await LoadArchive(archive.Value, token);
        var grouping = (ReportGrouping)CalendarGrouping.SelectedIndex;
        var observed = stored.Criteria.ObservedThrough ?? Today;
        var view = await Task.Run(() => RenderedReport.Create(stored, [], grouping, observed, token), token);
        token.ThrowIfCancellationRequested();
        ShowReport(view, archive.Value.Id, true);
        Views.SelectedItem = SummaryTab;
        Status.Text = L.Get("ReportsWindow.ReportReproducedOfflineSinceItsEvidence");
    });

    private async void Recalculate_Click(object sender, RoutedEventArgs e) => await Run(L.Get("ReportsWindow.RecalculationFromTheSavedDocument"), async token =>
    {
        if (ArchiveGrid.SelectedItem is not ArchiveView archive) return;
        var stored = await LoadArchive(archive.Value, token);
        var access = Network.IsChecked == true ? HistoricalRateAccess.Refresh : HistoricalRateAccess.CacheOnly;
        ReportName.Text = archive.Value.Name;
        await GenerateReport(stored.Criteria with { Provider = SelectedProvider }, access, archive.Value.Id, token);
        Views.SelectedItem = ArchivesTab;
    });

    private Task<ReportContent> LoadArchive(FrozenReport entry, CancellationToken token)
    {
        var snapshot = Saved;
        return Task.Run(() => entry.DraftPayload is { } draft
            ? entry.Reproduce(draft)
            : _workspace.WithReader((reader, ct) => MonetaFile.ReadFrozenReport(reader, snapshot.Id, entry.Id, ct), token), token);
    }

    private void UpdateArchives(Guid? select = null)
    {
        var labels = _model.FrozenReports.ToDictionary(item => item.Id, item => item.Name);
        var rows = _model.FrozenReports.OrderByDescending(item => item.CapturedUtc).ThenBy(item => item.Id).Select(item =>
            new ArchiveView(item, item.PredecessorId is { } parent ? labels[parent] : "—")).ToArray();
        ArchiveGrid.ItemsSource = rows;
        if (select is not null) ArchiveGrid.SelectedItem = rows.FirstOrDefault(row => row.Value.Id == select);
        if (rows.Length == 0) ArchiveSummary.Text = L.Get("ReportsWindow.NoReportSnapshots");
        UpdateActions();
    }

    private async void Save_Click(object sender, RoutedEventArgs e) => await Run(L.Get("ReportsWindow.RecordDocument"), async token =>
    {
        if (await _save())
        {
            UpdateArchives((ArchiveGrid.SelectedItem as ArchiveView)?.Value.Id);
            Status.Text = L.Get("ReportsWindow.SavedDocument");
        }
        else Status.Text = L.Get("ReportsWindow.RecordUnconfirmed");
    }, cancellable: false);

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.S || Keyboard.Modifiers != ModifierKeys.Control || !SaveDraft.IsEnabled) return;
        e.Handled = true;
        Save_Click(SaveDraft, new RoutedEventArgs());
    }
    private void BudgetSelection_Changed(object sender, SelectionChangedEventArgs e) => UpdateActions();
    private void ArchiveSelection_Changed(object sender, SelectionChangedEventArgs e) => UpdateActions();
    private void CancelRun_Click(object sender, RoutedEventArgs e) => _operation?.Cancel();

    private async Task Run(string message, Func<CancellationToken, Task> work, bool cancellable = true)
    {
        if (_operation is not null) return;
        using var operation = new CancellationTokenSource();
        _operation = operation;
        UpdateActions();
        CancelRun.IsEnabled = cancellable;
        CancelRun.Visibility = cancellable ? Visibility.Visible : Visibility.Collapsed;
        Status.Text = message;
        try { await work(operation.Token); }
        catch (OperationCanceledException) { if (!_closed) Status.Text = L.Get("Common.CalculationCanceled"); }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or DocumentException or RateException or OverflowException or JsonException)
        { if (!_closed) Status.Text = error.Message; }
        finally
        {
            _operation = null;
            if (!_closed)
            {
                CancelRun.IsEnabled = false;
                CancelRun.Visibility = Visibility.Collapsed;
                UpdateActions();
            }
        }
    }

    private void UpdateActions()
    {
        if (Freeze is null || BudgetGrid is null || ArchiveGrid is null || SaveDraft is null) return;
        var ready = _operation is null;
        Generate.IsEnabled = Project.IsEnabled = BudgetCalculate.IsEnabled = NewBudget.IsEnabled = ready;
        PeriodFields.IsEnabled = ScopePanel.IsEnabled = CalendarGrouping.IsEnabled = ready;
        EditBudget.IsEnabled = DuplicateBudget.IsEnabled = DeleteBudget.IsEnabled = ready && BudgetGrid.SelectedItem is not null;
        Replay.IsEnabled = Recalculate.IsEnabled = ready && ArchiveGrid.SelectedItem is not null;
        Freeze.IsEnabled = ready && _report is not null && !_fromArchive;
        SaveDraft.IsEnabled = ready && _workspace.HasUnsavedChanges;
    }

    private static string Money(decimal amount, Currency currency) => $"{amount.ToString($"N{currency.DecimalPlaces}", DisplayCulture)} {currency.Code}";

    private sealed record LineView(ReportContent Content, ReportLine Line)
    {
        private HistoricalQuotation? Quote => Content.QuoteFor(Line);
        public DateOnly Date => Line.Input.Date;
        public string Account => Line.Subject.Account;
        public string Category => Line.Subject.Subcategory is { } sub ? $"{Line.Subject.Category} › {sub}" : Line.Subject.Category ?? L.Get("ReportsWindow.WithoutCategory");
        public string Kind => Line.Input.FlowKind switch { HistoricalFlowKind.Income => L.Get("Common.Income2"), HistoricalFlowKind.Fee => L.Get("ReportsWindow.Fees"), _ => L.Get("Common.Expense") };
        public decimal NativeAmount => Line.Input.NativeAmount;
        public decimal? Value => Line.Converted;
        public string Native => $"{NativeAmount.ToString("G29", DisplayCulture)} {Line.Input.SourceCode}";
        public string Display => Value is { } value ? Money(value, Content.Criteria.Target) : L.Get("ReportsWindow.NotAvailable");
        public string Status => Line.Failure == HistoricalFailure.Future && Line.Input.Use == HistoricalUse.Flow
            ? L.Get("ReportCalendar.FutureRate")
            : Quote is { } quote ? $"{RateRules.ProviderName(quote.Provider)} · {quote.EffectiveDate.ToString(L.DatePattern, DisplayCulture)}" +
                (quote.FallbackFor is not null ? " · " + L.Get("RateSources.Fallback") : "")
            : Value.HasValue ? L.Get("Common.SameCurrency") : $"{RateRules.ProviderName(Content.Version == 1 ? Content.Criteria.Provider : (Content.Criteria.RatePairs is null
                ? OfficialRatePolicy.ResolveLegacy(Line.Input.SourceCode, Content.Criteria.Target.Code, Content.Criteria.Provider)
                : OfficialRatePolicy.Route(Line.Input.SourceCode, Content.Criteria.Target.Code, Content.Criteria.Provider, Content.Criteria.RatePairs).Primary))} · {L.Diagnostic(Line.Detail ?? "")}";
        public string Evidence => Quote is { } quote
            ? L.Format("Reports.RequestedRateDate", Status, Date.ToString(L.DatePattern, DisplayCulture))
                + string.Join(" · ", new[] { quote.Source, quote.Target }.OfType<OfficialRateQuote>()
                .Select(item => RateRules.DescribeQuote(item, quote.ReferenceCurrency, DisplayCulture))) +
                L.Format("ReportsWindow.012RoundedAuPair", (Line.Input.SourceCode), ((quote.Source is not null && quote.Target is not null ? " → " + quote.ReferenceCurrency : "")), (Content.Criteria.Target.Code))
            : Status;
    }

    private sealed record GroupView(ReportGroup Row, Currency Target)
    {
        public string Label => ReportPlots.GroupLabel(Row);
        public ReportTotal Total => Row.Total;
        public string Income => Money(Total.Income, Target);
        public string Expense => Money(Total.Expense, Target);
        public string Net => Total.Complete ? Money(Total.Net, Target) : L.Get("ReportsWindow.NotAvailable");
        public string Coverage => $"{Total.Valued:N0}/{Total.Eligible:N0}";
    }

    private sealed record ForecastView(ForecastRow Row, Currency Target)
    {
        public DateOnly Date => Row.Date;
        public string Label => Row.Label;
        public string Account => Row.Account;
        public decimal NativeAmount => Row.Native;
        public string Native => Row.Status == ForecastValuation.Transfer
            ? $"{Row.Native.ToString("G29", DisplayCulture)} {Row.Currency} → {Row.TransferCredit?.ToString("G29", DisplayCulture) ?? L.Get("Reports.AmountToConfirm")} {Row.TransferCurrency}"
            : $"{(Row.IsIncome ? "" : "−")}{Row.Native.ToString("G29", DisplayCulture)} {Row.Currency}";
        public string Value => Row.Value is { } amount ? Money(Row.IsIncome ? amount : -amount, Target) : "—";
        public string Status => Row.Status switch
        {
            ForecastValuation.Native => L.Get("ReportsWindow.ScheduledSameCurrency"),
            ForecastValuation.Estimated => L.Format("Reports.ForecastRateDate", RateRules.ProviderName(Row.Provider!.Value),
                Row.Effective?.ToString(L.DatePattern, DisplayCulture)) +
                (Row.Quote is { } quote ? " · " + string.Join(" · ",
                    new[] { quote.Source, quote.Target }.OfType<OfficialRateQuote>()
                        .Select(q => RateRules.DescribeQuote(q, quote.ReferenceCurrency, DisplayCulture))) : ""),
            _ => Row.Detail is { } detail ? L.Diagnostic(detail) : L.Get("Rates.ConversionUnavailable")
        };
    }

    private sealed record ForecastMonthView(ForecastMonth Row)
    {
        public DateOnly Month => Row.Month;
        public string Income => Money(Row.Income, Row.Currency);
        public string Expense => Money(Row.Expense, Row.Currency);
        public string Coverage => Row.IncludesEstimates
            ? Row.Missing == 0 ? L.Get("ReportsWindow.ConsolidatedEstimate") : L.Format("ReportsWindow.PartialEstimate0WithoutConversion", (Row.Missing))
            : L.Get("ReportsWindow.AmountsInTheNativeCurrency");
    }

    private sealed record ForecastDisplay(Currency Target, IReadOnlyList<ForecastRow> RawRows, ForecastView[] Lines, ForecastMonthView[] Months);

    private sealed record BudgetView(BudgetPlan Plan, Currency Currency, BudgetUsage? Usage)
    {
        public string Planned => Money(ExactMoney.FromMinorUnits(Plan.PlannedMinor, Currency), Currency);
        public string Known => Usage is { HasPastDates: true } value ? Money(value.Known, Currency) : "—";
        public string Difference => Usage?.Difference is { } value ? Money(value, Currency) : "—";
        public string Percent => Usage?.Percent is { } value ? $"{(Usage.Missing > 0 ? "≥ " : "")}{value:N1} %" : "—";
        public double Progress => (double)Math.Clamp(Usage?.Percent ?? 0m, 0m, 100m);
        public Visibility ProgressVisibility => Usage?.Percent is null ? Visibility.Collapsed : Visibility.Visible;
        public string Status => Usage switch
        {
            null => L.Get("ReportsWindow.AchievedToCalculate"),
            { HasPastDates: false } => L.Get("ReportsWindow.FutureMonth"),
            { Missing: > 0, Overrun: true } => L.Format("ReportsWindow.Exceeded0WithoutValue", (Usage.Missing)),
            { Missing: > 0 } => L.Format("ReportsWindow.Incomplete0WithoutValue", (Usage.Missing)),
            { Overrun: true } => L.Get("ReportsWindow.Overtaken"),
            _ => L.Get("ReportsWindow.InTheBudget")
        };
    }

    private sealed record ArchiveView(FrozenReport Value, string Parent)
    {
        public DateTime Captured => Value.CapturedUtc.LocalDateTime;
        public string Status => Value.DraftPayload is null ? L.Get("ReportsWindow.Registered") : L.Get("ReportsWindow.Draft");
    }

    private sealed record RenderedReport(ReportContent Content, ReportTotal Total, decimal? Consolidated,
        Dictionary<ReportGrouping, IReadOnlyList<ReportGroup>> Groups, IReadOnlyList<ReportGroup> Donut,
        LineView[] Lines, LineView[] Missing, ReportLine[] Future, ReportCalendar Calendar,
        FinancialIndicators Indicators, IReadOnlyList<CumulativeFlowPoint> Cumulative,
        NetWorthSeries? NetWorth, ReportContent? Comparison, NetWorthSeries? ComparisonNetWorth,
        ReportComparisonMode ComparisonMode)
    {
        public static RenderedReport Create(ReportContent content, ReportLine[] future, ReportGrouping grouping, DateOnly observed, CancellationToken token,
            NetWorthSeries? netWorth = null, ReportContent? comparison = null, NetWorthSeries? comparisonNetWorth = null,
            ReportComparisonMode comparisonMode = ReportComparisonMode.None)
        {
            var total = content.Totals();
            var groups = Enum.GetValues<ReportGrouping>().ToDictionary(mode => mode, content.Group);
            var donut = content.ExpenseDistribution(content.Criteria.HasCategoryFilter ? int.MaxValue : 8);
            var lines = content.Flows.Concat(future).Select(row => new LineView(content, row)).ToArray();
            var indicators = FinancialIndicators.Compute(content, observed);
            var cumulative = NetWorthSeries.BuildCumulativeCashFlow(content);
            return new(content, total, content.ConsolidatedBalance(), groups, donut, lines,
                lines.Where(row => !row.Value.HasValue).ToArray(), future, content.Calendar(grouping, future, observed, token),
                indicators, cumulative, netWorth, comparison, comparisonNetWorth, comparisonMode);
        }
    }
}
