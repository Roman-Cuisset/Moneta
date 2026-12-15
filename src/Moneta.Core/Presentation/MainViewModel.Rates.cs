using System.Collections.ObjectModel;
using System.Collections.Specialized;

namespace Moneta.Core.Presentation;

public sealed partial class MainViewModel
{
    private readonly Dictionary<string, Currency> _presentationByCode = new(StringComparer.Ordinal);
    private readonly ObservableCollection<Currency> _presentationValues = [];
    private ReadOnlyObservableCollection<Currency>? _presentationView;
    private Func<string, string, DisplayPublication>? _resolve;
    public sealed record DisplayPublication(OfficialRateSet? Rates, RateProvider Provider, DateOnly Date,
        bool FromCache, string Message, bool Rejected);

    public void SetRateResolver(Func<string, string, DisplayPublication> resolve)
    {
        _resolve = resolve;
        NotifyDisplayCurrencyChanged();
    }

    private OfficialRateSet? _displayRates;
    private RateProvider _rateProvider;
    private DateOnly _valuationDate;
    private bool _rateFromCache;
    private bool _ratesConnected;
    private bool _ratePublicationRejected;
    private string _rateMessage = string.Empty;
    private string _projectedBalance = string.Empty;
    private string _projectedRateDescription = L.Get("MainViewModel.NoAccountSelectedNoActiveCurrencyExchangeService");

    public bool HasBalanceRateDetails => _selectedAccount is not null && !IsNativeDisplay;
    public string DisplayRateSummary { get; private set; } = string.Empty;
    public string DisplayRateWarning { get; private set; } = string.Empty;

    // Presentation currencies never enter the financial registry or CaptureDocument.
    private ReadOnlyObservableCollection<Currency> PresentationCurrencies
    {
        get
        {
            if (_presentationView is not null) return _presentationView;
            foreach (var currency in CurrencyRegistry.Currencies)
            {
                _presentationByCode.Add(currency.Code, currency);
                _presentationValues.Add(currency);
            }
            foreach (var currency in new CurrencyRegistry().Currencies)
                if (_presentationByCode.TryAdd(currency.Code, currency)) _presentationValues.Add(currency);
            _presentationView = new ReadOnlyObservableCollection<Currency>(_presentationValues);
            // Optional caller-owned registries must not retain discarded view models.
            var weak = new WeakReference<MainViewModel>(this);
            NotifyCollectionChangedEventHandler? handler = null;
            handler = (sender, _) =>
            {
                if (weak.TryGetTarget(out var model)) model.SynchronizePresentationCurrencies();
                else if (sender is INotifyCollectionChanged changes) changes.CollectionChanged -= handler;
            };
            ((INotifyCollectionChanged)CurrencyRegistry.Currencies).CollectionChanged += handler;
            return _presentationView;
        }
    }

    private bool TryPresentationCurrency(string code, out Currency? currency)
    {
        _ = PresentationCurrencies;
        return _presentationByCode.TryGetValue(code, out currency);
    }

    private void SynchronizePresentationCurrencies()
    {
        foreach (var currency in CurrencyRegistry.Currencies)
        {
            if (_presentationByCode.TryAdd(currency.Code, currency)) _presentationValues.Add(currency);
            else if (!ReferenceEquals(_presentationByCode[currency.Code], currency))
            {
                _presentationByCode[currency.Code] = currency;
                for (var index = 0; index < _presentationValues.Count; index++)
                    if (_presentationValues[index].Code == currency.Code) { _presentationValues[index] = currency; break; }
                if (_displayCurrency?.Code == currency.Code) _displayCurrency = currency;
            }
        }
        NotifyDisplayCurrencyChanged();
    }

    public string NativeBalanceDescription => _selectedAccount is not null && !IsNativeDisplay
        ? L.Get("MainViewModel.NativeBalance") + _selectedAccount.BalanceText : string.Empty;

    public void UpdateRateDisplay(OfficialRateSet? rates, RateProvider provider, DateOnly date, bool fromCache, string message,
        bool publicationRejected = false)
    {
        _ = RateRules.ReferenceCurrency(provider);
        if (date == default) throw new ArgumentException(L.Get("MainViewModel.InvalidValuationDate"), nameof(date));
        if (rates is not null)
        {
            RateRules.Validate(rates);
            if (rates.Provider != provider || rates.EffectiveDate > date || date.DayNumber - rates.EffectiveDate.DayNumber > RateRules.MaximumAgeDays)
                throw new ArgumentException(L.Get("MainViewModel.RatingsIncompatibleWithTheSupplierOrDateOf"), nameof(rates));
        }
        _displayRates = rates;
        _rateProvider = provider;
        _valuationDate = date;
        _rateFromCache = fromCache;
        _rateMessage = message;
        _ratePublicationRejected = publicationRejected;
        _ratesConnected = true;
        NotifyDisplayCurrencyChanged();
    }

