using System.IO;
using System.Windows;
using System.Windows.Input;
using Microsoft.Win32;
using Moneta.Core;
using Moneta.Infrastructure.Storage;

namespace Moneta.App;

public partial class MainWindow
{
    private WindowsSessionWatcher? _sessionWatcher;
    private readonly AttachmentTempManager _attachmentTemps = new();
    private int _lockingInProgress;
    private bool _draftSealFailed;
    private string? _lockedFolderLabel;

    private void InitializeSecurity()
    {
        _attachmentTemps.SweepStale();
        _sessionWatcher = new WindowsSessionWatcher(reason =>
        {
            if (_workspace.IsProtected && !_workspace.IsLocked)
                _ = LockNowAsync(reason);
        });
        _workspace.SessionLocked += (_, reason) =>
        {
            if (Dispatcher.CheckAccess())
            {
                ApplyLockedVisualState(reason);
                _workspace.ConfirmUiCleared();
            }
            else
            {
                Dispatcher.BeginInvoke(() =>
                {
                    ApplyLockedVisualState(reason);
                    _workspace.ConfirmUiCleared();
                });
            }
        };
        PreviewMouseDown += (_, _) => _workspace.NotifyActivity();
        PreviewKeyDown += (_, _) => _workspace.NotifyActivity();
        PreviewMouseWheel += (_, _) => _workspace.NotifyActivity();
        Closed += (_, _) =>
        {
            _sessionWatcher?.Dispose();
            _attachmentTemps.Dispose();
        };
    }

    private void SecurityCenter_CanExecute(object sender, CanExecuteRoutedEventArgs e)
    {
        e.CanExecute = !_busy;
        e.Handled = true;
    }

