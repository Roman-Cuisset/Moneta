using System.ComponentModel;

namespace Moneta.Core.Presentation;

public sealed partial class MainViewModel
{
    public IReadOnlyList<CategoryRule> CategoryRules => _document?.CategoryRules ?? [];
    public IReadOnlyList<LoanTerms> Loans => _document?.Loans ?? [];

    public int CopyBudgetsToYear(int sourceYear, int targetYear)
    {
        var document = CaptureDocument();
        var sources = Budgets.Where(b => b.Month.Year == sourceYear).ToArray();
        if (sources.Length == 0) return 0;
        var copies = sources.Select(b => BudgetAllocation.CopyToYear(b, targetYear)).ToArray();
        foreach (var copy in copies) copy.Validate(document);
        var before = DraftHistoryStart();
        _document = document with { Budgets = [.. Budgets, .. copies] };
        SynchronizePresentationCurrencies();
        CompleteDraft(before, "UndoRedo.AddBudget", copies.Length);
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Budgets)));
        return copies.Length;
    }

    public void PutCategoryRule(CategoryRule rule)
    {
        var document = CaptureDocument();
        var now = DateTimeOffset.UtcNow;
        var previous = CategoryRules.FirstOrDefault(r => r.Id == rule.Id);
        rule = rule with
        {
            CreatedUtc = previous?.CreatedUtc ?? (rule.CreatedUtc == default ? now : rule.CreatedUtc),
            ModifiedUtc = now
        };
        rule.Validate(document);
        var before = DraftHistoryStart();
        var updated = CategoryRules
            .Where(r => r.Id != rule.Id)
            .Append(rule)
            .OrderBy(r => r.Priority)
            .ThenBy(r => r.Id)
            .ToArray();
        _document = document with { CategoryRules = updated };
        CompleteDraft(before, previous is null ? "UndoRedo.AddRule" : "UndoRedo.EditRule");
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CategoryRules)));
    }

    public void RemoveCategoryRule(Guid id)
    {
        var document = CaptureDocument();
        if (!CategoryRules.Any(r => r.Id == id))
            throw new ArgumentException(L.Get("Rules.NotFound"), nameof(id));
        var before = DraftHistoryStart();
        _document = document with { CategoryRules = CategoryRules.Where(r => r.Id != id).ToArray() };
        CompleteDraft(before, "UndoRedo.DeleteRule");
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CategoryRules)));
    }

    public void ReorderCategoryRules(IReadOnlyList<Guid> orderedIds)
    {
        var document = CaptureDocument();
        var byId = CategoryRules.ToDictionary(r => r.Id);
        if (orderedIds.Count != byId.Count || orderedIds.Any(id => !byId.ContainsKey(id)))
            throw new ArgumentException(L.Get("Rules.NotFound"));
        var now = DateTimeOffset.UtcNow;
        var updated = orderedIds.Select((id, index) => byId[id] with { Priority = index, ModifiedUtc = now }).ToArray();
        var before = DraftHistoryStart();
        _document = document with { CategoryRules = updated };
        CompleteDraft(before, "UndoRedo.ReorderRules");
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CategoryRules)));
    }

    /// <summary>
    /// Atomically applies validated rule batch edits to the draft ledger.
    /// Compatible with Undo/Redo (Ctrl+Z / Ctrl+Y) and Save (Ctrl+S).
    /// </summary>
    public int ApplyRuleBatch(IReadOnlyList<RuleBatchItem> items)
    {
        var toApply = items.Where(i => i.Proposed is not null).ToArray();
        if (toApply.Length == 0) return 0;
        if (IsDemo) throw new InvalidOperationException(L.Get("MainViewModel.TheDemonstrationCannotBeRecordedInADocument"));
        if (!_pendingReconciliations.IsEmpty)
            throw new InvalidOperationException(L.Get("MainViewModel.FirstSaveTheReconciliationDraftWithCtrlS"));

        var document = CaptureDocument();
        FinancialRules.ValidateCatalog(document, allowLegacyFormulas: true);
        var changes = new Dictionary<Guid, TransactionChange>(_pending);
        var affectedAccounts = new HashSet<Guid>();
        var appliedCount = 0;

        foreach (var item in toApply)
        {
            var original = item.Original;
            var current = _pending.TryGetValue(original.Id, out var existing) ? existing.Value : original;
            if (current.IsDeleted) continue;
            EnsureOrdinaryTransaction(current.Id);
            EnsureNotReconciled(current);
            if (Allocations.Any(a => a.TransactionId == current.Id)) continue;

            var proposed = NextRevision(item.Proposed!, current);
            FinancialRules.ValidateTransaction(proposed, document);
            var expectedRevision = existing is not null ? existing.ExpectedRevision : original.Revision;
            changes[original.Id] = new TransactionChange(proposed, expectedRevision);
            affectedAccounts.Add(original.AccountId);
            appliedCount++;
        }

        if (appliedCount == 0) return 0;

        var selected = _selectedAccount ?? _ledgers[affectedAccounts.First()].Summary;
        PublishLedgerChanges(document, changes, _pendingTransfers, selected, affectedAccounts,
            _ => null, _selectedRow?.Transaction.Id, "UndoRedo.ApplyRules", appliedCount);
        return appliedCount;
    }

    public RuleMatchResult? MatchRule(RuleCandidate candidate) =>
        RuleEngine.Match(CategoryRules, candidate, System.Globalization.CultureInfo.InvariantCulture);

    public void PutLoan(LoanTerms loan)
    {
        var document = CaptureDocument();
        if (!document.Currencies.Any(c => c.Code == loan.CurrencyCode) &&
            CurrencyChoicesForNewUse().FirstOrDefault(c => c.Code == loan.CurrencyCode) is { } currency)
            document = document with { Currencies = [.. document.Currencies, currency] };
        var now = DateTimeOffset.UtcNow;
        var previous = Loans.FirstOrDefault(l => l.Id == loan.Id);
        loan = loan with
        {
            CreatedUtc = previous?.CreatedUtc ?? (loan.CreatedUtc == default ? now : loan.CreatedUtc),
            ModifiedUtc = now
        };
        loan.Validate(document);
        var before = DraftHistoryStart();
        _document = document with { Loans = [.. Loans.Where(l => l.Id != loan.Id), loan] };
        SynchronizePresentationCurrencies();
        CompleteDraft(before, previous is null ? "UndoRedo.AddLoan" : "UndoRedo.EditLoan");
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Loans)));
    }

    public void RemoveLoan(Guid id)
    {
        var document = CaptureDocument();
        if (!Loans.Any(l => l.Id == id))
            throw new ArgumentException(L.Get("Loan.NotFound"), nameof(id));
        var before = DraftHistoryStart();
        _document = document with { Loans = Loans.Where(l => l.Id != id).ToArray() };
        CompleteDraft(before, "UndoRedo.DeleteLoan");
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Loans)));
    }

    public int AddLoanSchedulePlans(IReadOnlyList<SchedulePlan> plans)
    {
        if (plans.Count == 0) return 0;
        var document = CaptureDocument();
        var before = DraftHistoryStart();
        _document = document with { Schedules = [.. Schedules, .. plans] };
        CompleteDraft(before, "UndoRedo.AddLoanSchedules", plans.Count);
        NotifySchedules();
        return plans.Count;
    }

    /// <summary>
    /// Atomically retires replaced active future loan schedules (preserving all posted
    /// history and decisions) and stages the updated loan schedule plans in a single
    /// Undo/Redo-compatible draft.
    /// </summary>
    public int ReplaceLoanSchedulePlans(IReadOnlyList<Guid> retirePlanIds, IReadOnlyList<SchedulePlan> newPlans)
    {
        if (retirePlanIds.Count == 0 && newPlans.Count == 0) return 0;
        var retireSet = retirePlanIds.ToHashSet();
        var document = CaptureDocument();
        var before = DraftHistoryStart();
        var updated = Schedules
            .Select(p => retireSet.Contains(p.Id) ? p with { Retired = true } : p)
            .Concat(newPlans)
            .ToArray();
        _document = document with { Schedules = updated };
        CompleteDraft(before, "UndoRedo.AddLoanSchedules", newPlans.Count);
        NotifySchedules();
        return newPlans.Count;
    }
}
