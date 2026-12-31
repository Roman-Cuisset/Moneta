using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Moneta.Core;

public enum ExtraFieldKind { Text, Number, Date, Boolean }

public sealed record ExtraFieldDefinition(Guid Id, string Name, ExtraFieldKind Kind, string? Formula = null);

public static class ExtraFields
{
    public const int MaxDefinitions = 32;
    public const int MaxTextLength = 200;
    public const int MaxEncodedLength = 48_000;

    public static void ValidateDefinitions(IReadOnlyList<ExtraFieldDefinition> definitions)
        => ValidateDefinitions(definitions, baseline: null, allowAllLegacyDivisors: false);

    internal static void ValidateDefinitions(IReadOnlyList<ExtraFieldDefinition> definitions, bool allowAllLegacyDivisors)
        => ValidateDefinitions(definitions, baseline: null, allowAllLegacyDivisors);

    internal static void ValidateDefinitions(IReadOnlyList<ExtraFieldDefinition> definitions, IReadOnlyList<ExtraFieldDefinition>? baseline, bool allowAllLegacyDivisors = false)
    {
        if (definitions.Count > MaxDefinitions) throw Invalid();
        var names = new HashSet<string>(StringComparer.Ordinal);
        var ids = new HashSet<Guid>();
        foreach (var definition in definitions)
            if (definition is null || definition.Id == Guid.Empty || !ids.Add(definition.Id) ||
                !Enum.IsDefined(definition.Kind) || string.IsNullOrWhiteSpace(definition.Name) ||
                definition.Name.Length > 120 || definition.Name.Any(char.IsControl) ||
                definition.Name != FinancialRules.CleanName(definition.Name) ||
                !names.Add(FinancialRules.NameKey(definition.Name)) ||
                definition.Formula is not null && definition.Kind != ExtraFieldKind.Number)
                throw Invalid();
        if (definitions.Any(item => item.Formula is not null))
            ValidateFormulas(definitions, baseline, allowAllLegacyDivisors);
    }

    private static void ValidateFormulas(IReadOnlyList<ExtraFieldDefinition> definitions, IReadOnlyList<ExtraFieldDefinition>? baseline, bool allowAllLegacyDivisors)
    {
        var fields = definitions.ToDictionary(item => item.Id);
        HashSet<Guid>? legacyAllowed = null;
        if (!allowAllLegacyDivisors && baseline is { Count: > 0 })
        {
            legacyAllowed = [];
            foreach (var previous in baseline)
                if (previous.Formula is not null && fields.TryGetValue(previous.Id, out var current) &&
                    current.Kind == previous.Kind && string.Equals(current.Formula, previous.Formula, StringComparison.Ordinal))
                    legacyAllowed.Add(previous.Id);
        }
        var active = new HashSet<Guid>();
        var validated = new HashSet<Guid>();
        void Visit(ExtraFieldDefinition item)
        {
            if (item.Formula is null || validated.Contains(item.Id)) return;
            if (!active.Add(item.Id)) throw ReferenceError();
            var allowLegacy = allowAllLegacyDivisors || legacyAllowed?.Contains(item.Id) == true;
            _ = FinancialCalculator.EvaluateField(item.Formula, token =>
            {
                if (token != "amount") Visit(ResolveNumber(fields, token));
                return 0;
            }, validateOnly: true, allowLegacyDivisors: allowLegacy);
            active.Remove(item.Id);
            validated.Add(item.Id);
        }
        foreach (var item in definitions) Visit(item);
    }

    public static string? Calculate(IReadOnlyList<ExtraFieldDefinition> definitions, string? encoded, decimal signedAmount)
    {
        if (!definitions.Any(item => item.Formula is not null)) return encoded;
        var fields = definitions.ToDictionary(item => item.Id);
        ValidateValues(encoded, definitions.ToDictionary(item => item.Id, item => item.Kind));
        var values = new Dictionary<Guid, string>(Decode(encoded));
        var active = new HashSet<Guid>();
        var finished = new HashSet<Guid>();
        var missing = new HashSet<Guid>();
        decimal Evaluate(ExtraFieldDefinition item)
        {
            if (item.Formula is null || finished.Contains(item.Id))
                return values.TryGetValue(item.Id, out var existing)
                    ? decimal.Parse(existing, CultureInfo.InvariantCulture) : throw new MissingFieldValue();
            if (missing.Contains(item.Id)) throw new MissingFieldValue();
            if (!active.Add(item.Id)) throw ReferenceError();
            try
            {
                var value = FinancialCalculator.EvaluateField(item.Formula,
                    token => token == "amount" ? signedAmount : Evaluate(ResolveNumber(fields, token)));
                values[item.Id] = value.ToString("0.############################", CultureInfo.InvariantCulture);
                finished.Add(item.Id);
                return value;
            }
            catch (MissingFieldValue)
            {
                values.Remove(item.Id);
                missing.Add(item.Id);
                throw;
            }
            finally { active.Remove(item.Id); }
        }
        foreach (var item in definitions.Where(item => item.Formula is not null))
            try { _ = Evaluate(item); }
            catch (MissingFieldValue) { }
        return Encode(values);
    }

