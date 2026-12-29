using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Moneta.Core.Imports;

namespace Moneta.Infrastructure.Imports;

public static partial class BankStatementReader
{
    private const int MaximumDepth = 40;
    private const int MaximumNodes = 1_800_000;

    [GeneratedRegex(@"<(/?)([A-Za-z][A-Za-z0-9._-]{0,40})\s{0,16}>", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex SgmlTag();

    [GeneratedRegex(@"^[0-9]{8}(?:[0-9]{6}(?:\.[0-9]{1,9})?(?:\[[+-]?[0-9]{1,2}(?:\.[0-9]{1,2})?(?::[A-Za-z][A-Za-z0-9_-]{0,12})?\])?)?$",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex OfxDateShape();

    private static (List<BankImportAccount>, List<BankImportRow>) ParseOfx(string text, CancellationToken token)
    {
        try
        {
            var trimmed = text.TrimStart();
            var ofx = trimmed.StartsWith("OFXHEADER:", StringComparison.OrdinalIgnoreCase) ?
                ReadSgml(trimmed, token) : ReadXml(trimmed, token);
            if (!ofx.Name.LocalName.Equals("OFX", StringComparison.OrdinalIgnoreCase)) throw Invalid("OfxInvalid");
            var accounts = new Dictionary<string, BankImportAccount>(StringComparer.Ordinal);
            var rows = new List<BankImportRow>();
            foreach (var statement in ofx.Descendants().Where(node => node.Name.LocalName is "STMTRS" or "CCSTMTRS"))
            {
                token.ThrowIfCancellationRequested();
                if (statement.Parent is { } envelope && Child(envelope, "STATUS") is { } status &&
                    Value(status, "CODE") is { } statusCode && statusCode != "0")
                    throw Invalid("OfxInvalid");
                var account = Child(statement, "BANKACCTFROM") ?? Child(statement, "CCACCTFROM") ?? throw Invalid("Account");
                var id = Required(account, "ACCTID");
                var bank = Value(account, "BANKID") ?? "";
                var branch = Value(account, "BRANCHID") ?? "";
                if (new[] { id, bank, branch }.Any(value => value.Length > 120 || value.Contains('\u001f')))
                    throw Invalid("Account");
                var key = string.Join('\u001f', account.Name.LocalName, bank, branch, id);
                var currency = Code(Required(statement, "CURDEF"));
                var ledger = Child(statement, "LEDGERBAL");
                var balance = ledger is null ? (decimal?)null : Amount(Required(ledger, "BALAMT"), ".");
                var balanceDate = ledger is null ? (DateOnly?)null : OfxDate(Required(ledger, "DTASOF"));
                if (accounts.TryGetValue(key, out var previous) && previous.CurrencyCode != currency)
                    throw Invalid("Currency");
                accounts[key] = new(key, string.Join(" · ", new[] { bank, branch, id }.Where(item => item.Length > 0)),
                    currency, balance, balanceDate);
                var transactions = Child(statement, "BANKTRANLIST");
                if (transactions is null) continue;
                foreach (var row in transactions.Elements().Where(node => node.Name.LocalName == "STMTTRN"))
                {
                    token.ThrowIfCancellationRequested();
                    var line = rows.Count + 1;
                    try
                    {
                        var date = OfxDate(Required(row, "DTPOSTED"));
                        if (Child(row, "CORRECTFITID") is not null || Child(row, "CORRECTACTION") is not null)
                            throw Invalid("OfxCorrection");
                        var amount = Amount(Required(row, "TRNAMT"), ".");
                        var fitid = Required(row, "FITID");
                        if (fitid.Length > 256) throw Invalid("BadText");
                        var name = Value(row, "NAME");
                        var memo = Value(row, "MEMO");
                        var reference = Value(row, "CHECKNUM") ?? Value(row, "REFNUM");
                        var originalCurrency = Child(row, "ORIGCURRENCY");
                        var unit = Child(row, "CURRENCY");
                        if (unit is not null && Code(Required(unit, "CURSYM")) != currency)
                            throw Invalid("Currency");
                        if (originalCurrency is not null)
                        {
                            var code = Required(originalCurrency, "CURSYM");
                            var rate = Value(originalCurrency, "CURRATE");
                            memo = string.Join("\n", new[] { memo, code + (rate is null ? "" : " @ " + rate) }.OfType<string>());
                        }
                        var type = Value(row, "TRNTYPE");
                        rows.Add(new(line, key, currency, Draft(date, amount, name ?? memo ?? type, name, null,
                            null, type, memo, reference), fitid, reference));
                    }
                    catch (Exception error) when (error is FormatException or ArgumentException or OverflowException)
                    {
                        rows.Add(new(line, key, currency, null, Issue: error.Message));
                    }
                    Limit(rows.Count);
                }
            }
            return (accounts.Values.ToList(), rows);
        }
        catch (XmlException error) { throw new FormatException(L.Get("BankImport.OfxInvalid"), error); }
    }

    private static XElement ReadXml(string text, CancellationToken token)
    {
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = MaximumBytes,
            IgnoreComments = true,
            IgnoreProcessingInstructions = true
        };
        using (var preflight = XmlReader.Create(new StringReader(text), settings))
        {
            var nodes = 0;
            while (preflight.Read())
            {
                token.ThrowIfCancellationRequested();
                if (preflight.Depth > MaximumDepth || ++nodes > MaximumNodes) throw Invalid("OfxInvalid");
            }
        }
        using var reader = XmlReader.Create(new StringReader(text), settings);
        return XDocument.Load(reader).Root ?? throw Invalid("OfxInvalid");
    }

    private static readonly HashSet<string> KnownSgmlLeafTags = new(StringComparer.Ordinal)
    {
        "TRNTYPE", "DTPOSTED", "DTUSER", "DTAVAIL", "TRNAMT", "FITID", "CORRECTFITID", "CORRECTACTION",
        "SRVRTID", "CHECKNUM", "REFNUM", "SIC", "PAYEEID", "NAME", "EXTDNAME", "MEMO", "INV401KSOURCE",
        "CURDEF", "CURSYM", "CURRATE", "BANKID", "BRANCHID", "ACCTID", "ACCTTYPE", "ACCTKEY",
        "CODE", "SEVERITY", "MESSAGE", "DTSERVER", "LANGUAGE", "DTPROFUP", "DTACCTUP", "ORG", "FID",
        "INTU.BID", "BALAMT", "DTASOF", "DTSTART", "DTEND", "TRNUID", "CLTCOOKIE"
    };

    private static XElement ReadSgml(string text, CancellationToken token)
    {
        var start = text.IndexOf("<OFX>", StringComparison.OrdinalIgnoreCase);
        if (start is < 0 or > 4096) throw Invalid("OfxInvalid");
        var root = new XElement("OFX");
        var stack = new Stack<XElement>();
        stack.Push(root);
        var position = start + "<OFX>".Length;
        var nodes = 1;
        for (var match = SgmlTag().Match(text, position); match.Success; match = match.NextMatch())
        {
            token.ThrowIfCancellationRequested();
            var value = text.AsSpan(position, match.Index - position).Trim();
            if (value.Length > 8192 || value.IndexOf('<') >= 0 || stack.Count == 0) throw Invalid("OfxInvalid");
            var current = stack.Peek();
            var name = match.Groups[2].Value.ToUpperInvariant();
            if (value.Length != 0)
            {
                if (current.HasElements) throw Invalid("OfxInvalid");
                current.Value = WebUtility.HtmlDecode(value.ToString());
                if (match.Groups[1].Length == 0 || name != current.Name.LocalName) stack.Pop();
            }
            else if (match.Groups[1].Length == 0 && !current.HasElements && KnownSgmlLeafTags.Contains(current.Name.LocalName))
            {
                // Empty unclosed leaf tag (e.g. <CHECKNUM>\r\n<NAME>...) closes before the next sibling tag.
                stack.Pop();
            }
            position = match.Index + match.Length;
            if (match.Groups[1].Length > 0)
            {
                while (stack.Count > 0 && stack.Peek().Name.LocalName != name &&
                       !stack.Peek().HasElements && string.IsNullOrEmpty(stack.Peek().Value))
                {
                    stack.Pop();
                }
                if (stack.Count == 0 || stack.Pop().Name.LocalName != name) throw Invalid("OfxInvalid");
                continue;
            }
            if (stack.Count == 0 || stack.Count >= MaximumDepth || ++nodes > MaximumNodes) throw Invalid("OfxInvalid");
            var node = new XElement(name);
            stack.Peek().Add(node);
            stack.Push(node);
        }
        if (stack.Count != 0 || !text.AsSpan(position).Trim().IsEmpty) throw Invalid("Truncated");
        return root;
    }

    private static XElement? Child(XElement parent, string name)
    {
        var matches = parent.Elements().Where(node => node.Name.LocalName == name).Take(2).ToArray();
        if (matches.Length > 1) throw Invalid("DuplicateField");
        return matches.FirstOrDefault();
    }

    private static string? Value(XElement parent, string name)
    {
        var child = Child(parent, name);
        if (child?.HasElements == true) throw Invalid("OfxInvalid");
        return Blank(child?.Value);
    }

    private static string Required(XElement parent, string name) => Value(parent, name) ?? throw Invalid("MissingField");

    private static DateOnly OfxDate(string value)
    {
        if (!OfxDateShape().IsMatch(value) || value.Length >= 14 &&
            !TimeOnly.TryParseExact(value[8..14], "HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
            throw Invalid("Date");
        return ParseDate(value[..8], "yyyyMMdd");
    }
}
