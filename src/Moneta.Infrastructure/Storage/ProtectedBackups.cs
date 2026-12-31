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
        // Verify the committed file on disk still matches our verified in-memory Connection
        // without re-reading and decrypting the entire archive before sealing.
        VerifyCommittedUnmodified();
        string? path = null;
        var published = PublishEncryptedWithMeta("", Connection, key, Snapshot, null, token.ThrowIfCancellationRequested, kind, now,
            id => path = choosePath(id));
        if (HashFile(path!) != published.Hash) throw ProtectedEnvelope.Failure();
        return new ProtectedVersion(path!, published.Generation, published.Created, kind, published.Hash);
    }

    internal ProtectedVersion VerifyGeneration(string path)
    {
        RejectCompanions(path);
        return WithDecryptedReadOnly(path, Key, backup: true, expectedFingerprint: null, (db, header, hash) =>
        {
            if (ReadValidated(db, true).Id != Snapshot.Id) throw ProtectedEnvelope.Failure();
            return new ProtectedVersion(path, header.Generation, header.CreatedUtc, header.Kind, hash);
        });
    }

    public static ProtectedVersion InspectProtectedBackup(string path, ReadOnlySpan<char> password)
    {
        path = ValidatePath(path, true);
        RejectCompanions(path);
        var header = ProtectedEnvelope.ReadHeader(path, backup: true);
        using var key = ProtectionKey.Derive(password, header.Salt);
        return WithDecryptedReadOnly(path, key, backup: true, expectedFingerprint: null, (db, verifiedHeader, hash) =>
        {
            _ = ReadValidated(db, true);
            return new ProtectedVersion(path, verifiedHeader.Generation, verifiedHeader.CreatedUtc, verifiedHeader.Kind, hash);
        });
    }

    public static MonetaFile RestoreProtected(string source, string destination, ReadOnlySpan<char> password,
        ProtectedVersion? expected = null)
    {
        destination = ValidatePath(destination, false);
        source = ValidatePath(source, true);
        RejectCompanions(source);
        using var file = File.OpenRead(source);
        var header = ProtectedEnvelope.ReadHeader(source, backup: true);
        using var key = ProtectionKey.Derive(password, header.Salt);
        using var db = OpenDecryptedConnection(source, key, backup: true, expectedFingerprint: null, out var verifiedHeader, out var hash, readOnly: false);
        var actual = new ProtectedVersion(source, verifiedHeader.Generation, verifiedHeader.CreatedUtc, verifiedHeader.Kind, hash);
        if (expected is not null && expected != actual) throw ProtectedEnvelope.Failure();
        var snapshot = MonetaBackup.Upgrade(db, ReadValidated(db, true));
        using var restoredKey = ProtectionKey.Derive(password);
        return PublishNew(destination, restoredKey, db, snapshot, () => CheckOriginal(source, actual.Sha256));
    }
}

public sealed partial class BackupLibrary
{
    private sealed record CachedProtectedVersion(Guid DocumentId, string BackupGroup, ProtectedVersion Version);
    private const int MaxVerifiedProtectedCacheEntries = 256;
    private readonly Dictionary<string, CachedProtectedVersion> _verifiedProtectedCache = new(StringComparer.OrdinalIgnoreCase);

    private static string SecureFolder(BackupPolicy policy, MonetaFile source)
    {
        GuardOutsideLibrary(policy, source.FilePath);
        var folder = Path.Combine(Root(policy), "secure-" + source.BackupGroup);
        CheckNotLinked(folder);
        Directory.CreateDirectory(folder);
        return folder;
    }

    private void CacheVerified(string path, MonetaFile source, ProtectedVersion version)
    {
        var full = Path.GetFullPath(path);
        lock (_verifiedProtectedCache)
        {
            if (_verifiedProtectedCache.Count >= MaxVerifiedProtectedCacheEntries && !_verifiedProtectedCache.ContainsKey(full))
                _verifiedProtectedCache.Clear();
            _verifiedProtectedCache[full] = new CachedProtectedVersion(source.Snapshot.Id, source.BackupGroup, version);
        }
    }

    private void EvictVerified(string path)
    {
        var full = Path.GetFullPath(path);
        lock (_verifiedProtectedCache) _verifiedProtectedCache.Remove(full);
    }

    private ProtectedVersion VerifyGenerationWithCache(string path, MonetaFile source)
    {
        CheckNotLinked(path);
        var full = Path.GetFullPath(path);
        CachedProtectedVersion? cached;
        lock (_verifiedProtectedCache) _verifiedProtectedCache.TryGetValue(full, out cached);
        if (cached is not null && cached.DocumentId == source.Snapshot.Id && cached.BackupGroup == source.BackupGroup)
        {
            if (source.MatchesVerifiedBackupFile(path, cached.Version))
                return cached.Version with { Path = path };
            EvictVerified(path);
        }
        var verified = source.VerifyGeneration(path);
        if (Path.GetFileName(path) == $"{verified.Generation:N}.moneta")
            CacheVerified(path, source, verified);
        return verified;
    }

