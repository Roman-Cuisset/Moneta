using System.Text.Json;

namespace Moneta.Core.Presentation;

public sealed class CategoryTextPreview
{
    internal CategoryTextPreview(LedgerCategory[] baseline, LedgerCategory[] additions, string[] lines)
    {
        Baseline = baseline;
        Additions = additions;
        Lines = Array.AsReadOnly(lines);
    }

    internal LedgerCategory[] Baseline { get; }
    internal LedgerCategory[] Additions { get; }
    public IReadOnlyList<string> Lines { get; }
    public int NewCount => Additions.Length;
}

public sealed partial class MainViewModel
{
    public const int MaxCategoryTextLength = 4_000_000;

    public void MoveCategoryToParent(Guid id, Guid? parentId)
    {
        var document = TransferContext();
        var source = document.Categories.SingleOrDefault(item => item.Id == id)
            ?? throw new InvalidOperationException(L.Get("References.SourceMissing"));
        if (source.ParentId == parentId) return;
        if (document.Categories.Any(item => item.ParentId == id))
            throw new InvalidOperationException(L.Get("References.HasChildren"));
        EnsureUnusedCategories(document, [source]);
        PublishCatalog(document with
        {
            Categories = document.Categories.Select(item => item.Id == id ? item with { ParentId = parentId } : item).ToArray()
        }, "Advanced.References");
    }

    public void DeleteCategoryAndPromoteFirst(Guid id)
    {
        var document = TransferContext();
        var source = document.Categories.SingleOrDefault(item => item.Id == id && item.ParentId is null)
            ?? throw new InvalidOperationException(L.Get("References.SourceMissing"));
        var children = document.Categories.Where(item => item.ParentId == id).ToArray();
        if (children.Length == 0)
        {
            DeleteReference(ReferenceKind.Category, id);
            return;
        }
        EnsureUnusedCategories(document, [source, .. children]);
        var promoted = children[0] with { ParentId = null };
        PublishCatalog(document with
        {
            Categories = document.Categories.Where(item => item.Id != promoted.Id)
                .Select(item => item.Id == id ? promoted : item.ParentId == id ? item with { ParentId = promoted.Id } : item).ToArray()
        }, "Advanced.References");
    }

    private void EnsureUnusedCategories(FinancialDocument document, IReadOnlyList<LedgerCategory> affected)
    {
        if (_source is not IReferenceSource && document.OperationCount != 0)
            throw new InvalidOperationException(L.Get("References.RegistryUnavailable"));
        foreach (var category in affected)
        {
            var usage = GetReferenceUsage(ReferenceKind.Category, category.Id);
            if (usage.Historical)
                throw new InvalidOperationException(L.Get("References.HistoricalBlocked"));
            if (usage.Total != 0 || _source is IReferenceSource registry && registry.Referencing(ReferenceKind.Category, category.Id).Count > 0 ||
                document.CategoryRules.Any(rule => rule.CategoryId == category.Id || rule.SubcategoryId == category.Id))
                throw new InvalidOperationException(L.Get("References.InUseCannotDelete"));
        }
    }

    public bool MoveCategoryInOrder(Guid id, int direction)
    {
        if (direction is not (-1 or 1)) throw new ArgumentOutOfRangeException(nameof(direction));
        var document = TransferContext();
        var catalog = document.Categories.ToArray();
        var index = Array.FindIndex(catalog, item => item.Id == id);
        if (index < 0) throw new InvalidOperationException(L.Get("References.SourceMissing"));
        for (var other = index + direction; other >= 0 && other < catalog.Length; other += direction)
        {
            if (catalog[other].ParentId != catalog[index].ParentId) continue;
            (catalog[index], catalog[other]) = (catalog[other], catalog[index]);
            PublishCatalog(document with { Categories = catalog }, "Advanced.References");
            return true;
        }
        return false;
    }

    public string ExportCategoryText()
    {
        var children = Categories.ToLookup(item => item.ParentId);
        var lines = children[null].SelectMany(root =>
            new[] { QuoteCategoryName(root.Name) }.Concat(children[root.Id].Select(child => "\t" + QuoteCategoryName(child.Name))));
        var result = string.Join("\n", lines);
        if (Categories.Count > 10_000 || result.Length > MaxCategoryTextLength)
            throw new InvalidOperationException(L.Get("CategoriesText.TooLarge"));
        return result;
    }

    private static string QuoteCategoryName(string name) =>
        name.StartsWith('"') || name.Any(char.IsControl) ? JsonSerializer.Serialize(name) : name;

    public CategoryTextPreview PreviewCategoryText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length > MaxCategoryTextLength) throw new ArgumentException(L.Get("CategoriesText.TooLarge"), nameof(text));
        var document = TransferContext();
        var baseline = document.Categories.ToArray();
        var names = baseline.ToDictionary(item => (item.ParentId, FinancialRules.NameKey(item.Name)));
        var additions = new List<LedgerCategory>();
        var preview = new List<string>();
        Guid? root = null;
        using var reader = new StringReader(text);
        for (var number = 1; reader.ReadLine() is { } line; number++)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            if (preview.Count >= 10_000) throw new ArgumentException(L.Get("CategoriesText.TooLarge"), nameof(text));
            var child = line.StartsWith('\t');
            var input = child ? line[1..] : line;
            if (input.Any(char.IsControl) || (child && root is null))
                throw CategoryLineError(number);
            string? name;
            try { name = input.StartsWith('"') ? JsonSerializer.Deserialize<string>(input) : input; }
            catch (JsonException) { throw CategoryLineError(number); }
            var cleaned = name is null ? "" : FinancialRules.CleanName(name);
            if (cleaned.Length is 0 or > 120) throw CategoryLineError(number);
            var key = (child ? root : null, FinancialRules.NameKey(cleaned));
            var exists = names.TryGetValue(key, out var category);
            if (!exists)
            {
                category = new(Guid.NewGuid(), cleaned, key.Item1);
                names.Add(key, category);
                additions.Add(category);
            }
            if (!child) root = category!.Id;
            preview.Add((child ? "    " : "") + L.Format(exists ? "CategoriesText.Keep" : "CategoriesText.Add",
                QuoteCategoryName(category!.Name)));
        }
        return new(baseline, additions.ToArray(), preview.ToArray());
    }

    public void ApplyCategoryText(CategoryTextPreview preview)
    {
        ArgumentNullException.ThrowIfNull(preview);
        var document = TransferContext();
        if (!document.Categories.SequenceEqual(preview.Baseline))
            throw new InvalidOperationException(L.Get("BankImport.DocumentChanged"));
        if (preview.NewCount > 0)
            PublishCatalog(document with { Categories = [.. document.Categories, .. preview.Additions] }, "Advanced.References");
    }

    private static ArgumentException CategoryLineError(int line) =>
        new(L.Format("CategoriesText.InvalidLine", line));
}
