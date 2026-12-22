using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moneta.App;
using Moneta.Core;
using Moneta.Infrastructure.ExchangeRates;

namespace Moneta.Tests;

[TestClass]
public sealed class Mission38RateProviderTests
{
    private sealed record FixtureSpec(
        RateProvider Provider,
        string FileName,
        string RequestedIso,
        string ExpectedEffectiveIso,
        string ExpectedReference,
        int MinimumQuotes,
        string SampleCode,
        bool SampleUnitsPerReference = false);

    private static readonly FixtureSpec[] NewProviderFixtures =
    [
        new(RateProvider.Fed, "FED.xml", "2026-12-11", "2026-12-11", "USD", 20, "EUR", false),
        new(RateProvider.Bcb, "BCB.csv", "2026-12-18", "2026-12-18", "BRL", 140, "USD", false),
        new(RateProvider.Nb, "NB.csv", "2026-12-18", "2026-12-18", "NOK", 30, "EUR", false),
        new(RateProvider.Sr, "SR.json", "2026-12-18", "2026-12-18", "SEK", 25, "EUR", false),
        new(RateProvider.Dn, "DN.csv", "2026-12-18", "2026-12-18", "DKK", 25, "EUR", false),
        new(RateProvider.Bnr, "BNR.xml", "2026-12-18", "2026-12-18", "RON", 30, "EUR", false),
        new(RateProvider.Nbu, "NBU.json", "2026-12-18", "2026-12-18", "UAH", 35, "USD", false),
        new(RateProvider.Tcmb, "TCMB.xml", "2026-12-18", "2026-12-18", "TRY", 18, "USD", false),
        new(RateProvider.Boj, "BOJ.csv", "2026-12-17", "2026-12-17", "JPY", 1, "USD", false),
        new(RateProvider.Cfets, "CFETS.json", "2026-12-18", "2026-12-18", "CNY", 20, "USD", false),
        new(RateProvider.Nbk, "NBK.xml", "2026-12-18", "2026-12-18", "KZT", 40, "USD", false),
        new(RateProvider.Cba, "CBA.xml", "2026-12-18", "2026-12-18", "AMD", 20, "USD", false),
        new(RateProvider.Nbg, "NBG.json", "2026-12-18", "2026-12-18", "GEL", 35, "USD", false),
        new(RateProvider.Rba, "RBA.csv", "2026-12-18", "2026-12-18", "AUD", 15, "USD", true),
        new(RateProvider.Boi, "BOI.csv", "2026-12-18", "2026-12-18", "ILS", 12, "USD", false),
        new(RateProvider.Nbpb, "NBPB.json", "2026-12-16", "2026-12-16", "PLN", 100, "ZWG", false),
        new(RateProvider.Cnbm, "CNBM.txt", "2026-11-30", "2026-11-30", "CZK", 110, "KPW", false),
        new(RateProvider.Cbu, "CBU.json", "2026-12-18", "2026-12-18", "UZS", 65, "USD", false),
        new(RateProvider.Nbt, "NBT.xml", "2026-12-18", "2026-12-18", "TJS", 55, "USD", false),
        new(RateProvider.Bnm, "BNM.xml", "2026-12-18", "2026-12-18", "MDL", 35, "EUR", false),
        new(RateProvider.Cbar, "CBAR.xml", "2026-12-18", "2026-12-18", "AZN", 30, "USD", false),
        new(RateProvider.Bcra, "BCRA.json", "2026-12-18", "2026-12-18", "ARS", 25, "USD", false),
        new(RateProvider.Nbrm, "NBRM.json", "2026-12-18", "2026-12-18", "MKD", 25, "EUR", false),
        new(RateProvider.Nrb, "NRB.json", "2026-12-18", "2026-12-18", "NPR", 18, "USD", false),
        new(RateProvider.Cbbh, "CBBH.json", "2026-12-18", "2026-12-18", "BAM", 14, "EUR", false),
        new(RateProvider.Inforeuro, "INFOREURO.json", "2026-12-18", "2026-12-01", "EUR", 140, "USD", true),
    ];

