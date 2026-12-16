namespace Moneta.Core.Presentation;

public enum ReferenceKind { Category, Payee, PaymentMethod }

public interface IReferenceSource
{
    bool HasHistoricalReference(ReferenceKind kind, Guid id);
    IReadOnlyList<Transaction> Referencing(ReferenceKind kind, Guid id);
}

public sealed partial class MainViewModel
{
    public void RenameReference(ReferenceKind kind, Guid id, string name) =>
        ChangeReference(kind, id, FinancialRules.CleanName(name), null);

    public void MergeReference(ReferenceKind kind, Guid id, Guid target) => ChangeReference(kind, id, null, target);
    public void DeleteReference(ReferenceKind kind, Guid id) => ChangeReference(kind, id, null, null);

    private void ChangeReference(ReferenceKind kind, Guid id, string? rename, Guid? merge)
    {
        var document = TransferContext();
        if (merge == id || _selectedAccount == null || !Enum.IsDefined(kind)) throw Incompatible();
        var categories = Categories.ToDictionary(x => x.Id);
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
            throw Incompatible();
        if (kind == ReferenceKind.Category && (categories[target].ParentId != parent ||
            rename == null && Categories.Any(x => x.ParentId == id))) throw Incompatible();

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
            if (deleting) throw Incompatible();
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
            : document.OperationCount == 0 ? new Dictionary<Guid, Transaction>() : throw Incompatible();
        foreach (var patch in _pending.Values) rows[patch.Value.Id] = patch.Value;
        var changes = new Dictionary<Guid, TransactionChange>(_pending);
        var affected = new List<Transaction>();
        foreach (var row in rows.Values)
        {
            var direct = kind switch
            {
                ReferenceKind.Payee => row.PayeeId == id,
                ReferenceKind.PaymentMethod => row.PaymentMethodId == id,
                _ => row.CategoryId == id || row.SubcategoryId == id
            };
            if (!direct && !splitIds.Contains(row.Id)) continue;
            if (deleting || row.IsDeleted || _ledgers[row.AccountId].Summary.Account.IsArchived) throw Incompatible();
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
                deleting ? throw Incompatible() : b with { Categories = b.Categories.Select(k => k == id ? target : k).Distinct().ToArray() }).ToArray()
        };
        var accounts = document.Accounts.ToDictionary(x => x.Id);
        foreach (var plan in updated.Schedules) plan.Validate(accounts);
        PublishBatch(updated, changes, affected, "Advanced.References");
        _clipboard = null;
        NotifySchedules();
    }
}
