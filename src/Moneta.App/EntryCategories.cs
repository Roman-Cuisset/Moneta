using Moneta.Core;

namespace Moneta.App;

internal sealed class EntryCategories
{
    private readonly ReferenceComboBox _category;
    private readonly ReferenceComboBox _subcategory;
    private readonly bool _requireSuggestions;
    private Dictionary<string, Guid> _parents = [];
    private Dictionary<Guid, EntryReference[]> _children = [];
    private Guid? _selectedParent;

    internal EntryCategories(ReferenceComboBox category, ReferenceComboBox subcategory, bool requireSuggestions = false)
    {
        _category = category;
        _subcategory = subcategory;
        _requireSuggestions = requireSuggestions;
        _category.EntryTextChanged += (_, _) =>
        {
            var parent = FindParent();
            if (parent != _selectedParent) SetSubcategories(parent, string.Empty);
        };
    }

    internal void Reset(IReadOnlyList<LedgerCategory> categories, string category, string subcategory, bool keepSelection = false)
    {
        var parents = categories.Where(item => item.ParentId is null).ToArray();
        _parents = parents.ToDictionary(item => FinancialRules.NameKey(item.Name), item => item.Id);
        _children = categories.Where(item => item.ParentId.HasValue)
            .GroupBy(item => item.ParentId!.Value)
            .ToDictionary(group => group.Key, group => group.Select(item => new EntryReference(item.Id, item.Name)).ToArray());
        _category.SetReferences(parents.Select(item => new EntryReference(item.Id, item.Name)), category, keepSelection);
        SetSubcategories(FindParent(), subcategory, keepSelection);
    }

    private Guid? FindParent()
    {
        try { return _parents.TryGetValue(FinancialRules.NameKey(_category.Text), out var parent) ? parent : null; }
        catch (ArgumentException) { return null; }
    }

    private void SetSubcategories(Guid? parent, string value, bool keepSelection = false)
    {
        _selectedParent = parent;
        var names = parent.HasValue ? _children.GetValueOrDefault(parent.Value) ?? [] : [];
        _subcategory.SetReferences(names, _requireSuggestions && names.Length == 0 ? string.Empty : value, keepSelection);
        if (!_requireSuggestions) return;
        _subcategory.IsEnabled = names.Length > 0;
        _subcategory.ToolTip = names.Length > 0 ? null : L.Get("QuickEntry.NoSubcategoryAvailable");
    }
}
