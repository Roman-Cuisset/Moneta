using System.Globalization;
using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moneta.Core;

namespace Moneta.Tests;

[TestClass]
public sealed class Mission39CurrencyHistoryTests
{
    private sealed class EmptyCache : IHistoricalRateCache
    {
        public OfficialRateSet? FindForRequestedDate(RateProvider provider, DateOnly requestedDate, CancellationToken cancellationToken = default) => null;
        public void Store(RateDownload download, CancellationToken cancellationToken = default) { }
    }

    private sealed class CountingSource(RateProvider provider) : IOfficialRateSource
    {
        public int Calls { get; private set; }
        public RateProvider Provider => provider;
        public Task<RateDownload> FetchAsync(DateOnly date, CancellationToken cancellationToken = default)
        {
            Calls++;
            throw new RateException(RateFailure.Unavailable, "Should not be called before currency introduction");
        }
    }

    [TestMethod]
    public void KnownRecentCurrenciesHaveAccurateOfficialIntroductionDates()
    {
        Assert.AreEqual(new DateOnly(2024, 6, 25), CurrencyHistory.GetIntroductionDate("ZWG"));
        Assert.AreEqual(new DateOnly(2025, 3, 31), CurrencyHistory.GetIntroductionDate("XCG"));
        Assert.AreEqual(new DateOnly(2022, 7, 1), CurrencyHistory.GetIntroductionDate("SLE"));
        Assert.AreEqual(new DateOnly(2018, 8, 20), CurrencyHistory.GetIntroductionDate("VES"));
        Assert.AreEqual(new DateOnly(2018, 1, 1), CurrencyHistory.GetIntroductionDate("MRU"));
        Assert.AreEqual(new DateOnly(2018, 1, 1), CurrencyHistory.GetIntroductionDate("STN"));
        Assert.AreEqual(new DateOnly(2016, 7, 1), CurrencyHistory.GetIntroductionDate("BYN"));
        Assert.AreEqual(new DateOnly(2013, 1, 1), CurrencyHistory.GetIntroductionDate("ZMW"));
        Assert.AreEqual(new DateOnly(1999, 1, 1), CurrencyHistory.GetIntroductionDate("EUR"));
        Assert.AreEqual(new DateOnly(1998, 1, 1), CurrencyHistory.GetIntroductionDate("RUB"));

        // Theoretical earliest must NEVER precede introduction date even when provider archive is older.
        var nbpb = RateProviders.Get(RateProvider.Nbpb);
        Assert.AreEqual(new DateOnly(2002, 1, 2), nbpb.Earliest);
        Assert.AreEqual(new DateOnly(2024, 6, 25), CurrencyHistory.TheoreticalEarliest(nbpb.Earliest, "ZWG"));

        var inforeuro = RateProviders.Get(RateProvider.Inforeuro);
        Assert.AreEqual(new DateOnly(1999, 1, 1), inforeuro.Earliest);
        Assert.AreEqual(new DateOnly(2025, 3, 31), CurrencyHistory.TheoreticalEarliest(inforeuro.Earliest, "XCG"));
    }

    [TestMethod]
    public void RateRulesRejectsQuotesPriorToCurrencyIntroduction()
    {
        var retrieved = new DateTimeOffset(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);
        var hash = new string('a', 64);

        OfficialRateSet MakeSet(RateProvider provider, DateOnly date, OfficialRateQuote quote) => new(
            Guid.NewGuid(),
            provider,
            RateRules.ReferenceCurrency(provider),
            date,
            date,
            retrieved,
            RateProviders.Get(provider).Endpoint(date),
            hash,
            [quote]);

        // ZWG before 2024-06-25 MUST be rejected even though NBPB archive started in 2002.
        var invalidZwg = MakeSet(RateProvider.Nbpb, new DateOnly(2024, 6, 24),
            new OfficialRateQuote("ZWG", 0.29m, 1, "ZWG"));
        var zwgError = Assert.ThrowsException<RateException>(() => RateRules.Validate(invalidZwg));
        Assert.AreEqual(RateFailure.InvalidResponse, zwgError.Failure);

        // ZWG on/after 2024-06-25 is accepted.
        RateRules.Validate(MakeSet(RateProvider.Nbpb, new DateOnly(2024, 6, 25),
            new OfficialRateQuote("ZWG", 0.29m, 1, "ZWG")));

        // XCG before 2025-03-31 MUST be rejected even though BCB/INFOREURO archives are older.
        var invalidXcg = MakeSet(RateProvider.Bcb, new DateOnly(2025, 3, 30),
            new OfficialRateQuote("XCG", 3.1m, 1, "532"));
        var xcgError = Assert.ThrowsException<RateException>(() => RateRules.Validate(invalidXcg));
        Assert.AreEqual(RateFailure.InvalidResponse, xcgError.Failure);

        // XCG on/after 2025-03-31 is accepted.
        RateRules.Validate(MakeSet(RateProvider.Bcb, new DateOnly(2025, 3, 31),
            new OfficialRateQuote("XCG", 3.1m, 1, "532")));

        // FED legacy VEB->VES mapping MUST NEVER validate before 2018-08-20.
        var invalidVes = MakeSet(RateProvider.Fed, new DateOnly(2017, 6, 15),
            new OfficialRateQuote("VES", 0.1m, 1, "RXI_N.B.VES", UnitsPerReference: true));
        Assert.ThrowsException<RateException>(() => RateRules.Validate(invalidVes));

        // SLE before 2022-07-01 rejected.
        var invalidSle = MakeSet(RateProvider.Nbpb, new DateOnly(2022, 6, 30),
            new OfficialRateQuote("SLE", 0.2m, 1, "SLE"));
        Assert.ThrowsException<RateException>(() => RateRules.Validate(invalidSle));
    }

