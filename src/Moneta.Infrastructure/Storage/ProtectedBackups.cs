using System.Security.Cryptography;
using System.Text;
using Moneta.Core;

namespace Moneta.Infrastructure.Storage;

public sealed record ProtectedVersion(string Path, Guid Generation, DateTimeOffset CreatedUtc, BackupKind Kind, string Sha256);
public sealed record ProtectedBackupResult(ProtectedVersion? Published, int Unverified, bool RotationIncomplete, int PriorPasswordCount = 0);

public enum ProtectedBackupStatus
{
    VerifiedActiveKey,
    PriorPasswordKey,
    LegacySaltFolder,
    UnverifiedOrDamaged
}

public sealed record ProtectedHistoryEntry(
    string Path,
    Guid Generation,
    DateTimeOffset CreatedUtc,
    BackupKind Kind,
    string? Sha256,
    long Length,
    ProtectedBackupStatus Status,
    int? SchemaVersion = null,
    string? Diagnostic = null);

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

    /// <summary>
    /// Confidential folder key derived solely from the encrypted BackupFamilyId.
    /// Stable across moves, renames, migrations, restores and password rotations,
    /// while uncorrelatable from the external MONETASE v1 header.
    /// </summary>
    internal static string ComputeProtectedFamilyKey(Guid backupFamilyId)
    {
        if (backupFamilyId == Guid.Empty) throw Error(DocumentError.InvalidData, L.Get("MonetaFile.EmptyDocumentId"));
        var material = Encoding.UTF8.GetBytes("Moneta/protected-backup-family/v1:" + backupFamilyId.ToString("D"));
        try { return Convert.ToHexString(SHA256.HashData(material)); }
        finally { CryptographicOperations.ZeroMemory(material); }
    }

    internal string BackupGroup => ComputeProtectedFamilyKey(Snapshot.BackupFamilyId);
    internal string LegacySaltBackupGroup => Convert.ToHexString(SHA256.HashData(Key.Salt));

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

    internal ProtectedVersion VerifyGeneration(string path) => VerifyGenerationWithSnapshot(path).Version;

    internal (ProtectedVersion Version, FinancialDocument Snapshot) VerifyGenerationWithSnapshot(string path)
    {
        RejectCompanions(path);
        return WithDecryptedReadOnly(path, Key, backup: true, expectedFingerprint: null, (db, header, hash) =>
        {
            var snapshot = ReadValidated(db, true);
            if (snapshot.Id != Snapshot.Id || snapshot.BackupFamilyId != Snapshot.BackupFamilyId)
                throw ProtectedEnvelope.Failure();
            return (new ProtectedVersion(path, header.Generation, header.CreatedUtc, header.Kind, hash), snapshot);
        });
    }

    public static ProtectedVersion InspectProtectedBackup(string path, ReadOnlySpan<char> password) =>
        InspectProtectedBackupWithSnapshot(path, password).Version;

    internal static (ProtectedVersion Version, FinancialDocument Snapshot) InspectProtectedBackupWithSnapshot(
        string path, ReadOnlySpan<char> password)
    {
        path = ValidatePath(path, true);
        RejectCompanions(path);
        var header = ProtectedEnvelope.ReadHeader(path, backup: true);
        using var key = ProtectionKey.Derive(password, header.Salt);
        return WithDecryptedReadOnly(path, key, backup: true, expectedFingerprint: null, (db, verifiedHeader, hash) =>
        {
            var snapshot = ReadValidated(db, true);
            return (new ProtectedVersion(path, verifiedHeader.Generation, verifiedHeader.CreatedUtc, verifiedHeader.Kind, hash), snapshot);
        });
    }

    public static MonetaFile RestoreProtected(string source, string destination, ReadOnlySpan<char> password,
        ProtectedVersion? expected = null, bool detachBackupFamily = false)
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
        if (detachBackupFamily)
        {
            var detachedFamily = Guid.NewGuid();
            AssignBackupFamilyId(db, detachedFamily);
            snapshot = ReadValidated(db);
        }
        using var restoredKey = ProtectionKey.Derive(password);
        return PublishNew(destination, restoredKey, db, snapshot, () => CheckOriginal(source, actual.Sha256));
    }
}

public sealed partial class BackupLibrary
{
    private sealed record CachedProtectedVersion(Guid DocumentId, string BackupGroup, ProtectedVersion Version);
    private const int MaxVerifiedProtectedCacheEntries = 256;
    private readonly Dictionary<string, CachedProtectedVersion> _verifiedProtectedCache = new(StringComparer.OrdinalIgnoreCase);

    private static string SecureFolderForFamily(BackupPolicy policy, Guid backupFamilyId, bool create = true)
    {
        var folder = Path.Combine(Root(policy), "secure-" + MonetaFile.ComputeProtectedFamilyKey(backupFamilyId));
        CheckNotLinked(folder);
        if (create) Directory.CreateDirectory(folder);
        return folder;
    }

    private static string SecureFolder(BackupPolicy policy, MonetaFile source)
    {
        GuardOutsideLibrary(policy, source.FilePath);
        return SecureFolderForFamily(policy, source.Snapshot.BackupFamilyId, create: true);
    }

