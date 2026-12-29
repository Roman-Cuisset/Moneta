using System.Globalization;

namespace Moneta.Core;

public enum RuleTextOperator { Contains = 0, Equals = 1, StartsWith = 2, EndsWith = 3 }

public enum RuleDirectionMatch { Any = 0, Debit = 1, Credit = 2 }

public sealed record RuleConditions(
    RuleTextOperator PayeeOperator = RuleTextOperator.Contains,
    string? PayeeValue = null,
    RuleTextOperator LabelOperator = RuleTextOperator.Contains,
    string? LabelValue = null,
    RuleTextOperator MethodOperator = RuleTextOperator.Contains,
    string? MethodValue = null,
    IReadOnlyList<Guid>? AccountIds = null,
    IReadOnlyList<string>? CurrencyCodes = null,
    RuleDirectionMatch Direction = RuleDirectionMatch.Any,
    long? ExactAmountMinor = null,
    long? MinAmountMinor = null,
    long? MaxAmountMinor = null,
    bool CaseSensitive = false,
    bool IgnoreAccents = true)
{
    public bool HasAnyCondition =>
        !string.IsNullOrWhiteSpace(PayeeValue) ||
        !string.IsNullOrWhiteSpace(LabelValue) ||
        !string.IsNullOrWhiteSpace(MethodValue) ||
        AccountIds is { Count: > 0 } ||
        CurrencyCodes is { Count: > 0 } ||
        Direction != RuleDirectionMatch.Any ||
        ExactAmountMinor.HasValue ||
        MinAmountMinor.HasValue ||
        MaxAmountMinor.HasValue;

    public void Validate()
    {
        if (!Enum.IsDefined(PayeeOperator) || !Enum.IsDefined(LabelOperator) || !Enum.IsDefined(MethodOperator) || !Enum.IsDefined(Direction))
            throw new ArgumentException(L.Get("Rules.InvalidOperator"));
        if (PayeeValue?.Length > 200 || LabelValue?.Length > 240 || MethodValue?.Length > 120)
            throw new ArgumentException(L.Get("Rules.ValueTooLong"));
        if (ExactAmountMinor is < 0 || MinAmountMinor is < 0 || MaxAmountMinor is < 0)
            throw new ArgumentException(L.Get("Rules.InvalidAmount"));
        if (MinAmountMinor.HasValue && MaxAmountMinor.HasValue && MinAmountMinor > MaxAmountMinor)
            throw new ArgumentException(L.Get("Rules.InvalidRange"));
        if (!HasAnyCondition)
            throw new ArgumentException(L.Get("Rules.EmptyConditions"));
    }
}

public sealed record CategoryRule(
    Guid Id,
    string Name,
    int Priority,
    bool Enabled,
    RuleConditions Conditions,
    Guid? CategoryId = null,
    Guid? SubcategoryId = null,
    Guid? PayeeId = null,
    Guid? PaymentMethodId = null,
    DateTimeOffset CreatedUtc = default,
    DateTimeOffset ModifiedUtc = default)
{
    public void Validate(FinancialDocument document)
    {
        if (Id == Guid.Empty || string.IsNullOrWhiteSpace(Name) || Name.Length > 120 || Name.Contains('\0'))
            throw new ArgumentException(L.Get("Rules.InvalidName"));
        if (Priority < 0) throw new ArgumentException(L.Get("Rules.InvalidPriority"));
        Conditions.Validate();
        if (CategoryId is null && SubcategoryId is null && PayeeId is null && PaymentMethodId is null)
            throw new ArgumentException(L.Get("Rules.EmptyAction"));
        if (CategoryId is { } cat && !document.Categories.Any(c => c.Id == cat && c.ParentId is null))
            throw new ArgumentException(L.Get("Rules.CategoryNotFound"));
        if (SubcategoryId is { } sub && (CategoryId is null || !document.Categories.Any(c => c.Id == sub && c.ParentId == CategoryId)))
            throw new ArgumentException(L.Get("Rules.SubcategoryNotFound"));
        if (PayeeId is { } p && !document.Payees.Any(x => x.Id == p))
            throw new ArgumentException(L.Get("Rules.PayeeNotFound"));
        if (PaymentMethodId is { } m && !document.PaymentMethods.Any(x => x.Id == m))
            throw new ArgumentException(L.Get("Rules.MethodNotFound"));
        if (Conditions.AccountIds is { Count: > 0 } accts &&
            accts.Any(id => !document.Accounts.Any(a => a.Id == id)))
            throw new ArgumentException(L.Get("MonetaFile.SelectedAccountMissing"));
    }
}

