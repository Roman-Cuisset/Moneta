using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Moneta.App;

internal sealed record EntryReference(Guid Id, string Name);

public class ReferenceComboBox : ComboBox
{
    public static readonly DependencyProperty IsSuggestionHighlightedProperty = DependencyProperty.RegisterAttached(
        "IsSuggestionHighlighted", typeof(bool), typeof(ReferenceComboBox), new PropertyMetadata(false));

    public static bool GetIsSuggestionHighlighted(DependencyObject item) => (bool)item.GetValue(IsSuggestionHighlightedProperty);
    public static void SetIsSuggestionHighlighted(DependencyObject item, bool value) => item.SetValue(IsSuggestionHighlightedProperty, value);

    private EntryReference[]? _references;
    private string? _preservedText;
    private DispatcherOperation? _search;
    private int _suggestionIndex = -1;
    private bool _updatingSelection;
    private bool _settingReferences;
    private bool _searching;

    static ReferenceComboBox() => TextProperty.OverrideMetadata(typeof(ReferenceComboBox),
        new FrameworkPropertyMetadata(string.Empty, null, (control, value) =>
            ((ReferenceComboBox)control)._preservedText ?? value));

    public ReferenceComboBox()
    {
        DropDownOpened += (_, _) =>
        {
            if (Items.Count == 0) SetCurrentValue(IsDropDownOpenProperty, false);
        };
        DropDownClosed += (_, _) =>
        {
            HighlightSuggestion(-1);
            if (!_searching || _references is null) return;
            _searching = false;
            // WPF commits the highlighted item after closing on Enter. Keep its view until then.
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
            {
                if (!_searching && _references is not null && !ReferenceEquals(ItemsSource, _references))
                    ShowItems(_references, clearSelection: false);
            });
        };
    }

    internal bool IsCompleting => _searching || IsDropDownOpen;
    internal event EventHandler? EntryTextChanged;
    public int MaxInputLength { get; set; }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        if (GetTemplateChild("PART_EditableTextBox") is TextBox editor) editor.MaxLength = MaxInputLength;
    }

    internal void SetReferences(IEnumerable<EntryReference> references, string value, bool keepSelection = false)
    {
        var selected = keepSelection && SelectedItem is EntryReference item && item.Name == value ? item : null;
        _search?.Abort();
        _searching = false;
        _settingReferences = true;
        try
        {
            SetCurrentValue(IsDropDownOpenProperty, false);
            _references = references.OrderBy(item => item.Name, StringComparer.Create(L.Culture, ignoreCase: true)).ToArray();
            SetCurrentValue(DisplayMemberPathProperty, nameof(EntryReference.Name));
            // Text search is disabled, so assigning Text alone leaves SelectedItem/SelectedValue intact.
            ShowItems(_references, clearSelection: true);
            if (selected is null)
                SetCurrentValue(TextProperty, value);
            else
            {
                var current = Array.Find(_references, item => item.Id == selected.Id);
                SetCurrentValue(SelectedItemProperty, current);
                SetCurrentValue(TextProperty, current?.Name ?? string.Empty);
            }
        }
        finally { _settingReferences = false; }
    }

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property != TextProperty || _references is null || _settingReferences) return;
        EntryTextChanged?.Invoke(this, EventArgs.Empty);
        if (_updatingSelection || !IsKeyboardFocusWithin || IsReadOnly) return;

        HighlightSuggestion(-1);
        _searching = true;
        _search?.Abort();
        var text = Text;
        // Let the editable ComboBox finish processing the text change before updating its items.
        _search = Dispatcher.BeginInvoke(DispatcherPriority.Input, () => UpdateSuggestions(text));
    }

    protected override void OnSelectionChanged(SelectionChangedEventArgs e)
    {
        _updatingSelection = true;
        try { base.OnSelectionChanged(e); }
        finally { _updatingSelection = false; }
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (_references is null)
        {
            base.OnPreviewKeyDown(e);
            return;
        }
        if (IsDropDownOpen && e.Key == Key.Tab)
            SetCurrentValue(IsDropDownOpenProperty, false);
        else if (_searching && Keyboard.Modifiers == ModifierKeys.None && e.Key is Key.Up or Key.Down)
        {
            if (IsDropDownOpen && Items.Count > 0)
            {
                var next = _suggestionIndex < 0 && e.Key == Key.Up ? Items.Count - 1 :
                    Math.Clamp(_suggestionIndex + (e.Key == Key.Up ? -1 : 1), 0, Items.Count - 1);
                HighlightSuggestion(next);
            }
            e.Handled = true;
        }
        else if (_searching && e.Key is Key.Enter or Key.Escape)
        {
            _search?.Abort();
            if (e.Key == Key.Enter && !e.IsRepeat && _suggestionIndex >= 0)
                SetCurrentValue(SelectedIndexProperty, _suggestionIndex);
            if (IsDropDownOpen) SetCurrentValue(IsDropDownOpenProperty, false);
            else _searching = false;
            e.Handled = true;
        }
        else if (_searching && (e.Key == Key.F4 || e.Key == Key.System && e.SystemKey is Key.Up or Key.Down))
        {
            _search?.Abort();
            if (IsDropDownOpen)
            {
                SetCurrentValue(IsDropDownOpenProperty, false);
                e.Handled = true;
            }
            else _searching = false;
        }
        else if (e.IsRepeat && e.Key == Key.Enter) e.Handled = true;
        if (!e.Handled) base.OnPreviewKeyDown(e);
    }

    protected override void OnIsKeyboardFocusWithinChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnIsKeyboardFocusWithinChanged(e);
        if (!IsKeyboardFocusWithin && !IsDropDownOpen)
        {
            _search?.Abort();
            _searching = false;
        }
    }

    private void UpdateSuggestions(string text)
    {
        if (!_searching || !IsEnabled || !IsKeyboardFocusWithin || Text != text) return;
        var query = text.Trim();
        if (query.Length == 0)
        {
            ShowItems(_references!, clearSelection: true);
            SetCurrentValue(IsDropDownOpenProperty, Items.Count > 0);
            return;
        }
        var prefix = new List<EntryReference>();
        var partial = new List<EntryReference>();
        var comparison = L.Culture.CompareInfo;
        const CompareOptions options = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;
        foreach (var item in _references!)
        {
            if (comparison.IsPrefix(item.Name, query, options)) prefix.Add(item);
            else if (comparison.IndexOf(item.Name, query, options) >= 0) partial.Add(item);
        }
        prefix.AddRange(partial);
        var matches = prefix.ToArray();
        if (matches.Length > 0)
        {
            ShowItems(matches, clearSelection: true);
            SetCurrentValue(IsDropDownOpenProperty, true);
        }
        else
        {
            SetCurrentValue(IsDropDownOpenProperty, false);
            ShowItems(_references!, clearSelection: true);
            _searching = true;
        }
    }

    private void HighlightSuggestion(int index)
    {
        if (_suggestionIndex >= 0 && ItemContainerGenerator.ContainerFromIndex(_suggestionIndex) is DependencyObject oldItem)
            SetIsSuggestionHighlighted(oldItem, false);
        _suggestionIndex = index;
        if (index < 0) return;

        if (GetTemplateChild("ItemsHostPresenter") is ItemsPresenter presenter &&
            VisualTreeHelper.GetChildrenCount(presenter) > 0 &&
            VisualTreeHelper.GetChild(presenter, 0) is VirtualizingPanel panel)
            panel.BringIndexIntoViewPublic(index);
        if (ItemContainerGenerator.ContainerFromIndex(index) is FrameworkElement item)
        {
            SetIsSuggestionHighlighted(item, true);
            item.BringIntoView();
        }
    }

    protected override void PrepareContainerForItemOverride(DependencyObject element, object item)
    {
        base.PrepareContainerForItemOverride(element, item);
        SetIsSuggestionHighlighted(element, _suggestionIndex >= 0 && _suggestionIndex < Items.Count &&
            ReferenceEquals(Items[_suggestionIndex], item));
    }

    private void ShowItems(EntryReference[] items, bool clearSelection)
    {
        var text = Text;
        // A selection removed by filtering writes an empty string back to Text. Preserve the
        // editor's current value so its caret, selection, and undo history stay intact.
        _preservedText = text;
        try
        {
            if (clearSelection) SetCurrentValue(SelectedIndexProperty, -1);
            SetCurrentValue(ItemsSourceProperty, items);
            SetCurrentValue(TextProperty, text);
        }
        finally { _preservedText = null; }
    }
}
