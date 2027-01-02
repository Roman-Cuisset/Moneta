using System.Buffers;
using System.Buffers.Binary;
using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using Moneta.Core;
using SQLitePCL;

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

    internal static void RejectCompanions(string path)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0 ||
            new[] { "-wal", "-shm", "-journal", ".manifest.json" }.Any(s => File.Exists(path + s)))
            throw ProtectedEnvelope.Failure();
    }

    internal static string HashFile(string path)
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
            var header = ProtectedEnvelope.ReadHeader(path, backup: false);
            key = ProtectionKey.Derive(password, header.Salt);
            db = OpenDecryptedConnection(path, key, backup: false, expectedFingerprint: null, out _, out var hash, readOnly: false);
            return new MonetaFile(path, db, gate, ReadValidated(db)) { protection = key, fingerprint = hash };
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
        var header = ProtectedEnvelope.ReadHeader(source, backup: false);
        using var sourceKey = ProtectionKey.Derive(password, header.Salt);
        using var db = OpenDecryptedConnection(source, sourceKey, backup: false, expectedFingerprint: null, out _, out var sourceHash, readOnly: false);
        var original = ReadValidated(db, true);
        if (original.SchemaVersion >= CurrentSchemaVersion)
            throw Error(DocumentError.InvalidData, L.Get("MonetaFile.UnknownMigration"));
        EnsureNewDestination(destination);
        using (AcquireOwnership(recoveryPath))
            PublishStream(recoveryPath, output => CopyFileWithProbe(source, output), null, temporary =>
            {
                CheckOriginal(temporary, sourceHash);
                CheckOriginal(source, sourceHash);
            });
        var migrated = MonetaBackup.Upgrade(db, original);
        using var destinationKey = ProtectionKey.Derive(password);
        return PublishNew(destination, destinationKey, db, migrated, () => CheckOriginal(source, sourceHash));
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
        // Protecting a plain copy crosses the plaintext/encrypted confidentiality boundary:
        // mint a fresh BackupFamilyId so the new protected family cannot be correlated with
        // legacy plaintext backups of the untouched original.
        var protectedFamilyId = Guid.NewGuid();
        AssignBackupFamilyId(copy, protectedFamilyId);
        var isolated = ReadValidated(copy);
        VerifySnapshot(upgraded with { BackupFamilyId = protectedFamilyId }, isolated);
        using var key = ProtectionKey.Derive(password);
        return PublishNew(destination, key, copy, isolated, () => CheckOriginal(source, hash));
    }

    internal static void CheckOriginal(string source, string hash)
    {
        if (HashFile(source) != hash) throw ProtectedEnvelope.Failure();
    }

    public static MonetaFile RemoveProtectionCopy(string source, string destination, ReadOnlySpan<char> password)
    {
        destination = ValidatePath(destination, false);
        using var original = OpenProtected(source, password);
        // Removing protection crosses the encrypted/plaintext boundary: mint a fresh BackupFamilyId
        // so the plaintext SQLite copy never exposes the protected family's BackupFamilyId.
        var plainFamilyId = Guid.NewGuid();
        var expectedPlain = original.Snapshot with { BackupFamilyId = plainFamilyId };
        using var gate = AcquireOwnership(destination);
        var temporary = Path.Combine(Path.GetDirectoryName(destination)!, $".{Guid.NewGuid():N}.part");
        var owned = false;
        try
        {
            EnsureNewDestination(destination);
            using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                owned = true;
                WriteSerializedPlainWithProbe(original.Connection, output);
            }
            using (var writable = OpenConnection(temporary, false))
            {
                AssignBackupFamilyId(writable, plainFamilyId);
                MonetaBackup.MakeStandalone(writable);
            }
            using (var flush = new FileStream(temporary, FileMode.Open, FileAccess.ReadWrite, FileShare.Read))
                flush.Flush(flushToDisk: true);
            using var pin = new FileStream(temporary, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            using (var db = OpenConnection(temporary, true))
                VerifySnapshot(expectedPlain, ReadValidated(db));
            CheckOriginal(original.FilePath, original.fingerprint!);
            PublicationProbe.Value?.Invoke("verified");
            EnsureNewDestination(destination);
            if (File.Exists(destination + ".manifest.json")) throw ProtectedEnvelope.Failure();
            File.Move(temporary, destination, overwrite: false);
            owned = false;
        }
        catch (UnauthorizedAccessException) { throw Error(DocumentError.AccessDenied, L.Get("MonetaFile.AccessToTheLockedDocumentRefused")); }
        catch (IOException) { throw Error(DocumentError.WriteFailed, L.Get("MonetaFile.WriteFailed")); }
        finally
        {
            if (owned)
            {
                try { File.Delete(temporary); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }
        gate.Dispose();
        var reopened = Open(destination);
        try { VerifySnapshot(expectedPlain, reopened.Snapshot); return reopened; }
        catch { reopened.Dispose(); throw; }
    }

    public static void ChangePassword(string path, ReadOnlySpan<char> password, ReadOnlySpan<char> replacement)
    {
        using var file = OpenProtected(path, password);
        if (password.SequenceEqual(replacement)) throw Error(DocumentError.InvalidPassword, L.Get("Security.Password"));
        using var key = ProtectionKey.Derive(replacement);
        _ = PublishEncrypted(file.FilePath, file.Connection, key, file.Snapshot, file.fingerprint);
    }

    internal static MonetaFile AdoptOpenedProtected(string path, SqliteConnection opened, FileStream ownership,
        FinancialDocument snapshot, ProtectionKey key, string hash) =>
        new(path, opened, ownership, snapshot) { protection = key.Clone(), fingerprint = hash };

    internal static MonetaFile PublishNew(string path, ProtectionKey key, SqliteConnection db, FinancialDocument snapshot,
        Action? beforeCommit = null)
    {
        var gate = AcquireOwnership(path);
        SqliteConnection? opened = null;
        try
        {
            var hash = PublishEncrypted(path, db, key, snapshot, null, beforeCommit);
            opened = OpenDecryptedConnection(path, key, backup: false, expectedFingerprint: hash, out _, out _, readOnly: false);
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

    internal static (string Hash, Guid Generation, DateTimeOffset Created) PublishEncryptedWithMeta(
        string path, SqliteConnection db, ProtectionKey key,
        FinancialDocument snapshot, string? previous, Action? beforeCommit = null, BackupKind? kind = null,
        DateTimeOffset? now = null, Func<Guid, string>? generationPath = null)
    {
        byte[] headerBytes = new byte[ProtectedEnvelope.HeaderSize];
        ProtectedEnvelope.BuildHeader(headerBytes, key, kind, now);
        var isBackup = kind.HasValue;
        var generation = new Guid(headerBytes.AsSpan(92, 16));
        var created = DateTimeOffset.FromUnixTimeMilliseconds(BinaryPrimitives.ReadInt64LittleEndian(headerBytes.AsSpan(108, 8)));
        var destination = generationPath?.Invoke(generation) ?? path;
        string hash = string.Empty;
        try
        {
            PublishStream(
                destination,
                output => hash = WriteEncryptedNativeWithProbe(db, key, headerBytes, output),
                previous,
                temporary =>
                {
                    WithDecryptedReadOnly(temporary, key, isBackup, hash, (verified, _, _) =>
                    {
                        VerifySnapshot(snapshot, ReadValidated(verified, quickCheck: previous is not null));
                        beforeCommit?.Invoke();
                        return true;
                    });
                });
            return (hash, generation, created);
        }
        finally { CryptographicOperations.ZeroMemory(headerBytes); }
    }

    internal static unsafe string WriteEncryptedNativeWithProbe(SqliteConnection db, ProtectionKey key, byte[] headerBytes, FileStream output)
    {
        var (nativePtr, payloadLength) = SerializeNative(db);
        var chunk = ArrayPool<byte>.Shared.Rent(65536);
        try
        {
            var nativeSpan = new Span<byte>((void*)nativePtr, payloadLength);
            Span<byte> tag = stackalloc byte[16];
            using (var cipher = key.Cipher(headerBytes.AsSpan(48, 32), "Moneta/image/v1"u8))
                cipher.Encrypt(headerBytes.AsSpan(80, 12), nativeSpan, nativeSpan, tag, headerBytes);

            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            output.Write(headerBytes, 0, headerBytes.Length);
            sha.AppendData(headerBytes, 0, headerBytes.Length);
            output.Write(tag);
            sha.AppendData(tag);

            // Split at half of the total envelope (header + tag + payload) so mid-write
            // interruption probes match exact half-file truncation semantics.
            var midpoint = Math.Max(0, (ProtectedEnvelope.Offset + payloadLength) / 2 - ProtectedEnvelope.Offset);
            var probed = false;
            var offset = 0;
            while (offset < payloadLength)
            {
                var remaining = payloadLength - offset;
                var toWrite = Math.Min(chunk.Length, remaining);
                if (!probed && offset + toWrite >= midpoint)
                {
                    var beforeMid = midpoint - offset;
                    if (beforeMid > 0)
                    {
                        nativeSpan.Slice(offset, beforeMid).CopyTo(chunk);
                        output.Write(chunk, 0, beforeMid);
                        sha.AppendData(chunk, 0, beforeMid);
                        offset += beforeMid;
                    }
                    probed = true;
                    PublicationProbe.Value?.Invoke("partial");
                    continue;
                }
                nativeSpan.Slice(offset, toWrite).CopyTo(chunk);
                output.Write(chunk, 0, toWrite);
                sha.AppendData(chunk, 0, toWrite);
                offset += toWrite;
            }
            if (!probed) PublicationProbe.Value?.Invoke("partial");
            output.Flush(true);
            return Convert.ToHexString(sha.GetHashAndReset());
        }
        finally
        {
            CryptographicOperations.ZeroMemory(chunk);
            ArrayPool<byte>.Shared.Return(chunk);
            ZeroNativeMemory(nativePtr, payloadLength);
            raw.sqlite3_free(nativePtr);
        }
    }

    private static unsafe void WriteSerializedPlainWithProbe(SqliteConnection db, FileStream output)
    {
        var (nativePtr, payloadLength) = SerializeNative(db);
        var chunk = ArrayPool<byte>.Shared.Rent(65536);
        try
        {
            var nativeSpan = new Span<byte>((void*)nativePtr, payloadLength);
            var midpoint = payloadLength / 2;
            var probed = false;
            var offset = 0;
            while (offset < payloadLength)
            {
                var toWrite = Math.Min(chunk.Length, payloadLength - offset);
                if (!probed && offset + toWrite >= midpoint)
                {
                    var beforeMid = midpoint - offset;
                    if (beforeMid > 0)
                    {
                        nativeSpan.Slice(offset, beforeMid).CopyTo(chunk);
                        output.Write(chunk, 0, beforeMid);
                        offset += beforeMid;
                    }
                    probed = true;
                    PublicationProbe.Value?.Invoke("partial");
                    continue;
                }
                nativeSpan.Slice(offset, toWrite).CopyTo(chunk);
                output.Write(chunk, 0, toWrite);
                offset += toWrite;
            }
            if (!probed) PublicationProbe.Value?.Invoke("partial");
            output.Flush(true);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(chunk);
            ArrayPool<byte>.Shared.Return(chunk);
            ZeroNativeMemory(nativePtr, payloadLength);
            raw.sqlite3_free(nativePtr);
        }
    }

    internal static void CopyFileWithProbe(string sourcePath, FileStream output)
    {
        using var input = File.OpenRead(sourcePath);
        var total = input.Length;
        var midpoint = total / 2;
        var chunk = ArrayPool<byte>.Shared.Rent(65536);
        var probed = false;
        long copied = 0;
        try
        {
            while (true)
            {
                var maxRead = !probed && copied < midpoint
                    ? (int)Math.Min(chunk.Length, midpoint - copied)
                    : chunk.Length;
                var read = input.Read(chunk, 0, maxRead);
                if (read == 0) break;
                output.Write(chunk, 0, read);
                copied += read;
                if (!probed && copied >= midpoint)
                {
                    probed = true;
                    PublicationProbe.Value?.Invoke("partial");
                }
            }
            if (!probed) PublicationProbe.Value?.Invoke("partial");
            output.Flush(true);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(chunk);
            ArrayPool<byte>.Shared.Return(chunk);
        }
    }

    // Test seam for process termination and I/O faults. No file data or key is passed.
    internal static readonly AsyncLocal<Action<string>?> PublicationProbe = new();

    private static void PublishStream(string path, Action<FileStream> writeContent, string? previous, Action<string> verify)
    {
        var temporary = Path.Combine(Path.GetDirectoryName(path)!, $".{Guid.NewGuid():N}.part");
        var owned = false;
        try
        {
            if (previous is null) EnsureNewDestination(path);
            using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                owned = true;
                writeContent(output);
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
        IReadOnlyCollection<TransferChange>? transfers = null, IReadOnlyCollection<AttachmentEdit>? edits = null,
        bool preserveBackupFamily = false)
    {
        ObjectDisposedException.ThrowIf(closed, this);
        destination = ValidatePath(destination, false);
        using var next = CloneDatabase(Connection);
        var baseline = Snapshot;
        var targetSnapshot = snapshot;
        if (!preserveBackupFamily)
        {
            var isolatedFamily = Guid.NewGuid();
            AssignBackupFamilyId(next, isolatedFamily);
            baseline = Snapshot with { BackupFamilyId = isolatedFamily };
            targetSnapshot = snapshot with { BackupFamilyId = isolatedFamily };
        }
        var candidate = new MonetaFile(FilePath, next, ownership, baseline);
        candidate.SaveCore(targetSnapshot, changes, reconciliation, transfers, edits);
        using var key = ProtectionKey.Derive(password);
        return PublishNew(destination, key, next, candidate.Snapshot);
    }

    /// <summary>
    /// Creates a fully independent protected duplicate with a new DocumentId, a new BackupFamilyId,
    /// and a fresh cryptographic salt.
    /// </summary>
    public MonetaFile DuplicateProtectedIndependent(string destination, ReadOnlySpan<char> password)
    {
        ObjectDisposedException.ThrowIf(closed, this);
        destination = ValidatePath(destination, false);
        using var next = CloneDatabase(Connection);
        var newDocId = Guid.NewGuid();
        var newFamilyId = Guid.NewGuid();
        AssignNewIdentity(next, newDocId, newFamilyId);
        var duplicated = ReadValidated(next);
        VerifySnapshot(Snapshot with { Id = newDocId, BackupFamilyId = newFamilyId }, duplicated);
        using var key = ProtectionKey.Derive(password);
        return PublishNew(destination, key, next, duplicated);
    }
}