    private static ExtraFieldDefinition ResolveNumber(IReadOnlyDictionary<Guid, ExtraFieldDefinition> fields, string token) =>
        Guid.TryParseExact(token, "D", out var id) && fields.TryGetValue(id, out var field) && field.Kind == ExtraFieldKind.Number
            ? field : throw ReferenceError();

    private static ArgumentException ReferenceError() => new(L.Get("ExtraFields.Reference"));
    private sealed class MissingFieldValue : Exception;

    public static string? Encode(IEnumerable<KeyValuePair<Guid, string>> values)
    {
        var map = new SortedDictionary<Guid, string>();
        foreach (var (id, value) in values)
            if (id == Guid.Empty || value is null || !map.TryAdd(id, value) || map.Count > MaxDefinitions)
                throw Invalid();
        if (map.Count == 0) return null;
        var result = JsonSerializer.Serialize(map);
        return result.Length <= MaxEncodedLength ? result : throw Invalid();
    }

    public static IReadOnlyDictionary<Guid, string> Decode(string? encoded)
    {
        if (encoded is null) return new Dictionary<Guid, string>();
        if (encoded.Length > MaxEncodedLength) throw Invalid();
        try
        {
            using var json = JsonDocument.Parse(encoded, new JsonDocumentOptions { MaxDepth = 2 });
            if (json.RootElement.ValueKind != JsonValueKind.Object) throw Invalid();
            var values = new Dictionary<Guid, string>();
            foreach (var entry in json.RootElement.EnumerateObject())
                if (!Guid.TryParseExact(entry.Name, "D", out var id) || id == Guid.Empty ||
                    entry.Value.ValueKind != JsonValueKind.String || !values.TryAdd(id, entry.Value.GetString()!) ||
                    values.Count > MaxDefinitions)
                    throw Invalid();
            if (Encode(values) != encoded) throw Invalid();
            return values;
        }
        catch (JsonException) { throw Invalid(); }
    }

    [ThreadStatic]
    private static ArrayBufferWriter<byte>? _validationWriterBuffer;

