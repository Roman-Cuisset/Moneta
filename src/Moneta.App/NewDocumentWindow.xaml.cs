using System.Windows;
using System.Windows.Controls;

namespace Moneta.App;

public partial class NewDocumentWindow : Window
{
    private bool _syncing;
    private char[]? _password;

    public string FolderName => DocumentName.Text.Trim();
    public bool IsProtectedSelected => ModeProtected.IsChecked == true;

    public char[] TakePassword()
    {
        var copy = _password is null ? [] : (char[])_password.Clone();
        PasswordPolicy.ZeroChars(_password);
        _password = null;
        return copy;
    }

    internal void ClearSensitiveState()
    {
        PasswordBox.Clear();
        PasswordRevealBox.Clear();
        ConfirmBox.Clear();
        ConfirmRevealBox.Clear();
        PasswordPolicy.ZeroChars(_password);
        _password = null;
    }

    public NewDocumentWindow()
    {
        InitializeComponent();
        Loaded += (_, _) => DocumentName.Focus();
        Closed += (_, _) =>
        {
            PasswordBox.Clear();
            PasswordRevealBox.Clear();
            ConfirmBox.Clear();
            ConfirmRevealBox.Clear();
            if (DialogResult != true)
            {
                PasswordPolicy.ZeroChars(_password);
                _password = null;
            }
        };
    }

    private void Mode_Changed(object sender, RoutedEventArgs e)
    {
        if (ProtectedOptions is null) return;
        var isProtected = ModeProtected.IsChecked == true;
        ProtectedOptions.Visibility = isProtected ? Visibility.Visible : Visibility.Collapsed;
        ErrorText.Text = string.Empty;
        if (isProtected) UpdateStrength();
    }

    private void Reveal_Changed(object sender, RoutedEventArgs e)
    {
        if (_syncing) return;
        _syncing = true;
        try
        {
            var show = RevealBtn.IsChecked == true;
            Toggle(PasswordBox, PasswordRevealBox, show);
            Toggle(ConfirmBox, ConfirmRevealBox, show);
        }
        finally { _syncing = false; }
    }

    private static void Toggle(PasswordBox hidden, TextBox visible, bool show)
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
        if (!_syncing && IsProtectedSelected) UpdateStrength();
    }

    private void PasswordReveal_Changed(object sender, TextChangedEventArgs e)
    {
        if (!_syncing && IsProtectedSelected) UpdateStrength();
    }

    private void UpdateStrength()
    {
        var chars = ReadChars(PasswordBox, PasswordRevealBox);
        try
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
        finally { PasswordPolicy.ZeroChars(chars); }
    }

    private static char[] ReadChars(PasswordBox hidden, TextBox visible) =>
        (visible.Visibility == Visibility.Visible ? visible.Text : hidden.Password).ToCharArray();

    private void Create_Click(object sender, RoutedEventArgs e)
    {
        ErrorText.Text = string.Empty;
        if (string.IsNullOrWhiteSpace(FolderName))
        {
            ErrorText.Text = L.Get("NewDocumentWindow.EnterAFileName");
            DocumentName.Focus();
            return;
        }
        if (!IsProtectedSelected)
        {
            DialogResult = true;
            return;
        }
        char[]? pwd = null;
        char[]? confirm = null;
        try
        {
            pwd = ReadChars(PasswordBox, PasswordRevealBox);
            if (!PasswordPolicy.IsAcceptable(pwd))
            {
                ErrorText.Text = L.Get("Security.Password");
                PasswordBox.Focus();
                return;
            }
            confirm = ReadChars(ConfirmBox, ConfirmRevealBox);
            if (!pwd.AsSpan().SequenceEqual(confirm))
            {
                ErrorText.Text = L.Get("Security.PasswordMismatch");
                ConfirmBox.Focus();
                return;
            }
            _password = pwd;
            pwd = null;
            DialogResult = true;
        }
        finally
        {
            PasswordPolicy.ZeroChars(pwd);
            PasswordPolicy.ZeroChars(confirm);
        }
    }
}
