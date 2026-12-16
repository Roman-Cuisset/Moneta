using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace Moneta.App;

public sealed record CheckListChoice(Guid Id, string Label, bool IsChild = false, bool Enabled = true);

public sealed class CheckListEntry : INotifyPropertyChanged
{
    private readonly Action<CheckListEntry, bool> _changed;
    private bool _checked;
    private bool _enabled;

    internal CheckListEntry(CheckListChoice choice, bool isChecked, Action<CheckListEntry, bool> changed)
    {
        Id = choice.Id;
        Label = choice.Label;
        IsChild = choice.IsChild;
        _enabled = choice.Enabled;
        _checked = isChecked;
        _changed = changed;
    }

    public Guid Id { get; }
    public string Label { get; }
    public bool IsChild { get; }
    public string SearchKey { get; internal set; } = string.Empty;
    public bool Enabled
    {
        get => _enabled;
        internal set
        {
            if (_enabled == value) return;
            _enabled = value;
            PropertyChanged?.Invoke(this, new(nameof(Enabled)));
        }
    }
    public bool Checked
    {
        get => _checked;
        set
        {
            if (_checked == value) return;
            _changed(this, value);
        }
    }
    internal void SetChecked(bool value)
    {
        if (_checked == value) return;
        _checked = value;
        PropertyChanged?.Invoke(this, new(nameof(Checked)));
    }
    public event PropertyChangedEventHandler? PropertyChanged;
}

/// <summary>
/// Multi-select checklist with search, select-all/select-none and a readable summary.
/// When <see cref="IsAllMode"/> is true, the selection is "all current and future entries";
/// a custom selection containing every current entry stays a distinct explicit list.
/// </summary>
public partial class CheckListPicker : UserControl
{
    private readonly List<CheckListEntry> _all = [];
    private readonly HashSet<Guid> _selected = [];
    private readonly ObservableCollection<CheckListEntry> _visible = [];
    private bool _allMode = true;
    private bool _updating;
    private long _lastClosedTicks;

    public CheckListPicker()
    {
        InitializeComponent();
        Items.ItemsSource = _visible;
        Search.TextChanged += (_, _) => ApplyFilter();
    }

    public event EventHandler? SelectionChanged;

    public string AllSummary { get; set; } = string.Empty;
    public string NoneSummary { get; set; } = string.Empty;
    public string ManySummaryFormat { get; set; } = "{0}";
    public bool AllowEmptySelection { get; set; } = true;
    public string SummaryText { get; private set; } = string.Empty;

    /// <summary>Null when All mode is active; otherwise the explicit selected identifiers (possibly empty).</summary>
    public IReadOnlyList<Guid>? Selection => _allMode ? null : _selected.OrderBy(id => id).ToArray();
    public bool IsAllMode => _allMode;
    public IReadOnlyList<Guid> ItemIds => _all.Select(item => item.Id).ToArray();

    public void SetItems(IEnumerable<CheckListChoice> choices, bool allMode, IEnumerable<Guid>? selection)
    {
        var list = choices.ToArray();
        _all.Clear();
        _selected.Clear();
        _allMode = allMode;
        var ids = list.Where(item => item.Enabled).Select(item => item.Id).ToHashSet();
        if (!allMode && selection is not null)
            foreach (var id in selection)
                if (ids.Contains(id)) _selected.Add(id);
        _updating = true;
        foreach (var choice in list)
        {
            var isChecked = _allMode || _selected.Contains(choice.Id);
            _all.Add(new CheckListEntry(choice, isChecked, EntryChanged) { SearchKey = Normalize(choice.Label) });
        }
        _updating = false;
        ApplyFilter();
        UpdateSummary();
    }

    /// <summary>Rebuilds the available entries while preserving All mode or explicit identifiers.</summary>
    public void UpdateChoices(IEnumerable<CheckListChoice> choices)
    {
        var mode = _allMode;
        var selection = _allMode ? null : _selected.ToArray();
        SetItems(choices, mode, selection);
    }

    public void SetSelection(bool allMode, IEnumerable<Guid>? selection)
    {
        if (allMode || selection is null) { _allMode = allMode; _selected.Clear(); }
        else
        {
            _allMode = false;
            _selected.Clear();
            foreach (var id in selection)
                if (_all.Any(item => item.Id == id)) _selected.Add(id);
        }
        RefreshChecked();
        UpdateSummary();
    }

