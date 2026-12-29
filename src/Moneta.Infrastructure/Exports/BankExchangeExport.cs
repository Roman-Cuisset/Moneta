using System.Globalization;
using System.Text;
using System.Xml;
using Moneta.Core;

namespace Moneta.Infrastructure.Exports;

internal static class BankExchangeExport
{
    internal static void Validate(ExportLedger ledger, ExportFormat format, ExportOptions options, CultureInfo culture)
    {
        if (format == ExportFormat.Qif)
        {
            if (options.DecimalSeparator is not ('.' or ',') || !Enum.IsDefined(options.DateStyle))
                throw new ArgumentException(L.Get("Export.InvalidCsv", culture));
            if (ledger.Accounts.Select(account => account.Currency.Code).Distinct().Count() > 1 ||
                ledger.Operations.Any(row => row.Transfer is { } transfer && transfer.Source.Currency.Code != transfer.Destination.Currency.Code))
                throw new ArgumentException(L.Get("Export.QifCurrency", culture));
            var ids = ledger.Operations.Select(row => row.Entry.Id).ToHashSet();
            if (ledger.Operations.Any(row => row.Transfer is { Role: not LedgerTransferLeg.Fee } transfer &&
                (!ids.Contains(transfer.DebitId) || !ids.Contains(transfer.CreditId))))
                throw new ArgumentException(L.Get("Export.QifIncompleteTransfer", culture));
            var names = ledger.Accounts.Select(account => OneLine(account.Name)).ToArray();
            if (names.Distinct(StringComparer.OrdinalIgnoreCase).Count() != names.Length ||
                names.Any(name => !SafeQifName(name)))
                throw new ArgumentException(L.Get("Export.QifNames", culture));
            var categories = ledger.Document.Categories.ToDictionary(item => item.Id, item => item.Name);
            foreach (var row in ledger.Operations)
                if (!SafeQifName(row.Entry.Category.Name) || !SafeQifName(row.Entry.Category.Subcategory) ||
                    row.Allocations.Any(line => !SafeQifName(categories[line.CategoryId]) ||
                        line.SubcategoryId is { } leaf && !SafeQifName(categories[leaf])))
                    throw new ArgumentException(L.Get("Export.QifNames", culture));
        }
        if (format == ExportFormat.Ofx)
        {
            if (!ledger.Scope.Statement || !ledger.Scope.CanMakeStatement || ledger.ClosingBalances.Count != ledger.Accounts.Count)
                throw new ArgumentException(L.Get("Export.StatementScope", culture));
            var keys = new HashSet<(string, string, string?)>();
            foreach (var account in ledger.Accounts)
            {
                var bank = account.Coordinates?.BankCode;
                var id = account.Coordinates?.NationalAccount ?? account.Coordinates?.Iban;
                var branch = account.Coordinates?.BranchCode;
                if (!ValidOfxId(bank, 9) || !ValidOfxId(id, 22) || branch is not null && !ValidOfxId(branch, 22) ||
                    !keys.Add((bank!, id!, branch)))
                    throw new ArgumentException(string.Format(culture, L.Get("Export.OfxIds", culture), account.Name));
            }
        }
    }

