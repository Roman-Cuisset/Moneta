using Moneta.Core;

namespace Moneta.Infrastructure.ExchangeRates;

public sealed class ProviderRateCache : IRateCache, IHistoricalRateCache
{
    private readonly Dictionary<RateProvider, SqliteRateCache> _caches;

    public ProviderRateCache(string? directory = null)
    {
        directory ??= Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Moneta");
        var legacy = new SqliteRateCache(Path.Combine(directory, "exchange-rates.sqlite"));
        _caches = RateProviders.All.ToDictionary(info => info.Provider, info => info.Provider is RateProvider.Nbrb or RateProvider.Cbr
            ? legacy : new SqliteRateCache(Path.Combine(directory, $"exchange-rates-{info.Id.ToLowerInvariant()}.sqlite"), info.Provider));
    }

    public OfficialRateSet? Find(RateProvider provider, DateOnly date, int maximumAgeDays = 31,
        CancellationToken cancellationToken = default) => _caches[provider].Find(provider, date, maximumAgeDays, cancellationToken);

    public OfficialRateSet? FindForRequestedDate(RateProvider provider, DateOnly date, CancellationToken cancellationToken = default) =>
        _caches[provider].FindForRequestedDate(provider, date, cancellationToken);

    public IReadOnlyList<RateHistoryEntry> ReadHistory(RateProvider provider, int offset = 0, int count = 100,
        CancellationToken cancellationToken = default) => _caches[provider].ReadHistory(provider, offset, count, cancellationToken);

    public OfficialRateSet? LastRetrieved(RateProvider provider, CancellationToken token = default) =>
        _caches[provider].LastRetrieved(provider, token);

    public void Store(RateDownload download, CancellationToken cancellationToken = default) =>
        _caches[download.Rates.Provider].Store(download, cancellationToken);
}