    private void SecurityCenter_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        if (_busy || _workspace.IsLocked) return;
        new SecurityCenterWindow(
            _workspace,
            DescribeBackup(),
            onProtect: () => _ = ProtectCurrentDocumentAsync(),
            onChangePassword: () => _ = ChangeCurrentPasswordAsync(),
            onRemoveProtection: () => _ = RemoveProtectionAsync(),
            onLockNow: () => _ = LockNowAsync(LockReason.Manual),
            onOpenBackups: ShowBackupHistory)
        { Owner = this }.ShowDialog();
        RefreshDocumentLabels();
    }

    private void LockDocument_CanExecute(object sender, CanExecuteRoutedEventArgs e)
    {
        e.CanExecute = !_busy && _workspace.IsProtected && !_workspace.IsLocked;
        e.Handled = true;
    }

    private async void LockDocument_Executed(object sender, ExecutedRoutedEventArgs e) =>
        await LockNowAsync(LockReason.Manual);

    private void ProtectDocument_CanExecute(object sender, CanExecuteRoutedEventArgs e)
    {
        e.CanExecute = !_busy && !_workspace.IsProtected && !_workspace.IsLocked && _workspace.FilePath is not null && _workspace.Model is { IsDemo: false };
        e.Handled = true;
    }

    private async void ProtectDocument_Executed(object sender, ExecutedRoutedEventArgs e) =>
        await ProtectCurrentDocumentAsync();

    private void Attachments_CanExecute(object sender, CanExecuteRoutedEventArgs e)
    {
        e.CanExecute = !_busy && !_workspace.IsLocked && _workspace.Model is { IsDemo: false } && SingleSelectedRow is not null;
        e.Handled = true;
    }

    private void Attachments_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        if (_busy || _workspace.IsLocked || SingleSelectedRow is not { } row) return;
        var summary = $"{row.Transaction.Label} · {row.DateText}";
        var readOnly = row.Transaction.Status == ReconciliationStatus.Reconciled;
        new AttachmentsWindow(_workspace, _attachmentTemps, row.Transaction.Id, summary, readOnly) { Owner = this }.ShowDialog();
        RefreshDocumentLabels();
    }

    private bool TryStageProtectedDraft()
    {
        if (!_workspace.IsProtected || _workspace.IsLocked || _workspace.Model is null) return true;
        try
        {
            var draft = _workspace.CaptureCurrentDraft(
                QuickTransaction.CaptureDraftState(),
                _workspace.Model.SelectedRow?.Transaction.Id,
                _workspace.Model.PageOffset);
            if (draft is not null) _workspace.StageDraft(draft);
            return true;
        }
        catch (Exception ex) when (ex is DocumentException or InvalidOperationException or IOException)
        {
            MonetaDialog.Show(this, ex.Message, L.Get("Security.DraftSealFailedTitle"), DialogButtons.Ok, DialogKind.Warning);
            return false;
        }
    }

    internal void CaptureAndStageDraftOnDispatcher()
    {
        if (!_workspace.IsProtected || _workspace.IsLocked) return;
        try
        {
            if (Dispatcher.CheckAccess()) CaptureAndStageDraftCore();
            else Dispatcher.Invoke(CaptureAndStageDraftCore, System.Windows.Threading.DispatcherPriority.Send,
                new CancellationTokenSource(TimeSpan.FromSeconds(2)).Token);
        }
        catch
        {
            _draftSealFailed = true;
        }
    }

    private void CaptureAndStageDraftCore()
    {
        if (_workspace.IsLocked || _workspace.Model is null) return;
        _lockedFolderLabel = Path.GetFileName(_workspace.FilePath ?? _workspace.Model.DocumentName);
        var draft = _workspace.CaptureCurrentDraft(
            QuickTransaction.CaptureDraftState(),
            _workspace.Model.SelectedRow?.Transaction.Id,
            _workspace.Model.PageOffset);
        if (draft is not null) _workspace.StageDraft(draft);
    }

    internal async Task LockNowAsync(LockReason reason = LockReason.Manual)
    {
        if (!_workspace.IsProtected || Interlocked.CompareExchange(ref _lockingInProgress, 1, 0) != 0) return;
        try
        {
            if (!_workspace.IsLocked)
            {
                _draftSealFailed = false;
                try
                {
                    if (Dispatcher.CheckAccess()) CaptureAndStageDraftCore();
                    else await Dispatcher.InvokeAsync(CaptureAndStageDraftCore);
                }
                catch
                {
                    _draftSealFailed = true;
                }
            }

            // Immediately neutralize UI on the dispatcher BEFORE waiting for session drain.
            if (Dispatcher.CheckAccess()) ApplyLockedVisualState(reason);
            else await Dispatcher.InvokeAsync(() => ApplyLockedVisualState(reason));

            await Task.Run(() => _workspace.Lock(reason));
            _workspace.ConfirmUiCleared();
        }
        catch
        {
            // Keep locked state if clearing fails; never reopen access automatically.
        }
        finally
        {
            Interlocked.Exchange(ref _lockingInProgress, 0);
            if (Dispatcher.CheckAccess()) CommandManager.InvalidateRequerySuggested();
            else _ = Dispatcher.BeginInvoke(CommandManager.InvalidateRequerySuggested);
        }
    }

    private void ApplyLockedVisualState(LockReason reason)
    {
        try
        {
            // Cancel background jobs and discard temporary extracted attachments.
            CancelBackup();
            _rateSelection?.Cancel();
            _attachmentTemps.CleanupOwned();

            // Close all secondary windows owned by MainWindow.
            foreach (var child in OwnedWindows.Cast<Window>().ToArray())
            {
                try { child.Close(); } catch { }
            }
            _searchWindow = null;

            // Truly wipe UI state, not just an overlay!
            DataContext = null;
            TransactionsGrid.ItemsSource = null;
            QuickTransaction.ClearSensitiveState();
            QuickSearch.Clear();
            DetailsText?.Clear();
            DocumentCaption.Text = string.Empty;
            DocumentCaption.ToolTip = null;
            StatusText.Text = L.Get("Security.LockedTitle");
            StatusText.ToolTip = null;
            DevelopmentNotice.Text = string.Empty;
            BackupStatus.Text = string.Empty;
            BackupStatus.ToolTip = null;
            BackupStatus.Visibility = Visibility.Collapsed;
            SearchContext.Visibility = Visibility.Collapsed;
            StartPanel.Visibility = Visibility.Collapsed;
            AccountRegisterLayout.Visibility = Visibility.Collapsed;
            ToolbarDocumentSelector.Visibility = Visibility.Collapsed;

            LockedOverlay.Visibility = Visibility.Visible;
            LockedFolderText.Text = _lockedFolderLabel ?? Path.GetFileName(_workspace.FilePath ?? string.Empty);
            LockedReasonText.Text = reason switch
            {
                LockReason.Inactivity => L.Get("Security.LockedInactivity"),
                LockReason.SessionLocked => L.Get("Security.LockedSession"),
                LockReason.Suspending or LockReason.Resuming => L.Get("Security.LockedSuspended"),
                _ => L.Get("Security.LockedManual")
            };
            if (_draftSealFailed)
                LockedReasonText.Text += Environment.NewLine + L.Get("Security.DraftSealFailedTitle");
            Title = "Moneta — " + L.Get("Security.LockedTitle");
            UnlockButton.Focus();
        }
        catch
        {
            LockedOverlay.Visibility = Visibility.Visible;
            AccountRegisterLayout.Visibility = Visibility.Collapsed;
            throw;
        }
    }

    private async void UnlockButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new PasswordDialog(PasswordDialogMode.Unlock) { Owner = this };
        if (dialog.ShowDialog() != true) return;
        var password = dialog.TakePassword();
        try
        {
            DraftSnapshot? restoredDraft = null;
            var ok = await RunIo(() =>
            {
                _workspace.Unlock(password, draft => restoredDraft = draft);
            }, L.Get("Security.Unlocking"));
            if (!ok)
            {
                LockedOverlay.Visibility = Visibility.Visible;
                AccountRegisterLayout.Visibility = Visibility.Collapsed;
                return;
            }
            LockedOverlay.Visibility = Visibility.Collapsed;
            UpdateDocumentState();
            if (restoredDraft?.QuickEntry is { } qe)
                QuickTransaction.RestoreDraftState(qe);
            if (_draftSealFailed)
            {
                _draftSealFailed = false;
                MonetaDialog.Show(this, L.Get("Security.DraftSealFailedTitle"), L.Get("Security.LockedTitle"), DialogButtons.Ok, DialogKind.Warning);
            }
            else if (_workspace.HasDraft)
                DevelopmentNotice.Text = L.Get("Security.DraftRestoredNotice");
        }
        finally { PasswordPolicy.ZeroChars(password); }
    }

    private async void LockedCloseButton_Click(object sender, RoutedEventArgs e)
    {
        if (_workspace.HasDraft)
        {
            MonetaDialog.Show(this, L.Get("Security.UnlockToResolveDraft"), L.Get("Security.LockedTitle"), DialogButtons.Ok, DialogKind.Warning);
            return;
        }
        await RunIo(_workspace.Close, L.Get("MainWindow.ClosingTheDocument"));
        LockedOverlay.Visibility = Visibility.Collapsed;
        UpdateDocumentState();
    }

    private async Task OpenIdentifiedAsync(string path)
    {
        if (string.Equals(path, _workspace.FilePath, StringComparison.OrdinalIgnoreCase) && !_workspace.IsLocked) return;
        MonetaFormat format;
        try { format = MonetaFile.Identify(path); }
        catch (Exception ex) when (ex is DocumentException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            MonetaDialog.Show(this, ex is DocumentException ? ex.Message : L.Get("MainWindow.TheTransactionDidNotSucceedMemoryChangesAre"),
                L.Get("MainWindow.MonetaTransactionInterrupted"), DialogButtons.Ok, DialogKind.Warning);
            return;
        }

        switch (format)
        {
            case MonetaFormat.Sqlite:
                await OpenPlainMonetaAsync(path);
                break;
            case MonetaFormat.Protected:
                if (!await ConfirmReplacement()) return;
                var dialog = new PasswordDialog(PasswordDialogMode.Unlock,
                    description: L.Format("Security.UnlockFileDescription", Path.GetFileName(path))) { Owner = this };
                if (dialog.ShowDialog() != true) return;
                var password = dialog.TakePassword();
                try
                {
                    await RunIo(() => _workspace.OpenProtected(path, password), L.Get("Security.Unlocking"));
                    _lockedFolderLabel = Path.GetFileName(path);
                }
                finally { PasswordPolicy.ZeroChars(password); }
                break;
            case MonetaFormat.ProtectedBackup:
                if (MonetaDialog.Show(this, L.Get("Security.BackupFileOpenedPrompt"), L.Get("Security.RestoreProtectedTitle"),
                        DialogButtons.YesNo, DialogKind.Question) == DialogChoice.Yes)
                    await RestoreProtectedAsync(path);
                break;
            case MonetaFormat.FutureProtected:
                MonetaDialog.Show(this, L.Get("MonetaFile.VersionOfTheFileUnknownOrMoreRecent"),
                    L.Get("MainWindow.MonetaTransactionInterrupted"), DialogButtons.Ok, DialogKind.Warning);
                break;
            default:
                MonetaDialog.Show(this, L.Get("Security.InvalidFileFormat"),
                    L.Get("MainWindow.MonetaTransactionInterrupted"), DialogButtons.Ok, DialogKind.Warning);
                break;
        }
    }

    private async Task ProtectCurrentDocumentAsync()
    {
        if (_workspace.IsProtected || _workspace.FilePath is not { } source) return;
        if (_workspace.HasUnsavedChanges)
        {
            var answer = MonetaDialog.Show(this, L.Get("Security.SaveBeforeProtect"),
                L.Get("Security.ProtectTitle"), DialogButtons.SaveDiscardCancel, DialogKind.Question);
            if (answer == DialogChoice.Cancel) return;
            if (answer == DialogChoice.Yes && !await SaveAsync()) return;
        }
        var pwdDialog = new PasswordDialog(PasswordDialogMode.Create,
            warning: L.Get("Security.ProtectCopyWarning")) { Owner = this };
        if (pwdDialog.ShowDialog() != true) return;
        var password = pwdDialog.TakePassword();
        try
        {
            var suggested = Path.GetFileNameWithoutExtension(source) + ".protege.moneta";
            var dest = Destination(L.Get("Security.ProtectDestinationTitle"), suggested);
            if (dest.ShowDialog(this) != true) return;
            if (string.Equals(Path.GetFullPath(dest.FileName), Path.GetFullPath(source), StringComparison.OrdinalIgnoreCase))
            {
                MonetaDialog.Show(this, L.Get("Security.ChooseDistinctDestination"), L.Get("Security.ProtectTitle"), DialogButtons.Ok, DialogKind.Warning);
                return;
            }
            var ok = await RunIo(() => _workspace.ProtectCurrentCopy(dest.FileName, password), L.Get("Security.ProtectingCopy"));
            if (ok)
                MonetaDialog.Show(this, L.Get("Security.ProtectCopyCompleted"), L.Get("Security.ProtectTitle"), DialogButtons.Ok, DialogKind.Success);
        }
        finally { PasswordPolicy.ZeroChars(password); }
    }

    private async Task ChangeCurrentPasswordAsync()
    {
        if (!_workspace.IsProtected || _workspace.FilePath is not { } path) return;
        if (_workspace.HasUnsavedChanges || _workspace.HasDraft)
        {
            var answer = MonetaDialog.Show(this, L.Get("Security.SaveBeforeChangePassword"),
                L.Get("Security.ChangePasswordTitle"), DialogButtons.YesNo, DialogKind.Question);
            if (answer != DialogChoice.Yes || !await SaveAsync()) return;
        }
        var dialog = new PasswordDialog(PasswordDialogMode.Change) { Owner = this };
        if (dialog.ShowDialog() != true) return;
        var current = dialog.TakeCurrentPassword();
        var next = dialog.TakePassword();
        try
        {
            var ok = await RunIo(() => _workspace.ChangePassword(path, current, next), L.Get("Security.ChangingPassword"));
            if (ok)
                MonetaDialog.Show(this, L.Get("Security.ChangePasswordCompleted"), L.Get("Security.ChangePasswordTitle"), DialogButtons.Ok, DialogKind.Success);
        }
        finally
        {
            PasswordPolicy.ZeroChars(current);
            PasswordPolicy.ZeroChars(next);
        }
    }

    private async Task RemoveProtectionAsync()
    {
        if (!_workspace.IsProtected || _workspace.FilePath is not { } source) return;
        if (_workspace.HasUnsavedChanges || _workspace.HasDraft)
        {
            var answer = MonetaDialog.Show(this, L.Get("Security.SaveBeforeChangePassword"),
                L.Get("Security.RemoveProtectionTitle"), DialogButtons.YesNo, DialogKind.Question);
            if (answer != DialogChoice.Yes || !await SaveAsync()) return;
        }
        var dialog = new PasswordDialog(PasswordDialogMode.ConfirmRemove) { Owner = this };
        if (dialog.ShowDialog() != true) return;
        var password = dialog.TakePassword();
        try
        {
            var suggested = Path.GetFileNameWithoutExtension(source) + ".clair.moneta";
            var dest = Destination(L.Get("Security.RemoveProtectionDestinationTitle"), suggested);
            if (dest.ShowDialog(this) != true) return;
            var ok = await RunIo(() => _workspace.RemoveProtectionCopy(source, dest.FileName, password), L.Get("Security.RemovingProtection"));
            if (ok)
                MonetaDialog.Show(this, L.Get("Security.RemoveProtectionCompleted"), L.Get("Security.RemoveProtectionTitle"), DialogButtons.Ok, DialogKind.Success);
        }
        finally { PasswordPolicy.ZeroChars(password); }
    }

    private async Task RestoreProtectedAsync(string sourcePath)
    {
        var pwdDialog = new PasswordDialog(PasswordDialogMode.Unlock,
            heading: L.Get("Security.RestoreProtectedTitle"),
            description: L.Get("Security.RestoreBackupPasswordDescription")) { Owner = this };
        if (pwdDialog.ShowDialog() != true) return;
        var password = pwdDialog.TakePassword();
        try
        {
            ProtectedVersion? version = null;
            if (!await RunIo(() => version = DocumentWorkspace.InspectProtectedBackup(sourcePath, password), L.Get("Security.CheckingBackup")))
                return;
            var target = Destination(L.Get("MainWindow.RestoreToANewDocument"), L.Get("Common.DocumentRestoredMoneta"));
            if (target.ShowDialog(this) != true) return;
            if (await RunIo(() => DocumentWorkspace.RestoreProtected(sourcePath, target.FileName, password, version), L.Get("MainWindow.RestorationReopeningAndComparison")))
                MonetaDialog.Show(this, L.Get("MainWindow.TheNewCopyHasBeenReopenedAndVerified"), L.Get("MainWindow.MonetaVerifiedRestoration"), kind: DialogKind.Success);
        }
        finally { PasswordPolicy.ZeroChars(password); }
    }
}
