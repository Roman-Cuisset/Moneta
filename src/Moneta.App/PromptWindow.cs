using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Markup;

namespace Moneta.App;

/// <summary>Small modal form for names and single-choice pickers; uses the Moneta dialog shell.</summary>
internal sealed class PromptWindow : Window
{
    private readonly TextBox _text = new() { MaxLength = 240 };
    private readonly ListBox _list = new() { MinHeight = 120, MaxHeight = 260 };
    private readonly List<object> _values = [];
    private readonly TextBlock _error = new() { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
    private readonly Func<string, string?>? _validate;

    private PromptWindow(string title, string prompt, string? initial, IEnumerable<(object Value, string Label)> choices,
        Func<string, string?>? validate, bool allowEmpty)
    {
        Title = title;
        Width = 430;
        SizeToContent = SizeToContent.Height;
        MinWidth = 360;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Language = XmlLanguage.GetLanguage(L.Culture.Name);
        SetResourceReference(StyleProperty, "MonetaDialogWindow");
        _validate = validate;
        var root = new DockPanel { Margin = new Thickness(18) };
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        DockPanel.SetDock(actions, Dock.Bottom);
        root.Children.Add(actions);
        _error.SetResourceReference(TextBlock.ForegroundProperty, "NegativeBrush");
        DockPanel.SetDock(_error, Dock.Bottom);
        root.Children.Add(_error);
        var body = new StackPanel();
        body.Children.Add(new TextBlock { Text = prompt, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) });
        if (choices.Any())
        {
            foreach (var (value, label) in choices)
            {
                _values.Add(value);
                _list.Items.Add(label);
            }
            _list.SelectedIndex = 0;
            AutomationProperties.SetName(_list, prompt);
            body.Children.Add(_list);
            _list.MouseDoubleClick += (_, _) => Accept();
            _list.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) { e.Handled = true; Accept(); } };
        }
        else
        {
            _text.Text = initial ?? string.Empty;
            _text.MaxLength = Math.Clamp(initial?.Length > 120 ? initial.Length : 120, 1, 120);
            if (initial is { Length: > 120 }) _text.MaxLength = initial.Length;
            AutomationProperties.SetName(_text, prompt);
            body.Children.Add(_text);
            _text.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) { e.Handled = true; Accept(); } };
            Loaded += (_, _) => { _text.Focus(); _text.SelectAll(); };
        }
        root.Children.Add(body);
        var cancel = new Button { Content = L.Get("Common.Cancel"), IsCancel = true, MinWidth = 80, Margin = new Thickness(8, 0, 0, 0) };
        var apply = new Button { Content = L.Get("Common.Apply"), IsDefault = true, MinWidth = 80 };
        apply.SetResourceReference(StyleProperty, "PrimaryButton");
        apply.Click += (_, _) => Accept();
        actions.Children.Add(apply);
        actions.Children.Add(cancel);
        Content = root;
        if (!allowEmpty) Loaded += (_, _) => { if (_values.Count == 0 && string.IsNullOrWhiteSpace(_text.Text)) _text.Focus(); };
    }

    private string? ResultText { get; set; }
    private object? ResultValue { get; set; }

    internal static string? Ask(Window? owner, string title, string prompt, string initial = "", Func<string, string?>? validate = null)
    {
        var dialog = new PromptWindow(title, prompt, initial, [], validate, allowEmpty: false);
        if (owner is { IsVisible: true }) dialog.Owner = owner;
        return dialog.ShowDialog() == true ? dialog.ResultText : null;
    }

    internal static T? Choose<T>(Window? owner, string title, string prompt, IEnumerable<T> choices, Func<T, string> label) where T : class
    {
        var items = choices.Select(item => ((object)item, label(item))).ToArray();
        if (items.Length == 0) return null;
        var dialog = new PromptWindow(title, prompt, null, items, null, allowEmpty: false);
        if (owner is { IsVisible: true }) dialog.Owner = owner;
        return dialog.ShowDialog() == true ? dialog.ResultValue as T : null;
    }

    private void Accept()
    {
        if (_values.Count > 0)
        {
            ResultValue = _list.SelectedIndex >= 0 ? _values[_list.SelectedIndex] : null;
            DialogResult = true;
            return;
        }
        var text = _text.Text.Trim();
        if (text.Length == 0)
        {
            ShowError(L.Get("PromptWindow.ValueRequired"));
            return;
        }
        if (_validate?.Invoke(text) is { } error)
        {
            ShowError(error);
            return;
        }
        ResultText = text;
        DialogResult = true;
    }

    private void ShowError(string message)
    {
        _error.Text = message;
        _error.Visibility = Visibility.Visible;
    }
}
