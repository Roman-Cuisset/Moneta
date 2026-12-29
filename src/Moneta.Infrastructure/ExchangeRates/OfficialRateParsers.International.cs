using System.Globalization;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using Microsoft.VisualBasic.FileIO;
using Moneta.Core;

namespace Moneta.Infrastructure.ExchangeRates;

public static partial class OfficialRateParsers
{
    private static readonly HashSet<string> ExcludedNonMonetaryCodes = new(StringComparer.Ordinal)
    {
        // Precious metals, funds, offshore/non-ISO codes, indexes, and defunct redenominated legacy codes.
        "XAU", "XAG", "XPT", "XPD", "CLF", "COU", "CNH", "SDR", "ZIG", "TWI",
        "MRO", "SLL", "VEF", "VEB", "ZWL", "MXP", "BGN", "REF", "USS", "USN", "NUL"
    };

    private static bool IsExcludedNonMonetary(string code) => ExcludedNonMonetaryCodes.Contains(code);

    private static (DateOnly, List<OfficialRateQuote>) ParseInternational(RateProvider provider, byte[] bytes, DateOnly requested) =>
        provider switch
        {
            RateProvider.Fed => ParseFed(bytes, requested),
            RateProvider.Bcb => ParseBcb(bytes, requested),
            RateProvider.Nb => ParseNorgesBank(bytes, requested),
            RateProvider.Sr => ParseRiksbank(bytes, requested),
            RateProvider.Dn => ParseDanmarksNationalbank(bytes, requested),
            RateProvider.Bnr => ParseBnr(bytes, requested),
            RateProvider.Nbu => ParseNbu(bytes, requested),
            RateProvider.Tcmb => ParseTcmb(bytes, requested),
            RateProvider.Boj => ParseBoj(bytes, requested),
            RateProvider.Cfets => ParseCfets(bytes, requested),
            RateProvider.Nbk => ParseNbk(bytes),
            RateProvider.Cba => ParseCba(bytes),
            RateProvider.Nbg => ParseNbg(bytes, requested),
            RateProvider.Rba => ParseRba(bytes, requested),
            RateProvider.Boi => ParseBoi(bytes, requested),
            RateProvider.Nbpb => ParseNbpTable(bytes, requested, "B"),
            RateProvider.Cnbm => ParseCnbTable(bytes, allowZeroSkip: true),
            RateProvider.Cbu => ParseCbu(bytes, requested),
            RateProvider.Nbt => ParseNbt(bytes, requested),
            RateProvider.Bnm => ParseBnm(bytes, requested),
            RateProvider.Cbar => ParseCbar(bytes),
            RateProvider.Bcra => ParseBcra(bytes, requested),
            RateProvider.Nbrm => ParseNbrm(bytes, requested),
            RateProvider.Nrb => ParseNrb(bytes, requested),
            RateProvider.Cbbh => ParseCbbh(bytes, requested),
            RateProvider.Inforeuro => ParseInforeuro(bytes, requested),
            _ => throw new ArgumentOutOfRangeException(nameof(provider))
        };

    private static XmlReader CreateSafeXmlReader(Stream stream) => XmlReader.Create(stream, new XmlReaderSettings
    {
        DtdProcessing = DtdProcessing.Prohibit,
        XmlResolver = null,
        MaxCharactersInDocument = MaximumPayloadBytes,
        MaxCharactersFromEntities = 1024,
        IgnoreComments = true,
        IgnoreProcessingInstructions = true,
        IgnoreWhitespace = true
    });

    private static long Pow10(int exponent)
    {
        if (exponent is < 0 or > 9) throw ExtendedInvalid();
        long value = 1;
        for (var i = 0; i < exponent; i++) value *= 10;
        return value;
    }

