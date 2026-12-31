using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Moneta.Core;

namespace Moneta.App;

public partial class RateSourcesWindow : Window
{
    private sealed record Choice(RateProvider? Bank, string Label);
    private sealed record ProviderEntry(RateProviderInfo Info, bool IsEnabled)
    {
        public string DisplayLine =>
            $"{Info.Institution} ({Info.Id}) · {Info.ReferenceCurrency} · {Info.Coverage.Count + 1}" +
            (IsEnabled ? "" : " · " + L.Get("RateSources.DisabledTag"));
    }

    private readonly ExchangeRateSession _session;
    private readonly Func<RateProvider, CancellationToken, OfficialRateSet?> _lastRetrieved;
    private readonly CancellationTokenSource _lifetime = new();
    private bool _ready;
    private bool _closed;
    private bool _updatingCheck;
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
        RefreshProviderList(null);
        _session.Changed += SessionChanged;
        Closed += (_, _) =>
        {
            _closed = true;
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

    private void RefreshProviderList(RateProvider? keepSelected)
    {
        var term = ProviderSearch.Text?.Trim() ?? "";
        var disabled = App.DisabledRateProviders();
        var compare = L.Culture.CompareInfo;
        var invariant = CultureInfo.InvariantCulture.CompareInfo;
        const CompareOptions opts = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;

        bool Matches(RateProviderInfo info)
        {
            if (term.Length == 0) return true;
            if (info.Id.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                info.ReferenceCurrency.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                info.CountryCode.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                info.Coverage.Any(code => code.Contains(term, StringComparison.OrdinalIgnoreCase)))
                return true;
            if (compare.IndexOf(info.Institution, term, opts) >= 0 ||
                invariant.IndexOf(info.Institution, term, opts) >= 0)
                return true;
            if (info.CountryName.Length > 0 &&
                (compare.IndexOf(info.CountryName, term, opts) >= 0 ||
                 invariant.IndexOf(info.CountryName, term, opts) >= 0))
                return true;
            return false;
        }

        var sorted = RateProviders.All
            .Where(Matches)
            .OrderBy(info => info.Institution, StringComparer.Create(L.Culture, ignoreCase: true))
            .ThenBy(info => info.Id, StringComparer.Ordinal)
            .Select(info => new ProviderEntry(info, !disabled.Contains(info.Provider)))
            .ToArray();

        Provider.ItemsSource = sorted;
        ProviderCount.Text = L.Format("RateSources.ProviderCount", sorted.Length, RateProviders.All.Count);
        var selected = keepSelected is { } target
            ? sorted.FirstOrDefault(item => item.Info.Provider == target) ?? sorted.FirstOrDefault()
            : sorted.FirstOrDefault();
        Provider.SelectedItem = selected;
    }

    private void ProviderSearch_Changed(object sender, TextChangedEventArgs e)
    {
        if (!_ready) return;
        var current = (Provider.SelectedItem as ProviderEntry)?.Info.Provider;
        RefreshProviderList(current);
        UpdateProvider();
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

    private static string DescribeChoice(RateProviderInfo info, string source, string target)
    {
        var kind = OfficialRatePolicy.IsDirect(info, source, target)
            ? L.Get("RateSources.Direct")
            : L.Format("RateSources.CrossVia", info.ReferenceCurrency);
        return $"{info.Id} · {info.Institution} ({kind}, {info.FrequencyLabel})";
    }

    private void UpdatePair()
    {
        var disabled = App.DisabledRateProviders();
        _compatible = TryPair(out var source, out var target)
            ? OfficialRatePolicy.Compatible(source, target, disabled).ToArray()
            : [];
        if (_compatible.Length == 0 && TryPair(out source, out target))
            _compatible = OfficialRatePolicy.Compatible(source, target).ToArray();
        Primary.ItemsSource = _compatible.Select(info => new Choice(info.Provider, DescribeChoice(info, source, target))).ToArray();
        var route = OfficialRatePolicy.Route(source, target, App.SelectedRateProvider, App.Settings.Current.RatePairs, disabled);
        Primary.SelectedItem = Primary.Items.Cast<Choice>().FirstOrDefault(choice => choice.Bank == route.Primary);
        SavePair.IsEnabled = Primary.SelectedItem is Choice;
        UpdateFallback(route.Fallback, source, target);
    }

    private void PrimaryChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_ready && TryPair(out var source, out var target))
            UpdateFallback((Fallback.SelectedItem as Choice)?.Bank, source, target);
    }

