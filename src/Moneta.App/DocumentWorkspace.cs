using System.ComponentModel;
using System.IO;
using System.Security.Cryptography;
using Moneta.Core;
using Moneta.Core.Presentation;
using Moneta.Core.Imports;
using Moneta.Infrastructure;
using Moneta.Infrastructure.Storage;

namespace Moneta.App;

public enum SaveState { NotStarted, InProgress, Committed, Failed, CommittedThenLocked }

public sealed record SaveOutcome(SaveState State, bool IsNewCopy = false, string? SavedPath = null, bool HadChanges = true);

// Owns one folder at a time: either a plain MonetaFile or a ProtectedSession (never both).
// Protected files are accessed strictly through ProtectedSession.Use / UseCommit; no second handle is retained.
// Strict lock ordering invariant (NEVER invert):
//   Level 1: ProtectedSession.sync OR DocumentWorkspace._plainFileSync (never both)
//   Level 2: DocumentWorkspace._stateSync
//   Level 3 (lock-free / outside all locks): ProtectedSession.Locked/HasDraft/CommitEpoch/IsLockRequested,
//            ProtectedSession.Lock/Dispose, Model.PropertyChanged, WPF Dispatcher, Changed/SessionLocked events.
public sealed class DocumentWorkspace : IDisposable, IAttachmentLedgerCoordinator
{
    private readonly Func<bool> _newestFirst;
    private readonly Func<IReadOnlyList<string>>? _activeCurrencyCodes;
    private readonly Func<TimeSpan>? _autoLockTimeout;
    private readonly Action<LockReason>? _onSessionLocked;
    private readonly Action<LockReason>? _beforeInactivityLock;
    private readonly object _plainFileSync = new();
    private readonly object _stateSync = new();

    private MonetaFile? _file;
    private ProtectedSession? _session;
    private string? _protectedPath;
    private FinancialDocument? _savedSnapshot;
    private long _sessionGeneration;
    private long _plainCommitEpoch;
    private int _lastSaveState = (int)SaveState.NotStarted;
    private readonly List<StagedAttachmentEdit> _pendingAttachments = [];
    private Dictionary<Guid, int> _committedAttachmentCounts = new();

    public MainViewModel? Model { get; private set; }
    public string? FilePath => _session is not null ? _protectedPath : _file?.FilePath;
    public bool IsProtected => _session is not null;
    public bool IsLocked => _session?.Locked ?? false;
    public bool HasDraft => _session?.HasDraft ?? false;
    public bool InvalidationFailed => _session?.InvalidationFailed ?? false;
    public long SessionGeneration => Interlocked.Read(ref _sessionGeneration);
    public long CommitEpoch => _session?.CommitEpoch ?? Interlocked.Read(ref _plainCommitEpoch);
    public SaveState LastSaveState => (SaveState)Volatile.Read(ref _lastSaveState);
    internal FinancialDocument? SavedSnapshot { get { lock (_stateSync) return IsLocked ? null : _savedSnapshot; } }
    public bool CanSave => !IsLocked && Model is { IsDemo: false };
    public bool HasPendingAttachments { get { lock (_stateSync) return _pendingAttachments.Count > 0; } }
    public bool HasUnsavedChanges { get { lock (_stateSync) return CanSave && (FilePath is null || Model!.IsDirty || _pendingAttachments.Count > 0); } }
    public bool CanBackup => !IsLocked && FilePath is not null && CanSave;
    public IReadOnlyList<StagedAttachmentEdit> PendingAttachments { get { lock (_stateSync) return _pendingAttachments.ToArray(); } }
    public event EventHandler? Changed;
    public event EventHandler<LockReason>? SessionLocked;

    public DocumentWorkspace() : this(() => false) { }

    internal DocumentWorkspace(
        Func<bool> newestFirst,
        Func<IReadOnlyList<string>>? activeCurrencyCodes = null,
        Func<TimeSpan>? autoLockTimeout = null,
        Action<LockReason>? onSessionLocked = null,
        Action<LockReason>? beforeInactivityLock = null)
    {
        _newestFirst = newestFirst;
        _activeCurrencyCodes = activeCurrencyCodes;
        _autoLockTimeout = autoLockTimeout;
        _onSessionLocked = onSessionLocked;
        _beforeInactivityLock = beforeInactivityLock;
    }

    private TimeSpan CurrentAutoLockTimeout()
    {
        var configured = _autoLockTimeout?.Invoke() ?? TimeSpan.FromMinutes(10);
        // ProtectedSession requires (0, 1 day]. Map disabled (TimeSpan.Zero) to the maximum 24h ceiling;
        // Windows session lock and suspend remain enforced unconditionally.
        if (configured <= TimeSpan.Zero || configured > TimeSpan.FromDays(1))
            return TimeSpan.FromDays(1);
        return configured;
    }

    public void ApplyAutoLockTimeout() => _session?.UpdateTimeout(CurrentAutoLockTimeout());

    public string? DisclosureWarning(Disclosure destination)
    {
        if (!IsProtected) return null;
        if (IsLocked) return L.Get("Security.Export");
        try { return WithFile((file, _) => file.DisclosureWarning(destination)); }
        catch (DocumentException) { return L.Get("Security.Export"); }
    }

    public T WithFile<T>(Func<MonetaFile, CancellationToken, T> action, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(action);
        ProtectedSession? session;
        MonetaFile? plain;
        lock (_stateSync)
        {
            session = _session;
            plain = _file;
        }
        if (session is not null)
        {
            T result = default!;
            session.Use((file, sessionToken) =>
            {
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(sessionToken, token);
                linked.Token.ThrowIfCancellationRequested();
                result = action(file, linked.Token);
            });
            return result;
        }
        if (plain is not null)
        {
            lock (_plainFileSync)
            {
                lock (_stateSync)
                {
                    if (!ReferenceEquals(_file, plain))
                        throw new DocumentException(DocumentError.Locked, L.Get("Security.Authentication"));
                }
                token.ThrowIfCancellationRequested();
                return action(plain, token);
            }
        }
        throw new DocumentException(DocumentError.Locked, L.Get("Security.Authentication"));
    }

    public T WithReader<T>(Func<DocumentReader, CancellationToken, T> action, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(action);
        ProtectedSession? session;
        MonetaFile? plain;
        lock (_stateSync)
        {
            session = _session;
            plain = _file;
        }
        if (session is not null)
        {
            T result = default!;
            session.Use((file, sessionToken) =>
            {
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(sessionToken, token);
                linked.Token.ThrowIfCancellationRequested();
                result = action(file.Reader, linked.Token);
            });
            return result;
        }
        if (plain is not null)
            return action(plain.Reader, token);
        throw new DocumentException(DocumentError.Locked, L.Get("Security.Authentication"));
    }

    public Task<BankImportPreview> PreviewBankImportAsync(BankImportStatement statement,
        IReadOnlyList<BankImportDestination> mapping, CancellationToken token)
    {
        var model = Model ?? throw new InvalidOperationException(L.Get("BankImport.Unavailable"));
        var accounts = model.AccountsForBankImport(mapping);
        var pending = model.PendingChanges.ToArray();
        var document = model.CaptureDocument();
        var saved = SavedSnapshot;
        var hasFile = FilePath is not null && saved is not null;
        return Task.Run(() =>
        {
            if (!hasFile) return BankImportPlanner.Preview(statement, mapping, accounts, pending, null, token, document);
            return WithReader((reader, ct) =>
            {
                var ledger = MonetaFile.ImportLedger(reader, saved!);
                return BankImportPlanner.Preview(statement, mapping, accounts, pending, ledger, ct, document);
            }, token);
        }, token);
    }

    public int StageBankImport(BankImportPreview preview, IReadOnlySet<Guid> selected)
    {
        var model = Model ?? throw new InvalidOperationException(L.Get("BankImport.Unavailable"));
        var saved = SavedSnapshot;
        if (FilePath is null || saved is null) return model.StageBankImport(preview, selected, null);
        return WithReader((reader, _) => model.StageBankImport(preview, selected, MonetaFile.ImportLedger(reader, saved)));
    }

