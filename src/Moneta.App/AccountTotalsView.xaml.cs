using System.Windows;
using System.Windows.Controls;
using Moneta.Core;
using Moneta.Core.Presentation;
using Moneta.Infrastructure.Exports;
using Moneta.Infrastructure.Storage;

namespace Moneta.App;

public partial class AccountTotalsView : UserControl
{
    private DocumentWorkspace? _workspace;
    private BalanceInput[]? _balances;
    private CancellationTokenSource? _read;
    private DateOnly _date;
    private AccountTotal? _displayedTotal;
    private Currency? _displayedCurrency;

    public AccountTotalsView()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            if (_workspace is null) return;
            _workspace.Changed += WorkspaceChanged;
            App.Rates.Changed += RatesChanged;
            Reload();
        };
        Unloaded += (_, _) =>
        {
            if (_workspace is not null) _workspace.Changed -= WorkspaceChanged;
            App.Rates.Changed -= RatesChanged;
            _read?.Cancel();
        };
    }

    public void Connect(DocumentWorkspace workspace, bool compact, Currency? currency = null, bool archived = false)
    {
        _workspace = workspace;
        var model = workspace.Model!;
        Target.ItemsSource = model.DisplayCurrencies;
        Target.SelectedItem = currency ?? model.DisplayCurrency ?? model.DisplayCurrencies.FirstOrDefault();
        Archived.IsChecked = archived;
        Breakdown.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        Details.Visibility = compact ? Visibility.Visible : Visibility.Collapsed;
        if (compact)
        {
            Summary.Padding = new Thickness(8, 1, 2, 1);
            Net.FontSize = 13;
            Caption.Visibility = Target.Visibility = Archived.Visibility = Today.Visibility = Visibility.Collapsed;
        }
    }

    public static void ShowDialog(Window owner, DocumentWorkspace workspace, Currency? currency = null, bool archived = false)
    {
        var view = new AccountTotalsView { Margin = new Thickness(16) };
        view.Connect(workspace, false, currency, archived);
        var window = new Window
        {
            Owner = owner, Title = L.Get("Fx.Net"), Width = 1000, Height = 510, MinWidth = 580, MinHeight = 340,
            ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Style = (Style)owner.FindResource("MonetaDialogWindow"), Content = view
        };
        window.ShowDialog();
    }

    private void Details_Click(object sender, RoutedEventArgs args) =>
        ShowDialog(Window.GetWindow(this), _workspace!, Target.SelectedItem as Currency, Archived.IsChecked == true);

    private void WorkspaceChanged(object? sender, EventArgs args)
    {
        if (!Dispatcher.CheckAccess())
        {
            _ = Dispatcher.BeginInvoke(() =>
            {
                if (IsLoaded) Reload();
            });
            return;
        }
        if (IsLoaded) Reload();
    }
    private void RatesChanged(object? sender, EventArgs args) => Dispatcher.BeginInvoke(() =>
    {
        if (!IsLoaded) return;
        if (_date != App.Rates.Today) Reload();
        else RenderTotals();
    });
    private async void OptionsChanged(object sender, RoutedEventArgs args)
    {
        RenderTotals();
        if (_workspace?.Model is not { } model || Target.SelectedItem is not Currency target) return;
        var accounts = model.Accounts.Where(account => Archived.IsChecked == true || !account.Account.IsArchived);
        await App.LoadNeededRates(accounts.Select(account => account.CurrencyCode), target.Code);
    }

    private async void Reload()
    {
        _read?.Cancel();
        if (_workspace is null || _workspace.IsLocked || _workspace.Model is null)
        {
            _balances = null;
            _displayedTotal = null;
            Net.Text = string.Empty;
            Today.Text = Subtotals.Text = string.Empty;
            Accounts.ItemsSource = null;
            return;
        }
        using var request = new CancellationTokenSource();
        _read = request;
        _balances = null;
        _displayedTotal = null;
        Net.Text = L.Get("Fx.Loading");
        Today.Text = Subtotals.Text = "";
        Accounts.ItemsSource = null;
        _date = App.Rates.Today;
        try
        {
            var balances = await _workspace.ReadBalancesAsync(_date, request.Token);
            if (request.IsCancellationRequested || !IsLoaded || _workspace.IsLocked) return;
            _balances = balances;
            RenderTotals();
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception error) when (error is DocumentException or OverflowException or ArgumentException or InvalidOperationException)
        {
            if (!request.IsCancellationRequested && IsLoaded) Net.Text = L.Diagnostic(error.Message);
        }
        finally { if (_read == request) _read = null; }
    }

    private void RenderTotals()
    {
        if (_balances is null) return;
        _displayedTotal = null;
        if (Target.SelectedItem is not Currency currency)
        {
            Net.Text = L.Get("ActiveCurrencies.Required");
            Today.Text = Subtotals.Text = "";
            Accounts.ItemsSource = null;
            return;
        }
        var bank = App.SelectedRateProvider;
        AccountTotal Calculate(IEnumerable<BalanceInput> values) => AccountTotal.Calculate(values, currency,
            Archived.IsChecked == true, _date, bank, source => App.Rates.StateFor(source).Rates,
            App.Settings.Current.RatePairs, App.DisabledRateProviders());
        string Format(AccountTotal total) => total.Total is decimal amount ? MoneyFormatter.Format(amount, currency)
            : L.Get(total.Rows.Count == 0 ? "Fx.Empty" : "Fx.Incomplete");
        try
        {
            var total = Calculate(_balances);
            _displayedTotal = total;
            _displayedCurrency = currency;
            bool compact = Breakdown.Visibility == Visibility.Collapsed;
            Net.Text = compact ? L.Get("Fx.Net") + " · " + (total.Total is null
                ? currency.Code + " · " + L.Get(total.Rows.Count == 0 ? "Fx.Empty" : "Fx.Partial") : Format(total)) : Format(total);
            Today.Text = total.Rows.Any(row => row.Input.Future != 0)
                ? L.Get("Fx.Today") + " · " + Format(Calculate(total.Rows.Select(row =>
                    row.Input with { Balance = checked(row.Input.Balance - row.Input.Future) }))) : "";
            if (total.Rows.Any(row => row.Rates is { } set && set.EffectiveDate < _date))
                Today.Text += "  " + L.Get("Fx.Old");
            Today.Visibility = !compact && Today.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            Note.Text = L.Format("Fx.Note", _date);
            Net.ToolTip = Note.Text + "\n" + Today.Text;
            if (compact && total.Rows.Any(row => row.Rates is { } quote && quote.EffectiveDate < _date))
                Net.Text += " · " + L.Get("Fx.Old");
            if (Breakdown.Visibility == Visibility.Collapsed) return;
            Subtotals.Text = string.Join("     ·     ", total.Native.Select(value => MoneyFormatter.Format(value.Amount,
                total.Rows.First(row => row.Input.Account.Currency.Code == value.CurrencyCode).Input.Account.Currency)));
            Accounts.ItemsSource = total.Rows.Select(row => new
            {
                Name = row.Input.Account.Name + (row.Input.Account.IsArchived ? L.Get("LedgerRow.Archived") : ""),
                Native = MoneyFormatter.Format(row.Input.Balance, row.Input.Account.Currency),
                Future = MoneyFormatter.Format(row.Input.Future, row.Input.Account.Currency),
                Converted = row.Converted is decimal converted ? MoneyFormatter.Format(converted, currency) : "—",
                Proof = Describe(row, currency)
            }).ToArray();
        }
        catch (OverflowException)
        {
            Net.Text = L.Get("RateDisplay.UnusableRate");
            Today.Text = Subtotals.Text = "";
            Accounts.ItemsSource = null;
        }
    }

    private void ExportTotals_Click(object sender, RoutedEventArgs args)
    {
        if (_displayedTotal is not { } total || _displayedCurrency is not { } target) return;
        var headings = new[] { "Fx.Name", "Fx.Native", "Fx.Converted", "Fx.Proof" }.Select(key => L.Get(key)).ToArray();
        var rows = total.Rows.Select(row => new[]
        {
            row.Input.Account.Name,
            MoneyFormatter.Format(row.Input.Balance, row.Input.Account.Currency),
            row.Converted is { } amount ? MoneyFormatter.Format(amount, target) : L.Get("Export.Unavailable"),
            Describe(row, target)
        });
        var title = L.Get("Fx.Net");
        var subtotals = total.Native.Select(value => new[] { value.CurrencyCode,
            MoneyFormatter.Format(value.Amount, total.Rows.First(row => row.Input.Account.Currency.Code == value.CurrencyCode).Input.Account.Currency) });
        var content = new PrintableContent(title, L.Format("Fx.Note", _date), L.Culture,
        [
            new(title, headings, [1.4, 1, 1, 2], rows),
            new(L.Get("Export.NativeTotals"), [L.Get("Export.Column.Currency"), L.Get("Export.Column.Amount")], [1, 2], subtotals),
            new(title, [L.Get("Export.ConvertedNet")], [1],
                [new[] { total.Total is { } value ? MoneyFormatter.Format(value, target) : L.Get("Export.Unavailable") }])
        ]) { FormatCulture = L.FormatCulture };
        new ExportPreviewWindow(content, exportTable: true, disclosureWarning: _workspace is { } ws ? ws.DisclosureWarning : null) { Owner = Window.GetWindow(this) }.ShowDialog();
    }

    private string Describe(AccountValue row, Currency target)
    {
        if (row.Provider is not { } bank) return L.Get("Common.SameCurrency");
        var name = RateRules.ProviderName(bank);
        if (row.Rates is not { } set) return name + " · " + L.Get("Fx.Missing");
        return name + (row.UsedFallback ? " · " + L.Get("RateSources.Fallback") : "") + " · " + set.EffectiveDate.ToString(L.DatePattern, L.FormatCulture) +
            (set.EffectiveDate < _date ? " · " + L.Get("Fx.Old") : "") + " · " +
            string.Join(" · ", set.Quotes.Where(q => q.CurrencyCode == row.Input.Account.Currency.Code ||
                q.CurrencyCode == target.Code).Select(q => RateRules.DescribeQuote(q, set.ReferenceCurrency, L.FormatCulture)));
    }
}
