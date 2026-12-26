using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Moneta.Core;

namespace Moneta.App;

internal sealed class ExtraEntry
{
    private sealed record Field(ExtraFieldDefinition Definition, CheckBox Present, Control Input);
    private readonly List<Field> _fields = [];
    private readonly CultureInfo _culture = L.FormatCulture;

    internal ExtraEntry(Panel host, IReadOnlyList<ExtraFieldDefinition> definitions)
    {
        foreach (var definition in definitions.Where(item => item.Formula is null))
        {
            var input = definition.Kind == ExtraFieldKind.Boolean
                ? (Control)new ComboBox { ItemsSource = new[] { L.Get("Dialog.No").Replace("_", ""), L.Get("Dialog.Yes").Replace("_", "") }, SelectedIndex = 0 }
                : new TextBox { MaxLength = ExtraFields.MaxTextLength, TextWrapping = TextWrapping.Wrap };
            var check = new CheckBox
            {
                Content = new TextBlock { Text = definition.Name, TextWrapping = TextWrapping.Wrap },
                Margin = new Thickness(0, 6, 0, 3)
            };
            input.IsEnabled = false;
            check.Checked += (_, _) => input.IsEnabled = true;
            check.Unchecked += (_, _) => input.IsEnabled = false;
            AutomationProperties.SetName(check, definition.Name);
            AutomationProperties.SetName(input, definition.Name);
            host.Children.Add(check);
            host.Children.Add(input);
            _fields.Add(new(definition, check, input));
        }
    }

    internal void Load(string? encoded)
    {
        var values = ExtraFields.Decode(encoded);
        foreach (var field in _fields)
        {
            field.Present.IsChecked = values.TryGetValue(field.Definition.Id, out var value);
            if (field.Input is TextBox text)
                text.Text = value is null ? "" : ExtraFields.FormatValue(field.Definition.Kind, value, _culture);
            else if (field.Input is ComboBox combo)
                combo.SelectedIndex = value == "true" ? 1 : 0;
        }
    }

    internal string? Read()
    {
        var values = new Dictionary<Guid, string>();
        foreach (var field in _fields.Where(field => field.Present.IsChecked == true))
            values.Add(field.Definition.Id, ExtraFields.Canonicalize(field.Definition.Kind, Raw(field), _culture));
        return ExtraFields.Encode(values);
    }

    internal void Capture(Dictionary<string, string?> fields)
    {
        foreach (var field in _fields.Where(field => field.Present.IsChecked == true))
            fields.Add("extra-" + field.Definition.Id.ToString("D"), Raw(field));
    }

    internal void Restore(Dictionary<string, string?> fields)
    {
        foreach (var field in _fields)
        {
            var key = "extra-" + field.Definition.Id.ToString("D");
            field.Present.IsChecked = fields.TryGetValue(key, out var value) && value is not null;
            if (field.Input is TextBox text) text.Text = value ?? "";
            else if (field.Input is ComboBox combo) combo.SelectedIndex = value == "true" ? 1 : 0;
        }
    }

    private static string Raw(Field field) => field.Input is TextBox text ? text.Text :
        ((ComboBox)field.Input).SelectedIndex == 1 ? "true" : "false";
}
