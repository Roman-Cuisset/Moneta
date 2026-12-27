using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using Microsoft.Win32;
using Moneta.Core;
using Moneta.Core.Presentation;
using Moneta.Infrastructure.Exports;
using Moneta.Infrastructure.Imports;
using Moneta.Infrastructure.Storage;

namespace Moneta.App;

public partial class InvestmentsWindow : Window, IRecoverableModal
{
    private readonly DocumentWorkspace _workspace;
    private readonly Func<Task<bool>> _save;
    private readonly Func<Task> _lock;
    private CancellationTokenSource? _refresh;
    private readonly CancellationTokenSource _lifetime = new();
    private IReadOnlyList<ValuedInvestmentSnapshot> _values = [];
    private InvestmentEditor? _editor;
    private bool _loading = true;
    private bool _closed;
    private bool _saving;
    private bool _fileAction;
    private MainViewModel Model => _workspace.Model ?? throw new InvalidOperationException(K("Unavailable"));
    private InvestmentBook Book => Model.Investments;
    private InvestmentPortfolio? SelectedPortfolio => Portfolio.SelectedItem as InvestmentPortfolio;
    private DateOnly _dateScope = DateOnly.FromDateTime(DateTime.Today);
    private DateOnly Date => _dateScope;
    private DateOnly Today => DateOnly.FromDateTime(DateTime.Today);
    private Currency? Reference => SelectedPortfolio is { } portfolio ? Model.ResolveCurrency(portfolio.CurrencyCode) : null;
    private static string K(string key) => L.Get("Investments." + key);
    private static CultureInfo Format => L.FormatCulture;

    internal InvestmentsWindow(DocumentWorkspace workspace, Func<Task<bool>> save, Func<Task> @lock)
    {
        _workspace = workspace;
        _save = save;
        _lock = @lock;
        InitializeComponent();
        Through.Language = System.Windows.Markup.XmlLanguage.GetLanguage(Format.Name);
        Through.Text = Date.ToString(L.DatePattern, Format);
        Period.ItemsSource = new[] { new InvestmentChoice("1", K("Month")), new("3", K("Quarter")), new("12", K("Year")), new("0", K("All")) };
        Period.SelectedValue = "3";
        Grouping.ItemsSource = new[] { new InvestmentChoice("type", L.Get("Common.Type")), new("currency", K("Currency")), new("asset", K("Asset")) };
        Grouping.SelectedIndex = 0;
        KindFilter.ItemsSource = new[] { new InvestmentChoice("", K("All")) }.Concat(Enum.GetValues<InvestmentAssetKind>()
            .Select(kind => new InvestmentChoice(kind.ToString(), K("AssetKind." + kind))));
        KindFilter.SelectedIndex = 0;
        BuildColumns();
        LoadSelectors();
        _loading = false;
        Loaded += (_, _) => _ = RefreshAsync();
        Closed += (_, _) =>
        {
            _closed = true;
            _refresh?.Cancel();
            _lifetime.Cancel();
            _lifetime.Dispose();
            EditorHost.Content = null;
            _editor = null;
            _values = [];
            Portfolio.ItemsSource = TradeAsset.ItemsSource = QuoteAsset.ItemsSource = null;
            Positions.ItemsSource = Trades.ItemsSource = Quotes.ItemsSource = Performance.ItemsSource = null;
        };
    }

    internal sealed record InvestmentChoice(string Value, string Label);
    private sealed record PositionRow(Guid Id, string Label, string Kind, string Currency, decimal Quantity,
        decimal Average, decimal? Price, DateOnly? Date, string QuoteStatus, decimal? Value, decimal? Gain, decimal? Percent, decimal? Fx);
    private sealed record TradeRow(InvestmentTrade Trade, string Label, string Kind, string Portfolio, decimal? Cash, string Link);
    private sealed record QuoteRow(InvestmentQuote Quote, string Label, string Currency, string Status);
    private sealed record MetricRow(string Label, decimal? Amount);