    private static bool ValidOfxId(string? value, int max) => value is { Length: > 0 } && value.Length <= max &&
        value.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '.');

    private static bool SafeQifName(string? name) => name is null || name.IndexOfAny(['[', ']', ':', '/', '\r', '\n', '\t']) < 0;
    private static string OneLine(string text) => text.Replace("\r\n", " ", StringComparison.Ordinal).Replace('\r', ' ').Replace('\n', ' ');
    private static string Category(string root, string? leaf) => string.IsNullOrEmpty(leaf) ? root : root + ":" + leaf;

    internal static void WriteQif(Stream output, ExportLedger ledger, ExportOptions options, Action<int> progress, CancellationToken token)
    {
        using var writer = new StreamWriter(output, new UTF8Encoding(true, true), 65536, leaveOpen: true) { NewLine = "\r\n" };
        var groups = ledger.Operations.ToLookup(row => row.Account.Id);
        var categories = ledger.Document.Categories.ToDictionary(item => item.Id, item => item.Name);
        var completed = 0;
        void Field(char key, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value)) writer.WriteLine(key + OneLine(value));
        }
        foreach (var account in ledger.Accounts)
        {
            token.ThrowIfCancellationRequested();
            writer.WriteLine("!Account");
            Field('N', account.Name);
            writer.WriteLine("TBank\r\n^\r\n!Type:Bank");
            var format = "F" + account.Currency.DecimalPlaces;
            foreach (var row in groups[account.Id])
            {
                token.ThrowIfCancellationRequested();
                var entry = row.Entry;
                Field('D', entry.Date.ToString(options.DateFormat, CultureInfo.InvariantCulture));
                Field('T', FinancialRules.SignedAmount(entry).ToString(format, options.NumberFormat));
                Field('P', string.IsNullOrWhiteSpace(entry.Payee.Name) ? entry.Label : entry.Payee.Name);
                var note = entry.Payee.Name.Length > 0 && entry.Payee.Name != entry.Label
                    ? entry.Label + (entry.Details.Length == 0 ? "" : " — " + entry.Details) : entry.Details;
                Field('M', note);
                Field('N', CheckNumbering.TryParse(entry.Details, entry.Label, out var cheque) ? cheque.ToString(CultureInfo.InvariantCulture) :
                    row.Transfer?.Reference);
                if (entry.Status != ReconciliationStatus.Unmarked)
                    Field('C', entry.Status == ReconciliationStatus.Reconciled ? "X" : "*");
                if (row.Transfer is { Role: not LedgerTransferLeg.Fee } transfer)
                    Field('L', "[" + (transfer.Role == LedgerTransferLeg.Debit ? transfer.Destination.Name : transfer.Source.Name) + "]");
                else if (row.Allocations.Count == 0)
                    Field('L', Category(entry.Category.Name, entry.Category.Subcategory));
                foreach (var allocation in row.Allocations)
                {
                    Field('S', Category(categories[allocation.CategoryId],
                        allocation.SubcategoryId is { } id ? categories[id] : null));
                    var value = ExactMoney.FromMinorUnits(entry.Direction == TransactionDirection.Debit ? -allocation.AmountMinor :
                        allocation.AmountMinor, account.Currency);
                    Field('$', value.ToString(format, options.NumberFormat));
                }
                writer.WriteLine("^");
                progress(++completed);
            }
        }
    }

    internal static void WriteOfx(Stream output, ExportLedger ledger, Action<int> progress, CancellationToken token)
    {
        using var xml = XmlWriter.Create(output, new XmlWriterSettings { Encoding = new UTF8Encoding(false, true), CloseOutput = false });
        xml.WriteStartDocument();
        xml.WriteProcessingInstruction("OFX", "OFXHEADER=\"200\" VERSION=\"203\" SECURITY=\"NONE\" OLDFILEUID=\"NONE\" NEWFILEUID=\"NONE\"");
        void Start(string tag) => xml.WriteStartElement(tag);
        void End() => xml.WriteEndElement();
        void Field(string tag, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value)) xml.WriteElementString(tag, XmlText(value));
        }
        void Status() { Start("STATUS"); Field("CODE", "0"); Field("SEVERITY", "INFO"); End(); }
        string Date(DateOnly value) => value.ToString("yyyyMMdd", CultureInfo.InvariantCulture);

        Start("OFX");
        Start("SIGNONMSGSRSV1"); Start("SONRS"); Status();
        Field("DTSERVER", DateTime.UtcNow.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture));
        Field("LANGUAGE", "ENG"); Start("FI"); Field("ORG", "Moneta"); End();
        End(); End();
        Start("BANKMSGSRSV1");
        var groups = ledger.Operations.ToLookup(row => row.Account.Id);
        var cutoff = ledger.Scope.Criteria.Through ?? ledger.Operations.Select(row => row.Entry.Date)
            .DefaultIfEmpty(DateOnly.FromDateTime(DateTime.Today)).Max();
        var completed = 0;
        foreach (var account in ledger.Accounts)
        {
            token.ThrowIfCancellationRequested();
            var rows = groups[account.Id];
            var from = ledger.Scope.Criteria.From ?? rows.Select(row => row.Entry.Date).DefaultIfEmpty(cutoff).Min();
            var format = "F" + account.Currency.DecimalPlaces;
            Start("STMTTRNRS"); Field("TRNUID", account.Id.ToString("D")); Status(); Start("STMTRS");
            Field("CURDEF", account.Currency.Code);
            Start("BANKACCTFROM");
            Field("BANKID", account.Coordinates!.BankCode);
            Field("BRANCHID", account.Coordinates.BranchCode);
            Field("ACCTID", account.Coordinates.NationalAccount ?? account.Coordinates.Iban);
            Field("ACCTTYPE", "CHECKING");
            End();
            Start("BANKTRANLIST");
            Field("DTSTART", Date(from)); Field("DTEND", Date(cutoff));
            foreach (var row in rows)
            {
                token.ThrowIfCancellationRequested();
                var entry = row.Entry;
                var hasCheck = CheckNumbering.TryParse(entry.Details, entry.Label, out var cheque);
                var type = row.Transfer?.Role == LedgerTransferLeg.Fee ? "FEE" :
                    row.Transfer is not null ? "XFER" : hasCheck && entry.Direction == TransactionDirection.Debit ? "CHECK" :
                    entry.Direction == TransactionDirection.Debit ? "DEBIT" : "CREDIT";
                Start("STMTTRN");
                Field("TRNTYPE", type);
                Field("DTPOSTED", Date(entry.Date));
                Field("TRNAMT", FinancialRules.SignedAmount(entry).ToString(format, CultureInfo.InvariantCulture));
                Field("FITID", "MONETA-" + entry.Id.ToString("N"));
                if (hasCheck) Field("CHECKNUM", cheque.ToString(CultureInfo.InvariantCulture));
                Field("REFNUM", Prefix(row.Transfer?.Reference, 32));
                Field("NAME", Prefix(entry.Payee.Name.Length == 0 ? entry.Label : entry.Payee.Name, 32));
                Field("MEMO", Prefix(entry.Label == entry.Payee.Name ? entry.Details : entry.Label +
                    (entry.Details.Length > 0 ? " — " + entry.Details : ""), 255));
                End();
                progress(++completed);
            }
            End();
            Start("LEDGERBAL");
            Field("BALAMT", ledger.ClosingBalances[account.Id].ToString(format, CultureInfo.InvariantCulture));
            Field("DTASOF", Date(cutoff));
            End(); End(); End();
        }
        End(); End();
    }

    private static string? Prefix(string? value, int length) => value is null || value.Length <= length ? value :
        value[..(char.IsHighSurrogate(value[length - 1]) ? length - 1 : length)];

    internal static string XmlText(string text)
    {
        char[]? repaired = null;
        for (var index = 0; index < text.Length; index++)
        {
            var character = text[index];
            if (character is '\t' or '\n' or '\r' or >= '\u0020' and <= '\uD7FF' or >= '\uE000' and <= '\uFFFD')
                continue;
            if (char.IsHighSurrogate(character) && index + 1 < text.Length && char.IsLowSurrogate(text[index + 1]))
            {
                index++;
                continue;
            }
            repaired ??= text.ToCharArray();
            repaired[index] = '\uFFFD';
        }
        return repaired is null ? text : new string(repaired);
    }
}
