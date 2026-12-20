using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Moneta.Core;
using Moneta.Core.Presentation;

namespace Moneta.App;

public partial class CheckNumberingWindow : Window
{
    private readonly MainViewModel _model;
    private readonly Guid _documentId;
    private bool _loading;

    public CheckNumberingWindow(MainViewModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        _model = model;
        _documentId = model.DocumentId;
        InitializeComponent();
        MethodBox.ItemsSource = model.PaymentMethods.Select(item => item.Name)
            .OrderBy(name => name, StringComparer.CurrentCultureIgnoreCase).ToArray();
        AccountBox.ItemsSource = model.Accounts.ToArray();
        AccountBox.SelectedIndex = model.SelectedAccount is { } selected
            ? Math.Max(0, model.Accounts.ToList().FindIndex(item => item.Account.Id == selected.Account.Id)) : 0;
        LoadAccount();
    }

    private void Account_Changed(object sender, SelectionChangedEventArgs e) => LoadAccount();

    private void LoadAccount()
    {
        if (AccountBox.SelectedItem is not AccountSummary account)
        {
            IsEnabled = false;
            return;
        }
        _loading = true;
        try
        {
            IsEnabled = true;
            var preference = CheckNumberingSettings.Get(_documentId, account.Account.Id);
            EnabledBox.IsChecked = preference?.Enabled == true;
            StartBox.Text = (preference?.StartNumber ?? 1).ToString(CultureInfo.InvariantCulture);
            MethodBox.SelectedIndex = -1;
            MethodBox.Text = preference?.PaymentMethod ?? _model.PaymentMethods
                .FirstOrDefault(item => item.Name is "Chèque" or "Check")?.Name ?? string.Empty;
            ShowStatus(string.Empty, error: false);
        }
        finally { _loading = false; }
    }

    private void Apply_Click(object sender, RoutedEventArgs e)
    {
        if (_loading || AccountBox.SelectedItem is not AccountSummary account) return;
        try
        {
            if (!int.TryParse(StartBox.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var start) ||
                start is < 1 or > CheckNumbering.MaximumNumber)
                throw new ArgumentException(L.Get("CheckNumbering.InvalidStart"));
            var enabled = EnabledBox.IsChecked == true;
            var method = MethodBox.Text.Trim();
            if (enabled && method.Length == 0) throw new ArgumentException(L.Get("CheckNumbering.MethodRequired"));
            CheckNumberingSettings.Set(_documentId, account.Account.Id,
                new CheckNumberingPreference(enabled, start, method), this);
            ShowStatus(L.Get("CheckNumbering.Saved"), error: false);
        }
        catch (ArgumentException error) { ShowStatus(error.Message, error: true); }
    }

    private void ShowStatus(string message, bool error)
    {
        StatusText.Text = message;
        StatusText.Visibility = string.IsNullOrEmpty(message) ? Visibility.Collapsed : Visibility.Visible;
        if (error) StatusText.SetResourceReference(ForegroundProperty, "NegativeBrush");
        else StatusText.SetResourceReference(ForegroundProperty, "AccentBrush");
    }
}
