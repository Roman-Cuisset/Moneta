using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Moneta.Core;
using Moneta.Core.Presentation;

namespace Moneta.App;

public partial class ReferencesWindow : Window
{
    private sealed record KindChoice(ReferenceKind Kind, bool Subcategories, string Label);
    private sealed record Entry(Guid Id, string Name, string Label, string Usage, Guid? ParentId);

    private readonly MainViewModel _model;
    private IReadOnlyList<Entry> _entries = [];
    private ReferenceKind _kind = ReferenceKind.Category;
    private bool _subcategories;

    public ReferencesWindow(MainViewModel model, ReferenceKind initial = ReferenceKind.Category)
    {
        ArgumentNullException.ThrowIfNull(model);
        _model = model;
        InitializeComponent();
        KindBox.ItemsSource = new[]
        {
            new KindChoice(ReferenceKind.Category, false, L.Get("ReferencesWindow.Categories")),
            new KindChoice(ReferenceKind.Category, true, L.Get("ReferencesWindow.Subcategories")),
            new KindChoice(ReferenceKind.Payee, false, L.Get("ReferencesWindow.Payees")),
            new KindChoice(ReferenceKind.PaymentMethod, false, L.Get("ReferencesWindow.PaymentMethods"))
        };
        KindBox.SelectedIndex = initial switch
        {
            ReferenceKind.Payee => 2,
            ReferenceKind.PaymentMethod => 3,
            _ => 0
        };
        Refresh();
        Loaded += (_, _) => KindBox.Focus();
    }

