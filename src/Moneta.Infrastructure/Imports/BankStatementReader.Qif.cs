using System.Globalization;
using Moneta.Core;
using Moneta.Core.Imports;

namespace Moneta.Infrastructure.Imports;

public static partial class BankStatementReader
{
    private static (List<BankImportAccount>, List<BankImportRow>) ParseQif(string text, BankImportOptions options, CancellationToken token)
    {
        using var reader = new StringReader(text);
        var accounts = new Dictionary<string, BankImportAccount>(StringComparer.Ordinal);
        var rows = new List<BankImportRow>();
        var fields = new List<string>();
        var account = "";
        var section = "";
        var number = 0;
        var start = 1;
        while (reader.ReadLine() is { } line)
        {
            token.ThrowIfCancellationRequested();
            number++;
            if (string.IsNullOrWhiteSpace(line)) continue;
            if (line.Length > 8192) throw Invalid("BadText");
            if (line[0] == '!')
            {
                if (fields.Count > 0) throw Invalid("Truncated");
                section = line.Trim();
                continue;
            }
            if (line.Trim() != "^")
            {
                if (fields.Count == 0) start = number;
                fields.Add(line);
                if (fields.Count > 512) throw Invalid("BadText");
                continue;
            }
            if (section.Equals("!Account", StringComparison.OrdinalIgnoreCase))
            {
                account = Field(fields, 'N') ?? throw Invalid("Account");
                if (account.Length > 200) throw Invalid("Account");
                accounts.TryAdd(account, new(account, account, null));
            }
            else if (IsBankSection(section))
            {
                accounts.TryAdd(account, new(account, account.Length == 0 ? "QIF" : account, null));
                try
                {
                    var date = QifDate(Field(fields, 'D') ?? "", options.DateFormat);
                    var signed = Amount(Field(fields, 'T') ?? Field(fields, 'U') ?? "", options.DecimalSeparator);
                    var payee = Field(fields, 'P');
                    var memo = Field(fields, 'M');
                    var reference = Field(fields, 'N');
                    var type = Field(fields, 'L');
                    var (category, subcategory, transfer) = QifCategory(type);
                    var splits = QifSplits(fields, options.DecimalSeparator, signed);
                    var draft = Draft(date, signed, Blank(payee) ?? Blank(memo) ?? Blank(type), payee, category, subcategory, null, memo, reference);
                    var status = Field(fields, 'C') is "*" or "X" or "x" or "R" or "r" or "C" or "c" ? ReconciliationStatus.Marked : ReconciliationStatus.Unmarked;
                    rows.Add(new(start, account, null, draft, BankReference: reference, Status: status,
                        Splits: splits, TransferReference: transfer ?? splits?.FirstOrDefault(split => split.Category.StartsWith('['))?.Category));
                }
                catch (Exception error) when (error is FormatException or ArgumentException or OverflowException)
                {
                    rows.Add(new(start, account, null, null, Issue: error.Message));
                }
                Limit(rows.Count);
            }
            else if (section.StartsWith("!Type:", StringComparison.OrdinalIgnoreCase) && !IsQifMetadata(section))
            {
                rows.Add(new(start, account, null, null, Issue: L.Get("BankImport.UnsupportedQif")));
                Limit(rows.Count);
            }
            fields.Clear();
        }
        if (fields.Count > 0) throw Invalid("Truncated");
        return (accounts.Values.ToList(), rows);
    }

    private static string? Field(IEnumerable<string> fields, char code)
    {
        var items = fields.Where(line => line[0] == code).Take(2).ToArray();
        if (items.Length > 1) throw Invalid("DuplicateField");
        return items.Length == 0 ? null : Blank(items[0][1..]);
    }

    private static bool IsBankSection(string section) => section.ToUpperInvariant() is
        "!TYPE:BANK" or "!TYPE:CASH" or "!TYPE:CCARD" or "!TYPE:OTH A" or "!TYPE:OTH L";

    private static bool IsQifMetadata(string section) => section.ToUpperInvariant() is
        "!TYPE:CAT" or "!TYPE:CLASS" or "!TYPE:MEMORIZED" or "!TYPE:PAYEE";

    private static DateOnly QifDate(string text, string format)
    {
        // QIF's apostrophe can replace the last slash before a two- or four-digit year.
        text = text.Replace(" ", "", StringComparison.Ordinal).Replace("'", "/", StringComparison.Ordinal);
        return ParseDate(text, format);
    }

    private static (string? Category, string? Subcategory, string? Transfer) QifCategory(string? text)
    {
        if (text is null) return (null, null, null);
        var category = text.Split('/')[0];
        if (category is ['[', .., ']']) return (null, null, category);
        var parts = category.Split(':', 2);
        return (Blank(parts[0]), parts.Length == 2 ? Blank(parts[1]) : null, null);
    }

    private static List<BankImportSplit>? QifSplits(IEnumerable<string> fields, string separator, decimal total)
    {
        List<BankImportSplit> result = [];
        string? text = null;
        string? memo = null;
        foreach (var line in fields)
        {
            switch (line[0])
            {
                case 'S':
                    if (text is not null) throw Invalid("Split");
                    text = Blank(line[1..]) ?? throw Invalid("Split");
                    memo = null;
                    break;
                case 'E':
                    if (text is null) throw Invalid("Split");
                    memo = Blank(line[1..]);
                    break;
                case '$':
                    if (text is null) throw Invalid("Split");
                    var (root, leaf, transfer) = QifCategory(text);
                    var amount = Amount(line[1..].Trim(), separator);
                    if (amount == 0 || Math.Sign(amount) != Math.Sign(total)) throw Invalid("Split");
                    result.Add(new(transfer ?? root ?? throw Invalid("Split"), leaf, amount, memo));
                    text = null;
                    break;
            }
        }
        if (text is not null || result.Count is 1 or > 100 || result.Count > 0 && result.Sum(split => split.SignedAmount) != total)
            throw Invalid("Split");
        return result.Count == 0 ? null : result;
    }
}