    private List<ProtectedVersion> VerifiedHistory(string folder, MonetaFile source, CancellationToken token, out int unverified)
    {
        unverified = 0;
        var versions = new List<ProtectedVersion>();
        foreach (var path in Directory.EnumerateFiles(folder, "*.moneta"))
        {
            token.ThrowIfCancellationRequested();
            try
            {
                var version = VerifyGenerationWithCache(path, source);
                if (Path.GetFileName(path) != $"{version.Generation:N}.moneta") unverified++;
                else versions.Add(version);
            }
            catch (Exception error) when (IsLibraryError(error))
            {
                EvictVerified(path);
                unverified++;
            }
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
        token.ThrowIfCancellationRequested();
        if (kind != BackupKind.Manual && (!policy.Enabled || !(kind == BackupKind.Daily ? policy.Daily : policy.AfterSave)))
            return new(null, 0, false);
        var folder = SecureFolder(policy, source);
        using var gate = Enter(folder);
        var now = time.GetUtcNow();
        var unverified = 0;
        var candidates = new List<(string Path, EnvelopeHeader Header)>();
        foreach (var path in Directory.EnumerateFiles(folder, "*.moneta"))
        {
            token.ThrowIfCancellationRequested();
            try
            {
                CheckNotLinked(path);
                var header = ProtectedEnvelope.ReadHeader(path, backup: true);
                if (Path.GetFileName(path) != $"{header.Generation:N}.moneta" || !source.MatchesSalt(header.Salt))
                {
                    EvictVerified(path);
                    unverified++;
                }
                else
                {
                    candidates.Add((path, header));
                }
            }
            catch (Exception error) when (IsLibraryError(error))
            {
                EvictVerified(path);
                unverified++;
            }
        }
        candidates.Sort((a, b) => b.Header.CreatedUtc.CompareTo(a.Header.CreatedUtc));

        // Fast no-op check for scheduled triggers: verify only the latest non-future candidate
        // when its timestamp shows no new backup is due, falling back to older candidates if damaged.
        var verifiedMap = new Dictionary<string, ProtectedVersion>(StringComparer.OrdinalIgnoreCase);
        var failedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (kind != BackupKind.Manual)
        {
            foreach (var candidate in candidates)
            {
                token.ThrowIfCancellationRequested();
                if (candidate.Header.CreatedUtc > now) continue;
                if (IsDue(policy, kind, now, candidate.Header.CreatedUtc)) break;
                try
                {
                    var version = VerifyGenerationWithCache(candidate.Path, source);
                    verifiedMap[candidate.Path] = version;
                    if (version.CreatedUtc <= now && !IsDue(policy, kind, now, version.CreatedUtc))
                        return new(null, unverified, false);
                }
                catch (Exception error) when (IsLibraryError(error))
                {
                    EvictVerified(candidate.Path);
                    failedPaths.Add(candidate.Path);
                    unverified++;
                }
            }
        }

        var versions = new List<ProtectedVersion>(candidates.Count);
        foreach (var candidate in candidates)
        {
            token.ThrowIfCancellationRequested();
            if (failedPaths.Contains(candidate.Path)) continue;
            if (verifiedMap.TryGetValue(candidate.Path, out var already))
            {
                versions.Add(already);
                continue;
            }
            try
            {
                var version = VerifyGenerationWithCache(candidate.Path, source);
                if (Path.GetFileName(candidate.Path) != $"{version.Generation:N}.moneta") unverified++;
                else versions.Add(version);
            }
            catch (Exception error) when (IsLibraryError(error))
            {
                EvictVerified(candidate.Path);
                unverified++;
            }
        }
        versions.Sort((a, b) => b.CreatedUtc.CompareTo(a.CreatedUtc));
        var latest = versions.FirstOrDefault(v => v.CreatedUtc <= now);
        if (latest is not null && !IsDue(policy, kind, now, latest.CreatedUtc)) return new(null, unverified, false);
        var published = source.WriteBackup(kind, now, id => Path.Combine(folder, $"{id:N}.moneta"), token);
        CacheVerified(published.Path, source, published);
        var incomplete = false;
        foreach (var old in versions.Where(v => v.CreatedUtc <= now).Skip(policy.VersionsToKeep - 1))
        {
            try
            {
                if (token.IsCancellationRequested) { incomplete = true; break; }
                CheckNotLinked(old.Path);
                if (VerifyGenerationWithCache(old.Path, source) != old || VerifyGenerationWithCache(published.Path, source) != published)
                    throw ProtectedEnvelope.Failure();
                File.Delete(old.Path);
                EvictVerified(old.Path);
            }
            catch (Exception error) when (IsLibraryError(error)) { incomplete = true; break; }
        }
        return new(published, unverified, incomplete);
    }
}