    private void BuildColumns()
    {
        Add(Positions, K("Asset"), "Label", 190, true);
        Add(Positions, L.Get("Common.Type"), "Kind", 99);
        Add(Positions, K("Currency"), "Currency", 84);
        Add(Positions, K("Quantity"), "Quantity", 89, format: "0.############", numeric: true);
        Add(Positions, K("Average"), "Average", 146, format: "0.####", numeric: true);
        Add(Positions, K("Price"), "Price", 91, format: "0.############", numeric: true);
        Add(Positions, K("Value"), "Value", 104, format: "#,0.########", numeric: true);
        Add(Positions, K("Unrealized"), "Gain", 114, format: "+#,0.########;-#,0.########;0", numeric: true);
        Add(Positions, K("Performance") + " %", "Percent", 132, format: "+0.##;-0.##;0", numeric: true);
        Add(Positions, K("FxEffect"), "Fx", 110, format: "+0.########;-0.########;0", numeric: true);
        Add(Positions, L.Get("Common.Date"), "Date", 90, format: L.DatePattern);
        Add(Positions, K("QuoteStatus"), "QuoteStatus", 145);
        Add(Trades, L.Get("Common.Date"), "Trade.Date", 95, format: L.DatePattern);
        Add(Trades, L.Get("Common.Type"), "Kind", 140);
        Add(Trades, K("Asset"), "Label", 160, true);
        Add(Trades, K("Portfolio"), "Portfolio", 132);
        Add(Trades, K("Quantity"), "Trade.Quantity", 90, format: "0.############", numeric: true);
        Add(Trades, K("Price"), "Trade.UnitPrice", 94, format: "0.############", numeric: true);
        Add(Trades, K("Gross"), "Trade.Gross", 90, format: "0.########", numeric: true);
        Add(Trades, K("Fees"), "Trade.Fee", 90, format: "0.########", numeric: true);
        Add(Trades, K("Net"), "Cash", 90, format: "+0.########;-0.########;0", numeric: true);
        Add(Trades, K("Currency"), "Trade.SettlementCode", 84);
        Add(Trades, K("BankEntry"), "Link", 105);
        Add(Quotes, L.Get("Common.Date"), "Quote.Date", 100, format: L.DatePattern);
        Add(Quotes, K("Asset"), "Label", 170, true);
        Add(Quotes, K("Price"), "Quote.Price", 95, format: "0.############", numeric: true);
        Add(Quotes, K("Currency"), "Currency", 84);
        Add(Quotes, K("Source"), "Quote.Source", 140);
        Add(Quotes, K("ObservedAt"), "Quote.ObservedAt", 155, format: L.DatePattern + " HH:mm zzz");
        Add(Quotes, K("RetrievedAt"), "Quote.RetrievedAt", 155, format: L.DatePattern + " HH:mm zzz");
        Add(Quotes, K("QuoteStatus"), "Status", 105);
        Add(Performance, L.Get("Common.Type"), "Label", 300, true);
        Add(Performance, L.Get("Common.Amount"), "Amount", 150, format: "+0.########;-0.########;0", numeric: true);
    }

    private static void Add(DataGrid grid, string title, string path, double width, bool grow = false, string? format = null, bool numeric = false)
    {
        var binding = new Binding(path) { TargetNullValue = "—", StringFormat = format, ConverterCulture = Format };
        var cell = new Style(typeof(TextBlock));
        cell.Setters.Add(new Setter(TextBlock.MarginProperty, new Thickness(5, 0, 7, 0)));
        cell.Setters.Add(new Setter(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center));
        cell.Setters.Add(new Setter(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis));
        cell.Setters.Add(new Setter(ToolTipProperty, new Binding(path) { StringFormat = format, ConverterCulture = Format }));
        if (numeric)
        {
            cell.Setters.Add(new Setter(TextBlock.TextAlignmentProperty, TextAlignment.Right));
            cell.Setters.Add(new Setter(Typography.NumeralAlignmentProperty, FontNumeralAlignment.Tabular));
        }
        grid.Columns.Add(new DataGridTextColumn
        {
            Header = new TextBlock { Text = title, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis,
                MaxHeight = 36, ToolTip = title },
            Width = grow ? new DataGridLength(1, DataGridLengthUnitType.Star) : new DataGridLength(width),
            MinWidth = width, Binding = binding, ElementStyle = cell, SortMemberPath = path
        });
    }

    private void LoadSelectors(Guid? selected = null)
    {
        var previous = selected ?? Portfolio.SelectedValue as Guid?;
        var tradeAsset = TradeAsset.SelectedValue as string;
        var quoteAsset = QuoteAsset.SelectedValue as string;
        _loading = true;
        Portfolio.ItemsSource = Book.Portfolios.OrderBy(item => item.Name).ToArray();
        Portfolio.SelectedValue = previous;
        if (Portfolio.SelectedIndex < 0 && Portfolio.Items.Count > 0) Portfolio.SelectedIndex = 0;
        var assets = new[] { new InvestmentChoice("", K("All")) }.Concat(AssetChoices()).ToArray();
        TradeAsset.ItemsSource = QuoteAsset.ItemsSource = assets;
        TradeAsset.SelectedValue = tradeAsset ?? "";
        QuoteAsset.SelectedValue = quoteAsset ?? "";
        _loading = false;
    }

