using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.VisualBasic.FileIO;
using Moneta.Core;

namespace Moneta.Infrastructure.ExchangeRates;

public static partial class OfficialRateParsers
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    private static (DateOnly, List<OfficialRateQuote>) ParseEcb(byte[] bytes, DateOnly requested)
    {
        using var parser = new TextFieldParser(new StringReader(StrictUtf8.GetString(bytes).TrimStart('\uFEFF')));
        parser.SetDelimiters(",");
        var header = parser.ReadFields() ?? throw ExtendedInvalid();
        var indexes = new[] { "FREQ", "CURRENCY", "CURRENCY_DENOM", "EXR_TYPE", "EXR_SUFFIX",
            "TIME_PERIOD", "OBS_VALUE", "UNIT_MULT" }.Select(column => Array.IndexOf(header, column)).ToArray();
        if (indexes.Any(index => index < 0)) throw ExtendedInvalid();
        var quotes = new List<OfficialRateQuote>();
        while (parser.ReadFields() is { } row)
        {
            if (row.Length != header.Length || row[indexes[0]] != "D" || row[indexes[2]] != "EUR" ||
                row[indexes[3]] != "SP00" || row[indexes[4]] != "A" || ParseIso(row[indexes[5]]) != requested ||
                row[indexes[7]] != "0") throw ExtendedInvalid();
            if (row[indexes[6]].Length == 0) continue;
            quotes.Add(new(row[indexes[1]], RateRules.ParseOfficialDecimal(row[indexes[6]]), 1, UnitsPerReference: true));
            if (quotes.Count > MaximumEntries) throw ExtendedInvalid();
        }
        return RequirePublication(requested, quotes);
    }

    private static (DateOnly, List<OfficialRateQuote>) ParseBoc(byte[] bytes, DateOnly requested)
    {
        using var json = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 10 });
        var rows = json.RootElement.GetProperty("observations");
        if (rows.GetArrayLength() == 0) throw ExtendedMissing();
        if (rows.GetArrayLength() != 1 || ParseIso(RequiredString(rows[0], "d")) != requested) throw ExtendedInvalid();
        var quotes = new List<OfficialRateQuote>();
        foreach (var column in rows[0].EnumerateObject())
        {
            if (column.Name == "d") continue;
            if (column.Name is not { Length: 8 } || !column.Name.StartsWith("FX", StringComparison.Ordinal) ||
                !column.Name.EndsWith("CAD", StringComparison.Ordinal)) throw ExtendedInvalid();
            var value = column.Value.GetProperty("v");
            if (value.ValueKind == JsonValueKind.Null) continue;
            quotes.Add(new(column.Name[2..5], RateRules.ParseOfficialDecimal(value.GetString()!), 1, column.Name));
            if (quotes.Count > MaximumEntries) throw ExtendedInvalid();
        }
        return RequirePublication(requested, quotes);
    }

    private static (DateOnly, List<OfficialRateQuote>) ParseNbpTable(byte[] bytes, DateOnly requested, string expectedTable)
    {
        using var json = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 8 });
        var table = json.RootElement;
        if (table.GetArrayLength() == 0) throw ExtendedMissing();
        if (table.GetArrayLength() != 1 || RequiredString(table[0], "table") != expectedTable ||
            ParseIso(RequiredString(table[0], "effectiveDate")) != requested) throw ExtendedInvalid();
        var id = RequiredString(table[0], "no");
        var rows = table[0].GetProperty("rates");
        if (rows.GetArrayLength() > MaximumEntries) throw ExtendedInvalid();
        var quotes = rows.EnumerateArray().Select(row => new OfficialRateQuote(RequiredString(row, "code"),
            RateRules.ParseOfficialDecimal(row.GetProperty("mid").GetRawText()), 1, id, Name: RequiredString(row, "currency"))).ToList();
        return RequirePublication(requested, quotes);
    }

    private static (DateOnly, List<OfficialRateQuote>) ParseCnbTable(byte[] bytes, bool allowZeroSkip)
    {
        using var reader = new StringReader(StrictUtf8.GetString(bytes).TrimStart('\uFEFF'));
        var line = reader.ReadLine() ?? throw ExtendedInvalid();
        var header = line.Split(" #", StringSplitOptions.None);
        if (header.Length != 2 || !DateOnly.TryParseExact(header[0], "dd MMM yyyy", CultureInfo.InvariantCulture,
            DateTimeStyles.None, out var effective) || reader.ReadLine() != "Country|Currency|Amount|Code|Rate")
            throw ExtendedInvalid();
        var quotes = new List<OfficialRateQuote>();
        while (reader.ReadLine() is { } row)
        {
            if (row.Length == 0) continue;
            var fields = row.Split('|');
            if (fields.Length != 5 || !long.TryParse(fields[2], NumberStyles.None, CultureInfo.InvariantCulture, out var nominal))
                throw ExtendedInvalid();
            if (allowZeroSkip)
            {
                if (IsExcludedNonMonetary(fields[3])) continue;
                if (decimal.TryParse(fields[4], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var check) && check == 0m)
                    continue;
            }
            quotes.Add(new(fields[3], RateRules.ParseOfficialDecimal(fields[4]), nominal, header[1], Name: fields[1]));
            if (quotes.Count > MaximumEntries) throw ExtendedInvalid();
        }
        return RequirePublication(effective, quotes);
    }

    private static DateOnly ParseIso(string text) => DateOnly.ParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static (DateOnly, List<OfficialRateQuote>) RequirePublication(DateOnly date, List<OfficialRateQuote> quotes) =>
        quotes.Count > 0 ? (date, quotes) : throw ExtendedMissing();
    private static RateException ExtendedMissing() => new(RateFailure.Unavailable, L.GetCanonical("OfficialRateParsers.TheRateResponseIsEmpty"));
    private static RateException ExtendedInvalid() => Invalid(L.GetCanonical("OfficialRateParsers.TheOfficialResponseContainsInvalidRates"));
}
