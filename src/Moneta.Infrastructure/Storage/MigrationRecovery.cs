using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Moneta.Core;

namespace Moneta.Infrastructure.Storage;

public enum MigrationJournalPhase
{
    PreparingBackup,
    BackupVerified,
    MigratingTemp,
    TempVerified,
    Swapping,
    SwapCompleted,
    FinalVerified
}

/// <summary>
/// Non-sensitive technical intent journal persisted next to a document during in-place migration.
/// Contains zero document names, IDs, financial data, or credentials.
/// </summary>
public sealed record MigrationJournal(
    [property: JsonRequired] int FormatVersion,
    [property: JsonRequired] Guid MigrationId,
    [property: JsonRequired] bool IsProtected,
    [property: JsonRequired] int SourceSchemaVersion,
    [property: JsonRequired] int TargetSchemaVersion,
    [property: JsonRequired] string TargetFileName,
    [property: JsonRequired] DateTimeOffset StartedUtc,
    [property: JsonRequired] MigrationJournalPhase Phase,
    [property: JsonRequired] string OriginalSha256,
    [property: JsonRequired] long OriginalLength,
    string? OriginalWalSha256 = null,
    string? PreSwapOriginalSha256 = null,
    string? PreMigrationBackupPath = null,
    string? PreMigrationBackupSha256 = null,
    string? PreMigrationMetaPath = null,
    string? TempMigratedFileName = null,
    string? TempMigratedSha256 = null,
    long? TempMigratedLength = null,
    string? BackupSwapFileName = null);

public enum RecoveryStatus
{
    /// <summary>No interrupted migration or orphaned recovery artifacts exist.</summary>
    None,
    /// <summary>Interrupted before swap; original file is intact and only incomplete temp files remain.</summary>
    CleanableBeforeSwap,
    /// <summary>Interrupted before swap after the migrated temporary file was fully verified; original is intact.</summary>
    InterruptedBeforeSwapWithVerifiedTemp,
    /// <summary>Interrupted mid-swap while the target path was vacant; original swap backup is intact.</summary>
    InterruptedDuringSwapTargetMissing,
    /// <summary>Swap already placed the verified migrated file at target; needs final verification and swap-backup cleanup.</summary>
    FinalizableAfterSwap,
    /// <summary>Final verification already passed; only swap temporary files and journal remain to be cleaned.</summary>
    FinalizableCleanup,
    /// <summary>Target file is missing or damaged after swap, while a verified pre-swap or pre-migration backup exists.</summary>
    NeedsRollback,
    /// <summary>Journal file is corrupt or unreadable while migration artifacts or target remain on disk.</summary>
    CorruptJournal,
    /// <summary>Protected file has stray SQLite companion files (-wal/-shm/-journal).</summary>
    ProtectedWithStrayCompanions,
    /// <summary>Multiple files or conflicting hashes exist; user must choose explicitly without automatic overwrite.</summary>
    Ambiguous
}

public enum RecoveryActionKind
{
    /// <summary>Keep the original file untouched and remove verified temporary migration files and journal.</summary>
    KeepOriginalAndCleanTemp,
    /// <summary>Restore the original file from the verified swap backup (.pre-swap.bak) and keep pre-migration backup.</summary>
    RestoreOriginalFromSwapBackup,
    /// <summary>Verify the migrated file at target (or complete swap from verified temp) and remove temporary swap files.</summary>
    FinalizeMigratedFile,
    /// <summary>Roll back a swapped migrated file back to the verified pre-swap original file.</summary>
    RollbackToOriginal,
    /// <summary>Preserve all existing files untouched so the user can inspect or copy them manually.</summary>
    PreserveAllForManualInspection,
    /// <summary>Copy a selected preserved artifact to a new file without modifying any existing file.</summary>
    CopyArtifactToNewFile
}

public sealed record RecoveryFileArtifact(
    string Role,
    string FilePath,
    bool Exists,
    long? Length,
    string? Sha256,
    bool? MatchesExpectedHash,
    MonetaFormat Format,
    int? PlainSchemaVersion,
    string Summary);

public sealed record RecoveryReport(
    string TargetPath,
    string JournalPath,
    RecoveryStatus Status,
    MigrationJournal? Journal,
    IReadOnlyList<RecoveryFileArtifact> PreservedFiles,
    RecoveryActionKind RecommendedAction,
    IReadOnlyList<RecoveryActionKind> AvailableActions,
    string Headline,
    string Explanation,
    string RisksAndNotes,
    string TechnicalDetails);

public sealed record RecoveryExecutionResult(
    bool Succeeded,
    RecoveryActionKind ExecutedAction,
    string TargetPath,
    string Summary,
    IReadOnlyList<string> PreservedPaths,
    string? ExportedCopyPath = null);

/// <summary>
/// Deterministic, conservative recovery engine for interrupted in-place migrations,
/// password rotations, saves, and ambiguous multi-file states.
/// Never chooses a file by modification timestamp and never deletes ambiguous files.
/// </summary>
public static class MigrationRecovery
{
    internal const int JournalFormatVersion = 1;
    internal const string JournalSuffix = ".moneta-migration.json";

