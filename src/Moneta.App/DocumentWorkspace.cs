using System.ComponentModel;
using System.IO;
using System.Security.Cryptography;
using Moneta.Core;
using Moneta.Core.Presentation;
using Moneta.Core.Imports;
using Moneta.Infrastructure;
using Moneta.Infrastructure.Storage;

namespace Moneta.App;

// Owns one folder at a time: either a plain MonetaFile or a ProtectedSession (never both).
// Protected files are accessed strictly through ProtectedSession.Use; no second handle is retained.
public sealed class DocumentWorkspace : IDisposable
{
    private readonly Func<bool> _newestFirst;
    private readonly Func<IReadOnlyList<string>>? _activeCurrencyCodes;
    private readonly Func<TimeSpan>? _autoLockTimeout;
    private readonly Action<LockReason>? _onSessionLocked;
    private readonly Action<LockReason>? _beforeInactivityLock;
    private readonly object _stateSync = new();

    private MonetaFile? _file;
    private ProtectedSession? _session;
    private string? _protectedPath;
    private FinancialDocument? _savedSnapshot;
    private long _sessionGeneration;
    private readonly List<StagedAttachmentEdit> _pendingAttachments = [];
    private Dictionary<Guid, int> _committedAttachmentCounts = new();

    public MainViewModel? Model { get; private set; }
    public string? FilePath => _session is not null ? _protectedPath : _file?.FilePath;
    public bool IsProtected => _session is not null;
    public bool IsLocked => _session?.Locked ?? false;
    public bool HasDraft => _session?.HasDraft ?? false;
    public bool InvalidationFailed => _session?.InvalidationFailed ?? false;
    public long SessionGeneration => Interlocked.Read(ref _sessionGeneration);
    internal FinancialDocument? SavedSnapshot => IsLocked ? null : _savedSnapshot;
    public bool CanSave => !IsLocked && Model is { IsDemo: false };
    public bool HasPendingAttachments => _pendingAttachments.Count > 0;
    public bool HasUnsavedChanges => CanSave && (FilePath is null || Model!.IsDirty || _pendingAttachments.Count > 0);
    public bool CanBackup => !IsLocked && FilePath is not null && CanSave;
    public IReadOnlyList<StagedAttachmentEdit> PendingAttachments => _pendingAttachments.AsReadOnly();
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
        if (_session is { } session)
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
        if (_file is { } plain)
            return action(plain, token);
        throw new DocumentException(DocumentError.Locked, L.Get("Security.Authentication"));
    }

    public T WithReader<T>(Func<DocumentReader, CancellationToken, T> action, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (_session is { } session)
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
        if (_file is { } plain)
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
        var document = FinancialDocument.New(name);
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
        lock (_stateSync)
        {
            ClearPendingAttachments();
            _committedAttachmentCounts = new();
            _savedSnapshot = null;
            if (Model is not null)
            {
                Model.PropertyChanged -= ModelChanged;
                Model.DiscardDraftHistory();
                Model = null;
            }
        }
    }

    public void ConfirmUiCleared() => _session?.ConfirmUiCleared();

    public void StageDraft(DraftSnapshot draft)
    {
        if (_session is not { } session) return;
        var bytes = DraftSnapshot.Serialize(draft);
        try { session.StageDraft(bytes); }
        finally { CryptographicOperations.ZeroMemory(bytes); }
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
        session.Use((file, _) =>
        {
            snapshot = file.Snapshot;
            counts = file.CountAttachmentsByTransaction();
        });
        DraftSnapshot? draft = null;
        if (session.HasDraft)
            session.ReadDraft((bytes, _) => draft = DraftSnapshot.Deserialize(bytes));
        var proxy = new SessionLedgerProxy(session);
        MainViewModel model;
        if (draft is not null)
        {
            model = new MainViewModel(draft.Document, proxy, _newestFirst());
            RestoreModelFromDraft(model, snapshot, draft);
        }
        else
        {
            model = new MainViewModel(snapshot, proxy, _newestFirst());
        }
        model.SelectedAccount ??= model.VisibleAccounts.FirstOrDefault();
        _savedSnapshot = snapshot;
        _committedAttachmentCounts = counts;
        _pendingAttachments.Clear();
        if (draft is not null)
        {
            foreach (var edit in draft.PendingAttachments)
                _pendingAttachments.Add(edit.ToEdit());
        }
        Model = model;
        if (_activeCurrencyCodes is not null) model.SetActiveCurrencies(_activeCurrencyCodes());
        model.PropertyChanged += ModelChanged;
        Interlocked.Increment(ref _sessionGeneration);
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

    public DraftSnapshot? CaptureCurrentDraft(QuickEntryDraftState? quickEntry, Guid? selectedTransactionId, int pageOffset)
    {
        if (Model is not { IsDemo: false } model || _savedSnapshot is not { } saved) return null;
        var hasAnything = model.IsDirty || _pendingAttachments.Count > 0 || quickEntry is not null;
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
            model.CaptureDraftHistoryJson());
    }

    public void OpenMigratedCopy(string source, string destination)
    {
        var target = Path.GetFullPath(destination);
        var recovery = Path.Combine(Path.GetDirectoryName(target)!, Path.GetFileNameWithoutExtension(target) + ".avant-migration.moneta");
        var candidate = MonetaBackup.Migrate(source, target, recovery);
        try { ReplacePlain(CreateModel(candidate, candidate.Snapshot), candidate); }
        catch { candidate.Dispose(); throw; }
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
        var isCurrent = IsProtected && string.Equals(Path.GetFullPath(path), _protectedPath, StringComparison.OrdinalIgnoreCase);
        if (isCurrent)
        {
            if (HasUnsavedChanges || HasDraft)
                throw new InvalidOperationException(L.Get("DocumentWorkspace.SaveTheChangesBeforeSavingTheDocument"));
            ReplacePlain(null, null);
        }
        try
        {
            MonetaFile.ChangePassword(path, currentPassword, newPassword);
        }
        catch
        {
            if (isCurrent)
            {
                try { OpenProtected(path, currentPassword); } catch { }
            }
            throw;
        }
        if (isCurrent)
        {
            var reopened = MonetaFile.OpenProtected(path, newPassword);
            AttachProtected(reopened);
        }
    }

    public void RemoveProtectionCopy(string source, string destination, ReadOnlySpan<char> password)
    {
        var isCurrent = IsProtected && string.Equals(Path.GetFullPath(source), _protectedPath, StringComparison.OrdinalIgnoreCase);
        if (isCurrent)
        {
            if (HasUnsavedChanges || HasDraft)
                throw new InvalidOperationException(L.Get("DocumentWorkspace.SaveTheChangesBeforeSavingTheDocument"));
            ReplacePlain(null, null);
        }
        try
        {
            var plain = MonetaFile.RemoveProtectionCopy(source, destination, password);
            try { ReplacePlain(CreateModel(plain, plain.Snapshot), plain); }
            catch { plain.Dispose(); throw; }
        }
        catch
        {
            if (isCurrent)
            {
                try { OpenProtected(source, password); } catch { }
            }
            throw;
        }
    }

    public void Save(string? newPath = null, char[]? newPassword = null)
    {
        if (Model is not { IsDemo: false } model)
            throw new InvalidOperationException(L.Get("DocumentWorkspace.TheDemoModeCannotBeSavedCreateA"));
        var snapshot = model.CaptureDocument();
        var attachmentEdits = _pendingAttachments.Select(e => e.ToStorageEdit()).ToArray();
        try
        {
            if (_session is { } session)
            {
                if (newPath is not null)
                {
                    if (newPassword is null)
                        throw new DocumentException(DocumentError.ProtectionRequired, L.Get("Security.Export"));
                    MonetaFile? copy = null;
                    session.Use((file, _) =>
                    {
                        copy = file.SaveProtectedAs(newPath, newPassword, snapshot, model.PendingChanges,
                            model.PendingReconciliations, model.PendingTransfers, attachmentEdits);
                    });
                    if (copy is not null)
                    {
                        session.ConfirmSavedOrDiscarded();
                        AttachProtected(copy);
                    }
                    return;
                }
                FinancialDocument saved = null!;
                Dictionary<Guid, int> counts = null!;
                session.Use((file, _) =>
                {
                    file.Save(snapshot, model.PendingChanges, model.PendingReconciliations, model.PendingTransfers, attachmentEdits);
                    saved = file.Snapshot;
                    counts = file.CountAttachmentsByTransaction();
                });
                _savedSnapshot = saved;
                _committedAttachmentCounts = counts;
                ClearPendingAttachments();
                model.SetLedgerSource(new SessionLedgerProxy(session));
                model.AcceptSaved(saved);
                session.ConfirmSavedOrDiscarded();
                Changed?.Invoke(this, EventArgs.Empty);
                return;
            }

            if (_file is null || newPath is not null)
            {
                ArgumentException.ThrowIfNullOrWhiteSpace(newPath);
                var candidate = _file is null
                    ? (newPassword is not null
                        ? MonetaFile.CreateProtected(newPath, snapshot, newPassword, model.PendingChanges, model.PendingTransfers)
                        : MonetaFile.Create(newPath, snapshot, model.PendingChanges, model.PendingTransfers))
                    : (newPassword is not null
                        ? _file.SaveProtectedAs(newPath, newPassword, snapshot, model.PendingChanges, model.PendingReconciliations,
                            model.PendingTransfers, attachmentEdits)
                        : MonetaBackup.SaveAs(_file, newPath, snapshot, model.PendingChanges, model.PendingReconciliations,
                            model.PendingTransfers));
                if (_file is null && attachmentEdits.Length > 0)
                {
                    candidate.Save(candidate.Snapshot, [], ReconciliationBatch.Empty, [], attachmentEdits);
                }
                if (candidate.IsProtected)
                {
                    _file?.Close();
                    _file = null;
                    ClearPendingAttachments();
                    AttachProtected(candidate);
                    return;
                }
                try { _file?.Close(); }
                catch { candidate.Dispose(); throw; }
                _file = candidate;
            }
            else
            {
                _file.Save(snapshot, model.PendingChanges, model.PendingReconciliations, model.PendingTransfers, attachmentEdits);
            }
            _savedSnapshot = _file.Snapshot;
            _committedAttachmentCounts = _file.CountAttachmentsByTransaction();
            ClearPendingAttachments();
            model.SetLedgerSource(_file);
            model.AcceptSaved(_file.Snapshot);
            Changed?.Invoke(this, EventArgs.Empty);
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
        if (FilePath is null)
            return AttachmentCapacity.Compute(
                new StorageUsage(0, MonetaFile.MaxProtectedFileBytes, 0, MonetaFile.MaxAttachments, 0, MonetaFile.MaxAttachmentTotal, IsProtected),
                _pendingAttachments);
        return WithFile((file, _) =>
        {
            var usage = file.GetStorageUsage();
            var committed = file.ListAllAttachments().ToDictionary(a => a.Id);
            return AttachmentCapacity.Compute(usage, _pendingAttachments, committed);
        });
    }

    public int GetAttachmentCount(Guid transactionId)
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

    public IReadOnlyList<AttachmentViewItem> GetAttachmentsForTransaction(Guid transactionId)
    {
        var list = new List<AttachmentViewItem>();
        IReadOnlyList<AttachmentInfo> committed = FilePath is not null && !IsLocked
            ? WithFile((file, _) => file.ListAttachments(transactionId))
            : [];
        var stagedById = _pendingAttachments.ToDictionary(e => e.Id);
        foreach (var info in committed)
        {
            if (stagedById.TryGetValue(info.Id, out var edit))
            {
                if (edit.Kind == StagedAttachmentKind.Remove)
                    list.Add(new(info.Id, info.TransactionId, info.Name, info.Length, info.Sha256, false, false, true));
                else if (edit.Kind == StagedAttachmentKind.Rename)
                    list.Add(new(info.Id, info.TransactionId, edit.Name!, info.Length, info.Sha256, false, true, false));
                else if (edit.Kind == StagedAttachmentKind.Move && edit.DestinationTransactionId != transactionId)
                    continue;
                else
                    list.Add(new(info.Id, info.TransactionId, info.Name, info.Length, info.Sha256, false, false, false));
            }
            else
            {
                list.Add(new(info.Id, info.TransactionId, info.Name, info.Length, info.Sha256, false, false, false));
            }
        }
        foreach (var edit in _pendingAttachments.Where(e => e.Kind == StagedAttachmentKind.Add && e.TransactionId == transactionId))
            list.Add(new(edit.Id, edit.TransactionId, edit.Name!, edit.ByteLength, edit.Sha256, true, false, false));
        return list.AsReadOnly();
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
        _pendingAttachments.Add(edit);
        Changed?.Invoke(this, EventArgs.Empty);
        return new(edit.Id, transactionId, safeName, content.LongLength, edit.Sha256, true, false, false);
    }

    public void StageAttachmentRename(Guid attachmentId, Guid transactionId, string newName)
    {
        var safeName = AttachmentCapacity.SafeFileName(newName);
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
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void StageAttachmentRemove(Guid attachmentId, Guid transactionId)
    {
        var existingIdx = _pendingAttachments.FindIndex(e => e.Id == attachmentId);
        if (existingIdx >= 0)
        {
            var existing = _pendingAttachments[existingIdx];
            if (existing.Kind == StagedAttachmentKind.Add)
            {
                existing.ZeroContent();
                _pendingAttachments.RemoveAt(existingIdx);
                Changed?.Invoke(this, EventArgs.Empty);
                return;
            }
            _pendingAttachments[existingIdx] = new StagedAttachmentEdit(attachmentId, StagedAttachmentKind.Remove, transactionId);
        }
        else
        {
            _pendingAttachments.Add(new StagedAttachmentEdit(attachmentId, StagedAttachmentKind.Remove, transactionId));
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void UndoStagedAttachmentEdit(Guid attachmentId)
    {
        var idx = _pendingAttachments.FindIndex(e => e.Id == attachmentId);
        if (idx < 0) return;
        _pendingAttachments[idx].ZeroContent();
        _pendingAttachments.RemoveAt(idx);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void CopyAttachmentTo(Guid attachmentId, Stream destination)
    {
        var staged = _pendingAttachments.FirstOrDefault(e => e.Id == attachmentId && e.Kind == StagedAttachmentKind.Add);
        if (staged?.Content is { } bytes)
        {
            destination.Write(bytes, 0, bytes.Length);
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
        foreach (var edit in _pendingAttachments) edit.ZeroContent();
        _pendingAttachments.Clear();
    }

    private MainViewModel CreateModel(MonetaFile file, FinancialDocument snapshot)
    {
        var model = new MainViewModel(snapshot, file, _newestFirst());
        model.SelectedAccount ??= model.VisibleAccounts.FirstOrDefault();
        return model;
    }

    private void ReplacePlain(MainViewModel? model, MonetaFile? file)
    {
        lock (_stateSync)
        {
            DisposeCurrentStorage();
            ClearPendingAttachments();
            _committedAttachmentCounts = file is not null ? file.CountAttachmentsByTransaction() : new();
            _file = file;
            _savedSnapshot = file?.Snapshot;
            Model = model;
            if (_activeCurrencyCodes is not null) model?.SetActiveCurrencies(_activeCurrencyCodes());
            if (Model is not null) Model.PropertyChanged += ModelChanged;
            Interlocked.Increment(ref _sessionGeneration);
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void ReplaceProtected(MainViewModel model, ProtectedSession session, string path,
        FinancialDocument snapshot, Dictionary<Guid, int> counts)
    {
        lock (_stateSync)
        {
            DisposeCurrentStorage();
            ClearPendingAttachments();
            _committedAttachmentCounts = counts;
            _session = session;
            _protectedPath = path;
            _savedSnapshot = snapshot;
            Model = model;
            if (_activeCurrencyCodes is not null) model.SetActiveCurrencies(_activeCurrencyCodes());
            model.PropertyChanged += ModelChanged;
            Interlocked.Increment(ref _sessionGeneration);
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void DisposeCurrentStorage()
    {
        if (Model is not null)
        {
            Model.PropertyChanged -= ModelChanged;
            Model.DiscardDraftHistory();
        }
        if (_session is not null)
        {
            // Force close without leaving plaintext draft blocking disposal once caller confirmed replacement.
            var s = _session;
            _session = null;
            _protectedPath = null;
            if (!s.Locked) s.Lock(LockReason.Closing);
            if (s.HasDraft)
            {
                // Cannot silently discard inside Dispose; caller must confirm discard beforehand.
                _session = s;
                throw new InvalidOperationException(L.Get("Security.Recovery"));
            }
            s.Dispose();
        }
        _file?.Close();
        _file = null;
        _savedSnapshot = null;
    }

    private void ModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.IsDirty)) Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose()
    {
        ClearPendingAttachments();
        if (_session is { } s)
        {
            _session = null;
            _protectedPath = null;
            s.Dispose();
        }
        _file?.Close();
        _file = null;
        Model?.DiscardDraftHistory();
    }

    /// <summary>Routes all MainViewModel storage reads strictly through ProtectedSession.Use.</summary>
    private sealed class SessionLedgerProxy(ProtectedSession session)
        : ILedgerSource, IReconciliationSource, ITransferSource, IAccountHistorySource, IDraftHistoryBaseline
    {
        private T Call<T>(Func<MonetaFile, T> op)
        {
            T result = default!;
            session.Use((file, _) => result = op(file));
            return result;
        }

        public void ValidateDraftHistoryReference() =>
            session.Use((file, _) => file.ValidateDraftHistoryReference());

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
