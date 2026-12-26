using System.ComponentModel;

namespace Moneta.Core.Presentation;

public sealed partial class MainViewModel
{
    private FinancialDocument? _savedDocument;

    public IReadOnlyList<SchedulePlan> Schedules => _document?.Schedules ?? [];
    public IReadOnlyList<ScheduleDecision> ScheduleHistory => _document?.ScheduleHistory ?? [];
    public ScheduleCalendar ScheduleCalendar() => new(Schedules, ScheduleHistory);

    public bool IsScheduleDecisionSaved(ScheduleDecision decision) =>
        _savedDocument?.ScheduleHistory.Contains(decision) == true;

    public SchedulePlan AddSchedule(ScheduleTerms terms, ScheduleRule rule, DateOnly first, DateOnly? end = null, bool automatic = false)
    {
        var document = CaptureDocument();
        var plan = new SchedulePlan(Guid.NewGuid(), terms, rule, first, end) { Automatic = automatic };
        var accounts = document.Accounts.ToDictionary(account => account.Id);
        plan.Validate(accounts);
        if (plan.Next is null) throw new ArgumentException(L.Get("MainViewModel.TheEndPrecedesTheFirstScheduledTransaction"));
        terms.Validate(accounts, active: true);
        StageSchedule(document with { Schedules = [.. Schedules, plan] }, "UndoRedo.AddSchedule");
        return plan;
    }

    public void EditSchedule(Guid id, ScheduleTerms terms, ScheduleRule rule, DateOnly next, DateOnly? end, bool? automatic = null)
    {
        var document = CaptureDocument();
        var existing = FindSchedule(id);
        var reanchor = existing.Rule != rule || existing.Next != next;
        var changed = existing with
        {
            Terms = terms,
            Rule = rule,
            Anchor = reanchor ? next : existing.Anchor,
            Cursor = reanchor ? 0 : existing.Cursor,
            Automatic = automatic ?? existing.Automatic,
            End = end,
            AmountSchedule = reanchor || terms.AmountMinor != existing.Terms.AmountMinor ? null : existing.AmountSchedule,
            DestinationSchedule = reanchor || terms.DestinationMinor != existing.Terms.DestinationMinor ? null : existing.DestinationSchedule
        };
        changed.Validate(document.Accounts.ToDictionary(account => account.Id));
        var handled = ScheduleHistory.Where(item => item.PlanId == id && item.Step == 1)
            .Select(item => item.OriginalDate).DefaultIfEmpty().Max();
        if (changed.Next is not { } date) throw new ArgumentException(L.Get("MainViewModel.TheEndIsAheadOfTheNextScheduled"));
        if (date <= handled) throw new ArgumentException(L.Get("MainViewModel.TheNextDateMustFollowTheOccurrencesThat"));
        if (changed != existing) StageSchedule(ReplacePlan(document, changed), "UndoRedo.EditSchedule");
    }

    public void SuspendSchedule(Guid id, bool suspended)
    {
        var plan = FindSchedule(id);
        if (plan.IsTemplate) throw Incompatible();
        if (plan.Suspended != suspended)
            StageSchedule(ReplacePlan(CaptureDocument(), plan with { Suspended = suspended }),
                suspended ? "UndoRedo.SuspendSchedule" : "UndoRedo.ResumeSchedule");
    }

    public void RetireSchedule(Guid id)
    {
        var plan = FindSchedule(id);
        StageSchedule(ReplacePlan(CaptureDocument(), plan with { Retired = true }), "UndoRedo.RetireSchedule");
    }

    public void DeferScheduleOccurrence(ScheduleOccurrence occurrence, DateOnly date)
    {
        var plan = CheckOccurrence(occurrence);
        if (date <= occurrence.Date) throw new ArgumentException(L.Get("MainViewModel.ChooseAPostScheduledTransactionCarryoverDate"));
        StageSchedule(RecordDecision(CaptureDocument(), plan, occurrence, date, ScheduleOutcome.Deferred, occurrence.Terms),
            "UndoRedo.DeferOccurrence");
    }

    public void SkipScheduleOccurrence(ScheduleOccurrence occurrence)
    {
        var plan = CheckOccurrence(occurrence);
        StageSchedule(RecordDecision(CaptureDocument(), plan, occurrence, occurrence.Date, ScheduleOutcome.Skipped, occurrence.Terms),
            "UndoRedo.SkipOccurrence");
    }