    internal static readonly JsonSerializerOptions JournalJson = new()
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = true
    };

    public static string JournalPathFor(string targetPath) =>
        Path.GetFullPath(targetPath) + JournalSuffix;

    internal static void WriteJournalAtomic(string journalPath, MigrationJournal journal)
    {
        var dir = Path.GetDirectoryName(journalPath)!;
        var tmp = Path.Combine(dir, $".{Path.GetFileName(journalPath)}.{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, journal, JournalJson);
                stream.Flush(flushToDisk: true);
            }
            MoveWithTransientRetry(tmp, journalPath);
            tmp = null;
        }
        finally
        {
            if (tmp is not null)
                try { File.Delete(tmp); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>
    /// Retries bounded transient Windows minifilter/antivirus locks (ERROR_ACCESS_DENIED / ERROR_SHARING_VIOLATION)
    /// during rapid consecutive atomic journal replacements onto the same destination path.
    /// Does not mask read-only destinations or disk-full errors.
    /// </summary>
    private static void MoveWithTransientRetry(string source, string destination)
    {
        ReadOnlySpan<int> delaysMs = [15, 30, 50, 80, 120, 180, 250];
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                File.Move(source, destination, overwrite: true);
                return;
            }
            catch (Exception ex) when (attempt < delaysMs.Length && IsTransientWindowsMoveLock(ex, destination))
            {
                Thread.Sleep(delaysMs[attempt]);
            }
        }
    }

    private static bool IsTransientWindowsMoveLock(Exception ex, string destination)
    {
        if (!OperatingSystem.IsWindows()) return false;
        if (File.Exists(destination))
        {
            try
            {
                if ((File.GetAttributes(destination) & FileAttributes.ReadOnly) != 0)
                    return false;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        if (ex is UnauthorizedAccessException) return true;
        if (ex is IOException io)
        {
            var code = io.HResult & 0xFFFF;
            return code is 5 or 32 or 33; // ERROR_ACCESS_DENIED, ERROR_SHARING_VIOLATION, ERROR_LOCK_VIOLATION
        }
        return false;
    }

    public static RecoveryReport Inspect(string targetPath)
    {
        if (string.IsNullOrWhiteSpace(targetPath))
            throw new DocumentException(DocumentError.InvalidData, L.Get("MonetaFile.FilePathRequired"));
        var fullTarget = Path.GetFullPath(targetPath);
        MonetaFile.RejectReparsePoints(fullTarget);
        var journalPath = JournalPathFor(fullTarget);
        MonetaFile.CheckNotReparsePoint(journalPath);

        var dir = Path.GetDirectoryName(fullTarget)!;
        var fileName = Path.GetFileName(fullTarget);
        var targetArtifact = ProbeFile("Target", fullTarget, expectedHash: null);

        var orphanedMigrationFiles = FindOrphanedMigrationFiles(dir, fileName);
        var orphanedParts = FindOrphanedPartFiles(dir, fullTarget);

        // 1. No journal file present.
        if (!File.Exists(journalPath))
        {
            // Check protected file with stray SQLite companions (-wal/-shm/-journal).
            if (targetArtifact.Exists && targetArtifact.Format == MonetaFormat.Protected)
            {
                var strayCompanions = new[] { "-wal", "-shm", "-journal" }
                    .Select(s => fullTarget + s)
                    .Where(File.Exists)
                    .Select(p => ProbeFile("StrayCompanion", p, null))
                    .ToList();
                if (strayCompanions.Count > 0)
                {
                    var all = new List<RecoveryFileArtifact> { targetArtifact };
                    all.AddRange(strayCompanions);
                    return new RecoveryReport(
                        fullTarget, journalPath, RecoveryStatus.ProtectedWithStrayCompanions, null, all,
                        RecoveryActionKind.PreserveAllForManualInspection,
                        [RecoveryActionKind.PreserveAllForManualInspection, RecoveryActionKind.CopyArtifactToNewFile],
                        L.Get("Recovery.ProtectedStrayHeadline"),
                        L.Get("Recovery.ProtectedStrayExplanation"),
                        L.Get("Recovery.AmbiguousRisk"),
                        BuildTechnicalDetails(fullTarget, journalPath, null, all));
                }
            }

            if (orphanedMigrationFiles.Count == 0 && orphanedParts.Count == 0)
            {
                return new RecoveryReport(
                    fullTarget, journalPath, RecoveryStatus.None, null,
                    targetArtifact.Exists ? [targetArtifact] : [],
                    RecoveryActionKind.PreserveAllForManualInspection,
                    [],
                    L.Get("Recovery.NoneHeadline"),
                    L.Get("Recovery.NoneExplanation"),
                    string.Empty,
                    string.Empty);
            }

            // Orphaned temp/bak files exist with no journal -> strictly conservative/ambiguous!
            var artifacts = new List<RecoveryFileArtifact>();
            if (targetArtifact.Exists) artifacts.Add(targetArtifact);
            foreach (var p in orphanedMigrationFiles) artifacts.Add(ProbeFile("OrphanedMigrationFile", p, null));
            foreach (var p in orphanedParts) artifacts.Add(ProbeFile("OrphanedPartialFile", p, null));

            // If target is intact and ONLY invalid/incomplete .part files exist, still do not auto-delete;
            // report cleanly as Ambiguous so the user makes an explicit choice.
            return new RecoveryReport(
                fullTarget, journalPath, RecoveryStatus.Ambiguous, null, artifacts,
                RecoveryActionKind.PreserveAllForManualInspection,
                [RecoveryActionKind.PreserveAllForManualInspection, RecoveryActionKind.CopyArtifactToNewFile],
                L.Get("Recovery.OrphanedHeadline"),
                L.Get("Recovery.OrphanedExplanation"),
                L.Get("Recovery.AmbiguousRisk"),
                BuildTechnicalDetails(fullTarget, journalPath, null, artifacts));
        }

        // 2. Journal file exists: parse and strictly validate.
        MigrationJournal? journal = null;
        string? journalError = null;
        try
        {
            using var stream = File.OpenRead(journalPath);
            if (stream.Length is <= 0 or > 65536)
                journalError = "Invalid journal length.";
            else
            {
                journal = JsonSerializer.Deserialize<MigrationJournal>(stream, JournalJson);
                if (!IsValidJournal(journal, fileName))
                {
                    journalError = "Journal metadata is inconsistent or corrupted.";
                    journal = null;
                }
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            journalError = ex.Message;
        }

        if (journal is null)
        {
            var artifacts = new List<RecoveryFileArtifact>();
            artifacts.Add(ProbeFile("Target", fullTarget, null));
            artifacts.Add(ProbeFile("CorruptJournal", journalPath, null));
            foreach (var p in orphanedMigrationFiles) artifacts.Add(ProbeFile("MigrationArtifact", p, null));
            return new RecoveryReport(
                fullTarget, journalPath, RecoveryStatus.CorruptJournal, null, artifacts,
                RecoveryActionKind.PreserveAllForManualInspection,
                [RecoveryActionKind.PreserveAllForManualInspection, RecoveryActionKind.CopyArtifactToNewFile],
                L.Get("Recovery.CorruptJournalHeadline"),
                L.Get("Recovery.CorruptJournalExplanation"),
                L.Get("Recovery.AmbiguousRisk"),
                BuildTechnicalDetails(fullTarget, journalPath, null, artifacts, journalError));
        }

        // 3. Deterministic classification from journal hashes (NEVER timestamps!).
        var tempPath = journal.TempMigratedFileName is not null ? Path.Combine(dir, journal.TempMigratedFileName) : null;
        var swapPath = journal.BackupSwapFileName is not null ? Path.Combine(dir, journal.BackupSwapFileName) : null;
        var preMigPath = journal.PreMigrationBackupPath;

        var originalMatchHashes = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { journal.OriginalSha256 };
        if (journal.PreSwapOriginalSha256 is not null) originalMatchHashes.Add(journal.PreSwapOriginalSha256);

        var targetArt = ProbeFile("Target", fullTarget, expectedHash: null);
        var tempArt = tempPath is not null ? ProbeFile("TempMigrated", tempPath, journal.TempMigratedSha256) : null;
        var swapArt = swapPath is not null ? ProbeFile("SwapBackup", swapPath, journal.PreSwapOriginalSha256 ?? journal.OriginalSha256) : null;
        var preMigArt = preMigPath is not null ? ProbeFile("PreMigrationBackup", preMigPath, journal.PreMigrationBackupSha256) : null;

        bool targetMatchesOriginal = targetArt.Exists && targetArt.Sha256 is not null && originalMatchHashes.Contains(targetArt.Sha256);
        bool targetMatchesMigrated = targetArt.Exists && targetArt.Sha256 is not null && journal.TempMigratedSha256 is not null &&
            string.Equals(targetArt.Sha256, journal.TempMigratedSha256, StringComparison.OrdinalIgnoreCase);
        bool swapMatchesOriginal = swapArt is { Exists: true, Sha256: not null } && originalMatchHashes.Contains(swapArt.Sha256);
        bool tempMatchesMigrated = tempArt is { Exists: true, MatchesExpectedHash: true };
        bool preMigMatches = preMigArt is { Exists: true, MatchesExpectedHash: true };

        // Check for unexpected extra orphaned files not referenced by this journal.
        var knownPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { fullTarget, journalPath };
        if (tempPath is not null) knownPaths.Add(tempPath);
        if (swapPath is not null) knownPaths.Add(swapPath);

        var preserved = new List<RecoveryFileArtifact> { targetArt };
        if (tempArt is { Exists: true }) preserved.Add(tempArt);
        if (swapArt is { Exists: true }) preserved.Add(swapArt);
        if (preMigArt is { Exists: true }) preserved.Add(preMigArt);
        foreach (var extra in orphanedMigrationFiles.Where(p => !knownPaths.Contains(p)))
            preserved.Add(ProbeFile("UnexpectedArtifact", extra, null));

        var details = BuildTechnicalDetails(fullTarget, journalPath, journal, preserved);

        // Case A: Interruption BEFORE swap (or Swapping where target was never moved).
        if (journal.Phase is MigrationJournalPhase.PreparingBackup or MigrationJournalPhase.BackupVerified
            or MigrationJournalPhase.MigratingTemp or MigrationJournalPhase.TempVerified
            || (journal.Phase == MigrationJournalPhase.Swapping && targetMatchesOriginal && swapArt is not { Exists: true }))
        {
            if (targetMatchesOriginal && swapArt is not { Exists: true })
            {
                if (journal.Phase is MigrationJournalPhase.TempVerified or MigrationJournalPhase.Swapping
                    && tempMatchesMigrated && preMigMatches)
                {
                    return new RecoveryReport(
                        fullTarget, journalPath, RecoveryStatus.InterruptedBeforeSwapWithVerifiedTemp, journal, preserved,
                        RecoveryActionKind.KeepOriginalAndCleanTemp,
                        [
                            RecoveryActionKind.KeepOriginalAndCleanTemp,
                            RecoveryActionKind.FinalizeMigratedFile,
                            RecoveryActionKind.PreserveAllForManualInspection,
                            RecoveryActionKind.CopyArtifactToNewFile
                        ],
                        L.Get("Recovery.BeforeSwapVerifiedHeadline"),
                        L.Get("Recovery.BeforeSwapVerifiedExplanation"),
                        L.Get("Recovery.BeforeSwapRisk"),
                        details);
                }

                return new RecoveryReport(
                    fullTarget, journalPath, RecoveryStatus.CleanableBeforeSwap, journal, preserved,
                    RecoveryActionKind.KeepOriginalAndCleanTemp,
                    [
                        RecoveryActionKind.KeepOriginalAndCleanTemp,
                        RecoveryActionKind.PreserveAllForManualInspection
                    ],
                    L.Get("Recovery.BeforeSwapCleanableHeadline"),
                    L.Get("Recovery.BeforeSwapCleanableExplanation"),
                    L.Get("Recovery.BeforeSwapRisk"),
                    details);
            }
            // Target missing or modified unexpectedly before swap!
            return BuildAmbiguous(fullTarget, journalPath, journal, preserved, details);
        }

        // Case B: Interruption DURING swap with target vacant and verified swap backup intact.
        if (journal.Phase == MigrationJournalPhase.Swapping && !targetArt.Exists && swapMatchesOriginal)
        {
            var actions = new List<RecoveryActionKind> { RecoveryActionKind.RestoreOriginalFromSwapBackup };
            if (tempMatchesMigrated && preMigMatches)
                actions.Add(RecoveryActionKind.FinalizeMigratedFile);
            actions.Add(RecoveryActionKind.PreserveAllForManualInspection);
            actions.Add(RecoveryActionKind.CopyArtifactToNewFile);

            return new RecoveryReport(
                fullTarget, journalPath, RecoveryStatus.InterruptedDuringSwapTargetMissing, journal, preserved,
                RecoveryActionKind.RestoreOriginalFromSwapBackup,
                actions,
                L.Get("Recovery.DuringSwapMissingHeadline"),
                L.Get("Recovery.DuringSwapMissingExplanation"),
                L.Get("Recovery.DuringSwapRisk"),
                details);
        }

        // Case C: Swap completed (during Swapping or SwapCompleted), migrated file is at target.
        if (journal.Phase is MigrationJournalPhase.Swapping or MigrationJournalPhase.SwapCompleted && targetMatchesMigrated)
        {
            var actions = new List<RecoveryActionKind> { RecoveryActionKind.FinalizeMigratedFile };
            if (swapMatchesOriginal)
                actions.Add(RecoveryActionKind.RollbackToOriginal);
            actions.Add(RecoveryActionKind.PreserveAllForManualInspection);
            actions.Add(RecoveryActionKind.CopyArtifactToNewFile);

            return new RecoveryReport(
                fullTarget, journalPath, RecoveryStatus.FinalizableAfterSwap, journal, preserved,
                RecoveryActionKind.FinalizeMigratedFile,
                actions,
                L.Get("Recovery.AfterSwapHeadline"),
                L.Get("Recovery.AfterSwapExplanation"),
                L.Get("Recovery.AfterSwapRisk"),
                details);
        }

        // Case D: FinalVerified already recorded — only cleanup remains.
        // For plain SQLite files, opening/closing WAL mode after a deferred cleanup warning updates SQLite's
        // header/change-counter bytes legitimately while preserving a valid TargetSchemaVersion database.
        bool plainValidAfterFinalVerified = !journal.IsProtected && targetArt.Exists &&
            targetArt.PlainSchemaVersion == journal.TargetSchemaVersion;
        if (journal.Phase == MigrationJournalPhase.FinalVerified && (targetMatchesMigrated || plainValidAfterFinalVerified))
        {
            return new RecoveryReport(
                fullTarget, journalPath, RecoveryStatus.FinalizableCleanup, journal, preserved,
                RecoveryActionKind.FinalizeMigratedFile,
                [
                    RecoveryActionKind.FinalizeMigratedFile,
                    RecoveryActionKind.PreserveAllForManualInspection
                ],
                L.Get("Recovery.CleanupHeadline"),
                L.Get("Recovery.CleanupExplanation"),
                L.Get("Recovery.CleanupRisk"),
                details);
        }

        // If a protected file was already FinalVerified and later modified (e.g. user saved after a cleanup warning),
        // treat as Ambiguous rather than recommending a destructive rollback over newer data.
        if (journal.Phase == MigrationJournalPhase.FinalVerified && journal.IsProtected &&
            targetArt.Exists && targetArt.Format == MonetaFormat.Protected && !targetMatchesMigrated)
            return BuildAmbiguous(fullTarget, journalPath, journal, preserved, details);

        // Case E: Target missing or damaged after swap, while swap backup is intact.
        if (journal.Phase is MigrationJournalPhase.SwapCompleted or MigrationJournalPhase.FinalVerified
            && !targetMatchesMigrated && swapMatchesOriginal)
        {
            return new RecoveryReport(
                fullTarget, journalPath, RecoveryStatus.NeedsRollback, journal, preserved,
                RecoveryActionKind.RestoreOriginalFromSwapBackup,
                [
                    RecoveryActionKind.RestoreOriginalFromSwapBackup,
                    RecoveryActionKind.PreserveAllForManualInspection,
                    RecoveryActionKind.CopyArtifactToNewFile
                ],
                L.Get("Recovery.NeedsRollbackHeadline"),
                L.Get("Recovery.NeedsRollbackExplanation"),
                L.Get("Recovery.NeedsRollbackRisk"),
                details);
        }

        return BuildAmbiguous(fullTarget, journalPath, journal, preserved, details);
    }

    /// <summary>
    /// Executes an explicitly chosen deterministic recovery action.
    /// Never overwrites an ambiguous/unrecognized file silently and always preserves the pre-migration backup.
    /// </summary>
    public static RecoveryExecutionResult Execute(
        string targetPath,
        RecoveryActionKind action,
        ReadOnlySpan<char> password = default,
        string? artifactSourcePath = null,
        string? copyDestinationPath = null)
    {
        var report = Inspect(targetPath);
        if (report.Status == RecoveryStatus.None)
            return new(true, action, report.TargetPath, L.Get("Recovery.NoneExplanation"), [report.TargetPath]);

        if (action == RecoveryActionKind.PreserveAllForManualInspection)
        {
            return new(true, action, report.TargetPath, L.Get("Recovery.PreservedSummary"),
                report.PreservedFiles.Where(f => f.Exists).Select(f => f.FilePath).ToArray());
        }

        if (action == RecoveryActionKind.CopyArtifactToNewFile)
        {
            if (string.IsNullOrWhiteSpace(artifactSourcePath) || string.IsNullOrWhiteSpace(copyDestinationPath))
                throw new DocumentException(DocumentError.InvalidData, L.Get("Export.InvalidDestination"));
            var srcFull = Path.GetFullPath(artifactSourcePath);
            if (!report.PreservedFiles.Any(f => f.Exists && string.Equals(Path.GetFullPath(f.FilePath), srcFull, StringComparison.OrdinalIgnoreCase)))
                throw new DocumentException(DocumentError.InvalidData, L.Get("MonetaFile.TheRequestedFileDoesNotExist"));
            var dstFull = MonetaFile.ValidatePath(copyDestinationPath, mustExist: false);
            var srcHash = MonetaFile.HashFile(srcFull);
            var temp = Path.Combine(Path.GetDirectoryName(dstFull)!, $".{Guid.NewGuid():N}.part");
            var owned = false;
            try
            {
                using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    owned = true;
                    MonetaFile.CopyFileWithProbe(srcFull, output);
                }
                MonetaFile.CheckOriginal(temp, srcHash);
                File.Move(temp, dstFull, overwrite: false);
                owned = false;
            }
            finally
            {
                if (owned) try { File.Delete(temp); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
            return new(true, action, report.TargetPath, L.Format("Recovery.CopiedSummary", dstFull),
                report.PreservedFiles.Where(f => f.Exists).Select(f => f.FilePath).ToArray(), dstFull);
        }

        if (!report.AvailableActions.Contains(action) || report.Journal is not { } journal)
            throw new DocumentException(DocumentError.InvalidData, L.Get("Recovery.ActionNotAllowed"));

        var fullTarget = report.TargetPath;
        var dir = Path.GetDirectoryName(fullTarget)!;
        var tempPath = journal.TempMigratedFileName is not null ? Path.Combine(dir, journal.TempMigratedFileName) : null;
        var swapPath = journal.BackupSwapFileName is not null ? Path.Combine(dir, journal.BackupSwapFileName) : null;

        using var ownership = MonetaFile.AcquireOwnership(fullTarget);

        switch (action)
        {
            case RecoveryActionKind.KeepOriginalAndCleanTemp:
            {
                // Verify target still matches original hash before cleaning ANY temp file.
                VerifyHashMatchesAny(fullTarget, journal.OriginalSha256, journal.PreSwapOriginalSha256);
                if (swapPath is not null && File.Exists(swapPath))
                    throw new DocumentException(DocumentError.VerificationFailed, L.Get("Recovery.ActionNotAllowed"));
                SafeDeleteFile(tempPath);
                if (tempPath is not null)
                {
                    SafeDeleteFile(tempPath + "-wal");
                    SafeDeleteFile(tempPath + "-shm");
                    SafeDeleteFile(tempPath + "-journal");
                }
                SafeDeleteFile(report.JournalPath);
                var preserved = BuildPreservedList(fullTarget, journal.PreMigrationBackupPath);
                return new(true, action, fullTarget, L.Get("Recovery.KeepOriginalSummary"), preserved);
            }

            case RecoveryActionKind.RestoreOriginalFromSwapBackup:
            {
                if (swapPath is null || !File.Exists(swapPath))
                    throw new DocumentException(DocumentError.MissingFile, L.Get("MonetaFile.TheRequestedFileDoesNotExist"));
                VerifyHashMatchesAny(swapPath, journal.OriginalSha256, journal.PreSwapOriginalSha256);

                string? sidelinedPath = null;
                if (File.Exists(fullTarget))
                {
                    // Never silently overwrite an unexpected/corrupt target: sideline it first!
                    sidelinedPath = Path.Combine(dir, $".{Path.GetFileName(fullTarget)}.{journal.MigrationId:N}.preserved-corrupt");
                    File.Move(fullTarget, sidelinedPath, overwrite: false);
                }
                File.Move(swapPath, fullTarget, overwrite: false);
                VerifyHashMatchesAny(fullTarget, journal.OriginalSha256, journal.PreSwapOriginalSha256);
                SafeDeleteFile(tempPath);
                SafeDeleteFile(report.JournalPath);

                var preserved = BuildPreservedList(fullTarget, journal.PreMigrationBackupPath, sidelinedPath);
                return new(true, action, fullTarget, L.Get("Recovery.RestoredOriginalSummary"), preserved);
            }

            case RecoveryActionKind.RollbackToOriginal:
            {
                if (swapPath is null || !File.Exists(swapPath) || !File.Exists(fullTarget))
                    throw new DocumentException(DocumentError.MissingFile, L.Get("MonetaFile.TheRequestedFileDoesNotExist"));
                VerifyHashMatchesAny(swapPath, journal.OriginalSha256, journal.PreSwapOriginalSha256);
                if (journal.TempMigratedSha256 is null ||
                    !string.Equals(MonetaFile.HashFile(fullTarget), journal.TempMigratedSha256, StringComparison.OrdinalIgnoreCase))
                    throw new DocumentException(DocumentError.VerificationFailed, L.Get("Recovery.ActionNotAllowed"));

                var rollbackTemp = Path.Combine(dir, $".{Path.GetFileName(fullTarget)}.{journal.MigrationId:N}.rolled-back.tmp");
                File.Move(fullTarget, rollbackTemp, overwrite: false);
                try
                {
                    File.Move(swapPath, fullTarget, overwrite: false);
                }
                catch
                {
                    // Restore target if move failed.
                    if (!File.Exists(fullTarget) && File.Exists(rollbackTemp))
                        File.Move(rollbackTemp, fullTarget, overwrite: false);
                    throw;
                }
                VerifyHashMatchesAny(fullTarget, journal.OriginalSha256, journal.PreSwapOriginalSha256);
                SafeDeleteFile(rollbackTemp);
                SafeDeleteFile(tempPath);
                SafeDeleteFile(report.JournalPath);
                var preserved = BuildPreservedList(fullTarget, journal.PreMigrationBackupPath);
                return new(true, action, fullTarget, L.Get("Recovery.RolledBackSummary"), preserved);
            }

            case RecoveryActionKind.FinalizeMigratedFile:
            {
                if (journal.TempMigratedSha256 is null)
                    throw new DocumentException(DocumentError.VerificationFailed, L.Get("Recovery.ActionNotAllowed"));

                // Sub-case 1: interrupted before swap or mid-swap with target vacant; move verified temp into place.
                if (report.Status == RecoveryStatus.InterruptedBeforeSwapWithVerifiedTemp)
                {
                    if (tempPath is null || !File.Exists(tempPath) || swapPath is null)
                        throw new DocumentException(DocumentError.MissingFile, L.Get("MonetaFile.TheRequestedFileDoesNotExist"));
                    VerifyHashExact(tempPath, journal.TempMigratedSha256);
                    VerifyHashMatchesAny(fullTarget, journal.OriginalSha256, journal.PreSwapOriginalSha256);
                    if (journal.PreMigrationBackupPath is not null && journal.PreMigrationBackupSha256 is not null)
                        VerifyHashExact(journal.PreMigrationBackupPath, journal.PreMigrationBackupSha256);
                    VerifyMigratedFileIntegrity(tempPath, journal, password);
                    InPlaceMigration.SafeReplace(tempPath, fullTarget, swapPath);
                }
                else if (report.Status == RecoveryStatus.InterruptedDuringSwapTargetMissing)
                {
                    if (tempPath is null || !File.Exists(tempPath) || File.Exists(fullTarget))
                        throw new DocumentException(DocumentError.VerificationFailed, L.Get("Recovery.ActionNotAllowed"));
                    VerifyHashExact(tempPath, journal.TempMigratedSha256);
                    VerifyMigratedFileIntegrity(tempPath, journal, password);
                    File.Move(tempPath, fullTarget, overwrite: false);
                }

                // Verify target file thoroughly BEFORE removing swap backup and journal!
                // When FinalVerified was already recorded on a plain SQLite file, subsequent WAL open/close may
                // legitimately advance SQLite header bytes, so validate full SQLite integrity + TargetSchemaVersion.
                if (report.Status != RecoveryStatus.FinalizableCleanup || journal.IsProtected)
                    VerifyHashExact(fullTarget, journal.TempMigratedSha256);
                VerifyMigratedFileIntegrity(fullTarget, journal, password);

                var verifiedJournal = journal with { Phase = MigrationJournalPhase.FinalVerified };
                WriteJournalAtomic(report.JournalPath, verifiedJournal);

                SafeDeleteFile(swapPath);
                SafeDeleteFile(tempPath);
                SafeDeleteFile(report.JournalPath);

                var preserved = BuildPreservedList(fullTarget, journal.PreMigrationBackupPath);
                return new(true, action, fullTarget, L.Get("Recovery.FinalizedSummary"), preserved);
            }

            default:
                throw new DocumentException(DocumentError.InvalidData, L.Get("Recovery.ActionNotAllowed"));
        }
    }

    private static void VerifyMigratedFileIntegrity(string path, MigrationJournal journal, ReadOnlySpan<char> password)
    {
        if (journal.IsProtected)
        {
            MonetaFile.RejectCompanions(path);
            var header = ProtectedEnvelope.ReadHeader(path, backup: false);
            if (!password.IsEmpty)
            {
                using var key = ProtectionKey.Derive(password, header.Salt);
                _ = MonetaFile.WithDecryptedReadOnly(path, key, backup: false, expectedFingerprint: journal.TempMigratedSha256, (db, _, _) =>
                {
                    var snap = MonetaFile.ReadValidated(db);
                    if (snap.SchemaVersion != journal.TargetSchemaVersion)
                        throw new DocumentException(DocumentError.VerificationFailed, L.Get("MonetaBackup.ThePublishedFileDoesNotMatchTheVerified"));
                    return true;
                });
            }
        }
        else
        {
            MonetaFile.ValidateSignature(path);
            using var conn = MonetaFile.OpenConnection(path, readOnly: true);
            var snap = MonetaFile.ReadValidated(conn);
            if (snap.SchemaVersion != journal.TargetSchemaVersion)
                throw new DocumentException(DocumentError.VerificationFailed, L.Get("MonetaBackup.ThePublishedFileDoesNotMatchTheVerified"));
        }
    }

    private static void VerifyHashExact(string path, string expectedHash)
    {
        var actual = MonetaFile.HashFile(path);
        if (!string.Equals(actual, expectedHash, StringComparison.OrdinalIgnoreCase))
            throw new DocumentException(DocumentError.VerificationFailed, L.Get("MonetaBackup.TheSha256FingerprintOfTheBackupDoes"));
    }

    private static void VerifyHashMatchesAny(string path, string first, string? second)
    {
        var actual = MonetaFile.HashFile(path);
        if (!string.Equals(actual, first, StringComparison.OrdinalIgnoreCase) &&
            (second is null || !string.Equals(actual, second, StringComparison.OrdinalIgnoreCase)))
            throw new DocumentException(DocumentError.VerificationFailed, L.Get("MonetaBackup.TheSha256FingerprintOfTheBackupDoes"));
    }

    private static void SafeDeleteFile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return;
        MonetaFile.CheckNotReparsePoint(path);
        File.Delete(path);
    }

    private static string[] BuildPreservedList(params string?[] paths) =>
        paths.Where(p => !string.IsNullOrWhiteSpace(p) && File.Exists(p)).Select(p => Path.GetFullPath(p!)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    private static bool IsValidJournal(MigrationJournal? j, string expectedTargetFileName) =>
        j is not null &&
        j.FormatVersion == JournalFormatVersion &&
        j.MigrationId != Guid.Empty &&
        j.SourceSchemaVersion >= 1 &&
        j.TargetSchemaVersion > j.SourceSchemaVersion &&
        j.TargetSchemaVersion <= MonetaFile.CurrentSchemaVersion &&
        string.Equals(j.TargetFileName, expectedTargetFileName, StringComparison.OrdinalIgnoreCase) &&
        j.StartedUtc != default &&
        j.StartedUtc.Offset == TimeSpan.Zero &&
        Enum.IsDefined(j.Phase) &&
        j.OriginalLength > 0 &&
        IsValidSha256(j.OriginalSha256) &&
        (j.PreSwapOriginalSha256 is null || IsValidSha256(j.PreSwapOriginalSha256)) &&
        (j.OriginalWalSha256 is null || IsValidSha256(j.OriginalWalSha256)) &&
        (j.PreMigrationBackupSha256 is null || IsValidSha256(j.PreMigrationBackupSha256)) &&
        (j.TempMigratedSha256 is null || IsValidSha256(j.TempMigratedSha256)) &&
        IsSafeSingleFileName(j.TempMigratedFileName) &&
        IsSafeSingleFileName(j.BackupSwapFileName);

    private static bool IsValidSha256(string value) => value is { Length: 64 } && value.All(Uri.IsHexDigit);

    private static bool IsSafeSingleFileName(string? name) =>
        name is null || (!string.IsNullOrWhiteSpace(name) && Path.GetFileName(name) == name && !name.Contains("..", StringComparison.Ordinal));

    private static List<string> FindOrphanedMigrationFiles(string dir, string targetFileName)
    {
        var results = new List<string>();
        if (!Directory.Exists(dir)) return results;
        var prefix = "." + targetFileName + ".";
        foreach (var file in Directory.EnumerateFiles(dir))
        {
            var name = Path.GetFileName(file);
            if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
                (name.EndsWith(".migrated.tmp", StringComparison.OrdinalIgnoreCase) ||
                 name.EndsWith(".pre-swap.bak", StringComparison.OrdinalIgnoreCase) ||
                 name.EndsWith(".preserved-corrupt", StringComparison.OrdinalIgnoreCase) ||
                 name.EndsWith(".rolled-back.tmp", StringComparison.OrdinalIgnoreCase)))
                results.Add(file);
        }
        return results;
    }

    private static List<string> FindOrphanedPartFiles(string dir, string fullTarget)
    {
        // Only surface .part files when the target itself is missing or corrupt; valid targets ignore unrelated .part
        // unless they are clearly tied to an interrupted target write.
        var results = new List<string>();
        if (!Directory.Exists(dir)) return results;
        var targetMissingOrDamaged = !File.Exists(fullTarget);
        if (!targetMissingOrDamaged) return results;
        foreach (var file in Directory.EnumerateFiles(dir, ".*.part"))
        {
            var name = Path.GetFileName(file);
            if (name.Length == 38 && Guid.TryParseExact(name[1..33], "N", out _))
                results.Add(file);
        }
        return results;
    }

    private static RecoveryFileArtifact ProbeFile(string role, string path, string? expectedHash)
    {
        try
        {
            MonetaFile.CheckNotReparsePoint(path);
            if (!File.Exists(path))
                return new(role, path, false, null, null, expectedHash is null ? null : false, MonetaFormat.Invalid, null, "Absent");
            var info = new FileInfo(path);
            string? sha = null;
            MonetaFormat format = MonetaFormat.Invalid;
            int? plainSchema = null;
            try
            {
                sha = MonetaFile.HashFile(path);
                format = MonetaFile.Identify(path);
                if (format == MonetaFormat.Sqlite)
                {
                    using var conn = MonetaFile.OpenConnection(path, readOnly: true);
                    using var cmd = conn.CreateCommand();
                    cmd.CommandText = "PRAGMA user_version;";
                    plainSchema = Convert.ToInt32(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DocumentException or Microsoft.Data.Sqlite.SqliteException)
            {
                return new(role, path, true, info.Length, sha, expectedHash is null ? null : (sha is not null && string.Equals(sha, expectedHash, StringComparison.OrdinalIgnoreCase)),
                    format, plainSchema, ex.Message);
            }

            bool? matches = expectedHash is null ? null : string.Equals(sha, expectedHash, StringComparison.OrdinalIgnoreCase);
            var summary = format switch
            {
                MonetaFormat.Sqlite => $"SQLite (v{plainSchema?.ToString(CultureInfo.InvariantCulture) ?? "?"})",
                MonetaFormat.Protected => "MONETASE v1",
                MonetaFormat.ProtectedBackup => "MONETASE v1 (backup)",
                MonetaFormat.FutureProtected => "MONETASE (future)",
                _ => "Raw / non-Moneta"
            };
            if (matches.HasValue) summary += matches.Value ? " · SHA-256 OK" : " · SHA-256 MISMATCH";
            return new(role, path, true, info.Length, sha, matches, format, plainSchema, summary);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DocumentException)
        {
            return new(role, path, false, null, null, false, MonetaFormat.Invalid, null, ex.Message);
        }
    }

    private static RecoveryReport BuildAmbiguous(string fullTarget, string journalPath, MigrationJournal journal,
        List<RecoveryFileArtifact> preserved, string details) =>
        new(
            fullTarget, journalPath, RecoveryStatus.Ambiguous, journal, preserved,
            RecoveryActionKind.PreserveAllForManualInspection,
            [RecoveryActionKind.PreserveAllForManualInspection, RecoveryActionKind.CopyArtifactToNewFile],
            L.Get("Recovery.AmbiguousHeadline"),
            L.Get("Recovery.AmbiguousExplanation"),
            L.Get("Recovery.AmbiguousRisk"),
            details);

    private static string BuildTechnicalDetails(string targetPath, string journalPath, MigrationJournal? journal,
        IReadOnlyList<RecoveryFileArtifact> artifacts, string? extraError = null)
    {
        var lines = new List<string>
        {
            $"Target: {targetPath}",
            $"Journal: {journalPath}"
        };
        if (journal is not null)
        {
            lines.Add($"MigrationId: {journal.MigrationId:D}");
            lines.Add($"Phase: {journal.Phase} | Schema: v{journal.SourceSchemaVersion} -> v{journal.TargetSchemaVersion} | Protected: {journal.IsProtected}");
            lines.Add($"StartedUtc: {journal.StartedUtc:O}");
            lines.Add($"OriginalSha256: {journal.OriginalSha256}");
            if (journal.PreSwapOriginalSha256 is not null) lines.Add($"PreSwapOriginalSha256: {journal.PreSwapOriginalSha256}");
            if (journal.TempMigratedSha256 is not null) lines.Add($"TempMigratedSha256: {journal.TempMigratedSha256}");
            if (journal.PreMigrationBackupSha256 is not null) lines.Add($"PreMigrationBackupSha256: {journal.PreMigrationBackupSha256}");
        }
        if (!string.IsNullOrWhiteSpace(extraError))
            lines.Add($"Diagnostic: {extraError}");
        lines.Add("Artifacts:");
        foreach (var a in artifacts)
            lines.Add($"  - [{a.Role}] {a.FilePath} | Exists={a.Exists} | Bytes={a.Length?.ToString(CultureInfo.InvariantCulture) ?? "-"} | {a.Summary} | SHA256={a.Sha256 ?? "-"}");
        return string.Join(Environment.NewLine, lines);
    }
}