    internal IEnumerable<InvestmentChoice> AssetChoices() => Book.Assets.OrderBy(item => item.Name)
        .Select(item => new InvestmentChoice(item.Id.ToString("D"), AssetLabel(item)));

    internal static string AssetLabel(InvestmentAsset asset) =>
        string.Join(" · ", new[] { asset.Name, asset.Symbol, asset.Exchange, asset.Isin, asset.CurrencyCode }
            .Where(value => !string.IsNullOrWhiteSpace(value)));

    private DateOnly PeriodStart()
    {
        var months = int.Parse((string?)Period.SelectedValue ?? "3", CultureInfo.InvariantCulture);
        if (months == 0) return Book.Trades.Where(item => item.Date <= Date &&
                (item.PortfolioId == SelectedPortfolio?.Id || item.TargetPortfolioId == SelectedPortfolio?.Id))
            .Select(item => item.Date).DefaultIfEmpty(Date).Min();
        return Date.Year > 1 ? Date.AddMonths(-months).AddDays(1) : new DateOnly(1, 1, 2);
    }

    private async Task RefreshAsync(HistoricalRateAccess access = HistoricalRateAccess.CacheOnly)
    {
        if (_loading || _closed || _workspace.IsLocked) return;
        _refresh?.Cancel();
        if (!ReadScope()) return;
        using var source = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _refresh = source;
        var token = source.Token;
        try
        {
            RefreshLists();
            if (SelectedPortfolio is not { } portfolio)
            {
                _values = [];
                Status.Text = K("Empty");
                Render();
                return;
            }
            var document = Model.CaptureDocument();
            var from = PeriodStart();
            var through = Date;
            var baseline = from == DateOnly.MinValue ? from : from.AddDays(-1);
            var dates = NetWorthSeries.BuildSnapshotDates(from, through, Today).Prepend(baseline).ToArray();
            var selectedProvider = App.SelectedRateProvider;
            Status.Text = K("Calculating");
            var values = await Task.Run(() => new InvestmentValuation(App.HistoricalFx)
                .ValuePortfolioAsync(document, portfolio, dates, selectedProvider, access, token), token);
            token.ThrowIfCancellationRequested();
            if (_closed || _workspace.IsLocked) return;
            _values = values;
            Render();
            Status.Text = Model.IsDirty ? K("Draft") : "";
        }
        catch (OperationCanceledException) when (source.IsCancellationRequested) { }
        catch (Exception ex) when (ex is ArgumentException or OverflowException or DocumentException or InvalidOperationException)
        {
            if (!source.IsCancellationRequested && !_closed)
            {
                _values = [];
                Render();
                Status.Text = ex.Message;
            }
        }
        finally
        {
            if (ReferenceEquals(_refresh, source)) _refresh = null;
        }
    }

    private void Render()
    {
        var currency = Reference;
        var last = _values.LastOrDefault();
        var points = _values.Skip(1).ToArray();
        MetricValue.Text = Money(last?.Value, currency);
        MetricCost.Text = Money(last?.Cost, currency);
        MetricGain.Text = Money(last?.Unrealized, currency, signed: true);
        MetricIncome.Text = Money(last is null ? null : last.Activity.Income - _values[0].Activity.Income, currency);
        var missing = last?.Positions.Count(item => item.Value is null) ?? 0;
        OverviewNote.Text = missing > 0 ? L.Format("Investments.MissingPositions", missing) : SelectedPortfolio is { } portfolio
            ? K("Method." + portfolio.CostMethod) + " · " + portfolio.CurrencyCode : "";
        if (currency is not null)
            HistoryPlot.SetNetWorthData(points.Select(point => Plot(point.Date, point.Value)).ToArray(), currency,
                points.Select(point => Plot(point.Date, point.Cost)).ToArray(), K("Value"), K("Cost"));
        else
            HistoryPlot.SetNetWorthData([], new Currency("EUR", "EUR", 2), lineLabel: K("Value"));
        RenderAllocation();
        RenderPositions();
        Performance.ItemsSource = last is null ? [] : Metrics(last, _values[0]);
        UndoButton.IsEnabled = Model.CanUndoDraft;
        RedoButton.IsEnabled = Model.CanRedoDraft;
        SaveButton.IsEnabled = !_saving && _workspace.HasUnsavedChanges;
    }

