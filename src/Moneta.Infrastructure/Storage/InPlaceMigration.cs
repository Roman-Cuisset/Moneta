using System.Globalization;
using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using Moneta.Core;

namespace Moneta.Infrastructure.Storage;

public enum MigrationStep
{
    IdentifySource,
    CheckPermissionsAndLocks,
    CheckDiskSpace,
    CreateAndVerifyPreMigrationBackup,
    PrepareTemporaryWorkspace,
    RunTransactionalMigration,
    ValidateStructureAndData,
    ReplaceOriginalFile,
    VerifyFinalFile,
    CleanTemporaryFiles,
    Complete
}

public sealed record MigrationAssessment(
    string TargetPath,
    MonetaFormat Format,
    int SourceSchemaVersion,
    int TargetSchemaVersion,
    bool NeedsMigration,
    bool CanMigrateInPlace,
    bool CanFallbackToCopy,
    bool RequiresRecoveryFirst,
    RecoveryReport? Recovery,
    long RequiredTargetDriveBytes,
    long AvailableTargetDriveBytes,
    long RequiredBackupDriveBytes,
    long AvailableBackupDriveBytes,
    string? BlockingReason,
    string? TechnicalDetails);

public sealed record InPlaceMigrationResult(
    MonetaFile OpenedDocument,
    Guid MigrationId,
    int SourceSchemaVersion,
    int TargetSchemaVersion,
    PreMigrationBackupCreated PreMigrationBackup,
    bool CleanupComplete,
    string? CleanupWarning);

/// <summary>
/// 12-step atomic in-place schema migration for plain SQLite and protected MONETASE v1 dossiers.
/// Always creates and verifies a 30-day retained pre-migration backup before modifying or replacing the target.
/// </summary>
public static class InPlaceMigration
{
    // Test seams for deterministic interruption, disk-full, and File.Replace fallback qualification.
    internal static readonly AsyncLocal<Action<string>?> MigrationProbe = new();
    internal static readonly AsyncLocal<Func<string, long>?> FreeSpaceProbe = new();
    internal static readonly AsyncLocal<Func<string, string, string, bool>?> ReplaceFileOverride = new();

    private const long MinTargetFreeBytes = 8L * 1024 * 1024;
    private const long MinBackupFreeBytes = 8L * 1024 * 1024;

    public static MigrationAssessment Assess(string path, BackupPolicy policy, ReadOnlySpan<char> password = default)
    {
        policy.Validate();
        var fullTarget = MonetaFile.ValidatePath(path, mustExist: true);

        // 0. Check for unresolved recovery state first.
        var recovery = MigrationRecovery.Inspect(fullTarget);
        if (recovery.Status != RecoveryStatus.None)
        {
            return new MigrationAssessment(
                fullTarget, MonetaFormat.Invalid, 0, MonetaFile.CurrentSchemaVersion,
                NeedsMigration: false, CanMigrateInPlace: false, CanFallbackToCopy: false,
                RequiresRecoveryFirst: true, Recovery: recovery,
                0, 0, 0, 0, recovery.Headline, recovery.TechnicalDetails);
        }

        // 1. Identify format and source schema.
        var format = MonetaFile.Identify(fullTarget);
        if (format == MonetaFormat.FutureProtected)
            throw new DocumentException(DocumentError.UnsupportedVersion, L.Get("MonetaFile.VersionOfTheFileUnknownOrMoreRecent"));
        if (format is not (MonetaFormat.Sqlite or MonetaFormat.Protected))
            throw new DocumentException(DocumentError.InvalidFormat, L.Get("Security.InvalidFileFormat"));

        int sourceSchema;
        if (format == MonetaFormat.Sqlite)
        {
            MonetaFile.ValidateSignature(fullTarget);
            using var conn = MonetaFile.OpenConnection(fullTarget, readOnly: true);
            var snap = MonetaFile.ReadValidated(conn, allowVersion1: true);
            sourceSchema = snap.SchemaVersion;
        }
        else
        {
            MonetaFile.RejectCompanions(fullTarget);
            var header = ProtectedEnvelope.ReadHeader(fullTarget, backup: false);
            if (password.IsEmpty)
                throw new DocumentException(DocumentError.AuthenticationFailed, L.Get("Security.Authentication"));
            using var key = ProtectionKey.Derive(password, header.Salt);
            sourceSchema = MonetaFile.WithDecryptedReadOnly(fullTarget, key, backup: false, expectedFingerprint: null, (db, _, _) =>
                MonetaFile.ReadValidated(db, allowVersion1: true).SchemaVersion);
        }

        if (sourceSchema > MonetaFile.CurrentSchemaVersion)
            throw new DocumentException(DocumentError.UnsupportedVersion, L.Get("MonetaFile.VersionOfTheFileUnknownOrMoreRecent"));
        if (sourceSchema == MonetaFile.CurrentSchemaVersion)
        {
            return new MigrationAssessment(
                fullTarget, format, sourceSchema, MonetaFile.CurrentSchemaVersion,
                NeedsMigration: false, CanMigrateInPlace: false, CanFallbackToCopy: false,
                RequiresRecoveryFirst: false, Recovery: null,
                0, 0, 0, 0, null, null);
        }

        // 2 & 3. Compute space requirements and check permissions/locks/writable storage.
        var (reqTarget, availTarget, reqBackup, availBackup) = ComputeDiskSpace(fullTarget, policy);

        string? blocking = null;
        string? tech = null;
        var canFallback = true;

        try { BackupLibrary.GuardOutsideLibrary(policy, fullTarget); }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            blocking = ex.Message;
            tech = ex.ToString();
        }