public sealed record RuleCandidate(
    Guid AccountId,
    string CurrencyCode,
    TransactionDirection Direction,
    long AmountMinor,
    string? Payee,
    string? Label,
    string? PaymentMethod);

public sealed record RuleMatchResult(
    CategoryRule Rule,
    Guid? CategoryId,
    Guid? SubcategoryId,
    Guid? PayeeId,
    Guid? PaymentMethodId,
    IReadOnlyList<Guid> ConflictingRuleIds);

public sealed record RuleBatchItem(
    Transaction Original,
    Transaction? Proposed,
    CategoryRule? MatchedRule,
    string? SkipReason);

/// <summary>
/// Deterministic, 100% local categorization rule engine.
/// Evaluates enabled rules sorted by ascending Priority (tie-broken by Id).
/// First matching rule wins; conflicting lower-priority rules are surfaced transparently.
/// Never modifies amounts, native currencies, dates, transfer links, splits, or reconciled rows.
/// </summary>
public static class RuleEngine
{
    /// <summary>
    /// Matches enabled rules deterministically against <paramref name="candidate"/>.
    /// Defaults to <see cref="CultureInfo.InvariantCulture"/> so switching the UI display language
    /// never silently changes the outcome of saved rules (including Turkish dotted/dotless I).
    /// Pass an explicit <paramref name="culture"/> only when culture-specific matching is intended.
    /// </summary>
    public static RuleMatchResult? Match(
        IReadOnlyList<CategoryRule> rules,
        RuleCandidate candidate,
        CultureInfo? culture = null)
    {
        if (rules.Count == 0) return null;
        var compareInfo = (culture ?? CultureInfo.InvariantCulture).CompareInfo;
        var ordered = rules
            .Where(r => r.Enabled)
            .OrderBy(r => r.Priority)
            .ThenBy(r => r.Id)
            .ToArray();

        CategoryRule? winner = null;
        List<Guid>? conflicts = null;

        foreach (var rule in ordered)
        {
            if (!Matches(rule.Conditions, candidate, compareInfo)) continue;
            if (winner is null)
            {
                winner = rule;
            }
            else if (Conflicts(winner, rule))
            {
                conflicts ??= [];
                conflicts.Add(rule.Id);
            }
        }

        return winner is null
            ? null
            : new(winner, winner.CategoryId, winner.SubcategoryId, winner.PayeeId, winner.PaymentMethodId,
                conflicts is null ? [] : conflicts.AsReadOnly());
    }

    private static bool Conflicts(CategoryRule a, CategoryRule b) =>
        (a.CategoryId.HasValue && b.CategoryId.HasValue && a.CategoryId != b.CategoryId) ||
        (a.SubcategoryId.HasValue && b.SubcategoryId.HasValue && a.SubcategoryId != b.SubcategoryId) ||
        (a.PayeeId.HasValue && b.PayeeId.HasValue && a.PayeeId != b.PayeeId) ||
        (a.PaymentMethodId.HasValue && b.PaymentMethodId.HasValue && a.PaymentMethodId != b.PaymentMethodId);

