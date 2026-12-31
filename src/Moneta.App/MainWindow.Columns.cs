using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;
using Moneta.Core;
using Moneta.Core.Presentation;

namespace Moneta.App;

public partial class MainWindow
{
    private static readonly string[] EssentialColumns = ["Date", "Description", "Debit", "Credit"];
    private readonly Dictionary<string, (DataGridLength Width, int Index, bool Visible)> _defaultColumns = [];
    private readonly List<DataGridColumn> _layoutColumns = [];
    private readonly Dictionary<DataGridColumn, string> _columnKeys = [];
    private readonly DispatcherTimer _columnSaveTimer = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private Guid _columnsDocumentId;
    private bool _columnsDocumentProtected;
    private bool _applyingColumns;
    private readonly Dictionary<Guid, DataGridColumn> _extraColumns = [];
    private DependencyPropertyDescriptor? _columnWidthDescriptor;

    private void InitializeRegisterColumns()
    {
        _columnSaveTimer.Tick += (_, _) => { _columnSaveTimer.Stop(); SaveRegisterColumnLayout(); };
        _columnKeys[RegisterDateColumn] = "Date";
        _columnKeys[RegisterModeColumn] = "Mode";
        _columnKeys[RegisterDescriptionColumn] = "Description";
        _columnKeys[RegisterCategoryColumn] = "Category";
        _columnKeys[RegisterDebitColumn] = "Debit";
        _columnKeys[RegisterCreditColumn] = "Credit";
        _columnKeys[RegisterBalanceColumn] = "Balance";
        _columnKeys[RegisterStatusColumn] = "Status";
        _columnWidthDescriptor = DependencyPropertyDescriptor.FromProperty(DataGridColumn.WidthProperty, typeof(DataGridColumn));
        var columns = TransactionsGrid.Columns.OrderBy(column => column.DisplayIndex).ToArray();
        for (var index = 0; index < columns.Length; index++)
        {
            var column = columns[index];
            _layoutColumns.Add(column);
            if (ColumnKey(column) is { } key) _defaultColumns[key] = (column.Width, index, column.Visibility == Visibility.Visible);
            _columnWidthDescriptor?.AddValueChanged(column, RegisterColumnWidth_Changed);
        }
    }

    private void DisposeRegisterColumns()
    {
        if (_columnWidthDescriptor is null) return;
        foreach (var column in _layoutColumns)
            _columnWidthDescriptor.RemoveValueChanged(column, RegisterColumnWidth_Changed);
        _columnWidthDescriptor = null;
    }

    private string? ColumnKey(DataGridColumn column) => _columnKeys.TryGetValue(column, out var key) ? key : null;

    private bool IsEssential(DataGridColumn column) => ColumnKey(column) is { } key && EssentialColumns.Contains(key);

    private void RegisterColumnWidth_Changed(object? sender, EventArgs e)
    {
        if (_applyingColumns) return;
        _columnSaveTimer.Stop();
        _columnSaveTimer.Start();
    }

    private void RegisterColumns_Reordered(object? sender, DataGridColumnEventArgs e)
    {
        if (_applyingColumns) return;
        _ = e;
        SaveRegisterColumnLayout();
    }

    internal void ApplyRegisterColumnLayoutForCurrentDocument()
    {
        var isProtected = _workspace.IsProtected;
        var documentId = !isProtected && _workspace.Model is { IsDemo: false } model ? model.DocumentId : Guid.Empty;
        if (documentId != _columnsDocumentId || isProtected != _columnsDocumentProtected)
        {
            if (_columnsDocumentId != Guid.Empty && !_columnsDocumentProtected)
            {
                if (_columnSaveTimer.IsEnabled) _columnSaveTimer.Stop();
                SaveRegisterColumnLayout();
            }
            else if (_columnSaveTimer.IsEnabled)
            {
                _columnSaveTimer.Stop();
            }
            _columnsDocumentId = documentId;
            _columnsDocumentProtected = isProtected;
        }
        ApplyRegisterColumnLayout(_columnsDocumentId);
    }

    private void ApplyRegisterColumnLayout(Guid documentId)
    {
        if (_layoutColumns.Count == 0) return;
        _applyingColumns = true;
        try
        {
            var prefs = !_columnsDocumentProtected && documentId != Guid.Empty &&
                App.Settings.Current.RegisterLayouts.TryGetValue(documentId.ToString("D"), out var stored)
                ? stored.ToDictionary(item => item.Key, item => item) : null;
            var columns = _layoutColumns.Where(column => ColumnKey(column) is not null).ToArray();
            var ordered = columns.Select((column, fallback) =>
            {
                var key = ColumnKey(column)!;
                var original = _defaultColumns[key];
                var pref = prefs is not null && prefs.TryGetValue(key, out var saved) ? saved : null;
                var visible = IsEssential(column) || (pref?.Visible ?? original.Visible);
                column.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
                column.Width = pref is null ? original.Width : RestoreWidth(pref);
                return (Column: column, Index: pref?.DisplayIndex ?? original.Index, Fallback: fallback);
            }).OrderBy(item => item.Index).ThenBy(item => item.Fallback).ToArray();
            for (var index = 0; index < ordered.Length; index++) ordered[index].Column.DisplayIndex = index;
            ApplySignedRegisterAmount();
            UpdateRegisterColumnMenu();
        }
        finally { _applyingColumns = false; }
    }

