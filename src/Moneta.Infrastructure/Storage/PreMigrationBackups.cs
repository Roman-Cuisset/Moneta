using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Data.Sqlite;
using Moneta.Core;

namespace Moneta.Infrastructure.Storage;

public enum PreMigrationBackupRole { PreMigration }

public enum PreMigrationIntegrityStatus
{
    Verified,
    MissingArchive,
    CorruptOrModified,
    InvalidMetadata,
    Inaccessible
}

/// <summary>
/// Technical metadata for a pre-migration backup.
/// For protected dossiers, BackupFamilyId and DocumentId MUST remain null so no
/// sensitive or externally correlatable metadata is ever written in cleartext.
/// </summary>
public sealed record PreMigrationMetadata(
    [property: JsonRequired] int FormatVersion,
    [property: JsonRequired] Guid MigrationId,
    [property: JsonRequired] string FamilyFolderKey,
    [property: JsonRequired] bool IsProtected,
    [property: JsonRequired] int SourceSchemaVersion,
    [property: JsonRequired] int TargetSchemaVersion,
    [property: JsonRequired] DateTimeOffset CreatedUtc,
    [property: JsonRequired] bool Verified,
    [property: JsonRequired] string Sha256,
    [property: JsonRequired] long Length,
    [property: JsonRequired] PreMigrationBackupRole Role,
    [property: JsonRequired] string ArchiveFileName,
    Guid? BackupFamilyId = null,
    Guid? DocumentId = null);

public sealed record PreMigrationRetentionStatus(
    DateTimeOffset EffectiveCreatedUtc,
    DateTimeOffset EarliestEligibleUtc,
    TimeSpan Elapsed,
    TimeSpan RemainingAge,
    bool HasMinimumAgeMet,
    bool HasIndependentVerifiedNewFormatBackup,
    string? IndependentNewFormatBackupPath,
    DateTimeOffset? IndependentNewFormatBackupCreatedUtc,
    bool IsEligibleForExplicitDeletion);

public sealed record PreMigrationBackupEntry(
    Guid MigrationId,
    PreMigrationMetadata? Metadata,
    string DirectoryPath,
    string ArchivePath,
    PreMigrationIntegrityStatus Integrity,
    PreMigrationRetentionStatus? Retention,
    string StatusMessage);

public sealed record PreMigrationBackupCreated(
    Guid MigrationId,
    string DirectoryPath,
    string ArchivePath,
    string MetadataPath,
    PreMigrationMetadata Metadata);

public sealed partial class BackupLibrary
{
    public static readonly TimeSpan MinimumPreMigrationRetention = TimeSpan.FromDays(30);
    private const int PreMigrationFormatVersion = 1;
    private const string PreMigrationDirectoryName = "pre-migration";
    private const string PreMigrationMetaName = "pre-migration.json";
    private static readonly string[] PlainPreMigrationFiles = [ArchiveName, ManifestName, PreMigrationMetaName];
    private static readonly string[] ProtectedPreMigrationFiles = [ArchiveName, PreMigrationMetaName];

    private static string PreMigrationRoot(BackupPolicy policy, Guid backupFamilyId, bool isProtected, bool create)
    {
        var familyFolder = isProtected
            ? SecureFolderForFamily(policy, backupFamilyId, create)
            : Folder(policy, backupFamilyId);
        if (create) Directory.CreateDirectory(familyFolder);
        var root = Path.Combine(familyFolder, PreMigrationDirectoryName);
        CheckNotLinked(root);
        if (create) Directory.CreateDirectory(root);
        return root;
    }

    private static string PreMigrationFamilyFolderKey(Guid backupFamilyId, bool isProtected) =>
        isProtected
            ? "secure-" + MonetaFile.ComputeProtectedFamilyKey(backupFamilyId)
            : backupFamilyId.ToString("N", CultureInfo.InvariantCulture);

    private static string PreMigrationEntryName(Guid migrationId) =>
        "pm-" + migrationId.ToString("N", CultureInfo.InvariantCulture);

