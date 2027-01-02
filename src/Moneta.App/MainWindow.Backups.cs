using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Moneta.Core;
using Moneta.Infrastructure.Storage;

namespace Moneta.App;

public partial class MainWindow
{
    private sealed record BackupKey(Guid BackupFamilyId, string Destination);
    private sealed record BackupJob(
        BackupKey Key,
        BackupPolicy Policy,
        string Source,
        FinancialDocument Snapshot,
        BackupKind? Kind,
        bool IsProtected,
        long SessionGeneration,
        TaskCompletionSource? Completion = null);
    private sealed record BackupNotice(BackupVersion? Latest = null, string? Failure = null, string? Outcome = null,
        bool FailureAfterSave = false);

    private readonly BackupLibrary _backupLibrary;
    private readonly Func<BackupPolicy> _readBackupPolicy;
    private readonly Dictionary<BackupKey, BackupNotice> _backupNotices = [];
    private DispatcherTimer _backupTimer = null!;
    private Task _backupWork = Task.CompletedTask;
    private CancellationTokenSource? _backupCancellation;
    private BackupJob? _runningBackup;
    private BackupJob? _queuedBackup;
    private (BackupPolicy Policy, string Path, Guid Id)? _backupContext;
    private (BackupKey Key, DateTimeOffset CheckedUtc)? _lastDailyVerifiedCheck;
    private bool _stopBackupRequests;

