using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Moneta.Core;
using Moneta.Core.Presentation;

namespace Moneta.App;

internal sealed class ExtraFieldsWindow : Window
{
    private sealed record TypeChoice(ExtraFieldKind Kind, string Label);
    private readonly MainViewModel _model;
    private readonly ListBox _fields = new();
    private readonly TextBlock _error = new() { TextWrapping = TextWrapping.Wrap };

    internal ExtraFieldsWindow(MainViewModel model)
    {
        _model = model;
        Title = L.Get("ExtraFields.Definitions");
        Language = System.Windows.Markup.XmlLanguage.GetLanguage(L.Culture.Name);
        Width = 560;
        Height = 410;
        MinWidth = 400;
        MinHeight = 300;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(StyleProperty, "MonetaDialogWindow");
        var content = new DockPanel { Margin = new Thickness(16) };
        var close = new Button { Content = L.Get("Common.Close"), IsCancel = true, HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 8, 0, 0) };
        DockPanel.SetDock(close, Dock.Bottom);
        content.Children.Add(close);
        var buttons = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        DockPanel.SetDock(buttons, Dock.Bottom);
        content.Children.Add(buttons);
        AddButton(buttons, "ReferencesWindow.New", () => Edit(null));
        AddButton(buttons, "MainWindow.Modify", () => Edit(Selected));
        AddButton(buttons, "ExtraFields.Formula", EditFormula);
        AddButton(buttons, "LedgerDeletion.Delete", Remove);
        AddButton(buttons, "Rules.MoveUp", () => Move(-1));
        AddButton(buttons, "Rules.MoveDown", () => Move(1));
        _error.SetResourceReference(TextBlock.ForegroundProperty, "NegativeBrush");
        AutomationProperties.SetLiveSetting(_error, AutomationLiveSetting.Polite);
        DockPanel.SetDock(_error, Dock.Bottom);
        content.Children.Add(_error);
        _fields.SetResourceReference(StyleProperty, "FinancialScopeList");
        AutomationProperties.SetName(_fields, Title);
        content.Children.Add(_fields);
        Content = content;
        Refresh();
        Loaded += (_, _) => _fields.Focus();
    }

    private ExtraFieldDefinition? Selected => _model.ExtraFieldDefinitions.ElementAtOrDefault(_fields.SelectedIndex);

    private void AddButton(Panel panel, string key, Action action)
    {
        var button = new Button { Content = L.Get(key), Margin = new Thickness(4, 4, 0, 0) };
        button.Click += (_, _) =>
        {
            _error.Text = "";
            try { action(); }
            catch (Exception error) when (error is ArgumentException or InvalidOperationException or DocumentException)
            { _error.Text = error.Message; }
        };
        panel.Children.Add(button);
    }

    private void Edit(ExtraFieldDefinition? prior)
    {
        var name = PromptWindow.Ask(this, Title, L.Get("ReferencesWindow.NamePrompt"), prior?.Name ?? "");
        if (name is null || !IsVisible) return;
        var kinds = Enum.GetValues<ExtraFieldKind>().OrderBy(kind => kind == prior?.Kind ? 0 : 1)
            .Select(kind => new TypeChoice(kind, TypeLabel(kind))).ToArray();
        var type = PromptWindow.Choose(this, Title, L.Get("Common.Type"), kinds, item => item.Label);
        if (type is null || !IsVisible) return;
        var changed = new ExtraFieldDefinition(prior?.Id ?? Guid.NewGuid(), name.Normalize(), type.Kind,
            type.Kind == ExtraFieldKind.Number ? prior?.Formula : null);
        _model.SetExtraFieldDefinitions(prior is null ? [.. _model.ExtraFieldDefinitions, changed] :
            _model.ExtraFieldDefinitions.Select(item => item.Id == prior.Id ? changed : item).ToArray());
        Refresh(changed.Id);
    }

    private void EditFormula()
    {
        if (Selected is not { Kind: ExtraFieldKind.Number } field) return;
        var symbols = _model.ExtraFieldDefinitions.Where(item => item.Kind == ExtraFieldKind.Number && item.Id != field.Id)
            .Select(item => "{" + item.Id.ToString("D") + "}  " + item.Name);
        var dialog = new AdvancedWindow(L.Get("ExtraFields.Formula")) { Owner = this };
        dialog.EnterFormula(field.Formula ?? "", symbols, expression =>
            _model.SetExtraFieldDefinitions(_model.ExtraFieldDefinitions.Select(item => item.Id == field.Id
                ? item with { Formula = expression } : item).ToArray()));
        if (dialog.ShowDialog() == true && IsVisible) Refresh(field.Id);
    }

    private void Move(int direction)
    {
        var index = _fields.SelectedIndex;
        var other = index + direction;
        var fields = _model.ExtraFieldDefinitions.ToArray();
        if (index < 0 || other < 0 || other >= fields.Length) return;
        (fields[index], fields[other]) = (fields[other], fields[index]);
        _model.SetExtraFieldDefinitions(fields);
        Refresh(fields[other].Id);
    }

    private void Remove()
    {
        if (Selected is not { } item || MonetaDialog.Show(this, item.Name, L.Get("ReferencesWindow.DeleteConfirmTitle"),
            DialogButtons.YesNo, DialogKind.Destructive) != DialogChoice.Yes || !IsVisible) return;
        _model.SetExtraFieldDefinitions(_model.ExtraFieldDefinitions.Where(field => field.Id != item.Id).ToArray());
        Refresh();
    }

    private void Refresh(Guid? select = null)
    {
        var fields = _model.ExtraFieldDefinitions;
        _fields.ItemsSource = fields.Select(item => item.Name + " · " + TypeLabel(item.Kind)).ToArray();
        _fields.SelectedIndex = Math.Max(0, fields.ToList().FindIndex(item => item.Id == select));
    }

    private static string TypeLabel(ExtraFieldKind kind) => L.Get(kind switch
    {
        ExtraFieldKind.Text => "ExtraFields.Text",
        ExtraFieldKind.Number => "ExtraFields.Number",
        ExtraFieldKind.Date => "Common.Date",
        _ => "ExtraFields.Boolean"
    });
}