    private static NetWorthPoint Plot(DateOnly date, decimal? amount) => new(date, [], null, null, amount, [], false, false);
    private static MetricRow[] Metrics(ValuedInvestmentSnapshot end, ValuedInvestmentSnapshot start) =>
    [
        new(K("Value"), end.Value), new(K("Cost"), end.Cost),
        new(K("Unrealized"), end.Unrealized), new(K("Realized"), end.Activity.Realized - start.Activity.Realized),
        new(K("NetIncome"), end.Activity.Income - start.Activity.Income), new(K("Fees"), end.Activity.Fees - start.Activity.Fees),
        new(K("Result"), end.Result - start.Result), new(K("Kind.Deposit"), end.Activity.Deposits - start.Activity.Deposits),
        new(K("Kind.Withdrawal"), end.Activity.Withdrawals - start.Activity.Withdrawals),
        new(K("FxEffect"), end.Positions.All(item => item.FxEffect.HasValue) ? end.Positions.Sum(item => item.FxEffect!.Value) : null)
    ];

    private static string Money(decimal? value, Currency? currency, bool signed = false) => value is not { } amount || currency is null
        ? "—" : (signed && amount > 0 ? "+" : "") + amount.ToString("N" + currency.DecimalPlaces, Format) + " " + currency.Code;

    private void RenderAllocation()
    {
        if (_closed || _workspace.IsLocked) return;
        var last = _values.LastOrDefault();
        var currency = Reference ?? new Currency("EUR", "EUR", 2);
        var group = (string?)Grouping.SelectedValue;
        var groups = (last?.Positions ?? []).Where(item => item.Value.HasValue).GroupBy(item => group switch
        {
            "currency" => (item.Position.Asset.CurrencyCode, item.Position.Asset.CurrencyCode),
            "asset" => (item.Position.Asset.Id.ToString("D"), AssetLabel(item.Position.Asset)),
            _ => (item.Position.Asset.Kind.ToString(), K("AssetKind." + item.Position.Asset.Kind))
        }).Select(items => (Label: items.Key.Item2, Value: items.Sum(item => item.Value!.Value)))
            .OrderByDescending(item => item.Value).ThenBy(item => item.Label).ToArray();
        var plotted = groups.Take(7).ToList();
        if (groups.Length > 7) plotted.Add((L.Get("Reports.OtherCategories"), groups.Skip(7).Sum(item => item.Value)));
        AllocationPlot.SetData(plotted.Select(item => new ReportGroup(item.Label, item.Label, new(0, item.Value, 1, 0))).ToArray(),
            currency, ReportPlots.ModeDonut);
        AllocationNote.Text = last?.Value is null && last is not null ? K("PartialAllocation") : "";
    }

    private void PrintCharts_Click(object sender, RoutedEventArgs e)
    {
        if (!IsLive() || _refresh is not null || _values.Count == 0 || SelectedPortfolio is not { } portfolio) return;
        if (_workspace.DisclosureWarning(Disclosure.Preview) is { } warning &&
            MonetaDialog.Show(this, warning, L.Get("Export.PrintPreview"), DialogButtons.YesNo, DialogKind.Warning) != DialogChoice.Yes) return;
        if (!IsLive()) return;
        var context = $"{portfolio.Name} · {_values[^1].Date.ToString(L.DatePattern, Format)} · {portfolio.CurrencyCode}";
        var content = new PrintableContent(K("Title"), context, L.Culture, [])
        {
            FormatCulture = Format,
            Charts = [HistoryPlot.CaptureForPrint(K("History"), OverviewNote.Text),
                AllocationPlot.CaptureForPrint(K("Allocation"), AllocationNote.Text)]
        };
        new ExportPreviewWindow(content, landscape: true) { Owner = this }.ShowDialog();
    }

