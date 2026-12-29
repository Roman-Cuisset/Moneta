using System.ComponentModel;

namespace Moneta.Core.Presentation;

public enum ReferenceKind { Category, Payee, PaymentMethod }

public sealed record ReferenceUsage(int ActiveTransactions, int DeletedTransactions, int Allocations, int Budgets,
    int ActiveSchedules, bool Historical)
{
    public int Total => ActiveTransactions + DeletedTransactions + Allocations + Budgets + ActiveSchedules;
}

public interface IReferenceSource
{
    bool HasHistoricalReference(ReferenceKind kind, Guid id);
    IReadOnlyList<Transaction> Referencing(ReferenceKind kind, Guid id);
}

public sealed partial class MainViewModel
{
    /// <summary>Saved and pending label/detail texts used by cheque numbering for one account.</summary>
    public IReadOnlyList<string> CheckTexts(Guid accountId, Guid? excludeId = null)
    {
        var rows = new Dictionary<Guid, (Guid Id, string Label, string Notes)>();
        if (_source is ICheckNumberSource source)
            foreach (var row in source.CheckTexts(accountId)) rows[row.Id] = row;
        foreach (var change in _pending.Values)
        {
            var row = change.Value;
            if (row.AccountId != accountId) continue;
            if (row.IsDeleted) rows.Remove(row.Id);
            else rows[row.Id] = (row.Id, row.Label, row.Details);
        }
        if (excludeId is { } skip) rows.Remove(skip);
        return rows.Values.SelectMany(row => new[] { row.Label, row.Notes }).ToArray();
    }

    public int NextCheckNumber(Guid accountId, int start, Guid? excludeId = null) =>
        CheckNumbering.Next(start, CheckTexts(accountId, excludeId));

    public bool IsCheckNumberUsed(Guid accountId, int number, Guid? excludeId = null) =>
        CheckNumbering.Numbers(CheckTexts(accountId, excludeId)).Contains(number);

    public void RenameReference(ReferenceKind kind, Guid id, string name) =>
        ChangeReference(kind, id, FinancialRules.CleanName(name), null);

    public void MergeReference(ReferenceKind kind, Guid id, Guid target) => ChangeReference(kind, id, null, target);
    public void DeleteReference(ReferenceKind kind, Guid id) => ChangeReference(kind, id, null, null);

    /// <summary>Adds an unused reference (category root, subcategory when parentId is provided, payee or method).</summary>
    public Guid AddReference(ReferenceKind kind, string name, Guid? parentId = null)
    {
        if (!Enum.IsDefined(kind)) throw new ArgumentException(L.Get("References.UnknownKind"), nameof(kind));
        var cleansed = FinancialRules.CleanName(name);
        if (cleansed.Length == 0) throw new ArgumentException(L.Get("References.EmptyName"), nameof(name));
        var document = TransferContext();
        var id = Guid.NewGuid();
        var updated = kind switch
        {
            ReferenceKind.Category when parentId is { } parent =>
                Categories.Any(item => item.Id == parent && item.ParentId is null)
                    ? document with { Categories = [.. document.Categories, new LedgerCategory(id, cleansed, parent)] }
                    : throw new InvalidOperationException(L.Get("References.ParentCategoryMissing")),
            ReferenceKind.Category => document with { Categories = [.. document.Categories, new LedgerCategory(id, cleansed)] },
            ReferenceKind.Payee when parentId is null => document with { Payees = [.. document.Payees, new LedgerPayee(id, cleansed)] },
            ReferenceKind.PaymentMethod when parentId is null => document with { PaymentMethods = [.. document.PaymentMethods, new PaymentMethod(id, cleansed)] },
            _ => throw new ArgumentException(L.Get("References.UnexpectedParent"), nameof(parentId))
        };
        FinancialRules.ValidateCatalog(updated, allowLegacyFormulas: true);
        PublishCatalog(updated, "Advanced.ReferenceAdd");
        return id;
    }

    /// <summary>Usage counters shown before a sensitive reference operation; never mutates the document.</summary>
    public ReferenceUsage GetReferenceUsage(ReferenceKind kind, Guid id)
    {
        if (_document is null || !Enum.IsDefined(kind)) return new(0, 0, 0, 0, 0, false);
        var document = _document;
        var rows = new Dictionary<Guid, Transaction>();
        if (_source is IReferenceSource provider)
            foreach (var row in provider.Referencing(kind, id)) rows[row.Id] = row;
        else if (document.OperationCount > 0)
            return new(0, 0, 0, 0, 0, false);
        foreach (var change in _pending.Values) rows[change.Value.Id] = change.Value;
        var matching = rows.Values.Where(row => MatchesReference(row, kind, id)).ToArray();
        var historical = _source is IReferenceSource history && history.HasHistoricalReference(kind, id);
        var allocations = kind == ReferenceKind.Category
            ? document.Allocations.Count(item => item.CategoryId == id || item.SubcategoryId == id) : 0;
        var budgets = kind == ReferenceKind.Category ? document.Budgets.Count(item => item.Categories.Contains(id)) : 0;
        var schedules = kind == ReferenceKind.Category
            ? document.Schedules.Count(item => !item.Retired && UsesReference(item.Terms, kind, id, document))
            : document.Schedules.Count(item => !item.Retired && UsesReference(item.Terms, kind, id, document));
        return new(matching.Count(row => !row.IsDeleted), matching.Count(row => row.IsDeleted),
            allocations, budgets, schedules, historical);
    }

