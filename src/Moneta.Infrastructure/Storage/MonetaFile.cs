using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using Microsoft.Data.Sqlite;
using Moneta.Core;

namespace Moneta.Infrastructure.Storage;

/// <summary>A local, exclusively opened Moneta document. Financial changes are committed only by Save.</summary>
public sealed partial class MonetaFile : IDisposable, ILedgerSource, IReconciliationSource, ITransferSource, IAccountHistorySource, IDraftHistoryBaseline
{
    public const int CurrentSchemaVersion = 15;
    public const int ApplicationId = 0x4D4E5441;
    private const int TimeoutSeconds = 3;
    private readonly FileStream ownership;
    private bool closed;
    private LedgerLookup ledgerLookup;
    private long draftDataVersion;
    internal SqliteConnection Connection { get; private set; }
    public string FilePath { get; }
    public FinancialDocument Snapshot { get; private set; }

    private MonetaFile(string path, SqliteConnection connection, FileStream ownership, FinancialDocument snapshot)
    {
        FilePath = path;
        Connection = connection;
        this.ownership = ownership;
        Snapshot = snapshot;
        ledgerLookup = new(snapshot);
        draftDataVersion = ReadDataVersion();
        if (Path.IsPathFullyQualified(connection.DataSource)) StorageCompanions.HideWalFiles(path);
    }

    public void ValidateDraftHistoryReference()
    {
        ObjectDisposedException.ThrowIf(closed, this);
        try
        {
            if (ReadDataVersion() != draftDataVersion)
                throw Error(DocumentError.InvalidData, L.Get("MonetaFile.TheDocumentHasBeenModifiedByAnotherSqlite"));
        }
        catch (Exception exception) when (exception is not DocumentException) { throw Translate(exception, DocumentError.InvalidData); }
    }

    private long ReadDataVersion(SqliteTransaction? transaction = null)
    {
        using var command = Connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "PRAGMA data_version;";
        return (long)command.ExecuteScalar()!;
    }

    /// <summary>Creates a document without reconciliation history; formal reconciliation requires an already saved source.</summary>
    public static MonetaFile Create(string path, FinancialDocument snapshot, IReadOnlyCollection<TransactionChange>? changes = null,
        IReadOnlyCollection<TransferChange>? transfers = null, IReadOnlyCollection<AttachmentEdit>? attachments = null) =>
        Create(path, snapshot, changes, transfers, null, attachments);

