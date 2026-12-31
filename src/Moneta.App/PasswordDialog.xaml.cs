using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Moneta.App;

public enum PasswordDialogMode { Unlock, Create, Change, ConfirmRemove }

public partial class PasswordDialog : Window
{
    private readonly PasswordDialogMode _mode;
    private bool _syncing;
    private char[]? _current;
    private char[]? _password;

    public PasswordDialog(PasswordDialogMode mode, string? heading = null, string? description = null, string? warning = null, string? okLabel = null)
    {
        _mode = mode;
        InitializeComponent();
        Configure(heading, description, warning, okLabel);
        Loaded += (_, _) =>
        {
            if (_mode == PasswordDialogMode.Change) CurrentBox.Focus();
            else PasswordBox.Focus();
        };
        Closed += (_, _) => ClearInputs();
    }

    public char[] TakePassword()
    {
        var copy = _password is null ? [] : (char[])_password.Clone();
        PasswordPolicy.ZeroChars(_password);
        _password = null;
        return copy;
    }

    public char[] TakeCurrentPassword()
    {
        var copy = _current is null ? [] : (char[])_current.Clone();
        PasswordPolicy.ZeroChars(_current);
        _current = null;
        return copy;
    }

    private void Configure(string? heading, string? description, string? warning, string? okLabel)
    {
        switch (_mode)
        {
            case PasswordDialogMode.Unlock:
                Title = L.Get("Security.UnlockTitle");
                HeadingText.Text = heading ?? L.Get("Security.UnlockTitle");
                DescriptionText.Text = description ?? L.Get("Security.UnlockDescription");
                OkButton.Content = okLabel ?? L.Get("Security.UnlockButton");
                break;
            case PasswordDialogMode.Create:
                Title = L.Get("Security.ProtectTitle");
                HeadingText.Text = heading ?? L.Get("Security.ProtectTitle");
                DescriptionText.Text = description ?? L.Get("Security.ProtectDescription");
                ConfirmPanel.Visibility = Visibility.Visible;
                StrengthPanel.Visibility = Visibility.Visible;
                WarningBorder.Visibility = Visibility.Visible;
                WarningText.Text = warning ?? L.Get("Security.Recovery");
                OkButton.Content = okLabel ?? L.Get("Security.ConfirmProtect");
                UpdateStrength(ReadChars(PasswordBox, PasswordRevealBox));
                break;
            case PasswordDialogMode.Change:
                Title = L.Get("Security.ChangePasswordTitle");
                HeadingText.Text = heading ?? L.Get("Security.ChangePasswordTitle");
                DescriptionText.Text = description ?? L.Get("Security.ChangePasswordDescription");
                CurrentPanel.Visibility = Visibility.Visible;
                PasswordLabel.Content = L.Get("Security.NewPassword");
                ConfirmPanel.Visibility = Visibility.Visible;
                StrengthPanel.Visibility = Visibility.Visible;
                WarningBorder.Visibility = Visibility.Visible;
                WarningText.Text = warning ?? L.Get("Security.OldBackupsNotice");
                OkButton.Content = okLabel ?? L.Get("Security.ChangePasswordButton");
                UpdateStrength(ReadChars(PasswordBox, PasswordRevealBox));
                break;
            case PasswordDialogMode.ConfirmRemove:
                Title = L.Get("Security.RemoveProtectionTitle");
                HeadingText.Text = heading ?? L.Get("Security.RemoveProtectionTitle");
                DescriptionText.Text = description ?? L.Get("Security.RemoveProtectionDescription");
                WarningBorder.Visibility = Visibility.Visible;
                WarningText.Text = warning ?? L.Get("Security.RemoveProtectionWarning");
                OkButton.Content = okLabel ?? L.Get("Security.RemoveProtectionButton");
                break;
        }
        if (warning is not null)
        {
            WarningBorder.Visibility = Visibility.Visible;
            WarningText.Text = warning;
        }
    }

    private void Reveal_Changed(object sender, RoutedEventArgs e)
    {
        if (_syncing) return;
        _syncing = true;
        try
        {
            if (ReferenceEquals(sender, RevealCurrentBtn))
            {
                ToggleVisibility(CurrentBox, CurrentRevealBox, RevealCurrentBtn.IsChecked == true);
            }
            else
            {
                var show = RevealBtn.IsChecked == true;
                ToggleVisibility(PasswordBox, PasswordRevealBox, show);
                ToggleVisibility(ConfirmBox, ConfirmRevealBox, show);
            }
        }
        finally { _syncing = false; }
    }

