namespace Moneta.Core;

public sealed record AccountHistory(long Entries = 0, long DeletedEntries = 0, long IncomingTransfers = 0,
    long OutgoingTransfers = 0, long TransferFees = 0, long Reconciliations = 0, bool InheritedReconciliation = false,
    bool Imported = false)
{
    public bool HasReconciliation => Reconciliations != 0 || InheritedReconciliation;
    public bool HasLedger => Entries != 0 || DeletedEntries != 0 || HasReconciliation;
}

public sealed record AccountUsage(AccountHistory History, int DraftEntries, int Schedules, int ActiveSchedules,
    int Budgets, int FrozenReports, bool ReconciliationDraft, bool HistoryUnavailable, bool SavedBudgetReference,
    decimal OpeningBalance, decimal SavedOpeningBalance,
    int Portfolios = 0, int Loans = 0, int CategoryRules = 0,
    bool SavedPortfolioReference = false, bool SavedLoanReference = false, bool SavedRuleReference = false)
{
    private bool HasHistory => HistoryUnavailable || History.HasLedger || History.Imported || DraftEntries != 0 || ReconciliationDraft;

    private bool HasDependencies => HasHistory || Schedules != 0 || Budgets != 0 || FrozenReports != 0 ||
        Portfolios != 0 || Loans != 0 || CategoryRules != 0;

    public string? CurrencyBlocker => HasDependencies || SavedBudgetReference ||
        SavedPortfolioReference || SavedLoanReference || SavedRuleReference
        ? L.Get("AccountManagement.CurrencyLocked") : null;

    public string? OpeningBlocker => HistoryUnavailable || History.HasReconciliation || ReconciliationDraft
        ? L.Get("AccountManagement.OpeningLocked") : null;

    public string? DeletionBlocker => OpeningBalance != 0
        ? L.Get("AccountManagement.DeletionOpening")
        : SavedOpeningBalance != 0 ? L.Get("AccountManagement.SaveZeroOpening")
        : HasDependencies ? L.Get("AccountManagement.DeletionLocked") : null;

    public static int CountActiveSchedules(FinancialDocument document, Guid id)
    {
        var deferredPlans = document.ScheduleHistory.GroupBy(item => (item.PlanId, item.Number))
            .Select(items => items.MaxBy(item => item.Step)!)
            .Where(item => item.Outcome == ScheduleOutcome.Deferred)
            .ToLookup(item => item.PlanId);
        return document.Schedules.Count(plan => !plan.Retired && !plan.Suspended &&
            (plan.Next is not null && plan.Terms.Uses(id) || deferredPlans[plan.Id].Any(item => item.Terms.Uses(id))));
    }
}
