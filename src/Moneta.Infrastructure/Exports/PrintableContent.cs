using System.Globalization;
using System.Text.Json;
using Moneta.Core;

namespace Moneta.Infrastructure.Exports;

public sealed record PrintableSection(string Title, string[] Headings, double[] Widths, IEnumerable<string[]> Rows)
{
    public IEnumerable<ExportCell[]>? TypedRows { get; init; }
}

public sealed record PrintableContent(string Title, string Context, CultureInfo Culture, IReadOnlyList<PrintableSection> Sections)
{
    public CultureInfo? FormatCulture { get; init; }
    internal CultureInfo EffectiveFormatCulture => FormatCulture ?? Culture;

    public static PrintableContent Ledger(ExportLedger ledger, CultureInfo culture, CultureInfo? formatCulture = null)
    {
        var fmt = formatCulture ?? culture;
        string Key(string value) => L.Get("Export." + value, culture);
        string Head(ExportColumn column) => LedgerTable.Heading(column, culture);
        string Date(DateOnly value) => value.ToString(L.DatePatternFor(fmt), fmt);
        string Amount(decimal amount, Currency currency) => amount.ToString("F" + currency.DecimalPlaces, fmt) + " " + currency.Code;
        var units = ledger.Document.Currencies.ToDictionary(currency => currency.Code);
        var dates = ledger.Scope.Criteria;
        var start = dates.From ?? ledger.Operations.Select(row => row.Entry.Date).DefaultIfEmpty().Min();
        var through = dates.Through ?? ledger.Operations.Select(row => row.Entry.Date).DefaultIfEmpty().Max();
        var dateText = start == default && through == default ? "" :
            (start == default ? "…" : Date(start)) + " – " + (through == default ? "…" : Date(through));
        var totals = ledger.NativeTotals();
        var sections = new List<PrintableSection>
        {
            new(Key("NativeTotals"), [Head(ExportColumn.Currency), Head(ExportColumn.Amount)], [1, 2],
                totals.OrderBy(item => item.Key).Select(item => new[] { item.Key, Amount(item.Value, units[item.Key]) }))
        };
        var groups = ledger.Operations.ToLookup(row => row.Account.Id);
        var categoryNames = ledger.Document.Categories.ToDictionary(item => item.Id, item => item.Name);
        foreach (var account in ledger.Accounts)
        {
            var title = account.Name + " · " + account.Currency.Code;
            if (ledger.ClosingBalances.TryGetValue(account.Id, out var balance))
                title += " · " + Key("ClosingBalances") + " " + Amount(balance, account.Currency);
            sections.Add(new(title,
                [Head(ExportColumn.Date), Head(ExportColumn.Label), Head(ExportColumn.Category), Head(ExportColumn.Amount)],
                [1.12, 3.8, 2.2, 1.65], groups[account.Id].Select(row =>
                {
                    var value = row.Entry;
                    var related = row.Transfer is { } transfer ? $"{transfer.Source.Name} → {transfer.Destination.Name}\n" +
                        $"{Amount(ExactMoney.FromMinorUnits(transfer.DebitedMinor, transfer.Source.Currency), transfer.Source.Currency)} → " +
                        Amount(ExactMoney.FromMinorUnits(transfer.CreditedMinor, transfer.Destination.Currency), transfer.Destination.Currency) : "";
                    var allocations = row.Allocations.Count == 0 ? "" : string.Join("\n", row.Allocations.Select(part =>
                        $"{categoryNames[part.SubcategoryId ?? part.CategoryId]} · " +
                        Amount(ExactMoney.FromMinorUnits(value.Direction == TransactionDirection.Debit ? -part.AmountMinor : part.AmountMinor,
                            value.Currency), value.Currency)));
                    return new[]
                    {
                        Date(value.Date), string.Join("\n", new[] { value.Label, value.Payee.Name == value.Label ? "" : value.Payee.Name,
                            value.Details, related }.Where(text => !string.IsNullOrEmpty(text))),
                        string.Join("\n", new[] { value.Category.Name, value.Category.Subcategory, allocations }.Where(text => !string.IsNullOrEmpty(text))),
                        Amount(FinancialRules.SignedAmount(value), value.Currency)
                    };
                })));
        }
        return new(Key(ledger.Scope.Statement ? "Statement" : "Transactions"), $"{ledger.Document.Name}   {dateText}", culture, sections)
        { FormatCulture = fmt };
    }