    private static bool Matches(RuleConditions c, RuleCandidate candidate, CompareInfo compareInfo)
    {
        if (c.AccountIds is { Count: > 0 } accts && !accts.Contains(candidate.AccountId)) return false;
        if (c.CurrencyCodes is { Count: > 0 } curs && !curs.Contains(candidate.CurrencyCode, StringComparer.Ordinal)) return false;
        if (c.Direction == RuleDirectionMatch.Debit && candidate.Direction != TransactionDirection.Debit) return false;
        if (c.Direction == RuleDirectionMatch.Credit && candidate.Direction != TransactionDirection.Credit) return false;
        if (c.ExactAmountMinor is { } exact && candidate.AmountMinor != exact) return false;
        if (c.MinAmountMinor is { } min && candidate.AmountMinor < min) return false;
        if (c.MaxAmountMinor is { } max && candidate.AmountMinor > max) return false;

        var options = CompareOptions.None;
        if (!c.CaseSensitive) options |= CompareOptions.IgnoreCase;
        if (c.IgnoreAccents) options |= CompareOptions.IgnoreNonSpace;

        if (!MatchText(c.PayeeValue, candidate.Payee, c.PayeeOperator, compareInfo, options)) return false;
        if (!MatchText(c.LabelValue, candidate.Label, c.LabelOperator, compareInfo, options)) return false;
        if (!MatchText(c.MethodValue, candidate.PaymentMethod, c.MethodOperator, compareInfo, options)) return false;
        return true;
    }

    private static bool MatchText(string? pattern, string? value, RuleTextOperator op, CompareInfo compareInfo, CompareOptions options)
    {
        if (string.IsNullOrWhiteSpace(pattern)) return true;
        var text = value ?? string.Empty;
        return op switch
        {
            RuleTextOperator.Equals => compareInfo.Compare(text, pattern, options) == 0,
            RuleTextOperator.StartsWith => compareInfo.IsPrefix(text, pattern, options),
            RuleTextOperator.EndsWith => compareInfo.IsSuffix(text, pattern, options),
            _ => compareInfo.IndexOf(text, pattern, options) >= 0
        };
    }

    /// <summary>
    /// Applies a rule match to a draft ONLY for fields that are currently empty/unset.
    /// Manual choices and intentionally prefilled BankPerfect fields are never overwritten.
    /// </summary>
    public static TransactionDraft ApplyToDraft(
        TransactionDraft draft,
        RuleMatchResult match,
        FinancialDocument document)
    {
        var categoryName = draft.CategoryName;
        var subcategoryName = draft.SubcategoryName;
        var payeeName = draft.PayeeName;
        var methodName = draft.PaymentMode;

        if (string.IsNullOrWhiteSpace(categoryName) && match.CategoryId is { } catId)
        {
            var cat = document.Categories.FirstOrDefault(c => c.Id == catId);
            if (cat is not null)
            {
                categoryName = cat.Name;
                if (string.IsNullOrWhiteSpace(subcategoryName) && match.SubcategoryId is { } subId)
                {
                    var sub = document.Categories.FirstOrDefault(c => c.Id == subId);
                    if (sub is not null) subcategoryName = sub.Name;
                }
            }
        }
        if (string.IsNullOrWhiteSpace(payeeName) && match.PayeeId is { } pId)
            payeeName = document.Payees.FirstOrDefault(p => p.Id == pId)?.Name;
        if (string.IsNullOrWhiteSpace(methodName) && match.PaymentMethodId is { } mId)
            methodName = document.PaymentMethods.FirstOrDefault(m => m.Id == mId)?.Name;

        return draft with
        {
            CategoryName = categoryName,
            SubcategoryName = subcategoryName,
            PayeeName = payeeName,
            PaymentMode = methodName
        };
    }

