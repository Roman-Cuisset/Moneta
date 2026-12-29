using System.Globalization;
using System.Text;
using Microsoft.VisualBasic.FileIO;
using Moneta.Core;

namespace Moneta.Infrastructure.Imports;

public static class InvestmentQuoteCsv
{
    public static IReadOnlyList<InvestmentQuote> Parse(Stream stream, InvestmentBook book, CancellationToken token = default)
    {
        using var reader = new StreamReader(stream, new UTF8Encoding(false, true), detectEncodingFromByteOrderMarks: true, leaveOpen: true);
        using var parser = new TextFieldParser(reader)
        {
            HasFieldsEnclosedInQuotes = true,
            TrimWhiteSpace = false
        };
        parser.SetDelimiters(",");
        var header = parser.ReadFields();
        if (header is { Length: > 0 } && header[0].StartsWith('\uFEFF'))
            header[0] = header[0][1..];
        if (header is null || !header.SequenceEqual(new[] { "asset_id", "date", "currency", "price", "source", "observed_at" }))
            throw InvestmentRules.Invalid("Investments.CsvInvalid");
        var assets = book.Assets.ToDictionary(item => item.Id);
        var dates = book.Quotes.Select(item => (item.AssetId, item.Date)).ToHashSet();
        var rows = new List<InvestmentQuote>();
        var imported = DateTimeOffset.UtcNow;
        while (!parser.EndOfData)
        {
            token.ThrowIfCancellationRequested();
            var line = parser.LineNumber;
            try
            {
                var fields = parser.ReadFields();
                if (rows.Count >= 50_000 || fields is not { Length: 6 } ||
                    !Guid.TryParseExact(fields[0], "D", out var id) || !assets.TryGetValue(id, out var asset) ||
                    !DateOnly.TryParseExact(fields[1], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ||
                    asset.CurrencyCode != fields[2] ||
                    !decimal.TryParse(fields[3], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var price) ||
                    price <= 0 || decimal.Round(price, 12) != price || string.IsNullOrWhiteSpace(fields[4]) ||
                    fields[4].Length > 120 || fields[4].Contains('\0') || !dates.Add((id, date)))
                    throw InvestmentRules.Invalid("Investments.CsvInvalid");
                DateTimeOffset? observed = null;
                if (fields[5].Length != 0)
                {
                    if (!DateTimeOffset.TryParseExact(fields[5],
                            ["yyyy-MM-dd'T'HH:mm:sszzz", "yyyy-MM-dd'T'HH:mm:ss'Z'", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFzzz", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'"],
                            CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var timestamp) ||
                        DateOnly.FromDateTime(timestamp.Date) != date || timestamp > imported)
                        throw InvestmentRules.Invalid("Investments.CsvInvalid");
                    observed = timestamp;
                }
                rows.Add(new(Guid.NewGuid(), id, date, price, fields[4], observed, imported));
            }
            catch (Exception ex) when (ex is ArgumentException or MalformedLineException)
            {
                throw new ArgumentException(L.Format("Investments.CsvLine", line), ex);
            }
        }
        if (rows.Count == 0) throw InvestmentRules.Invalid("Investments.CsvInvalid");
        return rows.AsReadOnly();
    }
}
