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
    private bool _saveCommittedBeforeLock;
    private string? _saveCommittedNewCopyName;
    private string? _lockedFolderLabel;
    private string? _draftSealFailureMessage;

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

    private void NotifySaveCommittedBeforeLock(string? newCopyName)
    {
        _saveCommittedBeforeLock = true;
        _saveCommittedNewCopyName = newCopyName;
        if (Dispatcher.CheckAccess()) UpdateLockedOverlayStatus();
        else _ = Dispatcher.BeginInvoke(UpdateLockedOverlayStatus);
    }

    private void UpdateLockedOverlayStatus()
    {
        if (LockedOverlay.Visibility != Visibility.Visible) return;
        if (_saveCommittedBeforeLock)
        {
            var msg = _saveCommittedNewCopyName is { } copyName
                ? L.Format("Security.SavedCopyBeforeLockNotice", copyName)
                : L.Get("Security.SavedBeforeLockNotice");
            if (!LockedReasonText.Text.Contains(msg, StringComparison.Ordinal))
                LockedReasonText.Text += Environment.NewLine + msg;
        }
        if (_draftSealFailed)
        {
            var failMsg = _draftSealFailureMessage ?? L.Get("Security.DraftSealFailedDetail");
            if (!LockedReasonText.Text.Contains(failMsg, StringComparison.Ordinal))
                LockedReasonText.Text += Environment.NewLine + failMsg;
        }
    }

    private ModalDraftState[]? CaptureOpenModalDrafts()
    {
        List<ModalDraftState>? captured = null;
        foreach (var child in OwnedWindows.Cast<Window>())
        {
            if (child is IRecoverableModal recoverable && recoverable.CaptureDraftState() is { } state)
            {
                captured ??= [];
                captured.Add(state);
            }
        }
        return captured?.ToArray();
    }

    private void RestoreModalDrafts(ModalDraftState[]? modals)
    {
        if (modals is not { Length: > 0 } || _workspace.IsLocked || _workspace.Model is not { IsDemo: false } model)
            return;
        var restoredAny = false;
        foreach (var state in modals)
        {
            Window? window = null;
            try
            {
                switch (state.Kind)
                {
                    case ModalDraftState.TransactionKind:
                        if (state.Fields.TryGetValue("accountId", out var accText) && Guid.TryParse(accText, out var accId))
                        {
                            var accRow = model.Accounts.FirstOrDefault(a => a.Account.Id == accId && !a.Account.IsArchived);
                            if (accRow is null) break;
                            model.SelectedAccount = accRow;
                        }
                        Transaction? editingTx = null;
                        if (state.TargetId is { } txId)
                        {
                            editingTx = model.Rows.FirstOrDefault(r => r.Transaction.Id == txId)?.Transaction;
                            if (editingTx is null)
                            {
                                var found = _workspace.WithFile((f, _) => f.ReadTransactions([txId]));
                                editingTx = found.FirstOrDefault(t => !t.IsDeleted && t.Valuation is null);
                            }
                            if (editingTx is null) break;
                        }
                        window = new TransactionWindow(model, editingTx, _workspace, _attachmentTemps) { Owner = this };
                        break;
                    case ModalDraftState.TransferKind:
                        TransferDetails? editingTransfer = null;
                        if (state.TargetId is { } trId)
                        {
                            editingTransfer = _workspace.WithFile((f, _) => f.ReadTransfer(trId));
                            if (editingTransfer is null || editingTransfer.Value.IsDeleted) break;
                        }
                        window = new TransferWindow(model, editingTransfer) { Owner = this };
                        break;
                    case ModalDraftState.ReconciliationKind:
                        if (state.TargetId is { } recAccId)
                        {
                            var recAcc = model.Accounts.FirstOrDefault(a => a.Account.Id == recAccId && !a.Account.IsArchived);
                            if (recAcc is null) break;
                            model.SelectedAccount = recAcc;
                        }
                        if (!model.CanReconcile) break;
                        window = new ReconciliationWindow(model) { Owner = this };
                        break;
                    case ModalDraftState.BudgetKind:
                        var doc = model.CaptureDocument();
                        var month = DateOnly.FromDateTime(DateTime.Today);
                        BudgetPlan? origBudget = state.TargetId is { } bId ? doc.Budgets.FirstOrDefault(b => b.Id == bId) : null;
                        window = new BudgetEditorWindow(doc, month, origBudget, currencies: model.CurrencyChoicesForNewUse()) { Owner = this };
                        break;
                    case ModalDraftState.ScheduleKind:
                        window = new ScheduleEditorWindow(model) { Owner = this };
                        break;
                    case ModalDraftState.RulesKind:
                        window = new RulesWindow(_workspace, model) { Owner = this };
                        break;
                    case ModalDraftState.LoanKind:
                        window = new LoanWindow(model) { Owner = this };
                        break;
                    case ModalDraftState.InvestmentsKind:
                        window = CreateInvestmentsWindow();
                        break;
                }
                if (window is IRecoverableModal target)
                {
                    target.RestoreDraftState(state);
                    restoredAny = true;
                    var capturedWindow = window;
                    // Show non-blocking on the dispatcher without auto-submitting any financial mutation.
                    _ = Dispatcher.BeginInvoke(() =>
                    {
                        if (!_workspace.IsLocked && IsLoaded)
                            capturedWindow.ShowDialog();
                    }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                }
            }
            catch
            {
                try { window?.Close(); } catch { }
            }
        }
        if (restoredAny)
            DevelopmentNotice.Text = L.Get("Security.ModalRestoredNotice");
    }

    internal void CaptureAndStageDraftOnDispatcher()
    {
        if (!_workspace.IsProtected || _workspace.IsLocked) return;
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            if (Dispatcher.CheckAccess()) CaptureAndStageDraftCore();
            else Dispatcher.Invoke(CaptureAndStageDraftCore, System.Windows.Threading.DispatcherPriority.Send, cts.Token);
        }
        catch (Exception ex)
        {
            _draftSealFailed = true;
            _draftSealFailureMessage = ex is DocumentException dex ? dex.Message : L.Get("Security.DraftSealFailedDetail");
        }
    }

    private (byte[]? Payload, long Epoch) CaptureDraftPayloadOnUi()
    {
        if (_workspace.IsLocked || _workspace.Model is null) return (null, _workspace.CommitEpoch);
        _lockedFolderLabel = Path.GetFileName(_workspace.FilePath ?? _workspace.Model.DocumentName);
        return _workspace.CaptureSerializedDraftWithEpoch(
            QuickTransaction.CaptureDraftState(),
            _workspace.Model.SelectedRow?.Transaction.Id,
            _workspace.Model.PageOffset,
            CaptureOpenModalDrafts());
    }

    private void CaptureAndStageDraftCore()
    {
        var (payload, epoch) = CaptureDraftPayloadOnUi();
        if (payload is null) return;
        try
        {
            _workspace.StageDraftBytesIfCurrent(payload, epoch);
        }
        finally
        {
            System.Security.Cryptography.CryptographicOperations.ZeroMemory(payload);
        }
    }

    internal async Task LockNowAsync(LockReason reason = LockReason.Manual)
    {
        if (!_workspace.IsProtected || Interlocked.CompareExchange(ref _lockingInProgress, 1, 0) != 0) return;
        byte[]? capturedPayload = null;
        long capturedEpoch = 0;
        try
        {
            if (!_workspace.IsLocked)
            {
                _draftSealFailed = false;
                _draftSealFailureMessage = null;
                _saveCommittedBeforeLock = false;
                _saveCommittedNewCopyName = null;
                try
                {
                    if (Dispatcher.CheckAccess()) (capturedPayload, capturedEpoch) = CaptureDraftPayloadOnUi();
                    else (capturedPayload, capturedEpoch) = await Dispatcher.InvokeAsync(CaptureDraftPayloadOnUi);
                }
                catch (Exception ex)
                {
                    _draftSealFailed = true;
                    _draftSealFailureMessage = ex is DocumentException dex ? dex.Message : L.Get("Security.DraftSealFailedDetail");
                }
            }

            // Immediately neutralize UI on the dispatcher BEFORE waiting for any in-flight save/drain.
            if (Dispatcher.CheckAccess()) ApplyLockedVisualState(reason);
            else await Dispatcher.InvokeAsync(() => ApplyLockedVisualState(reason));

            await Task.Run(() =>
            {
                if (capturedPayload is not null)
                {
                    try
                    {
                        _workspace.StageDraftBytesIfCurrent(capturedPayload, capturedEpoch);
                    }
                    catch (Exception ex)
                    {
                        _draftSealFailed = true;
                        _draftSealFailureMessage = ex is DocumentException dex ? dex.Message : L.Get("Security.DraftSealFailedDetail");
                    }
                    finally
                    {
                        System.Security.Cryptography.CryptographicOperations.ZeroMemory(capturedPayload);
                        capturedPayload = null;
                    }
                }
                _workspace.Lock(reason);
            });
            _workspace.ConfirmUiCleared();
            if (Dispatcher.CheckAccess()) UpdateLockedOverlayStatus();
            else await Dispatcher.InvokeAsync(UpdateLockedOverlayStatus);
        }
        catch
        {
            if (capturedPayload is not null)
                System.Security.Cryptography.CryptographicOperations.ZeroMemory(capturedPayload);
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

            // Close all secondary windows owned by MainWindow (force-close busy backup history).
            foreach (var child in OwnedWindows.Cast<Window>().ToArray())
            {
                try
                {
                    if (child is BackupHistoryWindow bh) bh.ForceCloseForLock();
                    else child.Close();
                }
                catch { }
            }
            _searchWindow = null;

            // Truly wipe UI state, not just an overlay!
            DataContext = null;
            TransactionsGrid.ItemsSource = null;
            RefreshExtraColumns();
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
            if (_saveCommittedBeforeLock)
            {
                LockedReasonText.Text += Environment.NewLine + (_saveCommittedNewCopyName is { } copyName
                    ? L.Format("Security.SavedCopyBeforeLockNotice", copyName)
                    : L.Get("Security.SavedBeforeLockNotice"));
            }
            if (_draftSealFailed)
                LockedReasonText.Text += Environment.NewLine + (_draftSealFailureMessage ?? L.Get("Security.DraftSealFailedDetail"));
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
            if (_saveCommittedBeforeLock)
            {
                var savedMsg = _saveCommittedNewCopyName is { } copyName
                    ? L.Format("Security.SavedCopyBeforeLockNotice", copyName)
                    : L.Get("Security.SavedBeforeLockNotice") + " " + L.Get("Security.BackupSkippedLocked");
                _saveCommittedBeforeLock = false;
                _saveCommittedNewCopyName = null;
                DevelopmentNotice.Text = savedMsg;
            }
            if (_draftSealFailed)
            {
                var detail = _draftSealFailureMessage ?? L.Get("Security.DraftSealFailedDetail");
                _draftSealFailed = false;
                _draftSealFailureMessage = null;
                MonetaDialog.Show(this, detail, L.Get("Security.DraftSealFailedTitle"), DialogButtons.Ok, DialogKind.Warning);
            }
            else if (_workspace.HasDraft)
                DevelopmentNotice.Text = L.Get("Security.DraftRestoredNotice");
            if (restoredDraft?.Modals is { Length: > 0 } modals)
                RestoreModalDrafts(modals);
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
                    var migration = false;
                    var opened = await RunIo(() =>
                    {
                        try { _workspace.OpenProtected(path, password); }
                        catch (DocumentException error) when (error.Error == DocumentError.MigrationRequired) { migration = true; }
                    }, L.Get("Security.Unlocking"));
                    if (!opened) break;
                    if (!migration)
                    {
                        _lockedFolderLabel = Path.GetFileName(path);
                        break;
                    }
                    if (MonetaDialog.Show(this, L.Get("MainWindow.MonetaCanOpenAMigratedAndVerifiedCopy"), L.Get("MainWindow.MonetaMigrationByCopy"),
                        DialogButtons.YesNo, DialogKind.Question) != DialogChoice.Yes) break;
                    var target = Destination(L.Get("MainWindow.MigratedCopy"), L.Get("MainWindow.FileMigratedMoneta"));
                    if (target.ShowDialog(this) == true && await RunIo(() => _workspace.OpenMigratedProtectedCopy(path, target.FileName, password),
                        L.Get("MainWindow.MigrationOnANewCopy")))
                        _lockedFolderLabel = Path.GetFileName(target.FileName);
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