    /// <summary>
    /// Previews rule application on a collection of existing transactions while strictly
    /// protecting deleted, reconciled (R), transfer-linked, and split operations.
    /// </summary>
    public static IReadOnlyList<RuleBatchItem> PreviewBatch(
        IReadOnlyList<CategoryRule> rules,
        IReadOnlyList<Transaction> transactions,
        FinancialDocument document,
        IReadOnlySet<Guid> transferTransactionIds,
        IReadOnlySet<Guid> splitTransactionIds,
        bool overwriteExistingCategory = false,
        CultureInfo? culture = null)
    {
        var categories = document.Categories.ToDictionary(c => c.Id);
        var payees = document.Payees.ToDictionary(p => p.Id);
        var methods = document.PaymentMethods.ToDictionary(m => m.Id);
        var results = new List<RuleBatchItem>(transactions.Count);

        foreach (var tx in transactions)
        {
            if (tx.IsDeleted)
            {
                results.Add(new(tx, null, null, L.Get("Rules.SkipDeleted")));
                continue;
            }
            if (tx.Status == ReconciliationStatus.Reconciled)
            {
                results.Add(new(tx, null, null, L.Get("Rules.SkipReconciled")));
                continue;
            }
            if (transferTransactionIds.Contains(tx.Id))
            {
                results.Add(new(tx, null, null, L.Get("Rules.SkipTransfer")));
                continue;
            }
            if (splitTransactionIds.Contains(tx.Id))
            {
                results.Add(new(tx, null, null, L.Get("Rules.SkipSplit")));
                continue;
            }

            var candidate = new RuleCandidate(
                tx.AccountId,
                tx.Currency.Code,
                tx.Direction,
                ExactMoney.ToMinorUnits(tx.Amount, tx.Currency),
                tx.Payee.Name,
                tx.Label,
                tx.PaymentMode);

            var match = Match(rules, candidate, culture);
            if (match is null)
            {
                results.Add(new(tx, null, null, L.Get("Rules.SkipNoMatch")));
                continue;
            }

            var nextCategory = tx.Category;
            var nextCategoryId = tx.CategoryId;
            var nextSubcategoryId = tx.SubcategoryId;
            var changed = false;

            if (match.CategoryId is { } catId && categories.TryGetValue(catId, out var cat) && cat.ParentId is null)
            {
                var hasManual = !string.IsNullOrWhiteSpace(tx.Category.Name);
                if (!hasManual || overwriteExistingCategory)
                {
                    var sub = match.SubcategoryId is { } subId &&
                        categories.TryGetValue(subId, out var foundSub) && foundSub.ParentId == cat.Id
                        ? foundSub
                        : null;
                    var subName = sub?.Name;
                    if (nextCategory.Name != cat.Name || nextCategory.Subcategory != subName ||
                        nextCategoryId != cat.Id || nextSubcategoryId != sub?.Id)
                    {
                        nextCategory = new Category(cat.Name) { Subcategory = subName };
                        nextCategoryId = cat.Id;
                        nextSubcategoryId = sub?.Id;
                        changed = true;
                    }
                }
            }

            var nextPayee = tx.Payee;
            var nextPayeeId = tx.PayeeId;
            if (match.PayeeId is { } pId && payees.TryGetValue(pId, out var payee) &&
                string.IsNullOrWhiteSpace(tx.Payee.Name))
            {
                nextPayee = new Payee(payee.Name);
                nextPayeeId = payee.Id;
                changed = true;
            }

            var nextMethod = tx.PaymentMode;
            var nextMethodId = tx.PaymentMethodId;
            if (match.PaymentMethodId is { } mId && methods.TryGetValue(mId, out var method) &&
                string.IsNullOrWhiteSpace(tx.PaymentMode))
            {
                nextMethod = method.Name;
                nextMethodId = method.Id;
                changed = true;
            }

            if (!changed)
            {
                results.Add(new(tx, null, match.Rule, L.Get("Rules.SkipAlreadySet")));
                continue;
            }

            results.Add(new(tx, tx with
            {
                Category = nextCategory,
                CategoryId = nextCategoryId,
                SubcategoryId = nextSubcategoryId,
                Payee = nextPayee,
                PayeeId = nextPayeeId,
                PaymentMode = nextMethod,
                PaymentMethodId = nextMethodId
            }, match.Rule, null));
        }

        return results.AsReadOnly();
    }
}
