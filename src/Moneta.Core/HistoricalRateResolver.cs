namespace Moneta.Core;

public sealed record HistoricalRateResolution(OfficialRateSet Rates, bool FromCache, string? CacheNotice = null);

public sealed class HistoricalRateResolver(IHistoricalRateCache cache, IEnumerable<IOfficialRateSource> sources)
{
    private readonly IReadOnlyDictionary<RateProvider, IOfficialRateSource> _sources = sources.ToDictionary(source => source.Provider);

    public Task<HistoricalRateResolution> ResolveAsync(RateProvider provider, DateOnly date, HistoricalRateAccess access,
        CancellationToken cancellationToken = default) =>
        ResolveAsync(provider, date, access, TimeZoneInfo.Local, cancellationToken);

    internal async Task<HistoricalRateResolution> ResolveAsync(RateProvider provider, DateOnly date, HistoricalRateAccess access,
        TimeZoneInfo localTimeZone, CancellationToken cancellationToken)
    {
        _ = RateRules.ReferenceCurrency(provider);
        if (date == default || !Enum.IsDefined(access)) throw new ArgumentException(L.GetCanonical("HistoricalRateResolver.ApplicationForInvalidRates"));
        cancellationToken.ThrowIfCancellationRequested();
        string? notice = null;
        if (access != HistoricalRateAccess.Refresh)
        {
            try
            {
                var stored = await Task.Run(() => cache.FindForRequestedDate(provider, date, cancellationToken), cancellationToken)
                    .ConfigureAwait(false);
                if (stored is not null)
                {
                    Check(stored, provider, date, localTimeZone);
                    return new(stored, true);
                }
            }
            catch (RateException error) when (access == HistoricalRateAccess.FetchMissing) { notice = error.Message; }
            if (access == HistoricalRateAccess.CacheOnly)
                throw new RateException(RateFailure.Unavailable, L.GetCanonical("HistoricalRateResolver.NoVerifiedCachedResponseForThisSourceAnd"));
        }

        if (!_sources.TryGetValue(provider, out var source))
            throw new RateException(RateFailure.Unavailable, L.GetCanonical("HistoricalRateResolver.ThisOfficialSourceIsNotAvailable"));
        var download = await source.FetchAsync(date, cancellationToken).ConfigureAwait(false);
        Check(download.Rates, provider, date, localTimeZone);
        try { await Task.Run(() => cache.Store(download, cancellationToken), cancellationToken).ConfigureAwait(false); }
        catch (RateException error) { notice = L.Get("HistoricalRateResolver.RateReceivedCacheNotSaved") + " " + error.Message; }
        return new(download.Rates, false, notice);
    }

    private static void Check(OfficialRateSet rates, RateProvider provider, DateOnly date, TimeZoneInfo localTimeZone)
    {
        RateRules.Validate(rates);
        if (rates.Provider != provider) throw new RateException(RateFailure.InvalidResponse, L.GetCanonical("HistoricalRateResolver.TheSourceIsDifferentFromTheSourceRequested"));
        HistoricalValuation.ValidateDate(provider, date, rates.RequestedDate, rates.EffectiveDate, rates.RetrievedUtc, localTimeZone);
    }
}