    private static string? LegacySaltFolderIfPresent(BackupPolicy policy, MonetaFile source)
    {
        var legacyGroup = source.LegacySaltBackupGroup;
        if (string.Equals(legacyGroup, source.BackupGroup, StringComparison.OrdinalIgnoreCase)) return null;
        var legacyFolder = Path.Combine(Root(policy), "secure-" + legacyGroup);
        CheckNotLinked(legacyFolder);
        return Directory.Exists(legacyFolder) ? legacyFolder : null;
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

    private List<ProtectedVersion> VerifiedHistory(string folder, MonetaFile source, CancellationToken token, out int unverified, out int priorPassword)
    {
        unverified = 0;
        priorPassword = 0;
        var versions = new List<ProtectedVersion>();
        foreach (var path in Directory.EnumerateFiles(folder, "*.moneta"))
        {
            token.ThrowIfCancellationRequested();
            try
            {
                CheckNotLinked(path);
                var header = ProtectedEnvelope.ReadHeader(path, backup: true);
                if (Path.GetFileName(path) != $"{header.Generation:N}.moneta")
                {
                    EvictVerified(path);
                    unverified++;
                    continue;
                }
                if (!source.MatchesSalt(header.Salt))
                {
                    // Valid archive sealed under a previous password of the same family: preserved, never rotated out.
                    EvictVerified(path);
                    priorPassword++;
                    continue;
                }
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
        return VerifiedHistory(folder, source, token, out unverified, out _);
    }

    /// <summary>
    /// Lists all protected generations belonging to the family: active-key verified archives,
    /// prior-password archives retained in the same family folder, read-only legacy pre-M58
    /// salt-keyed archives if present, and any unverified or damaged files. Never deletes any file.
    /// </summary>
    public IReadOnlyList<ProtectedHistoryEntry> ProtectedHistoryDetailed(BackupPolicy policy, MonetaFile source,
        CancellationToken token = default)
    {
        var folder = SecureFolder(policy, source);
        var entries = new List<ProtectedHistoryEntry>();
        using (var gate = Enter(folder))
        {
            foreach (var path in Directory.EnumerateFiles(folder, "*.moneta"))
            {
                token.ThrowIfCancellationRequested();
                entries.Add(InspectProtectedHistoryFile(path, source, isLegacyFolder: false));
            }
        }
        if (LegacySaltFolderIfPresent(policy, source) is { } legacyFolder)
        {
            using var legacyGate = Enter(legacyFolder);
            foreach (var path in Directory.EnumerateFiles(legacyFolder, "*.moneta"))
            {
                token.ThrowIfCancellationRequested();
                entries.Add(InspectProtectedHistoryFile(path, source, isLegacyFolder: true));
            }
        }
        return entries.OrderByDescending(e => e.CreatedUtc).ThenByDescending(e => e.Generation).ToList();
    }

    private ProtectedHistoryEntry InspectProtectedHistoryFile(string path, MonetaFile source, bool isLegacyFolder)
    {
        long length = 0;
        try
        {
            CheckNotLinked(path);
            length = new FileInfo(path).Length;
            var header = ProtectedEnvelope.ReadHeader(path, backup: true);
            if (Path.GetFileName(path) != $"{header.Generation:N}.moneta")
                return new(path, header.Generation, header.CreatedUtc, header.Kind, null, length,
                    ProtectedBackupStatus.UnverifiedOrDamaged, Diagnostic: L.Get("BackupLibrary.InvalidVersion"));
            if (!source.MatchesSalt(header.Salt))
            {
                return new(path, header.Generation, header.CreatedUtc, header.Kind, null, length,
                    isLegacyFolder ? ProtectedBackupStatus.LegacySaltFolder : ProtectedBackupStatus.PriorPasswordKey);
            }
            var (verified, snapshot) = source.VerifyGenerationWithSnapshot(path);
            CacheVerified(path, source, verified);
            return new(path, verified.Generation, verified.CreatedUtc, verified.Kind, verified.Sha256, length,
                isLegacyFolder ? ProtectedBackupStatus.LegacySaltFolder : ProtectedBackupStatus.VerifiedActiveKey,
                SchemaVersion: snapshot.SchemaVersion);
        }
        catch (Exception error) when (IsLibraryError(error))
        {
            EvictVerified(path);
            return new(path, Guid.Empty, default, BackupKind.Manual, null, length,
                ProtectedBackupStatus.UnverifiedOrDamaged, Diagnostic: error.Message);
        }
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
        var priorPassword = 0;
        var candidates = new List<(string Path, EnvelopeHeader Header)>();
        foreach (var path in Directory.EnumerateFiles(folder, "*.moneta"))
        {
            token.ThrowIfCancellationRequested();
            try
            {
                CheckNotLinked(path);
                var header = ProtectedEnvelope.ReadHeader(path, backup: true);
                if (Path.GetFileName(path) != $"{header.Generation:N}.moneta")
                {
                    EvictVerified(path);
                    unverified++;
                }
                else if (!source.MatchesSalt(header.Salt))
                {
                    // Valid archive sealed under a previous password of the same family: preserved untouched.
                    EvictVerified(path);
                    priorPassword++;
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
                        return new(null, unverified, false, priorPassword);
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
        if (latest is not null && !IsDue(policy, kind, now, latest.CreatedUtc)) return new(null, unverified, false, priorPassword);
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
        return new(published, unverified, incomplete, priorPassword);
    }
}
