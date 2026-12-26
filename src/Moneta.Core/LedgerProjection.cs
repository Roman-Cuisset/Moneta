namespace Moneta.Core;

// Copies only reference metadata. A failed draft never changes the live catalogue.
internal sealed class DraftCatalog(FinancialDocument document)
{
    private readonly Dictionary<(Guid?, string), LedgerCategory> _categories =
        document.Categories.ToDictionary(value => (value.ParentId, FinancialRules.NameKey(value.Name)));
    private readonly Dictionary<string, LedgerPayee> _payees = document.Payees.ToDictionary(value => FinancialRules.NameKey(value.Name));
    private readonly Dictionary<string, PaymentMethod> _methods = document.PaymentMethods.ToDictionary(value => FinancialRules.NameKey(value.Name));

    public FinancialDocument Capture() => document with
    {
        Categories = _categories.Values.ToArray(), Payees = _payees.Values.ToArray(), PaymentMethods = _methods.Values.ToArray()
    };

    public Transaction Build(Account account, TransactionDraft draft, Transaction? previous = null)
    {
        ArgumentNullException.ThrowIfNull(draft);
        var payee = ResolvePayee(draft.PayeeName);
        var category = ResolveCategory(draft.CategoryName, null);
        if (!string.IsNullOrWhiteSpace(draft.SubcategoryName) && category is null)
            throw new ArgumentException(L.Get("LedgerProjection.ChooseACategoryForTheSubcategory"), nameof(draft));
        var subcategory = ResolveCategory(draft.SubcategoryName, category?.Id);
        var method = ResolveMethod(draft.PaymentMode);
        var now = DateTimeOffset.UtcNow;
        if (previous is not null && now < previous.ModifiedUtc) now = previous.ModifiedUtc;
        return new Transaction(previous?.Id ?? Guid.NewGuid(), account.Id, draft.Date,
            draft.Label?.Trim() ?? string.Empty, new Payee(payee?.Name ?? string.Empty),
            new Category(category?.Name ?? string.Empty) { Subcategory = subcategory?.Name },
            draft.Amount, account.Currency, draft.Direction, previous?.Status ?? ReconciliationStatus.Unmarked,
            draft.Notes ?? string.Empty)
        {
            PayeeId = payee?.Id, CategoryId = category?.Id, SubcategoryId = subcategory?.Id,
            PaymentMethodId = method?.Id, PaymentMode = method?.Name,
            CreatedUtc = previous?.CreatedUtc ?? now, ModifiedUtc = now,
            Revision = previous?.Revision ?? 1,
            MarkedOn = previous?.MarkedOn, ReconciliationId = previous?.ReconciliationId,
            ExtraValues = ExtraFields.Calculate(document.ExtraFieldDefinitions,
                draft.ReplacesExtraValues ? draft.ExtraValues : previous?.ExtraValues,
                draft.Direction == TransactionDirection.Debit ? -draft.Amount : draft.Amount)
        };
    }

    private LedgerPayee? ResolvePayee(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        var key = FinancialRules.NameKey(name);
        if (_payees.TryGetValue(key, out var result)) return result;
        result = new LedgerPayee(Guid.NewGuid(), FinancialRules.CleanName(name));
        _payees.Add(key, result);
        return result;
    }

    private PaymentMethod? ResolveMethod(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        var key = FinancialRules.NameKey(name);
        if (_methods.TryGetValue(key, out var result)) return result;
        result = new PaymentMethod(Guid.NewGuid(), FinancialRules.CleanName(name));
        _methods.Add(key, result);
        return result;
    }

    internal LedgerCategory? ResolveCategory(string? name, Guid? parentId)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        var key = (parentId, FinancialRules.NameKey(name));
        if (_categories.TryGetValue(key, out var result)) return result;
        result = new LedgerCategory(Guid.NewGuid(), FinancialRules.CleanName(name), parentId);
        _categories.Add(key, result);
        return result;
    }
}

internal static class LedgerProjection
{
    // Used only before a document has storage: this sequence contains pending inserts, never a persisted ledger.
    public static LedgerPage ReadPending(Account account, int offset, int pageSize,
        IReadOnlyCollection<TransactionChange> pending, Guid? anchorId, bool newestFirst)
    {
        var transactions = pending.Select(change => change.Value)
            .Where(value => value.AccountId == account.Id && !value.IsDeleted)
            .OrderBy(value => value.Date).ThenBy(value => value.CreatedUtc)
            .ThenBy(value => value.Id.ToString("D"), StringComparer.Ordinal).ToArray();
        if (anchorId is { } anchor)
        {
            var index = Array.FindIndex(transactions, value => value.Id == anchor);
            if (index >= 0) offset = (newestFirst ? transactions.Length - 1 - index : index) / pageSize * pageSize;
        }
        offset = transactions.Length == 0 ? 0 : Math.Min(offset, (transactions.Length - 1) / pageSize * pageSize);
        var chronologicalStart = newestFirst ? Math.Max(0, transactions.Length - offset - pageSize) : offset;
        var chronologicalEnd = chronologicalStart + Math.Min(pageSize, transactions.Length - offset);
        var balance = account.OpeningBalance;
        var before = balance;
        var pointed = account.OpeningBalance;
        var page = new List<Transaction>(pageSize);
        for (var index = 0; index < transactions.Length; index++)
        {
            if (index == chronologicalStart) before = balance;
            var transaction = transactions[index];
            balance = checked(balance + FinancialRules.SignedAmount(transaction));
            if (transaction.Status != ReconciliationStatus.Unmarked)
                pointed = checked(pointed + FinancialRules.SignedAmount(transaction));
            if (index >= chronologicalStart && index < chronologicalEnd)
                page.Add(transaction);
        }
        if (newestFirst) page.Reverse();
        return new LedgerPage(page.AsReadOnly(), before, balance, transactions.LongLength, offset)
        {
            NewestFirst = newestFirst, Totals = new AccountLedgerTotals(balance, pointed, checked(balance - pointed))
        };
    }
}
