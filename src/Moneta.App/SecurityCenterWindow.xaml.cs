using System.Windows;
using System.Windows.Controls;
using Moneta.Infrastructure.Storage;

namespace Moneta.App;

public partial class SecurityCenterWindow : Window
{
    private sealed record DelayChoice(int Minutes, string Label);

    private readonly DocumentWorkspace _workspace;
    private readonly Action _onProtect;
    private readonly Action _onChangePassword;
    private readonly Action _onRemoveProtection;
    private readonly Action _onLockNow;
    private readonly Action _onOpenBackups;
    private readonly string _backupSummary;
    private bool _loading;

    public SecurityCenterWindow(
        DocumentWorkspace workspace,
        string backupSummary,
        Action onProtect,
        Action onChangePassword,
        Action onRemoveProtection,
        Action onLockNow,
        Action onOpenBackups)
    {
        _workspace = workspace;
        _backupSummary = backupSummary;
        _onProtect = onProtect;
        _onChangePassword = onChangePassword;
        _onRemoveProtection = onRemoveProtection;
        _onLockNow = onLockNow;
        _onOpenBackups = onOpenBackups;
        InitializeComponent();
        LoadState();
    }

    private void LoadState()
    {
        _loading = true;
        try
        {
            var hasDoc = _workspace.Model is { IsDemo: false } && _workspace.FilePath is not null;
            var isProtected = _workspace.IsProtected;

            StatusTitle.Text = !hasDoc
                ? L.Get("Security.StatusNoDocument")
                : isProtected
                    ? L.Get("Security.StatusProtected")
                    : L.Get("Security.StatusUnprotected");
            StatusDetail.Text = !hasDoc
                ? L.Get("Security.StatusNoDocumentDetail")
                : isProtected
                    ? L.Get("Security.StatusProtectedDetail")
                    : L.Get("Security.StatusUnprotectedDetail");

            ProtectBtn.IsEnabled = hasDoc && !isProtected;
            ProtectBtn.Visibility = isProtected ? Visibility.Collapsed : Visibility.Visible;
            ChangePasswordBtn.IsEnabled = hasDoc && isProtected;
            ChangePasswordBtn.Visibility = isProtected ? Visibility.Visible : Visibility.Collapsed;
            RemoveProtectionBtn.IsEnabled = hasDoc && isProtected;
            RemoveProtectionBtn.Visibility = isProtected ? Visibility.Visible : Visibility.Collapsed;
            LockNowBtn.IsEnabled = hasDoc && isProtected && !_workspace.IsLocked;
            BackupsBtn.IsEnabled = hasDoc;
            BackupSummaryText.Text = _backupSummary;

            var delays = new[]
            {
                new DelayChoice(1, L.Format("Security.MinutesFormat", 1)),
                new DelayChoice(5, L.Format("Security.MinutesFormat", 5)),
                new DelayChoice(10, L.Format("Security.MinutesFormat", 10)),
                new DelayChoice(15, L.Format("Security.MinutesFormat", 15)),
                new DelayChoice(30, L.Format("Security.MinutesFormat", 30)),
                new DelayChoice(0, L.Get("Security.AutoLockDisabled"))
            };
            AutoLockCombo.ItemsSource = delays;
            AutoLockCombo.DisplayMemberPath = nameof(DelayChoice.Label);
            AutoLockCombo.SelectedItem = delays.FirstOrDefault(d => d.Minutes == App.Settings.Current.AutoLockMinutes) ?? delays[2];

            if (hasDoc && !_workspace.IsLocked)
            {
                var cap = _workspace.GetAttachmentCapacity();
                FileCapacityText.Text = $"{AttachmentCapacity.FormatBytes(cap.EstimatedFileBytes)} / {AttachmentCapacity.FormatBytes(cap.MaxFileBytes)}";
                FileCapacityBar.Value = cap.MaxFileBytes > 0 ? Math.Min(100d, 100d * cap.EstimatedFileBytes / cap.MaxFileBytes) : 0;
                AttachmentsCapacityText.Text = $"{AttachmentCapacity.FormatBytes(cap.TotalAttachmentBytes)} / {AttachmentCapacity.FormatBytes(cap.MaxAttachmentBytes)} ({cap.TotalCount} / {cap.MaxCount})";
                AttachmentsCapacityBar.Value = cap.MaxAttachmentBytes > 0 ? Math.Min(100d, 100d * cap.TotalAttachmentBytes / cap.MaxAttachmentBytes) : 0;
                CapacityNoteText.Text = cap.NearLimit
                    ? L.Get("Security.CapacityNearLimit")
                    : L.Get("Security.CapacityNote");
                FileCapacityBar.SetResourceReference(ForegroundProperty, cap.NearLimit ? "NegativeBrush" : "AccentBrush");
                AttachmentsCapacityBar.SetResourceReference(ForegroundProperty, cap.NearLimit ? "NegativeBrush" : "AccentBrush");
            }
            else
            {
                FileCapacityText.Text = "—";
                AttachmentsCapacityText.Text = "—";
                CapacityNoteText.Text = L.Get("Security.CapacityNote");
            }

            TechnicalText.Text = L.Get("Security.TechnicalDetails");
        }
        finally { _loading = false; }
    }

    private void AutoLock_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || AutoLockCombo.SelectedItem is not DelayChoice choice) return;
        if (App.SaveSettings(App.Settings.Current with { AutoLockMinutes = choice.Minutes }, this))
            _workspace.ApplyAutoLockTimeout();
    }

    private void Protect_Click(object sender, RoutedEventArgs e) { Close(); _onProtect(); }
    private void ChangePassword_Click(object sender, RoutedEventArgs e) { Close(); _onChangePassword(); }
    private void RemoveProtection_Click(object sender, RoutedEventArgs e) { Close(); _onRemoveProtection(); }
    private void LockNow_Click(object sender, RoutedEventArgs e) { Close(); _onLockNow(); }
    private void Backups_Click(object sender, RoutedEventArgs e) { Close(); _onOpenBackups(); }
}