    public static void ValidateValues(string? encoded, IReadOnlyDictionary<Guid, ExtraFieldKind> definitions)
    {
        if (encoded is null) return;
        if (encoded.Length == 0 || encoded.Length > MaxEncodedLength) throw Invalid();
        var utf8Length = Encoding.UTF8.GetByteCount(encoded);
        byte[]? rentedInput = null;
        Span<byte> inputUtf8 = utf8Length <= 1024 ? stackalloc byte[utf8Length] : (rentedInput = ArrayPool<byte>.Shared.Rent(utf8Length));
        var output = _validationWriterBuffer ??= new ArrayBufferWriter<byte>(512);
        output.ResetWrittenCount();
        try
        {
            var writtenInput = Encoding.UTF8.GetBytes(encoded.AsSpan(), inputUtf8);
            var reader = new Utf8JsonReader(inputUtf8[..writtenInput], new JsonReaderOptions { MaxDepth = 2 });
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject) throw Invalid();
            using var writer = new Utf8JsonWriter(output);
            writer.WriteStartObject();
            var count = 0;
            Guid previous = default;
            Span<char> canonicalKey = stackalloc char[36];
            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndObject) break;
                if (reader.TokenType != JsonTokenType.PropertyName) throw Invalid();
                var keyText = reader.GetString();
                if (keyText is null || !Guid.TryParseExact(keyText, "D", out var id) || id == Guid.Empty ||
                    !id.TryFormat(canonicalKey, out var keyLen, "D") || !keyText.AsSpan().SequenceEqual(canonicalKey[..keyLen]))
                    throw Invalid();
                if (count > 0 && id.CompareTo(previous) <= 0) throw Invalid();
                if (++count > MaxDefinitions) throw Invalid();
                previous = id;
                if (!reader.Read() || reader.TokenType != JsonTokenType.String) throw Invalid();
                var value = reader.GetString()!;
                if (!definitions.TryGetValue(id, out var kind) || !IsCanonicalInvariant(kind, value))
                    throw Invalid();
                writer.WriteString(keyText, value);
            }
            if (count == 0 || reader.Read()) throw Invalid();
            writer.WriteEndObject();
            writer.Flush();
            if (!output.WrittenSpan.SequenceEqual(inputUtf8[..writtenInput])) throw Invalid();
        }
        catch (JsonException) { throw Invalid(); }
        finally
        {
            if (output.Capacity > 65536) _validationWriterBuffer = null;
            else output.ResetWrittenCount();
            if (rentedInput is not null) ArrayPool<byte>.Shared.Return(rentedInput);
        }
    }

    private static bool IsCanonicalInvariant(ExtraFieldKind kind, string value)
    {
        switch (kind)
        {
            case ExtraFieldKind.Text:
                return value.Length <= MaxTextLength && !value.Contains('\0');
            case ExtraFieldKind.Boolean:
                return value is "true" or "false";
            case ExtraFieldKind.Date:
            {
                if (!DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                    return false;
                Span<char> buffer = stackalloc char[10];
                return date.TryFormat(buffer, out var len, "yyyy-MM-dd", CultureInfo.InvariantCulture) &&
                       value.AsSpan().SequenceEqual(buffer[..len]);
            }
            case ExtraFieldKind.Number:
            {
                if (!decimal.TryParse(value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                        CultureInfo.InvariantCulture, out var number))
                    return false;
                Span<char> buffer = stackalloc char[64];
                return number.TryFormat(buffer, out var len, "0.############################", CultureInfo.InvariantCulture) &&
                       value.AsSpan().SequenceEqual(buffer[..len]);
            }
            default:
                return false;
        }
    }

    public static string Canonicalize(ExtraFieldKind kind, string value, CultureInfo culture) => kind switch
    {
        ExtraFieldKind.Text when value.Length <= MaxTextLength && !value.Contains('\0') => value,
        ExtraFieldKind.Number when decimal.TryParse(value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
            culture, out var number) && number.ToString("0.############################", culture) == NormalizeNumber(value, culture)
            => number.ToString("0.############################", CultureInfo.InvariantCulture),
        ExtraFieldKind.Date when DateOnly.TryParseExact(value, culture.DateTimeFormat.ShortDatePattern, culture, DateTimeStyles.None, out var date) ||
            DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date)
            => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        ExtraFieldKind.Boolean when value is "true" or "false" => value,
        _ => throw Invalid()
    };

    public static string FormatValue(ExtraFieldKind kind, string value, CultureInfo culture) => kind switch
    {
        ExtraFieldKind.Date => DateOnly.ParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture).ToString("d", culture),
        ExtraFieldKind.Number => decimal.Parse(value, CultureInfo.InvariantCulture).ToString("0.############################", culture),
        ExtraFieldKind.Boolean => L.Get(value == "true" ? "Dialog.Yes" : "Dialog.No").Replace("_", ""),
        _ => value
    };

    private static string NormalizeNumber(string value, CultureInfo culture)
    {
        var format = culture.NumberFormat;
        var negative = value.StartsWith(format.NegativeSign, StringComparison.Ordinal);
        var sign = negative ? format.NegativeSign : "";
        if (negative) value = value[format.NegativeSign.Length..];
        else if (value.StartsWith(format.PositiveSign, StringComparison.Ordinal)) value = value[format.PositiveSign.Length..];
        var separator = value.IndexOf(format.NumberDecimalSeparator, StringComparison.Ordinal);
        var integer = (separator < 0 ? value : value[..separator]).TrimStart('0');
        var fraction = separator < 0 ? "" : value[(separator + format.NumberDecimalSeparator.Length)..].TrimEnd('0');
        if (integer.Length == 0 && fraction.Length == 0) return "0";
        return sign + (integer.Length == 0 ? "0" : integer) +
            (fraction.Length == 0 ? "" : format.NumberDecimalSeparator + fraction);
    }

    private static ArgumentException Invalid() => new(L.Get("ExtraFields.Invalid"));
}