        if (blocking is null)
        {
            var attrs = File.GetAttributes(fullTarget);
            if ((attrs & FileAttributes.ReadOnly) != 0)
            {
                blocking = L.Get("Migration.BlockedReadOnly");
                tech = $"Target file has ReadOnly attribute: {fullTarget}";
            }
        }

        if (blocking is null && !ProbeDirectoryWritable(Path.GetDirectoryName(fullTarget)!, out var dirErr))
        {
            blocking = L.Get("Migration.BlockedDirectoryNotWritable");
            tech = dirErr;
        }

        if (blocking is null)
        {
            try
            {
                using var lease = MonetaFile.AcquireOwnership(fullTarget);
                using var exclusive = new FileStream(fullTarget, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            }
            catch (DocumentException ex)
            {
                blocking = ex.Message;
                tech = ex.ToString();
                if (ex.Error == DocumentError.InUse) canFallback = true;
            }
            catch (UnauthorizedAccessException ex)
            {
                blocking = L.Get("Migration.BlockedAccessDenied");
                tech = ex.Message;
            }
            catch (IOException ex)
            {
                blocking = L.Get("Migration.BlockedLocked");
                tech = ex.Message;
            }
        }

        if (blocking is null)
        {
            try
            {
                var root = BackupLibrary.Root(policy);
                Directory.CreateDirectory(root);
                if (!ProbeDirectoryWritable(root, out var bkErr))
                {
                    blocking = L.Get("Migration.BlockedBackupDirNotWritable");
                    tech = bkErr;
                }
            }
            catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
            {
                blocking = L.Get("Migration.BlockedBackupDirNotWritable");
                tech = ex.Message;
            }
        }

        if (blocking is null && (availTarget < reqTarget || availBackup < reqBackup))
        {
            blocking = L.Format("Migration.BlockedDiskSpace",
                FormatByteCount(Math.Max(reqTarget, reqBackup)),
                FormatByteCount(Math.Min(availTarget, availBackup)));
            tech = $"TargetDrive: need {reqTarget} B, avail {availTarget} B; BackupDrive: need {reqBackup} B, avail {availBackup} B.";
        }

        return new MigrationAssessment(
            fullTarget, format, sourceSchema, MonetaFile.CurrentSchemaVersion,
            NeedsMigration: true,
            CanMigrateInPlace: blocking is null,
            CanFallbackToCopy: canFallback,
            RequiresRecoveryFirst: false,
            Recovery: null,
            reqTarget, availTarget, reqBackup, availBackup,
            blocking, tech);
    }