    private static void ToggleVisibility(PasswordBox hidden, TextBox visible, bool show)
    {
        var hadFocus = hidden.IsKeyboardFocused || visible.IsKeyboardFocused;
        if (show)
        {
            visible.Text = hidden.Password;
            hidden.Visibility = Visibility.Collapsed;
            visible.Visibility = Visibility.Visible;
            if (hadFocus) { visible.Focus(); visible.CaretIndex = visible.Text.Length; }
        }
        else
        {
            hidden.Password = visible.Text;
            visible.Text = string.Empty;
            visible.Visibility = Visibility.Collapsed;
            hidden.Visibility = Visibility.Visible;
            if (hadFocus) hidden.Focus();
        }
    }

    private void Password_Changed(object sender, RoutedEventArgs e)
    {
        if (_syncing || StrengthPanel.Visibility != Visibility.Visible) return;
        var chars = ReadChars(PasswordBox, PasswordRevealBox);
        try { UpdateStrength(chars); }
        finally { PasswordPolicy.ZeroChars(chars); }
    }

    private void PasswordReveal_Changed(object sender, TextChangedEventArgs e)
    {
        if (_syncing || StrengthPanel.Visibility != Visibility.Visible) return;
        var chars = ReadChars(PasswordBox, PasswordRevealBox);
        try { UpdateStrength(chars); }
        finally { PasswordPolicy.ZeroChars(chars); }
    }

    private void ConfirmReveal_Changed(object sender, TextChangedEventArgs e) { }

    private void UpdateStrength(char[] chars)
    {
        var runes = PasswordPolicy.CountRunes(chars);
        var level = PasswordPolicy.Evaluate(chars);
        LengthLabel.Text = L.Format("Security.CharCount", runes, PasswordPolicy.MinRunes);
        StrengthBar.Value = (int)level;
        StrengthLabel.Text = level switch
        {
            PasswordStrengthLevel.TooShort => L.Get("Security.StrengthTooShort"),
            PasswordStrengthLevel.Weak => L.Get("Security.StrengthWeak"),
            PasswordStrengthLevel.Fair => L.Get("Security.StrengthFair"),
            PasswordStrengthLevel.Good => L.Get("Security.StrengthGood"),
            _ => L.Get("Security.StrengthStrong")
        };
        StrengthBar.SetResourceReference(ForegroundProperty, level switch
        {
            PasswordStrengthLevel.TooShort or PasswordStrengthLevel.Weak => "NegativeBrush",
            PasswordStrengthLevel.Strong => "PositiveBrush",
            _ => "AccentBrush"
        });
    }

    private static char[] ReadChars(PasswordBox hidden, TextBox visible) =>
        (visible.Visibility == Visibility.Visible ? visible.Text : hidden.Password).ToCharArray();

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        ErrorText.Text = string.Empty;
        char[]? current = null;
        char[]? password = null;
        char[]? confirm = null;
        try
        {
            if (_mode == PasswordDialogMode.Change)
            {
                current = ReadChars(CurrentBox, CurrentRevealBox);
                if (!PasswordPolicy.IsAcceptable(current))
                {
                    ErrorText.Text = L.Get("Security.Authentication");
                    return;
                }
            }

            password = ReadChars(PasswordBox, PasswordRevealBox);
            if (_mode is PasswordDialogMode.Unlock or PasswordDialogMode.ConfirmRemove)
            {
                if (password.Length == 0)
                {
                    ErrorText.Text = L.Get("Security.Authentication");
                    return;
                }
            }
            else
            {
                if (!PasswordPolicy.IsAcceptable(password))
                {
                    ErrorText.Text = L.Get("Security.Password");
                    return;
                }
                confirm = ReadChars(ConfirmBox, ConfirmRevealBox);
                if (!password.AsSpan().SequenceEqual(confirm))
                {
                    ErrorText.Text = L.Get("Security.PasswordMismatch");
                    return;
                }
                if (_mode == PasswordDialogMode.Change && current is not null && current.AsSpan().SequenceEqual(password))
                {
                    ErrorText.Text = L.Get("Security.PasswordUnchanged");
                    return;
                }
            }

            _current = current;
            current = null;
            _password = password;
            password = null;
            DialogResult = true;
        }
        finally
        {
            PasswordPolicy.ZeroChars(current);
            PasswordPolicy.ZeroChars(password);
            PasswordPolicy.ZeroChars(confirm);
        }
    }

    private void ClearInputs()
    {
        CurrentBox.Clear();
        CurrentRevealBox.Clear();
        PasswordBox.Clear();
        PasswordRevealBox.Clear();
        ConfirmBox.Clear();
        ConfirmRevealBox.Clear();
        if (DialogResult != true)
        {
            PasswordPolicy.ZeroChars(_current);
            _current = null;
            PasswordPolicy.ZeroChars(_password);
            _password = null;
        }
    }
}
