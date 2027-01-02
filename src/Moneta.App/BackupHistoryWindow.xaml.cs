using System.ComponentModel;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Moneta.Core;
using Moneta.Infrastructure.Storage;

namespace Moneta.App;

public partial class BackupHistoryWindow : Window, ILockClosable
{
    private sealed class VersionRow(BackupHistoryEntry entry, ProtectedHistoryEntry? protectedEntry = null) : INotifyPropertyChanged
    {
        public BackupHistoryEntry Entry { get; } = entry;
        public ProtectedHistoryEntry? ProtectedEntry { get; } = protectedEntry;
        public string Date => Entry.Version?.CreatedUtc.ToLocalTime().ToString(L.DatePattern + " HH:mm:ss", L.FormatCulture) ?? "—";
        public string Kind => Entry.Version?.Kind switch
        {
            BackupKind.AfterSave => L.Get("BackupHistoryWindow.AfterCtrlS"),
            BackupKind.Daily => L.Get("BackupHistoryWindow.Daily"),
            BackupKind.Manual => L.Get("BackupHistoryWindow.Manual"),
            _ => "—"
        };
        public string Format => Entry.Version is { } version
            ? (ProtectedEntry is { SchemaVersion: { } s } ? $"MONETASE / v{s}" : $"{version.FormatVersion} / {version.SchemaVersion}")
            : "—";
        public string Size => Entry.Version is { } version && version.Length > 0
            ? L.Format("BackupHistoryWindow.SizeBytes", version.Length)
            : (ProtectedEntry is { Length: > 0 } p ? L.Format("BackupHistoryWindow.SizeBytes", p.Length) : "—");
        public string Status { get; private set; } = entry.Status;
        public event PropertyChangedEventHandler? PropertyChanged;

        public void Report(string status)
        {
            Status = status;
            PropertyChanged?.Invoke(this, new(nameof(Status)));
        }
    }

    private sealed class PreMigrationRow(PreMigrationBackupEntry entry) : INotifyPropertyChanged
    {
        public PreMigrationBackupEntry Entry { get; } = entry;
        public string Date => Entry.Metadata?.CreatedUtc.ToLocalTime().ToString(L.DatePattern + " HH:mm:ss", L.FormatCulture) ?? "—";
        public string Role => L.Get("PreMigration.RoleLabel");
        public string SchemaTransition => Entry.Metadata is { } m ? $"v{m.SourceSchemaVersion} → v{m.TargetSchemaVersion}" : "—";
        public string Size => Entry.Metadata is { Length: > 0 } m ? AttachmentCapacity.FormatBytes(m.Length) : "—";
        public string Status { get; private set; } = entry.StatusMessage;
        public string DisplayPath => FormatArchiveDisplayPath(Entry.ArchivePath);
        public bool IsEligibleForDeletion => Entry.Integrity == PreMigrationIntegrityStatus.Verified && Entry.Retention?.IsEligibleForExplicitDeletion == true;
        public event PropertyChangedEventHandler? PropertyChanged;

        private static string FormatArchiveDisplayPath(string fullPath)
        {
            if (string.IsNullOrEmpty(fullPath) || fullPath.Length <= 42) return fullPath;
            var fileName = Path.GetFileName(fullPath);
            var parent = Path.GetFileName(Path.GetDirectoryName(fullPath)?.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) ?? string.Empty);
            return string.IsNullOrEmpty(parent) ? $"…\\{fileName}" : $"…\\{parent}\\{fileName}";
        }

