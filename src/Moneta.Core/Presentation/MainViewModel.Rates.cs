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

    private string[]? _activeCurrencyCodes;
    private static readonly Currency[] LegacyPresentationCurrencies = new CurrencyRegistry().Currencies.ToArray();

    public void SetActiveCurrencies(IEnumerable<string> codes)
    {
        var normalized = codes.Distinct(StringComparer.Ordinal).ToArray();
        if (_activeCurrencyCodes is not null && _activeCurrencyCodes.SequenceEqual(normalized)) return;
        _activeCurrencyCodes = normalized;
        if (_presentationView is not null) SynchronizePresentationCurrencies();
    }

    // Existing accounts (including archives) and budgets stay available for consultation.
    private Currency[] PresentationChoices() => _activeCurrencyCodes is null
        ? FinancialCurrencies().Concat(LegacyPresentationCurrencies).DistinctBy(currency => currency.Code).ToArray()
        : CurrencyCatalog.Choices(_activeCurrencyCodes, FinancialCurrencies(),
            _accounts.Select(summary => summary.Account.Currency).Concat(Budgets.Select(budget => ResolveCurrency(budget.CurrencyCode))));

    public Currency[] CurrencyChoicesForNewUse(Currency? current = null) =>
        _activeCurrencyCodes is null ? FinancialCurrencies()
            : CurrencyCatalog.Choices(_activeCurrencyCodes, FinancialCurrencies(), current is null ? [] : [current]);

    public Currency ResolveCurrency(string code)
    {
        if (CurrencyRegistry.TryGet(code, out var stored)) return stored!;
        if (_accounts.FirstOrDefault(account => account.CurrencyCode == code) is { } account) return account.Account.Currency;
        if (CurrencyCatalog.TryGet(code, out var definition)) return definition!.ToCurrency();
        return CurrencyRegistry.Get(code);
    }

    private Currency[] FinancialCurrencies(IEnumerable<Account>? accounts = null, IEnumerable<BudgetPlan>? budgets = null,
        InvestmentBook? investments = null) =>
        CurrencyRegistry.Currencies.Concat((accounts ?? _accounts.Select(summary => summary.Account)).Select(account => account.Currency))
            .Concat((budgets ?? Budgets).Select(budget => ResolveCurrency(budget.CurrencyCode)))
            .Concat((investments ?? Investments).Assets.Select(item => ResolveCurrency(item.CurrencyCode)))
            .Concat((investments ?? Investments).Portfolios.Select(item => ResolveCurrency(item.CurrencyCode)))
            .Concat((investments ?? Investments).Trades.Select(item => item.SettlementCode).OfType<string>().Select(ResolveCurrency))
            .DistinctBy(currency => currency.Code).ToArray();

    private ReadOnlyObservableCollection<Currency> PresentationCurrencies
    {
        get
        {
            if (_presentationView is not null) return _presentationView;
            _presentationView = new ReadOnlyObservableCollection<Currency>(_presentationValues);
            var weak = new WeakReference<MainViewModel>(this);
            NotifyCollectionChangedEventHandler? handler = null;
            handler = (sender, _) =>
            {
                if (weak.TryGetTarget(out var model)) model.SynchronizePresentationCurrencies();
                else if (sender is INotifyCollectionChanged changes) changes.CollectionChanged -= handler;
            };
            ((INotifyCollectionChanged)CurrencyRegistry.Currencies).CollectionChanged += handler;
            SynchronizePresentationCurrencies();
            return _presentationView;
        }
    }

    private bool TryPresentationCurrency(string code, out Currency? currency)
    {
        _ = PresentationCurrencies;
        return _presentationByCode.TryGetValue(code, out currency);
    }

    private bool CanUseNativeCurrency(Currency currency, Currency? current = null) =>
        CurrencyChoicesForNewUse(current).Any(choice => choice == currency);

    private bool _updatingCurrencyChoices;

    private void SynchronizePresentationCurrencies()
    {
        if (_presentationView is null) return;
        var choices = PresentationChoices();
        if (_presentationValues.SequenceEqual(choices)) return;
        _presentationByCode.Clear();
        foreach (var choice in choices) _presentationByCode.Add(choice.Code, choice);
        _updatingCurrencyChoices = true;
        try
        {
            if (_displayCurrency is { } selected)
                _displayCurrency = _presentationByCode.GetValueOrDefault(selected.Code) ?? _selectedAccount?.Account.Currency;
            for (var index = _presentationValues.Count - 1; index >= 0; index--)
                if (_presentationByCode.GetValueOrDefault(_presentationValues[index].Code) != _presentationValues[index])
                    _presentationValues.RemoveAt(index);
            for (var index = 0; index < choices.Length; index++)
            {
                var choice = choices[index];
                if (index == _presentationValues.Count) _presentationValues.Add(choice);
                else if (_presentationValues[index] != choice)
                {
                    var existing = _presentationValues.IndexOf(choice);
                    if (existing >= 0) _presentationValues.Move(existing, index);
                    else _presentationValues.Insert(index, choice);
                }
            }
        }
        finally { _updatingCurrencyChoices = false; }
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
                .Select(quote => RateRules.DescribeQuote(quote, _displayRates.ReferenceCurrency, L.FormatCulture));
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
