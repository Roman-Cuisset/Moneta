using System.Collections.Concurrent;
using Moneta.Core;

namespace Moneta.Infrastructure.ExchangeRates;

public sealed class ProviderRateCache : IRateCache, IHistoricalRateCache
{
    private readonly string _directory;
    private readonly SqliteRateCache _legacy;
    private readonly ConcurrentDictionary<RateProvider, SqliteRateCache> _dedicated = new();

    public ProviderRateCache(string? directory = null)
    {
        _directory = directory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Moneta");
        _legacy = new SqliteRateCache(Path.Combine(_directory, "exchange-rates.sqlite"));
    }

    private SqliteRateCache CacheFor(RateProvider provider) =>
        provider is RateProvider.Nbrb or RateProvider.Cbr
            ? _legacy
            : _dedicated.GetOrAdd(provider, static (bank, dir) =>
                new SqliteRateCache(Path.Combine(dir, $"exchange-rates-{RateProviders.Get(bank).Id.ToLowerInvariant()}.sqlite"), bank),
                _directory);

    public OfficialRateSet? Find(RateProvider provider, DateOnly date, int maximumAgeDays = 31,
        CancellationToken cancellationToken = default) => CacheFor(provider).Find(provider, date, maximumAgeDays, cancellationToken);

    public OfficialRateSet? FindForRequestedDate(RateProvider provider, DateOnly date, CancellationToken cancellationToken = default) =>
        CacheFor(provider).FindForRequestedDate(provider, date, cancellationToken);

    public IReadOnlyList<RateHistoryEntry> ReadHistory(RateProvider provider, int offset = 0, int count = 100,
        CancellationToken cancellationToken = default) => CacheFor(provider).ReadHistory(provider, offset, count, cancellationToken);

    public OfficialRateSet? LastRetrieved(RateProvider provider, CancellationToken token = default) =>
        CacheFor(provider).LastRetrieved(provider, token);

    public void Store(RateDownload download, CancellationToken cancellationToken = default) =>
        CacheFor(download.Rates.Provider).Store(download, cancellationToken);
}
