using System.Globalization;

namespace Moneta.Core;

public sealed record RateProviderInfo(RateProvider Provider, string Id, string ReferenceCurrency,
    DateOnly Earliest, IReadOnlySet<string> Coverage, Func<DateOnly, string> Endpoint)
{
    public string Institution => L.Get("RateSources.Bank." + Id);
    public string PublicationAndQuotation => L.Get("RateSources.Terms." + Id);

    public bool Covers(string code) => code == ReferenceCurrency || Coverage.Contains(code);
    public bool Covers(string source, string target) => source != target && Covers(source) && Covers(target);
}

public static class RateProviders
{
    private static readonly RateProviderInfo[] Entries =
    [
        Make(RateProvider.Nbrb, "NBRB", "BYN", new(2016, 7, 1),
            "AUD AMD BRL UAH DKK AED USD VND EUR PLN JPY INR IRR ISK CAD CNY KWD MDL NZD NOK RUB XDR SGD KGS KZT TRY GBP CZK SEK CHF",
            d => $"https://api.nbrb.by/exrates/rates?ondate={Iso(d)}&periodicity=0"),
        Make(RateProvider.Cbr, "CBR", "RUB", new(1998, 1, 1),
            "AUD AZN DZD GBP AMD BHD BYN BOB BRL HUF VND HKD GEL DKK AED USD EUR EGP INR IDR IRR KZT CAD QAR KGS CNY CUP MDL MNT NGN NZD NOK OMR PLN SAR RON XDR SGD TJS THB BDT TRY TMT UZS UAH CZK SEK CHF ETB RSD ZAR KRW JPY MMK",
            d => "https://www.cbr.ru/scripts/XML_daily.asp?date_req=" + d.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)),
        Make(RateProvider.Ecb, "ECB", "EUR", new(1999, 1, 4),
            "AUD BRL CAD CHF CNY CZK DKK GBP HKD HUF IDR ILS INR ISK JPY KRW MXN MYR NOK NZD PHP PLN RON SEK SGD THB TRY USD ZAR",
            d => $"https://data-api.ecb.europa.eu/service/data/EXR/D..EUR.SP00.A?startPeriod={Iso(d)}&endPeriod={Iso(d)}&format=csvdata"),
        Make(RateProvider.Boc, "BOC", "CAD", new(2017, 1, 3),
            "PEN PLN USD GBP TRY THB TWD CHF SEK KRW ZAR SGD AUD NOK NZD MXN MYR JPY IDR INR HKD EUR CNY BRL",
            d => $"https://www.bankofcanada.ca/valet/observations/group/FX_RATES_DAILY/json?start_date={Iso(d)}&end_date={Iso(d)}"),
        Make(RateProvider.Nbp, "NBP", "PLN", new(2002, 1, 2),
            "THB USD AUD HKD CAD NZD SGD EUR HUF CHF GBP UAH JPY CZK DKK ISK NOK SEK RON TRY ILS CLP PHP MXN ZAR BRL MYR IDR INR KRW CNY XDR",
            d => $"https://api.nbp.pl/api/exchangerates/tables/a/{Iso(d)}/?format=json"),
        Make(RateProvider.Cnb, "CNB", "CZK", new(2002, 1, 2),
            "AUD BRL CAD CNY DKK EUR HKD HUF ISK XDR INR IDR ILS JPY MYR MXN NZD NOK PHP PLN RON SGD ZAR KRW SEK CHF THB TRY GBP USD",
            d => "https://www.cnb.cz/en/financial-markets/foreign-exchange-market/central-bank-exchange-rate-fixing/" +
                "central-bank-exchange-rate-fixing/daily.txt?date=" + d.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture))
    ];

    public static IReadOnlyList<RateProviderInfo> All { get; } = Array.AsReadOnly(Entries);
    private static readonly Dictionary<RateProvider, RateProviderInfo> ByProvider = Entries.ToDictionary(item => item.Provider);

    public static RateProviderInfo Get(RateProvider provider) => ByProvider.TryGetValue(provider, out var item) ? item
        : throw new RateException(RateFailure.InvalidResponse, L.GetCanonical("RateRules.TheSourceOfTheLessonsIsUnknown"));

    private static RateProviderInfo Make(RateProvider id, string name, string reference,
        DateOnly earliest, string coverage, Func<DateOnly, string> endpoint) =>
        new(id, name, reference, earliest, coverage.Split(' ').ToHashSet(StringComparer.Ordinal), endpoint);

    private static string Iso(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
