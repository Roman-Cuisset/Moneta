using System.Globalization;
using Moneta.Core;

namespace Moneta.Infrastructure.Exports;

public sealed record ExportScope(LedgerSearchCriteria Criteria, IReadOnlySet<Guid>? Operations = null,
    IReadOnlySet<Guid>? Categories = null, bool Statement = false)
{
    public bool CanMakeStatement => Operations is null && Categories is null &&
        !(Criteria with { From = null, Through = null }).HasFilters;
}

public sealed record ExportTransfer(Guid Id, LedgerTransferLeg Role, string Reference, string Notes,
    Guid DebitId, Guid CreditId, Account Source, Account Destination, long DebitedMinor, long CreditedMinor,
    DateOnly? RateDate, string? RateSource);

public sealed record ExportOperation(Transaction Entry, Account Account, IReadOnlyList<Allocation> Allocations, ExportTransfer? Transfer)
{
    public long SignedMinor => ExactMoney.ToMinorUnits(FinancialRules.SignedAmount(Entry), Account.Currency);
}

public sealed record ExportLedger(FinancialDocument Document, ExportScope Scope, IReadOnlyList<Account> Accounts,
    IReadOnlyList<ExportOperation> Operations, IReadOnlyDictionary<Guid, decimal> ClosingBalances)
{
    public IReadOnlyDictionary<string, decimal> NativeTotals(CancellationToken token = default)
    {
        var totals = new Dictionary<string, decimal>(StringComparer.Ordinal);
        foreach (var row in Operations)
        {
            token.ThrowIfCancellationRequested();
            var code = row.Account.Currency.Code;
            totals[code] = checked(totals.GetValueOrDefault(code) + FinancialRules.SignedAmount(row.Entry));
        }
        return totals;
    }
}

public enum ExportFormat { Csv, Excel, Qif, Ofx, Pdf }
public enum ExportColumn
{
    RowType, Id, Account, Date, Label, Payee, Category, Subcategory, PaymentMethod, Direction, Amount, Debit,
    Credit, Currency, Reference, Notes, CheckNumber, Reconciliation, ReconciliationDate, TransferId,
    TransferRole, SourceAccount, DestinationAccount, TransferDebitMinor, TransferDebitCurrency,
    TransferCreditMinor, TransferCreditCurrency, TransferRateDate, TransferRateSource, TransferNotes, ExtraFields
}
public enum CsvEncoding { Utf8, Utf8Bom, Windows1252, Windows1251 }
public enum ExportDateStyle { Iso, DayFirst, MonthFirst }

public sealed record ExportOptions
{
    public char Separator { get; init; } = ';';
    public char DecimalSeparator { get; init; } = '.';
    public CsvEncoding Encoding { get; init; } = CsvEncoding.Utf8Bom;
    public ExportDateStyle DateStyle { get; init; } = ExportDateStyle.Iso;
    public bool Headers { get; init; } = true;
    public bool IncludeAllocations { get; init; } = true;
    public IReadOnlyList<ExportColumn> Columns { get; init; } = Enum.GetValues<ExportColumn>()
        .Where(column => column is not (ExportColumn.Debit or ExportColumn.Credit or ExportColumn.ExtraFields)).ToArray();
    public PrintLayout Layout { get; init; } = new();

    internal string DateFormat => DateStyle switch
    {
        ExportDateStyle.DayFirst => "dd/MM/yyyy",
        ExportDateStyle.MonthFirst => "MM/dd/yyyy",
        _ => "yyyy-MM-dd"
    };

    internal NumberFormatInfo NumberFormat => new() { NumberDecimalSeparator = DecimalSeparator.ToString() };
}

public sealed record ExportCell(object? Value, int DecimalPlaces = 0);

internal sealed class LedgerTable(ExportLedger ledger)
{
    private readonly Dictionary<Guid, string> _categories = ledger.Document.Categories.ToDictionary(item => item.Id, item => item.Name);

