namespace Moneta.Core;

public sealed record RatePairPreference(RateProvider Primary, RateProvider? Fallback = null);

public static class OfficialRatePolicy
{
    public static RateProvider ResolveLegacy(string source, string target, RateProvider rubByn) =>
        (source, target) switch
        {
            ("EUR", "RUB") or ("RUB", "EUR") => RateProvider.Cbr,
            ("EUR", "BYN") or ("BYN", "EUR") => RateProvider.Nbrb,
            ("RUB", "BYN") or ("BYN", "RUB") => rubByn,
            // Other pairs use a single publication, preferring the bank of the reference currency.
            ("RUB", _) or (_, "RUB") => RateProvider.Cbr,
            _ => RateProvider.Nbrb
        };

    public static string PairKey(string source, string target) =>
        string.CompareOrdinal(source, target) < 0 ? $"{source}/{target}" : $"{target}/{source}";

    public static IEnumerable<RateProviderInfo> Compatible(string source, string target,
        IReadOnlySet<RateProvider>? disabled = null) =>
        RateProviders.All.Where(provider => provider.Covers(source, target) &&
            (disabled is null || !disabled.Contains(provider.Provider)));

    public static bool IsDirect(RateProviderInfo provider, string source, string target) =>
        provider.ReferenceCurrency == source || provider.ReferenceCurrency == target;

    public static RatePairPreference Route(string source, string target, RateProvider rubByn,
        IReadOnlyDictionary<string, RatePairPreference>? overrides = null,
        IReadOnlySet<RateProvider>? disabled = null)
    {
        if (overrides?.TryGetValue(PairKey(source, target), out var route) == true) return route;
        var legacy = ResolveLegacy(source, target, rubByn);
        if (PairKey(source, target) is "BYN/EUR" or "EUR/RUB" or "BYN/RUB") return new(legacy);
        var compatible = Compatible(source, target, disabled).ToArray();
        if (compatible.Length == 0 && disabled is not null)
            compatible = Compatible(source, target).ToArray();
        var preferred = compatible.FirstOrDefault(info => info.Provider == RateProvider.Ecb) ??
            compatible.FirstOrDefault(info => info.Frequency is RateFrequency.Daily or RateFrequency.BusinessDays &&
                (info.ReferenceCurrency == source || info.ReferenceCurrency == target)) ??
            compatible.FirstOrDefault(info => info.Frequency is RateFrequency.Daily or RateFrequency.BusinessDays) ??
            compatible.FirstOrDefault(info => info.Frequency == RateFrequency.Weekly) ??
            compatible.FirstOrDefault();
        return new(preferred?.Provider ?? legacy);
    }

    public static RateProvider Resolve(string source, string target, RateProvider rubByn) =>
        Route(source, target, rubByn).Primary;

    public static (string Code, RatePairPreference Route)[] NeededFor(IEnumerable<string> sourceCodes, string target,
        RateProvider rubByn, IReadOnlyDictionary<string, RatePairPreference>? overrides = null,
        IReadOnlySet<RateProvider>? disabled = null) =>
        sourceCodes.Where(code => code != target).Distinct(StringComparer.Ordinal)
            .Select(code => (Code: code, Route: Route(code, target, rubByn, overrides, disabled)))
            .Where(item => RateProviders.Get(item.Route.Primary).Covers(item.Code, target)).ToArray();

    public static bool ContainsPair(OfficialRateSet set, string source, string target) =>
        (source == set.ReferenceCurrency || set.Quotes.Any(quote => quote.CurrencyCode == source)) &&
        (target == set.ReferenceCurrency || set.Quotes.Any(quote => quote.CurrencyCode == target));

    public static void ValidatePreferences(IReadOnlyDictionary<string, RatePairPreference> preferences, bool requireCurrentCoverage = true)
    {
        foreach (var (key, route) in preferences)
        {
            if (key.Length != 7 || key[3] != '/' || !RateRules.IsCurrencyCode(key[..3]) || !RateRules.IsCurrencyCode(key[4..]) ||
                key != PairKey(key[..3], key[4..]) || route is null || !Enum.IsDefined(route.Primary) ||
                requireCurrentCoverage && !RateProviders.Get(route.Primary).Covers(key[..3], key[4..]) || route.Fallback == route.Primary ||
                route.Fallback is { } fallback && (!Enum.IsDefined(fallback) ||
                    requireCurrentCoverage && !RateProviders.Get(fallback).Covers(key[..3], key[4..])))
                throw new ArgumentException(L.Get("RateSources.InvalidPreference"));
        }
    }

}

public sealed record BalanceInput(Account Account, decimal Balance, decimal Future = 0);
public sealed record AccountValue(BalanceInput Input, decimal? Converted, RateProvider? Provider, OfficialRateSet? Rates)
{
    public bool UsedFallback { get; init; }
}
public sealed record AccountTotal(IReadOnlyList<AccountValue> Rows, IReadOnlyList<CurrencyAmount> Native,
    decimal? Total, Currency Target)
{
    public static AccountTotal Calculate(IEnumerable<BalanceInput> accounts, Currency target, bool archived,
        DateOnly date, RateProvider rubByn, Func<RateProvider, OfficialRateSet?> rates,
        IReadOnlyDictionary<string, RatePairPreference>? preferences = null,
        IReadOnlySet<RateProvider>? disabled = null)
    {
        var rows = new List<AccountValue>();
        foreach (var input in accounts)
        {
            if (!archived && input.Account.IsArchived) continue;
            var code = input.Account.Currency.Code;
            if (code == target.Code)
            {
                rows.Add(new(input, RateConverter.ConvertQuoted(input.Balance, target, null, null), null, null));
                continue;
            }
            var route = preferences is null ? new(OfficialRatePolicy.ResolveLegacy(code, target.Code, rubByn)) :
                OfficialRatePolicy.Route(code, target.Code, rubByn, preferences, disabled);
            bool Usable(OfficialRateSet? candidate, RateProvider bank) => candidate?.Provider == bank &&
                candidate.EffectiveDate <= date && date.DayNumber - candidate.EffectiveDate.DayNumber <= RateRules.MaximumAgeDays &&
                OfficialRatePolicy.ContainsPair(candidate, code, target.Code);
            var provider = route.Primary;
            var set = rates(provider);
            if (!Usable(set, provider) && route.Fallback is { } fallback && Usable(rates(fallback), fallback))
            {
                provider = fallback;
                set = rates(fallback);
            }
            decimal? converted = null;
            if (Usable(set, provider))
            {
                try { converted = RateConverter.ConvertAmount(input.Balance, code, target, set!); }
                catch (Exception ex) when (ex is RateException or OverflowException or ArgumentException) { }
            }
            rows.Add(new(input, converted, provider, converted.HasValue ? set : null) { UsedFallback = provider != route.Primary });
        }
        var native = rows.GroupBy(row => row.Input.Account.Currency.Code)
            .Select(group => new CurrencyAmount(RateConverter.SumRounded(
                group.Select(row => row.Input.Balance), group.First().Input.Account.Currency), group.Key)).ToArray();
        return new(rows, native, rows.Count > 0 && rows.All(row => row.Converted.HasValue)
            ? RateConverter.SumAccounts(rows, target) : null, target);
    }
}
