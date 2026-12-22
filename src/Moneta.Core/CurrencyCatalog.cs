using System.Collections.Concurrent;
using System.Globalization;

namespace Moneta.Core;

public sealed record CurrencyDefinition(
    string Code,
    int DecimalPlaces,
    string FrenchName,
    string EnglishName,
    string Symbol,
    string NumericCode = "")
{
    public string Name => CurrencyCatalog.LocalizedName(Code, L.Culture);

    // Keep the stored definition independent of the interface language.
    public Currency ToCurrency() => new(Code, FrenchName, DecimalPlaces) { Symbol = Symbol };
}

public static class CurrencyCatalog
{
    public static IReadOnlyList<string> DefaultCodes { get; } = Array.AsReadOnly(new[] { "EUR", "BYN", "RUB" });
    public static IReadOnlyList<CurrencyDefinition> All { get; } = ReadCatalog();
    private static readonly Dictionary<string, CurrencyDefinition> ByCode =
        All.ToDictionary(currency => currency.Code, StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, IReadOnlyDictionary<string, string>> LocalizedNamesByLanguage =
        new(StringComparer.OrdinalIgnoreCase);

    public static bool TryGet(string code, out CurrencyDefinition? definition) => ByCode.TryGetValue(code, out definition);

    public static string LocalizedName(string code, CultureInfo? culture = null)
    {
        if (!ByCode.TryGetValue(code, out var definition)) return code;
        var resolved = L.ResolveLanguage((culture ?? L.Culture).Name);
        if (resolved == L.French) return definition.FrenchName;
        if (resolved == L.English) return definition.EnglishName;
        var table = LocalizedNamesByLanguage.GetOrAdd(resolved, LoadLanguageNames);
        return table.TryGetValue(code, out var localized) && !string.IsNullOrWhiteSpace(localized)
            ? localized
            : definition.EnglishName;
    }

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
            if (line.StartsWith('#') || string.IsNullOrWhiteSpace(line)) continue;
            var fields = line.Split('\t');
            var numericCode = fields.Length >= 6 ? fields[5] : string.Empty;
            entries.Add(new(fields[0], int.Parse(fields[1], CultureInfo.InvariantCulture), fields[2], fields[3], fields[4], numericCode));
        }
        return entries.AsReadOnly();
    }

    private static IReadOnlyDictionary<string, string> LoadLanguageNames(string languageCode)
    {
        using var stream = typeof(CurrencyCatalog).Assembly.GetManifestResourceStream("Moneta.Core.currency-names.tsv");
        if (stream is null) return new Dictionary<string, string>(StringComparer.Ordinal);
        using var reader = new StreamReader(stream);
        var columnIndex = -1;
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        while (reader.ReadLine() is { } line)
        {
            if (string.IsNullOrWhiteSpace(line) || line.StartsWith('#')) continue;
            var fields = line.Split('\t');
            if (columnIndex < 0)
            {
                for (var i = 1; i < fields.Length; i++)
                {
                    if (fields[i].Equals(languageCode, StringComparison.OrdinalIgnoreCase))
                    {
                        columnIndex = i;
                        break;
                    }
                }
                if (columnIndex < 0) return map;
                continue;
            }
            if (columnIndex < fields.Length && !string.IsNullOrWhiteSpace(fields[columnIndex]))
                map[fields[0]] = fields[columnIndex];
        }
        return map;
    }
}