    private void RenderPositions()
    {
        var query = PositionSearch.Text.Trim();
        var kind = (string?)KindFilter.SelectedValue;
        Positions.ItemsSource = (_values.LastOrDefault()?.Positions ?? [])
            .Where(row => string.IsNullOrEmpty(kind) || row.Position.Asset.Kind.ToString() == kind)
            .Where(row => Format.CompareInfo.IndexOf(AssetLabel(row.Position.Asset), query, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0)
            .OrderBy(row => row.Position.Asset.Name).Select(row =>
            {
                var p = row.Position;
                return new PositionRow(p.Asset.Id, AssetLabel(p.Asset), K("AssetKind." + p.Asset.Kind), p.Asset.CurrencyCode,
                    p.Quantity, p.AveragePrice, p.Quote?.Price, p.Quote?.Date,
                    p.Quote is null ? K("Unavailable") : QuoteStatus(p.Quote), row.Value, row.Unrealized, row.ReturnPercent, row.FxEffect);
            }).ToArray();
    }

    private string QuoteStatus(InvestmentQuote quote) => quote.Date > Date ? "—" : Date.DayNumber - quote.Date.DayNumber > 7
        ? K("Stale") : K("Available");

    private void RefreshLists()
    {
        var tradeSelection = (Trades.SelectedItem as TradeRow)?.Trade.Id;
        var quoteSelection = (Quotes.SelectedItem as QuoteRow)?.Quote.Id;
        var assets = Book.Assets.ToDictionary(item => item.Id);
        var portfolios = Book.Portfolios.ToDictionary(item => item.Id);
        var selected = SelectedPortfolio?.Id;
        var filter = SelectedId(TradeAsset);
        Trades.ItemsSource = Book.Trades.Where(item => (item.PortfolioId == selected || item.TargetPortfolioId == selected) &&
                (filter is null || item.AssetId == filter))
            .OrderByDescending(item => item.Date).ThenByDescending(item => item.Sequence)
            .Select(item => new TradeRow(item, item.AssetId is { } id ? AssetLabel(assets[id]) : "—",
                K("Kind." + item.Kind), portfolios[item.PortfolioId].Name + (item.TargetPortfolioId is { } target
                    ? " → " + portfolios[target].Name : ""), item.Cash, item.LedgerId is null ? "—" : K("Linked"))).ToArray();
        var quoteFilter = SelectedId(QuoteAsset);
        Quotes.ItemsSource = Book.Quotes.OrderByDescending(item => item.Date).Where(item => quoteFilter is null || item.AssetId == quoteFilter)
            .Select(item => new QuoteRow(item, AssetLabel(assets[item.AssetId]), assets[item.AssetId].CurrencyCode, QuoteStatus(item))).ToArray();
        if (tradeSelection is { } tradeId) Trades.SelectedItem = Trades.Items.Cast<TradeRow>().SingleOrDefault(item => item.Trade.Id == tradeId);
        if (quoteSelection is { } quoteId) Quotes.SelectedItem = Quotes.Items.Cast<QuoteRow>().SingleOrDefault(item => item.Quote.Id == quoteId);
    }

    private static Guid? SelectedId(ComboBox control) => Guid.TryParse(control.SelectedValue as string, out var id) ? id : null;
    private bool ReadScope()
    {
        if (L.TryReadDate(Through.Text, out var date) && date > DateOnly.MinValue && date <= Today)
        {
            _dateScope = date;
            return true;
        }
        Status.Text = K("Invalid");
        return false;
    }

    private void Scope_Changed(object sender, RoutedEventArgs e) { if (!_loading && IsLoaded) _ = RefreshAsync(); }
    private void Grouping_Changed(object sender, SelectionChangedEventArgs e) { if (!_loading && IsLoaded) RenderAllocation(); }
    private void Filter_Changed(object sender, RoutedEventArgs e) { if (!_loading && IsLoaded) { RefreshLists(); RenderPositions(); } }
    private void View_Changed(object sender, SelectionChangedEventArgs e) { if (ReferenceEquals(e.Source, Views)) Status.Text = ""; }
    private async void Fx_Click(object sender, RoutedEventArgs e) => await RefreshAsync(HistoricalRateAccess.FetchMissing);

    private void Portfolio_Click(object sender, RoutedEventArgs e) => Edit("portfolios", SelectedPortfolio?.Id);
    private void Assets_Click(object sender, RoutedEventArgs e) => Edit("assets", (Positions.SelectedItem as PositionRow)?.Id);
    private void AddTrade_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedPortfolio is null) { Edit("portfolio", null); return; }
        Edit("trade", null);
    }
    private void EditTrade_Click(object sender, RoutedEventArgs e) { if (Trades.SelectedItem is TradeRow row) Edit("trade", row.Trade.Id); }
    private void AddQuote_Click(object sender, RoutedEventArgs e) => Edit("quote", null);
    private void EditQuote_Click(object sender, RoutedEventArgs e) { if (Quotes.SelectedItem is QuoteRow row) Edit("quote", row.Quote.Id); }
    private void DeleteTrade_Click(object sender, RoutedEventArgs e)
    {
        if (Trades.SelectedItem is TradeRow row) Delete(Book with { Trades = Book.Trades.Where(item => item.Id != row.Trade.Id).ToArray() });
    }
    private void DeleteQuote_Click(object sender, RoutedEventArgs e)
    {
        if (Quotes.SelectedItem is QuoteRow row) Delete(Book with { Quotes = Book.Quotes.Where(item => item.Id != row.Quote.Id).ToArray() });
    }
    private void PositionTrades_Click(object sender, RoutedEventArgs e)
    {
        if (Positions.SelectedItem is not PositionRow row) return;
        TradeAsset.SelectedValue = row.Id.ToString("D");
        Views.SelectedIndex = 2;
    }
    private void Ledger_Click(object sender, RoutedEventArgs e)
    {
        if (Trades.SelectedItem is not TradeRow { Trade.LedgerId: { } id }) return;
        TryAction(() => { Model.NavigateToInvestmentLedger(id); Close(); });
    }

    private void Delete(InvestmentBook revised)
    {
        if (MonetaDialog.Show(this, K("ConfirmDelete"), K("Title"), DialogButtons.YesNo, DialogKind.Destructive) == DialogChoice.Yes)
            TryAction(() => Apply(revised));
    }

    private void Edit(string mode, Guid? id, Dictionary<string, string?>? restored = null)
    {
        _editor = new InvestmentEditor(this, Model, mode, id, SelectedPortfolio?.Id, SelectedId(TradeAsset),
            SelectedId(QuoteAsset), restored);
        EditorHost.Content = _editor;
        EditorHost.Visibility = Visibility.Visible;
        WorkspacePanel.Visibility = Visibility.Collapsed;
        WindowActions.Visibility = Visibility.Collapsed;
        Status.Text = "";
    }

    internal void CloseEditor()
    {
        _editor = null;
        EditorHost.Content = null;
        EditorHost.Visibility = Visibility.Collapsed;
        WorkspacePanel.Visibility = Visibility.Visible;
        WindowActions.Visibility = Visibility.Visible;
    }

    internal void OpenEditor(string mode, Guid? id) => Edit(mode, id);
    internal void SelectTrade(InvestmentTrade trade)
    {
        LoadSelectors(trade.PortfolioId);
        Views.SelectedIndex = 2;
        RefreshLists();
        Trades.SelectedItem = Trades.Items.Cast<TradeRow>().SingleOrDefault(item => item.Trade.Id == trade.Id);
        if (Trades.SelectedItem is { } row) Trades.ScrollIntoView(row);
    }
    internal void DeleteFromEditor(InvestmentBook revised) => Delete(revised);
    internal void Apply(InvestmentBook revised, Guid? portfolio = null, Guid? account = null, Guid? trade = null)
    {
        Model.StageInvestments(revised, account, trade);
        CloseEditor();
        LoadSelectors(portfolio);
        _ = RefreshAsync();
    }

    internal IReadOnlyList<InvestmentChoice> CashMatches(InvestmentTrade trade, InvestmentPortfolio portfolio)
    {
        if (trade.Cash is not { } cash || trade.SettlementCode is not { } currency || cash == 0)
            throw InvestmentRules.Invalid("Investments.LinkInvalid");
        var candidates = new Dictionary<Guid, Transaction>();
        if (_workspace.SavedSnapshot is { } saved)
        {
            var criteria = new LedgerSearchCriteria
            {
                From = trade.Date, Through = trade.Date, CurrencyCode = currency, Exact = cash,
                AccountId = portfolio.CashAccountId, IncludeArchived = true
            };
            var rows = _workspace.WithReader((reader, token) => MonetaFile.SearchOperations(reader, saved.Id, criteria, 0, token));
            if (rows.Total > LedgerSearchCriteria.PageSize) throw InvestmentRules.Invalid("Investments.TooManyMatches");
            foreach (var row in rows.Rows)
                if (Model.InvestmentLedgerRow(row.Id) is { } entry) candidates[entry.Id] = entry;
        }
        foreach (var change in Model.PendingChanges)
            if (change.Value.Date == trade.Date) candidates[change.Value.Id] = change.Value;
        var used = Book.Trades.Where(item => item.Id != trade.Id).Select(item => item.LedgerId).ToHashSet();
        return candidates.Values.Where(item =>
        {
            if (used.Contains(item.Id) || item.Status == ReconciliationStatus.Reconciled && item.Id != trade.LedgerId) return false;
            int? role = null;
            if (Model.FindTransferId(item.Id) is { } id)
            {
                var detail = Model.GetTransfer(id);
                if (!detail.Value.IsDeleted) role = detail.Debit.Id == item.Id ? 0 : detail.Credit.Id == item.Id ? 1 : 2;
            }
            try { InvestmentRules.ValidateLink(trade, portfolio, item, role); return true; }
            catch (ArgumentException) { return false; }
        }).Select(item => new InvestmentChoice(item.Id.ToString("D"), Model.Accounts.Single(account => account.Account.Id == item.AccountId)
            .Account.Name + " · " + item.Label)).ToArray();
    }

    private async void Import_Click(object sender, RoutedEventArgs e)
    {
        await RunFileAction(async token =>
        {
            var dialog = new OpenFileDialog { Filter = "CSV (*.csv)|*.csv", CheckFileExists = true };
            if (dialog.ShowDialog(this) != true || !IsLive()) return;
            var path = dialog.FileName;
            var book = Book;
            var imported = await Task.Run(() =>
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                if (stream.Length > 16 * 1024 * 1024) throw InvestmentRules.Invalid("Investments.CsvInvalid");
                return InvestmentQuoteCsv.Parse(stream, book, token);
            }, token);
            if (!IsLive()) return;
            if (!Book.ContentEquals(book)) throw InvestmentRules.Invalid();
            var summary = L.Format("Investments.ImportPreview", imported.Count) + Environment.NewLine + string.Join(Environment.NewLine,
                imported.Take(5).Select(item => AssetLabel(book.Assets.Single(asset => asset.Id == item.AssetId)) +
                    " · " + item.Date.ToString(L.DatePattern, Format) + " · " + item.Price.ToString(Format) + " · " + item.Source));
            if (MonetaDialog.Show(this, summary, K("ImportCsv"), DialogButtons.YesNo, DialogKind.Question) == DialogChoice.Yes && IsLive())
                Apply(book with { Quotes = book.Quotes.Concat(imported).ToArray() });
        });
    }

    private async void Export_Click(object sender, RoutedEventArgs e)
    {
        if (!ReadScope() || _refresh is not null || _values.LastOrDefault() is not { } last || last.Date != Date ||
            Reference is not { } currency || SelectedPortfolio is not { } portfolio) return;
        var values = _values;
        var from = PeriodStart();
        await RunFileAction(async token =>
        {
            var picker = new SaveFileDialog
            {
                Filter = "CSV (*.csv)|*.csv|Excel (*.xlsx)|*.xlsx|PDF (*.pdf)|*.pdf",
                FileName = K("Title"), AddExtension = true, OverwritePrompt = true
            };
            if (picker.ShowDialog(this) != true || !IsLive()) return;
            var format = picker.FilterIndex switch { 1 => ExportFormat.Csv, 2 => ExportFormat.Excel, _ => ExportFormat.Pdf };
            var disclosure = format switch { ExportFormat.Pdf => Disclosure.Pdf, ExportFormat.Excel => Disclosure.Excel, _ => Disclosure.Csv };
            if (_workspace.DisclosureWarning(disclosure) is { } warning &&
                MonetaDialog.Show(this, warning, K("Export"), DialogButtons.YesNo, DialogKind.Warning) != DialogChoice.Yes) return;
            if (!IsLive()) return;
            var positionRows = last.Positions.Select(item => new[] { new ExportCell(AssetLabel(item.Position.Asset)),
                new(item.Position.Quantity, item.Position.Asset.QuantityDecimals), new(item.Position.Cost, currency.DecimalPlaces),
                new(item.Value, currency.DecimalPlaces), new(item.Unrealized, currency.DecimalPlaces) }).ToArray();
            var content = new PrintableContent(K("Title"),
                portfolio.Name + " · " + from.ToString(L.DatePattern, Format) + " – " + last.Date.ToString(L.DatePattern, Format) +
                " · " + currency.Code + " · " + K("Method." + portfolio.CostMethod) + "\n" + K("PerformanceNote"), L.Culture,
                [Section(K("Positions"), [K("Asset"), K("Quantity"), K("Cost"), K("Value"), K("Unrealized")], [3, 1, 1, 1, 1], positionRows),
                 Section(K("Performance"), [L.Get("Common.Type"), L.Get("Common.Amount")], [3, 1],
                     Metrics(last, values[0]).Select(item => new[] { new ExportCell(item.Label), new(item.Amount, currency.DecimalPlaces) }).ToArray()),
                 Section(K("History"), [L.Get("Common.Date"), K("Cost"), K("Value")], [1.5, 1, 1],
                     values.Skip(1).Select(item => new[] { new ExportCell(item.Date), new(item.Cost, currency.DecimalPlaces), new(item.Value, currency.DecimalPlaces) }).ToArray())])
            { FormatCulture = Format };
            var path = picker.FileName;
            await Task.Run(() => ExportFiles.WriteTable(path, true, content, format, new ExportOptions(), token), token);
        });
    }

    private static PrintableSection Section(string title, string[] labels, double[] widths, ExportCell[][] rows) =>
        new(title, labels, widths, rows.Select(row => row.Select(cell => cell.Value switch
        {
            DateOnly date => date.ToString(L.DatePattern, Format),
            decimal amount => amount.ToString("F" + cell.DecimalPlaces, Format),
            null => "—",
            _ => cell.Value.ToString() ?? ""
        }).ToArray())) { TypedRows = rows };

    private void TryAction(Action action)
    {
        try { if (!_workspace.IsLocked) action(); }
        catch (Exception ex) when (ex is ArgumentException or DocumentException or InvalidOperationException or OverflowException or IOException)
        {
            if (!_closed && !_workspace.IsLocked)
                MonetaDialog.Show(this, ex.Message, K("Title"), DialogButtons.Ok, DialogKind.Warning);
        }
    }

    private bool IsLive() => !_closed && !_workspace.IsLocked;

    private async Task RunFileAction(Func<CancellationToken, Task> action)
    {
        if (_fileAction || !IsLive()) return;
        _fileAction = true;
        var token = _lifetime.Token;
        try { await action(token); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) when (ex is ArgumentException or DocumentException or InvalidOperationException or OverflowException or IOException)
        {
            if (IsLive()) MonetaDialog.Show(this, ex.Message, K("Title"), DialogButtons.Ok, DialogKind.Warning);
        }
        finally { _fileAction = false; }
    }

    private void Undo_Click(object sender, RoutedEventArgs e) => TryAction(() => { if (Model.UndoDraft()) { LoadSelectors(); _ = RefreshAsync(); } });
    private void Redo_Click(object sender, RoutedEventArgs e) => TryAction(() => { if (Model.RedoDraft()) { LoadSelectors(); _ = RefreshAsync(); } });
    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_saving || _editor is not null || !_workspace.HasUnsavedChanges) return;
        _saving = true;
        SaveButton.IsEnabled = false;
        try { if (await _save() && !_closed && !_workspace.IsLocked) LoadSelectors(); }
        finally { _saving = false; if (!_closed && !_workspace.IsLocked) _ = RefreshAsync(); }
    }
    private void Close_Click(object sender, RoutedEventArgs e) => Close();
    private async void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.L && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        { e.Handled = true; await _lock(); }
        else if (e.Key == Key.S && Keyboard.Modifiers == ModifierKeys.Control)
        { e.Handled = true; Save_Click(sender, e); }
        else if (e.Key == Key.Escape)
        { e.Handled = true; if (_editor is null) Close(); else CloseEditor(); }
    }

    public ModalDraftState? CaptureDraftState()
    {
        if (_editor is null) return null;
        var fields = _editor.Capture();
        fields["portfolio"] = SelectedPortfolio?.Id.ToString("D");
        fields["dateScope"] = Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        fields["periodScope"] = Period.SelectedValue as string;
        fields["view"] = Views.SelectedIndex.ToString(CultureInfo.InvariantCulture);
        fields["mode"] = _editor.Mode;
        return new(ModalDraftState.InvestmentsKind, _editor.TargetId, fields);
    }

    public void RestoreDraftState(ModalDraftState state)
    {
        LoadSelectors(Guid.TryParse(state.Fields.GetValueOrDefault("portfolio"), out var id) ? id : null);
        if (DateOnly.TryParseExact(state.Fields.GetValueOrDefault("dateScope"), "yyyy-MM-dd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var date) && date <= Today)
            Through.Text = date.ToString(L.DatePattern, Format);
        Period.SelectedValue = state.Fields.GetValueOrDefault("periodScope") ?? "3";
        if (int.TryParse(state.Fields.GetValueOrDefault("view"), out var view) && view is >= 0 and < 5) Views.SelectedIndex = view;
        if (state.Fields.GetValueOrDefault("mode") is { } mode) Edit(mode, state.TargetId, state.Fields);
    }
}
