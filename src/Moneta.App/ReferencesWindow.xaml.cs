using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Moneta.Core;
using Moneta.Core.Presentation;
using Moneta.Infrastructure.Exports;
using Microsoft.Win32;

namespace Moneta.App;

public partial class ReferencesWindow : Window
{
    private sealed record KindChoice(ReferenceKind Kind, bool Subcategories, string Label);
    private sealed record Entry(Guid Id, string Name, string Label, string Usage, Guid? ParentId);
    private sealed record CategoryDestination(Guid? Id, string Label);

    private readonly MainViewModel _model;
    private IReadOnlyList<Entry> _entries = [];
    private ReferenceKind _kind = ReferenceKind.Category;
    private bool _subcategories;

    public ReferencesWindow(MainViewModel model, ReferenceKind initial = ReferenceKind.Category, bool allowTextExport = true)
    {
        ArgumentNullException.ThrowIfNull(model);
        _model = model;
        InitializeComponent();
        ExportTextButton.Visibility = allowTextExport ? Visibility.Visible : Visibility.Collapsed;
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
        CategoryActions.Visibility = _kind == ReferenceKind.Category ? Visibility.Visible : Visibility.Collapsed;
        CategoryFiles.Visibility = CategoryActions.Visibility;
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
            var order = categories.Select((item, index) => (item.Id, index)).ToDictionary(item => item.Id, item => item.index);
            var listed = categories.Where(item => (_subcategories ? item.ParentId is not null : item.ParentId is null))
                .OrderBy(item => order[item.ParentId ?? item.Id]);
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
            MoveUpButton.IsEnabled = MoveDownButton.IsEnabled = false;
            MoveCategoryButton.IsEnabled = false;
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
        var siblings = _kind == ReferenceKind.Category
            ? _model.Categories.Where(item => item.ParentId == entry.ParentId).Select(item => item.Id).ToList()
            : [];
        var position = siblings.IndexOf(entry.Id);
        MoveUpButton.IsEnabled = position > 0;
        MoveDownButton.IsEnabled = position >= 0 && position < siblings.Count - 1;
        MoveCategoryButton.IsEnabled = position >= 0 && !_model.Categories.Any(item => item.ParentId == entry.Id) &&
            (entry.ParentId.HasValue || _model.Categories.Any(item => item.ParentId is null && item.Id != entry.Id));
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
            var children = _kind == ReferenceKind.Category && entry.ParentId is null
                ? _model.Categories.Where(item => item.ParentId == entry.Id).ToArray()
                : [];
            if (children.Length > 0)
                message += Environment.NewLine + Environment.NewLine + L.Format("CategoriesText.Promote", children[0].Name);
            if (MonetaDialog.Show(this, message, L.Get("ReferencesWindow.DeleteConfirmTitle"), DialogButtons.YesNo, DialogKind.Destructive) != DialogChoice.Yes)
                return;
            if (children.Length > 0) _model.DeleteCategoryAndPromoteFirst(entry.Id);
            else _model.DeleteReference(_kind, entry.Id);
            Refresh(children.FirstOrDefault()?.Id);
            StatusText.Text = L.Get("ReferencesWindow.Deleted");
        }
        catch (Exception error) when (IsReferenceError(error)) { ShowError(error.Message); }
    }

    private static bool IsReferenceError(Exception error) =>
        error is ArgumentException or InvalidOperationException or DocumentException or OverflowException;

    private void MoveUp_Click(object sender, RoutedEventArgs e) => MoveCategory(-1);
    private void MoveDown_Click(object sender, RoutedEventArgs e) => MoveCategory(1);

    private void MoveCategoryParent_Click(object sender, RoutedEventArgs e)
    {
        if (_kind != ReferenceKind.Category || Current is not { } entry) return;
        var destinations = _model.Categories.Where(item => item.ParentId is null && item.Id != entry.Id && item.Id != entry.ParentId)
            .Select(item => new CategoryDestination(item.Id, item.Name)).ToList();
        if (entry.ParentId.HasValue) destinations.Insert(0, new(null, L.Get("CategoriesText.Root")));
        var title = L.Get("CategoriesText.Move");
        var destination = PromptWindow.Choose(this, title, L.Get("ReferencesWindow.ChooseParent"), destinations, item => item.Label);
        if (destination is null || !IsVisible) return;
        try
        {
            _model.MoveCategoryToParent(entry.Id, destination.Id);
            var level = destination.Id.HasValue ? 1 : 0;
            if (KindBox.SelectedIndex != level) KindBox.SelectedIndex = level;
            Refresh(entry.Id);
        }
        catch (Exception error) when (IsReferenceError(error)) { ShowError(error.Message); }
    }

    private void MoveCategory(int direction)
    {
        if (_kind != ReferenceKind.Category || Current is not { } entry) return;
        try
        {
            if (_model.MoveCategoryInOrder(entry.Id, direction))
            {
                Refresh(entry.Id);
                ItemsList.ScrollIntoView(ItemsList.SelectedItem);
            }
        }
        catch (Exception error) when (IsReferenceError(error)) { ShowError(error.Message); }
    }

    private void ImportText_Click(object sender, RoutedEventArgs e)
    {
        var title = L.Get("CategoriesText.Import");
        var picker = new OpenFileDialog { Title = title, Filter = "*.txt|*.txt" };
        if (picker.ShowDialog(this) != true || !IsVisible) return;
        try
        {
            using var file = new FileStream(picker.FileName, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (file.Length > MainViewModel.MaxCategoryTextLength * 4L)
                throw new IOException(L.Get("CategoriesText.TooLarge"));
            var bytes = new byte[(int)file.Length];
            file.ReadExactly(bytes);
            var text = new UTF8Encoding(false, true).GetString(bytes).TrimStart('\uFEFF');
            var preview = _model.PreviewCategoryText(text);
            if (preview.Lines.Count == 0)
            {
                ShowError(L.Get("Advanced.Empty"));
                return;
            }
            var dialog = new AdvancedWindow(title) { Owner = this };
            dialog.ConfirmRows(preview.Lines, () => _model.ApplyCategoryText(preview));
            if (dialog.ShowDialog() == true && IsVisible) Refresh();
        }
        catch (Exception error) when (IsReferenceError(error) || error is IOException or UnauthorizedAccessException)
        {
            ShowError(error is DecoderFallbackException ? L.Get("BankImport.BadText") : error.Message);
        }
    }

    private void ExportText_Click(object sender, RoutedEventArgs e)
    {
        if (!ExportTextButton.IsVisible) return;
        var picker = new SaveFileDialog
        {
            Title = L.Get("CategoriesText.Export"), Filter = "*.txt|*.txt", DefaultExt = ".txt", AddExtension = true
        };
        if (picker.ShowDialog(this) != true || !IsVisible) return;
        try
        {
            ExportFiles.WriteCategoryText(picker.FileName, _model.ExportCategoryText(), overwrite: File.Exists(picker.FileName));
            StatusText.Text = L.Get("Export.Completed");
        }
        catch (Exception error) when (IsReferenceError(error) || error is IOException or UnauthorizedAccessException)
        {
            ShowError(error.Message);
        }
    }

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