    public async Task<int> StageBankImportAsync(BankImportPreview preview, IReadOnlySet<Guid> selected, CancellationToken token)
    {
        var model = Model ?? throw new InvalidOperationException(L.Get("BankImport.Unavailable"));
        var saved = SavedSnapshot;
        if (FilePath is null || saved is null) return model.StageBankImport(preview, selected, null);

        var eligible = preview.Rows.Where(row => row.Source.Draft is not null && row.Destination is not null).ToArray();
        if (eligible.Length == 0)
            return model.StageBankImport(preview, selected, null);

        var ids = eligible.Select(row => row.Id).ToArray();
        var accountIds = eligible.Select(row => row.Destination!.Id).ToHashSet();
        var min = eligible.Min(row => row.Source.Draft!.Date);
        var max = eligible.Max(row => row.Source.Draft!.Date);

        // Preload committed SQLite candidates off the WPF Dispatcher, then stage MVVM drafts on the UI thread.
        var preloaded = await Task.Run(() =>
            WithReader((reader, ct) => MonetaFile.ImportLedger(reader, saved).ReadImportCandidates(ids, accountIds, min, max, ct), token),
            token);
        token.ThrowIfCancellationRequested();
        var ledger = new PreloadedImportLedger(preloaded, ids, accountIds, min, max,
            (reqIds, reqAccounts, reqFrom, reqThrough, ct) =>
                WithReader((reader, innerCt) => MonetaFile.ImportLedger(reader, saved).ReadImportCandidates(reqIds, reqAccounts, reqFrom, reqThrough, innerCt), ct));
        return model.StageBankImport(preview, selected, ledger);
    }

    private sealed class PreloadedImportLedger(
        IReadOnlyList<Transaction> rows,
        Guid[] expectedIds,
        HashSet<Guid> expectedAccounts,
        DateOnly expectedFrom,
        DateOnly expectedThrough,
        Func<IReadOnlyCollection<Guid>, IReadOnlySet<Guid>, DateOnly, DateOnly, CancellationToken, IReadOnlyList<Transaction>> fallback) : IBankImportLedger
    {
        private readonly HashSet<Guid> _idSet = [.. expectedIds];

        public IReadOnlyList<Transaction> ReadImportCandidates(IReadOnlyCollection<Guid> ids, IReadOnlySet<Guid> accountIds,
            DateOnly from, DateOnly through, CancellationToken token)
        {
            if (from >= expectedFrom && through <= expectedThrough &&
                accountIds.All(expectedAccounts.Contains) &&
                ids.All(_idSet.Contains))
                return rows;
            return fallback(ids, accountIds, from, through, token);
        }
    }

    public async Task<BalanceInput[]> ReadBalancesAsync(DateOnly today, CancellationToken token)
    {
        var model = Model ?? throw new InvalidOperationException();
        var balances = model.Accounts.Select(row => new BalanceInput(row.Account, row.Balance)).ToArray();
        var pending = model.PendingChanges.Select(change => change.Value).ToArray();
        var demo = model.DemoTransactions.ToArray();
        var pendingIds = pending.Select(row => row.Id).ToHashSet();
        var saved = SavedSnapshot;
        var future = FilePath is not null && saved is not null
            ? await Task.Run(() => WithReader((reader, ct) =>
                MonetaFile.ReadFutureAmounts(reader, saved, today, pendingIds, ct), token), token)
            : new Dictionary<Guid, decimal>();
        foreach (var row in pending.Concat(demo).Where(row => !row.IsDeleted && row.Date > today))
            future[row.AccountId] = checked(future.GetValueOrDefault(row.AccountId) + FinancialRules.SignedAmount(row));
        return balances.Select(row => row with { Future = future.GetValueOrDefault(row.Account.Id) }).ToArray();
    }

    public void New(string name) => ReplacePlain(new MainViewModel(FinancialDocument.New(name), newestFirst: _newestFirst()), null);

    public void NewProtected(string name, string path, ReadOnlySpan<char> password)
    {
        // Protected documents always start with an independent BackupFamilyId != DocumentId.
        var document = FinancialDocument.New(name) with { BackupFamilyId = Guid.NewGuid() };
        var opened = MonetaFile.CreateProtected(path, document, password);
        AttachProtected(opened);
    }

    public void OpenDemo() => ReplacePlain(new MainViewModel(DemoData.Create(), newestFirst: _newestFirst()), null);

    public void Close()
    {
        if (_session is { HasDraft: true } session)
            throw new InvalidOperationException(L.Get("Security.Recovery"));
        ReplacePlain(null, null);
    }

    public void Open(string path)
    {
        if (!IsProtected && _file is not null && string.Equals(Path.GetFullPath(path), _file.FilePath, StringComparison.OrdinalIgnoreCase)) return;
        var candidate = MonetaFile.Open(path);
        try { ReplacePlain(CreateModel(candidate, candidate.Snapshot), candidate); }
        catch { candidate.Dispose(); throw; }
    }

    public void OpenProtected(string path, ReadOnlySpan<char> password)
    {
        var full = Path.GetFullPath(path);
        if (IsProtected && !IsLocked && string.Equals(full, _protectedPath, StringComparison.OrdinalIgnoreCase)) return;
        var candidate = MonetaFile.OpenProtected(full, password);
        AttachProtected(candidate);
    }

    private void AttachProtected(MonetaFile candidate)
    {
        var snapshot = candidate.Snapshot;
        var path = candidate.FilePath;
        var counts = candidate.CountAttachmentsByTransaction();
        ProtectedSession? session = null;
        try
        {
            session = new ProtectedSession(candidate, CurrentAutoLockTimeout(), HandleSessionInvalidated, beforeInactivityLock: _beforeInactivityLock);
            var proxy = new SessionLedgerProxy(session);
            var model = new MainViewModel(snapshot, proxy, _newestFirst());
            model.SelectedAccount ??= model.VisibleAccounts.FirstOrDefault();
            ReplaceProtected(model, session, path, snapshot, counts);
            session = null;
        }
        catch
        {
            if (session is not null) session.Dispose();
            else candidate.Dispose();
            throw;
        }
    }