    private static bool MatchesReference(Transaction row, ReferenceKind kind, Guid id) => kind switch
    {
        ReferenceKind.Category => row.CategoryId == id || row.SubcategoryId == id,
        ReferenceKind.Payee => row.PayeeId == id,
        _ => row.PaymentMethodId == id
    };

    private static bool UsesReference(ScheduleTerms terms, ReferenceKind kind, Guid id, FinancialDocument document)
    {
        static bool Name(string? value, string? expected) => value is not null && expected is not null &&
            FinancialRules.NameKey(value) == FinancialRules.NameKey(expected);
        var categories = document.Categories.ToDictionary(item => item.Id);
        var target = kind switch
        {
            ReferenceKind.Payee => document.Payees.FirstOrDefault(item => item.Id == id)?.Name,
            ReferenceKind.PaymentMethod => document.PaymentMethods.FirstOrDefault(item => item.Id == id)?.Name,
            _ => categories.GetValueOrDefault(id)?.Name
        };
        if (target is null) return false;
        return kind switch
        {
            ReferenceKind.Payee => Name(terms.Payee, target),
            ReferenceKind.PaymentMethod => Name(terms.Method, target),
            _ when categories.TryGetValue(id, out var category) && category.ParentId is { } parent =>
                Name(terms.Subcategory, target) && Name(terms.Category, categories.GetValueOrDefault(parent)?.Name),
            _ => Name(terms.Category, target)
        };
    }

    private void PublishCatalog(FinancialDocument document, string historyAction)
    {
        FinancialRules.ValidateCatalog(document, allowLegacyFormulas: true);
        var before = DraftHistoryStart();
        _document = document;
        CompleteDraft(before, historyAction);
        foreach (var property in new[] { nameof(Categories), nameof(Payees), nameof(PaymentMethods), nameof(ExtraFieldDefinitions) })
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
    }

