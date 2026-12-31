using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Moneta.Core;
using Moneta.Core.Presentation;

namespace Moneta.App;

public partial class RatesWindow : Window
{
    private static CultureInfo DisplayCulture => L.FormatCulture;
    private readonly ExchangeRateSession _session;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly RateProviderInfo[] _allProviders;
    private readonly HashSet<string> _activeCodes;
    private bool _updating;
    private bool _closed;
    private long _historyGeneration;

    public RatesWindow(ExchangeRateSession session, IEnumerable<Currency>? currencies = null)
    {
        _session = session;
        InitializeComponent();
        var choices = (currencies ?? new CurrencyRegistry().Currencies).ToArray();
        _activeCodes = choices.Select(c => c.Code).ToHashSet(StringComparer.Ordinal);
        _allProviders = RateProviders.All
            .OrderBy(info => info.Institution, StringComparer.Create(L.Culture, ignoreCase: true))
            .ThenBy(info => info.Id, StringComparer.Ordinal)
            .ToArray();
        UpdateProviderChoices(session.State.Provider);
        ConvertSource.ItemsSource = ConvertTarget.ItemsSource = choices;
        ConvertSource.SelectedItem = choices.FirstOrDefault(currency => currency.Code == "BYN") ?? choices.FirstOrDefault();
        ConvertTarget.SelectedItem = choices.FirstOrDefault(currency => currency.Code == "EUR") ?? choices.FirstOrDefault();
        ConvertInput.Text = MoneyInput.FormatForEdit(1000m, (ConvertSource.SelectedItem as Currency)?.DecimalPlaces ?? 2);
        _session.Changed += Session_Changed;
        Closed += (_, _) =>
        {
            _closed = true;
            _session.Changed -= Session_Changed;
            _lifetime.Cancel();
            _lifetime.Dispose();
        };
        Loaded += (_, _) =>
        {
            ProviderChoice.Focus();
        };
        RefreshView();
    }

    private void UpdateProviderChoices(RateProvider ensureIncluded)
    {
        var relevant = _allProviders
            .Where(info => info.Provider == ensureIncluded ||
                _activeCodes.Contains(info.ReferenceCurrency) ||
                _activeCodes.Any(code => info.Coverage.Contains(code)))
            .ToArray();
        var list = relevant.Length == 0 ? _allProviders : relevant;
        if (ProviderChoice.ItemsSource is not RateProviderInfo[] existing || !existing.SequenceEqual(list))
            ProviderChoice.ItemsSource = list;
    }

    private void Session_Changed(object? sender, EventArgs e)
    {
        if (!_closed && !Dispatcher.HasShutdownStarted)
            Dispatcher.BeginInvoke(() => { if (!_closed) RefreshView(); });
    }

    private void RefreshView()
    {
        var state = _session.State;
        if (state.IsRefreshing) HistoryGrid.ItemsSource = Array.Empty<HistoryRow>();
        _updating = true;
        try
        {
            UpdateProviderChoices(state.Provider);
            ProviderChoice.SelectedValue = state.Provider;
            QueryDate.Text = state.Date.ToString(L.DatePattern, DisplayCulture);
            QueryDate.IsEnabled = !state.IsRefreshing;
            RefreshButton.IsEnabled = !state.IsRefreshing;
            CancelRefreshButton.IsEnabled = state.IsRefreshing;
            RateStatus.Text = RateRules.ProviderName(state.Provider) + " — " + state.Message;
            ConversionResult.Text = string.Empty;
            ErrorText.Text = string.Empty;
            if (state.Rates is not { } rates)
            {
                QuotesGrid.ItemsSource = Array.Empty<QuoteRow>();
                RateDates.Text = L.Format("RatesWindow.DateOfValuationRequested0MmDdYyyy", (state.Date));
                TraceInformation.Text = L.Get("RatesWindow.NoEstimatedAmountWithoutValidOfficialPublicationIndependent");
            }
            else
            {
                var rows = rates.Quotes.Select(quote => new QuoteRow(quote.CurrencyCode, quote.Name,
                    quote.Nominal.ToString("N0", DisplayCulture), quote.OfficialValue.ToString("G29", DisplayCulture), rates.ReferenceCurrency,
                    quote.SourceId.Length == 0 ? quote.NumericCode : quote.SourceId)).ToList();
                rows.Add(new(rates.ReferenceCurrency, L.Get("RatesWindow.ReferenceCurrency"), "1", "1", rates.ReferenceCurrency,
                    L.Get("RatesWindow.MathematicalIdentityNotAPublishedRate")));
                QuotesGrid.ItemsSource = rows.OrderBy(row => row.Code, StringComparer.Ordinal).ToArray();
                RateDates.Text = L.Format("RatesWindow.Requested0MmDdYyyyActualEffect1", (state.Date), (rates.EffectiveDate), (rates.RequestedDate), (rates.RetrievedUtc.ToLocalTime())) +
                    (state.FromCache ? state.IsPersistent ? L.Get("RateDisplay.DiskCache") : L.Get("RatesWindow.MemoryOnlyPersistenceNotConfirmed") : state.IsPersistent ? L.Get("RatesWindow.HttpsResponseStored") : L.Get("RatesWindow.HttpsResponseCacheNotSaved")) +
                    L.Get("RatesWindow.ReferenceValueQuotedAmountOfficialNominalValue");
                TraceInformation.Text = rates.Endpoint;
                TraceInformation.ToolTip = L.Get("RatesWindow.Sha256OfTheOriginalContent") + rates.PayloadSha256;
            }
        }
        finally { _updating = false; }
        if (!state.IsRefreshing) _ = LoadHistoryAsync(state.Provider);
    }

