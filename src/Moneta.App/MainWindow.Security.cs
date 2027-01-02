using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Input;
using Microsoft.Win32;
using Moneta.Core;
using Moneta.Core.Presentation;
using Moneta.Infrastructure.Storage;

namespace Moneta.App;

public partial class MainWindow
{
    private WindowsSessionWatcher? _sessionWatcher;
    private readonly AttachmentTempManager _attachmentTemps;
    private int _lockingInProgress;
    private bool _draftSealFailed;
    private bool _saveCommittedBeforeLock;
    private string? _saveCommittedNewCopyName;
    private string? _lockedFolderLabel;
    private string? _draftSealFailureMessage;
    private Guid _lastScrubbedProtectedDocId;
    internal Func<NotesStore>? NotesStoreFactoryForTests { get; set; }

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

    private void ScrubProtectedSettingsIfNeeded(MainViewModel model)
    {
        if (!_persistWindowPreferences || !_workspace.IsProtected || _workspace.IsLocked || model.IsDemo)
            return;
        if (_lastScrubbedProtectedDocId == model.DocumentId)
            return;
        _lastScrubbedProtectedDocId = model.DocumentId;
        var catalogIds = new HashSet<Guid>();
        foreach (var account in model.Accounts) catalogIds.Add(account.Account.Id);
        foreach (var category in model.Categories) catalogIds.Add(category.Id);
        foreach (var payee in model.Payees) catalogIds.Add(payee.Id);
        foreach (var method in model.PaymentMethods) catalogIds.Add(method.Id);
        foreach (var extra in model.ExtraFieldDefinitions) catalogIds.Add(extra.Id);

        var cleaned = SettingsStore.ScrubProtectedDocumentMetadata(
            App.Settings.Current, model.DocumentId, catalogIds, out var report);
        if (report.TotalRemoved > 0)
            App.SaveSettings(cleaned, this);
    }

    private ModalDraftState[]? CaptureOpenModalDrafts()
    {
        List<ModalDraftState>? captured = null;
        var visited = new HashSet<Window>();
        CollectRecoverableModalDrafts(this, visited, ref captured);
        return captured?.ToArray();
    }

    private static void CollectRecoverableModalDrafts(Window root, HashSet<Window> visited, ref List<ModalDraftState>? captured)
    {
        foreach (var child in root.OwnedWindows.Cast<Window>().ToArray())
        {
            if (!visited.Add(child)) continue;
            if (child is IRecoverableModal recoverable)
            {
                try
                {
                    if (recoverable.CaptureDraftState() is { } state)
                    {
                        captured ??= [];
                        captured.Add(state);
                    }
                }
                catch
                {
                    // Never allow a modal capture error to prevent capturing remaining drafts or locking.
                }
            }
            CollectRecoverableModalDrafts(child, visited, ref captured);
        }
    }

    private Transaction? ResolveLiveTransactionForRestore(MainViewModel model, Guid txId)
    {
        var pending = model.PendingChanges.FirstOrDefault(p => p.Value.Id == txId);
        if (pending is not null)
            return !pending.Value.IsDeleted && pending.Value.Valuation is null ? pending.Value : null;

        var row = model.Rows.FirstOrDefault(r => r.Transaction.Id == txId)?.Transaction;
        if (row is not null)
            return !row.IsDeleted && row.Valuation is null ? row : null;

        try
        {
            var found = _workspace.WithFile((f, _) => f.ReadTransactions([txId]));
            return found.FirstOrDefault(t => !t.IsDeleted && t.Valuation is null);
        }
        catch (DocumentException)
        {
            return null;
        }
    }