    private void Kind_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (ItemsList is null || KindBox.SelectedItem is not KindChoice choice) return;
        _kind = choice.Kind;
        _subcategories = choice.Subcategories;
        NewChildButton.Visibility = _kind == ReferenceKind.Category ? Visibility.Visible : Visibility.Collapsed;
        NewChildButton.Content = _subcategories ? L.Get("ReferencesWindow.NewSubcategory") : L.Get("ReferencesWindow.NewSubRootSubcategory");
        NewButton.Content = _kind switch
        {
            ReferenceKind.Payee => L.Get("ReferencesWindow.NewPayee"),
            ReferenceKind.PaymentMethod => L.Get("ReferencesWindow.NewPaymentMethod"),
            _ when _subcategories => L.Get("ReferencesWindow.NewSubcategory"),
            _ => L.Get("ReferencesWindow.NewCategory")
        };
        Refresh();
    }

    private void Search_Changed(object sender, TextChangedEventArgs e) => Refresh(Current?.Id);

    private Entry? Current => ItemsList.SelectedItem as Entry;

    private static string Normalize(string text)
    {
        var decomposed = text.Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (var character in decomposed)
            if (CharUnicodeInfo.GetUnicodeCategory(character) != UnicodeCategory.NonSpacingMark)
                builder.Append(character);
        return builder.ToString().Normalize();
    }

    private string UsageText(ReferenceUsage usage)
    {
        var text = L.Format("ReferencesWindow.UsageShort", usage.ActiveTransactions, usage.DeletedTransactions,
            usage.Allocations, usage.Budgets, usage.ActiveSchedules);
        return usage.Historical ? text + " · " + L.Get("ReferencesWindow.HistoricalShort") : text;
    }

    private void Refresh(Guid? select = null)
    {
        ClearError();
        var categories = _model.Categories;
        var names = categories.ToDictionary(item => item.Id, item => item.Name);
        var entries = new List<Entry>();
        if (_kind == ReferenceKind.Category)
        {
            var listed = categories.Where(item => (_subcategories ? item.ParentId is not null : item.ParentId is null))
                .OrderBy(item => item.ParentId is null ? item.Name : names.GetValueOrDefault(item.ParentId!.Value, ""), StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(item => item.Id);
            foreach (var category in listed)
            {
                var label = category.ParentId is { } parent ? $"{names.GetValueOrDefault(parent, "?")} › {category.Name}" : category.Name;
                entries.Add(new(category.Id, category.Name, label, UsageText(_model.GetReferenceUsage(ReferenceKind.Category, category.Id)), category.ParentId));
            }
        }
        else if (_kind == ReferenceKind.Payee)
        {
            foreach (var payee in _model.Payees.OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(item => item.Id))
                entries.Add(new(payee.Id, payee.Name, payee.Name, UsageText(_model.GetReferenceUsage(ReferenceKind.Payee, payee.Id)), null));
        }
        else
        {
            foreach (var method in _model.PaymentMethods.OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(item => item.Id))
                entries.Add(new(method.Id, method.Name, method.Name, UsageText(_model.GetReferenceUsage(ReferenceKind.PaymentMethod, method.Id)), null));
        }
        _entries = entries;
        var visible = entries;
        var terms = Normalize(SearchBox.Text ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Distinct().ToArray();
        if (terms.Length > 0)
            visible = entries.Where(item =>
            {
                var key = Normalize(item.Label);
                return terms.All(term => key.Contains(term, StringComparison.OrdinalIgnoreCase));
            }).ToList();
        ItemsList.ItemsSource = visible;
        if (select is { } id && visible.FirstOrDefault(item => item.Id == id) is { } chosen)
            ItemsList.SelectedItem = chosen;
        else if (visible.Count > 0)
            ItemsList.SelectedIndex = 0;
        UpdateDetails();
    }

    private void Selection_Changed(object sender, SelectionChangedEventArgs e) => UpdateDetails();

    private void UpdateDetails()
    {
        if (DetailsText is null) return;
        if (Current is not { } entry)
        {
            DetailsText.Text = L.Get("ReferencesWindow.SelectHint");
            RenameButton.IsEnabled = MergeButton.IsEnabled = DeleteButton.IsEnabled = false;
            return;
        }
        var usage = _model.GetReferenceUsage(_kind, entry.Id);
        var lines = new List<string>
        {
            entry.Label,
            L.Format("ReferencesWindow.DetailUsage", usage.ActiveTransactions, usage.DeletedTransactions,
                usage.Allocations, usage.Budgets, usage.ActiveSchedules)
        };
        if (_kind == ReferenceKind.Category)
        {
            var children = _model.Categories.Count(item => item.ParentId == entry.Id);
            if (entry.ParentId is null) lines.Add(L.Format("ReferencesWindow.ChildrenCount", children));
        }
        if (usage.Historical) lines.Add(L.Get("ReferencesWindow.HistoricalNotice"));
        DetailsText.Text = string.Join(Environment.NewLine, lines);
        RenameButton.IsEnabled = DeleteButton.IsEnabled = true;
        MergeButton.IsEnabled = MergeCandidates(entry).Any();
    }

    private IReadOnlyList<Entry> MergeCandidates(Entry source) =>
        _kind == ReferenceKind.Category && source.ParentId is { } parent
            ? _entries.Where(item => item.Id != source.Id && item.ParentId == parent).ToArray()
            : _entries.Where(item => item.Id != source.Id).ToArray();

    private void New_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (_kind == ReferenceKind.Category && _subcategories)
            {
                CreateSubcategory(Current?.ParentId);
                return;
            }
            var title = _kind switch
            {
                ReferenceKind.Payee => L.Get("ReferencesWindow.NewPayee"),
                ReferenceKind.PaymentMethod => L.Get("ReferencesWindow.NewPaymentMethod"),
                _ => L.Get("ReferencesWindow.NewCategory")
            };
            var name = PromptWindow.Ask(this, title, L.Get("ReferencesWindow.NamePrompt"), string.Empty);
            if (name is null) return;
            var id = _model.AddReference(_kind, name);
            Refresh(id);
            StatusText.Text = L.Get("ReferencesWindow.Added");
        }
        catch (Exception error) when (IsReferenceError(error)) { ShowError(error.Message); }
    }

    private void NewChild_Click(object sender, RoutedEventArgs e)
    {
        if (_kind != ReferenceKind.Category) return;
        CreateSubcategory(Current is { ParentId: null } root ? root.Id : Current?.ParentId);
    }

    private void CreateSubcategory(Guid? preferredParent)
    {
        try
        {
            var roots = _model.Categories.Where(item => item.ParentId is null)
                .OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
            if (roots.Length == 0)
            {
                ShowError(L.Get("ReferencesWindow.NoRootCategory"));
                return;
            }
            LedgerCategory? parent = preferredParent is { } id ? roots.FirstOrDefault(item => item.Id == id) : null;
            if (parent is null)
                parent = PromptWindow.Choose(this, L.Get("ReferencesWindow.NewSubcategory"), L.Get("ReferencesWindow.ChooseParent"),
                    roots, item => item.Name);
            if (parent is null) return;
            var name = PromptWindow.Ask(this, L.Get("ReferencesWindow.NewSubcategory"), L.Get("ReferencesWindow.NamePrompt"), string.Empty);
            if (name is null) return;
            var created = _model.AddReference(ReferenceKind.Category, name, parent.Id);
            Refresh(created);
            StatusText.Text = L.Get("ReferencesWindow.Added");
        }
        catch (Exception error) when (IsReferenceError(error)) { ShowError(error.Message); }
    }

    private void Rename_Click(object sender, RoutedEventArgs e)
    {
        if (Current is not { } entry) return;
        try
        {
            var name = PromptWindow.Ask(this, L.Get("ReferencesWindow.Rename"), L.Get("ReferencesWindow.RenamePrompt"), entry.Name);
            if (name is null || name == entry.Name) return;
            _model.RenameReference(_kind, entry.Id, name);
            Refresh(entry.Id);
            StatusText.Text = L.Get("ReferencesWindow.Renamed");
        }
        catch (Exception error) when (IsReferenceError(error)) { ShowError(error.Message); }
    }

    private void Merge_Click(object sender, RoutedEventArgs e)
    {
        if (Current is not { } source) return;
        try
        {
            var candidates = MergeCandidates(source);
            if (candidates.Count == 0)
            {
                ShowError(L.Get("ReferencesWindow.NoMergeTarget"));
                return;
            }
            var destination = PromptWindow.Choose(this, L.Get("ReferencesWindow.MergeTitle"), L.Get("ReferencesWindow.ChooseMergeTarget"),
                candidates, item => item.Label);
            if (destination is null) return;
            var usage = _model.GetReferenceUsage(_kind, source.Id);
            var message = L.Format("ReferencesWindow.MergeConfirm", source.Label, destination.Label,
                usage.ActiveTransactions, usage.Allocations, usage.Budgets, usage.ActiveSchedules);
            if (MonetaDialog.Show(this, message, L.Get("ReferencesWindow.MergeConfirmTitle"), DialogButtons.YesNo, DialogKind.Question) != DialogChoice.Yes)
                return;
            _model.MergeReference(_kind, source.Id, destination.Id);
            Refresh(destination.Id);
            StatusText.Text = L.Get("ReferencesWindow.Merged");
        }
        catch (Exception error) when (IsReferenceError(error)) { ShowError(error.Message); }
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (Current is not { } entry) return;
        try
        {
            var usage = _model.GetReferenceUsage(_kind, entry.Id);
            var message = L.Format("ReferencesWindow.DeleteConfirm", entry.Label, UsageText(usage));
            if (MonetaDialog.Show(this, message, L.Get("ReferencesWindow.DeleteConfirmTitle"), DialogButtons.YesNo, DialogKind.Destructive) != DialogChoice.Yes)
                return;
            _model.DeleteReference(_kind, entry.Id);
            Refresh();
            StatusText.Text = L.Get("ReferencesWindow.Deleted");
        }
        catch (Exception error) when (IsReferenceError(error)) { ShowError(error.Message); }
    }

    private static bool IsReferenceError(Exception error) =>
        error is ArgumentException or InvalidOperationException or DocumentException or OverflowException;

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
        StatusText.Text = L.Get("ReferencesWindow.Refused");
    }

    private void ClearError()
    {
        if (ErrorText is null) return;
        ErrorText.Text = string.Empty;
        ErrorText.Visibility = Visibility.Collapsed;
    }

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F5 && _kind != ReferenceKind.Payee)
        {
            e.Handled = true;
            KindBox.SelectedIndex = 2;
        }
    }
}