    private void InitializeBackups()
    {
        _backupTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMinutes(1) };
        _backupTimer.Tick += (_, _) =>
        {
            if (ShouldSkipPeriodicDailyCheck()) return;
            _ = RequestBackup(BackupKind.Daily);
        };
        _backupTimer.Start();
        Closed += (_, _) => _backupTimer.Stop();
    }

    private bool ShouldSkipPeriodicDailyCheck()
    {
        if (CurrentBackupKey() is not { } key) return true;
        var notice = Notice(key);
        if (notice.Failure is not null || notice.Latest is not { } latest) return false;
        var nowLocal = DateOnly.FromDateTime(DateTime.Now);
        if (DateOnly.FromDateTime(latest.CreatedUtc.ToLocalTime().DateTime) != nowLocal) return false;
        return _lastDailyVerifiedCheck is { } last &&
               last.Key == key &&
               DateTimeOffset.UtcNow - last.CheckedUtc < TimeSpan.FromMinutes(15);
    }

    private void UpdateBackupContext()
    {
        RefreshBackupUi();
        if (_busy || _stopBackupRequests) return;
        if (_workspace.FilePath is not { } path || _workspace.SavedSnapshot is not { } snapshot)
        {
            _backupContext = null;
            return;
        }
        var policy = _readBackupPolicy();
        var next = (policy, path, snapshot.BackupFamilyId);
        if (_backupContext == next) return;
        _backupContext = next;
        _lastDailyVerifiedCheck = null;
        // A first Ctrl+S gets the first chance to enqueue its after-save job.
        _ = Dispatcher.BeginInvoke(() =>
        {
            if (_backupContext == next)
                _ = RequestBackup(policy.Enabled && policy.Daily ? BackupKind.Daily : null);
        }, DispatcherPriority.Background);
    }

    internal Task? RequestBackup(BackupKind? kind)
    {
        if (_stopBackupRequests || _busy || _workspace.IsLocked || _workspace.FilePath is not { } source ||
            _workspace.SavedSnapshot is not { } snapshot) return null;
        var policy = _readBackupPolicy();
        if (kind is BackupKind.AfterSave && (!policy.Enabled || !policy.AfterSave) ||
            kind is BackupKind.Daily && (!policy.Enabled || !policy.Daily))
            return null;
        var job = new BackupJob(new(snapshot.BackupFamilyId, policy.Destination), policy, source, snapshot, kind, _workspace.IsProtected, _workspace.SessionGeneration);
        if (_runningBackup is not null)
        {
            if (kind == BackupKind.Manual)
            {
                if (_queuedBackup is { Kind: BackupKind.Manual, Completion: not null } existing && existing.Key == job.Key)
                    return existing.Completion.Task;
                _queuedBackup?.Completion?.TrySetResult();
                var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                _queuedBackup = job with { Completion = completion };
                return completion.Task;
            }
            if ((kind == BackupKind.AfterSave && _queuedBackup?.Kind != BackupKind.Manual) ||
                (kind is null && _queuedBackup is null))
                _queuedBackup = job;
            return null;
        }
        _backupWork = ProcessBackupsAsync(job);
        return _backupWork;
    }

    private async Task ProcessBackupsAsync(BackupJob? job)
    {
        while (job is not null)
        {
            var current = job;
            using var cancellation = new CancellationTokenSource();
            _runningBackup = current;
            _backupCancellation = cancellation;
            var notice = Notice(current.Key);
            var failed = false;
            RefreshBackupUi();
            try
            {
                if (current.Kind is { } kind)
                {
                    if (current.IsProtected)
                    {
                        var result = await Task.Run(() => _workspace.RunProtectedBackup(_backupLibrary, current.Policy, kind, cancellation.Token));
                        var outcome = result.RotationIncomplete
                            ? L.Get("Security.BackupRotationIncomplete")
                            : result.Unverified > 0
                                ? L.Format("Security.BackupUnverifiedNotice", result.Unverified)
                                : result.Published is not null ? L.Get("Backups.BackupVerifiedAndPublished") : null;
                        var latest = result.Published is { } p
                            ? new BackupVersion(2, p.Generation, current.Snapshot.Id, p.CreatedUtc, p.Kind, MonetaFile.CurrentSchemaVersion, 0, p.Sha256, current.Snapshot.BackupFamilyId)
                            : notice.Latest;
                        notice = notice with { Latest = latest, Outcome = outcome };
                        if (kind == BackupKind.Daily || result.Published is not null)
                            _lastDailyVerifiedCheck = (current.Key, DateTimeOffset.UtcNow);
                    }
                    else
                    {
                        var result = await Task.Run(() => _backupLibrary.Run(current.Policy, kind, current.Source,
                            current.Snapshot, cancellation.Token));
                        notice = notice with
                        {
                            Latest = result.Latest ?? notice.Latest,
                            Outcome = result.RotationWarning ?? (result.Published is not null ? L.Get("Backups.BackupVerifiedAndPublished") : null)
                        };
                        if (kind == BackupKind.Daily || result.Published is not null)
                            _lastDailyVerifiedCheck = (current.Key, DateTimeOffset.UtcNow);
                    }
                }
                else
                {
                    if (current.IsProtected)
                    {
                        var (versions, unverified) = await Task.Run(() => _workspace.GetProtectedHistory(_backupLibrary, current.Policy, cancellation.Token));
                        var latest = versions.Count > 0
                            ? new BackupVersion(2, versions[0].Generation, current.Snapshot.Id, versions[0].CreatedUtc, versions[0].Kind, MonetaFile.CurrentSchemaVersion, 0, versions[0].Sha256, current.Snapshot.BackupFamilyId)
                            : null;
                        notice = notice with
                        {
                            Latest = latest,
                            Outcome = unverified > 0 ? L.Format("Security.BackupUnverifiedNotice", unverified) : null
                        };
                    }
                    else
                    {
                        var versions = await Task.Run(() => _backupLibrary.History(current.Policy, current.Snapshot.BackupFamilyId));
                        notice = notice with { Latest = versions.FirstOrDefault(entry => entry.Version is not null)?.Version };
                    }
                }
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
            {
                notice = notice with { Outcome = L.Get("Backups.BackupCanceled") };
            }
            catch (Exception error) when (error is DocumentException or IOException or UnauthorizedAccessException or
                ArgumentException or NotSupportedException or InvalidOperationException)
            {
                failed = true;
                var message = current.Kind switch
                {
                    BackupKind.AfterSave => L.Get("Backups.SavedDocumentButFailedAutoBackup"),
                    BackupKind.Daily => L.Get("Backups.FailedDailyBackup"),
                    BackupKind.Manual => L.Get("Backups.ImmediateBackupFailed"),
                    _ => L.Get("Backups.BackupHistoryUnavailable")
                };
                var details = error switch
                {
                    UnauthorizedAccessException => L.Get("Backups.AccessDeniedToTheBackupDirectory"),
                    DirectoryNotFoundException => L.Get("Backups.DirectoryOfBackupsNotAvailable"),
                    IOException => L.Get("Backups.CheckTheBackupDirectoryAvailableSpaceOrA"),
                    _ => error.Message
                };
                notice = notice with { Failure = message + " " + details, FailureAfterSave = current.Kind == BackupKind.AfterSave };
            }
            finally
            {
                // Acknowledging a failure while background work was running must not restore it.
                if (!failed)
                {
                    var previous = Notice(current.Key);
                    notice = notice with { Failure = previous.Failure, FailureAfterSave = previous.FailureAfterSave };
                }
                _backupNotices[current.Key] = notice;
                current.Completion?.TrySetResult();
                _runningBackup = null;
                _backupCancellation = null;
                job = _queuedBackup;
                _queuedBackup = null;
                if (job?.Kind == BackupKind.AfterSave && job.Policy != _readBackupPolicy())
                {
                    job.Completion?.TrySetResult();
                    job = null;
                }
                if (!_workspace.IsLocked && _workspace.SessionGeneration == current.SessionGeneration)
                    RefreshBackupUi();
                else if (_workspace.IsLocked)
                    RefreshBackupUi();
            }
        }
    }

    private BackupKey? CurrentBackupKey() => _workspace.SavedSnapshot is { } snapshot
        ? new(snapshot.BackupFamilyId, _readBackupPolicy().Destination) : null;

    private BackupNotice Notice(BackupKey key) => _backupNotices.GetValueOrDefault(key) ?? new();

    private string DescribeBackup()
    {
        if (CurrentBackupKey() is not { } key) return L.Get("Backups.OpenASavedDocumentToViewItsBackups");
        var notice = Notice(key);
        var published = notice.Latest is { } date
            ? L.Format("Backups.LastSavedPublished0MmDdYyyyHh", (date.CreatedUtc.ToLocalTime()))
            : notice.Failure is null ? L.Get("Common.NoVersionPublishedInThisLocation") : L.Get("Backups.LastBackupUnavailable");
        var current = notice.Failure ?? notice.Outcome;
        return current is null ? published : $"{current} {published}";
    }

    private void RefreshBackupUi()
    {
        if (_workspace.IsLocked)
        {
            BackupActivityProgress.Visibility = Visibility.Collapsed;
            BackupCancel.Visibility = Visibility.Collapsed;
            BackupStatus.Visibility = Visibility.Collapsed;
            return;
        }
        var key = CurrentBackupKey();
        var state = key is null ? new BackupNotice() : Notice(key);
        var running = _runningBackup?.Kind is BackupKind && _runningBackup.Key == key;
        BackupActivityProgress.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
        BackupCancel.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
        BackupCancel.IsEnabled = running && _backupCancellation?.IsCancellationRequested == false;
        BackupStatus.Visibility = key is not null && (running || state.Failure is not null || state.Latest is not null || state.Outcome is not null)
            ? Visibility.Visible : Visibility.Collapsed;
        BackupStatus.Text = running ? L.Get("Backups.BackingUp") : state.Failure is not null
            ? (state.FailureAfterSave
                ? L.Get("Backups.SavedDocumentButFailedAutoBackup") : L.Get("Backups.BackupSeeHistory"))
            : state.Outcome ?? (state.Latest is { } latest
                ? L.Format("Backups.BackupPublishedOn0DdMmHhMm", (latest.CreatedUtc.ToLocalTime())) : "");
        BackupStatus.ToolTip = DescribeBackup();
    }

    private void BackupCancel_Click(object sender, RoutedEventArgs e)
        => CancelBackup();

    private void CancelBackup()
    {
        var queued = _queuedBackup;
        _queuedBackup = null;
        queued?.Completion?.TrySetResult();
        _backupCancellation?.Cancel();
        RefreshBackupUi();
    }

    private void ReportBackupFailuresOnExit()
    {
        var failures = _backupNotices.Values.Select(notice => notice.Failure).OfType<string>().Distinct().ToArray();
        if (failures.Length == 0) return;
        MonetaDialog.Show(this, string.Join(Environment.NewLine + Environment.NewLine, failures),
            L.Get("Backups.MonetaBackupsToCheck"), DialogButtons.Ok, DialogKind.Warning);
        foreach (var key in _backupNotices.Keys.ToArray())
            _backupNotices[key] = Notice(key) with { Failure = null };
    }

    private void BackupHistory_CanExecute(object sender, CanExecuteRoutedEventArgs e)
    {
        e.CanExecute = !_busy && _workspace.SavedSnapshot is not null;
        e.Handled = true;
    }

    private void BackupHistory_Executed(object sender, ExecutedRoutedEventArgs e) => ShowBackupHistory();

    private void ShowBackupHistory()
    {
        if (CurrentBackupKey() is not { } key) return;
        var description = DescribeBackup();
        var state = Notice(key);
        _backupNotices[key] = state with { Failure = null };
        RefreshBackupUi();
        var policy = _readBackupPolicy();
        var window = new BackupHistoryWindow(_backupLibrary, policy, key.BackupFamilyId, description,
            () => RequestBackup(BackupKind.Manual), CancelBackup, DescribeBackup,
            _workspace.IsProtected
                ? token => _workspace.GetProtectedHistory(_backupLibrary, policy, token)
                : null,
            _workspace.IsProtected
                ? token => _workspace.GetProtectedHistoryDetailed(_backupLibrary, policy, token)
                : null,
            token => _workspace.ListPreMigrationBackups(_backupLibrary, policy, token),
            (migrationId, confirmed, token) => _workspace.DeletePreMigrationBackup(_backupLibrary, policy, migrationId, confirmed, token),
            isProtected: _workspace.IsProtected)
        {
            Owner = Application.Current.Windows.OfType<SettingsWindow>().FirstOrDefault(window => window.IsActive) ?? (Window)this
        };
        window.ShowDialog();
    }
}
