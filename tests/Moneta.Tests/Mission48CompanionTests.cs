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