    private void UpdateFallback(RateProvider? preferred, string source, string target)
    {
        var bank = (Primary.SelectedItem as Choice)?.Bank;
        SavePair.Content = L.Get("RateSources.SavePair");
        Fallback.ItemsSource = new[] { new Choice(null, L.Get("RateSources.NoFallback")) }
            .Concat(_compatible.Where(info => info.Provider != bank)
                .Select(info => new Choice(info.Provider, DescribeChoice(info, source, target))))
            .ToArray();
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
        if (App.SaveSettings(settings with { RateSource = "NBRB", RatePairs = new(StringComparer.Ordinal), DisabledRateProviders = [] }, this))
        {
            var current = (Provider.SelectedItem as ProviderEntry)?.Info.Provider;
            RefreshProviderList(current);
            UpdatePair();
            UpdateProvider();
        }
    }

    private void ProviderEnabled_Click(object sender, RoutedEventArgs e)
    {
        if (!_ready || _updatingCheck || Provider.SelectedItem is not ProviderEntry entry) return;
        var enabled = ProviderEnabled.IsChecked == true;
        var settings = App.Settings.Current;
        var disabled = settings.DisabledRateProviders.ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (enabled) disabled.Remove(entry.Info.Id);
        else disabled.Add(entry.Info.Id);
        var updated = disabled.Order(StringComparer.Ordinal).ToArray();
        if (App.SaveSettings(settings with { DisabledRateProviders = updated }, this))
        {
            RefreshProviderList(entry.Info.Provider);
            UpdatePair();
        }
        else
        {
            _updatingCheck = true;
            ProviderEnabled.IsChecked = !enabled;
            _updatingCheck = false;
        }
    }

    private void ProviderChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_ready) UpdateProvider();
    }

    private async void UpdateProvider()
    {
        if (Provider.SelectedItem is not ProviderEntry entry)
        {
            ProviderEnabled.IsEnabled = false;
            RefreshProvider.IsEnabled = false;
            CancelRefresh.IsEnabled = false;
            OpenOfficialLink.IsEnabled = false;
            ProviderSummary.Text = "";
            Coverage.Text = "";
            Status.Text = "";
            return;
        }
        var bank = entry.Info;
        _updatingCheck = true;
        try
        {
            ProviderEnabled.IsEnabled = true;
            ProviderEnabled.IsChecked = entry.IsEnabled;
        }
        finally { _updatingCheck = false; }

        OpenOfficialLink.IsEnabled = Uri.TryCreate(bank.OfficialUrl, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps;
        OpenOfficialLink.ToolTip = bank.OfficialUrl;
        var codes = bank.Coverage.Append(bank.ReferenceCurrency).Order(StringComparer.Ordinal).ToArray();
        ProviderSummary.Text = L.Format("RateSources.Metadata",
            bank.CountryName, bank.ReferenceCurrency, codes.Length, bank.QuotationKindLabel, bank.FrequencyLabel, bank.Earliest);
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
                if (token.IsCancellationRequested || (Provider.SelectedItem as ProviderEntry)?.Info.Provider != bank.Provider) return;
                _latest = latest;
                SessionChanged(this, EventArgs.Empty);
            });
        }
        catch (OperationCanceledException) when (_closed) { }
        catch (ObjectDisposedException) when (_closed) { }
        catch (RateException) { }
    }

    private void SessionChanged(object? sender, EventArgs e) => Dispatcher.BeginInvoke(() =>
    {
        if (_closed || Provider.SelectedItem is not ProviderEntry entry) return;
        var bank = entry.Info;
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
        if (Provider.SelectedItem is ProviderEntry entry)
            await _session.RefreshAsync(entry.Info.Provider, _session.Today, _lifetime.Token);
    }

    private void CancelRefresh_Click(object sender, RoutedEventArgs e) => _session.Cancel();

    private void OpenOfficialLink_Click(object sender, RoutedEventArgs e)
    {
        if (Provider.SelectedItem is not ProviderEntry entry) return;
        if (!Uri.TryCreate(entry.Info.OfficialUrl, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            return;
        try
        {
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
        }
        catch (Exception)
        {
            // Ignore shell launch errors on locked-down environments.
        }
    }
}
