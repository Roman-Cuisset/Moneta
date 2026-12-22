namespace Moneta.Core;

public enum RateProvider
{
    Nbrb = 0, Cbr = 1, Ecb = 2, Boc = 3, Nbp = 4, Cnb = 5,
    Fed = 6, Bcb = 7, Nb = 8, Sr = 9, Dn = 10, Bnr = 11,
    Nbu = 12, Tcmb = 13, Boj = 14, Cfets = 15, Nbk = 16, Cba = 17,
    Nbg = 18, Rba = 19, Boi = 20, Nbpb = 21, Cnbm = 22, Cbu = 23,
    Nbt = 24, Bnm = 25, Cbar = 26, Bcra = 27, Nbrm = 28, Nrb = 29,
    Cbbh = 30, Inforeuro = 31
}

public enum RateQuotationKind { Official, Reference, Indicative, Average, ClosingSell, IndicativeBuy, IndicativeSell }
public enum RateFrequency { Daily, BusinessDays, Weekly, Monthly }
public enum RateQuotationDirection { ReferencePerForeign, ForeignPerReference, Mixed }

// The provider publishes either reference units per nominal, or quoted units per reference nominal.
public sealed record OfficialRateQuote(string CurrencyCode, decimal OfficialValue, long Nominal,
    string SourceId = "", string NumericCode = "", string Name = "", [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    bool UnitsPerReference = false);

public sealed record OfficialRateSet(Guid Id, RateProvider Provider, string ReferenceCurrency,
    DateOnly RequestedDate, DateOnly EffectiveDate, DateTimeOffset RetrievedUtc,
    string Endpoint, string PayloadSha256, IReadOnlyList<OfficialRateQuote> Quotes);

public sealed record RateDownload(OfficialRateSet Rates, ReadOnlyMemory<byte> Payload);
public sealed record CurrencyAmount(decimal Amount, string CurrencyCode);
public sealed record RateHistoryEntry(Guid Id, RateProvider Provider, DateOnly RequestedDate,
    DateOnly EffectiveDate, DateTimeOffset RetrievedUtc, string PayloadSha256);

public enum RateFailure { Network, Http, Timeout, InvalidResponse, Unavailable, Cache, UnsupportedVersion }

public sealed class RateException : Exception
{
    public RateFailure Failure { get; }
    public RateException(RateFailure failure, string message, Exception? inner = null) : base(message, inner) => Failure = failure;
}

public interface IOfficialRateSource
{
    RateProvider Provider { get; }
    Task<RateDownload> FetchAsync(DateOnly date, CancellationToken cancellationToken = default);
}

public interface IRateCache
{
    OfficialRateSet? Find(RateProvider provider, DateOnly date, int maximumAgeDays = 31,
        CancellationToken cancellationToken = default);
    void Store(RateDownload download, CancellationToken cancellationToken = default);
    IReadOnlyList<RateHistoryEntry> ReadHistory(RateProvider provider, int offset = 0, int count = 100,
        CancellationToken cancellationToken = default);
}

public interface IHistoricalRateCache
{
    OfficialRateSet? FindForRequestedDate(RateProvider provider, DateOnly date, CancellationToken cancellationToken = default);
    void Store(RateDownload download, CancellationToken cancellationToken = default);
}
