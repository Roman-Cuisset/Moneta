using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moneta.Core;
using Moneta.Core.Presentation;
using Moneta.Infrastructure.Storage;

namespace Moneta.Tests;

[TestClass]
public sealed partial class ProtectedStorageTests
{
    private const string Marker = "SYNTHETIC-M42-NOT-A-REAL-ACCOUNT";
    private readonly string folder = Directory.CreateTempSubdirectory("M42-").FullName;
    private string PathOf(string name) => Path.Combine(folder, name + ".moneta");
    private static char[] Password() => Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToCharArray();
    private readonly char[] password = Password();
    private static string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));

    [TestCleanup]
    public void End()
    {
        MonetaFile.PublicationProbe.Value = null;
        Directory.Delete(folder, true);
    }

    private static MainViewModel Model()
    {
        var model = new MainViewModel(FinancialDocument.New(Marker));
        model.AddAccount(Marker, model.CurrencyRegistry.Get("EUR"), null, 100m, null);
        model.SelectedAccount = model.Accounts.Single();
        model.AddTransaction(new(new DateOnly(2026, 1, 1), 15.55m, TransactionDirection.Debit, Marker));
        return model;
    }

    private MonetaFile Create(string path)
    {
        var model = Model();
        return MonetaFile.CreateProtected(path, model.CaptureDocument(), password, model.PendingChanges);
    }

    private void NoCleartext()
    {
        foreach (var path in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
        {
            Assert.IsFalse(path.EndsWith("-shm") || path.EndsWith("-wal") || path.EndsWith("-journal"));
            if (path.EndsWith(".lock")) { Assert.AreEqual(0L, new FileInfo(path).Length); continue; }
            var bytes = File.ReadAllBytes(path).AsSpan();
            foreach (var encoding in new[] { Encoding.UTF8, Encoding.Unicode })
            {
                Assert.IsFalse(bytes.IndexOf(encoding.GetBytes(Marker)) >= 0);
                Assert.IsFalse(bytes.IndexOf(encoding.GetBytes(password)) >= 0);
            }
            Assert.IsFalse(bytes.IndexOf("SQLite format 3"u8) >= 0);
        }
    }

    [TestMethod]
    public void MemoryEngineAndAttachments()
    {
        var path = PathOf("db");
        var id = Guid.NewGuid();
        var data = Encoding.UTF8.GetBytes(Marker);
        var model = Model();
        var owner = model.PendingChanges.Single().Value.Id;
        using (var file = MonetaFile.CreateProtected(path, model.CaptureDocument(), password, model.PendingChanges))
        {
            Assert.AreEqual(MonetaFormat.Protected, MonetaFile.Identify(path));
            Assert.ThrowsException<DocumentException>(() => MonetaFile.Open(path));
            Assert.ThrowsException<DocumentException>(() => MonetaFile.OpenProtected(path, password));
            Assert.ThrowsException<DocumentException>(() => MonetaBackup.Create(file, PathOf("unsafe")));
            Assert.ThrowsException<DocumentException>(() => MonetaBackup.SaveAs(file, PathOf("unsafe"), file.Snapshot, []));
            Assert.AreEqual("memory", Scalar(file, "PRAGMA journal_mode"));
            Assert.AreEqual(2L, Scalar(file, "PRAGMA temp_store"));
            file.Save(file.Snapshot, attachments: [new AttachmentEdit.Add(id, owner, "test.pdf", data.Length, new MemoryStream(data))]);
            Assert.AreEqual(id, file.ListAttachments(owner).Single().Id);
            Assert.AreEqual(84.45m, file.Snapshot.AccountBalances!.Single().Value);
            NoCleartext();
        }
        using var again = MonetaFile.OpenProtected(path, password);
        using var output = new MemoryStream();
        again.CopyAttachmentTo(id, output);
        CollectionAssert.AreEqual(data, output.ToArray());
        Assert.ThrowsException<DocumentException>(() => again.Save(again.Snapshot, attachments: [new AttachmentEdit.Remove(id, Guid.NewGuid())]));
        again.Save(again.Snapshot, attachments: [new AttachmentEdit.Remove(id, owner)]);
        Assert.AreEqual(0, again.ListAttachments(owner).Count);
        NoCleartext();
    }

    private static object? Scalar(MonetaFile file, string sql)
    {
        using var command = file.Connection.CreateCommand();
        command.CommandText = sql;
        return command.ExecuteScalar();
    }

    [TestMethod]
    public void ProtectAndRemoveOnCopies()
    {
        var path = PathOf("source");
        var model = Model();
        using (var file = MonetaFile.Create(path, model.CaptureDocument(), model.PendingChanges)) { }
        var hash = Hash(path);
        var original = MonetaFile.Inspect(path);
        Guid protectedFamilyId;
        using (var file = MonetaFile.ProtectCopy(path, PathOf("protected"), password))
        {
            protectedFamilyId = file.Snapshot.BackupFamilyId;
            Assert.AreNotEqual(original.BackupFamilyId, protectedFamilyId);
            Assert.AreEqual(MonetaBackup.Digest(original with { BackupFamilyId = protectedFamilyId }), MonetaBackup.Digest(file.Snapshot));
        }
        Assert.AreEqual(hash, Hash(path));
        var encrypted = Hash(PathOf("protected"));
        using var clear = MonetaFile.RemoveProtectionCopy(PathOf("protected"), PathOf("clear"), password);
        Assert.AreNotEqual(protectedFamilyId, clear.Snapshot.BackupFamilyId);
        Assert.AreNotEqual(original.BackupFamilyId, clear.Snapshot.BackupFamilyId);
        Assert.AreEqual(MonetaBackup.Digest(original with { BackupFamilyId = clear.Snapshot.BackupFamilyId }), MonetaBackup.Digest(clear.Snapshot));
        Assert.AreEqual(encrypted, Hash(PathOf("protected")));
    }
}
