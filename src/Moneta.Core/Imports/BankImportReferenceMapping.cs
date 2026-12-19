namespace Moneta.Core.Imports;

internal static class BankImportReferenceMapping
{
    internal static BankImportStatement Apply(BankImportStatement statement, FinancialDocument document)
    {
        if (statement.References is not { Count: > 0 } rules) return statement;
        var mapping = rules.ToDictionary(rule => (rule.Kind, FinancialRules.NameKey(rule.Source)), rule => rule.TargetId);
        var categories = document.Categories.ToDictionary(item => item.Id);
        var payees = document.Payees.ToDictionary(item => item.Id);
        var methods = document.PaymentMethods.ToDictionary(item => item.Id);
        Guid? Find(ImportReferenceKind kind, string? source) => source is null ? null :
            mapping.TryGetValue((kind, FinancialRules.NameKey(source)), out var id) ? id : null;
        static InvalidOperationException Missing() => new(L.Get("BankImport.ReferenceMissing"));
        (string? Root, string? Leaf) Category(string? source, string? leaf)
        {
            if (source is null) return (null, leaf);
            if (leaf is not null && Find(ImportReferenceKind.Subcategory, source + ":" + leaf) is { } child)
            {
                if (!categories.TryGetValue(child, out var item) || item.ParentId is not { } parent || !categories.TryGetValue(parent, out var root))
                    throw Missing();
                return (root.Name, item.Name);
            }
            if (Find(ImportReferenceKind.Category, source) is { } category)
            {
                if (!categories.TryGetValue(category, out var item) || item.ParentId is not null) throw Missing();
                return (item.Name, leaf);
            }
            return (source, leaf);
        }

        return statement with
        {
            Rows = statement.Rows.Select(row =>
            {
                if (row.Draft is not { } draft || row.Issue is not null) return row;
                try
                {
                    var (root, leaf) = Category(draft.CategoryName, draft.SubcategoryName);
                    var payee = Find(ImportReferenceKind.Payee, draft.PayeeName) is { } party
                        ? (payees.GetValueOrDefault(party) ?? throw Missing()).Name : draft.PayeeName;
                    var method = Find(ImportReferenceKind.Payment, draft.PaymentMode) is { } payment
                        ? (methods.GetValueOrDefault(payment) ?? throw Missing()).Name : draft.PaymentMode;
                    var splits = row.Splits?.Select(part =>
                    {
                        var (name, subcategory) = Category(part.Category, part.Subcategory);
                        return part with { Category = name!, Subcategory = subcategory };
                    }).ToArray();
                    return row with { Draft = draft with { PayeeName = payee, CategoryName = root,
                        SubcategoryName = leaf, PaymentMode = method }, Splits = splits };
                }
                catch (InvalidOperationException error) { return row with { Issue = error.Message }; }
            }).ToArray()
        };
    }
}