    [TestMethod]
    public async Task HistoricalValuationRefusesPreIntroductionDatesWithoutNetworkCalls()
    {
        var nbpbSource = new CountingSource(RateProvider.Nbpb);
        var bcbSource = new CountingSource(RateProvider.Bcb);
        var resolver = new HistoricalRateResolver(new EmptyCache(), [nbpbSource, bcbSource]);
        var valuation = new HistoricalValuation(resolver);
        var pln = CurrencyCatalog.All.Single(c => c.Code == "PLN").ToCurrency();
        var eur = CurrencyCatalog.All.Single(c => c.Code == "EUR").ToCurrency();

        var zwgInput = new HistoricalInput(HistoricalUse.Conversion, new DateOnly(2020, 5, 1), 100m, "ZWG");
        var zwgResult = await valuation.ValueAsync(zwgInput, pln, RateProvider.Nbpb, HistoricalRateAccess.FetchMissing);
        Assert.IsNull(zwgResult.Proof);
        Assert.AreEqual(HistoricalFailure.MissingRate, zwgResult.Failure);
        Assert.AreEqual(0, nbpbSource.Calls, "Must not call network before ZWG existed.");

        var xcgInput = new HistoricalInput(HistoricalUse.Conversion, new DateOnly(2024, 12, 1), 50m, "XCG");
        var xcgResult = await valuation.ValueAsync(xcgInput, eur, RateProvider.Bcb, HistoricalRateAccess.FetchMissing);
        Assert.IsNull(xcgResult.Proof);
        Assert.AreEqual(HistoricalFailure.MissingRate, xcgResult.Failure);
        Assert.AreEqual(0, bcbSource.Calls, "Must not call network before XCG existed.");

        // Future date must return Future failure and never call network.
        var futureInput = new HistoricalInput(HistoricalUse.Conversion, DateOnly.FromDateTime(DateTime.Today.AddDays(5)), 10m, "ZWG");
        var futureResult = await valuation.ValueAsync(futureInput, pln, RateProvider.Nbpb, HistoricalRateAccess.FetchMissing);
        Assert.IsNull(futureResult.Proof);
        Assert.AreEqual(HistoricalFailure.Future, futureResult.Failure);
        Assert.AreEqual(0, nbpbSource.Calls);
    }

    [TestMethod]
    public void CoverageMatrixFilesSeparateArchiveStartIntroductionAndVerifiedDates()
    {
        var repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        var jsonPath = Path.Combine(repoRoot, "docs", "currency-coverage-matrix.json");
        var csvPath = Path.Combine(repoRoot, "docs", "currency-coverage-matrix.csv");
        Assert.IsTrue(File.Exists(jsonPath), $"Missing {jsonPath}");
        Assert.IsTrue(File.Exists(csvPath), $"Missing {csvPath}");

        using var doc = JsonDocument.Parse(File.ReadAllText(jsonPath));
        var currencies = doc.RootElement.GetProperty("currencies").EnumerateArray().ToArray();
        Assert.AreEqual(154, currencies.Length);

        var zwg = currencies.Single(c => c.GetProperty("iso_code").GetString() == "ZWG");
        Assert.AreEqual("2002-01-02", zwg.GetProperty("provider_archive_start").GetString());
        Assert.AreEqual("2024-06-25", zwg.GetProperty("currency_introduced_date").GetString());
        Assert.AreEqual("2024-06-25", zwg.GetProperty("earliest_theoretical_history").GetString());
        Assert.AreEqual("2026-12-16", zwg.GetProperty("earliest_verified_quote").GetString());

        var xcg = currencies.Single(c => c.GetProperty("iso_code").GetString() == "XCG");
        Assert.AreEqual("1999-01-01", xcg.GetProperty("provider_archive_start").GetString());
        Assert.AreEqual("2025-03-31", xcg.GetProperty("currency_introduced_date").GetString());
        Assert.AreEqual("2025-03-31", xcg.GetProperty("earliest_theoretical_history").GetString());
        Assert.AreEqual("2026-11-30", xcg.GetProperty("earliest_verified_quote").GetString());

        // No currency may ever claim an earliest_theoretical_history earlier than its known introduction date.
        foreach (var entry in currencies)
        {
            var code = entry.GetProperty("iso_code").GetString()!;
            var theoretical = DateOnly.ParseExact(entry.GetProperty("earliest_theoretical_history").GetString()!, "yyyy-MM-dd", CultureInfo.InvariantCulture);
            if (CurrencyHistory.GetIntroductionDate(code) is { } introduced)
                Assert.IsTrue(theoretical >= introduced, $"{code}: theoretical {theoretical} precedes introduction {introduced}");
        }

        // CSV header must carry the separated columns.
        var header = File.ReadLines(csvPath).First();
        StringAssert.Contains(header, "provider_archive_start");
        StringAssert.Contains(header, "currency_introduced_date");
        StringAssert.Contains(header, "earliest_theoretical_history");
        StringAssert.Contains(header, "earliest_verified_quote");
        Assert.AreEqual(155, File.ReadLines(csvPath).Count());
    }
}