    private void ChangeReference(ReferenceKind kind, Guid id, string? rename, Guid? merge)
    {
        if (!Enum.IsDefined(kind)) throw new ArgumentException(L.Get("References.UnknownKind"), nameof(kind));
        var document = TransferContext();
        if (merge == id) throw new InvalidOperationException(L.Get("References.SameSourceAndTarget"));
        if (_selectedAccount == null) throw new InvalidOperationException(L.Get("References.SelectAccount"));
        var categories = Categories.ToDictionary(x => x.Id);
        if (!categories.ContainsKey(id) && kind == ReferenceKind.Category || kind == ReferenceKind.Payee && !Payees.Any(x => x.Id == id) ||
            kind == ReferenceKind.PaymentMethod && !PaymentMethods.Any(x => x.Id == id))
            throw new InvalidOperationException(L.Get("References.SourceMissing"));
        if (merge is { } destination && (kind == ReferenceKind.Category ? !categories.ContainsKey(destination)
                : kind == ReferenceKind.Payee ? !Payees.Any(x => x.Id == destination) : !PaymentMethods.Any(x => x.Id == destination)))
            throw new InvalidOperationException(L.Get("References.TargetMissing"));
        var parent = kind == ReferenceKind.Category ? categories[id].ParentId : null;
        string Name(Guid key) => kind switch
        {
            ReferenceKind.Category => categories[key].Name,
            ReferenceKind.Payee => Payees.Single(x => x.Id == key).Name,
            _ => PaymentMethods.Single(x => x.Id == key).Name
        };
        var original = Name(id);
        var target = merge ?? id;
        var replacement = rename ?? Name(target);
        var deleting = rename == null && merge == null;
        if (rename == original) return;
        if (rename == null && _source is IReferenceSource history && history.HasHistoricalReference(kind, id))
            throw new InvalidOperationException(L.Get("References.HistoricalBlocked"));
        if (kind == ReferenceKind.Category && merge is not null && categories[target].ParentId != parent)
            throw new InvalidOperationException(L.Get("References.MergeSameParent"));
        if (kind == ReferenceKind.Category && rename == null && Categories.Any(x => x.ParentId == id))
            throw new InvalidOperationException(L.Get("References.HasChildren"));

        bool Matches(string? name, string expected) => name != null &&
            FinancialRules.NameKey(name) == FinancialRules.NameKey(expected);
        SchedulePlan ReplacePlanTerms(SchedulePlan plan)
        {
            if (plan.Retired) return plan;
            var t = plan.Terms;
            var matches = kind switch
            {
                ReferenceKind.Payee => Matches(t.Payee, original),
                ReferenceKind.PaymentMethod => Matches(t.Method, original),
                _ => parent is Guid root ? Matches(t.Category, categories[root].Name) && Matches(t.Subcategory, original)
                    : Matches(t.Category, original)
            };
            if (!matches) return plan;
            if (deleting) throw new InvalidOperationException(L.Get("References.UsedBySchedule"));
            return plan with { Terms = kind switch
            {
                ReferenceKind.Payee => t with { Payee = replacement },
                ReferenceKind.PaymentMethod => t with { Method = replacement },
                _ => parent == null ? t with { Category = replacement } : t with { Subcategory = replacement }
            }};
        }

        bool Uses(Allocation line) => kind == ReferenceKind.Category && (line.CategoryId == id || line.SubcategoryId == id);
        var splitIds = Allocations.Where(Uses).Select(x => x.TransactionId).ToHashSet();
        var rows = _source is IReferenceSource provider ? provider.Referencing(kind, id).ToDictionary(x => x.Id)
            : document.OperationCount == 0 ? new Dictionary<Guid, Transaction>() : throw new InvalidOperationException(L.Get("References.RegistryUnavailable"));
        foreach (var patch in _pending.Values) rows[patch.Value.Id] = patch.Value;
        var changes = new Dictionary<Guid, TransactionChange>(_pending);
        var affected = new List<Transaction>();
        foreach (var row in rows.Values)
        {
            var direct = MatchesReference(row, kind, id);
            if (!direct && !splitIds.Contains(row.Id)) continue;
            if (row.IsDeleted) throw new InvalidOperationException(L.Get("References.HistoricalBlocked"));
            if (_ledgers[row.AccountId].Summary.Account.IsArchived)
                throw new InvalidOperationException(L.Get("References.ArchivedAccount"));
            if (deleting) throw new InvalidOperationException(L.Get("References.InUseCannotDelete"));
            EnsureNotReconciled(row);
            EnsureOrdinaryTransaction(row.Id);
            ProtectScheduledDraft(row.Id, false);
            var revised = !direct ? row : kind switch
            {
                ReferenceKind.Payee => row with { PayeeId = target, Payee = new(replacement) },
                ReferenceKind.PaymentMethod => row with { PaymentMethodId = target, PaymentMode = replacement },
                _ => parent == null ? row with { CategoryId = target, Category = new(replacement) { Subcategory = row.Category.Subcategory } }
                    : row with { SubcategoryId = target, Category = new(row.Category.Name) { Subcategory = replacement } }
            };
            revised = NextRevision(revised, row);
            changes[row.Id] = new(revised, Expected(row));
            affected.Add(revised);
        }
        bool Keep(ReferenceKind type, Guid key) => type != kind || key != id || rename != null;
        var updated = document with
        {
            Categories = Categories.Where(x => Keep(ReferenceKind.Category, x.Id))
                .Select(x => kind == ReferenceKind.Category && x.Id == id ? x with { Name = replacement } : x).ToArray(),
            Payees = Payees.Where(x => Keep(ReferenceKind.Payee, x.Id))
                .Select(x => kind == ReferenceKind.Payee && x.Id == id ? x with { Name = replacement } : x).ToArray(),
            PaymentMethods = PaymentMethods.Where(x => Keep(ReferenceKind.PaymentMethod, x.Id))
                .Select(x => kind == ReferenceKind.PaymentMethod && x.Id == id ? x with { Name = replacement } : x).ToArray(),
            Schedules = Schedules.Select(ReplacePlanTerms).ToArray(),
            Allocations = Allocations.Select(x => !Uses(x) ? x : parent == null ?
                x with { CategoryId = target } : x with { SubcategoryId = target }).ToArray(),
            Budgets = Budgets.Select(b => kind != ReferenceKind.Category || !b.Categories.Contains(id) ? b :
                deleting ? throw new InvalidOperationException(L.Get("References.UsedByBudget")) :
                    b with { Categories = b.Categories.Select(k => k == id ? target : k).Distinct().ToArray() }).ToArray()
        };
        if (kind == ReferenceKind.Category && deleting && Allocations.Any(Uses))
            throw new InvalidOperationException(L.Get("References.UsedByAllocation"));
        var accounts = document.Accounts.ToDictionary(x => x.Id);
        foreach (var plan in updated.Schedules) plan.Validate(accounts);
        PublishBatch(updated, changes, affected, "Advanced.References");
        _clipboard = null;
        NotifySchedules();
    }
}