public sealed class HistoricalValuation(HistoricalRateResolver resolver, TimeProvider? clock = null, bool byPair = true,
    Func<IReadOnlyDictionary<string, RatePairPreference>>? currentPreferences = null)
{
    internal bool ByPair => byPair;
    internal IReadOnlyDictionary<string, RatePairPreference>? CurrentPreferences => currentPreferences?.Invoke();
    public const int MaximumBatchSize = 50_000;
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    public async Task<HistoricalResult> ValueAsync(HistoricalInput input, Currency target, RateProvider provider,
        HistoricalRateAccess access = HistoricalRateAccess.FetchMissing, CancellationToken cancellationToken = default)
    {
        var result = await ValueBatchAsync([input], target, provider, access, cancellationToken).ConfigureAwait(false);
        return result[0];
    }

    public async Task<IReadOnlyList<HistoricalResult>> ValueBatchAsync(IReadOnlyList<HistoricalInput> inputs, Currency target,
        RateProvider provider, HistoricalRateAccess access = HistoricalRateAccess.FetchMissing,
        CancellationToken cancellationToken = default) => await ValueBatchAsync(inputs, target, provider, access,
            MaximumBatchSize, cancellationToken).ConfigureAwait(false);

    internal async Task<IReadOnlyList<HistoricalResult>> ValueBatchAsync(IReadOnlyList<HistoricalInput> inputs, Currency target,
        RateProvider provider, HistoricalRateAccess access, int limit, CancellationToken cancellationToken,
        IReadOnlyDictionary<string, RatePairPreference>? preferences = null)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        _ = RateRules.ReferenceCurrency(provider);
        if (!Enum.IsDefined(access) || inputs.Count > limit)
            throw new ArgumentException(L.FormatCanonical("HistoricalRateResolver.LimitEachLotTo0N0EnhancementsAnd", (limit)));
        var today = DateOnly.FromDateTime(_clock.GetLocalNow().DateTime);
        var result = new HistoricalResult[inputs.Count];
        preferences ??= CurrentPreferences;
        var dates = new Dictionary<(DateOnly Date, RatePairPreference Route), List<(int Index, HistoricalInput Input)>>();
        for (var index = 0; index < inputs.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var input = inputs[index];
            Validate(input, target);
            if (input.Use == HistoricalUse.Forecast || input.Date > today)
                result[index] = new(input, null, HistoricalFailure.Future, L.GetCanonical("HistoricalRateResolver.FutureDateRequiresForecast"));
            else if (input.SourceCode == target.Code) result[index] = Calculate(input, target, null);
            else if (CurrencyHistory.GetIntroductionDate(input.SourceCode) is { } srcIntro && input.Date < srcIntro)
                result[index] = new(input, null, HistoricalFailure.MissingRate,
                    L.FormatCanonical("HistoricalRateResolver.CurrencyNotYetIntroduced", input.SourceCode,
                        srcIntro.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)));
            else if (CurrencyHistory.GetIntroductionDate(target.Code) is { } dstIntro && input.Date < dstIntro)
                result[index] = new(input, null, HistoricalFailure.MissingRate,
                    L.FormatCanonical("HistoricalRateResolver.CurrencyNotYetIntroduced", target.Code,
                        dstIntro.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)));
            else
            {
                var route = !byPair ? new(provider) : preferences is null
                    ? new(OfficialRatePolicy.ResolveLegacy(input.SourceCode, target.Code, provider))
                    : OfficialRatePolicy.Route(input.SourceCode, target.Code, provider, preferences);
                if (preferences is not null && byPair && !RateProviders.Get(route.Primary).Covers(input.SourceCode, target.Code))
                {
                    result[index] = new(input, null, HistoricalFailure.MissingRate, L.Get("RateSources.NoCompatibleProvider"));
                    continue;
                }
                var key = (input.Date, route);
                if (!dates.TryGetValue(key, out var group)) dates.Add(key, group = []);
                group.Add((index, input));
            }
        }
        var publications = new Dictionary<(RateProvider Bank, DateOnly Date), (HistoricalRateResolution? Resolution, RateException? Error)>();
        async Task<(HistoricalRateResolution? Resolution, RateException? Error)> Load(RateProvider bank, DateOnly date)
        {
            if (publications.TryGetValue((bank, date), out var previous)) return previous;
            (HistoricalRateResolution?, RateException?) value;
            try { value = (await resolver.ResolveAsync(bank, date, access, _clock.LocalTimeZone, cancellationToken).ConfigureAwait(false), null); }
            catch (RateException error) { value = (null, error); }
            publications.Add((bank, date), value);
            return value;
        }

        foreach (var ((date, route), rows) in dates)
        {
            var primary = await Load(route.Primary, date).ConfigureAwait(false);
            var pending = ValueWith(primary.Resolution, rows);
            if (pending.Count != 0 && route.Fallback is { } fallback)
            {
                var secondary = await Load(fallback, date).ConfigureAwait(false);
                pending = ValueWith(secondary.Resolution, pending, route.Primary);
            }
            foreach (var (index, input) in pending)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var failure = primary.Error?.Failure switch
                {
                    null or RateFailure.Unavailable => HistoricalFailure.MissingRate,
                    RateFailure.InvalidResponse => HistoricalFailure.InvalidRate,
                    RateFailure.Cache or RateFailure.UnsupportedVersion => HistoricalFailure.Cache,
                    _ => HistoricalFailure.Provider
                };
                result[index] = new(input, null, failure, primary.Error?.Message ??
                    L.Get("RateSources.NoPublicationForPair"));
            }
        }

        List<(int Index, HistoricalInput Input)> ValueWith(HistoricalRateResolution? resolution,
            List<(int Index, HistoricalInput Input)> rows, RateProvider? fallbackFor = null)
        {
            if (resolution is null) return rows;
            var rates = resolution.Rates;
            var quotes = rates.Quotes.ToDictionary(quote => quote.CurrencyCode, StringComparer.Ordinal);
            var paths = new Dictionary<string, HistoricalQuotation?>(StringComparer.Ordinal);
            var missing = new List<(int, HistoricalInput)>();
            var notice = fallbackFor is { } primary
                ? L.Format("RateSources.FallbackUsed", RateRules.ProviderName(primary), RateRules.ProviderName(rates.Provider)) +
                    (resolution.CacheNotice is null ? "" : " " + resolution.CacheNotice)
                : resolution.CacheNotice;
            foreach (var (index, input) in rows)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!paths.TryGetValue(input.SourceCode, out var path))
                {
                    var from = quotes.GetValueOrDefault(input.SourceCode);
                    var to = quotes.GetValueOrDefault(target.Code);
                    if ((from is not null || input.SourceCode == rates.ReferenceCurrency) && (to is not null || target.Code == rates.ReferenceCurrency))
                        path = new(rates.Id, rates.Provider, rates.ReferenceCurrency, rates.RequestedDate, rates.EffectiveDate,
                            rates.RetrievedUtc, rates.Endpoint, rates.PayloadSha256, resolution.FromCache, from, to) { FallbackFor = fallbackFor };
                    paths.Add(input.SourceCode, path);
                }
                if (path is null) missing.Add((index, input));
                else result[index] = Calculate(input, target, path, notice);
            }
            return missing;
        }
        return Array.AsReadOnly(result);
    }

    private static HistoricalResult Calculate(HistoricalInput input, Currency target, HistoricalQuotation? quotation, string? notice = null)
    {
        try
        {
            var amount = RateConverter.ConvertQuoted(input.NativeAmount, target, quotation?.Source, quotation?.Target);
            return new(input, new(HistoricalProof.CurrentRules, input, target.Code, target.DecimalPlaces,
                Method(quotation), MidpointRounding.ToEven, quotation, amount), Detail: notice);
        }
        catch (OverflowException error) { return new(input, null, HistoricalFailure.Overflow, error.Message); }
    }

    internal static HistoricalMethod Method(HistoricalQuotation? quote) => quote switch
    {
        null => HistoricalMethod.Identity,
        { Target: null, Source.UnitsPerReference: true } => HistoricalMethod.Inverse,
        { Source: null, Target.UnitsPerReference: true } => HistoricalMethod.Direct,
        { Target: null } => HistoricalMethod.Direct,
        { Source: null } => HistoricalMethod.Inverse,
        _ => HistoricalMethod.Cross
    };

    internal static void Validate(HistoricalInput input, Currency target)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(target);
        if (!Enum.IsDefined(input.Use) || input.Date == default || !RateRules.IsCurrencyCode(input.SourceCode) ||
            !RateRules.IsCurrencyCode(target.Code) || target.DecimalPlaces is < 0 or > 28)
            throw new ArgumentException(L.GetCanonical("HistoricalRateResolver.InvalidDateCurrencyOrUseOfValuation"));
        if (input.Use == HistoricalUse.Flow && (input.SubjectId is null || input.SubjectId == Guid.Empty ||
            input.Revision is null or <= 0 || input.FlowKind is not { } kind || !Enum.IsDefined(kind) ||
            (kind is HistoricalFlowKind.TransferDebit or HistoricalFlowKind.TransferCredit or HistoricalFlowKind.Fee) != input.TransferId.HasValue ||
            input.TransferId == Guid.Empty || (kind is HistoricalFlowKind.Income or HistoricalFlowKind.TransferCredit ? input.NativeAmount < 0 : input.NativeAmount > 0)))
            throw new ArgumentException(L.GetCanonical("HistoricalRateResolver.IdentityNatureOrSignOfInvalidFlow"));
        if (input.Use == HistoricalUse.BalanceAtDate && (input.SubjectId is null || input.SubjectId == Guid.Empty ||
            input.BalanceOperationCount is null or < 0 || input.BalanceSha256 is not { Length: 64 } hash || !hash.All(Uri.IsHexDigit)))
            throw new ArgumentException(L.GetCanonical("HistoricalRateResolver.TheOrderMustIdentifyTheAccountAndThe"));
    }

    internal static void ValidateDate(RateProvider provider, DateOnly date, DateOnly requested, DateOnly effective, DateTimeOffset retrieved,
        TimeZoneInfo? localTimeZone = null)
    {
        // Providers with AllowsPriorEffectiveDate supply the official quotation in force on requestedDate (e.g. CBR, CNB, CBA, CBAR, monthly tables).
        // Exact-date providers attest the requested date itself.
        // Convert technical UTC retrieval timestamp into the active local timezone before comparing with the local financial date.
        var allowsPrior = RateProviders.Get(provider).AllowsPriorEffectiveDate;
        var retrievedLocalDay = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(retrieved, localTimeZone ?? TimeZoneInfo.Local).DateTime);
        if (date != requested || effective > date || (!allowsPrior && effective != date) ||
            (effective < date && retrievedLocalDay < date))
            throw new RateException(RateFailure.InvalidResponse, L.GetCanonical("HistoricalRateResolver.TheAnswerDoesNotAttestToARate"));
    }
}