    public void SetAllMode() => ApplySelectionChange(() => { _allMode = true; _selected.Clear(); });

    public void ClearSelection() => ApplySelectionChange(() => { _allMode = false; _selected.Clear(); });

    private void ApplySelectionChange(Action change)
    {
        change();
        RefreshChecked();
        UpdateSummary();
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    private void EntryChanged(CheckListEntry entry, bool value)
    {
        if (_updating) return;
        if (!entry.Enabled) { RefreshChecked(); return; }
        if (_allMode)
        {
            _allMode = false;
            _selected.Clear();
            foreach (var item in _all) _selected.Add(item.Id);
        }
        if (value) _selected.Add(entry.Id); else _selected.Remove(entry.Id);
        if (!AllowEmptySelection && _selected.Count == 0 && _all.Count > 0)
            _selected.Add(entry.Id);
        RefreshChecked();
        UpdateSummary();
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    private void RefreshChecked()
    {
        _updating = true;
        try
        {
            foreach (var entry in _all)
                entry.SetChecked(entry.Enabled && (_allMode || _selected.Contains(entry.Id)));
        }
        finally { _updating = false; }
    }

    private void ApplyFilter()
    {
        var terms = Normalize(Search.Text ?? string.Empty)
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Distinct().ToArray();
        _visible.Clear();
        foreach (var entry in _all)
            if (terms.Length == 0 || terms.All(term => entry.SearchKey.Contains(term, StringComparison.OrdinalIgnoreCase)))
                _visible.Add(entry);
        EmptyNotice.Visibility = _visible.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateSummary()
    {
        var active = _all.Where(item => item.Enabled).ToArray();
        var chosen = _allMode ? active : active.Where(item => _selected.Contains(item.Id)).ToArray();
        var summary = _allMode ? AllSummary
            : chosen.Length == 0 ? NoneSummary
            : chosen.Length == 1 ? chosen[0].Label
            : chosen.Length == active.Length && active.Length > 0 ? AllSummary
            : string.Format(L.Culture, ManySummaryFormat, chosen.Length);
        SummaryText = summary;
        ToggleText.Text = summary;
        Toggle.ToolTip = summary;
        AutomationProperties.SetName(Toggle, summary);
    }

    private static string Normalize(string text)
    {
        var decomposed = text.Normalize(System.Text.NormalizationForm.FormD);
        var builder = new System.Text.StringBuilder(decomposed.Length);
        foreach (var character in decomposed)
            if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(character) != System.Globalization.UnicodeCategory.NonSpacingMark)
                builder.Append(character);
        return builder.ToString().Normalize();
    }

    private void OpenPopup()
    {
        Toggle.IsChecked = true;
        Popup.IsOpen = true;
        Dispatcher.BeginInvoke(() => { Search.Focus(); Search.SelectAll(); }, DispatcherPriority.Input);
    }

    private void Toggle_Click(object sender, RoutedEventArgs e)
    {
        if (Popup.IsOpen) { Popup.IsOpen = false; return; }
        // A StaysOpen=false popup closes on the mouse-down over its own toggle; do not reopen on the trailing click.
        if (Environment.TickCount64 - _lastClosedTicks < 250 && Toggle.IsMouseOver)
        {
            Toggle.IsChecked = false;
            return;
        }
        OpenPopup();
    }

    private void Popup_Closed(object? sender, EventArgs e)
    {
        _lastClosedTicks = Environment.TickCount64;
        Toggle.IsChecked = false;
        UpdateSummary();
    }

    private void SelectAll_Click(object sender, RoutedEventArgs e)
    {
        Search.Text = string.Empty;
        ApplySelectionChange(() => { _allMode = true; _selected.Clear(); });
    }

    private void SelectNone_Click(object sender, RoutedEventArgs e) => ApplySelectionChange(() =>
    {
        _allMode = false;
        _selected.Clear();
    });

    private void Picker_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Popup.IsOpen) return;
        if (e.Key is Key.Enter or Key.Space or Key.Down && Toggle.IsKeyboardFocusWithin)
        {
            e.Handled = true;
            OpenPopup();
        }
    }

    private void Popup_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        e.Handled = true;
        Popup.IsOpen = false;
        Toggle.Focus();
    }
}
