using System.Windows;
using System.Windows.Controls;
using Moneta.Core;

namespace Moneta.App;

public partial class RateSourcesWindow : Window
{
    private sealed record Choice(RateProvider? Bank, string Label);
    private readonly ExchangeRateSession _session;
    private readonly Func<RateProvider, CancellationToken, OfficialRateSet?> _lastRetrieved;
    private readonly CancellationTokenSource _lifetime = new();
    private bool _ready;
    private OfficialRateSet? _latest;
    private RateProviderInfo[] _compatible = [];

    public RateSourcesWindow(IEnumerable<Currency> choices) : this(choices, App.CreateRateSession(),
        (bank, token) => App.RateCache.LastRetrieved(bank, token)) { }

    internal RateSourcesWindow(IEnumerable<Currency> choices, ExchangeRateSession session,
        Func<RateProvider, CancellationToken, OfficialRateSet?> lastRetrieved)
    {
        _session = session;
        _lastRetrieved = lastRetrieved;
        InitializeComponent();
        Source.ItemsSource = Target.ItemsSource = choices.ToArray();
        Source.SelectedIndex = 0;
        Target.SelectedIndex = Target.Items.Count > 1 ? 1 : 0;
        Provider.ItemsSource = RateProviders.All;
        Provider.SelectedIndex = 0;
        _session.Changed += SessionChanged;
        Closed += (_, _) =>
        {
            _lifetime.Cancel();
            _session.Changed -= SessionChanged;
            _session.Dispose();
            _lifetime.Dispose();
        };
        _ready = true;
        UpdatePair();
        UpdateProvider();
        Loaded += (_, _) => Source.Focus();
    }

    private bool TryPair(out string source, out string target)
    {
        source = Source.SelectedValue as string ?? "";
        target = Target.SelectedValue as string ?? "";
        return source.Length != 0 && target.Length != 0 && source != target;
    }

    private void PairChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_ready) UpdatePair();
    }

    private void UpdatePair()
    {
        _compatible = TryPair(out var source, out var target) ? OfficialRatePolicy.Compatible(source, target).ToArray() : [];
        Primary.ItemsSource = _compatible.Select(info => new Choice(info.Provider, info.Id + " · " + info.Institution)).ToArray();
        var route = OfficialRatePolicy.Route(source, target, App.SelectedRateProvider, App.Settings.Current.RatePairs);
        Primary.SelectedItem = Primary.Items.Cast<Choice>().FirstOrDefault(choice => choice.Bank == route.Primary);
        SavePair.IsEnabled = Primary.SelectedItem is Choice;
        UpdateFallback(route.Fallback);
    }

    private void PrimaryChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_ready) UpdateFallback((Fallback.SelectedItem as Choice)?.Bank);
    }

    private void UpdateFallback(RateProvider? preferred)
    {
        var bank = (Primary.SelectedItem as Choice)?.Bank;
        SavePair.Content = L.Get("RateSources.SavePair");
        Fallback.ItemsSource = new[] { new Choice(null, L.Get("RateSources.NoFallback")) }
            .Concat(_compatible.Where(info => info.Provider != bank).Select(info => new Choice(info.Provider, info.Id))).ToArray();
        Fallback.SelectedItem = Fallback.Items.Cast<Choice>().FirstOrDefault(choice => choice.Bank == preferred) ?? Fallback.Items[0];
        Fallback.IsEnabled = bank.HasValue;
    }

    private void SavePair_Click(object sender, RoutedEventArgs e)
    {
        if (!TryPair(out var source, out var target) || Primary.SelectedItem is not Choice { Bank: { } bank }) return;
        var settings = App.Settings.Current;
        var pairs = new Dictionary<string, RatePairPreference>(settings.RatePairs, StringComparer.Ordinal)
        {
            [OfficialRatePolicy.PairKey(source, target)] = new(bank, (Fallback.SelectedItem as Choice)?.Bank)
        };
        if (App.SaveSettings(settings with { RatePairs = pairs }, this))
            SavePair.Content = L.Get("RateSources.PairSaved");
    }

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        var settings = App.Settings.Current;
        if (App.SaveSettings(settings with { RateSource = "NBRB", RatePairs = new(StringComparer.Ordinal) }, this)) UpdatePair();
    }

    private void ProviderChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_ready) UpdateProvider();
    }

    private async void UpdateProvider()
    {
        if (Provider.SelectedItem is not RateProviderInfo bank) return;
        var codes = bank.Coverage.Append(bank.ReferenceCurrency).Order(StringComparer.Ordinal);
        Coverage.Text = L.Format("RateSources.Coverage", bank.ReferenceCurrency, bank.Earliest, string.Join(" · ", codes)) +
            "\n" + bank.PublicationAndQuotation;
        _latest = null;
        _ = _session.SelectAsync(bank.Provider, _session.Today, _lifetime.Token);
        var token = _lifetime.Token;
        try
        {
            var latest = await Task.Run(() => _lastRetrieved(bank.Provider, token), token);
            await Dispatcher.InvokeAsync(() =>
            {
                if (token.IsCancellationRequested || !ReferenceEquals(Provider.SelectedItem, bank)) return;
                _latest = latest;
                SessionChanged(this, EventArgs.Empty);
            });
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (RateException) { }
    }

    private void SessionChanged(object? sender, EventArgs e) => Dispatcher.BeginInvoke(() =>
    {
        if (_lifetime.IsCancellationRequested || Provider.SelectedItem is not RateProviderInfo bank) return;
        var state = _session.State;
        if (state.Provider != bank.Provider) return;
        RefreshProvider.IsEnabled = !state.IsRefreshing;
        CancelRefresh.IsEnabled = state.IsRefreshing;
        var latest = _latest is not null && (state.Rates is null || _latest.RetrievedUtc > state.Rates.RetrievedUtc) ? _latest : state.Rates;
        Status.Text = state.Message + (latest is { } rates
            ? " " + L.Format("RateSources.LastPublication", rates.EffectiveDate, rates.RetrievedUtc.ToLocalTime()) : "");
    });

    private async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        if (Provider.SelectedItem is RateProviderInfo bank)
            await _session.RefreshAsync(bank.Provider, _session.Today, _lifetime.Token);
    }

    private void CancelRefresh_Click(object sender, RoutedEventArgs e) => _session.Cancel();
}
