namespace Moneta.Core.Presentation;

public sealed partial class MainViewModel
{
    public SchedulePlan ScheduleSeed(TransactionSelection selection)
    {
        var row = OrdinarySelection([selection]).Single();
        if (Allocations.Any(x => x.TransactionId == row.Id)) throw Incompatible();
        var terms = new ScheduleTerms(row.Direction == TransactionDirection.Credit ? ScheduleKind.Income : ScheduleKind.Expense,
            row.AccountId, ExactMoney.ToMinorUnits(row.Amount, row.Currency), row.Label, row.Details,
            row.PayeeId == null ? null : row.Payee.Name, row.CategoryId == null ? null : row.Category.Name,
            row.Category.Subcategory, row.PaymentMode);
        terms.Validate(CaptureDocument().Accounts.ToDictionary(x => x.Id), active: true);
        return new(Guid.NewGuid(), terms, new(ScheduleUnit.Month), row.Date);
    }

    public void SaveTemplate(TransactionSelection selection)
    {
        var seed = ScheduleSeed(selection) with { Suspended = true, IsTemplate = true };
        StageSchedule(CaptureDocument() with { Schedules = [.. Schedules, seed] }, "Advanced.Template");
    }

    public TransactionDraft TemplateDraft(Guid id, DateOnly date)
    {
        var plan = FindSchedule(id);
        var account = EditableAccount();
        var terms = plan.Terms;
        if (!plan.IsTemplate || terms.AccountId != account.Id) throw Incompatible();
        return new(date, ExactMoney.FromMinorUnits(terms.AmountMinor, account.Currency),
            terms.Kind == ScheduleKind.Income ? TransactionDirection.Credit : TransactionDirection.Debit,
            terms.Label, terms.Payee, terms.Category, terms.Subcategory, terms.Method, terms.Notes);
    }

    public ScheduleOccurrence[] DueAutomatic(DateOnly today)
    {
        var plans = Schedules.Where(p => p.Automatic && !p.Retired && !p.Suspended).ToArray();
        var ids = plans.Select(p => p.Id).ToHashSet();
        return new ScheduleCalendar(plans, ScheduleHistory.Where(x => ids.Contains(x.PlanId)).ToArray())
            .Between(DateOnly.MinValue, today).Take(100).ToArray();
    }

    // Work on an isolated projection. A rejected occurrence must not advance any cursor.
    public void StageAutomatic(IReadOnlyList<ScheduleOccurrence> preview, DateOnly today)
    {
        if (IsDirty || preview.Count == 0 || !DueAutomatic(today).SequenceEqual(preview) ||
            today > DateOnly.FromDateTime(DateTime.Today)) throw Incompatible();
        var document = TransferContext();
        var trial = new MainViewModel(document, _source, _newestFirst);
        foreach (var item in preview)
            trial.PostScheduleOccurrence(item, item.Terms, item.Date, L.Get("Advanced.Fixed"));
        var selected = _selectedAccount ?? _ledgers[preview[0].Terms.AccountId].Summary;
        PublishLedgerChanges(trial.CaptureDocument(), trial._pending, trial._pendingTransfers, selected,
            trial._pending.Values.Select(x => x.Value.AccountId), _ => null, null, "Advanced.Due");
        NotifySchedules();
    }
}