    public void PostScheduleOccurrence(ScheduleOccurrence occurrence, ScheduleTerms terms, DateOnly date, string? rateSource = null)
    {
        var plan = CheckOccurrence(occurrence);
        var document = TransferContext();
        if (date == default || terms.Kind != occurrence.Terms.Kind || terms.AccountId != occurrence.Terms.AccountId ||
            terms.DestinationId != occurrence.Terms.DestinationId)
            throw new ArgumentException(L.Get("MainViewModel.ConfirmADateAndKeepTheAccountsOf"));
        var accounts = document.Accounts.ToDictionary(account => account.Id);
        terms.Validate(accounts, active: true, posting: true);
        var source = accounts[terms.AccountId];
        var amount = ExactMoney.FromMinorUnits(terms.AmountMinor, source.Currency);
        if (terms.Kind == ScheduleKind.Transfer)
        {
            var destination = accounts[terms.DestinationId!.Value];
            var received = ExactMoney.FromMinorUnits(terms.DestinationMinor ?? terms.AmountMinor, destination.Currency);
            var fee = terms.FeeAccountId is { } feeId ? ExactMoney.FromMinorUnits(terms.FeeMinor, accounts[feeId].Currency) : 0m;
            var transfer = BuildTransfer(new(source.Id, destination.Id, date, amount, received, terms.Label, terms.Notes,
                RateSource: rateSource, FeeAccountId: terms.FeeAccountId, FeeAmount: fee), document, null);
            var metadata = RecordDecision(document, plan, occurrence, date, ScheduleOutcome.Posted, terms,
                transfer: transfer.Value.Id, rateSource: transfer.Value.RateSource);
            StageTransfer(metadata, transfer, 0, "UndoRedo.PostOccurrence");
        }
        else
        {
            var catalog = new DraftCatalog(document);
            var transaction = catalog.Build(source, new(date, amount,
                terms.Kind == ScheduleKind.Income ? TransactionDirection.Credit : TransactionDirection.Debit,
                terms.Label, terms.Payee, terms.Category, terms.Subcategory, terms.Method, terms.Notes));
            var metadata = RecordDecision(catalog.Capture(), plan, occurrence, date, ScheduleOutcome.Posted, terms,
                transaction: transaction.Id);
            Stage(metadata, new(transaction, 0), transaction.Id, "UndoRedo.PostOccurrence");
        }
        NotifySchedules();
    }

    private SchedulePlan FindSchedule(Guid id) => Schedules.SingleOrDefault(plan => plan.Id == id && !plan.Retired)
        ?? throw new InvalidOperationException(L.Get("MainViewModel.ThisProgrammingIsMissingOrDeleted"));

    private SchedulePlan CheckOccurrence(ScheduleOccurrence occurrence)
    {
        var plan = FindSchedule(occurrence.PlanId);
        if (plan.Suspended) throw new InvalidOperationException(L.Get("MainViewModel.TakeOverTheProgrammingBeforeProcessingItsScheduled"));
        if (occurrence.PreviousStep == 0 && occurrence.Number == plan.NextNumber &&
            plan.Next == occurrence.Date && occurrence.OriginalDate == occurrence.Date && occurrence.Terms == plan.TermsAt(plan.Cursor))
            return plan;
        var last = ScheduleHistory.Where(item => item.PlanId == plan.Id && item.Number == occurrence.Number)
            .MaxBy(item => item.Step);
        if (last is { Outcome: ScheduleOutcome.Deferred } && last.Step == occurrence.PreviousStep &&
            last.Date == occurrence.Date && last.OriginalDate == occurrence.OriginalDate && last.Terms == occurrence.Terms)
            return plan;
        throw new InvalidOperationException(L.Get("MainViewModel.ThisOccurrenceHasChangedHasAlreadyBeenDealt"));
    }

    private static FinancialDocument ReplacePlan(FinancialDocument document, SchedulePlan plan) =>
        document with { Schedules = document.Schedules.Select(item => item.Id == plan.Id ? plan : item).ToArray() };

    private static FinancialDocument RecordDecision(FinancialDocument document, SchedulePlan plan, ScheduleOccurrence occurrence,
        DateOnly date, ScheduleOutcome outcome, ScheduleTerms terms, Guid? transaction = null, Guid? transfer = null, string? rateSource = null)
    {
        if (!occurrence.IsDeferred)
            document = ReplacePlan(document, plan with { Cursor = checked(plan.Cursor + 1), NextNumber = checked(plan.NextNumber + 1) });
        return document with { ScheduleHistory = [.. document.ScheduleHistory,
            new(plan.Id, occurrence.Number, checked(occurrence.PreviousStep + 1), occurrence.OriginalDate, date,
                outcome, DateTimeOffset.UtcNow, terms, transaction, transfer, rateSource)] };
    }

    private void StageSchedule(FinancialDocument document, string historyAction)
    {
        var before = DraftHistoryStart();
        _document = document;
        CompleteDraft(before, historyAction);
        NotifySchedules();
    }

    private void NotifySchedules() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Schedules)));

    private void ProtectScheduledDraft(Guid id, bool transfer)
    {
        if (ScheduleHistory.Any(decision => (transfer ? decision.TransferId : decision.TransactionId) == id &&
            !IsScheduleDecisionSaved(decision)))
            throw new InvalidOperationException(L.Get("MainViewModel.ThisDraftBelongsToTheScheduleSaveIt"));
    }
}