    private void HandleSessionInvalidated(LockReason reason)
    {
        Interlocked.Increment(ref _sessionGeneration);
        ClearViewStateAfterLock();
        _onSessionLocked?.Invoke(reason);
        SessionLocked?.Invoke(this, reason);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void NotifyActivity()
    {
        if (_session is { Locked: false } session)
        {
            try { session.Activity(); }
            catch (DocumentException) { }
        }
    }

    public void Lock(LockReason reason = LockReason.Manual)
    {
        if (_session is not { } session) return;
        Interlocked.Increment(ref _sessionGeneration);
        session.Lock(reason);
        // Clear any unsealed plaintext references from the workspace model once session lock finishes.
        ClearViewStateAfterLock();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void ClearViewStateAfterLock()
    {
        MainViewModel? oldModel;
        lock (_stateSync)
        {
            ClearPendingAttachmentsLocked();
            _committedAttachmentCounts = new();
            _savedSnapshot = null;
            oldModel = Model;
            Model = null;
        }
        if (oldModel is not null)
        {
            oldModel.PropertyChanged -= ModelChanged;
            oldModel.SetAttachmentCoordinator(null);
            oldModel.DiscardDraftHistoryQuietly();
        }
    }

    public void ConfirmUiCleared() => _session?.ConfirmUiCleared();

    public void StageDraft(DraftSnapshot draft)
    {
        if (_session is not { } session) return;
        var rawBlobs = BuildRawBlobMap(draft);
        var bytes = DraftSnapshot.Serialize(draft, rawBlobs);
        try { session.StageDraft(bytes); }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    public bool StageDraftIfCurrent(DraftSnapshot draft, long expectedCommitEpoch)
    {
        if (_session is not { } session) return false;
        var rawBlobs = BuildRawBlobMap(draft);
        var bytes = DraftSnapshot.Serialize(draft, rawBlobs);
        try { return session.StageDraftIfCurrent(bytes, expectedCommitEpoch); }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    private Dictionary<Guid, byte[]>? BuildRawBlobMap(DraftSnapshot draft)
    {
        if (draft.PendingAttachments.Length == 0) return null;
        Dictionary<Guid, byte[]>? map = null;
        lock (_stateSync)
        {
            foreach (var staged in _pendingAttachments)
            {
                if (staged.Content is { } content)
                {
                    map ??= new Dictionary<Guid, byte[]>();
                    map[staged.Id] = content;
                }
            }
        }
        if (draft.RawAttachmentBlobs is { } extra)
        {
            foreach (var pair in extra)
            {
                map ??= new Dictionary<Guid, byte[]>();
                map.TryAdd(pair.Key, pair.Value);
            }
        }
        return map;
    }

    public DraftSnapshot? ReadDraft()
    {
        if (_session is not { HasDraft: true } session) return null;
        DraftSnapshot? restored = null;
        session.ReadDraft((bytes, _) => restored = DraftSnapshot.Deserialize(bytes));
        return restored;
    }

    public void ConfirmDraftSavedOrDiscarded()
    {
        _session?.ConfirmSavedOrDiscarded();
    }

    public void Unlock(ReadOnlySpan<char> password, Action<DraftSnapshot?>? restoreDraft = null)
    {
        if (_session is not { } session) throw new InvalidOperationException();
        session.Unlock(password);
        FinancialDocument snapshot = null!;
        Dictionary<Guid, int> counts = null!;
        DraftSnapshot? draft = null;
        try
        {
            session.Use((file, _) =>
            {
                snapshot = file.Snapshot;
                counts = file.CountAttachmentsByTransaction();
            });
            if (session.HasDraft)
                session.ReadDraft((bytes, _) => draft = DraftSnapshot.Deserialize(bytes));

            var proxy = new SessionLedgerProxy(session);
            MainViewModel model;
            if (draft is not null)
            {
                if (draft.DocumentId != snapshot.Id || draft.Document.Id != snapshot.Id)
                    throw new DocumentException(DocumentError.Corrupt, L.Get("Security.Authentication"));
                model = new MainViewModel(draft.Document, proxy, _newestFirst());
                RestoreModelFromDraft(model, snapshot, draft);
            }
            else
            {
                model = new MainViewModel(snapshot, proxy, _newestFirst());
            }
            model.SelectedAccount ??= model.VisibleAccounts.FirstOrDefault();

            lock (_stateSync)
            {
                // Never reintroduce plaintext state if a lock raced with unlock completion.
                if (session.Locked || session.IsLockRequested)
                {
                    draft?.ZeroRawBlobs();
                    model.DiscardDraftHistory();
                    throw new DocumentException(DocumentError.Locked, L.Get("Security.Authentication"));
                }
                _savedSnapshot = snapshot;
                _committedAttachmentCounts = counts;
                ClearPendingAttachmentsLocked();
                if (draft is not null)
                {
                    foreach (var edit in draft.PendingAttachments)
                        _pendingAttachments.Add(draft.MaterializeAttachmentEdit(edit));
                }
                Model = model;
                model.SetAttachmentCoordinator(this);
                if (_activeCurrencyCodes is not null) model.SetActiveCurrencies(_activeCurrencyCodes());
                model.PropertyChanged += ModelChanged;
                Interlocked.Increment(ref _sessionGeneration);
            }
        }
        catch
        {
            draft?.ZeroRawBlobs();
            throw;
        }
        restoreDraft?.Invoke(draft);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private static void RestoreModelFromDraft(MainViewModel model, FinancialDocument saved, DraftSnapshot draft)
    {
        model.RestoreDraftState(
            saved,
            draft.Document,
            draft.PendingChanges,
            draft.PendingReconciliations,
            draft.PendingTransfers,
            draft.Selection.SelectedAccountId,
            draft.Selection.SelectedTransactionId,
            draft.Selection.PageOffset,
            draft.HistoryJson);
    }

    public DraftSnapshot? CaptureCurrentDraft(QuickEntryDraftState? quickEntry, Guid? selectedTransactionId, int pageOffset) =>
        CaptureCurrentDraft(quickEntry, selectedTransactionId, pageOffset, modals: null);

    public DraftSnapshot? CaptureCurrentDraft(QuickEntryDraftState? quickEntry, Guid? selectedTransactionId, int pageOffset,
        ModalDraftState[]? modals)
    {
        lock (_stateSync)
        {
            if (Model is not { IsDemo: false } model || _savedSnapshot is not { } saved) return null;
            var hasAnything = model.IsDirty || _pendingAttachments.Count > 0 || quickEntry is not null || (modals is { Length: > 0 });
            if (!hasAnything) return null;
            return new DraftSnapshot(
                DraftSnapshot.CurrentVersion,
                saved.Id,
                model.CaptureDocument(),
                model.PendingChanges.ToArray(),
                model.PendingReconciliations,
                model.PendingTransfers.ToArray(),
                _pendingAttachments.Select(SerializedAttachmentEdit.From).ToArray(),
                quickEntry,
                new DraftSelectionState(model.SelectedAccountId, selectedTransactionId, pageOffset),
                model.CaptureDraftHistoryJson(),
                modals is { Length: > 0 } ? modals : null);
        }
    }

    public bool StageDraftBytesIfCurrent(ReadOnlySpan<byte> payload, long expectedCommitEpoch)
    {
        if (_session is not { } session) return false;
        return session.StageDraftIfCurrent(payload, expectedCommitEpoch);
    }

    internal (byte[]? Payload, long CommitEpoch) CaptureSerializedDraftWithEpoch(
        QuickEntryDraftState? quickEntry, Guid? selectedTransactionId, int pageOffset, ModalDraftState[]? modals = null)
    {
        lock (_stateSync)
        {
            var epoch = CommitEpoch;
            var draft = CaptureCurrentDraft(quickEntry, selectedTransactionId, pageOffset, modals);
            if (draft is null) return (null, epoch);
            var rawBlobs = BuildRawBlobMap(draft);
            var bytes = DraftSnapshot.Serialize(draft, rawBlobs);
            return (bytes, epoch);
        }
    }

    public void OpenMigratedCopy(string source, string destination)
    {
        var target = Path.GetFullPath(destination);
        var recovery = Path.Combine(Path.GetDirectoryName(target)!, Path.GetFileNameWithoutExtension(target) + ".avant-migration.moneta");
        var candidate = MonetaBackup.Migrate(source, target, recovery);
        try { ReplacePlain(CreateModel(candidate, candidate.Snapshot), candidate); }
        catch { candidate.Dispose(); throw; }
    }

    public void OpenMigratedProtectedCopy(string source, string destination, ReadOnlySpan<char> password)
    {
        var target = Path.GetFullPath(destination);
        var recovery = Path.Combine(Path.GetDirectoryName(target)!, Path.GetFileNameWithoutExtension(target) + ".avant-migration.moneta");
        AttachProtected(MonetaFile.MigrateProtectedCopy(source, target, recovery, password));
    }

    public InPlaceMigrationResult OpenMigratedInPlace(
        string source,
        BackupPolicy policy,
        Action<MigrationStep>? progress = null,
        CancellationToken cancellation = default,
        TimeProvider? clock = null)
    {
        var result = InPlaceMigration.MigratePlainInPlace(source, policy, progress, cancellation, clock);
        var candidate = result.OpenedDocument;
        try
        {
            ReplacePlain(CreateModel(candidate, candidate.Snapshot), candidate);
            return result;
        }
        catch
        {
            candidate.Dispose();
            throw;
        }
    }

    public InPlaceMigrationResult OpenMigratedProtectedInPlace(
        string source,
        ReadOnlySpan<char> password,
        BackupPolicy policy,
        Action<MigrationStep>? progress = null,
        CancellationToken cancellation = default,
        TimeProvider? clock = null)
    {
        var result = InPlaceMigration.MigrateProtectedInPlace(source, password, policy, progress, cancellation, clock);
        AttachProtected(result.OpenedDocument);
        return result;
    }

    public void ProtectCurrentCopy(string destination, ReadOnlySpan<char> password)
    {
        var source = FilePath ?? throw new InvalidOperationException();
        if (IsProtected) throw new InvalidOperationException(L.Get("Security.ProtectionAlreadyActive"));
        if (HasUnsavedChanges) throw new InvalidOperationException(L.Get("DocumentWorkspace.SaveTheChangesBeforeSavingTheDocument"));
        // Close the plain file before calling ProtectCopy as required by M42.
        ReplacePlain(null, null);
        try
        {
            var opened = MonetaFile.ProtectCopy(source, destination, password);
            AttachProtected(opened);
        }
        catch
        {
            try { Open(source); } catch { }
            throw;
        }
    }

    public void ChangePassword(string path, ReadOnlySpan<char> currentPassword, ReadOnlySpan<char> newPassword)
    {
        var fullPath = Path.GetFullPath(path);
        var isCurrent = IsProtected && string.Equals(fullPath, _protectedPath, StringComparison.OrdinalIgnoreCase);
        if (isCurrent)
        {
            if (HasUnsavedChanges || HasDraft)
                throw new InvalidOperationException(L.Get("DocumentWorkspace.SaveTheChangesBeforeSavingTheDocument"));
            // Verify the current password and validate replacement BEFORE closing the active session,
            // so a typo or weak password leaves the open workspace untouched.
            MonetaFile.ValidatePasswordStrength(newPassword);
            if (currentPassword.SequenceEqual(newPassword))
                throw new DocumentException(DocumentError.InvalidPassword, L.Get("Security.Password"));
            var pwd = currentPassword.ToArray();
            try
            {
                WithFile((file, _) => { file.VerifyPassword(pwd); return true; });
            }
            finally { PasswordPolicy.ZeroChars(pwd); }
            ReplacePlain(null, null);
        }
        try
        {
            MonetaFile.ChangePassword(fullPath, currentPassword, newPassword);
        }
        catch
        {
            if (isCurrent)
            {
                try { OpenProtected(fullPath, currentPassword); } catch { }
            }
            throw;
        }
        if (isCurrent)
        {
            var reopened = MonetaFile.OpenProtected(fullPath, newPassword);
            AttachProtected(reopened);
        }
    }

    public void RemoveProtectionCopy(string source, string destination, ReadOnlySpan<char> password)
    {
        var fullSource = Path.GetFullPath(source);
        var isCurrent = IsProtected && string.Equals(fullSource, _protectedPath, StringComparison.OrdinalIgnoreCase);
        if (isCurrent)
        {
            if (HasUnsavedChanges || HasDraft)
                throw new InvalidOperationException(L.Get("DocumentWorkspace.SaveTheChangesBeforeSavingTheDocument"));
            // Validate destination path and verify current password BEFORE closing the active session.
            MonetaFile.ValidateNewFilePath(destination);
            var pwd = password.ToArray();
            try
            {
                WithFile((file, _) => { file.VerifyPassword(pwd); return true; });
            }
            finally { PasswordPolicy.ZeroChars(pwd); }
            ReplacePlain(null, null);
        }
        try
        {
            var plain = MonetaFile.RemoveProtectionCopy(fullSource, destination, password);
            try { ReplacePlain(CreateModel(plain, plain.Snapshot), plain); }
            catch { plain.Dispose(); throw; }
        }
        catch
        {
            if (isCurrent)
            {
                try { OpenProtected(fullSource, password); } catch { }
            }
            throw;
        }
    }

    public void Save(string? newPath = null, char[]? newPassword = null) =>
        _ = SaveWithOutcome(newPath, newPassword);

    public SaveOutcome SaveWithOutcome(string? newPath = null, char[]? newPassword = null)
    {
        MainViewModel model;
        FinancialDocument snapshot;
        TransactionChange[] pendingChanges;
        ReconciliationBatch pendingReconciliations;
        TransferChange[] pendingTransfers;
        AttachmentEdit[] attachmentEdits;
        ProtectedSession? session;
        MonetaFile? plainFile;
        string? protectedPath;

        bool canSkipUnchanged;

        lock (_stateSync)
        {
            if (IsLocked)
            {
                Volatile.Write(ref _lastSaveState, (int)SaveState.NotStarted);
                throw new DocumentException(DocumentError.Locked, L.Get("Security.Authentication"));
            }
            if (Model is not { IsDemo: false } currentModel)
            {
                Volatile.Write(ref _lastSaveState, (int)SaveState.NotStarted);
                throw new InvalidOperationException(L.Get("DocumentWorkspace.TheDemoModeCannotBeSavedCreateA"));
            }
            model = currentModel;
            session = _session;
            plainFile = _file;
            protectedPath = _protectedPath;
            snapshot = model.CaptureDocument();
            pendingChanges = model.PendingChanges.ToArray();
            pendingReconciliations = model.PendingReconciliations;
            pendingTransfers = model.PendingTransfers.ToArray();
            attachmentEdits = _pendingAttachments.Select(e => e.ToStorageEdit()).ToArray();
            canSkipUnchanged = newPath is null
                && (session is not null || plainFile is not null)
                && _savedSnapshot is not null
                && !model.IsDirty
                && pendingChanges.Length == 0
                && pendingReconciliations.IsEmpty
                && pendingTransfers.Length == 0
                && attachmentEdits.Length == 0
                && !HasDraft
                && snapshot.SelectedAccountId == _savedSnapshot.SelectedAccountId;
        }

        if (canSkipUnchanged)
        {
            Volatile.Write(ref _lastSaveState, (int)SaveState.InProgress);
            try
            {
                if (session is not null)
                {
                    var lockObserved = session.UseCommit((file, _, _) => file.VerifyCommittedUnmodified());
                    var state = lockObserved || session.IsLockRequested ? SaveState.CommittedThenLocked : SaveState.Committed;
                    Volatile.Write(ref _lastSaveState, (int)state);
                    Changed?.Invoke(this, EventArgs.Empty);
                    return new SaveOutcome(state, IsNewCopy: false, SavedPath: protectedPath, HadChanges: false);
                }
                if (plainFile is not null)
                {
                    string unchangedPath;
                    lock (_plainFileSync)
                    {
                        plainFile.Save(snapshot, pendingChanges, pendingReconciliations, pendingTransfers, attachmentEdits);
                        unchangedPath = plainFile.FilePath;
                    }
                    Volatile.Write(ref _lastSaveState, (int)SaveState.Committed);
                    Changed?.Invoke(this, EventArgs.Empty);
                    return new SaveOutcome(SaveState.Committed, IsNewCopy: false, SavedPath: unchangedPath, HadChanges: false);
                }
            }
            catch
            {
                Volatile.Write(ref _lastSaveState, (int)SaveState.Failed);
                throw;
            }
        }

        var committed = false;
        Volatile.Write(ref _lastSaveState, (int)SaveState.InProgress);
        try
        {
            if (session is not null)
            {
                if (newPath is not null)
                {
                    if (newPassword is null)
                        throw new DocumentException(DocumentError.ProtectionRequired, L.Get("Security.Export"));
                    var targetPath = Path.GetFullPath(newPath);
                    MonetaFile? copy = null;
                    bool lockRequested;
                    try
                    {
                        lockRequested = session.UseCommit((file, markCommitted, _) =>
                        {
                            copy = file.SaveProtectedAs(targetPath, newPassword, snapshot, pendingChanges,
                                pendingReconciliations, pendingTransfers, attachmentEdits);
                            if (copy is not null)
                            {
                                committed = true;
                                if (!session.IsLockRequested)
                                {
                                    // Only clear the original session's draft when switching to the new copy.
                                    markCommitted();
                                }
                            }
                        });
                    }
                    catch
                    {
                        copy?.Dispose();
                        throw;
                    }

                    if (copy is not null)
                    {
                        if (lockRequested || session.IsLockRequested)
                        {
                            // Keep the original session locked with its draft intact; never leak `copy` or re-open UI.
                            copy.Dispose();
                            Volatile.Write(ref _lastSaveState, (int)SaveState.CommittedThenLocked);
                            Changed?.Invoke(this, EventArgs.Empty);
                            return new SaveOutcome(SaveState.CommittedThenLocked, IsNewCopy: true, SavedPath: targetPath);
                        }
                        try
                        {
                            AttachProtected(copy);
                        }
                        catch
                        {
                            copy.Dispose();
                            throw;
                        }
                        Volatile.Write(ref _lastSaveState, (int)SaveState.Committed);
                        return new SaveOutcome(SaveState.Committed, IsNewCopy: true, SavedPath: targetPath);
                    }
                    Volatile.Write(ref _lastSaveState, (int)SaveState.Failed);
                    throw new DocumentException(DocumentError.WriteFailed, L.Get("MonetaFile.WriteFailed"));
                }

                FinancialDocument saved = null!;
                Dictionary<Guid, int> counts = null!;
                var lockedAfterCommit = false;
                var lockObserved = session.UseCommit((file, markCommitted, _) =>
                {
                    file.Save(snapshot, pendingChanges, pendingReconciliations, pendingTransfers, attachmentEdits);
                    saved = file.Snapshot;
                    counts = file.CountAttachmentsByTransaction();
                    committed = true;
                    // Clear any obsolete sealed draft and advance CommitEpoch immediately inside session.sync,
                    // even if a concurrent lock request arrived while the write was executing.
                    markCommitted();

                    lock (_stateSync)
                    {
                        lockedAfterCommit = session.IsLockRequested;
                        if (!lockedAfterCommit && ReferenceEquals(_session, session) && ReferenceEquals(Model, model))
                        {
                            _savedSnapshot = saved;
                            _committedAttachmentCounts = counts;
                            ClearPendingAttachmentsLocked();
                            model.SetLedgerSource(new SessionLedgerProxy(session));
                            model.AcceptSaved(saved);
                        }
                        else
                        {
                            // Lock is in progress: never reintroduce _savedSnapshot, _committedAttachmentCounts, or Model.
                            ClearPendingAttachmentsLocked();
                        }
                    }
                });

                if (lockObserved || lockedAfterCommit)
                {
                    Volatile.Write(ref _lastSaveState, (int)SaveState.CommittedThenLocked);
                    Changed?.Invoke(this, EventArgs.Empty);
                    return new SaveOutcome(SaveState.CommittedThenLocked, IsNewCopy: false, SavedPath: protectedPath);
                }

                Volatile.Write(ref _lastSaveState, (int)SaveState.Committed);
                Changed?.Invoke(this, EventArgs.Empty);
                return new SaveOutcome(SaveState.Committed, IsNewCopy: false, SavedPath: protectedPath);
            }

            if (plainFile is null || newPath is not null)
            {
                ArgumentException.ThrowIfNullOrWhiteSpace(newPath);
                var targetPath = Path.GetFullPath(newPath);
                MonetaFile? candidate = null;
                var candidateIsProtected = false;
                FinancialDocument? savedPlainSnapshot = null;
                Dictionary<Guid, int>? savedPlainCounts = null;
                string? savedPlainPath = null;
                try
                {
                    lock (_plainFileSync)
                    {
                        candidate = plainFile is null
                            ? (newPassword is not null
                                ? MonetaFile.CreateProtected(targetPath, snapshot, newPassword, pendingChanges, pendingTransfers, attachmentEdits)
                                : MonetaFile.Create(targetPath, snapshot, pendingChanges, pendingTransfers, attachmentEdits))
                            : (newPassword is not null
                                ? plainFile.SaveProtectedAs(targetPath, newPassword, snapshot, pendingChanges, pendingReconciliations,
                                    pendingTransfers, attachmentEdits)
                                : MonetaBackup.SaveAs(plainFile, targetPath, snapshot, pendingChanges, pendingReconciliations,
                                    pendingTransfers, attachmentEdits));
                        committed = true;
                        candidateIsProtected = candidate.IsProtected;
                        if (candidateIsProtected)
                        {
                            lock (_stateSync)
                            {
                                _file = null;
                                ClearPendingAttachmentsLocked();
                            }
                            plainFile?.Dispose();
                        }
                        else
                        {
                            plainFile?.Dispose();
                            savedPlainSnapshot = candidate.Snapshot;
                            savedPlainCounts = candidate.CountAttachmentsByTransaction();
                            savedPlainPath = candidate.FilePath;
                            lock (_stateSync)
                            {
                                _file = candidate;
                                Interlocked.Increment(ref _plainCommitEpoch);
                                _savedSnapshot = savedPlainSnapshot;
                                _committedAttachmentCounts = savedPlainCounts;
                                ClearPendingAttachmentsLocked();
                                model.SetLedgerSource(new PlainLedgerProxy(candidate, _plainFileSync));
                                model.AcceptSaved(savedPlainSnapshot);
                            }
                            candidate = null;
                        }
                    }

                    if (candidateIsProtected)
                    {
                        var protectedCandidate = candidate!;
                        candidate = null;
                        try
                        {
                            AttachProtected(protectedCandidate);
                        }
                        catch
                        {
                            protectedCandidate.Dispose();
                            throw;
                        }
                        Volatile.Write(ref _lastSaveState, (int)SaveState.Committed);
                        return new SaveOutcome(SaveState.Committed, IsNewCopy: true, SavedPath: targetPath);
                    }
                }
                catch
                {
                    candidate?.Dispose();
                    throw;
                }

                Volatile.Write(ref _lastSaveState, (int)SaveState.Committed);
                Changed?.Invoke(this, EventArgs.Empty);
                return new SaveOutcome(SaveState.Committed, IsNewCopy: true, SavedPath: savedPlainPath);
            }
            else
            {
                string savedPlainPath;
                lock (_plainFileSync)
                {
                    plainFile.Save(snapshot, pendingChanges, pendingReconciliations, pendingTransfers, attachmentEdits);
                    committed = true;
                    var savedSnapshot = plainFile.Snapshot;
                    var counts = plainFile.CountAttachmentsByTransaction();
                    savedPlainPath = plainFile.FilePath;
                    lock (_stateSync)
                    {
                        Interlocked.Increment(ref _plainCommitEpoch);
                        _savedSnapshot = savedSnapshot;
                        _committedAttachmentCounts = counts;
                        ClearPendingAttachmentsLocked();
                        model.SetLedgerSource(new PlainLedgerProxy(plainFile, _plainFileSync));
                        model.AcceptSaved(savedSnapshot);
                    }
                }
                Volatile.Write(ref _lastSaveState, (int)SaveState.Committed);
                Changed?.Invoke(this, EventArgs.Empty);
                return new SaveOutcome(SaveState.Committed, IsNewCopy: false, SavedPath: savedPlainPath);
            }
        }
        catch
        {
            if (!committed)
                Volatile.Write(ref _lastSaveState, (int)SaveState.Failed);
            throw;
        }
        finally
        {
            foreach (var edit in attachmentEdits)
                if (edit is AttachmentEdit.Add add) add.Content.Dispose();
        }
    }

    public BackupResult Backup(string destination)
    {
        if (IsProtected) throw new DocumentException(DocumentError.ProtectionRequired, L.Get("Security.Export"));
        if (_file is null || HasUnsavedChanges)
            throw new InvalidOperationException(L.Get("DocumentWorkspace.SaveTheChangesBeforeSavingTheDocument"));
        return MonetaBackup.Create(_file, destination);
    }

    public ProtectedVersion BackupProtected(string destination, CancellationToken token = default)
    {
        if (!IsProtected || HasUnsavedChanges)
            throw new InvalidOperationException(L.Get("DocumentWorkspace.SaveTheChangesBeforeSavingTheDocument"));
        return WithFile((file, ct) => file.BackupProtected(destination, ct), token);
    }

    public ProtectedBackupResult RunProtectedBackup(BackupLibrary library, BackupPolicy policy, BackupKind kind, CancellationToken token = default) =>
        WithFile((file, ct) => library.RunProtected(policy, kind, file, ct), token);

    public (IReadOnlyList<ProtectedVersion> Versions, int Unverified) GetProtectedHistory(BackupLibrary library, BackupPolicy policy, CancellationToken token = default) =>
        WithFile((file, ct) =>
        {
            var versions = library.ProtectedHistory(policy, file, out var unverified, ct);
            return (versions, unverified);
        }, token);

    public IReadOnlyList<ProtectedHistoryEntry> GetProtectedHistoryDetailed(BackupLibrary library, BackupPolicy policy, CancellationToken token = default) =>
        WithFile((file, ct) => library.ProtectedHistoryDetailed(policy, file, ct), token);

    public IReadOnlyList<PreMigrationBackupEntry> ListPreMigrationBackups(BackupLibrary library, BackupPolicy policy, CancellationToken token = default) =>
        WithFile((file, ct) =>
        {
            var appliedUtc = file.ReadMigrationAppliedUtc(file.Snapshot.SchemaVersion);
            return file.IsProtected
                ? library.ListProtectedPreMigrationBackups(policy, file, appliedUtc, cancellation: ct)
                : library.ListPlainPreMigrationBackups(policy, file.Snapshot, file.FilePath, appliedUtc, cancellation: ct);
        }, token);

    public void DeletePreMigrationBackup(BackupLibrary library, BackupPolicy policy, Guid migrationId, bool userConfirmed, CancellationToken token = default) =>
        WithFile((file, ct) =>
        {
            var appliedUtc = file.ReadMigrationAppliedUtc(file.Snapshot.SchemaVersion);
            if (file.IsProtected)
                library.DeleteProtectedPreMigrationBackup(policy, file, migrationId, userConfirmed, appliedUtc, cancellation: ct);
            else
                library.DeletePlainPreMigrationBackup(policy, file.Snapshot, file.FilePath, migrationId, userConfirmed, appliedUtc, cancellation: ct);
            return true;
        }, token);

    public static void Restore(string source, string destination)
    {
        using var restored = MonetaBackup.Restore(source, destination);
    }

    public static ProtectedVersion InspectProtectedBackup(string source, ReadOnlySpan<char> password) =>
        MonetaFile.InspectProtectedBackup(source, password);

    public static void RestoreProtected(string source, string destination, ReadOnlySpan<char> password, ProtectedVersion? expected = null)
    {
        using var restored = MonetaFile.RestoreProtected(source, destination, password, expected);
    }

    // ---- Attachment staging & capacity helpers ----

    public StorageUsage GetStorageUsage() => FilePath is null
        ? new StorageUsage(0, MonetaFile.MaxProtectedFileBytes, 0, MonetaFile.MaxAttachments, 0, MonetaFile.MaxAttachmentTotal, IsProtected)
        : WithFile((file, _) => file.GetStorageUsage());

    public AttachmentCapacitySnapshot GetAttachmentCapacity()
    {
        StagedAttachmentEdit[] pendingSnapshot;
        bool hasPath;
        bool isProtected;
        lock (_stateSync)
        {
            pendingSnapshot = _pendingAttachments.ToArray();
            hasPath = FilePath is not null;
            isProtected = _session is not null;
        }
        if (!hasPath)
            return AttachmentCapacity.Compute(
                new StorageUsage(0, MonetaFile.MaxProtectedFileBytes, 0, MonetaFile.MaxAttachments, 0, MonetaFile.MaxAttachmentTotal, isProtected),
                pendingSnapshot);
        return WithFile((file, _) =>
        {
            var usage = file.GetStorageUsage();
            var committed = file.ListAllAttachments().ToDictionary(a => a.Id);
            return AttachmentCapacity.Compute(usage, pendingSnapshot, committed);
        });
    }

    public int GetAttachmentCount(Guid transactionId)
    {
        lock (_stateSync)
        {
            var count = _committedAttachmentCounts.GetValueOrDefault(transactionId);
            foreach (var edit in _pendingAttachments)
            {
                if (edit.Kind == StagedAttachmentKind.Add && edit.TransactionId == transactionId) count++;
                else if (edit.Kind == StagedAttachmentKind.Remove && edit.TransactionId == transactionId) count--;
                else if (edit.Kind == StagedAttachmentKind.Move)
                {
                    if (edit.TransactionId == transactionId) count--;
                    if (edit.DestinationTransactionId == transactionId) count++;
                }
            }
            return Math.Max(0, count);
        }
    }

    public IReadOnlyList<AttachmentViewItem> GetAttachmentsForTransaction(Guid transactionId)
    {
        var list = new List<AttachmentViewItem>();
        StagedAttachmentEdit[] pendingSnapshot;
        bool hasFile;
        lock (_stateSync)
        {
            pendingSnapshot = _pendingAttachments.ToArray();
            hasFile = FilePath is not null && !IsLocked;
        }
        var incomingMovedIds = pendingSnapshot
            .Where(e => e.Kind == StagedAttachmentKind.Move && e.DestinationTransactionId == transactionId)
            .ToDictionary(e => e.Id);
        IReadOnlyList<AttachmentInfo> committed = hasFile
            ? WithFile((file, _) => incomingMovedIds.Count == 0
                ? file.ListAttachments(transactionId)
                : file.ListAllAttachments())
            : [];
        var stagedById = pendingSnapshot.ToDictionary(e => e.Id);
        foreach (var info in committed)
        {
            if (stagedById.TryGetValue(info.Id, out var edit))
            {
                if (edit.Kind == StagedAttachmentKind.Move)
                {
                    if (edit.DestinationTransactionId == transactionId)
                        list.Add(new(info.Id, transactionId, edit.Name ?? info.Name, info.Length, info.Sha256, false, edit.Name is not null, false));
                    continue;
                }
                if (info.TransactionId != transactionId) continue;
                if (edit.Kind == StagedAttachmentKind.Remove)
                    list.Add(new(info.Id, info.TransactionId, info.Name, info.Length, info.Sha256, false, false, true));
                else if (edit.Kind == StagedAttachmentKind.Rename)
                    list.Add(new(info.Id, info.TransactionId, edit.Name!, info.Length, info.Sha256, false, true, false));
                else
                    list.Add(new(info.Id, info.TransactionId, info.Name, info.Length, info.Sha256, false, false, false));
            }
            else if (info.TransactionId == transactionId)
            {
                list.Add(new(info.Id, info.TransactionId, info.Name, info.Length, info.Sha256, false, false, false));
            }
        }
        foreach (var edit in pendingSnapshot.Where(e => e.Kind == StagedAttachmentKind.Add && e.TransactionId == transactionId))
            list.Add(new(edit.Id, edit.TransactionId, edit.Name!, edit.ByteLength, edit.Sha256, true, false, false));
        return list.AsReadOnly();
    }

    public void ReassignAttachments(IReadOnlyDictionary<Guid, Guid> mapping)
    {
        if (mapping is null || mapping.Count == 0) return;
        var filtered = mapping.Where(kv => kv.Key != kv.Value).ToDictionary(kv => kv.Key, kv => kv.Value);
        if (filtered.Count == 0) return;

        // Fetch committed attachments for source transactions OUTSIDE _stateSync (strict Level 1 -> Level 2 order).
        Dictionary<Guid, IReadOnlyList<AttachmentInfo>> committedBySource = new();
        bool hasFile;
        lock (_stateSync)
        {
            hasFile = FilePath is not null && !IsLocked &&
                filtered.Keys.Any(fromId => _committedAttachmentCounts.GetValueOrDefault(fromId) > 0);
        }
        if (hasFile)
        {
            WithFile((file, _) =>
            {
                foreach (var fromId in filtered.Keys)
                {
                    var items = file.ListAttachments(fromId);
                    if (items.Count > 0) committedBySource[fromId] = items;
                }
                return true;
            });
        }

        var changed = false;
        lock (_stateSync)
        {
            if (IsLocked) return;
            var touchedIds = new HashSet<Guid>();
            for (var i = _pendingAttachments.Count - 1; i >= 0; i--)
            {
                var edit = _pendingAttachments[i];
                touchedIds.Add(edit.Id);
                switch (edit.Kind)
                {
                    case StagedAttachmentKind.Add when filtered.TryGetValue(edit.TransactionId, out var destAdd):
                        _pendingAttachments[i] = edit with { TransactionId = destAdd };
                        changed = true;
                        break;
                    case StagedAttachmentKind.Rename when filtered.TryGetValue(edit.TransactionId, out var destRen):
                        _pendingAttachments[i] = new StagedAttachmentEdit(edit.Id, StagedAttachmentKind.Move,
                            edit.TransactionId, edit.Name, DestinationTransactionId: destRen);
                        changed = true;
                        break;
                    case StagedAttachmentKind.Move when edit.DestinationTransactionId is { } curDest &&
                        filtered.TryGetValue(curDest, out var nextDest):
                        if (nextDest == edit.TransactionId)
                        {
                            if (edit.Name is not null)
                                _pendingAttachments[i] = new StagedAttachmentEdit(edit.Id, StagedAttachmentKind.Rename, edit.TransactionId, edit.Name);
                            else
                                _pendingAttachments.RemoveAt(i);
                        }
                        else
                        {
                            _pendingAttachments[i] = edit with { DestinationTransactionId = nextDest };
                        }
                        changed = true;
                        break;
                }
            }

            foreach (var (fromId, items) in committedBySource)
            {
                var destId = filtered[fromId];
                foreach (var info in items)
                {
                    if (touchedIds.Contains(info.Id)) continue;
                    _pendingAttachments.Add(new StagedAttachmentEdit(info.Id, StagedAttachmentKind.Move,
                        info.TransactionId, DestinationTransactionId: destId));
                    changed = true;
                }
            }
        }
        if (changed) Changed?.Invoke(this, EventArgs.Empty);
    }

    public AttachmentViewItem StageAttachmentAdd(Guid transactionId, string name, byte[] content)
    {
        var safeName = AttachmentCapacity.SafeFileName(name);
        if (content.Length is < 1 or > MonetaFile.MaxAttachmentBytes)
            throw new DocumentException(DocumentError.SizeLimit, L.Get("Security.Size"));
        var capacity = GetAttachmentCapacity();
        if (capacity.TotalCount + 1 > capacity.MaxCount ||
            capacity.TotalAttachmentBytes + content.Length > capacity.MaxAttachmentBytes ||
            (capacity.IsProtected && capacity.EstimatedFileBytes + content.Length > capacity.MaxFileBytes))
            throw new DocumentException(DocumentError.SizeLimit, L.Get("Security.Size"));

        var edit = new StagedAttachmentEdit(Guid.NewGuid(), StagedAttachmentKind.Add, transactionId, safeName, Content: content);
        lock (_stateSync)
        {
            if (IsLocked)
                throw new DocumentException(DocumentError.Locked, L.Get("Security.Authentication"));
            // For protected folders, guarantee any accepted pending attachment stays sealable in RAM (64 MiB draft v2 ceiling).
            if (_session is not null && Model is { IsDemo: false } model && _savedSnapshot is not null)
            {
                var tentative = new List<StagedAttachmentEdit>(_pendingAttachments.Count + 1);
                tentative.AddRange(_pendingAttachments);
                tentative.Add(edit);
                var dummySnapshot = new DraftSnapshot(
                    DraftSnapshot.CurrentVersion,
                    _savedSnapshot.Id,
                    model.CaptureDocument(),
                    model.PendingChanges.ToArray(),
                    model.PendingReconciliations,
                    model.PendingTransfers.ToArray(),
                    [],
                    null,
                    new DraftSelectionState(model.SelectedAccountId, null, 0),
                    model.CaptureDraftHistoryJson());
                var projectedBytes = DraftSnapshot.MeasureBinarySize(dummySnapshot, tentative);
                if (projectedBytes > DraftSnapshot.MaxDraftBytes)
                    throw new DocumentException(DocumentError.SizeLimit, L.Get("Security.DraftCapacityRefused"));
            }
            _pendingAttachments.Add(edit);
        }
        Changed?.Invoke(this, EventArgs.Empty);
        return new(edit.Id, transactionId, safeName, content.LongLength, edit.Sha256, true, false, false);
    }

    public void StageAttachmentRename(Guid attachmentId, Guid transactionId, string newName)
    {
        var safeName = AttachmentCapacity.SafeFileName(newName);
        lock (_stateSync)
        {
            var existingIdx = _pendingAttachments.FindIndex(e => e.Id == attachmentId);
            if (existingIdx >= 0)
            {
                var existing = _pendingAttachments[existingIdx];
                if (existing.Kind == StagedAttachmentKind.Add)
                    _pendingAttachments[existingIdx] = existing with { Name = safeName };
                else
                    _pendingAttachments[existingIdx] = new StagedAttachmentEdit(attachmentId, StagedAttachmentKind.Rename, transactionId, safeName);
            }
            else
            {
                _pendingAttachments.Add(new StagedAttachmentEdit(attachmentId, StagedAttachmentKind.Rename, transactionId, safeName));
            }
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void StageAttachmentRemove(Guid attachmentId, Guid transactionId)
    {
        lock (_stateSync)
        {
            var existingIdx = _pendingAttachments.FindIndex(e => e.Id == attachmentId);
            if (existingIdx >= 0)
            {
                var existing = _pendingAttachments[existingIdx];
                if (existing.Kind == StagedAttachmentKind.Add)
                {
                    existing.ZeroContent();
                    _pendingAttachments.RemoveAt(existingIdx);
                }
                else
                {
                    _pendingAttachments[existingIdx] = new StagedAttachmentEdit(attachmentId, StagedAttachmentKind.Remove, transactionId);
                }
            }
            else
            {
                _pendingAttachments.Add(new StagedAttachmentEdit(attachmentId, StagedAttachmentKind.Remove, transactionId));
            }
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void UndoStagedAttachmentEdit(Guid attachmentId)
    {
        lock (_stateSync)
        {
            var idx = _pendingAttachments.FindIndex(e => e.Id == attachmentId);
            if (idx < 0) return;
            _pendingAttachments[idx].ZeroContent();
            _pendingAttachments.RemoveAt(idx);
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void CopyAttachmentTo(Guid attachmentId, Stream destination)
    {
        byte[]? stagedBytes = null;
        lock (_stateSync)
        {
            var staged = _pendingAttachments.FirstOrDefault(e => e.Id == attachmentId && e.Kind == StagedAttachmentKind.Add);
            if (staged?.Content is { } bytes)
                stagedBytes = bytes.ToArray();
        }
        if (stagedBytes is not null)
        {
            try { destination.Write(stagedBytes, 0, stagedBytes.Length); }
            finally { CryptographicOperations.ZeroMemory(stagedBytes); }
            return;
        }
        WithFile((file, _) =>
        {
            file.CopyAttachmentTo(attachmentId, destination);
            return true;
        });
    }

    public void ClearPendingAttachments()
    {
        lock (_stateSync) ClearPendingAttachmentsLocked();
    }

    private void ClearPendingAttachmentsLocked()
    {
        foreach (var edit in _pendingAttachments) edit.ZeroContent();
        _pendingAttachments.Clear();
    }

    private MainViewModel CreateModel(MonetaFile file, FinancialDocument snapshot)
    {
        var model = new MainViewModel(snapshot, new PlainLedgerProxy(file, _plainFileSync), _newestFirst());
        model.SelectedAccount ??= model.VisibleAccounts.FirstOrDefault();
        return model;
    }

    private void ReplacePlain(MainViewModel? model, MonetaFile? file)
    {
        var counts = file is not null ? file.CountAttachmentsByTransaction() : new Dictionary<Guid, int>();
        (ProtectedSession? OldSession, MonetaFile? OldFile, MainViewModel? OldModel) detached;
        lock (_plainFileSync)
        {
            lock (_stateSync)
            {
                if (_session is { HasDraft: true })
                    throw new InvalidOperationException(L.Get("Security.Recovery"));
                detached = DetachCurrentStorageLocked();
                ClearPendingAttachmentsLocked();
                _committedAttachmentCounts = counts;
                _file = file;
                _savedSnapshot = file?.Snapshot;
                Model = model;
                model?.SetAttachmentCoordinator(this);
                if (_activeCurrencyCodes is not null) model?.SetActiveCurrencies(_activeCurrencyCodes());
                if (Model is not null) Model.PropertyChanged += ModelChanged;
                Interlocked.Increment(ref _sessionGeneration);
            }
            detached.OldFile?.Dispose();
            detached = detached with { OldFile = null };
        }
        DisposeDetachedStorage(detached);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void ReplaceProtected(MainViewModel model, ProtectedSession session, string path,
        FinancialDocument snapshot, Dictionary<Guid, int> counts)
    {
        (ProtectedSession? OldSession, MonetaFile? OldFile, MainViewModel? OldModel) detached;
        lock (_plainFileSync)
        {
            lock (_stateSync)
            {
                if (_session is { HasDraft: true })
                    throw new InvalidOperationException(L.Get("Security.Recovery"));
                detached = DetachCurrentStorageLocked();
                ClearPendingAttachmentsLocked();
                _committedAttachmentCounts = counts;
                _session = session;
                _protectedPath = path;
                _savedSnapshot = snapshot;
                Model = model;
                model.SetAttachmentCoordinator(this);
                if (_activeCurrencyCodes is not null) model.SetActiveCurrencies(_activeCurrencyCodes());
                model.PropertyChanged += ModelChanged;
                Interlocked.Increment(ref _sessionGeneration);
            }
            detached.OldFile?.Dispose();
            detached = detached with { OldFile = null };
        }
        DisposeDetachedStorage(detached);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private (ProtectedSession? OldSession, MonetaFile? OldFile, MainViewModel? OldModel) DetachCurrentStorageLocked()
    {
        var oldModel = Model;
        Model = null;
        var oldSession = _session;
        _session = null;
        _protectedPath = null;
        var oldFile = _file;
        _file = null;
        _savedSnapshot = null;
        return (oldSession, oldFile, oldModel);
    }

    private void DisposeDetachedStorage((ProtectedSession? OldSession, MonetaFile? OldFile, MainViewModel? OldModel) detached)
    {
        // Dispose/Lock and detach Model OUTSIDE _stateSync to preserve strict lock ordering (session.sync -> _stateSync).
        if (detached.OldModel is { } m)
        {
            m.PropertyChanged -= ModelChanged;
            m.SetAttachmentCoordinator(null);
            m.DiscardDraftHistoryQuietly();
        }
        if (detached.OldSession is { } s)
        {
            if (!s.Locked) s.Lock(LockReason.Closing);
            s.Dispose();
        }
        detached.OldFile?.Dispose();
    }

    private void ModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.IsDirty)) Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose()
    {
        (ProtectedSession? OldSession, MonetaFile? OldFile, MainViewModel? OldModel) detached;
        lock (_plainFileSync)
        {
            lock (_stateSync)
            {
                ClearPendingAttachmentsLocked();
                detached = DetachCurrentStorageLocked();
            }
            detached.OldFile?.Dispose();
            detached = detached with { OldFile = null };
        }
        if (detached.OldModel is { } m)
        {
            m.PropertyChanged -= ModelChanged;
            m.SetAttachmentCoordinator(null);
            m.DiscardDraftHistoryQuietly();
        }
        if (detached.OldSession is { } s) s.Dispose();
    }

    /// <summary>Serializes all MainViewModel reads on a plain MonetaFile under Level-1 _plainFileSync.</summary>
    private sealed class PlainLedgerProxy(MonetaFile file, object sync)
        : ILedgerSource, IReconciliationSource, ITransferSource, IAccountHistorySource, IDraftHistoryBaseline,
          IReferenceSource, IExtraFieldUsage, ICheckNumberSource
    {
        private T Call<T>(Func<MonetaFile, T> op)
        {
            lock (sync) return op(file);
        }

        public void ValidateDraftHistoryReference() { lock (sync) file.ValidateDraftHistoryReference(); }

        public IReadOnlyList<(Guid Id, string Label, string Notes)> CheckTexts(Guid accountId) =>
            Call(f => f.CheckTexts(accountId));

        public bool ExtraFieldInUse(Guid id) => Call(f => f.ExtraFieldInUse(id));

        public bool HasHistoricalReference(ReferenceKind kind, Guid id) => Call(f => f.HasHistoricalReference(kind, id));

        public IReadOnlyList<Transaction> Referencing(ReferenceKind kind, Guid id) => Call(f => f.Referencing(kind, id));

        public LedgerPage ReadPage(Account account, int offset, int pageSize,
            IReadOnlyCollection<TransactionChange> pending, Guid? anchorId = null, bool newestFirst = false) =>
            Call(f => f.ReadPage(account, offset, pageSize, pending, anchorId, newestFirst));

        public ReconciliationCandidatePage ReadReconciliationCandidates(Account account, DateOnly statementDate,
            IReadOnlySet<Guid> selectedIds, int offset, int pageSize) =>
            Call(f => f.ReadReconciliationCandidates(account, statementDate, selectedIds, offset, pageSize));

        public IReadOnlyList<Transaction> ReadTransactions(IReadOnlyCollection<Guid> ids) =>
            Call(f => f.ReadTransactions(ids));

        public ReconciliationHistoryPage ReadReconciliationHistory(Guid accountId, int offset, int pageSize) =>
            Call(f => f.ReadReconciliationHistory(accountId, offset, pageSize));

        public ReconciliationDetails ReadReconciliation(Guid sessionId) =>
            Call(f => f.ReadReconciliation(sessionId));

        public TransferDetails ReadTransfer(Guid id) =>
            Call(f => f.ReadTransfer(id));

        public Guid? FindTransferId(Guid transactionId) =>
            Call(f => f.FindTransferId(transactionId));

        public AccountHistory ReadAccountHistory(Guid accountId) =>
            Call(f => f.ReadAccountHistory(accountId));

        public Guid? FindAccountOperation(Guid accountId, string query, Guid? afterId, bool newestFirst = false) =>
            Call(f => f.FindAccountOperation(accountId, query, afterId, newestFirst));
    }

    /// <summary>Routes all MainViewModel storage reads strictly through ProtectedSession.Use.</summary>
    private sealed class SessionLedgerProxy(ProtectedSession session)
        : ILedgerSource, IReconciliationSource, ITransferSource, IAccountHistorySource, IDraftHistoryBaseline,
          IReferenceSource, IExtraFieldUsage, ICheckNumberSource
    {
        private T Call<T>(Func<MonetaFile, T> op)
        {
            T result = default!;
            session.Use((file, _) => result = op(file));
            return result;
        }

        public void ValidateDraftHistoryReference() =>
            session.Use((file, _) => file.ValidateDraftHistoryReference());

        public IReadOnlyList<(Guid Id, string Label, string Notes)> CheckTexts(Guid accountId) =>
            Call(file => file.CheckTexts(accountId));

        public bool ExtraFieldInUse(Guid id) => Call(file => file.ExtraFieldInUse(id));

        public bool HasHistoricalReference(ReferenceKind kind, Guid id) => Call(file => file.HasHistoricalReference(kind, id));

        public IReadOnlyList<Transaction> Referencing(ReferenceKind kind, Guid id) => Call(file => file.Referencing(kind, id));

        public LedgerPage ReadPage(Account account, int offset, int pageSize,
            IReadOnlyCollection<TransactionChange> pending, Guid? anchorId = null, bool newestFirst = false) =>
            Call(file => file.ReadPage(account, offset, pageSize, pending, anchorId, newestFirst));

        public ReconciliationCandidatePage ReadReconciliationCandidates(Account account, DateOnly statementDate,
            IReadOnlySet<Guid> selectedIds, int offset, int pageSize) =>
            Call(file => file.ReadReconciliationCandidates(account, statementDate, selectedIds, offset, pageSize));

        public IReadOnlyList<Transaction> ReadTransactions(IReadOnlyCollection<Guid> ids) =>
            Call(file => file.ReadTransactions(ids));

        public ReconciliationHistoryPage ReadReconciliationHistory(Guid accountId, int offset, int pageSize) =>
            Call(file => file.ReadReconciliationHistory(accountId, offset, pageSize));

        public ReconciliationDetails ReadReconciliation(Guid sessionId) =>
            Call(file => file.ReadReconciliation(sessionId));

        public TransferDetails ReadTransfer(Guid id) =>
            Call(file => file.ReadTransfer(id));

        public Guid? FindTransferId(Guid transactionId) =>
            Call(file => file.FindTransferId(transactionId));

        public AccountHistory ReadAccountHistory(Guid accountId) =>
            Call(file => file.ReadAccountHistory(accountId));

        public Guid? FindAccountOperation(Guid accountId, string query, Guid? afterId, bool newestFirst = false) =>
            Call(file => file.FindAccountOperation(accountId, query, afterId, newestFirst));
    }
}
