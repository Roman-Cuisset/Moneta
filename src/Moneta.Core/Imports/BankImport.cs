namespace Moneta.Core.Imports;

public enum BankImportFormat { Csv, Qif, Ofx }
public enum ImportEncoding { Automatic, Utf8, Windows1252, Windows1251 }

public sealed record CsvColumns(int Date = 1, int Label = 2, int Amount = 3, int Debit = 0, int Credit = 0,
    int Currency = 0, int Payee = 0, int Category = 0, int Subcategory = 0, int Payment = 0,
    int BankReference = 0, int Comment = 0, int Account = 0);

public sealed record BankImportOptions(BankImportFormat Format, ImportEncoding Encoding = ImportEncoding.Automatic,
    string Separator = "", bool Header = true, string DateFormat = "dd/MM/yyyy", string DecimalSeparator = ".",
    CsvColumns? Columns = null)
{
    public CsvColumns Mapping => Columns ?? new();

    public void Validate()
    {
        if (!Enum.IsDefined(Format) || !Enum.IsDefined(Encoding) || Separator is not ("" or "," or ";" or "\t") ||
            DateFormat is null || DateFormat.Length is < 1 or > 40 || DecimalSeparator is not ("." or ",") || Mapping.Date < 1 ||
            new[] { Mapping.Date, Mapping.Label, Mapping.Amount, Mapping.Debit, Mapping.Credit, Mapping.Currency,
                Mapping.Payee, Mapping.Category, Mapping.Subcategory, Mapping.Payment, Mapping.BankReference, Mapping.Comment,
                Mapping.Account }.Any(index => index is < 0 or > 512) ||
            Format == BankImportFormat.Csv && (Mapping.Amount > 0) == (Mapping.Debit > 0 || Mapping.Credit > 0))
            throw new ArgumentException(L.Get("BankImport.OptionsInvalid"));
    }
}

public enum ImportReferenceKind { Payee, Category, Subcategory, Payment }

public sealed record ImportReferenceRule(ImportReferenceKind Kind, string Source, Guid TargetId);

public sealed record BankImportProfile(Guid Id, string Name, BankImportOptions Options,
    IReadOnlyList<ImportReferenceRule>? References = null);

public sealed record BankImportAccount(string Key, string Label, string? CurrencyCode,
    decimal? StatementBalance = null, DateOnly? BalanceDate = null);

public sealed record BankImportSplit(string Category, string? Subcategory, decimal SignedAmount, string? Memo);

public sealed record BankImportRow(int Line, string AccountKey, string? CurrencyCode, TransactionDraft? Draft,
    string? ExternalId = null, string? BankReference = null, ReconciliationStatus Status = ReconciliationStatus.Unmarked,
    IReadOnlyList<BankImportSplit>? Splits = null, string? TransferReference = null, string? Issue = null);

public sealed record BankImportStatement(BankImportFormat Format, string Sha256, IReadOnlyList<BankImportAccount> Accounts,
    IReadOnlyList<BankImportRow> Rows, IReadOnlyList<ImportReferenceRule>? References = null);

public sealed record BankImportDestination(string SourceKey, Guid AccountId, AccountProperties? NewAccount = null,
    Currency? Currency = null, decimal OpeningBalance = 0);

public enum ImportDuplicate { New, Probable, Ambiguous, Certain, Invalid, Excluded }

public sealed record BankImportPreviewRow(BankImportRow Source, Account? Destination, Guid Id, ImportDuplicate State, string? Detail)
{
    public bool CanInclude => State is ImportDuplicate.New or ImportDuplicate.Probable or ImportDuplicate.Ambiguous;
}

public sealed record BankImportPreview(BankImportStatement Statement, IReadOnlyList<BankImportDestination> Mapping,
    IReadOnlyList<BankImportPreviewRow> Rows);

public interface IBankImportLedger
{
    IReadOnlyList<Transaction> ReadImportCandidates(IReadOnlyCollection<Guid> ids, IReadOnlySet<Guid> accountIds,
        DateOnly from, DateOnly through, CancellationToken token);
}
