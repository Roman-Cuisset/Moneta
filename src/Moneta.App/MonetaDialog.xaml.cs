using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Moneta.App;

public partial class MonetaDialog : Window
{
    private DialogChoice _choice;

    internal static DialogChoice Show(Window? owner, string message, string title,
        DialogButtons buttons = DialogButtons.Ok, DialogKind kind = DialogKind.Information, string? details = null)
    {
        var dialog = new MonetaDialog(message, title, buttons, kind, details);
        var previousFocus = Keyboard.FocusedElement;
        if (owner is { IsVisible: true })
        {
            dialog.Owner = owner;
            dialog.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }
        else dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;

        dialog.ShowDialog();
        if (owner is { IsActive: true } && previousFocus is UIElement { IsVisible: true, IsEnabled: true } previous &&
            Window.GetWindow(previous) == owner)
            Keyboard.Focus(previous);
        return dialog._choice;
    }

    internal MonetaDialog(string message, string title, DialogButtons buttons, DialogKind kind, string? details)
    {
        InitializeComponent();
        WindowWorkArea.Attach(this);
        Title = title;
        Message.Text = message;
        KindLabel.Text = L.Get($"Dialog.Kind.{kind}");
        var (icon, ink, background) = kind switch
        {
            DialogKind.Error or DialogKind.Destructive => ("M2,2 L12,12 M12,2 L2,12", "NegativeBrush", "DangerSurfaceBrush"),
            DialogKind.Warning => ("M7,1 L13,13 H1 Z M7,5 V8 M7,10 V10.3", "WarningBrush", "WarningSurfaceBrush"),
            DialogKind.Success or DialogKind.Confirmation => ("M1,7 L5,11 L13,3", "AccentBrush", "AccentSoftBrush"),
            DialogKind.Question => ("M3,4 C3,0 11,0 11,4 C11,7 7,7 7,9 M7,12 V12.3", "AccentBrush", "AccentSoftBrush"),
            _ => ("M7,2 V2.3 M7,6 V12", "AccentBrush", "AccentSoftBrush")
        };
        KindIcon.Data = Geometry.Parse(icon);
        KindIcon.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, ink);
        KindBadge.SetResourceReference(Border.BackgroundProperty, background);
        if (!string.IsNullOrWhiteSpace(details))
        {
            TechnicalText.Text = details;
            Details.Visibility = Visibility.Visible;
        }
        ConfigureActions(buttons, kind);
    }

    private void ConfigureActions(DialogButtons buttons, DialogKind kind)
    {
        var choices = DialogActions.For(buttons, kind);
        _choice = choices[^1].Choice;
        foreach (var (choice, label, destructive) in choices)
        {
            var safeDefault = choice == _choice;
            var style = destructive ? "DangerButton" : safeDefault ? "PrimaryButton" : null;
            var button = new Button
            {
                Content = L.Get(label), IsDefault = safeDefault, MinWidth = 72,
                Margin = new Thickness(5, 2, 0, 2)
            };
            if (style is not null) button.SetResourceReference(StyleProperty, style);
            System.Windows.Automation.AutomationProperties.SetAutomationId(button, choice.ToString());
            button.Click += (_, _) => { _choice = choice; Close(); };
            Actions.Children.Add(button);
            if (safeDefault) Loaded += (_, _) => button.Focus();
        }
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Cycle);
    }

    private void KeyPressed(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        e.Handled = true;
        Close();
    }

    private void CopyDetails(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(TechnicalText.Text);
            CopyStatus.Text = L.Get("Dialog.Copied");
        }
        catch (ExternalException)
        {
            CopyStatus.Text = L.Get("Dialog.CopyUnavailable");
        }
    }
}