    internal IEnumerable<(ExportOperation Operation, Allocation? Allocation)> Rows(bool includeAllocations)
    {
        foreach (var row in ledger.Operations)
        {
            yield return (row, null);
            if (includeAllocations)
                foreach (var allocation in row.Allocations) yield return (row, allocation);
        }
    }

    internal ExportCell Cell(ExportOperation row, Allocation? child, ExportColumn column)
    {
        var entry = row.Entry;
        var transfer = row.Transfer;
        var currency = row.Account.Currency;
        var amount = child is null ? FinancialRules.SignedAmount(entry) :
            ExactMoney.FromMinorUnits(entry.Direction == TransactionDirection.Debit ? -child.AmountMinor : child.AmountMinor, currency);
        return column switch
        {
            ExportColumn.RowType => new(child is null ? "transaction" : "allocation"),
            ExportColumn.Id => new(entry.Id.ToString("D")),
            ExportColumn.Account => new(row.Account.Name),
            ExportColumn.Date => new(entry.Date),
            ExportColumn.Label => new(entry.Label),
            ExportColumn.Payee => new(entry.Payee.Name),
            ExportColumn.Category => new(child is null ? entry.Category.Name : _categories[child.CategoryId]),
            ExportColumn.Subcategory => new(child is null ? entry.Category.Subcategory :
                child.SubcategoryId is { } id ? _categories[id] : null),
            ExportColumn.PaymentMethod => new(entry.PaymentMode),
            ExportColumn.Direction => new(entry.Direction.ToString()),
            ExportColumn.Amount => new(amount, currency.DecimalPlaces),
            ExportColumn.Debit => new(entry.Direction == TransactionDirection.Debit ? -amount : null, currency.DecimalPlaces),
            ExportColumn.Credit => new(entry.Direction == TransactionDirection.Credit ? amount : null, currency.DecimalPlaces),
            ExportColumn.Currency => new(currency.Code),
            ExportColumn.Reference => new(transfer?.Reference),
            ExportColumn.Notes => new(entry.Details),
            ExportColumn.CheckNumber => new(CheckNumbering.TryParse(entry.Details, entry.Label, out var number) ? number.ToString(CultureInfo.InvariantCulture) : null),
            ExportColumn.Reconciliation => new(entry.Status.ToString()),
            ExportColumn.ReconciliationDate => new(entry.MarkedOn),
            ExportColumn.TransferId => new(transfer?.Id.ToString("D")),
            ExportColumn.TransferRole => new(transfer?.Role.ToString()),
            ExportColumn.SourceAccount => new(transfer?.Source.Name),
            ExportColumn.DestinationAccount => new(transfer?.Destination.Name),
            ExportColumn.TransferDebitMinor => new(transfer?.DebitedMinor.ToString(CultureInfo.InvariantCulture)),
            ExportColumn.TransferDebitCurrency => new(transfer?.Source.Currency.Code),
            ExportColumn.TransferCreditMinor => new(transfer?.CreditedMinor.ToString(CultureInfo.InvariantCulture)),
            ExportColumn.TransferCreditCurrency => new(transfer?.Destination.Currency.Code),
            ExportColumn.TransferRateDate => new(transfer?.RateDate),
            ExportColumn.TransferRateSource => new(transfer?.RateSource),
            ExportColumn.TransferNotes => new(transfer?.Notes),
            ExportColumn.ExtraFields => new(child is null ? ExportExtras(entry.ExtraValues) : null),
            _ => throw new ArgumentOutOfRangeException(nameof(column))
        };
    }

    private string? ExportExtras(string? encoded)
    {
        if (encoded is null) return null;
        var values = ExtraFields.Decode(encoded);
        return System.Text.Json.JsonSerializer.Serialize(ledger.Document.ExtraFieldDefinitions
            .Where(item => values.ContainsKey(item.Id)).ToDictionary(item => item.Name, item => values[item.Id], StringComparer.Ordinal));
    }

    internal static string Heading(ExportColumn column, CultureInfo culture) => L.Get($"Export.Column.{column}", culture);
}