    private async Task LoadHistoryAsync(RateProvider provider)
    {
        var generation = ++_historyGeneration;
        try
        {
            var rows = await _session.HistoryAsync(_lifetime.Token);
            if (_closed || generation != _historyGeneration || _session.State.Provider != provider) return;
            HistoryGrid.ItemsSource = rows.Select(row => new HistoryRow(
                row.EffectiveDate.ToString(L.DatePattern, DisplayCulture), row.RequestedDate.ToString(L.DatePattern, DisplayCulture),
                row.RetrievedUtc.ToLocalTime().ToString(L.DatePattern + " HH:mm:ss", DisplayCulture), row.PayloadSha256)).ToArray();
        }
        catch (OperationCanceledException) { }
        catch (ObjectDisposedException) when (_closed) { }
        catch (RateException error)
        {
            if (!_closed && generation == _historyGeneration) ErrorText.Text = error.Message;
        }
    }

    private void Provider_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_updating || ProviderChoice.SelectedValue is not RateProvider bank) return;
        if (_session.State.Provider != bank)
            _ = _session.SelectAsync(bank, _session.State.Date, _lifetime.Token);
    }

    private bool TryDate(out DateOnly date)
    {
        if (DateOnly.TryParseExact(QueryDate.Text, L.DatePattern, DisplayCulture, DateTimeStyles.None, out date) && date != default) return true;
        ErrorText.Text = L.Get("RatesWindow.InvalidDateUseMmDdYyyy");
        QueryDate.Focus();
        return false;
    }

    private async void LoadDate_Click(object sender, RoutedEventArgs e)
    {
        if (TryDate(out var date)) await _session.SelectAsync(_session.State.Provider, date, _lifetime.Token);
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        if (!TryDate(out var date)) return;
        await _session.RefreshAsync(_session.State.Provider, date, _lifetime.Token);
    }

    private void CancelRefresh_Click(object sender, RoutedEventArgs e) => _session.Cancel();

    private async void Convert_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            ErrorText.Text = string.Empty;
            ConversionResult.Text = string.Empty;
            if (ConvertSource.SelectedItem is not Currency source || ConvertTarget.SelectedItem is not Currency target)
                throw new ArgumentException(L.Get("RatesWindow.ChooseTwoCurrenciesOfPresentation"));
            var amount = MoneyInput.ParseLocalized(ConvertInput.Text, source, allowNegative: true);
            if (source.Code == target.Code)
            {
                ConversionResult.Text = MoneyFormatter.Format(amount, source) + L.Get("RatesWindow.IdentityUnchanged");
                return;
            }
            if (!TryDate(out var date)) return;
            var result = await App.HistoricalFx.ValueAsync(new(HistoricalUse.Conversion, date, amount, source.Code),
                target, App.SelectedRateProvider, HistoricalRateAccess.CacheOnly, _lifetime.Token);
            if (_closed || !Equals(source, ConvertSource.SelectedItem) ||
                !Equals(target, ConvertTarget.SelectedItem)) return;
            if (result.Proof is not { Quotation: { } quote } proof)
                throw new RateException(RateFailure.Unavailable, result.Detail ?? L.Get("RatesWindow.ExchangeRateNotAvailable"));
            ConversionResult.Text = MoneyFormatter.Format(amount, source) + " → " + MoneyFormatter.Format(proof.Value, target) +
                L.Format("RatesWindow.Estimate0PriceOf1MmDdYyyy", RateRules.ProviderName(quote.Provider), quote.EffectiveDate) +
                (quote.FallbackFor is { } primary ? " " + L.Format("RateSources.FallbackUsed", RateRules.ProviderName(primary),
                    RateRules.ProviderName(quote.Provider)) : "");

        }
        catch (OperationCanceledException) when (_closed) { }
        catch (ObjectDisposedException) when (_closed) { }
        catch (Exception error) when (error is ArgumentException or OverflowException or RateException)
        {
            ErrorText.Text = error.Message;
        }
    }

    private sealed record QuoteRow(string Code, string Name, string Nominal, string Value, string Reference, string Note);
    private sealed record HistoryRow(string Effective, string Requested, string Retrieved, string Hash);
}