    private static (DateOnly, List<OfficialRateQuote>) ParseFed(byte[] bytes, DateOnly requested)
    {
        using var stream = new MemoryStream(bytes, writable: false);
        using var reader = CreateSafeXmlReader(stream);
        var quotes = new List<OfficialRateQuote>();
        string? currentCode = null;
        string? currentSeries = null;
        var currentUnitsPerRef = false;
        while (reader.Read())
        {
            if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "Series")
            {
                var fx = reader.GetAttribute("FX") ?? "";
                var seriesName = reader.GetAttribute("SERIES_NAME") ?? "";
                currentSeries = seriesName;
                currentUnitsPerRef = !seriesName.StartsWith("RXI$US_", StringComparison.Ordinal);
                currentCode = (fx, seriesName) switch
                {
                    ("ZAL", "RXI_N.B.SF") => "ZAR",
                    ("VEB", "RXI_N.B.VES") when requested >= new DateOnly(2018, 8, 20) => "VES",
                    ("VEB", "RXI_N.B.VES") => null,
                    _ => fx
                };
            }
            else if (reader.NodeType == XmlNodeType.EndElement && reader.LocalName == "Series")
            {
                currentCode = null;
            }
            else if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "Obs" && currentCode is { Length: 3 })
            {
                var period = reader.GetAttribute("TIME_PERIOD");
                var obs = reader.GetAttribute("OBS_VALUE");
                if (period is null || ParseIso(period) != requested) throw ExtendedInvalid();
                if (string.IsNullOrEmpty(obs) || obs == "ND" || currentCode == "USD" || IsExcludedNonMonetary(currentCode)) continue;
                if (CurrencyHistory.GetIntroductionDate(currentCode) is { } introduced && requested < introduced) continue;
                quotes.Add(new(currentCode, RateRules.ParseOfficialDecimal(obs), 1, currentSeries ?? "", UnitsPerReference: currentUnitsPerRef));
                if (quotes.Count > MaximumEntries) throw ExtendedInvalid();
            }
        }
        return RequirePublication(requested, quotes);
    }

    private static (DateOnly, List<OfficialRateQuote>) ParseBcb(byte[] bytes, DateOnly requested)
    {
        using var reader = new StringReader(StrictUtf8.GetString(bytes).TrimStart('\uFEFF'));
        var quotes = new List<OfficialRateQuote>();
        while (reader.ReadLine() is { } line)
        {
            if (line.Length == 0) continue;
            var fields = line.Split(';');
            if (fields.Length != 8) throw ExtendedInvalid();
            if (!DateOnly.TryParseExact(fields[0], "dd/MM/yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var rowDate) ||
                rowDate != requested) throw ExtendedInvalid();
            var code = fields[3].Trim();
            if (code == "BRL" || IsExcludedNonMonetary(code) || !RateRules.IsCurrencyCode(code)) continue;
            var sellText = fields[5].Trim();
            var comma = sellText.IndexOf(',');
            if (comma <= 0 || comma == sellText.Length - 1 || !AsciiDigits(sellText.AsSpan(0, comma)) || !AsciiDigits(sellText.AsSpan(comma + 1)))
                throw ExtendedInvalid();
            var sellRate = RateRules.ParseOfficialDecimal(sellText.Replace(',', '.'));
            var numCode = fields[1].Trim().PadLeft(3, '0');
            if (numCode.Length != 3 || !AsciiDigits(numCode)) numCode = "";
            quotes.Add(new(code, sellRate, 1, fields[1].Trim(), numCode));
            if (quotes.Count > MaximumEntries) throw ExtendedInvalid();
        }
        return RequirePublication(requested, quotes);
    }

    private static (DateOnly, List<OfficialRateQuote>) ParseNorgesBank(byte[] bytes, DateOnly requested)
    {
        using var parser = new TextFieldParser(new StringReader(StrictUtf8.GetString(bytes).TrimStart('\uFEFF')));
        parser.SetDelimiters(",");
        var header = parser.ReadFields() ?? throw ExtendedInvalid();
        int FindColumn(string prefix) => Array.FindIndex(header, col => col == prefix || col.StartsWith(prefix + ":", StringComparison.Ordinal));
        var iBase = FindColumn("BASE_CUR");
        var iQuote = FindColumn("QUOTE_CUR");
        var iPeriod = FindColumn("TIME_PERIOD");
        var iValue = FindColumn("OBS_VALUE");
        var iMult = FindColumn("UNIT_MULT");
        if (iBase < 0 || iQuote < 0 || iPeriod < 0 || iValue < 0 || iMult < 0) throw ExtendedInvalid();
        static (string Code, string Name) SplitPair(string raw)
        {
            var idx = raw.IndexOf(':');
            return idx < 0 ? (raw.Trim(), "") : (raw[..idx].Trim(), raw[(idx + 1)..].Trim());
        }
        var quotes = new List<OfficialRateQuote>();
        while (parser.ReadFields() is { } row)
        {
            if (row.Length != header.Length) throw ExtendedInvalid();
            var (quoteCode, _) = SplitPair(row[iQuote]);
            if (quoteCode != "NOK" || ParseIso(row[iPeriod].Trim()) != requested) throw ExtendedInvalid();
            var (code, name) = SplitPair(row[iBase]);
            if (code == "NOK" || !RateRules.IsCurrencyCode(code) || IsExcludedNonMonetary(code)) continue;
            var valText = row[iValue].Trim();
            if (valText.Length == 0) continue;
            var (multText, _) = SplitPair(row[iMult]);
            var nominal = Pow10(int.Parse(multText, NumberStyles.None, CultureInfo.InvariantCulture));
            quotes.Add(new(code, RateRules.ParseOfficialDecimal(valText), nominal, Name: name));
            if (quotes.Count > MaximumEntries) throw ExtendedInvalid();
        }
        return RequirePublication(requested, quotes);
    }

    private static (DateOnly, List<OfficialRateQuote>) ParseRiksbank(byte[] bytes, DateOnly requested)
    {
        using var json = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 8 });
        if (json.RootElement.ValueKind != JsonValueKind.Array) throw ExtendedInvalid();
        if (json.RootElement.GetArrayLength() == 0) throw ExtendedMissing();
        if (json.RootElement.GetArrayLength() > MaximumEntries) throw ExtendedInvalid();
        var quotes = new List<OfficialRateQuote>();
        foreach (var row in json.RootElement.EnumerateArray())
        {
            var seriesId = RequiredString(row, "seriesId");
            if (ParseIso(RequiredString(row, "date")) != requested) throw ExtendedInvalid();
            if (seriesId.Length != 9 || !seriesId.StartsWith("SEK", StringComparison.Ordinal) || !seriesId.EndsWith("PMI", StringComparison.Ordinal))
                continue;
            var code = seriesId[3..6];
            if (code == "SEK" || !RateRules.IsCurrencyCode(code) || IsExcludedNonMonetary(code)) continue;
            if (!row.TryGetProperty("value", out var value) || value.ValueKind != JsonValueKind.Number) throw ExtendedInvalid();
            quotes.Add(new(code, RateRules.ParseOfficialDecimal(value.GetRawText()), 1, seriesId));
        }
        return RequirePublication(requested, quotes);
    }

    private static (DateOnly, List<OfficialRateQuote>) ParseDanmarksNationalbank(byte[] bytes, DateOnly requested)
    {
        using var reader = new StringReader(StrictUtf8.GetString(bytes).TrimStart('\uFEFF'));
        var header = reader.ReadLine() ?? throw ExtendedInvalid();
        if (header != "VALUTA;KURTYP;TID;INDHOLD") throw ExtendedInvalid();
        var expectedTid = $"{requested.Year:D4}M{requested.Month:D2}D{requested.Day:D2}";
        var quotes = new List<OfficialRateQuote>();
        while (reader.ReadLine() is { } line)
        {
            if (line.Length == 0) continue;
            var fields = line.Split(';');
            if (fields.Length != 4 || fields[1] != "KBH" || fields[2] != expectedTid) throw ExtendedInvalid();
            var valueText = fields[3].Trim();
            if (valueText.Length == 0 || valueText == "..") continue;
            var code = fields[0].Trim();
            if (code == "DKK" || !RateRules.IsCurrencyCode(code) || IsExcludedNonMonetary(code)) continue;
            quotes.Add(new(code, RateRules.ParseOfficialDecimal(valueText), 100));
            if (quotes.Count > MaximumEntries) throw ExtendedInvalid();
        }
        return RequirePublication(requested, quotes);
    }

    private static XDocument LoadSafeXml(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes, writable: false);
        using var reader = CreateSafeXmlReader(stream);
        return XDocument.Load(reader, LoadOptions.None);
    }

    private static string? ChildValue(XElement parent, string localName) =>
        parent.Elements().FirstOrDefault(e => e.Name.LocalName == localName)?.Value.Trim();

    private static (DateOnly, List<OfficialRateQuote>) ParseBnr(byte[] bytes, DateOnly requested)
    {
        var doc = LoadSafeXml(bytes);
        var targetDate = requested.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var cube = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "Cube" && (string?)e.Attribute("date") == targetDate);
        if (cube is null) throw ExtendedMissing();
        var quotes = new List<OfficialRateQuote>();
        foreach (var rateEl in cube.Elements().Where(e => e.Name.LocalName == "Rate"))
        {
            var code = ((string?)rateEl.Attribute("currency") ?? "").Trim();
            var multAttr = (string?)rateEl.Attribute("multiplier");
            var valueText = rateEl.Value.Trim();
            if (code == "RON" || !RateRules.IsCurrencyCode(code) || IsExcludedNonMonetary(code)) continue;
            var nominal = string.IsNullOrEmpty(multAttr) ? 1L
                : long.Parse(multAttr, NumberStyles.None, CultureInfo.InvariantCulture);
            quotes.Add(new(code, RateRules.ParseOfficialDecimal(valueText), nominal));
            if (quotes.Count > MaximumEntries) throw ExtendedInvalid();
        }
        return RequirePublication(requested, quotes);
    }

    private static (DateOnly, List<OfficialRateQuote>) ParseNbu(byte[] bytes, DateOnly requested)
    {
        using var json = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 8 });
        if (json.RootElement.ValueKind != JsonValueKind.Array) throw ExtendedInvalid();
        if (json.RootElement.GetArrayLength() == 0) throw ExtendedMissing();
        if (json.RootElement.GetArrayLength() > MaximumEntries) throw ExtendedInvalid();
        var quotes = new List<OfficialRateQuote>();
        foreach (var row in json.RootElement.EnumerateArray())
        {
            var dateText = RequiredString(row, "exchangedate");
            if (!DateOnly.TryParseExact(dateText, "dd.MM.yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var rowDate) ||
                rowDate != requested) throw ExtendedInvalid();
            var code = RequiredString(row, "cc");
            if (code == "UAH" || !RateRules.IsCurrencyCode(code) || IsExcludedNonMonetary(code)) continue;
            if (!row.TryGetProperty("rate", out var rateEl) || rateEl.ValueKind != JsonValueKind.Number) throw ExtendedInvalid();
            var numCode = row.TryGetProperty("r030", out var r030) && r030.TryGetInt32(out var r) && r is >= 0 and <= 999
                ? r.ToString("D3", CultureInfo.InvariantCulture) : "";
            var name = row.TryGetProperty("txt", out var txt) && txt.ValueKind == JsonValueKind.String ? txt.GetString()! : "";
            quotes.Add(new(code, RateRules.ParseOfficialDecimal(rateEl.GetRawText()), 1, numCode, numCode, name));
        }
        return RequirePublication(requested, quotes);
    }

    private static (DateOnly, List<OfficialRateQuote>) ParseTcmb(byte[] bytes, DateOnly requested)
    {
        var doc = LoadSafeXml(bytes);
        var root = doc.Root;
        if (root is null || root.Name.LocalName != "Tarih_Date") throw ExtendedInvalid();
        if (!DateOnly.TryParseExact((string?)root.Attribute("Tarih"), "dd.MM.yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ||
            date != requested) throw ExtendedInvalid();
        var bulletin = (string?)root.Attribute("Bulten_No") ?? "";
        var quotes = new List<OfficialRateQuote>();
        foreach (var item in root.Elements().Where(e => e.Name.LocalName == "Currency"))
        {
            var code = ((string?)item.Attribute("CurrencyCode") ?? "").Trim();
            var unitText = ChildValue(item, "Unit");
            var buyingText = ChildValue(item, "ForexBuying");
            var name = ChildValue(item, "CurrencyName") ?? "";
            if (string.IsNullOrEmpty(buyingText) || code == "TRY" || !RateRules.IsCurrencyCode(code) || IsExcludedNonMonetary(code)) continue;
            if (string.IsNullOrEmpty(unitText) || !long.TryParse(unitText, NumberStyles.None, CultureInfo.InvariantCulture, out var nominal))
                throw ExtendedInvalid();
            quotes.Add(new(code, RateRules.ParseOfficialDecimal(buyingText), nominal, bulletin, Name: name));
            if (quotes.Count > MaximumEntries) throw ExtendedInvalid();
        }
        return RequirePublication(requested, quotes);
    }

    private static (DateOnly, List<OfficialRateQuote>) ParseBoj(byte[] bytes, DateOnly requested)
    {
        using var parser = new TextFieldParser(new StringReader(StrictUtf8.GetString(bytes).TrimStart('\uFEFF')));
        parser.SetDelimiters(",");
        var statusOk = false;
        var target = requested.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        var quotes = new List<OfficialRateQuote>();
        while (parser.ReadFields() is { } row)
        {
            if (row.Length >= 2 && row[0] == "STATUS")
            {
                if (row[1] != "200") throw ExtendedInvalid();
                statusOk = true;
                continue;
            }
            if (row.Length >= 8 && row[0] == "FXERD04" && row[6] == target)
            {
                var val = row[7].Trim();
                if (val.Length == 0 || val.Equals("null", StringComparison.OrdinalIgnoreCase) || val == "ND")
                    throw ExtendedMissing();
                quotes.Add(new("USD", RateRules.ParseOfficialDecimal(val), 1, "FXERD04", Name: "US Dollar"));
                break;
            }
        }
        if (!statusOk) throw ExtendedInvalid();
        return RequirePublication(requested, quotes);
    }

    private static (DateOnly, List<OfficialRateQuote>) ParseCfets(byte[] bytes, DateOnly requested)
    {
        using var json = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 10 });
        var root = json.RootElement;
        if (root.GetProperty("head").GetProperty("rep_code").GetString() != "200") throw ExtendedInvalid();
        var heads = root.GetProperty("data").GetProperty("head").EnumerateArray().Select(e => e.GetString() ?? "").ToArray();
        var records = root.GetProperty("records");
        if (records.GetArrayLength() == 0) throw ExtendedMissing();
        JsonElement? matched = null;
        foreach (var rec in records.EnumerateArray())
        {
            if (ParseIso(RequiredString(rec, "date")) == requested) { matched = rec; break; }
        }
        if (matched is null) throw ExtendedMissing();
        var values = matched.Value.GetProperty("values").EnumerateArray().Select(e => e.GetString() ?? "").ToArray();
        if (values.Length != heads.Length) throw ExtendedInvalid();
        var quotes = new List<OfficialRateQuote>();
        for (var i = 0; i < heads.Length; i++)
        {
            var rawVal = values[i].Trim();
            if (rawVal.Length == 0) continue;
            var pair = heads[i].Split('/');
            if (pair.Length != 2) throw ExtendedInvalid();
            bool unitsPerRef;
            string token;
            if (pair[1] == "CNY") { unitsPerRef = false; token = pair[0]; }
            else if (pair[0] == "CNY") { unitsPerRef = true; token = pair[1]; }
            else continue;
            var digitCount = 0;
            while (digitCount < token.Length && token[digitCount] is >= '0' and <= '9') digitCount++;
            var nominal = digitCount == 0 ? 1L : long.Parse(token[..digitCount], NumberStyles.None, CultureInfo.InvariantCulture);
            var code = token[digitCount..];
            if (code == "CNY" || !RateRules.IsCurrencyCode(code) || IsExcludedNonMonetary(code)) continue;
            quotes.Add(new(code, RateRules.ParseOfficialDecimal(rawVal), nominal, heads[i], UnitsPerReference: unitsPerRef));
        }
        return RequirePublication(requested, quotes);
    }

    private static (DateOnly, List<OfficialRateQuote>) ParseNbk(byte[] bytes)
    {
        var doc = LoadSafeXml(bytes);
        var root = doc.Root;
        if (root is null || root.Name.LocalName != "rates") throw ExtendedInvalid();
        var dateText = ChildValue(root, "date");
        if (string.IsNullOrEmpty(dateText) || !DateOnly.TryParseExact(dateText, "dd.MM.yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            throw ExtendedInvalid();
        var quotes = new List<OfficialRateQuote>();
        foreach (var item in root.Elements().Where(e => e.Name.LocalName == "item"))
        {
            var code = ChildValue(item, "title");
            var val = ChildValue(item, "description");
            var quant = ChildValue(item, "quant");
            var name = ChildValue(item, "fullname") ?? "";
            if (code is null || code == "KZT" || !RateRules.IsCurrencyCode(code) || IsExcludedNonMonetary(code)) continue;
            if (string.IsNullOrEmpty(val) || string.IsNullOrEmpty(quant) || !long.TryParse(quant, NumberStyles.None, CultureInfo.InvariantCulture, out var nominal))
                throw ExtendedInvalid();
            quotes.Add(new(code, RateRules.ParseOfficialDecimal(val), nominal, Name: name));
            if (quotes.Count > MaximumEntries) throw ExtendedInvalid();
        }
        return RequirePublication(date, quotes);
    }

    private static (DateOnly, List<OfficialRateQuote>) ParseCba(byte[] bytes)
    {
        var doc = LoadSafeXml(bytes);
        var currentDateEl = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "CurrentDate");
        if (currentDateEl is null) throw ExtendedMissing();
        var text = currentDateEl.Value.Trim();
        if (text.Length < 10) throw ExtendedInvalid();
        var effective = ParseIso(text[..10]);
        var quotes = new List<OfficialRateQuote>();
        foreach (var item in doc.Descendants().Where(e => e.Name.LocalName == "ExchangeRate"))
        {
            var iso = ChildValue(item, "ISO");
            var amount = ChildValue(item, "Amount");
            var rate = ChildValue(item, "Rate");
            if (iso is null || iso == "AMD" || !RateRules.IsCurrencyCode(iso) || IsExcludedNonMonetary(iso)) continue;
            if (string.IsNullOrEmpty(amount) || string.IsNullOrEmpty(rate) || !long.TryParse(amount, NumberStyles.None, CultureInfo.InvariantCulture, out var nominal))
                throw ExtendedInvalid();
            quotes.Add(new(iso, RateRules.ParseOfficialDecimal(rate), nominal));
            if (quotes.Count > MaximumEntries) throw ExtendedInvalid();
        }
        return RequirePublication(effective, quotes);
    }

    private static (DateOnly, List<OfficialRateQuote>) ParseNbg(byte[] bytes, DateOnly requested)
    {
        using var json = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 10 });
        if (json.RootElement.ValueKind != JsonValueKind.Array || json.RootElement.GetArrayLength() == 0) throw ExtendedMissing();
        var item = json.RootElement[0];
        var dateText = RequiredString(item, "date");
        if (dateText.Length < 10 || ParseIso(dateText[..10]) != requested) throw ExtendedInvalid();
        var rows = item.GetProperty("currencies");
        if (rows.GetArrayLength() > MaximumEntries) throw ExtendedInvalid();
        var quotes = new List<OfficialRateQuote>();
        foreach (var row in rows.EnumerateArray())
        {
            var code = RequiredString(row, "code");
            if (code == "GEL" || !RateRules.IsCurrencyCode(code) || IsExcludedNonMonetary(code)) continue;
            var nominal = RequiredInteger(row, "quantity");
            if (!row.TryGetProperty("rate", out var rateEl) || rateEl.ValueKind != JsonValueKind.Number) throw ExtendedInvalid();
            var name = row.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString()! : "";
            quotes.Add(new(code, RateRules.ParseOfficialDecimal(rateEl.GetRawText()), nominal, Name: name));
        }
        return RequirePublication(requested, quotes);
    }

    private static (DateOnly, List<OfficialRateQuote>) ParseRba(byte[] bytes, DateOnly requested)
    {
        using var parser = new TextFieldParser(new StringReader(StrictUtf8.GetString(bytes).TrimStart('\uFEFF')));
        parser.SetDelimiters(",");
        _ = parser.ReadFields(); // F11.1 title banner
        var titles = parser.ReadFields() ?? throw ExtendedInvalid();
        var columns = new List<(int Index, string Code)>();
        for (var i = 1; i < titles.Length; i++)
        {
            var title = titles[i].Trim();
            if (title.Length == 7 && title.StartsWith("A$1=", StringComparison.Ordinal))
            {
                var code = title[4..];
                if (code != "AUD" && RateRules.IsCurrencyCode(code) && !IsExcludedNonMonetary(code))
                    columns.Add((i, code));
            }
        }
        if (columns.Count == 0) throw ExtendedInvalid();
        var target = requested.ToString("dd-MMM-yyyy", CultureInfo.InvariantCulture);
        var quotes = new List<OfficialRateQuote>();
        while (parser.ReadFields() is { } row)
        {
            if (row.Length == 0 || !string.Equals(row[0].Trim(), target, StringComparison.OrdinalIgnoreCase)) continue;
            foreach (var (index, code) in columns)
            {
                if (index >= row.Length) continue;
                var val = row[index].Trim();
                if (val.Length == 0) continue;
                quotes.Add(new(code, RateRules.ParseOfficialDecimal(val), 1, UnitsPerReference: true));
            }
            break;
        }
        return RequirePublication(requested, quotes);
    }

    private static (DateOnly, List<OfficialRateQuote>) ParseBoi(byte[] bytes, DateOnly requested)
    {
        using var parser = new TextFieldParser(new StringReader(StrictUtf8.GetString(bytes).TrimStart('\uFEFF')));
        parser.SetDelimiters(",");
        var header = parser.ReadFields() ?? throw ExtendedInvalid();
        var indexes = new[] { "SERIES_CODE", "FREQ", "BASE_CURRENCY", "COUNTER_CURRENCY", "UNIT_MEASURE", "DATA_TYPE", "UNIT_MULT", "TIME_PERIOD", "OBS_VALUE" }
            .Select(col => Array.IndexOf(header, col)).ToArray();
        if (indexes.Any(i => i < 0)) throw ExtendedInvalid();
        var quotes = new List<OfficialRateQuote>();
        while (parser.ReadFields() is { } row)
        {
            if (row.Length != header.Length) throw ExtendedInvalid();
            if (row[indexes[1]] != "D" || row[indexes[3]] != "ILS" || row[indexes[4]] != "ILS" || row[indexes[5]] != "OF00")
                continue;
            if (ParseIso(row[indexes[7]]) != requested) throw ExtendedInvalid();
            var code = row[indexes[2]];
            if (code == "ILS" || !RateRules.IsCurrencyCode(code) || IsExcludedNonMonetary(code)) continue;
            var val = row[indexes[8]].Trim();
            if (val.Length == 0) continue;
            var nominal = Pow10(int.Parse(row[indexes[6]], NumberStyles.None, CultureInfo.InvariantCulture));
            quotes.Add(new(code, RateRules.ParseOfficialDecimal(val), nominal, row[indexes[0]]));
            if (quotes.Count > MaximumEntries) throw ExtendedInvalid();
        }
        return RequirePublication(requested, quotes);
    }

    private static (DateOnly, List<OfficialRateQuote>) ParseCbu(byte[] bytes, DateOnly requested)
    {
        using var json = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 8 });
        if (json.RootElement.ValueKind != JsonValueKind.Array) throw ExtendedInvalid();
        if (json.RootElement.GetArrayLength() == 0) throw ExtendedMissing();
        if (json.RootElement.GetArrayLength() > MaximumEntries) throw ExtendedInvalid();
        var quotes = new List<OfficialRateQuote>();
        foreach (var row in json.RootElement.EnumerateArray())
        {
            var dateText = RequiredString(row, "Date");
            if (!DateOnly.TryParseExact(dateText, "dd.MM.yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var rowDate) ||
                rowDate != requested) throw ExtendedInvalid();
            var code = RequiredString(row, "Ccy");
            if (code == "UZS" || !RateRules.IsCurrencyCode(code) || IsExcludedNonMonetary(code)) continue;
            var nominal = long.Parse(RequiredString(row, "Nominal"), NumberStyles.None, CultureInfo.InvariantCulture);
            var rate = RateRules.ParseOfficialDecimal(RequiredString(row, "Rate"));
            var numCode = row.TryGetProperty("Code", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString()! : "";
            var name = row.TryGetProperty("CcyNm_EN", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString()! : "";
            var id = row.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.Number ? idEl.GetRawText() : "";
            quotes.Add(new(code, rate, nominal, id, numCode.Length == 3 && AsciiDigits(numCode) ? numCode : "", name));
        }
        return RequirePublication(requested, quotes);
    }

    private static (DateOnly, List<OfficialRateQuote>) ParseNbt(byte[] bytes, DateOnly requested) =>
        ParseValCursXml(bytes, "TJS", "yyyy-MM-dd", requested);

    private static (DateOnly, List<OfficialRateQuote>) ParseBnm(byte[] bytes, DateOnly requested) =>
        ParseValCursXml(bytes, "MDL", "dd.MM.yyyy", requested);

    private static (DateOnly, List<OfficialRateQuote>) ParseValCursXml(byte[] bytes, string reference, string dateFormat, DateOnly requested)
    {
        var doc = LoadSafeXml(bytes);
        var root = doc.Root;
        if (root is null || root.Name.LocalName != "ValCurs") throw ExtendedInvalid();
        if (!DateOnly.TryParseExact((string?)root.Attribute("Date"), dateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ||
            date != requested) throw ExtendedInvalid();
        var quotes = new List<OfficialRateQuote>();
        foreach (var item in root.Elements().Where(e => e.Name.LocalName == "Valute"))
        {
            var sourceId = (string?)item.Attribute("ID") ?? "";
            var code = ChildValue(item, "CharCode");
            var nom = ChildValue(item, "Nominal");
            var val = ChildValue(item, "Value");
            var numCode = ChildValue(item, "NumCode") ?? "";
            var name = ChildValue(item, "Name") ?? "";
            if (code is null || code == reference || !RateRules.IsCurrencyCode(code) || IsExcludedNonMonetary(code)) continue;
            if (string.IsNullOrEmpty(nom) || string.IsNullOrEmpty(val) || !long.TryParse(nom, NumberStyles.None, CultureInfo.InvariantCulture, out var nominal))
                throw ExtendedInvalid();
            quotes.Add(new(code, RateRules.ParseOfficialDecimal(val), nominal, sourceId,
                numCode.Length == 3 && AsciiDigits(numCode) ? numCode : "", name));
            if (quotes.Count > MaximumEntries) throw ExtendedInvalid();
        }
        return RequirePublication(date, quotes);
    }

    private static (DateOnly, List<OfficialRateQuote>) ParseCbar(byte[] bytes)
    {
        var doc = LoadSafeXml(bytes);
        var root = doc.Root;
        if (root is null || root.Name.LocalName != "ValCurs") throw ExtendedInvalid();
        if (!DateOnly.TryParseExact((string?)root.Attribute("Date"), "dd.MM.yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            throw ExtendedInvalid();
        var quotes = new List<OfficialRateQuote>();
        foreach (var group in root.Elements().Where(e => e.Name.LocalName == "ValType"))
        {
            var type = (string?)group.Attribute("Type") ?? "";
            if (!type.Contains("valyuta", StringComparison.OrdinalIgnoreCase) &&
                !type.Contains("currenc", StringComparison.OrdinalIgnoreCase))
                continue;
            foreach (var item in group.Elements().Where(e => e.Name.LocalName == "Valute"))
            {
                var code = ((string?)item.Attribute("Code") ?? "").Trim();
                var nom = ChildValue(item, "Nominal");
                var val = ChildValue(item, "Value");
                var name = ChildValue(item, "Name") ?? "";
                if (code == "AZN" || !RateRules.IsCurrencyCode(code) || IsExcludedNonMonetary(code)) continue;
                if (string.IsNullOrEmpty(nom) || string.IsNullOrEmpty(val) || !long.TryParse(nom, NumberStyles.None, CultureInfo.InvariantCulture, out var nominal))
                    throw ExtendedInvalid();
                quotes.Add(new(code, RateRules.ParseOfficialDecimal(val), nominal, Name: name));
                if (quotes.Count > MaximumEntries) throw ExtendedInvalid();
            }
        }
        return RequirePublication(date, quotes);
    }

    private static (DateOnly, List<OfficialRateQuote>) ParseBcra(byte[] bytes, DateOnly requested)
    {
        using var json = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 10 });
        var root = json.RootElement;
        if (!root.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Object) throw ExtendedInvalid();
        if (!results.TryGetProperty("fecha", out var fechaEl) || fechaEl.ValueKind != JsonValueKind.String) throw ExtendedMissing();
        if (ParseIso(fechaEl.GetString()!) != requested) throw ExtendedInvalid();
        var detalle = results.GetProperty("detalle");
        if (detalle.GetArrayLength() == 0) throw ExtendedMissing();
        if (detalle.GetArrayLength() > MaximumEntries) throw ExtendedInvalid();
        var quotes = new List<OfficialRateQuote>();
        foreach (var row in detalle.EnumerateArray())
        {
            var code = RequiredString(row, "codigoMoneda");
            if (code == "ARS" || !RateRules.IsCurrencyCode(code) || IsExcludedNonMonetary(code)) continue;
            if (!row.TryGetProperty("tipoCotizacion", out var cot) || cot.ValueKind != JsonValueKind.Number) continue;
            if (cot.TryGetDecimal(out var dec) && dec <= 0m) continue;
            var name = row.TryGetProperty("descripcion", out var d) && d.ValueKind == JsonValueKind.String ? d.GetString()! : "";
            quotes.Add(new(code, RateRules.ParseOfficialDecimal(cot.GetRawText()), 1, Name: name));
        }
        return RequirePublication(requested, quotes);
    }

    private static (DateOnly, List<OfficialRateQuote>) ParseNbrm(byte[] bytes, DateOnly requested)
    {
        using var json = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 8 });
        if (json.RootElement.ValueKind != JsonValueKind.Array) throw ExtendedInvalid();
        if (json.RootElement.GetArrayLength() == 0) throw ExtendedMissing();
        if (json.RootElement.GetArrayLength() > MaximumEntries) throw ExtendedInvalid();
        var quotes = new List<OfficialRateQuote>();
        foreach (var row in json.RootElement.EnumerateArray())
        {
            var datum = RequiredString(row, "datum");
            if (datum.Length < 10 || ParseIso(datum[..10]) != requested) throw ExtendedInvalid();
            var code = RequiredString(row, "oznaka");
            if (code == "MKD" || !RateRules.IsCurrencyCode(code) || IsExcludedNonMonetary(code)) continue;
            var nominal = RequiredInteger(row, "nomin");
            if (!row.TryGetProperty("sreden", out var mid) || mid.ValueKind != JsonValueKind.Number) throw ExtendedInvalid();
            var numCode = row.TryGetProperty("valuta", out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
            var name = row.TryGetProperty("nazivAng", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString()! : "";
            quotes.Add(new(code, RateRules.ParseOfficialDecimal(mid.GetRawText()), nominal,
                NumericCode: numCode.Length == 3 && AsciiDigits(numCode) ? numCode : "", Name: name));
        }
        return RequirePublication(requested, quotes);
    }

    private static (DateOnly, List<OfficialRateQuote>) ParseNrb(byte[] bytes, DateOnly requested)
    {
        using var json = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 12 });
        var payload = json.RootElement.GetProperty("data").GetProperty("payload");
        if (payload.GetArrayLength() == 0) throw ExtendedMissing();
        var day = payload[0];
        if (ParseIso(RequiredString(day, "date")) != requested) throw ExtendedInvalid();
        var rates = day.GetProperty("rates");
        if (rates.GetArrayLength() > MaximumEntries) throw ExtendedInvalid();
        var quotes = new List<OfficialRateQuote>();
        foreach (var row in rates.EnumerateArray())
        {
            var cur = row.GetProperty("currency");
            var code = RequiredString(cur, "iso3");
            if (code == "NPR" || !RateRules.IsCurrencyCode(code) || IsExcludedNonMonetary(code)) continue;
            var nominal = RequiredInteger(cur, "unit");
            var sellText = RequiredString(row, "sell");
            var name = cur.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString()! : "";
            quotes.Add(new(code, RateRules.ParseOfficialDecimal(sellText), nominal, Name: name));
        }
        return RequirePublication(requested, quotes);
    }

    private static (DateOnly, List<OfficialRateQuote>) ParseCbbh(byte[] bytes, DateOnly requested)
    {
        using var json = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 10 });
        var root = json.RootElement;
        var dateText = RequiredString(root, "Date");
        if (dateText.Length < 10 || ParseIso(dateText[..10]) != requested) throw ExtendedInvalid();
        var items = root.GetProperty("CurrencyExchangeItems");
        if (items.GetArrayLength() == 0) throw ExtendedMissing();
        if (items.GetArrayLength() > MaximumEntries) throw ExtendedInvalid();
        var quotes = new List<OfficialRateQuote>();
        foreach (var row in items.EnumerateArray())
        {
            var code = RequiredString(row, "AlphaCode");
            if (code == "BAM" || !RateRules.IsCurrencyCode(code) || IsExcludedNonMonetary(code)) continue;
            var nominal = long.Parse(RequiredString(row, "Units"), NumberStyles.None, CultureInfo.InvariantCulture);
            var middle = RateRules.ParseOfficialDecimal(RequiredString(row, "Middle"));
            var numCode = row.TryGetProperty("NumCode", out var nc) && nc.ValueKind == JsonValueKind.String ? nc.GetString()! : "";
            var country = row.TryGetProperty("Country", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString()! : "";
            quotes.Add(new(code, middle, nominal, NumericCode: numCode.Length == 3 && AsciiDigits(numCode) ? numCode : "", Name: country));
        }
        return RequirePublication(requested, quotes);
    }

    private static (DateOnly, List<OfficialRateQuote>) ParseInforeuro(byte[] bytes, DateOnly requested)
    {
        using var json = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 8 });
        if (json.RootElement.ValueKind != JsonValueKind.Array) throw ExtendedInvalid();
        if (json.RootElement.GetArrayLength() == 0) throw ExtendedMissing();
        var effective = new DateOnly(requested.Year, requested.Month, 1);
        var byCode = new Dictionary<string, OfficialRateQuote>(StringComparer.Ordinal);
        foreach (var row in json.RootElement.EnumerateArray())
        {
            if (!row.TryGetProperty("isoA3Code", out var codeEl) || codeEl.ValueKind != JsonValueKind.String) continue;
            var code = codeEl.GetString()!;
            if (code == "EUR" || !RateRules.IsCurrencyCode(code) || IsExcludedNonMonetary(code)) continue;
            if (CurrencyHistory.GetIntroductionDate(code) is { } introduced && effective < introduced) continue;
            if (!row.TryGetProperty("value", out var valEl) || valEl.ValueKind != JsonValueKind.Number) continue;
            var rate = RateRules.ParseOfficialDecimal(valEl.GetRawText());
            if (byCode.TryGetValue(code, out var existing))
            {
                if (existing.OfficialValue != rate) throw ExtendedInvalid();
                continue;
            }
            var name = row.TryGetProperty("currency", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString()! : "";
            byCode.Add(code, new(code, rate, 1, Name: name, UnitsPerReference: true));
            if (byCode.Count > MaximumEntries) throw ExtendedInvalid();
        }
        return RequirePublication(effective, byCode.Values.ToList());
    }
}