    private void SignedRegisterAmount_Click(object sender, RoutedEventArgs e)
    {
        App.SaveSettings(App.Settings.Current with { SignedRegisterAmount = SignedRegisterAmountItem.IsChecked }, this);
        ApplySignedRegisterAmount();
    }

    private void ApplySignedRegisterAmount() => ApplySignedRegisterAmount(App.Settings.Current.SignedRegisterAmount);

    internal void ApplySignedRegisterAmount(bool signed)
    {
        SignedRegisterAmountItem.IsChecked = signed;
        RegisterDebitColumn.Header = L.Get(signed ? "ReconciliationWindow.AmountSigned" : "MainWindow.Flow");
        var path = signed ? nameof(LedgerRow.SignedAmountText) : nameof(LedgerRow.DebitText);
        if (RegisterDebitColumn.Binding is not Binding binding || binding.Path.Path != path)
            RegisterDebitColumn.Binding = new Binding(path);
        RegisterCreditColumn.Visibility = signed ? Visibility.Collapsed : Visibility.Visible;
    }

    private static DataGridLength RestoreWidth(RegisterColumnPreference preference) => preference.Unit switch
    {
        "Auto" => DataGridLength.Auto,
        "Star" => new DataGridLength(preference.Width <= 0 ? 1 : preference.Width, DataGridLengthUnitType.Star),
        _ => new DataGridLength(Math.Max(0, preference.Width), DataGridLengthUnitType.Pixel)
    };

    private void SaveRegisterColumnLayout()
    {
        if (!_persistWindowPreferences || _applyingColumns || _columnsDocumentProtected || _workspace.IsProtected || _columnsDocumentId == Guid.Empty) return;
        var prefs = CaptureRegisterColumns();
        var key = _columnsDocumentId.ToString("D");
        var previous = App.Settings.Current.RegisterLayouts;
        if (previous.TryGetValue(key, out var existing) && SameLayout(existing, prefs)) return;
        var updated = new Dictionary<string, IReadOnlyList<RegisterColumnPreference>>(previous) { [key] = prefs };
        App.SaveSettings(App.Settings.Current with { RegisterLayouts = updated }, this);
    }

    private static bool SameLayout(IReadOnlyList<RegisterColumnPreference> left, IReadOnlyList<RegisterColumnPreference> right) =>
        left.Count == right.Count && left.Zip(right).All(pair =>
            pair.First.Key == pair.Second.Key && pair.First.Visible == pair.Second.Visible &&
            pair.First.Unit == pair.Second.Unit && pair.First.DisplayIndex == pair.Second.DisplayIndex &&
            Math.Abs(pair.First.Width - pair.Second.Width) < 0.5);

    private RegisterColumnPreference[] CaptureRegisterColumns()
    {
        var result = new List<RegisterColumnPreference>();
        foreach (var column in TransactionsGrid.Columns.OrderBy(item => item.DisplayIndex))
        {
            if (ColumnKey(column) is not { } key) continue;
            var unit = column.Width.IsAuto ? "Auto" : column.Width.IsStar ? "Star" : "Pixel";
            var width = unit == "Auto" ? 0 : column.Width.IsStar ? column.Width.Value : column.ActualWidth > 0 ? column.ActualWidth : column.Width.Value;
            result.Add(new RegisterColumnPreference(key, column.Visibility == Visibility.Visible, Math.Round(width, 2), unit, column.DisplayIndex));
        }
        return result.ToArray();
    }

