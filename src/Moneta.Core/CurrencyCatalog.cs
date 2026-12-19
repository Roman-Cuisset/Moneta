using System.Globalization;

namespace Moneta.Core;

public sealed record CurrencyDefinition(string Code, int DecimalPlaces, string FrenchName, string EnglishName, string Symbol)
{
    public string Name => L.Culture.TwoLetterISOLanguageName == "fr" ? FrenchName : EnglishName;

    // Keep the stored definition independent of the interface language.
    public Currency ToCurrency() => new(Code, FrenchName, DecimalPlaces) { Symbol = Symbol };
}

public static class CurrencyCatalog
{
    public static IReadOnlyList<string> DefaultCodes { get; } = Array.AsReadOnly(new[] { "EUR", "BYN", "RUB" });
    public static IReadOnlyList<CurrencyDefinition> All { get; } = ReadCatalog();
    private static readonly Dictionary<string, CurrencyDefinition> ByCode =
        All.ToDictionary(currency => currency.Code, StringComparer.Ordinal);

    public static bool TryGet(string code, out CurrencyDefinition? definition) => ByCode.TryGetValue(code, out definition);

    // The dossier's definition always wins, including for withdrawn or locally defined codes.
    public static Currency[] Choices(IEnumerable<string> active, IEnumerable<Currency>? stored = null,
        IEnumerable<Currency>? required = null)
    {
        var existing = stored?.ToDictionary(currency => currency.Code, StringComparer.Ordinal) ?? [];
        return active.Select(code => existing.GetValueOrDefault(code) ?? ByCode.GetValueOrDefault(code)?.ToCurrency())
            .OfType<Currency>().Concat(required ?? []).DistinctBy(currency => currency.Code).ToArray();
    }

    private static IReadOnlyList<CurrencyDefinition> ReadCatalog()
    {
        using var stream = typeof(CurrencyCatalog).Assembly.GetManifestResourceStream("Moneta.Core.iso-4217.tsv")
            ?? throw new InvalidOperationException("The ISO 4217 catalog is missing.");
        using var reader = new StreamReader(stream);
        var entries = new List<CurrencyDefinition>();
        while (reader.ReadLine() is { } line)
        {
            if (line.StartsWith('#')) continue;
            var fields = line.Split('\t');
            entries.Add(new(fields[0], int.Parse(fields[1], CultureInfo.InvariantCulture), fields[2], fields[3], fields[4]));
        }
        return entries.AsReadOnly();
    }
}