        public void Report(string status)
        {
            Status = status;
            PropertyChanged?.Invoke(this, new(nameof(Status)));
        }
    }

    private readonly BackupLibrary _library;
    private readonly BackupPolicy _policy;
    private readonly Guid _backupFamilyId;
    private readonly Func<Task?> _saveNow;
    private readonly Action _cancelBackup;
    private readonly Func<string> _describeBackup;
    private readonly Func<CancellationToken, (IReadOnlyList<ProtectedVersion> Versions, int Unverified)>? _loadProtected;
    private readonly Func<CancellationToken, IReadOnlyList<ProtectedHistoryEntry>>? _loadProtectedDetailed;
    private readonly Func<CancellationToken, IReadOnlyList<PreMigrationBackupEntry>>? _loadPreMigration;
    private readonly Action<Guid, bool, CancellationToken>? _deletePreMigration;
    private readonly bool _isProtected;
    private readonly Dictionary<Guid, ProtectedVersion> _protectedMap = new();
    private readonly CancellationTokenSource _windowCts = new();
    private bool _busy;
    private bool _forceClosing;
    private string _ordinarySummaryText = string.Empty;
    private string _preMigrationSummaryText = string.Empty;

    public BackupHistoryWindow(BackupLibrary library, BackupPolicy policy, Guid backupFamilyId, string notice,
        Func<Task?> saveNow, Action cancelBackup, Func<string> describeBackup,
        Func<CancellationToken, (IReadOnlyList<ProtectedVersion> Versions, int Unverified)>? loadProtected = null,
        Func<CancellationToken, IReadOnlyList<ProtectedHistoryEntry>>? loadProtectedDetailed = null,
        Func<CancellationToken, IReadOnlyList<PreMigrationBackupEntry>>? loadPreMigration = null,
        Action<Guid, bool, CancellationToken>? deletePreMigration = null,
        bool? isProtected = null)
    {
        _library = library;
        _policy = policy;
        _backupFamilyId = backupFamilyId;
        _saveNow = saveNow;
        _cancelBackup = cancelBackup;
        _describeBackup = describeBackup;
        _loadProtected = loadProtected;
        _loadProtectedDetailed = loadProtectedDetailed;
        _loadPreMigration = loadPreMigration;
        _deletePreMigration = deletePreMigration;
        _isProtected = isProtected ?? (loadProtected is not null || loadProtectedDetailed is not null);
        InitializeComponent();
        Notice.Text = notice;
        DestinationText.Text = policy.Destination;
        Loaded += async (_, _) => await RunAsync(LoadVersionsAsync, L.Get("BackupHistoryWindow.ReadingHistory"));
        Closed += (_, _) => _windowCts.Dispose();
        UpdateActions();
    }

    public void ForceCloseForLock()
    {
        _forceClosing = true;
        try { _windowCts.Cancel(); } catch (ObjectDisposedException) { }
        Versions.ItemsSource = null;
        PreMigrationVersions.ItemsSource = null;
        _protectedMap.Clear();
        Notice.Text = string.Empty;
        DestinationText.Text = string.Empty;
        HistoryState.Text = string.Empty;
        try { Close(); } catch (InvalidOperationException) { }
    }

    private bool IsPreMigrationTabSelected => HistoryTabs.SelectedItem == PreMigrationTab;

    private async Task LoadVersionsAsync()
    {
        var token = _windowCts.Token;
        if (_loadProtectedDetailed is not null)
        {
            var detailed = await Task.Run(() => _loadProtectedDetailed(token), token);
            _protectedMap.Clear();
            var rows = detailed.Select(e =>
            {
                var statusText = e.Status switch
                {
                    ProtectedBackupStatus.VerifiedActiveKey => L.Get("Security.BackupProtectedVerified"),
                    ProtectedBackupStatus.PriorPasswordKey => L.Get("BackupHistoryWindow.ProtectedPriorPassword"),
                    ProtectedBackupStatus.LegacySaltFolder => L.Get("BackupHistoryWindow.ProtectedLegacyFolder"),
                    _ => L.Get("BackupHistoryWindow.ProtectedUnverified") + (string.IsNullOrEmpty(e.Diagnostic) ? "" : " · " + e.Diagnostic)
                };
                BackupVersion? info = null;
                if (e.Generation != Guid.Empty && e.CreatedUtc != default)
                {
                    var pv = new ProtectedVersion(e.Path, e.Generation, e.CreatedUtc, e.Kind, e.Sha256 ?? "");
                    if (e.Status != ProtectedBackupStatus.UnverifiedOrDamaged)
                        _protectedMap[e.Generation] = pv;
                    info = new BackupVersion(2, e.Generation, _backupFamilyId, e.CreatedUtc, e.Kind,
                        e.SchemaVersion ?? MonetaFile.CurrentSchemaVersion, e.Length, e.Sha256 ?? "", _backupFamilyId);
                }
                return new VersionRow(new BackupHistoryEntry(e.Generation, info, e.Path, statusText), e);
            }).ToArray();
            Versions.ItemsSource = rows;
            var unverified = detailed.Count(e => e.Status == ProtectedBackupStatus.UnverifiedOrDamaged);
            _ordinarySummaryText = rows.Length == 0
                ? L.Get("Common.NoVersionPublishedInThisLocation")
                : unverified > 0
                    ? L.Format("Security.BackupUnverifiedNotice", unverified)
                    : L.Format("BackupHistoryWindow.0VersionSCheckAVersionBeforeUsing", rows.Length);
            if (rows.Length > 0) Versions.SelectedIndex = 0;
        }
        else if (_loadProtected is not null)
        {
            var (versions, unverified) = await Task.Run(() => _loadProtected(token), token);
            _protectedMap.Clear();
            var rows = versions.Select(v =>
            {
                _protectedMap[v.Generation] = v;
                var info = new BackupVersion(2, v.Generation, _backupFamilyId, v.CreatedUtc, v.Kind, MonetaFile.CurrentSchemaVersion,
                    new FileInfo(v.Path).Exists ? new FileInfo(v.Path).Length : 0, v.Sha256, _backupFamilyId);
                return new VersionRow(new BackupHistoryEntry(v.Generation, info, v.Path, L.Get("Security.BackupProtectedVerified")));
            }).ToArray();
            Versions.ItemsSource = rows;
            _ordinarySummaryText = rows.Length == 0
                ? L.Get("Common.NoVersionPublishedInThisLocation")
                : unverified > 0
                    ? L.Format("Security.BackupUnverifiedNotice", unverified)
                    : L.Format("BackupHistoryWindow.0VersionSCheckAVersionBeforeUsing", rows.Length);
            if (rows.Length > 0) Versions.SelectedIndex = 0;
        }
        else
        {
            var entries = await Task.Run(() => _library.History(_policy, _backupFamilyId), token);
            Versions.ItemsSource = entries.Select(entry => new VersionRow(entry)).ToArray();
            _ordinarySummaryText = entries.Count == 0 ? L.Get("Common.NoVersionPublishedInThisLocation")
                : L.Format("BackupHistoryWindow.0VersionSCheckAVersionBeforeUsing", (entries.Count));
            if (entries.Count > 0) Versions.SelectedIndex = 0;
        }

        if (_loadPreMigration is not null)
        {
            var preMigrations = await Task.Run(() => _loadPreMigration(token), token);
            var pmRows = preMigrations.Select(entry => new PreMigrationRow(entry)).ToArray();
            PreMigrationVersions.ItemsSource = pmRows;
            PreMigrationTab.Header = pmRows.Length > 0
                ? $"{L.Get("PreMigration.SectionTitle")} ({pmRows.Length})"
                : L.Get("PreMigration.SectionTitle");
            _preMigrationSummaryText = pmRows.Length == 0
                ? L.Get("Common.NoVersionPublishedInThisLocation")
                : L.Format("PreMigration.CountSummary", pmRows.Length);
            if (pmRows.Length > 0) PreMigrationVersions.SelectedIndex = 0;
        }
        else
        {
            PreMigrationVersions.ItemsSource = Array.Empty<PreMigrationRow>();
            _preMigrationSummaryText = L.Get("Common.NoVersionPublishedInThisLocation");
        }
        HistoryState.Text = IsPreMigrationTabSelected ? _preMigrationSummaryText : _ordinarySummaryText;
    }

    private async Task RunAsync(Func<Task> work, string message)
    {
        if (_busy) return;
        _busy = true;
        UpdateActions();
        HistoryState.Text = message;
        try { await work(); }
        catch (OperationCanceledException) when (_forceClosing || _windowCts.IsCancellationRequested)
        {
        }
        catch (Exception error) when (IsBackupError(error))
        {
            HistoryState.Text = error.Message;
        }
        finally { _busy = false; UpdateActions(); }
    }

    private static bool IsBackupError(Exception error) =>
        error is IOException or UnauthorizedAccessException or DocumentException or ArgumentException or JsonException or NotSupportedException;

    private async Task<BackupInspection> VerifyAsync(VersionRow row)
    {
        try
        {
            var checkedBackup = await Task.Run(() => _library.Verify(_policy, _backupFamilyId, row.Entry.SnapshotId));
            row.Report(L.Get("BackupHistoryWindow.VerifiedSha256AndSqliteFile"));
            return checkedBackup;
        }
        catch (Exception error) when (IsBackupError(error))
        {
            var status = error is DocumentException { Error: DocumentError.VerificationFailed or DocumentError.Corrupt or
                DocumentError.InvalidFormat or DocumentError.UnsupportedVersion } ? L.Get("BackupHistoryWindow.Invalid") : L.Get("BackupHistoryWindow.NotVerified");
            row.Report(status + " · " + error.Message);
            throw;
        }
    }

    private void UpdateActions()
    {
        Manual.IsEnabled = Reload.IsEnabled = !_busy;
        if (IsPreMigrationTabSelected)
        {
            var pm = PreMigrationVersions.SelectedItem as PreMigrationRow;
            var hasValid = pm is { Entry.Metadata: not null, Entry.Integrity: PreMigrationIntegrityStatus.Verified };
            Verify.IsEnabled = Restore.IsEnabled = !_busy && hasValid;
            DeletePreMigration.Visibility = Visibility.Visible;
            DeletePreMigration.IsEnabled = !_busy && _deletePreMigration is not null && pm is { IsEligibleForDeletion: true };
        }
        else
        {
            DeletePreMigration.Visibility = Visibility.Collapsed;
            var selected = Versions.SelectedItem as VersionRow;
            var usable = selected is { Entry.Version: not null } &&
                         selected.ProtectedEntry?.Status != ProtectedBackupStatus.UnverifiedOrDamaged;
            Verify.IsEnabled = Restore.IsEnabled = !_busy && usable;
        }
    }

    private void HistoryTabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_busy && ReferenceEquals(e.Source, HistoryTabs))
            HistoryState.Text = IsPreMigrationTabSelected ? _preMigrationSummaryText : _ordinarySummaryText;
        UpdateActions();
    }
    private void Versions_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateActions();
    private void PreMigrationVersions_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateActions();
    private async void Reload_Click(object sender, RoutedEventArgs e) => await RunAsync(LoadVersionsAsync, L.Get("BackupHistoryWindow.ReadingHistory"));

    private async void Manual_Click(object sender, RoutedEventArgs e)
    {
        await RunAsync(async () =>
        {
            var work = _saveNow();
            if (work is null)
            {
                HistoryState.Text = L.Get("BackupHistoryWindow.AnotherBackupIsUnderWayTryAgainAfter");
                return;
            }
            CancelBackup.Visibility = Visibility.Visible;
            CancelBackup.IsEnabled = true;
            try { await work; }
            finally { CancelBackup.Visibility = Visibility.Collapsed; }
            Notice.Text = _describeBackup();
            await LoadVersionsAsync();
        }, L.Get("BackupHistoryWindow.BackupOfLastRecord"));
    }

    private void CancelBackup_Click(object sender, RoutedEventArgs e)
    {
        CancelBackup.IsEnabled = false;
        _cancelBackup();
    }

    private async void Verify_Click(object sender, RoutedEventArgs e)
    {
        if (IsPreMigrationTabSelected)
        {
            await VerifyPreMigrationAsync();
            return;
        }
        if (Versions.SelectedItem is not VersionRow row) return;
        if (_isProtected && (row.ProtectedEntry is not null || _protectedMap.ContainsKey(row.Entry.SnapshotId)))
        {
            var archivePath = row.ProtectedEntry?.Path ?? _protectedMap[row.Entry.SnapshotId].Path;
            var pwdDialog = new PasswordDialog(PasswordDialogMode.Unlock,
                heading: L.Get("Security.VerifyBackupTitle"),
                description: L.Get("Security.RestoreBackupPasswordDescription")) { Owner = this };
            if (pwdDialog.ShowDialog() != true) return;
            var password = pwdDialog.TakePassword();
            try
            {
                await RunAsync(async () =>
                {
                    var checkedVersion = await Task.Run(() => DocumentWorkspace.InspectProtectedBackup(archivePath, password));
                    row.Report(L.Get("Security.BackupProtectedVerified"));
                    HistoryState.Text = $"{L.Get("Security.BackupProtectedVerified")} · {checkedVersion.Sha256[..12]}";
                }, L.Get("BackupHistoryWindow.CheckingTheVersion"));
            }
            finally { PasswordPolicy.ZeroChars(password); }
            return;
        }
        await RunAsync(async () =>
        {
            var inspection = await VerifyAsync(row);
            HistoryState.Text = L.Format("BackupHistory.ManifestAccounts", inspection.ManifestVersion, inspection.Snapshot.Accounts.Count) +
                L.Format("BackupHistoryWindow.0TransactionsAnd1Transfers", (inspection.Snapshot.OperationCount), (inspection.Snapshot.TransferCount));
        }, L.Get("BackupHistoryWindow.CheckingTheVersion"));
    }

    private async Task VerifyPreMigrationAsync()
    {
        if (PreMigrationVersions.SelectedItem is not PreMigrationRow row || row.Entry.Metadata is not { } meta) return;
        if (meta.IsProtected)
        {
            var pwdDialog = new PasswordDialog(PasswordDialogMode.Unlock,
                heading: L.Get("Security.VerifyBackupTitle"),
                description: L.Get("Security.RestoreBackupPasswordDescription")) { Owner = this };
            if (pwdDialog.ShowDialog() != true) return;
            var password = pwdDialog.TakePassword();
            try
            {
                await RunAsync(async () =>
                {
                    var snap = await Task.Run(() => _library.VerifyProtectedPreMigrationBackup(_policy, _backupFamilyId, meta.MigrationId, password));
                    HistoryState.Text = $"{L.Get("Security.BackupProtectedVerified")} · v{snap.SchemaVersion} · {meta.Sha256[..12]}";
                }, L.Get("BackupHistoryWindow.CheckingTheVersion"));
            }
            finally { PasswordPolicy.ZeroChars(password); }
            return;
        }
        await RunAsync(async () =>
        {
            var inspected = await Task.Run(() => _library.VerifyPlainPreMigrationBackup(_policy, _backupFamilyId, meta.MigrationId));
            HistoryState.Text = L.Format("BackupHistory.ManifestAccounts", inspected.ManifestVersion, inspected.Snapshot.Accounts.Count) +
                L.Format("BackupHistoryWindow.0TransactionsAnd1Transfers", inspected.Snapshot.OperationCount, inspected.Snapshot.TransferCount);
        }, L.Get("BackupHistoryWindow.CheckingTheVersion"));
    }

    private async void Restore_Click(object sender, RoutedEventArgs e)
    {
        if (IsPreMigrationTabSelected)
        {
            await RestorePreMigrationAsync();
            return;
        }
        if (Versions.SelectedItem is not VersionRow row) return;
        if (_isProtected && (row.ProtectedEntry is not null || _protectedMap.ContainsKey(row.Entry.SnapshotId)))
        {
            var archivePath = row.ProtectedEntry?.Path ?? _protectedMap[row.Entry.SnapshotId].Path;
            var pwdDialog = new PasswordDialog(PasswordDialogMode.Unlock,
                heading: L.Get("Security.RestoreProtectedTitle"),
                description: L.Get("Security.RestoreBackupPasswordDescription")) { Owner = this };
            if (pwdDialog.ShowDialog() != true) return;
            var password = pwdDialog.TakePassword();
            try
            {
                await RunAsync(async () =>
                {
                    var verified = await Task.Run(() => DocumentWorkspace.InspectProtectedBackup(archivePath, password));
                    var dialog = new SaveFileDialog
                    {
                        Title = L.Get("BackupHistoryWindow.RestoreToANewFile"), Filter = L.Get("Common.DocumentMonetaMonetaMoneta"),
                        DefaultExt = ".moneta", AddExtension = true, OverwritePrompt = false,
                        CheckPathExists = true, FileName = L.Get("Common.DocumentRestoredMoneta")
                    };
                    if (dialog.ShowDialog(this) != true) return;
                    await Task.Run(() => DocumentWorkspace.RestoreProtected(archivePath, dialog.FileName, password, verified));
                    HistoryState.Text = L.Get("BackupHistoryWindow.NewCopyRestoredAndVerifiedOpenItFrom");
                }, L.Get("BackupHistoryWindow.RestoringAndReopeningTheCopy"));
            }
            finally { PasswordPolicy.ZeroChars(password); }
            return;
        }
        await RunAsync(async () =>
        {
            var verified = await VerifyAsync(row);
            var snapshot = verified.Snapshot;
            HistoryState.Text = L.Format("BackupHistoryWindow.VerifiedVersion0AccountSAnd1Transaction", (snapshot.Accounts.Count), (snapshot.OperationCount));
            var dialog = new SaveFileDialog
            {
                Title = L.Get("BackupHistoryWindow.RestoreToANewFile"), Filter = L.Get("Common.DocumentMonetaMonetaMoneta"),
                DefaultExt = ".moneta", AddExtension = true, OverwritePrompt = false,
                CheckPathExists = true, FileName = L.Get("Common.DocumentRestoredMoneta")
            };
            if (dialog.ShowDialog(this) != true) return;
            var details = L.Format("BackupHistoryWindow.Restore01Schema2", (snapshot.Name), (row.Date), (snapshot.SchemaVersion)) +
                L.Format("BackupHistoryWindow.0AccountS1TransactionS2Transfer", (snapshot.Accounts.Count), (snapshot.OperationCount), (snapshot.TransferCount)) +
                L.Format("BackupHistoryWindow.TheCopyWillBeCreatedAndVerifiedIn", (dialog.FileName));
            if (MonetaDialog.Show(this, details, L.Get("BackupHistoryWindow.MonetaRestorationByCopy"), DialogButtons.YesNo,
                DialogKind.Question) != DialogChoice.Yes) return;
            HistoryState.Text = L.Get("BackupHistoryWindow.RestoringAndReopeningTheCopy");
            await Task.Run(() => _library.Restore(_policy, _backupFamilyId, row.Entry.SnapshotId, dialog.FileName));
            HistoryState.Text = L.Get("BackupHistoryWindow.NewCopyRestoredAndVerifiedOpenItFrom");
        }, L.Get("BackupHistoryWindow.CheckVersionBeforeRestoration"));
    }

    private async Task RestorePreMigrationAsync()
    {
        if (PreMigrationVersions.SelectedItem is not PreMigrationRow row || row.Entry.Metadata is not { } meta) return;
        var dialog = new SaveFileDialog
        {
            Title = L.Get("BackupHistoryWindow.RestoreToANewFile"),
            Filter = L.Get("Common.DocumentMonetaMonetaMoneta"),
            DefaultExt = ".moneta",
            AddExtension = true,
            OverwritePrompt = false,
            CheckPathExists = true,
            FileName = L.Get("Common.DocumentRestoredMoneta")
        };
        if (dialog.ShowDialog(this) != true) return;

        if (meta.IsProtected)
        {
            var pwdDialog = new PasswordDialog(PasswordDialogMode.Unlock,
                heading: L.Get("Security.RestoreProtectedTitle"),
                description: L.Get("Security.RestoreBackupPasswordDescription")) { Owner = this };
            if (pwdDialog.ShowDialog() != true) return;
            var password = pwdDialog.TakePassword();
            try
            {
                await RunAsync(async () =>
                {
                    await Task.Run(() => _library.RestoreProtectedPreMigrationBackup(_policy, _backupFamilyId, meta.MigrationId, dialog.FileName, password));
                    HistoryState.Text = L.Get("BackupHistoryWindow.NewCopyRestoredAndVerifiedOpenItFrom");
                }, L.Get("BackupHistoryWindow.RestoringAndReopeningTheCopy"));
            }
            finally { PasswordPolicy.ZeroChars(password); }
            return;
        }
        await RunAsync(async () =>
        {
            await Task.Run(() => _library.RestorePlainPreMigrationBackup(_policy, _backupFamilyId, meta.MigrationId, dialog.FileName));
            HistoryState.Text = L.Get("BackupHistoryWindow.NewCopyRestoredAndVerifiedOpenItFrom");
        }, L.Get("BackupHistoryWindow.RestoringAndReopeningTheCopy"));
    }

    private async void DeletePreMigration_Click(object sender, RoutedEventArgs e)
    {
        if (_deletePreMigration is null || PreMigrationVersions.SelectedItem is not PreMigrationRow row ||
            row.Entry.Metadata is not { } meta || !row.IsEligibleForDeletion) return;

        var prompt = L.Format("PreMigration.DeleteConfirmBody", row.SchemaTransition, row.Date, row.Entry.ArchivePath);
        if (MonetaDialog.Show(this, prompt, L.Get("PreMigration.DeleteConfirmTitle"),
                DialogButtons.YesNo, DialogKind.Destructive) != DialogChoice.Yes)
            return;

        await RunAsync(async () =>
        {
            await Task.Run(() => _deletePreMigration(meta.MigrationId, true, _windowCts.Token), _windowCts.Token);
            await LoadVersionsAsync();
            HistoryState.Text = L.Get("PreMigration.DeletedNotice");
        }, L.Get("BackupHistoryWindow.ReadingHistory"));
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (_busy && !_forceClosing) e.Cancel = true;
        base.OnClosing(e);
    }
}