    public static InPlaceMigrationResult MigratePlainInPlace(
        string path,
        BackupPolicy policy,
        Action<MigrationStep>? progress = null,
        CancellationToken cancellation = default,
        TimeProvider? clock = null)
    {
        policy.Validate();
        progress?.Invoke(MigrationStep.IdentifySource);
        var fullTarget = MonetaFile.ValidatePath(path, mustExist: true);
        EnsureNoPendingRecovery(fullTarget);
        BackupLibrary.GuardOutsideLibrary(policy, fullTarget);
        if (MonetaFile.Identify(fullTarget) != MonetaFormat.Sqlite)
            throw new DocumentException(DocumentError.InvalidFormat, L.Get("MonetaFile.ThisSqliteDatabaseDoesNotBelongToMoneta"));
        MonetaFile.ValidateSignature(fullTarget);

        progress?.Invoke(MigrationStep.CheckPermissionsAndLocks);
        cancellation.ThrowIfCancellationRequested();
        EnsureWritableTargetAndDirectory(fullTarget);

        var ownership = MonetaFile.AcquireOwnership(fullTarget);
        var ownsLease = true;
        var migrationId = Guid.NewGuid();
        var dir = Path.GetDirectoryName(fullTarget)!;
        var targetName = Path.GetFileName(fullTarget);
        var journalPath = MigrationRecovery.JournalPathFor(fullTarget);
        var tempMigratedName = $".{targetName}.{migrationId:N}.migrated.tmp";
        var swapBackupName = $".{targetName}.{migrationId:N}.pre-swap.bak";
        var tempMigratedPath = Path.Combine(dir, tempMigratedName);
        var swapBackupPath = Path.Combine(dir, swapBackupName);
        var library = new BackupLibrary(clock);
        var nowUtc = (clock ?? TimeProvider.System).GetUtcNow().ToUniversalTime();

        var swapped = false;
        MigrationJournal? journal = null;

        try
        {
            // Verify no concurrent external reader/writer holds the file before starting.
            using (var exclusiveCheck = new FileStream(fullTarget, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }

            progress?.Invoke(MigrationStep.CheckDiskSpace);
            EnsureSufficientDiskSpace(fullTarget, policy);

            string originalSha256;
            long originalLength;
            string? originalWalSha256 = null;
            FinancialDocument originalSnapshot;
            string originalDigest;
            PreMigrationBackupCreated preMigrationBackup;
            string expectedMigratedDigest;
            FinancialDocument migratedSnapshot;

            // Keep source read-locked while creating the certified pre-migration backup and staging temp copy.
            // Hash any pre-existing -wal file BEFORE SQLite opens it (SQLite's Windows VFS opens -wal with
            // ReadWrite sharing which would otherwise conflict with File.OpenRead's FileShare.Read).
            using (var sourceBytes = new FileStream(fullTarget, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                originalLength = sourceBytes.Length;
                originalSha256 = HashStream(sourceBytes);
                var walPath = fullTarget + "-wal";
                if (File.Exists(walPath) && new FileInfo(walPath).Length > 0)
                    originalWalSha256 = MonetaFile.HashFile(walPath);

                using var sourceConn = MonetaFile.OpenStableRead(sourceBytes);

                originalSnapshot = MonetaFile.ReadValidated(sourceConn, allowVersion1: true);
                if (originalSnapshot.SchemaVersion is < 1 or >= MonetaFile.CurrentSchemaVersion)
                    throw new DocumentException(DocumentError.InvalidData, L.Get("MonetaBackup.TheDocumentDoesNotRequireCopyMigration"));
                originalDigest = MonetaBackup.Digest(originalSnapshot);

                // Step 4: Write journal PreparingBackup, create & verify pre-migration backup.
                progress?.Invoke(MigrationStep.CreateAndVerifyPreMigrationBackup);
                cancellation.ThrowIfCancellationRequested();

                journal = new MigrationJournal(
                    MigrationRecovery.JournalFormatVersion,
                    migrationId,
                    IsProtected: false,
                    originalSnapshot.SchemaVersion,
                    MonetaFile.CurrentSchemaVersion,
                    targetName,
                    nowUtc,
                    MigrationJournalPhase.PreparingBackup,
                    originalSha256,
                    originalLength,
                    OriginalWalSha256: originalWalSha256);
                MigrationRecovery.WriteJournalAtomic(journalPath, journal);
                MigrationProbe.Value?.Invoke("before-backup");

                preMigrationBackup = library.CreatePlainPreMigrationBackup(
                    policy, sourceConn, originalSnapshot, MonetaFile.CurrentSchemaVersion, migrationId, cancellation);
                MigrationProbe.Value?.Invoke("during-backup");

                journal = journal with
                {
                    Phase = MigrationJournalPhase.BackupVerified,
                    PreMigrationBackupPath = preMigrationBackup.ArchivePath,
                    PreMigrationBackupSha256 = preMigrationBackup.Metadata.Sha256,
                    PreMigrationMetaPath = preMigrationBackup.MetadataPath
                };
                MigrationRecovery.WriteJournalAtomic(journalPath, journal);
                MigrationProbe.Value?.Invoke("after-backup");

                // Step 5 & 6: Stage and migrate transactionally in same directory as target.
                progress?.Invoke(MigrationStep.PrepareTemporaryWorkspace);
                cancellation.ThrowIfCancellationRequested();
                journal = journal with
                {
                    Phase = MigrationJournalPhase.MigratingTemp,
                    TempMigratedFileName = tempMigratedName,
                    BackupSwapFileName = swapBackupName
                };
                MigrationRecovery.WriteJournalAtomic(journalPath, journal);

                progress?.Invoke(MigrationStep.RunTransactionalMigration);
                using (new FileStream(tempMigratedPath, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { }
                var copied = MonetaBackup.CopyDatabase(sourceConn, tempMigratedPath, allowLegacy: true);
                if (!string.Equals(originalDigest, MonetaBackup.Digest(copied), StringComparison.OrdinalIgnoreCase))
                    throw new DocumentException(DocumentError.VerificationFailed, L.Get("MonetaBackup.TheCopyBeforeMigrationDiffersFromTheSource"));
                MigrationProbe.Value?.Invoke("during-migrate");

                migratedSnapshot = MonetaBackup.UpgradeCopy(tempMigratedPath, copied);
                using (var flush = new FileStream(tempMigratedPath, FileMode.Open, FileAccess.ReadWrite, FileShare.Read))
                    flush.Flush(flushToDisk: true);

                // Ensure source did not change while copying.
                if (!string.Equals(originalSha256, HashStream(sourceBytes), StringComparison.OrdinalIgnoreCase))
                    throw new DocumentException(DocumentError.VerificationFailed, L.Get("MonetaBackup.TheSourceDocumentChangedDuringTheMigration"));
            }

            // Step 7 & 8: Independent structural + functional + data preservation verification.
            progress?.Invoke(MigrationStep.ValidateStructureAndData);
            cancellation.ThrowIfCancellationRequested();
            expectedMigratedDigest = MonetaBackup.Digest(migratedSnapshot);
            using (var check = MonetaFile.OpenConnection(tempMigratedPath, readOnly: true))
            {
                var verified = MonetaFile.ReadValidated(check);
                if (verified.SchemaVersion != MonetaFile.CurrentSchemaVersion ||
                    verified.Id != originalSnapshot.Id ||
                    verified.BackupFamilyId != originalSnapshot.BackupFamilyId ||
                    !string.Equals(expectedMigratedDigest, MonetaBackup.Digest(verified), StringComparison.OrdinalIgnoreCase))
                    throw new DocumentException(DocumentError.VerificationFailed, L.Get("MonetaBackup.TheReOpeningOfTheCopyChangedIts"));
            }
            // Confirm pre-migration backup is still intact on disk before proceeding.
            MonetaFile.CheckOriginal(preMigrationBackup.ArchivePath, preMigrationBackup.Metadata.Sha256);

            var tempSha256 = MonetaFile.HashFile(tempMigratedPath);
            var tempLength = new FileInfo(tempMigratedPath).Length;
            MigrationProbe.Value?.Invoke("after-migrate");

            journal = journal with
            {
                Phase = MigrationJournalPhase.TempVerified,
                TempMigratedSha256 = tempSha256,
                TempMigratedLength = tempLength
            };
            MigrationRecovery.WriteJournalAtomic(journalPath, journal);
            MigrationProbe.Value?.Invoke("before-swap");

            // Step 9: Pre-swap external-edit & WAL consolidation check, then safe replacement.
            progress?.Invoke(MigrationStep.ReplaceOriginalFile);
            cancellation.ThrowIfCancellationRequested();

            // Verify target was not externally modified between read close and swap.
            if (!string.Equals(MonetaFile.HashFile(fullTarget), originalSha256, StringComparison.OrdinalIgnoreCase))
                throw new DocumentException(DocumentError.VerificationFailed, L.Get("MonetaBackup.TheSourceDocumentChangedDuringTheMigration"));
            if (originalWalSha256 is not null)
            {
                var walPath = fullTarget + "-wal";
                if (!File.Exists(walPath) || !string.Equals(MonetaFile.HashFile(walPath), originalWalSha256, StringComparison.OrdinalIgnoreCase))
                    throw new DocumentException(DocumentError.VerificationFailed, L.Get("MonetaBackup.TheSourceDocumentChangedDuringTheMigration"));
            }

            // Consolidate any SQLite WAL/SHM/journal on the original BEFORE swapping so no old-schema
            // WAL/SHM can ever linger next to the new Schema 15 file.
            string preSwapOriginalSha256 = originalSha256;
            if (StorageCompanions.HasRecoveryFiles(fullTarget))
            {
                using (var consolidate = MonetaFile.OpenConnection(fullTarget, readOnly: false))
                    MonetaBackup.MakeStandalone(consolidate);
                if (StorageCompanions.HasRecoveryFiles(fullTarget))
                    throw new DocumentException(DocumentError.Locked, L.Get("MonetaBackup.TheSqliteCopyCannotBeConsolidated"));
                preSwapOriginalSha256 = MonetaFile.HashFile(fullTarget);
            }

            // Exclusive handle check catches any concurrent reader right before swap.
            using (var preSwapExclusive = new FileStream(fullTarget, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                if (!string.Equals(HashStream(preSwapExclusive), preSwapOriginalSha256, StringComparison.OrdinalIgnoreCase))
                    throw new DocumentException(DocumentError.VerificationFailed, L.Get("MonetaBackup.TheSourceDocumentChangedDuringTheMigration"));
            }

            journal = journal with
            {
                Phase = MigrationJournalPhase.Swapping,
                PreSwapOriginalSha256 = preSwapOriginalSha256
            };
            MigrationRecovery.WriteJournalAtomic(journalPath, journal);
            MigrationProbe.Value?.Invoke("during-swap");

            SafeReplace(tempMigratedPath, fullTarget, swapBackupPath);
            swapped = true;
            MigrationProbe.Value?.Invoke("after-swap");

            journal = journal with { Phase = MigrationJournalPhase.SwapCompleted };
            MigrationRecovery.WriteJournalAtomic(journalPath, journal);

            // Step 10: Final verification of the live destination file + pre-migration backup.
            // Verify read-only BEFORE opening a writable WAL connection so SQLite does not mutate
            // header bytes 18-19/24-27 before FinalVerified & cleanup run.
            progress?.Invoke(MigrationStep.VerifyFinalFile);
            if (!string.Equals(MonetaFile.HashFile(fullTarget), tempSha256, StringComparison.OrdinalIgnoreCase))
                throw new DocumentException(DocumentError.VerificationFailed, L.Get("MonetaBackup.ThePublishedFileDoesNotMatchTheVerified"));

            FinancialDocument finalSnapshot;
            using (var verifyConn = MonetaFile.OpenConnection(fullTarget, readOnly: true))
            {
                finalSnapshot = MonetaFile.ReadValidated(verifyConn);
                if (finalSnapshot.SchemaVersion != MonetaFile.CurrentSchemaVersion ||
                    !string.Equals(expectedMigratedDigest, MonetaBackup.Digest(finalSnapshot), StringComparison.OrdinalIgnoreCase))
                    throw new DocumentException(DocumentError.VerificationFailed, L.Get("MonetaBackup.ThePublishedFileDoesNotMatchTheVerified"));
            }
            MonetaFile.CheckOriginal(preMigrationBackup.ArchivePath, preMigrationBackup.Metadata.Sha256);

            journal = journal with { Phase = MigrationJournalPhase.FinalVerified };
            MigrationRecovery.WriteJournalAtomic(journalPath, journal);

            // Step 11: Controlled cleanup of swapBackup & journal (pre-migration backup stays protected!).
            progress?.Invoke(MigrationStep.CleanTemporaryFiles);
            var (cleanupOk, cleanupWarning) = CleanupAfterFinalVerification(swapBackupPath, tempMigratedPath, journalPath);

            var writable = MonetaFile.OpenConnection(fullTarget, readOnly: false);
            MonetaFile opened;
            try
            {
                finalSnapshot = MonetaFile.ReadValidated(writable);
                opened = MonetaFile.AdoptOpenedPlain(fullTarget, writable, ownership, finalSnapshot);
                ownsLease = false;
            }
            catch
            {
                writable.Dispose();
                throw;
            }

            progress?.Invoke(MigrationStep.Complete);
            return new InPlaceMigrationResult(
                opened, migrationId, originalSnapshot.SchemaVersion, MonetaFile.CurrentSchemaVersion,
                preMigrationBackup, cleanupOk, cleanupWarning);
        }
        catch (Exception ex)
        {
            // Clean up ONLY when we have NOT swapped and we failed safely before swap;
            // if swap started or failed mid-way, preserve journal & files for deterministic recovery!
            if (!swapped && journal is not null && journal.Phase < MigrationJournalPhase.Swapping)
            {
                TryCleanBeforeSwapFailure(tempMigratedPath, journalPath, journal);
            }
            if (ex is DocumentException or OperationCanceledException) throw;
            throw MonetaFile.Translate(ex, DocumentError.WriteFailed);
        }
        finally
        {
            if (ownsLease) ownership.Dispose();
        }
    }

    public static InPlaceMigrationResult MigrateProtectedInPlace(
        string path,
        ReadOnlySpan<char> password,
        BackupPolicy policy,
        Action<MigrationStep>? progress = null,
        CancellationToken cancellation = default,
        TimeProvider? clock = null)
    {
        policy.Validate();
        progress?.Invoke(MigrationStep.IdentifySource);
        var fullTarget = MonetaFile.ValidatePath(path, mustExist: true);
        EnsureNoPendingRecovery(fullTarget);
        BackupLibrary.GuardOutsideLibrary(policy, fullTarget);
        var format = MonetaFile.Identify(fullTarget);
        if (format == MonetaFormat.FutureProtected)
            throw new DocumentException(DocumentError.UnsupportedVersion, L.Get("MonetaFile.VersionOfTheFileUnknownOrMoreRecent"));
        if (format != MonetaFormat.Protected)
            throw new DocumentException(DocumentError.InvalidFormat, L.Get("Security.InvalidFileFormat"));
        MonetaFile.RejectCompanions(fullTarget);

        progress?.Invoke(MigrationStep.CheckPermissionsAndLocks);
        cancellation.ThrowIfCancellationRequested();
        EnsureWritableTargetAndDirectory(fullTarget);

        var ownership = MonetaFile.AcquireOwnership(fullTarget);
        var ownsLease = true;
        var migrationId = Guid.NewGuid();
        var dir = Path.GetDirectoryName(fullTarget)!;
        var targetName = Path.GetFileName(fullTarget);
        var journalPath = MigrationRecovery.JournalPathFor(fullTarget);
        var tempMigratedName = $".{targetName}.{migrationId:N}.migrated.tmp";
        var swapBackupName = $".{targetName}.{migrationId:N}.pre-swap.bak";
        var tempMigratedPath = Path.Combine(dir, tempMigratedName);
        var swapBackupPath = Path.Combine(dir, swapBackupName);
        var library = new BackupLibrary(clock);
        var nowUtc = (clock ?? TimeProvider.System).GetUtcNow().ToUniversalTime();

        var swapped = false;
        MigrationJournal? journal = null;

        try
        {
            using (var exclusiveCheck = new FileStream(fullTarget, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }

            progress?.Invoke(MigrationStep.CheckDiskSpace);
            EnsureSufficientDiskSpace(fullTarget, policy);

            // Decrypt and validate the source dossier.
            var header = ProtectedEnvelope.ReadHeader(fullTarget, backup: false);
            using var sourceKey = ProtectionKey.Derive(password, header.Salt);

            FinancialDocument originalSnapshot;
            string originalSha256;
            long originalLength;
            PreMigrationBackupCreated preMigrationBackup;
            string tempSha256;
            string expectedMigratedDigest;

            using var targetKey = ProtectionKey.Derive(password);

            using (var db = MonetaFile.OpenDecryptedConnection(fullTarget, sourceKey, backup: false, expectedFingerprint: null, out _, out originalSha256, readOnly: false))
            {
                originalLength = new FileInfo(fullTarget).Length;
                originalSnapshot = MonetaFile.ReadValidated(db, allowVersion1: true);
                if (originalSnapshot.SchemaVersion is < 1 or >= MonetaFile.CurrentSchemaVersion)
                    throw new DocumentException(DocumentError.InvalidData, L.Get("MonetaBackup.TheDocumentDoesNotRequireCopyMigration"));

                // Step 4: Write journal PreparingBackup, create & verify byte-for-byte protected pre-migration backup.
                progress?.Invoke(MigrationStep.CreateAndVerifyPreMigrationBackup);
                cancellation.ThrowIfCancellationRequested();

                journal = new MigrationJournal(
                    MigrationRecovery.JournalFormatVersion,
                    migrationId,
                    IsProtected: true,
                    originalSnapshot.SchemaVersion,
                    MonetaFile.CurrentSchemaVersion,
                    targetName,
                    nowUtc,
                    MigrationJournalPhase.PreparingBackup,
                    originalSha256,
                    originalLength);
                MigrationRecovery.WriteJournalAtomic(journalPath, journal);
                MigrationProbe.Value?.Invoke("before-backup");

                preMigrationBackup = library.CreateProtectedPreMigrationBackup(
                    policy, fullTarget, originalSha256, originalSnapshot.BackupFamilyId,
                    originalSnapshot.SchemaVersion, MonetaFile.CurrentSchemaVersion, migrationId, cancellation);
                MigrationProbe.Value?.Invoke("during-backup");

                journal = journal with
                {
                    Phase = MigrationJournalPhase.BackupVerified,
                    PreMigrationBackupPath = preMigrationBackup.ArchivePath,
                    PreMigrationBackupSha256 = preMigrationBackup.Metadata.Sha256,
                    PreMigrationMetaPath = preMigrationBackup.MetadataPath
                };
                MigrationRecovery.WriteJournalAtomic(journalPath, journal);
                MigrationProbe.Value?.Invoke("after-backup");

                // Step 5 & 6: Transactional upgrade in memory + streaming encrypted write (bounded RAM).
                progress?.Invoke(MigrationStep.PrepareTemporaryWorkspace);
                cancellation.ThrowIfCancellationRequested();
                journal = journal with
                {
                    Phase = MigrationJournalPhase.MigratingTemp,
                    TempMigratedFileName = tempMigratedName,
                    BackupSwapFileName = swapBackupName
                };
                MigrationRecovery.WriteJournalAtomic(journalPath, journal);

                progress?.Invoke(MigrationStep.RunTransactionalMigration);
                MigrationProbe.Value?.Invoke("during-migrate");
                var upgraded = MonetaBackup.Upgrade(db, originalSnapshot);
                expectedMigratedDigest = MonetaBackup.Digest(upgraded);

                byte[] headerBytes = new byte[ProtectedEnvelope.HeaderSize];
                try
                {
                    ProtectedEnvelope.BuildHeader(headerBytes, targetKey);
                    using var output = new FileStream(tempMigratedPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                    tempSha256 = MonetaFile.WriteEncryptedNativeWithProbe(db, targetKey, headerBytes, output);
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(headerBytes);
                }
                // `db` is disposed right here BEFORE verification & final open to keep peak RAM <= ~2.1x!
            }

            // Step 7 & 8: Independent AEAD + SQLite structural & data verification of tempMigratedPath.
            progress?.Invoke(MigrationStep.ValidateStructureAndData);
            cancellation.ThrowIfCancellationRequested();
            MonetaFile.WithDecryptedReadOnly(tempMigratedPath, targetKey, backup: false, expectedFingerprint: tempSha256, (verifiedDb, _, _) =>
            {
                var verified = MonetaFile.ReadValidated(verifiedDb);
                if (verified.SchemaVersion != MonetaFile.CurrentSchemaVersion ||
                    verified.Id != originalSnapshot.Id ||
                    verified.BackupFamilyId != originalSnapshot.BackupFamilyId ||
                    !string.Equals(expectedMigratedDigest, MonetaBackup.Digest(verified), StringComparison.OrdinalIgnoreCase))
                    throw new DocumentException(DocumentError.VerificationFailed, L.Get("MonetaBackup.TheReOpeningOfTheCopyChangedIts"));
                return true;
            });
            MonetaFile.CheckOriginal(preMigrationBackup.ArchivePath, preMigrationBackup.Metadata.Sha256);

            var tempLength = new FileInfo(tempMigratedPath).Length;
            MigrationProbe.Value?.Invoke("after-migrate");

            journal = journal with
            {
                Phase = MigrationJournalPhase.TempVerified,
                TempMigratedSha256 = tempSha256,
                TempMigratedLength = tempLength
            };
            MigrationRecovery.WriteJournalAtomic(journalPath, journal);
            MigrationProbe.Value?.Invoke("before-swap");

            // Step 9: Check original unmodified & exclusive, then safe swap.
            progress?.Invoke(MigrationStep.ReplaceOriginalFile);
            cancellation.ThrowIfCancellationRequested();
            MonetaFile.RejectCompanions(fullTarget);
            using (var preSwapExclusive = new FileStream(fullTarget, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                if (!string.Equals(HashStream(preSwapExclusive), originalSha256, StringComparison.OrdinalIgnoreCase))
                    throw new DocumentException(DocumentError.VerificationFailed, L.Get("MonetaBackup.TheSourceDocumentChangedDuringTheMigration"));
            }

            journal = journal with { Phase = MigrationJournalPhase.Swapping };
            MigrationRecovery.WriteJournalAtomic(journalPath, journal);
            MigrationProbe.Value?.Invoke("during-swap");

            SafeReplace(tempMigratedPath, fullTarget, swapBackupPath);
            swapped = true;
            MigrationProbe.Value?.Invoke("after-swap");

            journal = journal with { Phase = MigrationJournalPhase.SwapCompleted };
            MigrationRecovery.WriteJournalAtomic(journalPath, journal);

            // Step 10: Reopen target directly as the live verified MonetaFile (zero extra memory pass).
            progress?.Invoke(MigrationStep.VerifyFinalFile);
            MonetaFile.RejectCompanions(fullTarget);
            var finalDb = MonetaFile.OpenDecryptedConnection(fullTarget, targetKey, backup: false, expectedFingerprint: tempSha256, out _, out var finalHash, readOnly: false);
            MonetaFile opened;
            try
            {
                var finalSnapshot = MonetaFile.ReadValidated(finalDb);
                if (finalSnapshot.SchemaVersion != MonetaFile.CurrentSchemaVersion ||
                    !string.Equals(expectedMigratedDigest, MonetaBackup.Digest(finalSnapshot), StringComparison.OrdinalIgnoreCase))
                    throw new DocumentException(DocumentError.VerificationFailed, L.Get("MonetaBackup.ThePublishedFileDoesNotMatchTheVerified"));
                MonetaFile.CheckOriginal(preMigrationBackup.ArchivePath, preMigrationBackup.Metadata.Sha256);

                journal = journal with { Phase = MigrationJournalPhase.FinalVerified };
                MigrationRecovery.WriteJournalAtomic(journalPath, journal);

                opened = MonetaFile.AdoptOpenedProtected(fullTarget, finalDb, ownership, finalSnapshot, targetKey, finalHash);
                ownsLease = false;
            }
            catch
            {
                finalDb.Dispose();
                throw;
            }

            // Step 11: Controlled cleanup of swapBackup & journal (pre-migration backup preserved!).
            progress?.Invoke(MigrationStep.CleanTemporaryFiles);
            var (cleanupOk, cleanupWarning) = CleanupAfterFinalVerification(swapBackupPath, tempMigratedPath, journalPath);

            progress?.Invoke(MigrationStep.Complete);
            return new InPlaceMigrationResult(
                opened, migrationId, originalSnapshot.SchemaVersion, MonetaFile.CurrentSchemaVersion,
                preMigrationBackup, cleanupOk, cleanupWarning);
        }
        catch (Exception ex)
        {
            if (!swapped && journal is not null && journal.Phase < MigrationJournalPhase.Swapping)
            {
                TryCleanBeforeSwapFailure(tempMigratedPath, journalPath, journal);
            }
            if (ex is DocumentException or OperationCanceledException) throw;
            throw MonetaFile.Translate(ex, DocumentError.WriteFailed);
        }
        finally
        {
            if (ownsLease) ownership.Dispose();
        }
    }

    /// <summary>
    /// Replaces destination with source while preserving the old destination in swapBackup.
    /// Uses File.Replace first and falls back to a safe two-step same-volume File.Move ONLY when
    /// File.Replace failed atomically without moving either file.
    /// </summary>
    internal static void SafeReplace(string sourceTempPath, string targetPath, string swapBackupPath)
    {
        if (File.Exists(swapBackupPath))
            throw new DocumentException(DocumentError.DestinationExists, L.Get("MonetaBackup.ADestinationCompanionFileAlreadyExistsItWill"));

        try
        {
            if (ReplaceFileOverride.Value is { } overrideFn)
            {
                if (!overrideFn(sourceTempPath, targetPath, swapBackupPath))
                    throw new PlatformNotSupportedException("Simulated File.Replace fallback.");
            }
            else
            {
                File.Replace(sourceTempPath, targetPath, swapBackupPath, ignoreMetadataErrors: true);
            }
            return;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            // Only attempt two-step fallback if File.Replace clearly left all three paths untouched.
            if (!File.Exists(sourceTempPath) || !File.Exists(targetPath) || File.Exists(swapBackupPath))
                throw;
        }

        // Two-step same-volume fallback with immediate rollback if step 2 fails.
        File.Move(targetPath, swapBackupPath, overwrite: false);
        MigrationProbe.Value?.Invoke("mid-two-step-swap");
        try
        {
            File.Move(sourceTempPath, targetPath, overwrite: false);
        }
        catch
        {
            try
            {
                if (!File.Exists(targetPath) && File.Exists(swapBackupPath))
                    File.Move(swapBackupPath, targetPath, overwrite: false);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            throw;
        }
    }

    private static (bool CleanupComplete, string? Warning) CleanupAfterFinalVerification(
        string swapBackupPath, string tempMigratedPath, string journalPath)
    {
        try
        {
            MigrationProbe.Value?.Invoke("during-cleanup");
            if (File.Exists(swapBackupPath)) File.Delete(swapBackupPath);
            if (File.Exists(tempMigratedPath)) File.Delete(tempMigratedPath);
            if (File.Exists(journalPath)) File.Delete(journalPath);
            return (true, null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (false, L.Format("Migration.CleanupDelayed", ex.Message));
        }
    }

    private static void TryCleanBeforeSwapFailure(string tempMigratedPath, string journalPath, MigrationJournal journal)
    {
        // Only auto-clean temporary files when the target is untouched and swap never started.
        // The verified pre-migration backup (if already published) is NEVER deleted!
        try
        {
            if (File.Exists(tempMigratedPath)) File.Delete(tempMigratedPath);
            foreach (var suffix in new[] { "-wal", "-shm", "-journal" })
                if (File.Exists(tempMigratedPath + suffix)) File.Delete(tempMigratedPath + suffix);
            if (File.Exists(journalPath)) File.Delete(journalPath);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static void EnsureNoPendingRecovery(string fullTarget)
    {
        var report = MigrationRecovery.Inspect(fullTarget);
        if (report.Status != RecoveryStatus.None)
            throw new DocumentException(DocumentError.VerificationFailed, report.Headline);
    }

    private static void EnsureWritableTargetAndDirectory(string fullTarget)
    {
        var attrs = File.GetAttributes(fullTarget);
        if ((attrs & FileAttributes.ReadOnly) != 0)
            throw new DocumentException(DocumentError.AccessDenied, L.Get("Migration.BlockedReadOnly"));
        if (!ProbeDirectoryWritable(Path.GetDirectoryName(fullTarget)!, out _))
            throw new DocumentException(DocumentError.AccessDenied, L.Get("Migration.BlockedDirectoryNotWritable"));
    }

    private static bool ProbeDirectoryWritable(string directory, out string? error)
    {
        var probe = Path.Combine(directory, $".moneta-write-check-{Guid.NewGuid():N}.tmp");
        try
        {
            using (new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { }
            File.Delete(probe);
            error = null;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            try { if (File.Exists(probe)) File.Delete(probe); } catch { }
            error = ex.Message;
            return false;
        }
    }

    private static (long ReqTarget, long AvailTarget, long ReqBackup, long AvailBackup) ComputeDiskSpace(string fullTarget, BackupPolicy policy)
    {
        long sourceBytes = new FileInfo(fullTarget).Length;
        var wal = fullTarget + "-wal";
        if (File.Exists(wal)) sourceBytes += new FileInfo(wal).Length;

        var targetRoot = Path.GetPathRoot(fullTarget)!;
        var backupDest = Path.GetFullPath(policy.Destination);
        var backupRoot = Path.GetPathRoot(backupDest)!;
        var sameDrive = string.Equals(targetRoot, backupRoot, StringComparison.OrdinalIgnoreCase);

        var reqTarget = sameDrive
            ? Math.Max(sourceBytes * 4L + 8L * 1024 * 1024, 12L * 1024 * 1024)
            : Math.Max(sourceBytes * 3L + 4L * 1024 * 1024, MinTargetFreeBytes);
        var reqBackup = sameDrive
            ? reqTarget
            : Math.Max(sourceBytes * 2L + 4L * 1024 * 1024, MinBackupFreeBytes);

        var availTarget = QueryFreeSpace(fullTarget);
        var availBackup = sameDrive ? availTarget : QueryFreeSpace(backupDest);
        return (reqTarget, availTarget, reqBackup, availBackup);
    }

    private static void EnsureSufficientDiskSpace(string fullTarget, BackupPolicy policy)
    {
        var (reqTarget, availTarget, reqBackup, availBackup) = ComputeDiskSpace(fullTarget, policy);
        if (availTarget < reqTarget || availBackup < reqBackup)
            throw new DocumentException(DocumentError.WriteFailed,
                L.Format("Migration.BlockedDiskSpace",
                    FormatByteCount(Math.Max(reqTarget, reqBackup)),
                    FormatByteCount(Math.Min(availTarget, availBackup))));
    }

    private static string FormatByteCount(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024L * 1024) return string.Format(L.FormatCulture, "{0:0.0} KiB", bytes / 1024.0);
        if (bytes < 1024L * 1024 * 1024) return string.Format(L.FormatCulture, "{0:0.0} MiB", bytes / (1024.0 * 1024.0));
        return string.Format(L.FormatCulture, "{0:0.00} GiB", bytes / (1024.0 * 1024.0 * 1024.0));
    }

    private static long QueryFreeSpace(string path)
    {
        var root = Path.GetPathRoot(Path.GetFullPath(path))!;
        if (FreeSpaceProbe.Value is { } probe)
            return probe(root);
        return new DriveInfo(root).AvailableFreeSpace;
    }

    private static string HashStream(FileStream stream)
    {
        stream.Position = 0;
        var hash = Convert.ToHexString(SHA256.HashData(stream));
        stream.Position = 0;
        return hash;
    }
}
