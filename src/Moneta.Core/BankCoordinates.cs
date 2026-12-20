namespace Moneta.Core;

public sealed record BankCoordinates(string? Iban = null, string? Bic = null, string? NationalAccount = null,
    string? BankCode = null, string? BranchCode = null, string? RibKey = null, string? BankAddress = null,
    string? NationalIdentifier = null)
{
    private static readonly Lazy<Dictionary<string, string>> Formats = new(LoadFormats);

    public static BankCoordinates? Normalize(BankCoordinates? input)
    {
        if (input is null) return null;
        var iban = Compact(input.Iban);
        var bic = Compact(input.Bic);
        if (iban is not null && !IsValidIban(iban)) throw new ArgumentException(L.Get("BankCoordinates.InvalidIban"));
        if (bic is not null && !IsValidBic(bic)) throw new ArgumentException(L.Get("BankCoordinates.InvalidBic"));
        var result = new BankCoordinates(iban, bic, Clean(input.NationalAccount), Clean(input.BankCode), Clean(input.BranchCode),
            Clean(input.RibKey), Clean(input.BankAddress, 360), Clean(input.NationalIdentifier));
        return result == new BankCoordinates() ? null : result;
    }

    public static bool IsValidIban(string value)
    {
        var text = Compact(value);
        if (text is null || text.Length is < 15 or > 34 || !Digit(text[2]) || !Digit(text[3]) ||
            !Formats.Value.TryGetValue(text[..2], out var spec) || !MatchesBban(text.AsSpan(4), spec)) return false;
        var remainder = 0;
        for (var index = 0; index < text.Length; index++)
        {
            var character = text[(index + 4) % text.Length];
            remainder = Digit(character) ? (remainder * 10 + character - '0') % 97 :
                (remainder * 100 + character - 'A' + 10) % 97;
        }
        return remainder == 1;
    }

    public static bool IsValidBic(string value)
    {
        var text = Compact(value);
        return text is { Length: 8 or 11 } && text.Take(4).All(AlphaNumeric) &&
            text.Skip(4).Take(2).All(Letter) && text.Skip(6).All(AlphaNumeric);
    }

    private static bool MatchesBban(ReadOnlySpan<char> value, string spec)
    {
        var offset = 0;
        foreach (var character in spec)
        {
            if (offset >= value.Length || !(character switch
            {
                'n' => Digit(value[offset]),
                'a' => Letter(value[offset]),
                'c' => AlphaNumeric(value[offset]),
                _ => false
            })) return false;
            offset++;
        }
        return offset == value.Length;
    }

    private static Dictionary<string, string> LoadFormats()
    {
        using var source = typeof(BankCoordinates).Assembly.GetManifestResourceStream("Moneta.Core.iban-formats.tsv")!;
        using var reader = new StreamReader(source);
        var formats = new Dictionary<string, string>(StringComparer.Ordinal);
        while (reader.ReadLine() is { } line)
        {
            if (line.Length == 0 || line[0] == '#') continue;
            var pieces = line.Split('\t');
            var shape = string.Concat(System.Text.RegularExpressions.Regex.Matches(pieces[1], @"(\d+)!(\w)")
                .Select(match => new string(match.Groups[2].Value[0], int.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture))));
            formats.Add(pieces[0], shape);
        }
        return formats;
    }

    private static bool Digit(char character) => character is >= '0' and <= '9';
    private static bool Letter(char character) => character is >= 'A' and <= 'Z';
    private static bool AlphaNumeric(char character) => Digit(character) || Letter(character);
    private static string? Compact(string? value) => Clean(value) is { } text
        ? string.Concat(text.Where(character => !char.IsWhiteSpace(character))).ToUpperInvariant() : null;

    private static string? Clean(string? value, int maximum = 120)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var text = value.Trim();
        if (text.Length > maximum || text.Any(character => char.IsControl(character) && character is not ('\r' or '\n' or '\t')))
            throw new ArgumentException(L.Get("BankCoordinates.InvalidField"));
        return text;
    }
}
