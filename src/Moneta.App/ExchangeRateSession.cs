using System.Collections.Concurrent;
using Moneta.Core;

namespace Moneta.App;

public sealed record RateSessionState(RateProvider Provider, DateOnly Date, OfficialRateSet? Rates,
    bool IsRefreshing, bool FromCache, Func<string> Describe)
{
    public string Message => Describe();
    public bool IsPersistent { get; init; }
    public bool PublicationRejected { get; init; }
}

// Nonfinancial session. No account or amount crosses this boundary.
public sealed class ExchangeRateSession : IDisposable
{
    private readonly IRateCache _cache;
    private readonly Func<RateProvider, IOfficialRateSource?> _sourceLookup;
    private readonly TimeProvider _clock;
    private readonly TimeSpan _deadline;
    private readonly object _gate = new();
    private CancellationTokenSource? _operation;
    private long _generation;
    private bool _disposed;
    private RateSessionState _state;

    public ExchangeRateSession(IRateCache cache, IEnumerable<IOfficialRateSource> sources,
        TimeProvider? clock = null, TimeSpan? deadline = null)
        : this(cache, BuildLookup(sources), clock, deadline) { }

    internal ExchangeRateSession(IRateCache cache, Func<RateProvider, IOfficialRateSource?> sourceLookup,
        TimeProvider? clock = null, TimeSpan? deadline = null)
    {
        _cache = cache;
        _sourceLookup = sourceLookup;
        _clock = clock ?? TimeProvider.System;
        _deadline = deadline ?? TimeSpan.FromSeconds(20);
        if (_deadline <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(deadline));
        _state = new(RateProvider.Nbrb, Today, null, false, true, () => L.Get("ExchangeRateSession.UnloadedRates"));
    }

    private static Func<RateProvider, IOfficialRateSource?> BuildLookup(IEnumerable<IOfficialRateSource> sources)
    {
        var map = sources.ToDictionary(source => source.Provider);
        return provider => map.GetValueOrDefault(provider);
    }

    public DateOnly Today => DateOnly.FromDateTime(_clock.GetLocalNow().DateTime);
    public RateSessionState State { get { lock (_gate) return _state; } }
    public event EventHandler? Changed;
    public Task InitializeAsync(RateProvider provider, bool automatic, CancellationToken cancellationToken = default) =>
        Begin(provider, Today, automatic, false, cancellationToken);
    public Task SelectAsync(RateProvider provider, DateOnly date, CancellationToken cancellationToken = default) =>
        Begin(provider, date, false, false, cancellationToken);
    public Task RefreshAsync(RateProvider provider, DateOnly date, CancellationToken cancellationToken = default) =>
        Begin(provider, date, true, true, cancellationToken);
    public Task RefreshAsync(CancellationToken cancellationToken = default)
    {
        var state = State;
        return Begin(state.Provider, state.Date, true, true, cancellationToken);
    }
    public void Cancel() { lock (_gate) _operation?.Cancel(); }
    public Task<IReadOnlyList<RateHistoryEntry>> HistoryAsync(CancellationToken cancellationToken = default)
    {
        var provider = State.Provider;
        return Task.Run(() => _cache.ReadHistory(provider, cancellationToken: cancellationToken), cancellationToken);
    }