    private void RefreshRateProjection()
    {
        DisplayRateSummary = string.Empty;
        DisplayRateWarning = string.Empty;
        if (_selectedAccount is null)
        {
            _projectedBalance = string.Empty;
            _projectedRateDescription = L.Get("MainViewModel.NoAccountSelected") + (_ratesConnected ? " " + _rateMessage : L.Get("MainViewModel.NoActiveCurrencyExchangeServiceNoPriceCharged"));
            return;
        }
        if (IsNativeDisplay)
        {
            _projectedBalance = _selectedAccount.BalanceText;
            _projectedRateDescription = L.Format("MainViewModel.NativeCurrency0NoConversion", (_selectedAccount.CurrencyCode)) +
                (_ratesConnected ? string.Empty : L.Get("MainViewModel.NoActiveCurrencyExchangeServiceNoPriceCharged"));
            return;
        }
        if (_resolve is not null && _displayCurrency is not null)
        {
            (_displayRates, _rateProvider, _valuationDate, _rateFromCache, _rateMessage, _ratePublicationRejected) =
                _resolve(_selectedAccount.CurrencyCode, _displayCurrency.Code);
            _ratesConnected = true;
        }
        _projectedBalance = L.Get("MainViewModel.ExchangeRateUnavailable");
        _projectedRateDescription = L.Format("RateDisplay.RequestedPair", _selectedAccount.CurrencyCode, _displayCurrency?.Code);
        if (_ratePublicationRejected) DisplayRateWarning = L.Get("RateDisplay.RejectedPublication");
        if (!_ratesConnected)
        {
            _projectedRateDescription += L.Get("MainViewModel.NoActiveCurrencyExchangeServiceNoPriceCharged2");
            return;
        }
        if (_displayRates is null || _displayCurrency is null)
        {
            _projectedRateDescription += RateRules.ProviderName(_rateProvider) + " · " + _rateMessage;
            return;
        }
        try
        {
            var estimate = RateConverter.ConvertAmount(_selectedAccount.Balance, _selectedAccount.CurrencyCode, _displayCurrency, _displayRates);
            _projectedBalance = MoneyFormatter.Format(estimate, _displayCurrency);
            var age = _valuationDate.DayNumber - _displayRates.EffectiveDate.DayNumber;
            var quotes = _displayRates.Quotes.Where(quote => quote.CurrencyCode == _selectedAccount.CurrencyCode || quote.CurrencyCode == _displayCurrency.Code)
                .Select(quote => $"{quote.Nominal} {quote.CurrencyCode} = {quote.OfficialValue.ToString("G29", L.Culture)} {_displayRates.ReferenceCurrency}");
            DisplayRateSummary = L.Format("RateDisplay.SourceAndDate", RateRules.ProviderName(_rateProvider), _displayRates.EffectiveDate);
            if (age > 0)
            {
                var ageWarning = L.Format("RateDisplay.OlderPublication", age);
                DisplayRateWarning = DisplayRateWarning.Length == 0 ? ageWarning : ageWarning + "\n" + DisplayRateWarning;
            }
            var provenance = string.IsNullOrWhiteSpace(_rateMessage)
                ? L.Get(_rateFromCache ? "RateDisplay.LocalCache" : "MainViewModel.NetworkResponseValidated")
                : _rateMessage;
            _projectedRateDescription = L.Format("MainViewModel.DateRequested0MmDdYyyyRecoveredOn", _valuationDate, _displayRates.RetrievedUtc.ToLocalTime()).Trim()
                + "\n" + L.Format("RateDisplay.AppliedQuotes", string.Join(" · ", quotes)).Trim()
                + "\n" + provenance.Trim();
        }
        catch (Exception error) when (error is RateException or OverflowException or ArgumentException)
        {
            if (error is not RateException { Failure: RateFailure.Unavailable })
                DisplayRateWarning = L.Get("RateDisplay.UnusableRate");
            _projectedRateDescription += error.Message + " " + _rateMessage;
        }
    }
}
