namespace Moneta.Core;

public sealed record CurrencyIntroductionInfo(
    string Code,
    DateOnly IntroducedOn,
    string? ReplacedCode,
    string SourceReference);

/// <summary>
/// Verified official ISO 4217 introduction dates for modern, redenominated, or successor currencies.
/// Used to separate provider archive start dates from real currency existence and to prevent
/// legacy codes from being silently misattributed to successor currencies.
/// </summary>
public static class CurrencyHistory
{
    private static readonly CurrencyIntroductionInfo[] Entries =
    [
        new("XCG", new(2025, 3, 31), "ANG", "CBCS official launch; SIX ISO 4217 Amendment 176"),
        new("ZWG", new(2024, 6, 25), "ZWL", "SIX ISO 4217 Amendment 177 (effective 2024-06-25; ZWL retired 2024-09-01)"),
        new("SLE", new(2022, 7, 1), "SLL", "SIX ISO 4217 Amendment 171"),
        new("VES", new(2018, 8, 20), "VEF", "SIX ISO 4217 Amendment 168"),
        new("MRU", new(2018, 1, 1), "MRO", "SIX ISO 4217 Amendment 165"),
        new("STN", new(2018, 1, 1), "STD", "SIX ISO 4217 Amendment 165"),
        new("BYN", new(2016, 7, 1), "BYR", "NBRB redenomination; SIX ISO 4217 Amendment 161"),
        new("ZMW", new(2013, 1, 1), "ZMK", "SIX ISO 4217 Amendment 154"),
        new("SSP", new(2011, 7, 18), null, "SIX ISO 4217 Amendment 151"),
        new("TMT", new(2009, 1, 1), "TMM", "Central Bank of Turkmenistan redenomination"),
        new("GHS", new(2007, 7, 1), "GHC", "Bank of Ghana redenomination"),
        new("SDG", new(2007, 1, 10), "SDD", "Central Bank of Sudan introduction"),
        new("RSD", new(2006, 10, 25), "CSD", "ISO 4217 code assignment replacing CSD"),
        new("MZN", new(2006, 7, 1), "MZM", "Bank of Mozambique redenomination"),
        new("AZN", new(2006, 1, 1), "AZM", "CBAR redenomination"),
        new("RON", new(2005, 7, 1), "ROL", "BNR redenomination"),
        new("MGA", new(2005, 1, 1), "MGF", "Banky Foiben'i Madagasikara introduction"),
        new("TRY", new(2005, 1, 1), "TRL", "TCMB redenomination"),
        new("SRD", new(2004, 1, 1), "SRG", "Central Bank of Suriname introduction"),
        new("AFN", new(2002, 10, 7), "AFA", "Da Afghanistan Bank redenomination"),
        new("TJS", new(2000, 10, 30), "TJR", "National Bank of Tajikistan introduction"),
        new("AOA", new(1999, 12, 1), "AOR", "Banco Nacional de Angola redenomination"),
        new("EUR", new(1999, 1, 1), null, "European Central Bank non-cash euro launch"),
        new("CDF", new(1998, 6, 30), "ZRN", "Banque Centrale du Congo introduction"),
        new("BAM", new(1998, 6, 22), null, "Central Bank of Bosnia and Herzegovina introduction"),
        new("RUB", new(1998, 1, 1), "RUR", "Bank of Russia redenomination"),
        new("ERN", new(1997, 11, 8), null, "Bank of Eritrea introduction"),
        new("UAH", new(1996, 9, 2), "UAK", "National Bank of Ukraine introduction"),
        new("GEL", new(1995, 9, 25), "GEK", "National Bank of Georgia introduction"),
        new("PLN", new(1995, 1, 1), "PLZ", "Narodowy Bank Polski redenomination"),
        new("BRL", new(1994, 7, 1), "BRR", "Banco Central do Brasil Plano Real"),
        new("UZS", new(1994, 7, 1), null, "Central Bank of Uzbekistan introduction"),
        new("MDL", new(1993, 11, 29), null, "National Bank of Moldova introduction"),
        new("AMD", new(1993, 11, 22), null, "Central Bank of Armenia introduction"),
        new("KZT", new(1993, 11, 15), null, "National Bank of Kazakhstan introduction"),
        new("KGS", new(1993, 5, 10), null, "National Bank of the Kyrgyz Republic introduction"),
        new("MXN", new(1993, 1, 1), "MXP", "Banco de Mexico redenomination"),
        new("PEN", new(1991, 7, 1), "PEI", "Banco Central de Reserva del Peru introduction")
    ];

    private static readonly Dictionary<string, CurrencyIntroductionInfo> ByCode =
        Entries.ToDictionary(item => item.Code, StringComparer.Ordinal);

    public static IReadOnlyList<CurrencyIntroductionInfo> All { get; } = Array.AsReadOnly(Entries);

    public static bool TryGet(string code, out CurrencyIntroductionInfo? info) =>
        ByCode.TryGetValue(code, out info);

    public static DateOnly? GetIntroductionDate(string code) =>
        ByCode.TryGetValue(code, out var info) ? info.IntroducedOn : null;

    /// <summary>
    /// Theoretical earliest date a provider could possibly carry a valid quote for a currency:
    /// max(provider archive start, known currency introduction date).
    /// This is NOT a verified historical quotation date.
    /// </summary>
    public static DateOnly TheoreticalEarliest(DateOnly providerArchiveStart, string currencyCode)
    {
        var introduced = GetIntroductionDate(currencyCode);
        return introduced is { } date && date > providerArchiveStart ? date : providerArchiveStart;
    }

    public static bool ExistsOn(string currencyCode, DateOnly date) =>
        GetIntroductionDate(currencyCode) is not { } introduced || date >= introduced;
}