    private Task Begin(RateProvider provider, DateOnly date, bool download, bool force, CancellationToken token)
    {
        _ = RateRules.ReferenceCurrency(provider);
        if (date == default) throw new ArgumentException(L.Get("ExchangeRateSession.ChooseAValidDate"), nameof(date));
        CancellationTokenSource operation;
        long generation;
        OfficialRateSet? previous;
        bool previousPersistent;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _operation?.Cancel();
            operation = CancellationTokenSource.CreateLinkedTokenSource(token);
            _operation = operation;
            generation = ++_generation;
            previous = _state.Provider == provider && _state.Date == date ? _state.Rates : null;
            previousPersistent = previous is not null && _state.IsPersistent;
        }
        Publish(generation, new(provider, date, previous, true, true, () => L.Get("ExchangeRateSession.ReadingTheLocalCache")) { IsPersistent = previousPersistent });
        return RunAsync(generation, operation, provider, date, previous, previousPersistent, download, force);
    }

    private async Task RunAsync(long generation, CancellationTokenSource operation, RateProvider provider,
        DateOnly date, OfficialRateSet? previous, bool previousPersistent, bool download, bool force)
    {
        var token = operation.Token;
        var cached = previous;
        var cachedOnDisk = previousPersistent;
        var downloadedPersistent = false;
        var cacheWarning = string.Empty;
        var storeFailed = false;
        string CacheWarning() => (storeFailed ? L.Get("ExchangeRateSession.RatesReceivedButCacheNotRecorded") : string.Empty)
            + L.Diagnostic(cacheWarning);
        try
        {
            try
            {
                var disk = await Task.Run(() => _cache.Find(provider, date, cancellationToken: token), token);
                if (disk is not null && (cached is null || disk.EffectiveDate > cached.EffectiveDate ||
                    disk.EffectiveDate == cached.EffectiveDate && disk.RetrievedUtc >= cached.RetrievedUtc))
                {
                    cached = disk;
                    cachedOnDisk = true;
                }
                else cachedOnDisk = disk is not null && cached?.PayloadSha256 == disk.PayloadSha256;
            }
            catch (RateException error) { cachedOnDisk = false; cacheWarning = error.Message; }
            token.ThrowIfCancellationRequested();
            var fresh = cached is not null && (date < Today || cached.RequestedDate == date &&
                _clock.GetUtcNow() >= cached.RetrievedUtc && _clock.GetUtcNow() - cached.RetrievedUtc <= TimeSpan.FromHours(6));
            if (!download || !force && fresh)
            {
                Publish(generation, new(provider, date, cached, false, true,
                    () => CacheMessage(cached, CacheWarning(), cachedOnDisk)) { IsPersistent = cachedOnDisk });
                return;
            }
            Publish(generation, new(provider, date, cached, true, true,
                () => L.Get("ExchangeRateSession.HttpsUpdateNoAccountBalanceOrTransactionIs")) { IsPersistent = cachedOnDisk });
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(_deadline);
            RateDownload? response = null;
            try
            {
                var source = _sourceLookup(provider);
                if (source is null)
                    throw new RateException(RateFailure.Unavailable, L.GetCanonical("ExchangeRateSession.SupplierNotAvailable"));
                var info = RateProviders.Get(provider);
                var candidates = BuildProbeDates(info, date);
                for (var index = 0; index < candidates.Count; index++)
                {
                    try { response = await source.FetchAsync(candidates[index], deadline.Token); break; }
                    catch (RateException error) when (error.Failure == RateFailure.Unavailable && index < candidates.Count - 1) { }
                }
                if (response is null) throw new RateException(RateFailure.Unavailable, L.GetCanonical("ExchangeRateSession.NoPublicationInTheEightDatesInterviewed"));
                if (response.Rates.Provider != provider)
                    throw new RateException(RateFailure.InvalidResponse, L.GetCanonical("ExchangeRateSession.TheProviderOfTheAnswerDoesNotCorrespond"));
                RateRules.Validate(response.Rates);
                try
                {
                    await Task.Run(() => _cache.Store(response, deadline.Token), deadline.Token);
                    downloadedPersistent = true;
                }
                catch (RateException error) { cacheWarning = error.Message; storeFailed = true; }
                deadline.Token.ThrowIfCancellationRequested();
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                throw new RateException(RateFailure.Timeout, L.GetCanonical("ExchangeRateSession.OverallDiscountTimeExceeded"));
            }
            var rates = response.Rates;
            if (rates.EffectiveDate > date || date.DayNumber - rates.EffectiveDate.DayNumber > RateRules.MaximumAgeDays)
            {
                Publish(generation, new(provider, date, cached, false, true,
                    () => L.Format("ExchangeRateSession.PublicationReceivedFor0MmDdYyyyNot", rates.EffectiveDate, date)
                        + CacheMessage(cached, CacheWarning(), cachedOnDisk))
                    { IsPersistent = cachedOnDisk, PublicationRejected = true });
                return;
            }
            if (cached is not null && rates.EffectiveDate < cached.EffectiveDate)
            {
                Publish(generation, new(provider, date, cached, false, true,
                    () => L.Format("RateDisplay.KeptNewerCache", rates.EffectiveDate, cached.EffectiveDate)
                        + CacheMessage(cached, CacheWarning(), cachedOnDisk)) { IsPersistent = cachedOnDisk });
                return;
            }
            Publish(generation, new(provider, date, rates, false, false,
                () => L.Get("ExchangeRateSession.OfficialResponseReceivedAndValidated") + CacheWarning()) { IsPersistent = downloadedPersistent });
        }
        catch (OperationCanceledException)
        {
            Publish(generation, new(provider, date, cached, false, true,
                () => L.Get("ExchangeRateSession.UpdateCancelled") + CacheMessage(cached, CacheWarning(), cachedOnDisk)) { IsPersistent = cachedOnDisk });
        }
        catch (RateException error)
        {
            var key = error.Failure switch
            {
                RateFailure.Network or RateFailure.Timeout => "ExchangeRateSession.OfflineOrInaccessibleSupplier",
                RateFailure.Http => "RateDisplay.HttpError",
                RateFailure.InvalidResponse => "RateDisplay.InvalidResponse",
                _ => "ExchangeRateSession.RefreshFailed"
            };
            var message = error.Message;
            Publish(generation, new(provider, date, cached, false, true,
                () => L.Get(key) + L.Diagnostic(message) + " " + CacheMessage(cached, CacheWarning(), cachedOnDisk))
                { IsPersistent = cachedOnDisk, PublicationRejected = error.Failure == RateFailure.InvalidResponse });
        }
        finally
        {
            lock (_gate) if (ReferenceEquals(_operation, operation)) _operation = null;
            operation.Dispose();
        }
    }

    private static List<DateOnly> BuildProbeDates(RateProviderInfo info, DateOnly date)
    {
        var dates = new List<DateOnly> { date };
        if (info.Frequency == RateFrequency.Monthly)
        {
            var previousMonthEnd = new DateOnly(date.Year, date.Month, 1).AddDays(-1);
            if (previousMonthEnd >= info.Earliest) dates.Add(previousMonthEnd);
            return dates;
        }
        var maxLookback = Math.Max(0, info.LookbackDays);
        for (var days = 1; days <= maxLookback && date.DayNumber > days; days++)
            dates.Add(date.AddDays(-days));
        return dates;
    }

    private static string CacheMessage(OfficialRateSet? rates, string warning, bool persistent) =>
        (rates is null ? L.Get("ExchangeRateSession.RatesNotAvailableNoCacheApplicableInThe")
            : persistent ? L.Get("ExchangeRateSession.DiskCacheUsedConnectionNotVerifiedTheActual")
            : L.Get("ExchangeRateSession.RatesPreviouslyValidatedInMemoryOnlyPersistenceNot")) +
        (warning.Length == 0 ? string.Empty : " " + warning);

    private void Publish(long generation, RateSessionState state)
    {
        lock (_gate)
        {
            if (_disposed || generation != _generation) return;
            _state = state;
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _generation++;
            _operation?.Cancel();
        }
    }
}