    internal Window? CreateRestoredModal(ModalDraftState state, out Action<Window>? onConfirmed)
    {
        onConfirmed = null;
        if (_workspace.IsLocked || _workspace.Model is not { IsDemo: false } model)
            return null;

        Window? window = null;
        switch (state.Kind)
        {
            case ModalDraftState.TransactionKind:
                if (state.Fields.TryGetValue("accountId", out var accText) && Guid.TryParse(accText, out var accId))
                {
                    var accRow = model.Accounts.FirstOrDefault(a => a.Account.Id == accId && !a.Account.IsArchived);
                    if (accRow is null) return null;
                    model.SelectedAccount = accRow;
                }
                Transaction? editingTx = null;
                if (state.TargetId is { } txId)
                {
                    editingTx = ResolveLiveTransactionForRestore(model, txId);
                    if (editingTx is null || editingTx.Status == ReconciliationStatus.Reconciled)
                        return null;
                }
                window = new TransactionWindow(model, editingTx, _workspace, _attachmentTemps) { Owner = this };
                break;

            case ModalDraftState.TransferKind:
                if (state.Fields.TryGetValue("conversionId", out var convIdText) && Guid.TryParse(convIdText, out var convId))
                {
                    if (state.Fields.TryGetValue("conversionAccountId", out var convAccText) && Guid.TryParse(convAccText, out var convAccId))
                    {
                        var convAcc = model.Accounts.FirstOrDefault(a => a.Account.Id == convAccId && !a.Account.IsArchived);
                        if (convAcc is null) return null;
                        model.SelectedAccount = convAcc;
                    }
                    var convTx = ResolveLiveTransactionForRestore(model, convId);
                    if (convTx is null || convTx.Status == ReconciliationStatus.Reconciled)
                        return null;
                    if (state.Fields.TryGetValue("conversionRevision", out var revText) &&
                        long.TryParse(revText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var expectedRev) &&
                        convTx.Revision != expectedRev)
                        return null;
                    if (model.Rows.FirstOrDefault(r => r.Transaction.Id == convId)?.TransferId is not null)
                        return null;
                    var convWindow = new TransferWindow(model) { Owner = this };
                    convWindow.ConvertFrom(convTx);
                    window = convWindow;
                }
                else
                {
                    TransferDetails? editingTransfer = null;
                    if (state.TargetId is { } trId)
                    {
                        try { editingTransfer = model.GetTransfer(trId); }
                        catch (Exception ex) when (IsLedgerError(ex)) { return null; }
                        if (editingTransfer is null || editingTransfer.Value.IsDeleted || editingTransfer.HasReconciledLeg)
                            return null;
                    }
                    window = new TransferWindow(model, editingTransfer) { Owner = this };
                }
                break;

            case ModalDraftState.ReconciliationKind:
                if (state.TargetId is { } recAccId)
                {
                    var recAcc = model.Accounts.FirstOrDefault(a => a.Account.Id == recAccId && !a.Account.IsArchived);
                    if (recAcc is null) return null;
                    model.SelectedAccount = recAcc;
                }
                if (!model.CanReconcile) return null;
                window = new ReconciliationWindow(model) { Owner = this };
                break;

            case ModalDraftState.BudgetKind:
                var doc = model.CaptureDocument();
                BudgetPlan? origBudget = state.TargetId is { } bId ? doc.Budgets.FirstOrDefault(b => b.Id == bId) : null;
                var month = origBudget?.Month ?? DateOnly.FromDateTime(DateTime.Today);
                if (state.Fields.TryGetValue("month", out var monthText) &&
                    DateOnly.TryParseExact(monthText?.Trim(), "MM/yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedMonth))
                    month = new DateOnly(parsedMonth.Year, parsedMonth.Month, 1);
                window = new BudgetEditorWindow(doc, month, origBudget, currencies: model.CurrencyChoicesForNewUse()) { Owner = this };
                onConfirmed = w =>
                {
                    if (w is BudgetEditorWindow budgetWin && budgetWin.Result is { } plan &&
                        !_workspace.IsLocked && ReferenceEquals(_workspace.Model, model))
                    {
                        model.PutBudget(plan);
                    }
                };
                break;

            case ModalDraftState.ScheduleKind:
                var mode = state.Fields.GetValueOrDefault("mode") ?? "new";
                var posting = state.Fields.GetValueOrDefault("posting") == "1";
                if (posting)
                {
                    if (state.TargetId is not { } occPlanId ||
                        !state.Fields.TryGetValue("occurrenceNumber", out var occNumText) ||
                        !int.TryParse(occNumText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var occNum))
                        return null;
                    var today = DateOnly.FromDateTime(DateTime.Today);
                    var occurrence = model.ScheduleCalendar()
                        .Between(DateOnly.MinValue, today.AddYears(20))
                        .FirstOrDefault(o => o.PlanId == occPlanId && o.Number == occNum && o.Actionable);
                    if (occurrence is null) return null;
                    window = new ScheduleEditorWindow(model, occurrence: occurrence) { Owner = this };
                    onConfirmed = w =>
                    {
                        if (w is ScheduleEditorWindow schedWin && !_workspace.IsLocked && ReferenceEquals(_workspace.Model, model))
                            model.PostScheduleOccurrence(occurrence, schedWin.Terms, schedWin.Date, schedWin.RateProvenance);
                    };
                }
                else if (mode == "edit")
                {
                    var plan = state.TargetId is { } planId
                        ? model.Schedules.FirstOrDefault(p => p.Id == planId && !p.Retired)
                        : null;
                    if (plan is null) return null;
                    window = new ScheduleEditorWindow(model, plan: plan) { Owner = this };
                    onConfirmed = w =>
                    {
                        if (w is ScheduleEditorWindow schedWin && !_workspace.IsLocked && ReferenceEquals(_workspace.Model, model))
                            model.EditSchedule(plan.Id, schedWin.Terms, schedWin.Rule, schedWin.Date, schedWin.Until, schedWin.AutoDraft.IsChecked == true);
                    };
                }
                else
                {
                    window = new ScheduleEditorWindow(model) { Owner = this };
                    onConfirmed = w =>
                    {
                        if (w is ScheduleEditorWindow schedWin && !_workspace.IsLocked && ReferenceEquals(_workspace.Model, model))
                            model.AddSchedule(schedWin.Terms, schedWin.Rule, schedWin.Date, schedWin.Until, schedWin.AutoDraft.IsChecked == true);
                    };
                }
                break;

            case ModalDraftState.RulesKind:
                window = new RulesWindow(_workspace, model) { Owner = this };
                break;

            case ModalDraftState.LoanKind:
                window = new LoanWindow(model, _workspace.DisclosureWarning) { Owner = this };
                break;

            case ModalDraftState.InvestmentsKind:
                window = CreateInvestmentsWindow();
                break;

            case ModalDraftState.NotesKind:
                var notesStore = NotesStoreFactoryForTests?.Invoke();
                window = new NotesWindow(notesStore) { Owner = this };
                break;
        }

        if (window is IRecoverableModal target)
        {
            target.RestoreDraftState(state);
            return window;
        }

        try { window?.Close(); } catch { }
        return null;
    }

    private void RestoreModalDrafts(ModalDraftState[]? modals)
    {
        if (modals is not { Length: > 0 } || _workspace.IsLocked || _workspace.Model is not { IsDemo: false })
            return;
        var restoredAny = false;
        foreach (var state in modals)
        {
            Window? window = null;
            try
            {
                window = CreateRestoredModal(state, out var onConfirmed);
                if (window is not null)
                {
                    restoredAny = true;
                    var capturedWindow = window;
                    var capturedConfirm = onConfirmed;
                    // Show non-blocking on the dispatcher without auto-submitting any financial mutation.
                    _ = Dispatcher.BeginInvoke(() =>
                    {
                        if (_workspace.IsLocked || !IsLoaded)
                        {
                            try { capturedWindow.Close(); } catch { }
                            return;
                        }
                        try
                        {
                            if (capturedWindow.ShowDialog() == true)
                                capturedConfirm?.Invoke(capturedWindow);
                        }
                        catch (Exception ex) when (IsLedgerError(ex))
                        {
                            MonetaDialog.Show(this, ex.Message, Title, DialogButtons.Ok, DialogKind.Warning);
                        }
                        finally
                        {
                            QuickTransaction.RefreshSuggestions();
                            CommandManager.InvalidateRequerySuggested();
                        }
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
        byte[]? payload = null;
        long epoch = 0;
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            if (Dispatcher.CheckAccess())
                (payload, epoch) = CaptureDraftPayloadOnUi();
            else
                (payload, epoch) = Dispatcher.Invoke(CaptureDraftPayloadOnUi, System.Windows.Threading.DispatcherPriority.Send, cts.Token);

            // Stage off the UI dispatcher thread so ProtectedSession.sync is never acquired on the UI thread.
            if (payload is not null)
                _workspace.StageDraftBytesIfCurrent(payload, epoch);
        }
        catch (Exception ex)
        {
            _draftSealFailed = true;
            _draftSealFailureMessage = ex is DocumentException dex ? dex.Message : L.Get("Security.DraftSealFailedDetail");
        }
        finally
        {
            if (payload is not null)
                System.Security.Cryptography.CryptographicOperations.ZeroMemory(payload);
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
            // Never let a UI teardown exception prevent cryptographic lock of the session!
            try
            {
                if (Dispatcher.CheckAccess()) ApplyLockedVisualState(reason);
                else await Dispatcher.InvokeAsync(() => ApplyLockedVisualState(reason));
            }
            catch
            {
                // Keep proceeding to cryptographic session lock.
            }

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

    private static void CollectOwnedWindowsBottomUp(Window root, HashSet<Window> visited, List<Window> result)
    {
        foreach (var child in root.OwnedWindows.Cast<Window>().ToArray())
        {
            if (!visited.Add(child)) continue;
            CollectOwnedWindowsBottomUp(child, visited, result);
            result.Add(child);
        }
    }

    private void ApplyLockedVisualState(LockReason reason)
    {
        try
        {
            // Cancel background jobs, timers, and discard temporary extracted attachments.
            CancelBackup();
            _rateSelection?.Cancel();
            _columnSaveTimer.Stop();
            _columnsDocumentId = Guid.Empty;
            _columnsDocumentProtected = false;
            _lastScrubbedProtectedDocId = Guid.Empty;
            _attachmentTemps.CleanupOwned();

            // Close all secondary and nested windows bottom-up so no modal or busy window can block lock.
            var visited = new HashSet<Window> { this };
            var toClose = new List<Window>();
            CollectOwnedWindowsBottomUp(this, visited, toClose);
            if (Application.Current is { } app)
            {
                foreach (var win in app.Windows.Cast<Window>().ToArray())
                {
                    if (!visited.Add(win)) continue;
                    CollectOwnedWindowsBottomUp(win, visited, toClose);
                    toClose.Add(win);
                }
            }
            foreach (var win in toClose)
            {
                try
                {
                    if (win is ILockClosable closable) closable.ForceCloseForLock();
                    else win.Close();
                }
                catch { }
                if (win.IsVisible)
                {
                    try { win.Hide(); } catch { }
                }
            }
            _searchWindow = null;
            _searchSnapshot = null;
            _searchPath = null;

            // Detach handlers from old model and truly wipe UI state, not just an overlay!
            if (DataContext is MainViewModel previousModel)
            {
                PropertyChangedEventManager.RemoveHandler(previousModel, DraftHistoryChanged, nameof(MainViewModel.UndoDraftDescription));
                PropertyChangedEventManager.RemoveHandler(previousModel, RateTarget_Changed, nameof(MainViewModel.DisplayCurrency));
                PropertyChangedEventManager.RemoveHandler(previousModel, RefreshExtraColumns, nameof(MainViewModel.ExtraFieldDefinitions));
            }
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
            StartPanel.Visibility = Visibility.Collapsed;
            ToolbarDocumentSelector.Visibility = Visibility.Collapsed;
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

        // Deterministic recovery check before opening any Moneta file.
        try
        {
            var recovery = MigrationRecovery.Inspect(path);
            if (recovery.Status != RecoveryStatus.None)
            {
                var recoveryDialog = new RecoveryDialog(recovery) { Owner = this };
                if (recoveryDialog.ShowDialog() != true || recoveryDialog.Result is not { Succeeded: true })
                    return;
                var after = MigrationRecovery.Inspect(path);
                if (after.Status != RecoveryStatus.None || !File.Exists(path))
                {
                    DevelopmentNotice.Text = recoveryDialog.Result.Summary;
                    return;
                }
            }
        }
        catch (Exception ex) when (ex is DocumentException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            MonetaDialog.Show(this, ex is DocumentException ? ex.Message : L.Get("MainWindow.TheTransactionDidNotSucceedMemoryChangesAre"),
                L.Get("MainWindow.MonetaTransactionInterrupted"), DialogButtons.Ok, DialogKind.Warning);
            return;
        }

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
                    var policy = _readBackupPolicy();
                    MigrationAssessment? assessment = null;
                    if (!await RunIo(() => assessment = InPlaceMigration.Assess(path, policy, password), L.Get("Security.Unlocking")) || assessment is null)
                        break;
                    if (assessment.RequiresRecoveryFirst && assessment.Recovery is { } pendingRecovery)
                    {
                        new RecoveryDialog(pendingRecovery) { Owner = this }.ShowDialog();
                        break;
                    }
                    var migDialog = new MigrationDialog(assessment, policy, async (progress, ct) =>
                    {
                        InPlaceMigrationResult? done = null;
                        await Task.Run(() => done = _workspace.OpenMigratedProtectedInPlace(path, password, policy, progress, ct), ct);
                        return done!;
                    }) { Owner = this };
                    if (migDialog.ShowDialog() != true) break;
                    if (migDialog.Outcome == MigrationDialogOutcome.MigratedInPlace && migDialog.CompletedMigration is { } result)
                    {
                        _lockedFolderLabel = Path.GetFileName(path);
                        UpdateDocumentState();
                        DevelopmentNotice.Text = L.Format("Migration.CompletedNotice", result.PreMigrationBackup.ArchivePath);
                        if (!string.IsNullOrWhiteSpace(result.CleanupWarning))
                            MonetaDialog.Show(this, result.CleanupWarning, L.Get("Migration.Title"), DialogButtons.Ok, DialogKind.Warning);
                        break;
                    }
                    if (migDialog.Outcome == MigrationDialogOutcome.FallbackToCopy)
                    {
                        var target = Destination(L.Get("MainWindow.MigratedCopy"), L.Get("MainWindow.FileMigratedMoneta"));
                        if (target.ShowDialog(this) == true && await RunIo(() => _workspace.OpenMigratedProtectedCopy(path, target.FileName, password),
                            L.Get("MainWindow.MigrationOnANewCopy")))
                            _lockedFolderLabel = Path.GetFileName(target.FileName);
                    }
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
