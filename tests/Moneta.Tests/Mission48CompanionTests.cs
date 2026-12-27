using Microsoft.Data.Sqlite;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moneta.App;
using Moneta.Core;
using Moneta.Core.Presentation;
using Moneta.Infrastructure.Storage;

namespace Moneta.Tests;

[TestClass]
public sealed class Mission48CompanionTests
{
    [TestMethod]
    public void NormalSwitchCloseAndDeleteLeaveOnlyTheDocumentsAndCertifiedBackup()
    {
        using var folder = new TestFolder();
        var first = folder.File("first # test é.moneta");
        var second = folder.File("second.moneta");
        var backup = folder.File("backup.moneta");
        var restored = folder.File("restored.moneta");
        using var workspace = new DocumentWorkspace();
        workspace.New("Synthetic first");
        var currency = new CurrencyRegistry().Get("EUR");
        workspace.Model!.AddAccount("Synthetic account", currency, null, 1000m, null);
        var entry = workspace.Model.AddTransaction(new(new(2026, 1, 1), 42.35m, TransactionDirection.Debit, "Synthetic"));
        workspace.Save(first);
        AssertActiveWindowsCompanions(first, ordinary: true);
        Assert.AreEqual(DocumentError.InUse, Assert.ThrowsException<DocumentException>(() => MonetaFile.Open(first)).Error);
        var saved = workspace.SavedSnapshot!;
        using (var file = MonetaFile.Create(second, FinancialDocument.New("Synthetic second"))) { }
        workspace.Open(second);
        AssertNoCompanions(first);
        var verified = MonetaFile.Inspect(first);
        Assert.AreEqual(saved.LedgerDigest, verified.LedgerDigest);
        AssertNoCompanions(first);
        using (var file = MonetaFile.Open(first)) MonetaBackup.Create(file, backup);
        using (var file = MonetaBackup.Restore(backup, restored))
        {
            Assert.AreEqual(saved.LedgerDigest, file.Snapshot.LedgerDigest);
            Assert.AreEqual(42.35m, file.GetTransaction(entry.Id)!.Amount);
            CheckIntegrity(file.Connection);
        }
        AssertNoCompanions(backup);
        AssertNoCompanions(restored);
        Assert.IsTrue(File.Exists(backup + ".manifest.json"));
        workspace.Close();
        AssertNoCompanions(second);
        File.Delete(first);
        AssertNoCompanions(first);
    }

    [TestMethod]
    public void BusyReadSnapshotDoesNotRetainWriterLeaseOrLoseCommittedFrames()
    {
        using var folder = new TestFolder();
        var path = folder.File("snapshot.moneta");
        using (var file = MonetaFile.Create(path, FinancialDocument.New("Before")))
        using (var reader = MonetaFile.OpenConnection(path, readOnly: true))
        using (var transaction = reader.BeginTransaction(deferred: true))
        using (var command = reader.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = "SELECT name FROM Document;";
            Assert.AreEqual("Before", command.ExecuteScalar());
            file.Save(file.Snapshot with { Name = "Committed after snapshot" });
            file.Dispose();
            if (OperatingSystem.IsWindows()) Assert.IsFalse(File.Exists(path + ".lock"));
            Assert.AreEqual("Before", command.ExecuteScalar());
            Assert.IsTrue(File.Exists(path + "-wal"));
        }
        using (var reopened = MonetaFile.Open(path))
        {
            Assert.AreEqual("Committed after snapshot", reopened.Snapshot.Name);
            CheckIntegrity(reopened.Connection);
        }
        AssertNoCompanions(path);
    }