    private void RegisterColumnVisibility_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: string key, IsChecked: bool visible }) return;
        var column = _layoutColumns.FirstOrDefault(item => ColumnKey(item) == key);
        if (column is null || IsEssential(column)) return;
        _applyingColumns = true;
        try { column.Visibility = visible ? Visibility.Visible : Visibility.Collapsed; }
        finally { _applyingColumns = false; }
        UpdateRegisterColumnMenu();
        SaveRegisterColumnLayout();
    }

    private void ResetRegisterColumns_Click(object sender, RoutedEventArgs e)
    {
        _columnSaveTimer.Stop();
        var updated = new Dictionary<string, IReadOnlyList<RegisterColumnPreference>>(App.Settings.Current.RegisterLayouts);
        var extras = new Dictionary<string, IReadOnlyList<Guid>>(App.Settings.Current.RegisterExtraColumns);
        if (!_columnsDocumentProtected && !_workspace.IsProtected && _columnsDocumentId != Guid.Empty)
        {
            var key = _columnsDocumentId.ToString("D");
            updated.Remove(key);
            extras.Remove(key);
        }
        if (App.SaveSettings(App.Settings.Current with { RegisterLayouts = updated, RegisterExtraColumns = extras,
                SignedRegisterAmount = false, CompactRegister = false }, this))
        {
            foreach (var column in _extraColumns.Values) TransactionsGrid.Columns.Remove(column);
            _extraColumns.Clear();
        }
        ApplyRegisterDensity();
        ApplyRegisterColumnLayout(_columnsDocumentId);
    }

    private void UpdateRegisterColumnMenu()
    {
        if (RegisterModeColumnItem is null || RegisterCategoryColumnItem is null || RegisterStatusColumnItem is null) return;
        RegisterModeColumnItem.IsChecked = RegisterModeColumn.Visibility == Visibility.Visible;
        RegisterCategoryColumnItem.IsChecked = RegisterCategoryColumn.Visibility == Visibility.Visible;
        RegisterBalanceColumnItem.IsChecked = RegisterBalanceColumn.Visibility == Visibility.Visible;
        RegisterStatusColumnItem.IsChecked = RegisterStatusColumn.Visibility == Visibility.Visible;
    }

    private void RefreshExtraColumns(object? sender = null, PropertyChangedEventArgs? args = null)
    {
        var model = _workspace.Model;
        var definitions = model?.ExtraFieldDefinitions ?? [];
        var visible = model is { IsDemo: false } && !_workspace.IsProtected &&
            App.Settings.Current.RegisterExtraColumns.TryGetValue(model.DocumentId.ToString("D"), out var stored)
            ? stored.ToHashSet() : args is not null ? _extraColumns.Keys.ToHashSet() : [];
        foreach (var column in _extraColumns.Values) TransactionsGrid.Columns.Remove(column);
        _extraColumns.Clear();
        ExtraColumnsMenu.Items.Clear();
        ExtraColumnsMenu.Visibility = definitions.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var definition in definitions.Where(item => visible.Contains(item.Id)))
            ShowExtraColumn(definition);
        model?.RefreshDisplayLanguage();
    }

    private void ExtraColumns_Opened(object sender, RoutedEventArgs e)
    {
        if (!ReferenceEquals(sender, e.Source)) return;
        ExtraColumnsMenu.Items.Clear();
        foreach (var definition in _workspace.Model?.ExtraFieldDefinitions ?? [])
        {
            var item = new MenuItem
            {
                Header = new TextBlock { Text = definition.Name },
                IsCheckable = true,
                IsChecked = _extraColumns.ContainsKey(definition.Id)
            };
            item.Click += (_, _) =>
            {
                if (item.IsChecked) ShowExtraColumn(definition);
                else if (_extraColumns.Remove(definition.Id, out var column)) TransactionsGrid.Columns.Remove(column);
                if (_workspace.Model is { IsDemo: false } model && !_workspace.IsProtected)
                {
                    var saved = new Dictionary<string, IReadOnlyList<Guid>>(App.Settings.Current.RegisterExtraColumns)
                    {
                        [model.DocumentId.ToString("D")] = _extraColumns.Keys.ToArray()
                    };
                    if (!App.SaveSettings(App.Settings.Current with { RegisterExtraColumns = saved }, this)) RefreshExtraColumns();
                }
            };
            ExtraColumnsMenu.Items.Add(item);
        }
    }

    private void ShowExtraColumn(ExtraFieldDefinition definition)
    {
        if (_extraColumns.ContainsKey(definition.Id)) return;
        var column = new DataGridTextColumn
        {
            Header = new TextBlock { Text = definition.Name, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = definition.Name },
            Binding = new Binding("Transaction.ExtraValues") { Converter = new ExtraValueConverter(definition) },
            Width = 135, CanUserSort = false, IsReadOnly = true
        };
        _extraColumns.Add(definition.Id, column);
        TransactionsGrid.Columns.Add(column);
    }

    private sealed class ExtraValueConverter(ExtraFieldDefinition definition) : IValueConverter
    {
        private static readonly ConditionalWeakTable<string, IReadOnlyDictionary<Guid, string>> DecodedCache = new();

        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            if (value is not string encoded) return "";
            var values = DecodedCache.GetValue(encoded, static raw => ExtraFields.Decode(raw));
            return values.TryGetValue(definition.Id, out var field)
                ? ExtraFields.FormatValue(definition.Kind, field, L.FormatCulture) : "";
        }

        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
            Binding.DoNothing;
    }
}