    public static PrintableContent Coordinates(Account account, CultureInfo culture)
    {
        string Key(string value) => L.Get("BankCoordinates." + value, culture);
        return new(Key("Title"), account.Name, culture,
            [new(Key("Title"), [Key("Field"), Key("Value")], [1.4, 3], CoordinateRows(account, culture))]);
    }

    public static IEnumerable<string[]> CoordinateRows(Account account, CultureInfo culture)
    {
        var data = account.Coordinates;
        (string Key, string? Value)[] fields =
        [
            ("Holder", account.Holder), ("Bank", account.BankName), ("Address", data?.BankAddress),
            ("Iban", data?.Iban), ("Bic", data?.Bic), ("NationalAccount", data?.NationalAccount),
            ("BankCode", data?.BankCode), ("BranchCode", data?.BranchCode), ("RibKey", data?.RibKey),
            ("NationalIdentifier", data?.NationalIdentifier), ("LegacyReference", account.BankReference)
        ];
        return fields.Where(item => !string.IsNullOrWhiteSpace(item.Value))
            .Select(item => new[] { L.Get("BankCoordinates." + item.Key, culture), item.Value! });
    }

    public static PrintableContent Report(ReportContent report, string name, CultureInfo culture, CultureInfo? formatCulture = null)
    {
        var fmt = formatCulture ?? culture;
        string Key(string value) => L.Get("Export." + value, culture);
        string Head(ExportColumn column) => LedgerTable.Heading(column, culture);
        var target = report.Criteria.Target;
        var totals = report.Totals();
        var amount = (decimal value) => value.ToString("F" + target.DecimalPlaces, fmt) + " " + target.Code;
        var lines = report.Flows.Concat(report.Balances);
        var summary = new PrintableSection(Key("ReportTotals"),
            [Head(ExportColumn.Credit), Head(ExportColumn.Debit), Key("ConvertedNet"), Key("MissingConversions")], [1, 1, 1, 1],
            [new[] { amount(totals.Income), amount(totals.Expense), amount(totals.Net), totals.Missing.ToString(fmt) }])
        { TypedRows = [new ExportCell[] { new(totals.Income, target.DecimalPlaces), new(totals.Expense, target.DecimalPlaces),
            new(totals.Net, target.DecimalPlaces), new((decimal)totals.Missing) }] };
        string Evidence(ReportLine line) => report.QuoteFor(line) is { } quote ? $"{quote.Provider} · {quote.EffectiveDate:yyyy-MM-dd}\n{quote.PublicationId:D}" :
            line.Failure is { } failure ? failure + " " + line.Detail : "";
        var movements = new PrintableSection(Key("ReportLines"), [Head(ExportColumn.Date), Head(ExportColumn.Account),
            Head(ExportColumn.Category), Head(ExportColumn.Currency), Key("NativeAmount"), Key("ConvertedAmount") + " " + target.Code, Key("Proof")],
            [1.1, 1.7, 1.5, 0.65, 1.3, 1.3, 2.2],
            lines.Select(line => new[]
            {
                line.Input.Date.ToString(L.DatePatternFor(fmt), fmt), line.Subject.Account,
                string.Join(" / ", new[] { line.Subject.Category, line.Subject.Subcategory }.OfType<string>()),
                line.Input.SourceCode, line.Input.NativeAmount.ToString("G29", fmt),
                line.Converted is { } converted ? amount(converted) : Key("Unavailable"),
                Evidence(line)
            }))
        {
            TypedRows = lines.Select(line => new ExportCell[]
            {
                new(line.Input.Date), new(line.Subject.Account), new(line.Subject.Category), new(line.Input.SourceCode),
                new(line.Input.NativeAmount, (decimal.GetBits(line.Input.NativeAmount)[3] >> 16) & 255),
                new(line.Converted, target.DecimalPlaces), new(Evidence(line))
            })
        };
        var json = new JsonSerializerOptions { WriteIndented = true };
        var proofs = new PrintableSection(Key("Proof"), [Key("Publication"), Key("StoredProof")], [1.2, 4],
            report.Quotations.Select(quote => new[]
            {
                quote.PublicationId.ToString("D"),
                JsonSerializer.Serialize(quote, json)
            }));
        var period = $"{report.Criteria.From.ToString(L.DatePatternFor(fmt), fmt)} – {report.Criteria.Through.ToString(L.DatePatternFor(fmt), fmt)} · {target.Code}";
        return new(name, period, culture, [summary, movements, proofs]) { FormatCulture = fmt };
    }
}
