using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.VisualBasic.FileIO;
using Moneta.Core;
using Moneta.Core.Imports;

namespace Moneta.Infrastructure.Imports;

public static partial class BankStatementReader
{
    public const int MaximumBytes = 32 * 1024 * 1024;
    public const int MaximumRows = 100_000;
    private static readonly UTF8Encoding Utf8 = new(false, true);

    static BankStatementReader() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    public static BankImportStatement Read(string path, BankImportOptions options, CancellationToken token = default)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length is 0 or > MaximumBytes) throw Invalid("FileSize");
        var bytes = new byte[checked((int)stream.Length)];
        stream.ReadExactly(bytes);
        if (stream.ReadByte() != -1) throw Invalid("FileSize");
        return Read(bytes, options, token);
    }

    public static BankImportStatement Read(ReadOnlyMemory<byte> bytes, BankImportOptions options, CancellationToken token = default)
    {
        options.Validate();
        token.ThrowIfCancellationRequested();
        if (bytes.Length is 0 or > MaximumBytes) throw Invalid("FileSize");
        var text = Decode(bytes.Span, options.Encoding, options.Format).TrimStart('\uFEFF');
        if (text.Contains('\0')) throw Invalid("BadText");
        var (accounts, rows) = options.Format switch
        {
            BankImportFormat.Csv => ParseCsv(text, options, token),
            BankImportFormat.Qif => ParseQif(text, options, token),
            BankImportFormat.Ofx => ParseOfx(text, token),
            _ => throw Invalid("OptionsInvalid")
        };
        if (rows.Count == 0) throw Invalid("NoRows");
        return new(options.Format, Convert.ToHexString(SHA256.HashData(bytes.Span)), accounts.AsReadOnly(), rows.AsReadOnly());
    }

    private static string Decode(ReadOnlySpan<byte> bytes, ImportEncoding encoding, BankImportFormat format)
    {
        if (encoding == ImportEncoding.Automatic && bytes.Length >= 2 &&
            (bytes[..2].SequenceEqual(new byte[] { 0xff, 0xfe }) || bytes[..2].SequenceEqual(new byte[] { 0xfe, 0xff })))
            return new UnicodeEncoding(bytes[0] == 0xfe, true, true).GetString(bytes);
        if (encoding == ImportEncoding.Automatic && format == BankImportFormat.Ofx)
        {
            var header = Encoding.ASCII.GetString(bytes[..Math.Min(bytes.Length, 512)]);
            if (header.Contains("CHARSET:1251", StringComparison.OrdinalIgnoreCase) || header.Contains("windows-1251", StringComparison.OrdinalIgnoreCase))
                encoding = ImportEncoding.Windows1251;
            else if (header.Contains("CHARSET:1252", StringComparison.OrdinalIgnoreCase) || header.Contains("windows-1252", StringComparison.OrdinalIgnoreCase))
                encoding = ImportEncoding.Windows1252;
        }
        try
        {
            return (encoding switch
            {
                ImportEncoding.Windows1251 => Encoding.GetEncoding(1251, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback),
                ImportEncoding.Windows1252 => Encoding.GetEncoding(1252, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback),
                _ => Utf8
            }).GetString(bytes);
        }
        catch (DecoderFallbackException) when (encoding == ImportEncoding.Automatic)
        {
            return Encoding.GetEncoding(1252, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback).GetString(bytes);
        }
    }

    private static (List<BankImportAccount>, List<BankImportRow>) ParseCsv(string text, BankImportOptions options, CancellationToken token)
    {
        var separator = options.Separator.Length > 0 ? options.Separator : DetectSeparator(text);
        using var parser = CsvParser(text, separator);
        var columns = options.Mapping;
        var rows = new List<BankImportRow>();
        var accounts = new Dictionary<string, BankImportAccount>(StringComparer.Ordinal);
        if (options.Header)
        {
            try { _ = parser.ReadFields(); }
            catch (MalformedLineException error) { throw new FormatException(L.Get("BankImport.CsvInvalid"), error); }
        }
        while (!parser.EndOfData)
        {
            token.ThrowIfCancellationRequested();
            var line = checked((int)parser.LineNumber);
            string key = "";
            try
            {
                var fields = parser.ReadFields() ?? [];
                if (fields.Length > 512) throw Invalid("BadText");
                string Cell(int index) => index == 0 ? "" : index <= fields.Length ? fields[index - 1].Trim() : throw Invalid("ColumnMissing");
                key = Cell(columns.Account);
                if (key.Length > 200) throw Invalid("BadText");
                accounts.TryAdd(key, new(key, key.Length == 0 ? "CSV" : key, null));
                var currency = Code(Cell(columns.Currency));
                var date = ParseDate(Cell(columns.Date), options.DateFormat);
                var amount = columns.Amount > 0 ? Amount(Cell(columns.Amount), options.DecimalSeparator)
                    : DebitCredit(Cell(columns.Debit), Cell(columns.Credit), options.DecimalSeparator);
                var payee = Cell(columns.Payee);
                var reference = Cell(columns.BankReference);
                var draft = Draft(date, amount, Cell(columns.Label), payee, Cell(columns.Category),
                    Cell(columns.Subcategory), Cell(columns.Payment), Cell(columns.Comment), reference);
                rows.Add(new(line, key, currency, draft, BankReference: Blank(reference)));
            }
            catch (Exception error) when (error is MalformedLineException or FormatException or ArgumentException or OverflowException)
            {
                rows.Add(new(line, key, null, null, Issue: error is MalformedLineException ? L.Get("BankImport.CsvInvalid") : error.Message));
            }
            Limit(rows.Count);
        }
        return (accounts.Values.ToList(), rows);
    }

    private static TextFieldParser CsvParser(string text, string separator)
    {
        var parser = new TextFieldParser(new StringReader(text)) { TrimWhiteSpace = false, HasFieldsEnclosedInQuotes = true };
        parser.SetDelimiters(separator);
        return parser;
    }

    private static string DetectSeparator(string text)
    {
        var scores = new List<(string Separator, int Score)>();
        foreach (var separator in new[] { ",", ";", "\t" })
        {
            using var parser = CsvParser(text, separator);
            var sizes = new List<int>();
            try
            {
                for (var index = 0; index < 8 && !parser.EndOfData; index++) sizes.Add(parser.ReadFields()?.Length ?? 0);
                if (sizes.Count > 0 && sizes[0] > 1 && sizes.All(size => size == sizes[0]))
                    scores.Add((separator, sizes[0]));
            }
            catch (MalformedLineException) { }
        }
        var best = scores.OrderByDescending(item => item.Score).ToArray();
        if (best.Length == 0 || best.Length > 1 && best[0].Score == best[1].Score) throw Invalid("Separator");
        return best[0].Separator;
    }

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string? Code(string? value)
    {
        var code = Blank(value)?.ToUpperInvariant();
        if (code is not null && (code.Length != 3 || code.Any(character => character is < 'A' or > 'Z'))) throw Invalid("Currency");
        return code;
    }

    private static TransactionDraft Draft(DateOnly date, decimal signed, string? label, string? payee = null,
        string? category = null, string? subcategory = null, string? payment = null, string? comment = null, string? reference = null)
    {
        if (signed == 0) throw Invalid("Amount");
        var name = Blank(label) ?? Blank(payee) ?? throw Invalid("Label");
        var notes = string.Join("\n", new[] { Blank(comment), Blank(reference) }.OfType<string>());
        return new(date, Math.Abs(signed), signed < 0 ? TransactionDirection.Debit : TransactionDirection.Credit,
            name, Blank(payee), Blank(category), Blank(subcategory), Blank(payment), notes);
    }

    private static DateOnly ParseDate(string text, string format) => DateOnly.TryParseExact(text, format, CultureInfo.InvariantCulture,
        DateTimeStyles.None, out var date) && date != default ? date : throw Invalid("Date");

    private static decimal DebitCredit(string debit, string credit, string separator)
    {
        var outgoing = debit.Length == 0 ? 0 : Amount(debit, separator);
        var incoming = credit.Length == 0 ? 0 : Amount(credit, separator);
        if (outgoing < 0) outgoing = Math.Abs(outgoing);
        if (incoming < 0 || (outgoing == 0) == (incoming == 0)) throw Invalid("Amount");
        return incoming - outgoing;
    }

    private static decimal Amount(string text, string separator)
    {
        var span = text.AsSpan().Trim();
        if (span.IsEmpty || span.Length > 48) throw Invalid("Amount");
        var negative = false;
        if (span[0] is '+' or '-')
        {
            negative = span[0] == '-';
            span = span[1..].TrimStart();
        }
        if (span.IsEmpty) throw Invalid("Amount");

        var decChar = separator[0];
        var oppChar = decChar == ',' ? '.' : ',';
        var decIndex = span.IndexOf(decChar);
        if (decIndex >= 0 && span[(decIndex + 1)..].IndexOf(decChar) >= 0) throw Invalid("Amount");
        var intSpan = decIndex >= 0 ? span[..decIndex] : span;
        var fracSpan = decIndex >= 0 ? span[(decIndex + 1)..] : ReadOnlySpan<char>.Empty;
        if (intSpan.IsEmpty || (decIndex >= 0 && fracSpan.IsEmpty)) throw Invalid("Amount");

        var intDigits = new StringBuilder(intSpan.Length);
        var groupChar = '\0';
        var groupLen = 0;
        for (var i = 0; i < intSpan.Length; i++)
        {
            var c = intSpan[i];
            if (char.IsAsciiDigit(c))
            {
                intDigits.Append(c);
                groupLen++;
                continue;
            }
            var kind = c is ' ' or '\u00A0' or '\u202F' ? ' ' : c;
            if ((kind != ' ' && kind != oppChar) ||
                (groupChar == '\0' ? groupLen is < 1 or > 3 || intSpan[0] == '0' : groupChar != kind || groupLen != 3))
                throw Invalid("Amount");
            groupChar = kind;
            groupLen = 0;
        }
        if (groupLen == 0 || (groupChar != '\0' && groupLen != 3)) throw Invalid("Amount");

        foreach (var c in fracSpan)
            if (!char.IsAsciiDigit(c)) throw Invalid("Amount");

        var integer = intDigits.ToString().TrimStart('0');
        var fraction = fracSpan.ToString().TrimEnd('0');
        var exact = (integer.Length == 0 ? "0" : integer) + (fraction.Length == 0 ? "" : "." + fraction);
        var signedExact = negative ? "-" + exact : exact;
        if (!decimal.TryParse(signedExact, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount))
            throw Invalid("Amount");
        if (exact != Math.Abs(amount).ToString("0.############################", CultureInfo.InvariantCulture))
            throw Invalid("Amount");
        return amount;
    }

    private static void Limit(int count)
    {
        if (count > MaximumRows) throw Invalid("TooManyRows");
    }

    private static FormatException Invalid(string key) => new(L.Get("BankImport." + key));
}