    private static byte[] LoadFixture(string fileName)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "OfficialRates", fileName);
        Assert.IsTrue(File.Exists(path), $"Fixture missing: {path}");
        return File.ReadAllBytes(path);
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        public int Calls { get; private set; }
        public HttpRequestMessage? LastRequest { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Calls++;
            LastRequest = request;
            return Task.FromResult(responder(request));
        }
    }

    [TestMethod]
    public async Task All26NewProvidersParseOfficialFixturesAndValidateAndConvert()
    {
        Assert.AreEqual(26, NewProviderFixtures.Length);
        Assert.AreEqual(32, RateProviders.All.Count);

        var retrieved = new DateTimeOffset(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);
        foreach (var spec in NewProviderFixtures)
        {
            var info = RateProviders.Get(spec.Provider);
            Assert.IsFalse(string.IsNullOrWhiteSpace(info.Id), $"Missing Id for {spec.Provider}");
            Assert.IsFalse(string.IsNullOrWhiteSpace(info.CountryCode), $"Missing CountryCode for {spec.Provider}");
            Assert.IsTrue(info.OfficialUrl.StartsWith("https://", StringComparison.Ordinal), $"Non-HTTPS OfficialUrl for {spec.Provider}");
            Assert.IsFalse(string.IsNullOrWhiteSpace(info.Institution));
            Assert.IsFalse(string.IsNullOrWhiteSpace(info.PublicationAndQuotation));
            Assert.IsFalse(string.IsNullOrWhiteSpace(info.CountryName));
            Assert.IsFalse(string.IsNullOrWhiteSpace(info.QuotationKindLabel));
            Assert.IsFalse(string.IsNullOrWhiteSpace(info.FrequencyLabel));

            var payload = LoadFixture(spec.FileName);
            var requested = DateOnly.ParseExact(spec.RequestedIso, "yyyy-MM-dd", CultureInfo.InvariantCulture);
            var expectedEffective = DateOnly.ParseExact(spec.ExpectedEffectiveIso, "yyyy-MM-dd", CultureInfo.InvariantCulture);

            var handler = new StubHandler(req =>
            {
                Assert.AreEqual(info.Endpoint(requested), req.RequestUri!.AbsoluteUri, $"Endpoint mismatch for {spec.Provider}");
                Assert.AreEqual(info.PostBody is null ? HttpMethod.Get : HttpMethod.Post, req.Method);
                if (info.SoapAction is not null)
                    Assert.IsTrue(req.Headers.Contains("SOAPAction"), $"Missing SOAPAction for {spec.Provider}");
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(payload) };
            });

            using var client = new OfficialRateClient(spec.Provider, handler);
            var download = await client.FetchAsync(requested);
            var rates = download.Rates;

            RateRules.Validate(rates);
            Assert.AreEqual(spec.Provider, rates.Provider);
            Assert.AreEqual(spec.ExpectedReference, rates.ReferenceCurrency, $"Reference mismatch for {spec.Provider}");
            Assert.AreEqual(requested, rates.RequestedDate);
            Assert.AreEqual(expectedEffective, rates.EffectiveDate, $"Effective date mismatch for {spec.Provider}");
            Assert.IsTrue(rates.Quotes.Count >= spec.MinimumQuotes,
                $"{spec.Provider}: expected >= {spec.MinimumQuotes} quotes, got {rates.Quotes.Count}");

            // Non-monetary codes must never leak into official quotes
            Assert.IsFalse(rates.Quotes.Any(q => q.CurrencyCode is "XAU" or "XAG" or "XPT" or "XPD" or "XTS" or "XXX" or "VED"),
                $"{spec.Provider} leaked a non-monetary code.");

            var sampleQuote = rates.Quotes.FirstOrDefault(q => q.CurrencyCode == spec.SampleCode);
            Assert.IsNotNull(sampleQuote, $"{spec.Provider} missing sample currency {spec.SampleCode}");
            Assert.AreEqual(spec.SampleUnitsPerReference, sampleQuote.UnitsPerReference, $"{spec.Provider} direction mismatch for {spec.SampleCode}");
            Assert.IsTrue(sampleQuote.OfficialValue > 0m);
            Assert.IsTrue(sampleQuote.Nominal >= 1);

            // Direct & inverse conversion check
            var refCur = CurrencyCatalog.All.Single(c => c.Code == spec.ExpectedReference).ToCurrency();
            var sampleCur = CurrencyCatalog.All.Single(c => c.Code == spec.SampleCode).ToCurrency();
            var direct = RateConverter.ConvertAmount(100m, sampleCur.Code, refCur, rates);
            var inverse = RateConverter.ConvertAmount(100m, refCur.Code, sampleCur, rates);
            Assert.IsTrue(direct > 0m, $"{spec.Provider} direct conversion non-positive");
            Assert.IsTrue(inverse > 0m, $"{spec.Provider} inverse conversion non-positive");

            // Cross conversion check when EUR & USD are both present and distinct from reference
            if (rates.Quotes.Any(q => q.CurrencyCode == "EUR") && rates.Quotes.Any(q => q.CurrencyCode == "USD") &&
                spec.ExpectedReference is not ("EUR" or "USD"))
            {
                var usdCur = CurrencyCatalog.All.Single(c => c.Code == "USD").ToCurrency();
                var eurToUsd = RateConverter.ConvertAmount(100m, "EUR", usdCur, rates);
                // Sanity band for 100 EUR -> USD across real December 2026 official rates
                Assert.IsTrue(eurToUsd is >= 90m and <= 135m,
                    $"{spec.Provider} cross EUR->USD out of sanity band: 100 EUR = {eurToUsd} USD");
            }
        }
    }

    [TestMethod]
    public void MixedDirectionProvidersHandleBothDirectAndInverseQuotesAccurately()
    {
        var retrieved = new DateTimeOffset(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);

        // FED H.10: EUR is USD per 1 EUR (UnitsPerReference=false), JPY is JPY per 1 USD (UnitsPerReference=true)
        var fedPayload = LoadFixture("FED.xml");
        var fedDate = new DateOnly(2026, 12, 11);
        var fedSet = OfficialRateParsers.Parse(RateProvider.Fed, fedDate, retrieved, RateProviders.Get(RateProvider.Fed).Endpoint(fedDate), fedPayload).Rates;
        var fedEur = fedSet.Quotes.Single(q => q.CurrencyCode == "EUR");
        var fedJpy = fedSet.Quotes.Single(q => q.CurrencyCode == "JPY");
        var fedZar = fedSet.Quotes.Single(q => q.CurrencyCode == "ZAR");
        Assert.IsFalse(fedEur.UnitsPerReference);
        Assert.IsTrue(fedJpy.UnitsPerReference);
        Assert.IsTrue(fedZar.UnitsPerReference);
        var usd = CurrencyCatalog.All.Single(c => c.Code == "USD").ToCurrency();
        var jpy = CurrencyCatalog.All.Single(c => c.Code == "JPY").ToCurrency();
        Assert.IsTrue(RateConverter.ConvertAmount(100m, "EUR", usd, fedSet) is >= 95m and <= 130m);
        Assert.IsTrue(RateConverter.ConvertAmount(100m, "USD", jpy, fedSet) is >= 10000m and <= 20000m);

        // CFETS: USD/CNY (UnitsPerReference=false), 100JPY/CNY (Nominal=100, false), CNY/PLN (UnitsPerReference=true)
        var cfetsPayload = LoadFixture("CFETS.json");
        var cfetsDate = new DateOnly(2026, 12, 18);
        var cfetsSet = OfficialRateParsers.Parse(RateProvider.Cfets, cfetsDate, retrieved, RateProviders.Get(RateProvider.Cfets).Endpoint(cfetsDate), cfetsPayload).Rates;
        var cfetsUsd = cfetsSet.Quotes.Single(q => q.CurrencyCode == "USD");
        var cfetsJpy = cfetsSet.Quotes.Single(q => q.CurrencyCode == "JPY");
        var cfetsPln = cfetsSet.Quotes.Single(q => q.CurrencyCode == "PLN");
        Assert.IsFalse(cfetsUsd.UnitsPerReference);
        Assert.AreEqual(100L, cfetsJpy.Nominal);
        Assert.IsFalse(cfetsJpy.UnitsPerReference);
        Assert.IsTrue(cfetsPln.UnitsPerReference);
        var cny = CurrencyCatalog.All.Single(c => c.Code == "CNY").ToCurrency();
        Assert.IsTrue(RateConverter.ConvertAmount(100m, "USD", cny, cfetsSet) is >= 600m and <= 850m);
        Assert.IsTrue(RateConverter.ConvertAmount(1000m, "JPY", cny, cfetsSet) is >= 30m and <= 70m);
    }

    [TestMethod]
    public void BoiFiltersOutNonFxStatisticalSeries()
    {
        var payload = LoadFixture("BOI.csv");
        var date = new DateOnly(2026, 12, 18);
        var set = OfficialRateParsers.Parse(RateProvider.Boi, date,
            new DateTimeOffset(2026, 12, 21, 12, 0, 0, TimeSpan.Zero),
            RateProviders.Get(RateProvider.Boi).Endpoint(date), payload).Rates;
        var usd = set.Quotes.Single(q => q.CurrencyCode == "USD");
        var eur = set.Quotes.Single(q => q.CurrencyCode == "EUR");
        Assert.IsTrue(usd.OfficialValue is >= 2m and <= 6m, $"Unexpected USD/ILS: {usd.OfficialValue}");
        Assert.IsTrue(eur.OfficialValue is >= 2m and <= 6m, $"Unexpected EUR/ILS: {eur.OfficialValue}");
    }

    [TestMethod]
    public async Task NonBusinessDayAndUnavailableResponsesReturnUnavailableFailure()
    {
        var weekend = new DateOnly(2026, 12, 19);

        // 404 -> Unavailable for BCB, NB, TCMB, BOI, NBPB, CBAR
        foreach (var provider in new[] { RateProvider.Bcb, RateProvider.Nb, RateProvider.Tcmb, RateProvider.Boi, RateProvider.Nbpb, RateProvider.Cbar })
        {
            using var client = new OfficialRateClient(provider, new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound)));
            var err = await Assert.ThrowsExceptionAsync<RateException>(() => client.FetchAsync(weekend));
            Assert.AreEqual(RateFailure.Unavailable, err.Failure, $"{provider} 404 should map to Unavailable");
        }

        // 204 -> Unavailable for Sveriges Riksbank
        using (var srClient = new OfficialRateClient(RateProvider.Sr, new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.NoContent))))
        {
            var err = await Assert.ThrowsExceptionAsync<RateException>(() => srClient.FetchAsync(weekend));
            Assert.AreEqual(RateFailure.Unavailable, err.Failure);
        }

        // 400 EXTRACT-NOTFOUND -> Unavailable for Danmarks Nationalbank StatBank
        using (var dnClient = new OfficialRateClient(RateProvider.Dn, new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.BadRequest)
        {
            Content = new StringContent("{\"errorTypeCode\":\"EXTRACT-NOTFOUND\"}", Encoding.UTF8, "application/json")
        })))
        {
            var err = await Assert.ThrowsExceptionAsync<RateException>(() => dnClient.FetchAsync(weekend));
            Assert.AreEqual(RateFailure.Unavailable, err.Failure);
        }

        // Empty 0-byte 200 -> Unavailable for CNBM (current unpublished month)
        using (var cnbmClient = new OfficialRateClient(RateProvider.Cnbm, new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent([])
        })))
        {
            var err = await Assert.ThrowsExceptionAsync<RateException>(() => cnbmClient.FetchAsync(new DateOnly(2026, 12, 18)));
            Assert.AreEqual(RateFailure.Unavailable, err.Failure);
        }
    }

    [TestMethod]
    public async Task SecurityDefensesRejectXxeMalformedOversizedAndRedirects()
    {
        var day = new DateOnly(2026, 12, 18);
        var xxe = Encoding.UTF8.GetBytes("<?xml version=\"1.0\"?><!DOCTYPE foo [<!ENTITY xxe SYSTEM \"file:///C:/Windows/win.ini\">]><ValCurs Date=\"18.12.2026\"><Valute><CharCode>&xxe;</CharCode><Nominal>1</Nominal><Value>1.0</Value></Valute></ValCurs>");

        // XML providers reject DTD / XXE
        foreach (var provider in new[] { RateProvider.Fed, RateProvider.Bnr, RateProvider.Tcmb, RateProvider.Nbk, RateProvider.Cba, RateProvider.Nbt, RateProvider.Bnm, RateProvider.Cbar })
        {
            using var client = new OfficialRateClient(provider, new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(xxe) }));
            var err = await Assert.ThrowsExceptionAsync<RateException>(() => client.FetchAsync(day));
            Assert.AreEqual(RateFailure.InvalidResponse, err.Failure, $"{provider} must reject DTD/XXE");
        }

        // Oversized payload (> 1 MB) rejected
        var oversized = new byte[1_048_577];
        using (var client = new OfficialRateClient(RateProvider.Nbu, new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(oversized) })))
        {
            var err = await Assert.ThrowsExceptionAsync<RateException>(() => client.FetchAsync(day));
            Assert.AreEqual(RateFailure.InvalidResponse, err.Failure);
        }

        // HTTP 302 redirect rejected without following (1 call only)
        var redirectHandler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.Found));
        using (var client = new OfficialRateClient(RateProvider.Bcb, redirectHandler))
        {
            var err = await Assert.ThrowsExceptionAsync<RateException>(() => client.FetchAsync(day));
            Assert.AreEqual(RateFailure.Http, err.Failure);
            Assert.AreEqual(1, redirectHandler.Calls);
        }

        // Cancellation propagates cleanly
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        using (var client = new OfficialRateClient(RateProvider.Sr, new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK))))
        {
            await Assert.ThrowsExceptionAsync<OperationCanceledException>(() => client.FetchAsync(day, cts.Token));
        }
    }

    [TestMethod]
    public void CoverageCoversAll154IsoCurrenciesAndPreservesLegacyRoutingAndDisabling()
    {
        var catalogCodes = CurrencyCatalog.All.Select(c => c.Code).ToHashSet(StringComparer.Ordinal);
        Assert.AreEqual(154, catalogCodes.Count);

        var coveredAtLeast1 = catalogCodes.Count(code => RateProviders.All.Any(p => p.Covers(code)));
        var coveredMulti = catalogCodes.Count(code => RateProviders.All.Count(p => p.Covers(code)) >= 2);
        Assert.AreEqual(154, coveredAtLeast1, "All 154 ISO monetary currencies must be covered by at least one official provider.");
        Assert.IsTrue(coveredMulti >= 152, $"Expected >= 152 currencies covered by multiple providers, got {coveredMulti}.");

        // Legacy rules for EUR/BYN, EUR/RUB, RUB/BYN remain untouched!
        var emptyPrefs = new Dictionary<string, RatePairPreference>();
        Assert.AreEqual(RateProvider.Nbrb, OfficialRatePolicy.Route("EUR", "BYN", RateProvider.Nbrb, emptyPrefs).Primary);
        Assert.AreEqual(RateProvider.Cbr, OfficialRatePolicy.Route("EUR", "RUB", RateProvider.Nbrb, emptyPrefs).Primary);
        Assert.AreEqual(RateProvider.Nbrb, OfficialRatePolicy.Route("BYN", "RUB", RateProvider.Nbrb, emptyPrefs).Primary);
        Assert.AreEqual(RateProvider.Cbr, OfficialRatePolicy.Route("BYN", "RUB", RateProvider.Cbr, emptyPrefs).Primary);

        // EUR/BYN/RUB profile needs only NBRB & CBR (no unnecessary provider sprawl!)
        var neededSmall = OfficialRatePolicy.NeededFor(["EUR", "BYN", "RUB"], "EUR", RateProvider.Nbrb, emptyPrefs);
        var neededBanks = neededSmall.Select(x => x.Route.Primary).Distinct().ToHashSet();
        Assert.IsTrue(neededBanks.SetEquals([RateProvider.Nbrb, RateProvider.Cbr]),
            $"EUR/BYN/RUB profile triggered unexpected providers: {string.Join(", ", neededBanks)}");

        // Disabling ECB routes EUR/USD to FED (another daily/business-day issuer)
        var disabled = new HashSet<RateProvider> { RateProvider.Ecb };
        var routeNoEcb = OfficialRatePolicy.Route("EUR", "USD", RateProvider.Nbrb, emptyPrefs, disabled);
        Assert.AreNotEqual(RateProvider.Ecb, routeNoEcb.Primary);
        Assert.IsTrue(RateProviders.Get(routeNoEcb.Primary).Covers("EUR", "USD"));
    }

    [TestMethod]
    public async Task CacheRoundTripAndLazyInstantiationAndBoundedConcurrencyWork()
    {
        var dir = Path.Combine(Path.GetTempPath(), "moneta-m38-cache-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var cache = new ProviderRateCache(dir);
            var retrieved = new DateTimeOffset(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);

            // Storing a new provider creates its dedicated schema-2 cache file without touching legacy cache
            var nbuBytes = LoadFixture("NBU.json");
            var day = new DateOnly(2026, 12, 18);
            var nbuDownload = OfficialRateParsers.Parse(RateProvider.Nbu, day, retrieved, RateProviders.Get(RateProvider.Nbu).Endpoint(day), nbuBytes);
            var nbuRates = nbuDownload.Rates;
            cache.Store(nbuDownload);

            Assert.IsTrue(File.Exists(Path.Combine(dir, "exchange-rates-nbu.sqlite")));
            Assert.IsFalse(File.Exists(Path.Combine(dir, "exchange-rates.sqlite")), "Unused legacy cache should stay lazily uncreated.");
            Assert.IsFalse(File.Exists(Path.Combine(dir, "exchange-rates-bcb.sqlite")), "Unused BCB cache should stay lazily uncreated.");

            var restored = cache.Find(RateProvider.Nbu, day);
            Assert.IsNotNull(restored);
            Assert.AreEqual(nbuRates.Id, restored.Id);
            Assert.AreEqual(nbuRates.Quotes.Count, restored.Quotes.Count);

            var exact = cache.FindForRequestedDate(RateProvider.Nbu, day);
            Assert.IsNotNull(exact);
            Assert.AreEqual(nbuRates.PayloadSha256, exact.PayloadSha256);

            // Bounded concurrency check on CurrentRates.CreateLazy
            var active = 0;
            var peak = 0;
            var created = new ConcurrentBag<RateProvider>();
            var providersToLoad = new[]
            {
                RateProvider.Fed, RateProvider.Bcb, RateProvider.Nb, RateProvider.Sr,
                RateProvider.Dn, RateProvider.Bnr, RateProvider.Nbu, RateProvider.Tcmb
            };

            using var current = CurrentRates.CreateLazy(p =>
            {
                created.Add(p);
                return new ExchangeRateSession(cache, [new SlowSource(p, async () =>
                {
                    var now = Interlocked.Increment(ref active);
                    int prev;
                    do { prev = peak; } while (now > prev && Interlocked.CompareExchange(ref peak, now, prev) != prev);
                    await Task.Delay(40);
                    Interlocked.Decrement(ref active);
                })], new FixedClock(retrieved));
            }, new FixedClock(retrieved));

            await current.LoadAsync(true, force: true, providersToLoad);
            Assert.AreEqual(providersToLoad.Length, created.Distinct().Count());
            Assert.IsTrue(peak <= CurrentRates.MaxConcurrentRefreshes, $"Concurrency {peak} exceeded cap {CurrentRates.MaxConcurrentRefreshes}");
            Assert.IsTrue(current.LoadedProviders.Count == providersToLoad.Length);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    private sealed class SlowSource(RateProvider provider, Func<Task> onFetch) : IOfficialRateSource
    {
        public RateProvider Provider => provider;
        public async Task<RateDownload> FetchAsync(DateOnly date, CancellationToken cancellationToken = default)
        {
            await onFetch();
            throw new RateException(RateFailure.Unavailable, "Simulated");
        }
    }

    private sealed class FixedClock(DateTimeOffset utc) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utc;
    }
}