public sealed class CurrentRates : IDisposable
{
    public const int MaxConcurrentRefreshes = 4;
    private readonly ConcurrentDictionary<RateProvider, ExchangeRateSession> _sessions = new();
    private readonly Func<RateProvider, ExchangeRateSession>? _factory;
    private readonly TimeProvider _clock;
    private readonly SemaphoreSlim _refresh = new(1, 1);
    private int _disposed;

    public CurrentRates(ExchangeRateSession nbrb, ExchangeRateSession cbr) : this(
        new Dictionary<RateProvider, ExchangeRateSession> { [RateProvider.Nbrb] = nbrb, [RateProvider.Cbr] = cbr }) { }

    public CurrentRates(IReadOnlyDictionary<RateProvider, ExchangeRateSession> sessions)
    {
        _clock = TimeProvider.System;
        foreach (var (provider, session) in sessions)
        {
            _sessions[provider] = session;
            session.Changed += OnChanged;
        }
    }

    private CurrentRates(Func<RateProvider, ExchangeRateSession> factory, TimeProvider? clock)
    {
        _factory = factory;
        _clock = clock ?? TimeProvider.System;
    }

    internal static CurrentRates CreateLazy(Func<RateProvider, ExchangeRateSession> factory, TimeProvider? clock = null) =>
        new(factory, clock);

