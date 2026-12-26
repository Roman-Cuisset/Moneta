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
        seed = seed with { TemplateExtraValues = OrdinarySelection([selection]).Single().ExtraValues };
        StageSchedule(CaptureDocument() with { Schedules = [.. Schedules, seed] }, "Advanced.Template");
    }

    public void SavePayeeTemplate(Guid? id, TransactionDraft draft, bool includeAmount)
    {
        var account = EditableAccount();
        var document = TransferContext();
        var previous = id is { } key ? FindSchedule(key) : null;
        if (previous is not null && (!previous.IsTemplate || previous.Terms.AccountId != account.Id)) throw Incompatible();
        var catalog = new DraftCatalog(document);
        var row = catalog.Build(account, draft);
        var updated = catalog.Capture();
        FinancialRules.ValidateTransaction(row, updated);
        if (row.PayeeId is null) throw new ArgumentException(L.Get("ExtraFields.PayeeRequired"));
        var terms = new ScheduleTerms(row.Direction == TransactionDirection.Credit ? ScheduleKind.Income : ScheduleKind.Expense,
            row.AccountId, includeAmount ? ExactMoney.ToMinorUnits(row.Amount, row.Currency) : 0, row.Label, row.Details,
            row.Payee.Name, row.CategoryId is null ? null : row.Category.Name, row.Category.Subcategory, row.PaymentMode);
        var plan = (previous ?? new SchedulePlan(Guid.NewGuid(), terms, new(ScheduleUnit.Month), row.Date)) with
        {
            Terms = terms, IsTemplate = true, Suspended = true,
            TemplateWithoutAmount = !includeAmount, TemplateExtraValues = row.ExtraValues
        };
        plan.Validate(updated.Accounts.ToDictionary(item => item.Id));
        PublishCatalog(updated with
        {
            Schedules = previous is null ? [.. updated.Schedules, plan] : updated.Schedules.Select(item => item.Id == plan.Id ? plan : item).ToArray()
        }, "Advanced.Template");
        NotifySchedules();
    }

    public TransactionDraft TemplateDraft(Guid id, DateOnly date)
    {
        var plan = FindSchedule(id);
        var account = EditableAccount();
        var terms = plan.Terms;
        if (!plan.IsTemplate || terms.AccountId != account.Id) throw Incompatible();
        return new(date, ExactMoney.FromMinorUnits(terms.AmountMinor, account.Currency),
            terms.Kind == ScheduleKind.Income ? TransactionDirection.Credit : TransactionDirection.Debit,
            terms.Label, terms.Payee, terms.Category, terms.Subcategory, terms.Method, terms.Notes)
            { ExtraValues = plan.TemplateExtraValues, ReplacesExtraValues = plan.TemplateExtraValues is not null };
    }

    public (TransactionDraft Draft, bool IncludeAmount) PayeeTemplateDraft(Guid id, DateOnly date)
    {
        var plan = FindSchedule(id);
        var account = EditableAccount();
        var terms = plan.Terms;
        var source = Accounts.FirstOrDefault(item => item.Account.Id == terms.AccountId)?.Account;
        if (!plan.IsTemplate || plan.Retired || source is null ||
            terms.Kind is not (ScheduleKind.Expense or ScheduleKind.Income))
            throw Incompatible();

        var root = Categories.FirstOrDefault(item => item.ParentId is null && SameName(item.Name, terms.Category));
        var child = root is null ? null : Categories.FirstOrDefault(item =>
            item.ParentId == root.Id && SameName(item.Name, terms.Subcategory));
        var payee = Payees.FirstOrDefault(item => SameName(item.Name, terms.Payee));
        var method = PaymentMethods.FirstOrDefault(item => SameName(item.Name, terms.Method));
        var includeAmount = source.Currency == account.Currency && !plan.TemplateWithoutAmount;
        var amount = includeAmount ? ExactMoney.FromMinorUnits(terms.AmountMinor, account.Currency) : 0m;
        return (new(date, amount, terms.Kind == ScheduleKind.Income ? TransactionDirection.Credit : TransactionDirection.Debit,
            terms.Label, payee?.Name, root?.Name, child?.Name, method?.Name, terms.Notes)
            { ExtraValues = plan.TemplateExtraValues, ReplacesExtraValues = plan.TemplateExtraValues is not null }, includeAmount);
    }

    private static bool SameName(string current, string? template) =>
        template is not null && FinancialRules.NameKey(current) == FinancialRules.NameKey(template);

    public IReadOnlyList<Transaction> RecentPayees()
    {
        var account = EditableAccount();
        var page = ReadPage(account, 0, _pending.Values.ToArray(), newestFirst: true);
        var links = BuildTransferLinks(page, _pendingTransfers);
        return page.Transactions.Where(row => row.PayeeId is not null && !row.IsDeleted &&
            !links.ContainsKey(row.Id))
            .DistinctBy(row => row.PayeeId).ToArray();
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
