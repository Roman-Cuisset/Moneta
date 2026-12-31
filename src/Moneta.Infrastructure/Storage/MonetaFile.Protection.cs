using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using Moneta.Core;

namespace Moneta.Infrastructure.Storage;

public sealed partial class MonetaFile
{
    private ProtectionKey? protection;
    private string? fingerprint;
    private readonly object protectedWriter = new();
    private bool publishing;
    public bool IsProtected => protection is not null;

    internal void RequirePlainStorage()
    {
        if (IsProtected) throw Error(DocumentError.ProtectionRequired, L.Get("Security.Export"));
    }

    public static MonetaFormat Identify(string path)
    {
        using var stream = new FileStream(ValidatePath(path, true), FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        Span<byte> header = stackalloc byte[ProtectedEnvelope.HeaderSize];
        var count = stream.ReadAtLeast(header, header.Length, throwOnEndOfStream: false);
        return ProtectedEnvelope.Inspect(header[..count], stream.Length);
    }

    private static void RejectCompanions(string path)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0 ||
            new[] { "-wal", "-shm", "-journal", ".manifest.json" }.Any(s => File.Exists(path + s)))
            throw ProtectedEnvelope.Failure();
    }

    private static string HashFile(string path)
    {
        using var file = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(file));
    }

    public void VerifyCommittedUnmodified()
    {
        ObjectDisposedException.ThrowIf(closed, this);
        if (protection is null)
        {
            ValidateDraftHistoryReference();
            return;
        }
        RejectCompanions(FilePath);
        _ = ProtectedEnvelope.ReadHeader(FilePath, backup: false);
        if (HashFile(FilePath) != fingerprint) throw ProtectedEnvelope.Failure();
    }

    internal bool MatchesSalt(ReadOnlySpan<byte> salt) =>
        CryptographicOperations.FixedTimeEquals(Key.Salt, salt);

    internal bool MatchesVerifiedBackupFile(string path, ProtectedVersion cached)
    {
        RejectCompanions(path);
        return HashFile(path) == cached.Sha256;
    }

    private ProtectedEnvelope Committed()
    {
        ObjectDisposedException.ThrowIf(closed, this);
        RejectCompanions(FilePath);
        var envelope = ProtectedEnvelope.Read(FilePath);
        if (envelope.Fingerprint != fingerprint) throw ProtectedEnvelope.Failure();
        return envelope;
    }

    public static MonetaFile OpenProtected(string path, ReadOnlySpan<char> password)
    {
        path = ValidatePath(path, true);
        var gate = AcquireOwnership(path);
        ProtectionKey? key = null;
        SqliteConnection? db = null;
        try
        {
            RejectCompanions(path);
            var envelope = ProtectedEnvelope.Read(path);
            key = ProtectionKey.Derive(password, envelope.Salt);
            db = Decrypt(envelope, key);
            return new MonetaFile(path, db, gate, ReadValidated(db)) { protection = key, fingerprint = envelope.Fingerprint };
        }
        catch
        {
            key?.Dispose();
            db?.Dispose();
            gate.Dispose();
            throw;
        }
    }

    public static MonetaFile CreateProtected(string path, FinancialDocument snapshot, ReadOnlySpan<char> password,
        IReadOnlyCollection<TransactionChange>? changes = null, IReadOnlyCollection<TransferChange>? transfers = null,
        IReadOnlyCollection<AttachmentEdit>? attachments = null)
    {
        path = ValidatePath(path, false);
        ValidateSnapshot(snapshot);
        using var key = ProtectionKey.Derive(password);
        using var db = MemoryDatabase();
        var created = Initialize(db, Freeze(snapshot), changes?.ToArray() ?? [], transfers?.ToArray() ?? [], null, attachments);
        return PublishNew(path, key, db, created);
    }

    public void VerifyPassword(ReadOnlySpan<char> password)
    {
        ObjectDisposedException.ThrowIf(closed, this);
        var key = Key;
        using var candidate = ProtectionKey.Derive(password, key.Salt);
        if (!key.Matches(candidate))
            throw ProtectedEnvelope.Failure();
    }

    public static void ValidatePasswordStrength(ReadOnlySpan<char> password) =>
        ProtectionKey.ValidatePassword(password);

    public static void ValidateNewFilePath(string path) =>
        _ = ValidatePath(path, false);

    public static MonetaFile MigrateProtectedCopy(string source, string destination, string recoveryPath, ReadOnlySpan<char> password)
    {
        source = ValidatePath(source, true);
        destination = ValidatePath(destination, false);
        recoveryPath = ValidatePath(recoveryPath, false);
        if (string.Equals(destination, recoveryPath, StringComparison.OrdinalIgnoreCase))
            throw Error(DocumentError.DestinationExists, L.Get("Export.InvalidDestination"));
        using var ownership = AcquireOwnership(source);
        using var pinnedSource = File.OpenRead(source);
        RejectCompanions(source);
        var envelope = ProtectedEnvelope.Read(source);
        using var sourceKey = ProtectionKey.Derive(password, envelope.Salt);
        using var db = Decrypt(envelope, sourceKey);
        var original = ReadValidated(db, true);
        if (original.SchemaVersion >= CurrentSchemaVersion)
            throw Error(DocumentError.InvalidData, L.Get("MonetaFile.UnknownMigration"));
        EnsureNewDestination(destination);
        using (AcquireOwnership(recoveryPath))
            PublishBytes(recoveryPath, envelope.Bytes, null, temporary =>
            {
                CheckOriginal(temporary, envelope.Fingerprint);
                CheckOriginal(source, envelope.Fingerprint);
            });
        var migrated = MonetaBackup.Upgrade(db, original);
        using var destinationKey = ProtectionKey.Derive(password);
        return PublishNew(destination, destinationKey, db, migrated, () => CheckOriginal(source, envelope.Fingerprint));
    }

    public static MonetaFile ProtectCopy(string source, string destination, ReadOnlySpan<char> password)
    {
        source = ValidatePath(source, true);
        destination = ValidatePath(destination, false);
        if ((File.GetAttributes(source) & FileAttributes.ReparsePoint) != 0) throw ProtectedEnvelope.Failure();
        using var gate = AcquireOwnership(source);
        using var file = File.OpenRead(source);
        ValidateSignature(source);
        var hash = Convert.ToHexString(SHA256.HashData(file));
        using var original = OpenConnection(source, true);
        Execute(original, "PRAGMA temp_store=MEMORY;");
        CheckSize(original);
        var snapshot = ReadValidated(original, true);
        using var copy = CloneDatabase(original);
        VerifySnapshot(snapshot, ReadValidated(copy, true));
        var upgraded = MonetaBackup.Upgrade(copy, snapshot);
        using var key = ProtectionKey.Derive(password);
        return PublishNew(destination, key, copy, upgraded, () => CheckOriginal(source, hash));
    }

    private static void CheckOriginal(string source, string hash)
    {
        if (HashFile(source) != hash) throw ProtectedEnvelope.Failure();
    }

    public static MonetaFile RemoveProtectionCopy(string source, string destination, ReadOnlySpan<char> password)
    {
        destination = ValidatePath(destination, false);
        using var original = OpenProtected(source, password);
        using var gate = AcquireOwnership(destination);
        var image = Serialize(original.Connection);
        try
        {
            PublishBytes(destination, image, null, temporary =>
            {
                using var db = OpenConnection(temporary, true);
                VerifySnapshot(original.Snapshot, ReadValidated(db));
                CheckOriginal(original.FilePath, original.fingerprint!);
            });
        }
        finally { CryptographicOperations.ZeroMemory(image); }
        gate.Dispose();
        var reopened = Open(destination);
        try { VerifySnapshot(original.Snapshot, reopened.Snapshot); return reopened; }
        catch { reopened.Dispose(); throw; }
    }

    public static void ChangePassword(string path, ReadOnlySpan<char> password, ReadOnlySpan<char> replacement)
    {
        using var file = OpenProtected(path, password);
        if (password.SequenceEqual(replacement)) throw Error(DocumentError.InvalidPassword, L.Get("Security.Password"));
        using var key = ProtectionKey.Derive(replacement);
        _ = PublishEncrypted(file.FilePath, file.Connection, key, file.Snapshot, file.fingerprint);
    }

    private static MonetaFile PublishNew(string path, ProtectionKey key, SqliteConnection db, FinancialDocument snapshot,
        Action? beforeCommit = null)
    {
        var gate = AcquireOwnership(path);
        SqliteConnection? opened = null;
        try
        {
            var hash = PublishEncrypted(path, db, key, snapshot, null, beforeCommit);
            var published = ProtectedEnvelope.Read(path);
            if (published.Fingerprint != hash) throw ProtectedEnvelope.Failure();
            opened = Decrypt(published, key);
            var saved = ReadValidated(opened);
            VerifySnapshot(snapshot, saved);
            return new MonetaFile(path, opened, gate, saved) { protection = key.Clone(), fingerprint = hash };
        }
        catch { opened?.Dispose(); gate.Dispose(); throw; }
    }

    private static string PublishEncrypted(string path, SqliteConnection db, ProtectionKey key,
        FinancialDocument snapshot, string? previous, Action? beforeCommit = null, BackupKind? kind = null,
        DateTimeOffset? now = null, Func<Guid, string>? generationPath = null) =>
        PublishEncryptedWithMeta(path, db, key, snapshot, previous, beforeCommit, kind, now, generationPath).Hash;

    private static (string Hash, Guid Generation, DateTimeOffset Created) PublishEncryptedWithMeta(
        string path, SqliteConnection db, ProtectionKey key,
        FinancialDocument snapshot, string? previous, Action? beforeCommit = null, BackupKind? kind = null,
        DateTimeOffset? now = null, Func<Guid, string>? generationPath = null)
    {
        var image = Serialize(db);
        try
        {
            var envelope = ProtectedEnvelope.Seal(key, image, kind, now);
            var hash = envelope.Fingerprint;
            var generation = envelope.Generation;
            var created = envelope.Created;
            PublishBytes(generationPath?.Invoke(generation) ?? path, envelope.Bytes, previous, temporary =>
            {
                var disk = ProtectedEnvelope.Read(temporary, envelope.IsBackup);
                if (disk.Fingerprint != hash) throw ProtectedEnvelope.Failure();
                using var verified = Decrypt(disk, key);
                VerifySnapshot(snapshot, ReadValidated(verified));
                beforeCommit?.Invoke();
            });
            return (hash, generation, created);
        }
        finally { CryptographicOperations.ZeroMemory(image); }
    }

    // Test seam for process termination and I/O faults. No file data or key is passed.
    internal static readonly AsyncLocal<Action<string>?> PublicationProbe = new();

    private static void PublishBytes(string path, byte[] bytes, string? previous, Action<string> verify)
    {
        var temporary = Path.Combine(Path.GetDirectoryName(path)!, $".{Guid.NewGuid():N}.part");
        var owned = false;
        try
        {
            if (previous is null) EnsureNewDestination(path);
            using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                owned = true;
                output.Write(bytes, 0, bytes.Length / 2);
                PublicationProbe.Value?.Invoke("partial");
                output.Write(bytes.AsSpan(bytes.Length / 2));
                output.Flush(true);
            }
            // Keep the checked bytes read-only through the rename on Windows.
            using var pin = new FileStream(temporary, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            verify(temporary);
            PublicationProbe.Value?.Invoke("verified");
            if (previous is null)
            {
                EnsureNewDestination(path);
                if (File.Exists(path + ".manifest.json")) throw ProtectedEnvelope.Failure();
            }
            else
            {
                RejectCompanions(path);
                CheckOriginal(path, previous);
            }
            File.Move(temporary, path, overwrite: previous is not null);
            owned = false;
        }
        catch (UnauthorizedAccessException) { throw Error(DocumentError.AccessDenied, L.Get("MonetaFile.AccessToTheLockedDocumentRefused")); }
        catch (IOException) { throw Error(DocumentError.WriteFailed, L.Get("MonetaFile.WriteFailed")); }
        finally { if (owned) File.Delete(temporary); }
    }

    private void SaveProtected(FinancialDocument snapshot, IReadOnlyCollection<TransactionChange>? changes,
        ReconciliationBatch? reconciliation, IReadOnlyCollection<TransferChange>? transfers, IReadOnlyCollection<AttachmentEdit>? edits)
    {
        // The live handle and snapshot stay untouched until the verified rename succeeds.
        lock (protectedWriter)
        {
            ObjectDisposedException.ThrowIf(closed, this);
            if (publishing) throw Error(DocumentError.InUse, L.Get("MonetaFile.ThisDocumentIsAlreadyOpenOrItsLock"));
            publishing = true;
            try { SaveCandidate(snapshot, changes, reconciliation, transfers, edits); }
            finally { publishing = false; }
        }
    }

    private void SaveCandidate(FinancialDocument snapshot, IReadOnlyCollection<TransactionChange>? changes,
        ReconciliationBatch? reconciliation, IReadOnlyCollection<TransferChange>? transfers, IReadOnlyCollection<AttachmentEdit>? edits)
    {
        var next = CloneDatabase(Connection);
        var previous = Connection;
        try
        {
            var candidate = new MonetaFile(FilePath, next, ownership, Snapshot);
            candidate.SaveCore(snapshot, changes, reconciliation, transfers, edits);
            fingerprint = PublishEncrypted(FilePath, next, protection!, candidate.Snapshot, fingerprint);
            Connection = next;
            Snapshot = candidate.Snapshot;
            ledgerLookup = candidate.ledgerLookup;
            draftDataVersion = candidate.draftDataVersion;
        }
        catch { next.Dispose(); throw; }
        previous.Dispose();
    }

    public MonetaFile SaveProtectedAs(string destination, ReadOnlySpan<char> password, FinancialDocument snapshot,
        IReadOnlyCollection<TransactionChange>? changes = null, ReconciliationBatch? reconciliation = null,
        IReadOnlyCollection<TransferChange>? transfers = null, IReadOnlyCollection<AttachmentEdit>? edits = null)
    {
        ObjectDisposedException.ThrowIf(closed, this);
        destination = ValidatePath(destination, false);
        using var next = CloneDatabase(Connection);
        var candidate = new MonetaFile(FilePath, next, ownership, Snapshot);
        candidate.SaveCore(snapshot, changes, reconciliation, transfers, edits);
        using var key = ProtectionKey.Derive(password);
        return PublishNew(destination, key, next, candidate.Snapshot);
    }
}