    [TestMethod]
    public void ProtectedLeaseDoesNotCreateSqliteCompanionsAndPreservesUnrecognizedMarkers()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var folder = new TestFolder();
        var path = folder.File("protected.moneta");
        const string password = "Synthetic M48 companion test phrase";
        using (var file = MonetaFile.CreateProtected(path, FinancialDocument.New("Synthetic protected"), password))
        {
            AssertActiveWindowsCompanions(path, ordinary: false);
            Assert.AreEqual(DocumentError.InUse, Assert.ThrowsException<DocumentException>(() => MonetaFile.OpenProtected(path, password)).Error);
        }
        AssertNoCompanions(path);
        var marker = path + ".lock";
        const string contents = "Synthetic file that is not a Moneta lock";
        File.WriteAllText(marker, contents);
        using (var reopened = MonetaFile.OpenProtected(path, password)) CheckIntegrity(reopened.Connection);
        Assert.AreEqual(contents, File.ReadAllText(marker));
        File.WriteAllBytes(marker, []);
        using (var reopened = MonetaFile.OpenProtected(path, password)) CheckIntegrity(reopened.Connection);
        AssertNoCompanions(path);
    }

    [TestMethod]
    public void OrphanedJournalAndManifestArePreserved()
    {
        using var folder = new TestFolder();
        var path = folder.File("missing.moneta");
        var wal = path + "-wal";
        var shm = path + "-shm";
        var manifest = path + ".manifest.json";
        byte[] sentinel = [3, 5, 8, 13];
        foreach (var file in new[] { wal, shm, manifest }) File.WriteAllBytes(file, sentinel);
        Assert.AreEqual(DocumentError.DestinationExists,
            Assert.ThrowsException<DocumentException>(() => MonetaFile.Create(path, FinancialDocument.New("Synthetic"))).Error);
        foreach (var file in new[] { wal, shm, manifest }) CollectionAssert.AreEqual(sentinel, File.ReadAllBytes(file));
    }

    [TestMethod]
    public void WorkspaceCloseWithActiveReaderReleasesLeaseAndRecoversWal()
    {
        using var folder = new TestFolder();
        var path = folder.File("workspace-reader.moneta");
        var currency = new CurrencyRegistry().Get("EUR");
        Guid entryId;
        using var workspace = new DocumentWorkspace();
        workspace.New("Workspace before");
        workspace.Model!.AddAccount("Synthetic account", currency, null, 500m, null);
        workspace.Save(path);
        using (var reader = MonetaFile.OpenConnection(path, readOnly: true))
        using (var tx = reader.BeginTransaction(deferred: true))
        using (var command = reader.CreateCommand())
        {
            command.Transaction = tx;
            command.CommandText = "SELECT name FROM Document;";
            Assert.AreEqual("Workspace before", command.ExecuteScalar());
            entryId = workspace.Model.AddTransaction(new(new(2026, 2, 1), 15.75m, TransactionDirection.Debit, "WAL frame")).Id;
            workspace.Save();
            workspace.Close();
            if (OperatingSystem.IsWindows()) Assert.IsFalse(File.Exists(path + ".lock"));
            Assert.AreEqual("Workspace before", command.ExecuteScalar());
            Assert.IsTrue(File.Exists(path + "-wal"));
        }
        using (var reopened = MonetaFile.Open(path))
        {
            Assert.AreEqual(15.75m, reopened.GetTransaction(entryId)!.Amount);
            CheckIntegrity(reopened.Connection);
        }
        AssertNoCompanions(path);
    }

    [TestMethod]
    public void Schema13MigrationWithRecoverableWalPreservesSourceAndMigratesWalFrames()
    {
        using var folder = new TestFolder();
        var seed = folder.File("seed-v13.moneta");
        var source = folder.File("wal-v13.moneta");
        var migrated = folder.File("migrated-v14.moneta");
        var backup = folder.File("pre-migration-v13.moneta");
        var fixture = FinancialDocument.New("Before WAL");
        using (var file = MonetaFile.Create(seed, fixture)) { }
        using (var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = seed, Pooling = false }.ToString()))
        {
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = """
                DROP TABLE InvestmentTrades;
                DROP TABLE InvestmentQuotes;
                DROP TABLE InvestmentAssets;
                DROP TABLE InvestmentPortfolios;
                UPDATE Document SET schema_version=13,min_reader=13,min_writer=13,creator_version='Moneta-13';
                UPDATE MigrationHistory SET version=13,migration_id='create-v13',definition='native-accounts-v13';
                PRAGMA user_version=13;
                PRAGMA journal_mode=WAL;
                """;
            command.ExecuteNonQuery();
        }
        using (var reader = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = seed, Pooling = false }.ToString()))
        {
            reader.Open();
            using var tx = reader.BeginTransaction(deferred: true);
            using var read = reader.CreateCommand();
            read.Transaction = tx;
            read.CommandText = "SELECT name FROM Document;";
            Assert.AreEqual("Before WAL", read.ExecuteScalar());
            using (var writer = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = seed, Pooling = false }.ToString()))
            {
                writer.Open();
                using var update = writer.CreateCommand();
                update.CommandText = "UPDATE Document SET name='Recovered from WAL';";
                update.ExecuteNonQuery();
                File.Copy(seed, source);
                File.Copy(seed + "-wal", source + "-wal");
            }
            Assert.AreEqual("Before WAL", read.ExecuteScalar());
        }
        var mainBytes = File.ReadAllBytes(source);
        var walBytes = File.ReadAllBytes(source + "-wal");
        using (var upgraded = MonetaBackup.Migrate(source, migrated, backup))
        {
            Assert.AreEqual(14, upgraded.Snapshot.SchemaVersion);
            Assert.AreEqual("Recovered from WAL", upgraded.Snapshot.Name);
            CheckIntegrity(upgraded.Connection);
        }
        Assert.AreEqual("Recovered from WAL", MonetaBackup.Inspect(backup).Snapshot.Name);
        CollectionAssert.AreEqual(mainBytes, File.ReadAllBytes(source));
        CollectionAssert.AreEqual(walBytes, File.ReadAllBytes(source + "-wal"));
        AssertNoCompanions(migrated);
        AssertNoCompanions(backup);
    }

    [TestMethod]
    public void DeleteDeniedLockAclStillAllowsOpenSaveAndCloseOnWindows()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var folder = new TestFolder();
        var restricted = Directory.CreateDirectory(folder.File("acl-restricted"));
        var lockPath = Path.Combine(restricted.FullName, "acl.moneta.lock");
        File.WriteAllBytes(lockPath, []);
        var lockInfo = new FileInfo(lockPath);
        var user = System.Security.Principal.WindowsIdentity.GetCurrent().User!;
        var denyChildDelete = new System.Security.AccessControl.FileSystemAccessRule(
            user,
            System.Security.AccessControl.FileSystemRights.DeleteSubdirectoriesAndFiles,
            System.Security.AccessControl.AccessControlType.Deny);
        var denyFileDeleteAndAttrs = new System.Security.AccessControl.FileSystemAccessRule(
            user,
            System.Security.AccessControl.FileSystemRights.Delete | System.Security.AccessControl.FileSystemRights.WriteAttributes,
            System.Security.AccessControl.AccessControlType.Deny);
        var dirSecurity = restricted.GetAccessControl();
        dirSecurity.AddAccessRule(denyChildDelete);
        restricted.SetAccessControl(dirSecurity);
        var fileSecurity = lockInfo.GetAccessControl();
        fileSecurity.AddAccessRule(denyFileDeleteAndAttrs);
        lockInfo.SetAccessControl(fileSecurity);
        try
        {
            using (var lease = StorageCompanions.OpenLease(lockPath))
            {
                Assert.IsTrue(lease.CanWrite);
                Assert.ThrowsException<IOException>(() => StorageCompanions.OpenLease(lockPath));
            }
            Assert.IsTrue(File.Exists(lockPath));
        }
        finally
        {
            if (File.Exists(lockPath))
            {
                var restoreFile = lockInfo.GetAccessControl();
                restoreFile.RemoveAccessRule(denyFileDeleteAndAttrs);
                lockInfo.SetAccessControl(restoreFile);
            }
            var restoreDir = restricted.GetAccessControl();
            restoreDir.RemoveAccessRule(denyChildDelete);
            restricted.SetAccessControl(restoreDir);
        }
    }

    private static void AssertActiveWindowsCompanions(string path, bool ordinary)
    {
        if (!OperatingSystem.IsWindows()) return;
        Assert.IsFalse(File.GetAttributes(path).HasFlag(FileAttributes.Hidden));
        foreach (var suffix in new[] { "-wal", "-shm" })
        {
            Assert.AreEqual(ordinary, File.Exists(path + suffix), suffix);
            if (ordinary) Assert.IsTrue(File.GetAttributes(path + suffix).HasFlag(FileAttributes.Hidden), suffix);
        }
    }

    private static void AssertNoCompanions(string path)
    {
        foreach (var suffix in new[] { "-wal", "-shm", "-journal" })
            Assert.IsFalse(File.Exists(path + suffix), suffix);
        if (OperatingSystem.IsWindows())
            Assert.IsFalse(Directory.EnumerateFiles(Path.GetDirectoryName(path)!, Path.GetFileName(path) + ".lock").Any(), ".lock");
    }

    private static void CheckIntegrity(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA quick_check;";
        Assert.AreEqual("ok", command.ExecuteScalar());
    }

    private sealed class TestFolder : IDisposable
    {
        private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("moneta-companions-");
        public string File(string name) => Path.Combine(directory.FullName, name);
        public void Dispose() => directory.Delete(recursive: true);
    }
}
