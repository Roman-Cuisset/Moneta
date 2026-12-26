using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Moneta.Core;
using Moneta.Core.Presentation;

namespace Moneta.App;

internal sealed class AdvancedWindow : Window
{
    private readonly StackPanel body = new();
    private readonly TextBlock error = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Button apply = new() { Content = L.Get("Common.Apply"), IsDefault = true, MinWidth = 100, VerticalAlignment = VerticalAlignment.Center };
    private readonly WrapPanel actions = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };

    internal AdvancedWindow(string title)
    {
        Title = title;
        Width = 580;
        Language = System.Windows.Markup.XmlLanguage.GetLanguage(L.Culture.Name);
        Height = 530;
        MinWidth = 430;
        MinHeight = 300;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        SetResourceReference(StyleProperty, "MonetaDialogWindow");
        var layout = new DockPanel { Margin = new Thickness(20) };
        DockPanel.SetDock(actions, Dock.Bottom);
        layout.Children.Add(actions);
        DockPanel.SetDock(error, Dock.Bottom);
        layout.Children.Add(error);
        layout.Children.Add(new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Content = layout;
        actions.Children.Add(new Button { Content = L.Get("Common.Cancel"), IsCancel = true, Margin = new Thickness(8) });
        apply.SetResourceReference(StyleProperty, "PrimaryButton");
        actions.Children.Add(apply);
    }

    private void Field(string name, Control input)
    {
        body.Children.Add(new Label { Content = name, Target = input });
        AutomationProperties.SetName(input, name);
        if (input is ListBox list) StyleList(list);
        body.Children.Add(input);
    }

    private static void StyleList(ListBox list)
    {
        list.SetResourceReference(BackgroundProperty, "SurfaceBrush");
        list.SetResourceReference(ForegroundProperty, "TextBrush");
        list.SetResourceReference(BorderBrushProperty, "BorderBrush");
        var item = new Style(typeof(ListBoxItem));
        item.Setters.Add(new Setter(ForegroundProperty, new DynamicResourceExtension("TextBrush")));
        item.Setters.Add(new Setter(PaddingProperty, new Thickness(6)));
        foreach (var state in new[] { IsMouseOverProperty, ListBoxItem.IsSelectedProperty })
        {
            var trigger = new Trigger { Property = state, Value = true };
            trigger.Setters.Add(new Setter(ForegroundProperty, System.Windows.Media.Brushes.Black));
            item.Triggers.Add(trigger);
        }
        list.ItemContainerStyle = item;
    }

    private void Handle(Action action)
    {
        error.Text = "";
        try { action(); }
        catch (Exception ex) when (ex is ArgumentException or FormatException or InvalidOperationException or OverflowException or DocumentException)
        { error.Text = ex.Message; }
    }

    private void Submit(Action action) => apply.Click += (_, _) => Handle(() => { action(); DialogResult = true; });

    internal void ConfirmRows(IEnumerable<string> lines, Action confirm)
    {
        Height = 450;
        Field(L.Get("Advanced.Confirm"), new TextBox { Text = string.Join(Environment.NewLine, lines),
            Height = 265, TextWrapping = TextWrapping.Wrap, IsReadOnly = true, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalContentAlignment = VerticalAlignment.Top });
        Submit(confirm);
    }

    internal void EnterExtraField(ExtraFieldDefinition field, Action<string?> submit)
    {
        var entry = new ExtraEntry(body, [field]);
        Submit(() => submit(entry.Read()));
    }

    internal void EnterFormula(string initial, IEnumerable<string> symbols, Action<string?> submit)
    {
        Field(L.Get("ExtraFields.Title"), new TextBox
        {
            Text = string.Join(Environment.NewLine, symbols.Prepend("{amount}  + - * / %  abs(…)")),
            IsReadOnly = true, TextWrapping = TextWrapping.Wrap, Height = 180,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        });
        var formula = new TextBox { Text = initial, MaxLength = FinancialCalculator.MaximumLength };
        Field(L.Get("ExtraFields.Formula"), formula);
        Loaded += (_, _) => { formula.Focus(); formula.SelectAll(); };
        Submit(() => submit(string.IsNullOrWhiteSpace(formula.Text) ? null : formula.Text.Trim()));
    }

    internal void Pick<T>(IEnumerable<T> items, Func<T, string> label, Action<T> select, Action<T>? retire = null,
        Action<T>? edit = null, Action? create = null, Func<T, bool>? canEdit = null, Func<T, bool>? canRetire = null)
    {
        var values = items.ToArray();
        if (values.Length == 0 && create is null) throw new InvalidOperationException(L.Get("Advanced.Empty"));
        var list = new ListBox { ItemsSource = values.Select(label).ToArray(), SelectedIndex = 0, Height = 250 };
        Field(Title, list);
        Loaded += (_, _) => list.Focus();
        apply.IsEnabled = values.Length > 0;
        Submit(() => select(values[list.SelectedIndex]));
        if (create is not null) PickAction("ReferencesWindow.New", create);
        if (edit is not null)
        {
            var button = PickAction("MainWindow.Modify", () => edit(values[list.SelectedIndex]));
            void RefreshEdit() => button.IsEnabled = list.SelectedIndex >= 0 &&
                (canEdit is null || canEdit(values[list.SelectedIndex]));
            list.SelectionChanged += (_, _) => RefreshEdit();
            RefreshEdit();
        }
        if (retire is not null)
        {
            var button = PickAction("Advanced.Retire", () => retire(values[list.SelectedIndex]));
            void RefreshRetire() => button.IsEnabled = list.SelectedIndex >= 0 &&
                (canRetire is null || canRetire(values[list.SelectedIndex]));
            list.SelectionChanged += (_, _) => RefreshRetire();
            RefreshRetire();
        }
    }

    private Button PickAction(string key, Action action)
    {
        var button = new Button { Content = L.Get(key), Margin = new Thickness(4, 0, 0, 0) };
        button.Click += (_, _) => Handle(() => { action(); DialogResult = true; });
        actions.Children.Insert(actions.Children.Count - 2, button);
        return button;
    }

    internal void Batch(MainViewModel model, Transaction[] rows, bool replace)
    {
        var field = new ComboBox { ItemsSource = new[] { "Advanced.Label", "Advanced.Notes", "Common.Payee", "Common.PaymentMethod",
            "Common.Category", "Common.Subcategory" }.Select(k => L.Get(k)).ToArray(), SelectedIndex = 0 };
        Field(L.Get("Advanced.Field"), field);
        var find = new TextBox();
        if (replace) Field(L.Get("Advanced.Find"), find);
        var value = new TextBox();
        Field(L.Get("Advanced.Value"), value);
        var preview = new TextBox { IsReadOnly = true, TextWrapping = TextWrapping.Wrap, Height = 150,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalContentAlignment = VerticalAlignment.Top };
        Field(L.Get("Advanced.Preview"), preview);
        var drafts = new Dictionary<TransactionSelection, TransactionDraft>();
        void Refresh()
        {
            drafts.Clear();
            var lines = new List<string>();
            foreach (var row in rows)
            {
                var draft = MainViewModel.DraftOf(row);
                var old = (field.SelectedIndex switch
                {
                    0 => draft.Label, 1 => draft.Notes, 2 => draft.PayeeName, 3 => draft.PaymentMode,
                    4 => draft.CategoryName, _ => draft.SubcategoryName
                }) ?? "";
                var next = !replace ? value.Text : find.Text.Length == 0 ? old :
                    old.Replace(find.Text, value.Text, StringComparison.OrdinalIgnoreCase);
                if (old == next) continue;
                drafts.Add(new(row.Id, row.Revision), field.SelectedIndex switch
                {
                    0 => draft with { Label = next }, 1 => draft with { Notes = next },
                    2 => draft with { PayeeName = next }, 3 => draft with { PaymentMode = next },
                    4 => draft with { CategoryName = next, SubcategoryName = null },
                    _ => draft with { SubcategoryName = next }
                });
                var suffix = field.SelectedIndex == 4 && draft.SubcategoryName != null ? " / " + draft.SubcategoryName : "";
                lines.Add($"{row.Label} · {old}{suffix} → {next}");
            }
            preview.Text = string.Join(Environment.NewLine, lines);
            apply.IsEnabled = drafts.Count != 0;
        }
        field.SelectionChanged += (_, _) => Refresh();
        find.TextChanged += (_, _) => Refresh();
        value.TextChanged += (_, _) => Refresh();
        Refresh();
        Submit(() => model.EditBatch(drafts));
    }

    internal void Split(MainViewModel model, Transaction row)
    {
        var options = model.Categories.ToDictionary(x => x.Id);
        if (options.Count == 0) throw new InvalidOperationException(L.Get("Advanced.Empty"));
        string Name(LedgerCategory c) => c.ParentId is Guid p ? options[p].Name + " › " + c.Name : c.Name;
        var category = new ComboBox { ItemsSource = options.Values.OrderBy(Name).Select(x => new { Value = x, Name = Name(x) }).ToArray(),
            DisplayMemberPath = "Name", SelectedValuePath = "Value", SelectedIndex = 0 };
        var amount = new TextBox();
        var remaining = new TextBlock { Margin = new Thickness(0, 8, 0, 8), TextWrapping = TextWrapping.Wrap };
        var list = new ListBox { Height = 125 };
        var parts = model.Allocations.Where(x => x.TransactionId == row.Id).ToList();
        var total = ExactMoney.ToMinorUnits(row.Amount, row.Currency);
        string Format(long minor) => MoneyInput.FormatForEdit(ExactMoney.FromMinorUnits(minor, row.Currency), row.Currency.DecimalPlaces);
        Field(L.Get("Common.Category"), category);
        Field(L.Get("Advanced.Part"), amount);
        var add = new Button { Content = L.Get("Advanced.Add"), Margin = new Thickness(0, 6, 0, 0) };
        body.Children.Add(add);
        body.Children.Add(remaining);
        StyleList(list);
        AutomationProperties.SetName(list, Title);
        body.Children.Add(list);
        var remove = new Button { Content = L.Get("Advanced.Remove") };
        body.Children.Add(remove);
        var selection = new TransactionSelection(row.Id, row.Revision);
        var clear = new Button { Content = L.Get("Advanced.Clear"), IsEnabled = parts.Count != 0 };
        actions.Children.Insert(0, clear);
        clear.Click += (_, _) => Handle(() => { model.SetAllocations(selection, []); DialogResult = true; });
        void Refresh()
        {
            var rest = total - parts.Sum(x => x.AmountMinor);
            list.ItemsSource = parts.Select(x => $"{Name(options[x.SubcategoryId ?? x.CategoryId])} · {Format(x.AmountMinor)}").ToArray();
            remaining.Text = $"{row.Label} · {Format(total)} {row.Currency.Code}   {L.Get("Advanced.Remaining")}  {Format(rest)}";
            amount.Text = Format(rest);
            add.IsEnabled = rest > 0;
            apply.IsEnabled = rest == 0 && parts.Count >= 2;
        }
        add.Click += (_, _) => Handle(() =>
        {
            var c = (LedgerCategory)category.SelectedValue;
            var text = amount.Text.Trim();
            var minor = text.EndsWith('%') ? Allocation.Percentage(total, decimal.Parse(text[..^1],
                NumberStyles.AllowDecimalPoint | NumberStyles.AllowTrailingWhite, L.Culture)) :
                ExactMoney.ToMinorUnits(MoneyInput.ParseLocalized(text, row.Currency), row.Currency);
            if (minor <= 0 || minor > total - parts.Sum(x => x.AmountMinor) || parts.Count >= 100)
                throw new ArgumentException(L.Get("Advanced.SplitError"));
            parts.Add(new(row.Id, c.ParentId ?? c.Id, c.ParentId == null ? null : c.Id, minor));
            Refresh();
        });
        remove.Click += (_, _) =>
        {
            if (list.SelectedIndex < 0) return;
            var part = parts[list.SelectedIndex];
            parts.RemoveAt(list.SelectedIndex);
            Refresh();
            category.SelectedValue = options[part.SubcategoryId ?? part.CategoryId];
            amount.Text = Format(part.AmountMinor);
        };
        Refresh();
        Submit(() => model.SetAllocations(selection, parts));
    }
}