    internal static MonetaFile Create(string path, FinancialDocument snapshot, IReadOnlyCollection<TransactionChange>? changes,
        IReadOnlyCollection<TransferChange>? transfers, byte[]? provenance, IReadOnlyCollection<AttachmentEdit>? attachments = null)
    {
        path = ValidatePath(path, false);
        ValidateSnapshot(snapshot);
        snapshot = Freeze(snapshot);
        changes = changes?.ToArray() ?? Array.Empty<TransactionChange>();
        transfers = transfers?.ToArray() ?? Array.Empty<TransferChange>();
        var temporary = Path.Combine(Path.GetDirectoryName(path)!, $".{Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp");
        FileStream? gate = null;
        try
        {
            gate = AcquireOwnership(path);
            EnsureNewDestination(path);
            using (new FileStream(temporary, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None)) { }
            using (var connection = OpenConnection(temporary, false))
            {
                snapshot = Initialize(connection, snapshot, changes, transfers, provenance, attachments);
                Checkpoint(connection);
                // Read-only verification must not recreate WAL companions under the unpublished name.
                if (!string.Equals(Scalar(connection, "PRAGMA journal_mode=DELETE;")?.ToString(), "delete", StringComparison.OrdinalIgnoreCase))
                    throw Error(DocumentError.VerificationFailed, L.Get("MonetaFile.TheTemporaryFileCannotBeMadeAutonomous"));
            }
            using (var validation = OpenConnection(temporary, true)) VerifySnapshot(snapshot, ReadValidated(validation));
            EnsureNewDestination(path);
            File.Move(temporary, path, false);
            var writable = OpenConnection(path, false);
            try
            {
                var published = ReadValidated(writable);
                VerifySnapshot(snapshot, published);
                var result = new MonetaFile(path, writable, gate, published);
                gate = null;
                return result;
            }
            catch { writable.Dispose(); throw; }
        }
        catch (Exception exception) when (exception is not DocumentException)
        {
            throw Translate(exception, File.Exists(path) ? DocumentError.DestinationExists : DocumentError.WriteFailed);
        }
        finally
        {
            gate?.Dispose();
            // Only our unpublished principal is disposable; SQLite alone manages recovery journals.
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    private static FinancialDocument Initialize(SqliteConnection connection, FinancialDocument snapshot,
        IReadOnlyCollection<TransactionChange> changes, IReadOnlyCollection<TransferChange> transfers, byte[]? provenance,
        IReadOnlyCollection<AttachmentEdit>? attachments = null)
    {
        using var transaction = connection.BeginTransaction();
        if (snapshot.AttachmentDigest is not null) throw BadAttachment();
        Execute(connection, SchemaSql(CurrentSchemaVersion), transaction);
        Execute(connection, $"PRAGMA application_id={ApplicationId}; PRAGMA user_version={CurrentSchemaVersion};", transaction);
        ValidateReconciliationChanges(connection, snapshot, changes, ReconciliationBatch.Empty, transaction, creating: true);
        ValidateTransferChanges(connection, snapshot, changes, transfers, transaction, creating: true);
        WriteSnapshot(connection, snapshot, transaction);
        WriteCatalog(connection, snapshot, transaction);
        WriteExtraDefinitions(connection, transaction, snapshot);
        ApplyChanges(connection, snapshot, changes, transaction, creating: true);
        WriteTransferChanges(connection, transfers, transaction);
        WriteInvestments(connection, transaction, snapshot.Investments, InvestmentBook.Empty);
        WriteSchedule(connection, transaction, snapshot, null, changes, transfers);
        WriteAnalysis(connection, transaction, snapshot, null);
        WritePlanning(connection, transaction, snapshot, null);
        WriteAllocations(connection, transaction, snapshot, null, changes);
        ApplyAttachments(connection, transaction, attachments);
        if (provenance is not null) WriteBankPerfectProvenance(connection, transaction, provenance);
        InsertHistory(connection, transaction, CurrentSchemaVersion, 0, $"create-v{CurrentSchemaVersion}",
            $"native-accounts-v{CurrentSchemaVersion}" + (provenance is null ? "" : "+bankperfect-v1"));
        snapshot = ReadWithinTransaction(connection, false, transaction);
        transaction.Commit();
        return snapshot;
    }

    public static MonetaFile Open(string path)
    {
        path = ValidatePath(path, true);
        FileStream? gate = null;
        SqliteConnection? connection = null;
        try
        {
            gate = AcquireOwnership(path);
            ValidateSignature(path);
            FinancialDocument diagnosticSnapshot;
            bool beforeHasPendingRecovery;
            (byte WriteVersion, uint ChangeCounter, long Length) beforeStamp = default;
            long beforeSchemaVersion = 0, beforePageCount = 0;
            using (var diagnostic = OpenConnection(path, true))
            {
                diagnosticSnapshot = ReadValidated(diagnostic);
                beforeHasPendingRecovery = HasPendingWalOrJournal(path);
                if (!beforeHasPendingRecovery)
                {
                    beforeStamp = ReadSqliteHeaderStamp(path);
                    beforeSchemaVersion = Integer(diagnostic, "PRAGMA schema_version;");
                    beforePageCount = Integer(diagnostic, "PRAGMA page_count;");
                }
            }
            connection = OpenConnection(path, false);
            var snapshot = CanReuseDiagnosticSnapshot(path, connection, beforeHasPendingRecovery, beforeStamp, beforeSchemaVersion, beforePageCount)
                ? diagnosticSnapshot
                : ReadValidated(connection);
            var result = new MonetaFile(path, connection, gate, snapshot);
            connection = null;
            gate = null;
            return result;
        }
        catch (Exception exception) when (exception is not DocumentException) { throw Translate(exception); }
        finally { connection?.Dispose(); gate?.Dispose(); }
    }

    internal static MonetaFile AdoptOpenedPlain(string path, SqliteConnection connection, FileStream ownership, FinancialDocument snapshot) =>
        new(path, connection, ownership, snapshot);

    internal static bool HasPendingWalOrJournal(string path)
    {
        if (File.Exists(path + "-journal")) return true;
        var wal = path + "-wal";
        try { return File.Exists(wal) && new FileInfo(wal).Length != 0; }
        catch (IOException) { return true; }
    }

    private static (byte WriteVersion, uint ChangeCounter, long Length) ReadSqliteHeaderStamp(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        Span<byte> header = stackalloc byte[28];
        if (stream.Read(header) != header.Length)
            throw Error(DocumentError.Corrupt, L.Get("MonetaFile.SqliteSignatureAbsentOrTruncatedNoFileWas"));
        return (header[18], BinaryPrimitives.ReadUInt32BigEndian(header[24..28]), stream.Length);
    }

    private static bool CanReuseDiagnosticSnapshot(
        string path,
        SqliteConnection connection,
        bool beforeHasPendingRecovery,
        (byte WriteVersion, uint ChangeCounter, long Length) beforeStamp,
        long beforeSchemaVersion,
        long beforePageCount)
    {
        if (beforeHasPendingRecovery || HasPendingWalOrJournal(path)) return false;
        var afterStamp = ReadSqliteHeaderStamp(path);
        var counterMatches = afterStamp.ChangeCounter == beforeStamp.ChangeCounter ||
            (beforeStamp.WriteVersion != 2 && afterStamp.ChangeCounter == unchecked(beforeStamp.ChangeCounter + 1u));
        return afterStamp.Length == beforeStamp.Length &&
               counterMatches &&
               Integer(connection, "PRAGMA schema_version;") == beforeSchemaVersion &&
               Integer(connection, "PRAGMA page_count;") == beforePageCount;
    }

    public static FinancialDocument Inspect(string path)
    {
        path = ValidatePath(path, true);
        try
        {
            ValidateSignature(path);
            using var guard = TryGuardForStableRead(path);
            using var connection = guard is null ? OpenConnection(path, true) : OpenStableRead(guard);
            return ReadValidated(connection);
        }
        catch (Exception exception) when (exception is not DocumentException) { throw Translate(exception); }
    }

    public void Save(FinancialDocument snapshot, IReadOnlyCollection<TransactionChange>? changes = null, ReconciliationBatch? reconciliation = null, IReadOnlyCollection<TransferChange>? transfers = null,
        IReadOnlyCollection<AttachmentEdit>? attachments = null)
    {
        ObjectDisposedException.ThrowIf(closed, this);
        if (protection is null) SaveCore(snapshot, changes, reconciliation, transfers, attachments);
        else SaveProtected(snapshot, changes, reconciliation, transfers, attachments);
    }

    private void SaveCore(FinancialDocument snapshot, IReadOnlyCollection<TransactionChange>? changes = null, ReconciliationBatch? reconciliation = null, IReadOnlyCollection<TransferChange>? transfers = null,
        IReadOnlyCollection<AttachmentEdit>? attachments = null)
    {
        ObjectDisposedException.ThrowIf(closed, this);
        ValidateSnapshot(snapshot, allowLegacy: false, baselineExtraDefinitions: Snapshot.ExtraFieldDefinitions);
        snapshot = Freeze(snapshot);
        changes = changes?.ToArray() ?? Array.Empty<TransactionChange>();
        reconciliation = FreezeBatch(reconciliation);
        transfers = transfers?.ToArray() ?? Array.Empty<TransferChange>();
        if (!reconciliation.IsEmpty && !snapshot.Allocations.SequenceEqual(Snapshot.Allocations))
            throw Error(DocumentError.InvalidData, L.Get("Advanced.Incompatible"));
        if (transfers.Count != 0 && (reconciliation.Sessions.Count != 0 || reconciliation.Events.Count != 0))
            throw Error(DocumentError.InvalidData, L.Get("MonetaFile.FirstSaveReconciliationChangesBeforeChangingATransfer"));
        if (snapshot.Id != Snapshot.Id || snapshot.BackupFamilyId != Snapshot.BackupFamilyId || snapshot.CreatedUtc != Snapshot.CreatedUtc)
            throw Error(DocumentError.InvalidData, L.Get("MonetaFile.TheIdentityAndDateOfCreationOfThe"));
        if (snapshot.ModifiedUtc < Snapshot.ModifiedUtc)
            throw Error(DocumentError.InvalidData, L.Get("MonetaFile.TheDateOfAmendmentCannotBeChanged"));
        var accounts = snapshot.Accounts.ToDictionary(account => account.Id);
        var currencies = snapshot.Currencies.ToDictionary(currency => currency.Code, StringComparer.Ordinal);
        foreach (var previous in Snapshot.Accounts)
        {
            if (!accounts.TryGetValue(previous.Id, out var current))
                continue; // Removals are checked against persisted history inside the write transaction.
            if (current.CreatedUtc != previous.CreatedUtc || current.ModifiedUtc < previous.ModifiedUtc)
                throw Error(DocumentError.InvalidData, L.Get("AccountManagement.AccountTimestamps"));
        }
        foreach (var previous in Snapshot.Currencies)
            if (!currencies.TryGetValue(previous.Code, out var current) || current.DecimalPlaces != previous.DecimalPlaces)
                throw Error(DocumentError.InvalidData, L.Get("MonetaFile.ARegisteredCurrencyCannotBeDeletedOrChanged"));
        var categories = snapshot.Categories.ToDictionary(value => value.Id);
        if (Snapshot.Categories.Any(item => categories.TryGetValue(item.Id, out var revised) &&
                revised.ParentId != item.ParentId && !snapshot.ReparentedCategories.Contains(item.Id)) ||
            Snapshot.Categories.Select(x => x.Id).Except(categories.Keys).Except(snapshot.RemovedCategories).Any() ||
            Snapshot.Payees.Select(x => x.Id).Except(snapshot.Payees.Select(x => x.Id)).Except(snapshot.RemovedPayees).Any() ||
            Snapshot.PaymentMethods.Select(x => x.Id).Except(snapshot.PaymentMethods.Select(x => x.Id)).Except(snapshot.RemovedMethods).Any())
            throw Error(DocumentError.InvalidData, L.Get("MonetaFile.RegisteredReferencesCannotBeDeletedOrChangedParent"));
        try
        {
            using var transaction = Connection.BeginTransaction();
            var externallyChanged = ReadDataVersion(transaction) != draftDataVersion;
            if (!externallyChanged &&
                changes.Count == 0 &&
                reconciliation.IsEmpty &&
                transfers.Count == 0 &&
                (attachments is null || attachments.Count == 0) &&
                SameEditableState(Snapshot, snapshot))
            {
                transaction.Commit();
                return;
            }
            var persisted = externallyChanged ? ReadWithinTransaction(Connection, false, transaction) : Snapshot;
            if (externallyChanged && !SameSnapshot(Snapshot, persisted))
                throw Error(DocumentError.InvalidData, L.Get("MonetaFile.TheDocumentHasBeenModifiedByAnotherSqlite"));
            ValidateCategoryParentChanges(persisted, categories, transaction);
            RemoveObsoleteBudgets(Connection, transaction, snapshot, persisted);
            RemoveObsoleteLoans(Connection, transaction, snapshot, persisted);
            ValidateAccountChanges(persisted, snapshot, accounts, changes, reconciliation, transaction);
            ValidateReconciliationChanges(Connection, snapshot, changes, reconciliation, transaction, creating: false, baseline: persisted);
            ValidateTransferChanges(Connection, snapshot, changes, transfers, transaction, creating: false, baseline: persisted);
            ValidateInvestmentEdit(Connection, transaction, persisted, snapshot.Investments);
            WriteSnapshot(Connection, snapshot, transaction, persisted);
            WriteCatalog(Connection, snapshot, transaction, persisted);
            WriteExtraDefinitions(Connection, transaction, snapshot, persisted);
            WriteReconciliationChanges(Connection, snapshot, reconciliation, transaction);
            ApplyChanges(Connection, snapshot, changes, transaction, creating: false, persisted);
            WriteTransferChanges(Connection, transfers, transaction);
            WriteInvestments(Connection, transaction, snapshot.Investments, persisted.Investments);
            WriteSchedule(Connection, transaction, snapshot, persisted, changes, transfers);
            WriteAnalysis(Connection, transaction, snapshot, persisted);
            WritePlanning(Connection, transaction, snapshot, persisted);
            WriteAllocations(Connection, transaction, snapshot, persisted, changes);
            // Rows absent from the new catalogue still have their shifted ordinals.
            // Foreign keys reject any residual use, including historical tombstones.
            if (!snapshot.Categories.SequenceEqual(persisted.Categories) ||
                !snapshot.Payees.SequenceEqual(persisted.Payees) ||
                !snapshot.PaymentMethods.SequenceEqual(persisted.PaymentMethods))
            {
                Execute(Connection, $"DELETE FROM Categories WHERE ordinal>={snapshot.Categories.Count};" +
                    $"DELETE FROM Payees WHERE ordinal>={snapshot.Payees.Count};" +
                    $"DELETE FROM PaymentMethods WHERE ordinal>={snapshot.PaymentMethods.Count};", transaction);
            }
            ApplyAttachments(Connection, transaction, attachments);
            HashSet<Guid>? addedAttachmentIds = null;
            if (attachments is { Count: > 0 })
            {
                foreach (var edit in attachments)
                    if (edit is AttachmentEdit.Add add) (addedAttachmentIds ??= []).Add(add.Id);
            }
            var saved = externallyChanged
                ? ReadWithinTransaction(Connection, false, transaction)
                : ReadWithinTransaction(Connection, false, transaction, checkIntegrity: false, verifyAllAttachmentBlobs: false, verifyAttachmentIds: addedAttachmentIds);
            var savedLookup = new LedgerLookup(saved);
            var savedDataVersion = ReadDataVersion(transaction);
            transaction.Commit();
            Snapshot = saved;
            ledgerLookup = savedLookup;
            draftDataVersion = savedDataVersion;
        }
        catch (Exception exception) when (exception is not DocumentException) { throw Translate(exception, DocumentError.WriteFailed); }
    }

    public void Close() => Close(requireCheckpoint: true);

    private void Close(bool requireCheckpoint)
    {
        if (closed) return;
        if (protection is not null)
        {
            lock (protectedWriter)
            {
                if (closed) return;
                if (publishing) throw Error(DocumentError.InUse, L.Get("MonetaFile.ThisDocumentIsAlreadyOpenOrItsLock"));
                closed = true;
                protection.Dispose();
                Snapshot = null!;
                ledgerLookup = null!;
                try { Connection.Dispose(); }
                finally { ownership.Dispose(); }
            }
            return;
        }
        if (requireCheckpoint)
        {
            // Explicit consolidation must report a busy database and keep the lease for retry.
            try { Checkpoint(Connection); }
            catch (Exception error) when (error is not DocumentException) { throw Translate(error, DocumentError.WriteFailed); }
        }
        closed = true;
        try
        {
            // Let active readers finish. Uncheckpointed frames remain available for SQLite recovery.
            if (!requireCheckpoint) Execute(Connection, "PRAGMA wal_checkpoint(PASSIVE);");
        }
        catch (Exception error) when (error is not DocumentException) { throw Translate(error, DocumentError.WriteFailed); }
        finally
        {
            try { Connection.Dispose(); }
            finally { ownership.Dispose(); }
        }
    }

    public void Dispose() => Close(requireCheckpoint: false);

    internal static void EnsureNewDestination(string path)
    {
        foreach (var suffix in new[] { "", "-wal", "-shm", "-journal" })
            if (File.Exists(path + suffix) || Directory.Exists(path + suffix))
                throw Error(DocumentError.DestinationExists, L.Get("MonetaFile.TheDestinationOrASqliteJournalAlreadyExists"));
    }

    private static bool SameEditableState(FinancialDocument expected, FinancialDocument actual) =>
        expected.Id == actual.Id && expected.BackupFamilyId == actual.BackupFamilyId && expected.Name == actual.Name &&
        expected.CreatedUtc == actual.CreatedUtc && expected.ModifiedUtc == actual.ModifiedUtc &&
        expected.SchemaVersion == actual.SchemaVersion && expected.SelectedAccountId == actual.SelectedAccountId &&
        expected.Currencies.SequenceEqual(actual.Currencies) && expected.Accounts.SequenceEqual(actual.Accounts) &&
        expected.Categories.SequenceEqual(actual.Categories) &&
        expected.Payees.SequenceEqual(actual.Payees) &&
        expected.PaymentMethods.SequenceEqual(actual.PaymentMethods) &&
        expected.RemovedCategories.Count == 0 && actual.RemovedCategories.Count == 0 &&
        expected.ReparentedCategories.Count == 0 && actual.ReparentedCategories.Count == 0 &&
        expected.RemovedPayees.Count == 0 && actual.RemovedPayees.Count == 0 &&
        expected.RemovedMethods.Count == 0 && actual.RemovedMethods.Count == 0 &&
        expected.ExtraFieldDefinitions.SequenceEqual(actual.ExtraFieldDefinitions) &&
        expected.Investments.ContentEquals(actual.Investments) &&
        expected.Schedules.OrderBy(value => value.Id).SequenceEqual(actual.Schedules.OrderBy(value => value.Id)) &&
        expected.ScheduleHistory.OrderBy(value => (value.PlanId, value.Number, value.Step))
            .SequenceEqual(actual.ScheduleHistory.OrderBy(value => (value.PlanId, value.Number, value.Step))) &&
        SameAnalysis(expected, actual) &&
        SamePlanning(expected, actual) &&
        expected.Allocations.OrderBy(x => x.TransactionId).SequenceEqual(actual.Allocations.OrderBy(x => x.TransactionId));

    private static bool SameSnapshot(FinancialDocument expected, FinancialDocument actual) =>
        expected.Id == actual.Id && expected.BackupFamilyId == actual.BackupFamilyId && expected.Name == actual.Name &&
        expected.CreatedUtc == actual.CreatedUtc && expected.ModifiedUtc == actual.ModifiedUtc &&
        expected.SchemaVersion == actual.SchemaVersion && expected.SelectedAccountId == actual.SelectedAccountId &&
        expected.Currencies.SequenceEqual(actual.Currencies) && expected.Accounts.SequenceEqual(actual.Accounts) &&
        expected.Categories.SequenceEqual(actual.Categories) &&
        expected.ExtraFieldDefinitions.SequenceEqual(actual.ExtraFieldDefinitions) &&
        expected.Investments.ContentEquals(actual.Investments) &&
        expected.Payees.OrderBy(value => value.Id).SequenceEqual(actual.Payees.OrderBy(value => value.Id)) &&
        expected.PaymentMethods.OrderBy(value => value.Id).SequenceEqual(actual.PaymentMethods.OrderBy(value => value.Id)) &&
        expected.AttachmentDigest == actual.AttachmentDigest && expected.LedgerDigest == actual.LedgerDigest && expected.OperationCount == actual.OperationCount &&
        expected.ReconciliationCount == actual.ReconciliationCount && expected.ReconciliationEventCount == actual.ReconciliationEventCount &&
        expected.TransferCount == actual.TransferCount &&
        expected.BankPerfectProvenanceHash == actual.BankPerfectProvenanceHash &&
        expected.Schedules.OrderBy(value => value.Id).SequenceEqual(actual.Schedules.OrderBy(value => value.Id)) &&
        expected.ScheduleHistory.OrderBy(value => (value.PlanId, value.Number, value.Step))
            .SequenceEqual(actual.ScheduleHistory.OrderBy(value => (value.PlanId, value.Number, value.Step))) && SameAnalysis(expected, actual) &&
        SamePlanning(expected, actual) &&
        expected.Allocations.OrderBy(x => x.TransactionId).SequenceEqual(actual.Allocations.OrderBy(x => x.TransactionId));

    private static void VerifySnapshot(FinancialDocument expected, FinancialDocument actual)
    {
        if (!SameSnapshot(expected, actual))
            throw Error(DocumentError.VerificationFailed, L.Get("MonetaFile.ThePublishedFileDoesNotFullyMatchThe"));
    }

    private static FileStream? TryGuardForStableRead(string path)
    {
        if (!OperatingSystem.IsWindows()) return null;
        try { return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read); }
        catch (IOException error) when ((error.HResult & 0xffff) is 32 or 33) { return null; }
    }

    internal static SqliteConnection OpenStableRead(FileStream readGuard)
    {
        // Only callers holding a Windows file handle that excludes writers and deletion may opt
        // out of WAL locking. Any existing companion requires normal SQLite recovery semantics.
        var path = readGuard.Name;
        var standalone = OperatingSystem.IsWindows() && !StorageCompanions.HasRecoveryFiles(path);
        return OpenConnection(path, readOnly: true, immutable: standalone);
    }

    internal static SqliteConnection OpenConnection(string path, bool readOnly) =>
        OpenConnection(path, readOnly, immutable: false);

    private static SqliteConnection OpenConnection(string path, bool readOnly, bool immutable)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = immutable ? new Uri(path).AbsoluteUri + "?immutable=1" : path,
            Mode = readOnly ? SqliteOpenMode.ReadOnly : SqliteOpenMode.ReadWrite,
            Cache = SqliteCacheMode.Private,
            Pooling = false,
            DefaultTimeout = TimeoutSeconds
        }.ToString());
        try
        {
            connection.Open();
            connection.EnableExtensions(false);
            Execute(connection, "PRAGMA trusted_schema=OFF; PRAGMA foreign_keys=ON; PRAGMA busy_timeout=3000;");
            var versionText = Convert.ToString(Scalar(connection, "SELECT sqlite_version();"), CultureInfo.InvariantCulture)!;
            if (!Version.TryParse(versionText, out var version) || version < new Version(3, 51, 3))
                throw Error(DocumentError.UnsupportedVersion, L.Get("MonetaFile.TheSqliteEngineMustIncludeTheWalFix"));
            if (Integer(connection, "PRAGMA trusted_schema;") != 0 || Integer(connection, "PRAGMA foreign_keys;") != 1 || Integer(connection, "PRAGMA busy_timeout;") != 3000)
                throw Error(DocumentError.VerificationFailed, L.Get("MonetaFile.UnappliedSqliteSecurityConfiguration"));
            if (!readOnly)
            {
                if (!string.Equals(Convert.ToString(Scalar(connection, "PRAGMA journal_mode=WAL;"), CultureInfo.InvariantCulture), "wal", StringComparison.OrdinalIgnoreCase))
                    throw Error(DocumentError.VerificationFailed, L.Get("MonetaFile.WalModeIsMandatory"));
                Execute(connection, "PRAGMA synchronous=FULL;");
                if (Integer(connection, "PRAGMA synchronous;") != 2)
                    throw Error(DocumentError.VerificationFailed, L.Get("MonetaFile.FullSynchronizationIsMandatory"));
            }
            return connection;
        }
        catch { connection.Dispose(); throw; }
    }

    internal static string ValidatePath(string path, bool mustExist)
    {
        if (string.IsNullOrWhiteSpace(path)) throw Error(DocumentError.InvalidData, L.Get("MonetaFile.FilePathRequired"));
        // Reject BankPerfect before opening, locking, creating, or otherwise touching it.
        if (Path.GetExtension(path).StartsWith(".bp", StringComparison.OrdinalIgnoreCase))
            throw Error(DocumentError.InvalidFormat, L.Get("MonetaFile.ABankperfectFileIsNotAMonetaDocument"));
        try
        {
            var full = Path.GetFullPath(path);
            if (full.StartsWith(@"\\", StringComparison.Ordinal) || full.StartsWith("//", StringComparison.Ordinal))
                throw Error(DocumentError.InvalidData, L.Get("MonetaFile.NetworkPathsAreNotSupported"));
            var root = Path.GetPathRoot(full)!;
            if (new DriveInfo(root).DriveType == DriveType.Network)
                throw Error(DocumentError.InvalidData, L.Get("MonetaFile.AnActiveBaseMustResideOnALocal"));
            if (mustExist && !File.Exists(full)) throw Error(DocumentError.MissingFile, L.Get("MonetaFile.TheRequestedFileDoesNotExist"));
            if (!mustExist && (File.Exists(full) || Directory.Exists(full))) throw Error(DocumentError.DestinationExists, L.Get("MonetaFile.TheDestinationAlreadyExists"));
            if (!Directory.Exists(Path.GetDirectoryName(full))) throw Error(DocumentError.MissingFile, L.Get("MonetaFile.TheDestinationDirectoryDoesNotExist"));
            RejectReparsePoints(full);
            return full;
        }
        catch (Exception exception) when (exception is not DocumentException) { throw Translate(exception, DocumentError.InvalidData); }
    }

    internal static void RejectReparsePoints(string fullPath)
    {
        for (var dir = new DirectoryInfo(Path.GetDirectoryName(fullPath)!); dir is not null; dir = dir.Parent)
            CheckNotReparsePoint(dir.FullName);
        CheckNotReparsePoint(fullPath);
        foreach (var suffix in new[] { "-wal", "-shm", "-journal", ".lock" })
            CheckNotReparsePoint(fullPath + suffix);
    }

    internal static void CheckNotReparsePoint(string path)
    {
        try
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw Error(DocumentError.AccessDenied, L.Get("BackupLibrary.LinkOrRedirectWindowsInTheVersionPath"));
        }
        catch (FileNotFoundException) { }
        catch (DirectoryNotFoundException) { }
    }

    internal static FileStream AcquireOwnership(string path)
    {
        try { return StorageCompanions.OpenLease(path + ".lock"); }
        catch (IOException exception) { throw new DocumentException(DocumentError.InUse, L.Get("MonetaFile.ThisDocumentIsAlreadyOpenOrItsLock"), exception); }
        catch (UnauthorizedAccessException exception) { throw new DocumentException(DocumentError.AccessDenied, L.Get("MonetaFile.AccessToTheLockedDocumentRefused"), exception); }
    }

    internal static void ValidateSignature(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        Span<byte> header = stackalloc byte[16];
        if (stream.Read(header) != header.Length || !header.SequenceEqual("SQLite format 3\0"u8))
            throw Error(DocumentError.InvalidFormat, L.Get("MonetaFile.SqliteSignatureAbsentOrTruncatedNoFileWas"));
    }

    internal static void Checkpoint(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
        using var reader = command.ExecuteReader();
        if (!reader.Read() || reader.GetInt64(0) != 0 || reader.GetInt64(1) != 0 || reader.GetInt64(2) != 0 || reader.Read())
            throw Error(DocumentError.Locked, L.Get("MonetaFile.IncompleteCheckpointKeepDocumentAndAllItsLogs"));
    }

    private static FinancialDocument Freeze(FinancialDocument snapshot) => snapshot with
    {
        Investments = snapshot.Investments.Freeze(),
        Allocations = Array.AsReadOnly(snapshot.Allocations.ToArray()),
        Currencies = Array.AsReadOnly(snapshot.Currencies.ToArray()),
        Accounts = Array.AsReadOnly(snapshot.Accounts.ToArray()),
        Categories = Array.AsReadOnly(snapshot.Categories.ToArray()),
        ExtraFieldDefinitions = Array.AsReadOnly(snapshot.ExtraFieldDefinitions.ToArray()),
        Payees = Array.AsReadOnly(snapshot.Payees.ToArray()),
        PaymentMethods = Array.AsReadOnly(snapshot.PaymentMethods.ToArray()),
        AccountBalances = snapshot.AccountBalances is null ? null :
            new System.Collections.ObjectModel.ReadOnlyDictionary<Guid, decimal>(snapshot.AccountBalances.ToDictionary(pair => pair.Key, pair => pair.Value)),
        Schedules = Array.AsReadOnly(snapshot.Schedules.ToArray()),
        ScheduleHistory = Array.AsReadOnly(snapshot.ScheduleHistory.ToArray()),
        Budgets = Array.AsReadOnly(snapshot.Budgets.Select(item => item with
        {
            Accounts = Array.AsReadOnly(item.Accounts.Order().ToArray()),
            Categories = Array.AsReadOnly(item.Categories.Order().ToArray()),
            MonthlyAllocationsMinor = item.MonthlyAllocationsMinor is { } m ? Array.AsReadOnly(m.ToArray()) : null,
            AlertThresholds = item.AlertThresholds is { } t ? Array.AsReadOnly(t.ToArray()) : null
        }).ToArray()),
        CategoryRules = Array.AsReadOnly(snapshot.CategoryRules.ToArray()),
        Loans = Array.AsReadOnly(snapshot.Loans.ToArray()),
        FrozenReports = Array.AsReadOnly(snapshot.FrozenReports.ToArray()),
        AccountPointedBalances = snapshot.AccountPointedBalances is null ? null :
            new System.Collections.ObjectModel.ReadOnlyDictionary<Guid, decimal>(snapshot.AccountPointedBalances.ToDictionary(pair => pair.Key, pair => pair.Value))
    };

    private static DocumentException Error(DocumentError error, string message) => new(error, message);

    internal static DocumentException Translate(Exception exception, DocumentError fallback = DocumentError.Corrupt)
    {
        if (exception is DocumentException document) return document;
        var error = exception switch
        {
            UnauthorizedAccessException => DocumentError.AccessDenied,
            FileNotFoundException or DirectoryNotFoundException => DocumentError.MissingFile,
            SqliteException sqlite when sqlite.SqliteErrorCode is 5 or 6 => DocumentError.Locked,
            SqliteException sqlite when sqlite.SqliteErrorCode is 8 or 23 => DocumentError.AccessDenied,
            SqliteException sqlite when sqlite.SqliteErrorCode is 11 or 26 => DocumentError.Corrupt,
            SqliteException sqlite when sqlite.SqliteErrorCode is 10 or 13 => DocumentError.WriteFailed,
            _ => fallback
        };
        var message = error switch
        {
            DocumentError.Locked => L.Get("MonetaFile.SqliteIsLockedNoBackupHasBeenConfirmed"),
            DocumentError.WriteFailed => L.Get("MonetaFile.WriteFailed"),
            _ => L.Get("MonetaFile.CouldNotProcessMonetaDocument") + exception.Message
        };
        return new DocumentException(error, message, exception);
    }

    private static void Execute(SqliteConnection connection, string sql, SqliteTransaction? transaction = null)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static object? Scalar(SqliteConnection connection, string sql, SqliteTransaction? transaction = null)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        return command.ExecuteScalar();
    }

    private static long Integer(SqliteConnection connection, string sql, SqliteTransaction? transaction = null) => Convert.ToInt64(Scalar(connection, sql, transaction), CultureInfo.InvariantCulture);
}
