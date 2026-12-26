using System.Security.Cryptography;
using Moneta.Core;

namespace Moneta.Infrastructure.Storage;

public sealed record ProtectedVersion(string Path, Guid Generation, DateTimeOffset CreatedUtc, BackupKind Kind, string Sha256);
public sealed record ProtectedBackupResult(ProtectedVersion? Published, int Unverified, bool RotationIncomplete);

public sealed partial class MonetaFile
{
    private ProtectionKey Key
    {
        get
        {
            ObjectDisposedException.ThrowIf(closed, this);
            return protection ?? throw ProtectedEnvelope.Failure();
        }
    }

    internal string BackupGroup => Convert.ToHexString(SHA256.HashData(Key.Salt));

    private static ProtectedVersion DescribeBackup(string path, ProtectedEnvelope envelope) =>
        new(path, envelope.Generation, envelope.Created, envelope.Kind, envelope.Fingerprint);

    public ProtectedVersion BackupProtected(string destination, CancellationToken token = default)
    {
        destination = ValidatePath(destination, false);
        using var gate = AcquireOwnership(destination);
        return WriteBackup(BackupKind.Manual, DateTimeOffset.UtcNow, _ => destination, token);
    }

    internal ProtectedVersion WriteBackup(BackupKind kind, DateTimeOffset now, Func<Guid, string> choosePath, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var key = Key;
        using var committed = Decrypt(Committed(), key);
        var snapshot = ReadValidated(committed);
        VerifySnapshot(Snapshot, snapshot);
        string? path = null;
        var hash = PublishEncrypted("", committed, key, snapshot, null, token.ThrowIfCancellationRequested, kind, now,
            id => path = choosePath(id));
        var result = VerifyGeneration(path!);
        if (result.Sha256 != hash) throw ProtectedEnvelope.Failure();
        return result;
    }

    internal ProtectedVersion VerifyGeneration(string path)
    {
        RejectCompanions(path);
        var envelope = ProtectedEnvelope.Read(path, true);
        using var db = Decrypt(envelope, Key);
        if (ReadValidated(db, true).Id != Snapshot.Id) throw ProtectedEnvelope.Failure();
        return DescribeBackup(path, envelope);
    }

    public static ProtectedVersion InspectProtectedBackup(string path, ReadOnlySpan<char> password)
    {
        path = ValidatePath(path, true);
        RejectCompanions(path);
        var envelope = ProtectedEnvelope.Read(path, true);
        using var key = ProtectionKey.Derive(password, envelope.Salt);
        using var db = Decrypt(envelope, key);
        _ = ReadValidated(db, true);
        return DescribeBackup(path, envelope);
    }

    public static MonetaFile RestoreProtected(string source, string destination, ReadOnlySpan<char> password,
        ProtectedVersion? expected = null)
    {
        destination = ValidatePath(destination, false);
        source = ValidatePath(source, true);
        RejectCompanions(source);
        using var file = File.OpenRead(source);
        var envelope = ProtectedEnvelope.Read(source, true);
        using var key = ProtectionKey.Derive(password, envelope.Salt);
        using var db = Decrypt(envelope, key);
        var actual = DescribeBackup(source, envelope);
        if (expected is not null && expected != actual) throw ProtectedEnvelope.Failure();
        var snapshot = MonetaBackup.Upgrade(db, ReadValidated(db, true));
        using var restoredKey = ProtectionKey.Derive(password);
        return PublishNew(destination, restoredKey, db, snapshot, () => CheckOriginal(source, actual.Sha256));
    }
}

public sealed partial class BackupLibrary
{
    private static string SecureFolder(BackupPolicy policy, MonetaFile source)
    {
        GuardOutsideLibrary(policy, source.FilePath);
        var folder = Path.Combine(Root(policy), "secure-" + source.BackupGroup);
        CheckNotLinked(folder);
        Directory.CreateDirectory(folder);
        return folder;
    }

    private static List<ProtectedVersion> VerifiedHistory(string folder, MonetaFile source, CancellationToken token, out int unverified)
    {
        unverified = 0;
        var versions = new List<ProtectedVersion>();
        foreach (var path in Directory.EnumerateFiles(folder, "*.moneta"))
        {
            token.ThrowIfCancellationRequested();
            try
            {
                CheckNotLinked(path);
                var version = source.VerifyGeneration(path);
                if (Path.GetFileName(path) != $"{version.Generation:N}.moneta") unverified++;
                else versions.Add(version);
            }
            catch (Exception error) when (IsLibraryError(error)) { unverified++; }
        }
        return versions.OrderByDescending(v => v.CreatedUtc).ToList();
    }

    public IReadOnlyList<ProtectedVersion> ProtectedHistory(BackupPolicy policy, MonetaFile source, out int unverified,
        CancellationToken token = default)
    {
        var folder = SecureFolder(policy, source);
        using var gate = Enter(folder);
        return VerifiedHistory(folder, source, token, out unverified);
    }

    public ProtectedBackupResult RunProtected(BackupPolicy policy, BackupKind kind, MonetaFile source,
        CancellationToken token = default)
    {
        policy.Validate();
        if (!Enum.IsDefined(kind)) throw new ArgumentOutOfRangeException(nameof(kind));
        if (kind != BackupKind.Manual && (!policy.Enabled || !(kind == BackupKind.Daily ? policy.Daily : policy.AfterSave)))
            return new(null, 0, false);
        var folder = SecureFolder(policy, source);
        using var gate = Enter(folder);
        var now = time.GetUtcNow();
        var versions = VerifiedHistory(folder, source, token, out var unverified);
        var latest = versions.FirstOrDefault(v => v.CreatedUtc <= now);
        if (latest is not null && !IsDue(policy, kind, now, latest.CreatedUtc)) return new(null, unverified, false);
        var published = source.WriteBackup(kind, now, id => Path.Combine(folder, $"{id:N}.moneta"), token);
        var incomplete = false;
        foreach (var old in versions.Where(v => v.CreatedUtc <= now).Skip(policy.VersionsToKeep - 1))
        {
            try
            {
                if (token.IsCancellationRequested) { incomplete = true; break; }
                CheckNotLinked(old.Path);
                if (source.VerifyGeneration(old.Path) != old || source.VerifyGeneration(published.Path) != published)
                    throw ProtectedEnvelope.Failure();
                File.Delete(old.Path);
            }
            catch (Exception error) when (IsLibraryError(error)) { incomplete = true; break; }
        }
        return new(published, unverified, incomplete);
    }
}
