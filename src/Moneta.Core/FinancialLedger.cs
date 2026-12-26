namespace Moneta.Core;

public sealed record LedgerCategory(Guid Id, string Name, Guid? ParentId = null);
public sealed record LedgerPayee(Guid Id, string Name);
public sealed record PaymentMethod(Guid Id, string Name);

// Amount is a nonnegative magnitude; Direction alone determines its effect on the balance.
public sealed record TransactionDraft(
    DateOnly Date, decimal Amount, TransactionDirection Direction, string Label,
    string? PayeeName = null, string? CategoryName = null, string? SubcategoryName = null,
    string? PaymentMode = null, string? Notes = null)
{
    public string? ExtraValues { get; init; }
    public bool ReplacesExtraValues { get; init; }
}

// ExpectedRevision is zero only for an insertion; deletion retains the full record as a tombstone.
public sealed record TransactionChange(Transaction Value, long ExpectedRevision);

public sealed record LedgerPage(
    IReadOnlyList<Transaction> Transactions, decimal BalanceBeforePage,
    decimal AccountBalance, long TotalCount, int Offset)
{
    // Offset and row order follow the view. BalanceBeforePage always precedes the earliest row chronologically.
    public bool NewestFirst { get; init; }
    public AccountLedgerTotals? Totals { get; init; }
    public IReadOnlyDictionary<Guid, Guid> TransferIds { get; init; } = new Dictionary<Guid, Guid>();
}

// Storage supplies only the requested page; pending edits remain private to the workspace until Save.
public interface ILedgerSource
{
    LedgerPage ReadPage(Account account, int offset, int pageSize,
        IReadOnlyCollection<TransactionChange> pending, Guid? anchorId = null, bool newestFirst = false);
}

public interface IDraftHistoryBaseline
{
    void ValidateDraftHistoryReference();
}