    public DateOnly Today => _sessions.TryGetValue(RateProvider.Nbrb, out var nbrb)
        ? nbrb.Today
        : DateOnly.FromDateTime(_clock.GetLocalNow().DateTime);

    public IReadOnlyCollection<RateProvider> LoadedProviders => _sessions.Keys.ToArray();

    private ExchangeRateSession SessionFor(RateProvider bank)
    {
        if (_sessions.TryGetValue(bank, out var existing)) return existing;
        if (_factory is null) throw new KeyNotFoundException($"No rate session registered for {bank}.");
        return _sessions.GetOrAdd(bank, provider =>
        {
            var created = _factory(provider);
            created.Changed += OnChanged;
            return created;
        });
    }

    public RateSessionState StateFor(RateProvider bank)
    {
        if (!_sessions.TryGetValue(bank, out var session))
        {
            if (_factory is null) throw new KeyNotFoundException($"No rate session registered for {bank}.");
            return new(bank, Today, null, false, true, () => L.Get("ExchangeRateSession.UnloadedRates"));
        }
        var state = session.State;
        return state.Provider == bank ? state : state with { Provider = bank, Rates = null };
    }

    public bool IsRefreshing => Volatile.Read(ref _disposed) == 0 && _refresh.CurrentCount == 0;
    public event EventHandler? Changed;
    private void OnChanged(object? sender, EventArgs args) => NotifyPreferenceChanged();
    public void NotifyPreferenceChanged() => Changed?.Invoke(this, EventArgs.Empty);

    public async Task LoadAsync(bool automatic, bool force = false, IEnumerable<RateProvider>? providers = null,
        CancellationToken token = default)
    {
        if (Volatile.Read(ref _disposed) != 0) return;
        var selected = (providers ?? (_factory is null ? _sessions.Keys : [RateProvider.Nbrb, RateProvider.Cbr]))
            .Distinct().ToArray();
        if (selected.Length == 0) return;
        // An explicitly requested set can arrive while a different set is loading.
        bool entered;
        try
        {
            if (providers is null) entered = await _refresh.WaitAsync(0, token);
            else { await _refresh.WaitAsync(token); entered = true; }
        }
        catch (ObjectDisposedException) { return; }
        if (!entered) return;
        try
        {
            if (token.IsCancellationRequested || Volatile.Read(ref _disposed) != 0) return;
            using var throttle = new SemaphoreSlim(MaxConcurrentRefreshes, MaxConcurrentRefreshes);
            async Task Read(RateProvider bank)
            {
                await throttle.WaitAsync(token);
                try
                {
                    var session = SessionFor(bank);
                    if (force) await session.RefreshAsync(bank, Today, token);
                    else await session.InitializeAsync(bank, automatic, token);
                }
                finally { throttle.Release(); }
            }
            await Task.WhenAll(selected.Select(Read));
        }
        finally
        {
            try { _refresh.Release(); } catch (ObjectDisposedException) { }
            NotifyPreferenceChanged();
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        foreach (var session in _sessions.Values)
        {
            session.Changed -= OnChanged;
            session.Dispose();
        }
        _refresh.Dispose();
    }
}