    internal PreMigrationBackupCreated CreatePlainPreMigrationBackup(
        BackupPolicy policy,
        SqliteConnection legacySource,
        FinancialDocument legacySnapshot,
        int targetSchemaVersion,
        Guid migrationId,
        CancellationToken cancellation = default)
    {
        policy.Validate();
        if (migrationId == Guid.Empty) throw new ArgumentException("Missing migration identifier.", nameof(migrationId));
        if (legacySnapshot.SchemaVersion < 1 || legacySnapshot.SchemaVersion >= targetSchemaVersion)
            throw new DocumentException(DocumentError.InvalidData, L.Get("MonetaBackup.TheDocumentDoesNotRequireCopyMigration"));
        cancellation.ThrowIfCancellationRequested();

        var familyId = legacySnapshot.BackupFamilyId;
        var familyFolder = Folder(policy, familyId);
        Directory.CreateDirectory(familyFolder);
        using var gate = Enter(familyFolder);
        var root = PreMigrationRoot(policy, familyId, isProtected: false, create: true);
        var staging = Path.Combine(root, ".pending-" + PreMigrationEntryName(migrationId));
        var published = Path.Combine(root, PreMigrationEntryName(migrationId));
        if (Directory.Exists(staging) || File.Exists(staging) || Directory.Exists(published) || File.Exists(published))
            throw new DocumentException(DocumentError.DestinationExists, L.Get("BackupLibrary.AVersionWithThisIdentifierAlreadyExists"));

        Directory.CreateDirectory(staging);
        var ownsStaging = true;
        try
        {
            var archive = Path.Combine(staging, ArchiveName);
            var backupResult = MonetaBackup.CreatePreMigrationArchive(legacySource, legacySnapshot, archive, cancellation);
            var inspected = MonetaBackup.Inspect(archive);
            if (inspected.Backup.DocumentId != legacySnapshot.Id ||
                inspected.Snapshot.SchemaVersion != legacySnapshot.SchemaVersion ||
                !string.Equals(inspected.Backup.Sha256, backupResult.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new DocumentException(DocumentError.VerificationFailed, L.Get("MonetaBackup.TheCompleteDataOfTheBackupDoesNot"));

            var now = time.GetUtcNow().ToUniversalTime();
            var metadata = new PreMigrationMetadata(
                PreMigrationFormatVersion,
                migrationId,
                PreMigrationFamilyFolderKey(familyId, isProtected: false),
                IsProtected: false,
                legacySnapshot.SchemaVersion,
                targetSchemaVersion,
                now,
                Verified: true,
                backupResult.Sha256,
                inspected.Length,
                PreMigrationBackupRole.PreMigration,
                ArchiveName,
                BackupFamilyId: familyId,
                DocumentId: legacySnapshot.Id);

            var metaPath = Path.Combine(staging, PreMigrationMetaName);
            using (var stream = new FileStream(metaPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, metadata, Json);
                stream.Flush(flushToDisk: true);
            }

            cancellation.ThrowIfCancellationRequested();
            Directory.Move(staging, published);
            ownsStaging = false;
            return new PreMigrationBackupCreated(
                migrationId,
                published,
                Path.Combine(published, ArchiveName),
                Path.Combine(published, PreMigrationMetaName),
                metadata);
        }
        finally
        {
            if (ownsStaging) CleanOwnedBundle(staging, PlainPreMigrationFiles);
        }
    }

    internal PreMigrationBackupCreated CreateProtectedPreMigrationBackup(
        BackupPolicy policy,
        string sourcePath,
        string expectedSourceSha256,
        Guid backupFamilyId,
        int sourceSchemaVersion,
        int targetSchemaVersion,
        Guid migrationId,
        CancellationToken cancellation = default)
    {
        policy.Validate();
        if (migrationId == Guid.Empty) throw new ArgumentException("Missing migration identifier.", nameof(migrationId));
        if (sourceSchemaVersion < 1 || sourceSchemaVersion >= targetSchemaVersion)
            throw new DocumentException(DocumentError.InvalidData, L.Get("MonetaBackup.TheDocumentDoesNotRequireCopyMigration"));
        GuardOutsideLibrary(policy, sourcePath);
        cancellation.ThrowIfCancellationRequested();

        var familyFolder = SecureFolderForFamily(policy, backupFamilyId, create: true);
        using var gate = Enter(familyFolder);
        var root = PreMigrationRoot(policy, backupFamilyId, isProtected: true, create: true);
        var staging = Path.Combine(root, ".pending-" + PreMigrationEntryName(migrationId));
        var published = Path.Combine(root, PreMigrationEntryName(migrationId));
        if (Directory.Exists(staging) || File.Exists(staging) || Directory.Exists(published) || File.Exists(published))
            throw new DocumentException(DocumentError.DestinationExists, L.Get("BackupLibrary.AVersionWithThisIdentifierAlreadyExists"));

        Directory.CreateDirectory(staging);
        var ownsStaging = true;
        try
        {
            var archive = Path.Combine(staging, ArchiveName);
            using (var output = new FileStream(archive, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                MonetaFile.CopyFileWithProbe(sourcePath, output);

            cancellation.ThrowIfCancellationRequested();
            MonetaFile.CheckOriginal(archive, expectedSourceSha256);
            MonetaFile.CheckOriginal(sourcePath, expectedSourceSha256);
            _ = ProtectedEnvelope.ReadHeader(archive, backup: false);
            var length = new FileInfo(archive).Length;

            var now = time.GetUtcNow().ToUniversalTime();
            // Protected pre-migration metadata deliberately omits DocumentId, BackupFamilyId, document name,
            // paths, and snapshot digests to avoid any cleartext leakage or external correlation.
            var metadata = new PreMigrationMetadata(
                PreMigrationFormatVersion,
                migrationId,
                PreMigrationFamilyFolderKey(backupFamilyId, isProtected: true),
                IsProtected: true,
                sourceSchemaVersion,
                targetSchemaVersion,
                now,
                Verified: true,
                expectedSourceSha256,
                length,
                PreMigrationBackupRole.PreMigration,
                ArchiveName,
                BackupFamilyId: null,
                DocumentId: null);

            var metaPath = Path.Combine(staging, PreMigrationMetaName);
            using (var stream = new FileStream(metaPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, metadata, Json);
                stream.Flush(flushToDisk: true);
            }

            cancellation.ThrowIfCancellationRequested();
            Directory.Move(staging, published);
            ownsStaging = false;
            return new PreMigrationBackupCreated(
                migrationId,
                published,
                Path.Combine(published, ArchiveName),
                Path.Combine(published, PreMigrationMetaName),
                metadata);
        }
        finally
        {
            if (ownsStaging) CleanOwnedBundle(staging, ProtectedPreMigrationFiles);
        }
    }

    public IReadOnlyList<PreMigrationBackupEntry> ListPlainPreMigrationBackups(
        BackupPolicy policy,
        FinancialDocument activeDocument,
        string activeDocumentPath,
        DateTimeOffset? dbMigrationAppliedUtc = null,
        string? externalVerifiedBackupPath = null,
        CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(activeDocument);
        policy.Validate();
        var familyId = activeDocument.BackupFamilyId;
        var root = PreMigrationRoot(policy, familyId, isProtected: false, create: false);
        if (!Directory.Exists(root)) return [];
        using var gate = Enter(Folder(policy, familyId));
        return EnumeratePreMigrationEntries(
            policy, root, familyId, isProtected: false,
            activePlain: activeDocument, activeProtected: null,
            activeDocumentPath, dbMigrationAppliedUtc, externalVerifiedBackupPath, default, cancellation);
    }

    public IReadOnlyList<PreMigrationBackupEntry> ListProtectedPreMigrationBackups(
        BackupPolicy policy,
        MonetaFile activeProtected,
        DateTimeOffset? dbMigrationAppliedUtc = null,
        string? externalVerifiedBackupPath = null,
        ReadOnlySpan<char> externalProtectedPassword = default,
        CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(activeProtected);
        if (!activeProtected.IsProtected)
            throw new DocumentException(DocumentError.ProtectionRequired, L.Get("Security.Export"));
        policy.Validate();
        var familyId = activeProtected.Snapshot.BackupFamilyId;
        var root = PreMigrationRoot(policy, familyId, isProtected: true, create: false);
        if (!Directory.Exists(root)) return [];
        using var gate = Enter(SecureFolderForFamily(policy, familyId, create: false));
        return EnumeratePreMigrationEntries(
            policy, root, familyId, isProtected: true,
            activePlain: null, activeProtected: activeProtected,
            activeProtected.FilePath, dbMigrationAppliedUtc, externalVerifiedBackupPath, externalProtectedPassword, cancellation);
    }

    private List<PreMigrationBackupEntry> EnumeratePreMigrationEntries(
        BackupPolicy policy,
        string root,
        Guid familyId,
        bool isProtected,
        FinancialDocument? activePlain,
        MonetaFile? activeProtected,
        string activeDocumentPath,
        DateTimeOffset? dbMigrationAppliedUtc,
        string? externalVerifiedBackupPath,
        ReadOnlySpan<char> externalProtectedPassword,
        CancellationToken cancellation)
    {
        var results = new List<PreMigrationBackupEntry>();
        var now = time.GetUtcNow().ToUniversalTime();
        var expectedKey = PreMigrationFamilyFolderKey(familyId, isProtected);
        var independentCache = new Dictionary<int, (string? Path, DateTimeOffset? CreatedUtc)>();

        foreach (var dir in Directory.EnumerateDirectories(root))
        {
            cancellation.ThrowIfCancellationRequested();
            var name = Path.GetFileName(dir);
            if (!name.StartsWith("pm-", StringComparison.Ordinal)) continue;
            var parsedId = name.Length == 35 && Guid.TryParseExact(name[3..], "N", out var id) ? id : Guid.Empty;
            var entry = InspectPreMigrationEntry(
                policy, dir, parsedId, expectedKey, familyId, isProtected,
                activePlain, activeProtected, activeDocumentPath, dbMigrationAppliedUtc,
                externalVerifiedBackupPath, externalProtectedPassword, now, independentCache, cancellation);
            results.Add(entry);
        }

        return results
            .OrderByDescending(e => e.Metadata?.CreatedUtc ?? DateTimeOffset.MinValue)
            .ThenByDescending(e => e.MigrationId)
            .ToList();
    }

    private PreMigrationBackupEntry InspectPreMigrationEntry(
        BackupPolicy policy,
        string dir,
        Guid expectedMigrationId,
        string expectedFamilyKey,
        Guid familyId,
        bool isProtected,
        FinancialDocument? activePlain,
        MonetaFile? activeProtected,
        string activeDocumentPath,
        DateTimeOffset? dbMigrationAppliedUtc,
        string? externalVerifiedBackupPath,
        ReadOnlySpan<char> externalProtectedPassword,
        DateTimeOffset now,
        Dictionary<int, (string? Path, DateTimeOffset? CreatedUtc)> independentCache,
        CancellationToken cancellation)
    {
        var archivePath = Path.Combine(dir, ArchiveName);
        PreMigrationMetadata? metadata;
        try
        {
            CheckNotLinked(dir);
            var metaPath = Path.Combine(dir, PreMigrationMetaName);
            CheckNotLinked(metaPath);
            if (!File.Exists(metaPath))
                return new(expectedMigrationId, null, dir, archivePath, PreMigrationIntegrityStatus.InvalidMetadata, null,
                    L.Get("PreMigration.InvalidMetadata"));
            using var stream = File.OpenRead(metaPath);
            if (stream.Length is <= 0 or > 16384)
                return new(expectedMigrationId, null, dir, archivePath, PreMigrationIntegrityStatus.InvalidMetadata, null,
                    L.Get("PreMigration.InvalidMetadata"));
            metadata = JsonSerializer.Deserialize<PreMigrationMetadata>(stream, Json);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new(expectedMigrationId, null, dir, archivePath, PreMigrationIntegrityStatus.Inaccessible, null, ex.Message);
        }
        catch (JsonException)
        {
            return new(expectedMigrationId, null, dir, archivePath, PreMigrationIntegrityStatus.InvalidMetadata, null,
                L.Get("PreMigration.InvalidMetadata"));
        }

        if (!IsValidPreMigrationMetadata(metadata, expectedMigrationId, expectedFamilyKey, familyId, isProtected))
            return new(expectedMigrationId, metadata, dir, archivePath, PreMigrationIntegrityStatus.InvalidMetadata, null,
                L.Get("PreMigration.InvalidMetadata"));

        archivePath = Path.Combine(dir, metadata!.ArchiveFileName);
        var integrity = CheckPreMigrationArchiveIntegrity(archivePath, metadata);

        // Find or reuse live verification of an independent backup at >= TargetSchemaVersion.
        if (!independentCache.TryGetValue(metadata.TargetSchemaVersion, out var independent))
        {
            independent = FindIndependentVerifiedNewFormatBackup(
                policy, familyId, isProtected, activePlain, activeProtected,
                metadata.TargetSchemaVersion, activeDocumentPath, archivePath,
                now, externalVerifiedBackupPath, externalProtectedPassword, cancellation);
            independentCache[metadata.TargetSchemaVersion] = independent;
        }
        else if (independent.Path is not null &&
                 string.Equals(Path.GetFullPath(independent.Path), Path.GetFullPath(archivePath), StringComparison.OrdinalIgnoreCase))
        {
            independent = (null, null);
        }

        var retention = EvaluateRetention(metadata, dbMigrationAppliedUtc, now, independent.Path, independent.CreatedUtc, integrity);
        var statusMessage = DescribePreMigrationStatus(integrity, retention);
        return new(metadata.MigrationId, metadata, dir, archivePath, integrity, retention, statusMessage);
    }

    private static bool IsValidPreMigrationMetadata(
        PreMigrationMetadata? m,
        Guid expectedMigrationId,
        string expectedFamilyKey,
        Guid familyId,
        bool isProtected)
    {
        if (m is null ||
            m.FormatVersion != PreMigrationFormatVersion ||
            m.MigrationId == Guid.Empty ||
            (expectedMigrationId != Guid.Empty && m.MigrationId != expectedMigrationId) ||
            !string.Equals(m.FamilyFolderKey, expectedFamilyKey, StringComparison.Ordinal) ||
            m.IsProtected != isProtected ||
            m.Role != PreMigrationBackupRole.PreMigration ||
            m.SourceSchemaVersion < 1 ||
            m.TargetSchemaVersion <= m.SourceSchemaVersion ||
            m.TargetSchemaVersion > MonetaFile.CurrentSchemaVersion ||
            m.CreatedUtc == default ||
            m.CreatedUtc.Offset != TimeSpan.Zero ||
            !m.Verified ||
            m.Length <= 0 ||
            m.Sha256 is not { Length: 64 } || !m.Sha256.All(Uri.IsHexDigit) ||
            !string.Equals(m.ArchiveFileName, ArchiveName, StringComparison.Ordinal))
            return false;

        if (isProtected)
        {
            // Protected pre-migration metadata MUST never store cleartext IDs.
            if (m.BackupFamilyId is not null || m.DocumentId is not null)
                return false;
        }
        else
        {
            if (m.BackupFamilyId != familyId || m.DocumentId is null || m.DocumentId == Guid.Empty)
                return false;
        }
        return true;
    }

    private static PreMigrationIntegrityStatus CheckPreMigrationArchiveIntegrity(string archivePath, PreMigrationMetadata metadata)
    {
        try
        {
            CheckNotLinked(archivePath);
            if (!File.Exists(archivePath))
                return PreMigrationIntegrityStatus.MissingArchive;
            var info = new FileInfo(archivePath);
            if (info.Length != metadata.Length)
                return PreMigrationIntegrityStatus.CorruptOrModified;

            if (metadata.IsProtected)
            {
                _ = ProtectedEnvelope.ReadHeader(archivePath, backup: false);
                var actualHash = MonetaFile.HashFile(archivePath);
                return string.Equals(actualHash, metadata.Sha256, StringComparison.OrdinalIgnoreCase)
                    ? PreMigrationIntegrityStatus.Verified
                    : PreMigrationIntegrityStatus.CorruptOrModified;
            }
            else
            {
                CheckNotLinked(archivePath + ".manifest.json");
                if (!File.Exists(archivePath + ".manifest.json"))
                    return PreMigrationIntegrityStatus.CorruptOrModified;
                var actualHash = MonetaFile.HashFile(archivePath);
                if (!string.Equals(actualHash, metadata.Sha256, StringComparison.OrdinalIgnoreCase))
                    return PreMigrationIntegrityStatus.CorruptOrModified;
                var inspected = MonetaBackup.Inspect(archivePath);
                return inspected.Snapshot.SchemaVersion == metadata.SourceSchemaVersion &&
                       inspected.Backup.DocumentId == metadata.DocumentId &&
                       string.Equals(inspected.Backup.Sha256, metadata.Sha256, StringComparison.OrdinalIgnoreCase)
                    ? PreMigrationIntegrityStatus.Verified
                    : PreMigrationIntegrityStatus.CorruptOrModified;
            }
        }
        catch (Exception ex) when (ex is DocumentException or JsonException)
        {
            return PreMigrationIntegrityStatus.CorruptOrModified;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return PreMigrationIntegrityStatus.Inaccessible;
        }
    }

    private static PreMigrationRetentionStatus EvaluateRetention(
        PreMigrationMetadata metadata,
        DateTimeOffset? dbMigrationAppliedUtc,
        DateTimeOffset now,
        string? independentBackupPath,
        DateTimeOffset? independentBackupCreatedUtc,
        PreMigrationIntegrityStatus integrity)
    {
        // Tamper resistance: use the later of pre-migration.json CreatedUtc and the DB's MigrationHistory timestamp.
        var effectiveCreated = dbMigrationAppliedUtc is { } applied && applied.ToUniversalTime() > metadata.CreatedUtc
            ? applied.ToUniversalTime()
            : metadata.CreatedUtc;
        var earliestEligible = effectiveCreated + MinimumPreMigrationRetention;
        var elapsed = now - effectiveCreated;
        var ageMet = now >= effectiveCreated && elapsed >= MinimumPreMigrationRetention;
        var remaining = ageMet ? TimeSpan.Zero : earliestEligible - now;
        var hasNewFormatBackup = !string.IsNullOrWhiteSpace(independentBackupPath);
        var eligible = integrity == PreMigrationIntegrityStatus.Verified && ageMet && hasNewFormatBackup;
        return new PreMigrationRetentionStatus(
            effectiveCreated,
            earliestEligible,
            elapsed < TimeSpan.Zero ? TimeSpan.Zero : elapsed,
            remaining,
            ageMet,
            hasNewFormatBackup,
            independentBackupPath,
            independentBackupCreatedUtc,
            eligible);
    }

    private (string? Path, DateTimeOffset? CreatedUtc) FindIndependentVerifiedNewFormatBackup(
        BackupPolicy policy,
        Guid familyId,
        bool isProtected,
        FinancialDocument? activePlain,
        MonetaFile? activeProtected,
        int targetSchemaVersion,
        string activeDocumentPath,
        string preMigrationArchivePath,
        DateTimeOffset now,
        string? externalVerifiedBackupPath,
        ReadOnlySpan<char> externalProtectedPassword,
        CancellationToken cancellation)
    {
        var activeFull = Path.GetFullPath(activeDocumentPath);
        var preMigFull = Path.GetFullPath(preMigrationArchivePath);
        var preMigRootFull = Path.GetFullPath(PreMigrationRoot(policy, familyId, isProtected, create: false));

        bool IsIndependentPath(string candidate)
        {
            var full = Path.GetFullPath(candidate);
            if (string.Equals(full, activeFull, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(full, preMigFull, StringComparison.OrdinalIgnoreCase))
                return false;
            var rel = Path.GetRelativePath(preMigRootFull, full);
            if (!Path.IsPathRooted(rel) && rel != ".." && !rel.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                return false;
            return true;
        }

        if (!isProtected)
        {
            var folder = Folder(policy, familyId);
            foreach (var entry in Enumerate(folder, familyId))
            {
                cancellation.ThrowIfCancellationRequested();
                if (entry.Version is not { } v || v.SchemaVersion < targetSchemaVersion || v.CreatedUtc > now)
                    continue;
                var candidateArchive = Path.Combine(entry.DirectoryPath, ArchiveName);
                if (!IsIndependentPath(candidateArchive)) continue;
                try
                {
                    var verified = VerifyVersion(entry.DirectoryPath, v);
                    if (verified.Snapshot.SchemaVersion >= targetSchemaVersion &&
                        verified.Snapshot.BackupFamilyId == familyId &&
                        (activePlain is null || verified.Snapshot.Id == activePlain.Id))
                        return (candidateArchive, v.CreatedUtc);
                }
                catch (Exception ex) when (IsLibraryError(ex)) { }
            }

            if (!string.IsNullOrWhiteSpace(externalVerifiedBackupPath) && IsIndependentPath(externalVerifiedBackupPath))
            {
                try
                {
                    CheckNotLinked(externalVerifiedBackupPath);
                    var verified = MonetaBackup.Inspect(externalVerifiedBackupPath);
                    if (verified.Snapshot.SchemaVersion >= targetSchemaVersion &&
                        verified.Snapshot.BackupFamilyId == familyId &&
                        (activePlain is null || verified.Snapshot.Id == activePlain.Id))
                        return (Path.GetFullPath(externalVerifiedBackupPath), File.GetLastWriteTimeUtc(externalVerifiedBackupPath));
                }
                catch (Exception ex) when (IsLibraryError(ex)) { }
            }
            return (null, null);
        }
        else
        {
            if (activeProtected is not null)
            {
                var folder = SecureFolderForFamily(policy, familyId, create: false);
                if (Directory.Exists(folder))
                {
                    var candidates = new List<(string Path, DateTimeOffset CreatedUtc)>();
                    foreach (var path in Directory.EnumerateFiles(folder, "*.moneta"))
                    {
                        cancellation.ThrowIfCancellationRequested();
                        if (!IsIndependentPath(path)) continue;
                        try
                        {
                            CheckNotLinked(path);
                            var header = ProtectedEnvelope.ReadHeader(path, backup: true);
                            if (Path.GetFileName(path) == $"{header.Generation:N}.moneta" &&
                                activeProtected.MatchesSalt(header.Salt) &&
                                header.CreatedUtc <= now)
                                candidates.Add((path, header.CreatedUtc));
                        }
                        catch (Exception ex) when (IsLibraryError(ex)) { }
                    }
                    candidates.Sort((a, b) => b.CreatedUtc.CompareTo(a.CreatedUtc));
                    foreach (var (path, _) in candidates)
                    {
                        cancellation.ThrowIfCancellationRequested();
                        try
                        {
                            var (version, snapshot) = activeProtected.VerifyGenerationWithSnapshot(path);
                            if (snapshot.SchemaVersion >= targetSchemaVersion &&
                                snapshot.BackupFamilyId == familyId &&
                                snapshot.Id == activeProtected.Snapshot.Id &&
                                version.CreatedUtc <= now)
                                return (path, version.CreatedUtc);
                        }
                        catch (Exception ex) when (IsLibraryError(ex)) { }
                    }
                }
            }

            if (!string.IsNullOrWhiteSpace(externalVerifiedBackupPath) && IsIndependentPath(externalVerifiedBackupPath))
            {
                try
                {
                    CheckNotLinked(externalVerifiedBackupPath);
                    if (!externalProtectedPassword.IsEmpty)
                    {
                        var (version, snapshot) = MonetaFile.InspectProtectedBackupWithSnapshot(externalVerifiedBackupPath, externalProtectedPassword);
                        if (snapshot.SchemaVersion >= targetSchemaVersion &&
                            snapshot.BackupFamilyId == familyId &&
                            (activeProtected is null || snapshot.Id == activeProtected.Snapshot.Id) &&
                            version.CreatedUtc <= now)
                            return (Path.GetFullPath(externalVerifiedBackupPath), version.CreatedUtc);
                    }
                    else if (activeProtected is not null)
                    {
                        var (version, snapshot) = activeProtected.VerifyGenerationWithSnapshot(externalVerifiedBackupPath);
                        if (snapshot.SchemaVersion >= targetSchemaVersion &&
                            snapshot.BackupFamilyId == familyId &&
                            snapshot.Id == activeProtected.Snapshot.Id &&
                            version.CreatedUtc <= now)
                            return (Path.GetFullPath(externalVerifiedBackupPath), version.CreatedUtc);
                    }
                }
                catch (Exception ex) when (IsLibraryError(ex)) { }
            }
            return (null, null);
        }
    }

    public BackupInspection VerifyPlainPreMigrationBackup(BackupPolicy policy, Guid backupFamilyId, Guid migrationId)
    {
        policy.Validate();
        var familyFolder = Folder(policy, backupFamilyId);
        using var gate = Enter(familyFolder);
        var dir = Path.Combine(PreMigrationRoot(policy, backupFamilyId, isProtected: false, create: false), PreMigrationEntryName(migrationId));
        var meta = ReadStrictPreMigrationMetadata(dir, migrationId, backupFamilyId, isProtected: false);
        var archive = Path.Combine(dir, meta.ArchiveFileName);
        var inspected = MonetaBackup.Inspect(archive);
        if (inspected.Snapshot.SchemaVersion != meta.SourceSchemaVersion ||
            inspected.Backup.DocumentId != meta.DocumentId ||
            inspected.Length != meta.Length ||
            !string.Equals(inspected.Backup.Sha256, meta.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new DocumentException(DocumentError.VerificationFailed, L.Get("PreMigration.VerificationMismatch"));
        return inspected;
    }

    public FinancialDocument VerifyProtectedPreMigrationBackup(BackupPolicy policy, Guid backupFamilyId, Guid migrationId, ReadOnlySpan<char> password)
    {
        policy.Validate();
        var familyFolder = SecureFolderForFamily(policy, backupFamilyId, create: false);
        using var gate = Enter(familyFolder);
        var dir = Path.Combine(PreMigrationRoot(policy, backupFamilyId, isProtected: true, create: false), PreMigrationEntryName(migrationId));
        var meta = ReadStrictPreMigrationMetadata(dir, migrationId, backupFamilyId, isProtected: true);
        var archive = Path.Combine(dir, meta.ArchiveFileName);
        MonetaFile.RejectCompanions(archive);
        var header = ProtectedEnvelope.ReadHeader(archive, backup: false);
        using var key = ProtectionKey.Derive(password, header.Salt);
        return MonetaFile.WithDecryptedReadOnly(archive, key, backup: false, expectedFingerprint: meta.Sha256, (db, _, _) =>
        {
            var snapshot = MonetaFile.ReadValidated(db, allowVersion1: true);
            if (snapshot.SchemaVersion != meta.SourceSchemaVersion || snapshot.BackupFamilyId != backupFamilyId)
                throw new DocumentException(DocumentError.VerificationFailed, L.Get("PreMigration.VerificationMismatch"));
            return snapshot;
        });
    }

    public void RestorePlainPreMigrationBackup(BackupPolicy policy, Guid backupFamilyId, Guid migrationId, string destination, bool detachBackupFamily = false)
    {
        GuardOutsideLibrary(policy, destination);
        var familyFolder = Folder(policy, backupFamilyId);
        using var gate = Enter(familyFolder);
        var dir = Path.Combine(PreMigrationRoot(policy, backupFamilyId, isProtected: false, create: false), PreMigrationEntryName(migrationId));
        var meta = ReadStrictPreMigrationMetadata(dir, migrationId, backupFamilyId, isProtected: false);
        var archive = Path.Combine(dir, meta.ArchiveFileName);
        MonetaFile.CheckOriginal(archive, meta.Sha256);
        using var restored = MonetaBackup.Restore(archive, destination, detachBackupFamily);
    }

    public void RestoreProtectedPreMigrationBackup(
        BackupPolicy policy,
        Guid backupFamilyId,
        Guid migrationId,
        string destination,
        ReadOnlySpan<char> password,
        bool upgradeToCurrent = true,
        bool detachBackupFamily = false)
    {
        GuardOutsideLibrary(policy, destination);
        destination = MonetaFile.ValidatePath(destination, mustExist: false);
        var familyFolder = SecureFolderForFamily(policy, backupFamilyId, create: false);
        using var gate = Enter(familyFolder);
        var dir = Path.Combine(PreMigrationRoot(policy, backupFamilyId, isProtected: true, create: false), PreMigrationEntryName(migrationId));
        var meta = ReadStrictPreMigrationMetadata(dir, migrationId, backupFamilyId, isProtected: true);
        var archive = Path.Combine(dir, meta.ArchiveFileName);
        MonetaFile.RejectCompanions(archive);
        var header = ProtectedEnvelope.ReadHeader(archive, backup: false);
        using var key = ProtectionKey.Derive(password, header.Salt);
        if (!upgradeToCurrent && !detachBackupFamily)
        {
            // Verify decryption & integrity first, then publish exact original protected bytes.
            _ = MonetaFile.WithDecryptedReadOnly(archive, key, backup: false, expectedFingerprint: meta.Sha256, (db, _, _) =>
            {
                var snap = MonetaFile.ReadValidated(db, allowVersion1: true);
                if (snap.SchemaVersion != meta.SourceSchemaVersion || snap.BackupFamilyId != backupFamilyId)
                    throw new DocumentException(DocumentError.VerificationFailed, L.Get("PreMigration.VerificationMismatch"));
                return true;
            });
            using var destGate = MonetaFile.AcquireOwnership(destination);
            var temp = Path.Combine(Path.GetDirectoryName(destination)!, $".{Guid.NewGuid():N}.part");
            var owned = false;
            try
            {
                using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    owned = true;
                    MonetaFile.CopyFileWithProbe(archive, output);
                }
                MonetaFile.CheckOriginal(temp, meta.Sha256);
                MonetaFile.CheckOriginal(archive, meta.Sha256);
                File.Move(temp, destination, overwrite: false);
                owned = false;
            }
            finally
            {
                if (owned) try { File.Delete(temp); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
            return;
        }

        using var db = MonetaFile.OpenDecryptedConnection(archive, key, backup: false, expectedFingerprint: meta.Sha256, out _, out _, readOnly: false);
        var original = MonetaFile.ReadValidated(db, allowVersion1: true);
        if (original.SchemaVersion != meta.SourceSchemaVersion || original.BackupFamilyId != backupFamilyId)
            throw new DocumentException(DocumentError.VerificationFailed, L.Get("PreMigration.VerificationMismatch"));
        var snapshot = MonetaBackup.Upgrade(db, original);
        if (detachBackupFamily)
        {
            var detached = Guid.NewGuid();
            MonetaFile.AssignBackupFamilyId(db, detached);
            snapshot = MonetaFile.ReadValidated(db);
        }
        using var restoredKey = ProtectionKey.Derive(password);
        using var published = MonetaFile.PublishNew(destination, restoredKey, db, snapshot, () => MonetaFile.CheckOriginal(archive, meta.Sha256));
    }

    /// <summary>
    /// Explicitly deletes a pre-migration backup for a plain dossier ONLY if the user explicitly
    /// confirmed AND both mandatory retention conditions are satisfied (>= 30 days AND an
    /// independent verified backup in the new format exists).
    /// </summary>
    public void DeletePlainPreMigrationBackup(
        BackupPolicy policy,
        FinancialDocument activeDocument,
        string activeDocumentPath,
        Guid migrationId,
        bool userConfirmed,
        DateTimeOffset? dbMigrationAppliedUtc = null,
        string? externalVerifiedBackupPath = null,
        CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(activeDocument);
        if (!userConfirmed)
            throw new DocumentException(DocumentError.InvalidData, L.Get("PreMigration.ExplicitConfirmationRequired"));
        policy.Validate();
        var familyId = activeDocument.BackupFamilyId;
        var familyFolder = Folder(policy, familyId);
        using var gate = Enter(familyFolder);
        var root = PreMigrationRoot(policy, familyId, isProtected: false, create: false);
        var dir = Path.Combine(root, PreMigrationEntryName(migrationId));
        if (!Directory.Exists(dir))
            throw new DocumentException(DocumentError.MissingFile, L.Get("MonetaFile.TheRequestedFileDoesNotExist"));
        var entry = InspectPreMigrationEntry(
            policy, dir, migrationId, PreMigrationFamilyFolderKey(familyId, isProtected: false), familyId,
            isProtected: false, activeDocument, null, activeDocumentPath, dbMigrationAppliedUtc,
            externalVerifiedBackupPath, default, time.GetUtcNow().ToUniversalTime(), new(), cancellation);
        EnforcePreMigrationDeletionPolicy(entry);
        RetirePreMigrationDirectory(root, dir, migrationId, PlainPreMigrationFiles);
    }

    /// <summary>
    /// Explicitly deletes a pre-migration backup for a protected dossier ONLY if the user explicitly
    /// confirmed AND both mandatory retention conditions are satisfied (>= 30 days AND an
    /// independent verified backup in the new format exists).
    /// </summary>
    public void DeleteProtectedPreMigrationBackup(
        BackupPolicy policy,
        MonetaFile activeProtected,
        Guid migrationId,
        bool userConfirmed,
        DateTimeOffset? dbMigrationAppliedUtc = null,
        string? externalVerifiedBackupPath = null,
        ReadOnlySpan<char> externalProtectedPassword = default,
        CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(activeProtected);
        if (!activeProtected.IsProtected)
            throw new DocumentException(DocumentError.ProtectionRequired, L.Get("Security.Export"));
        if (!userConfirmed)
            throw new DocumentException(DocumentError.InvalidData, L.Get("PreMigration.ExplicitConfirmationRequired"));
        policy.Validate();
        var familyId = activeProtected.Snapshot.BackupFamilyId;
        var familyFolder = SecureFolderForFamily(policy, familyId, create: false);
        using var gate = Enter(familyFolder);
        var root = PreMigrationRoot(policy, familyId, isProtected: true, create: false);
        var dir = Path.Combine(root, PreMigrationEntryName(migrationId));
        if (!Directory.Exists(dir))
            throw new DocumentException(DocumentError.MissingFile, L.Get("MonetaFile.TheRequestedFileDoesNotExist"));
        var entry = InspectPreMigrationEntry(
            policy, dir, migrationId, PreMigrationFamilyFolderKey(familyId, isProtected: true), familyId,
            isProtected: true, null, activeProtected, activeProtected.FilePath, dbMigrationAppliedUtc,
            externalVerifiedBackupPath, externalProtectedPassword, time.GetUtcNow().ToUniversalTime(), new(), cancellation);
        EnforcePreMigrationDeletionPolicy(entry);
        RetirePreMigrationDirectory(root, dir, migrationId, ProtectedPreMigrationFiles);
    }

    private static void EnforcePreMigrationDeletionPolicy(PreMigrationBackupEntry entry)
    {
        if (entry.Integrity != PreMigrationIntegrityStatus.Verified || entry.Retention is null)
            throw new DocumentException(DocumentError.VerificationFailed, L.Get("PreMigration.CannotDeleteUnverified"));
        if (!entry.Retention.HasMinimumAgeMet)
            throw new DocumentException(DocumentError.VerificationFailed,
                L.Format("PreMigration.RetentionAgeNotMet", (int)Math.Ceiling(entry.Retention.RemainingAge.TotalDays)));
        if (!entry.Retention.HasIndependentVerifiedNewFormatBackup)
            throw new DocumentException(DocumentError.VerificationFailed, L.Get("PreMigration.NewFormatBackupRequired"));
        if (!entry.Retention.IsEligibleForExplicitDeletion)
            throw new DocumentException(DocumentError.VerificationFailed, L.Get("PreMigration.NotEligibleForDeletion"));
    }

    private static void RetirePreMigrationDirectory(string root, string dir, Guid migrationId, string[] ownedFiles)
    {
        CheckNotLinked(dir);
        if (Directory.EnumerateFileSystemEntries(dir).Any(path =>
        {
            var attrs = File.GetAttributes(path);
            return (attrs & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0 ||
                   Array.IndexOf(ownedFiles, Path.GetFileName(path)) < 0;
        }))
            throw new DocumentException(DocumentError.VerificationFailed, L.Get("PreMigration.UnknownFilesPresent"));

        var retired = Path.Combine(root, ".retired-" + PreMigrationEntryName(migrationId));
        Directory.Move(dir, retired);
        foreach (var file in ownedFiles)
        {
            var full = Path.Combine(retired, file);
            if (File.Exists(full)) File.Delete(full);
        }
        Directory.Delete(retired);
    }

    private static PreMigrationMetadata ReadStrictPreMigrationMetadata(string dir, Guid migrationId, Guid familyId, bool isProtected)
    {
        CheckNotLinked(dir);
        var metaPath = Path.Combine(dir, PreMigrationMetaName);
        CheckNotLinked(metaPath);
        if (!File.Exists(metaPath))
            throw new DocumentException(DocumentError.VerificationFailed, L.Get("PreMigration.InvalidMetadata"));
        using var stream = File.OpenRead(metaPath);
        if (stream.Length is <= 0 or > 16384)
            throw new DocumentException(DocumentError.VerificationFailed, L.Get("PreMigration.InvalidMetadata"));
        PreMigrationMetadata? meta;
        try { meta = JsonSerializer.Deserialize<PreMigrationMetadata>(stream, Json); }
        catch (JsonException ex) { throw new DocumentException(DocumentError.VerificationFailed, L.Get("PreMigration.InvalidMetadata"), ex); }
        if (!IsValidPreMigrationMetadata(meta, migrationId, PreMigrationFamilyFolderKey(familyId, isProtected), familyId, isProtected))
            throw new DocumentException(DocumentError.VerificationFailed, L.Get("PreMigration.InvalidMetadata"));
        return meta!;
    }

    private static string DescribePreMigrationStatus(PreMigrationIntegrityStatus integrity, PreMigrationRetentionStatus retention)
    {
        if (integrity != PreMigrationIntegrityStatus.Verified)
            return integrity switch
            {
                PreMigrationIntegrityStatus.MissingArchive => L.Get("PreMigration.StatusMissing"),
                PreMigrationIntegrityStatus.CorruptOrModified => L.Get("PreMigration.StatusCorrupt"),
                PreMigrationIntegrityStatus.InvalidMetadata => L.Get("PreMigration.InvalidMetadata"),
                _ => L.Get("PreMigration.StatusInaccessible")
            };
        if (retention.IsEligibleForExplicitDeletion)
            return L.Get("PreMigration.StatusEligible");
        if (!retention.HasMinimumAgeMet && !retention.HasIndependentVerifiedNewFormatBackup)
            return L.Format("PreMigration.StatusWaitingBoth", Math.Max(1, (int)Math.Ceiling(retention.RemainingAge.TotalDays)));
        if (!retention.HasMinimumAgeMet)
            return L.Format("PreMigration.StatusWaitingAge", Math.Max(1, (int)Math.Ceiling(retention.RemainingAge.TotalDays)));
        return L.Get("PreMigration.StatusWaitingBackup");
    }
}
