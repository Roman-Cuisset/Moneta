using System.Security.Cryptography;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moneta.Core;
using Moneta.Infrastructure.Storage;

namespace Moneta.Tests;

public sealed partial class ProtectedStorageTests
{
    [TestMethod]
    public void PublishedVectors()
    {
        // RFC 5869 A.1 and RFC 7914 section 11 (public test inputs only).
        var output = HKDF.DeriveKey(HashAlgorithmName.SHA256, Enumerable.Repeat((byte)11, 22).ToArray(), 42,
            Convert.FromHexString("000102030405060708090A0B0C"), Convert.FromHexString("F0F1F2F3F4F5F6F7F8F9"));
        Assert.AreEqual("3CB25F25FAACD57A90434F64D0362F2A2D2D0A90CF1A5A4C5DB02D56ECC4C5BF34007208D5B887185865", Convert.ToHexString(output));
        var bytes = Rfc2898DeriveBytes.Pbkdf2("passwd"u8, "salt"u8, 1, HashAlgorithmName.SHA256, 64);
        Assert.AreEqual("55AC046E56E3089FEC1691C22544B605F94185216DDE0465E68B9D57C20DACBC49CA9CCCF179B645991664B39D77EF317C71B845B1E30BD509112041D3A19783", Convert.ToHexString(bytes));
        // AES-256-GCM, empty plaintext and AAD, zero key and IV.
        using var aes = new AesGcm(new byte[32], 16);
        var tag = new byte[16];
        aes.Encrypt(new byte[12], [], Span<byte>.Empty, tag);
        Assert.AreEqual("530F8AFBC74536B9A963B4F1C4CB738B", Convert.ToHexString(tag));
    }

    [TestMethod]
    public void RejectDamageBeforeUsingDatabase()
    {
        var path = PathOf("db");
        using (Create(path)) { }
        var original = File.ReadAllBytes(path);
        foreach (int offset in new[] { 0, 8, 9, 10, 12, 15, 16, 48, 80, 116, 120, 136, original.Length / 2, original.Length - 1 })
        {
            var changed = original.ToArray();
            changed[offset] ^= 0x7f;
            File.WriteAllBytes(path, changed);
            if (offset == 8) Assert.AreEqual(MonetaFormat.FutureProtected, MonetaFile.Identify(path));
            if (offset == 15) Assert.AreEqual(MonetaFormat.Invalid, MonetaFile.Identify(path));
            var ex = Assert.ThrowsException<DocumentException>(() => MonetaFile.OpenProtected(path, password));
            Assert.IsFalse(ex.ToString().Contains(Marker));
            Assert.IsFalse(ex.ToString().AsSpan().Contains(password.AsSpan(), StringComparison.Ordinal));
            CollectionAssert.AreEqual(changed, File.ReadAllBytes(path));
        }
        foreach (var n in new[] { 0, 8, 120, original.Length - 512, original.Length - 1 })
        {
            File.WriteAllBytes(path, original[..n]);
            Assert.ThrowsException<DocumentException>(() => MonetaFile.OpenProtected(path, password));
            Assert.AreEqual((long)n, new FileInfo(path).Length);
        }
        File.WriteAllBytes(path, original);
        var wrong = Password();
        var failure = Assert.ThrowsException<DocumentException>(() => MonetaFile.OpenProtected(path, wrong));
        Assert.AreEqual(DocumentError.AuthenticationFailed, failure.Error);
        Assert.IsFalse(failure.ToString().AsSpan().Contains(wrong.AsSpan(), StringComparison.Ordinal));
    }

    [TestMethod]
    public void PasswordGenerationsAndAuthenticManifest()
    {
        var path = PathOf("source");
        var replacement = Password();
        ProtectedVersion old;
        string digest;
        using (var file = Create(path))
        {
            digest = MonetaBackup.Digest(file.Snapshot);
            old = file.BackupProtected(PathOf("before"));
        }
        Assert.ThrowsException<DocumentException>(() => MonetaFile.ChangePassword(path, Password(), replacement));
        MonetaFile.ChangePassword(path, password, replacement);
        Assert.ThrowsException<DocumentException>(() => MonetaFile.OpenProtected(path, password));
        using var current = MonetaFile.OpenProtected(path, replacement);
        Assert.AreEqual(digest, MonetaBackup.Digest(current.Snapshot));
        var fresh = current.BackupProtected(PathOf("after"));
        Assert.AreEqual(MonetaFormat.ProtectedBackup, MonetaFile.Identify(fresh.Path));
        Assert.ThrowsException<DocumentException>(() => MonetaFile.RestoreProtected(fresh.Path, PathOf("bad"), password));
        Assert.ThrowsException<DocumentException>(() => MonetaFile.RestoreProtected(old.Path, PathOf("bad"), replacement));
        Assert.ThrowsException<DocumentException>(() => MonetaFile.RestoreProtected(old.Path, PathOf("bad"), password, fresh));
        Assert.ThrowsException<DocumentException>(() => MonetaFile.RestoreProtected(old.Path, path, password));
        Assert.ThrowsException<DocumentException>(() => MonetaFile.RestoreProtected(old.Path, PathOf("missing/dir"), password));
        using var restored = MonetaFile.RestoreProtected(old.Path, PathOf("restored"), password, old);
        Assert.AreEqual(digest, MonetaBackup.Digest(restored.Snapshot));
        Assert.AreEqual(old.Sha256, Hash(old.Path));
        using var latest = MonetaFile.RestoreProtected(fresh.Path, PathOf("new"), replacement);
        Assert.AreEqual(digest, MonetaBackup.Digest(latest.Snapshot));
        var data = File.ReadAllBytes(old.Path);
        foreach (int i in new[] { 8, 92, 108, 140, data.Length - 1, -1 })
        {
            var bad = data.ToArray();
            if (i >= 0) bad[i] ^= 2;
            else Array.Resize(ref bad, bad.Length - 1);
            File.WriteAllBytes(old.Path, bad);
            Assert.ThrowsException<DocumentException>(() => MonetaFile.RestoreProtected(old.Path, PathOf("bad"), password));
            Assert.IsFalse(File.Exists(PathOf("bad")));
        }
        NoCleartext();
    }

    [TestMethod]
    public void ProtectedRotationPreservesDamagedAndOtherFiles()
    {
        using var file = Create(PathOf("source"));
        var policy = new BackupPolicy { DirectoryPath = folder, Enabled = true, VersionsToKeep = 2 };
        var library = new BackupLibrary();
        var initial = library.RunProtected(policy, BackupKind.AfterSave, file).Published!;
        Assert.IsNull(library.RunProtected(policy, BackupKind.Daily, file).Published);
        Assert.IsNull(library.RunProtected(policy, BackupKind.AfterSave, file).Published);
        File.AppendAllText(initial.Path, "!");
        Assert.IsNotNull(library.RunProtected(policy, BackupKind.AfterSave, file).Published);
        for (int i = 0; i < 3; i++) Assert.IsFalse(library.RunProtected(policy, BackupKind.Manual, file).RotationIncomplete);
        Assert.AreEqual(2, library.ProtectedHistory(policy, file, out var bad).Count);
        Assert.AreEqual(1, bad);
        Assert.IsTrue(File.Exists(initial.Path));
        Assert.ThrowsException<OperationCanceledException>(() => library.RunProtected(policy, BackupKind.Manual, file, new(true)));
        NoCleartext();
    }

    [TestMethod]
    public void FaultsNeverPublishOrAdvanceTheLiveSnapshot()
    {
        var path = PathOf("source");
        using var file = Create(path);
        var original = Hash(path);
        foreach (var phase in new[] { "partial", "verified" })
        {
            MonetaFile.PublicationProbe.Value = point =>
            {
                if (point != phase) return;
                if (point == "partial") throw new IOException("synthetic", unchecked((int)0x80070070));
                NoCleartext();
                throw new UnauthorizedAccessException();
            };
            var error = Assert.ThrowsException<DocumentException>(() => file.Save(file.Snapshot with { Name = "changed" }));
            Assert.AreEqual(phase == "partial" ? DocumentError.WriteFailed : DocumentError.AccessDenied, error.Error);
            Assert.AreEqual(Marker, file.Snapshot.Name);
            Assert.AreEqual(original, Hash(path));
            Assert.ThrowsException<DocumentException>(() => file.BackupProtected(PathOf("aborted")));
            Assert.IsFalse(File.Exists(PathOf("aborted")));
            Assert.AreEqual(0, Directory.GetFiles(folder, "*.part").Length);
        }
        MonetaFile.PublicationProbe.Value = null;
        using (var held = File.OpenRead(path))
            Assert.ThrowsException<DocumentException>(() => file.Save(file.Snapshot));
        Assert.AreEqual(original, Hash(path));
        file.Save(file.Snapshot with { Name = "changed" });
        var changed = File.ReadAllBytes(path);
        changed[^1] ^= 1;
        File.WriteAllBytes(path, changed);
        Assert.ThrowsException<DocumentException>(() => file.Save(file.Snapshot));
        CollectionAssert.AreEqual(changed, File.ReadAllBytes(path));
    }

    private sealed class Clock : TimeProvider
    {
        internal long Time;
        public override long TimestampFrequency => 1;
        public override long GetTimestamp() => Time;
    }

    [TestMethod]
    public void InactivityAndSystemLockDestroyAccessButRetainEncryptedDraft()
    {
        var clock = new Clock();
        var path = PathOf("source");
        var opened = Create(path);
        var reader = opened.Reader;
        var id = opened.Snapshot.Id;
        int invalidations = 0;
        using var session = new ProtectedSession(opened, TimeSpan.FromMinutes(1), _ => invalidations++, clock);
        var hash = Hash(path);
        var data = Encoding.UTF8.GetBytes(Marker);
        session.StageDraft(data);
        clock.Time = 30;
        session.Activity();
        clock.Time = 70;
        session.CheckInactivity();
        Assert.IsFalse(session.Locked);
        clock.Time = 92;
        session.CheckInactivity();
        Assert.IsTrue(session.Locked);
        Assert.ThrowsException<ObjectDisposedException>(() => MonetaFile.SearchOperations(reader, id, new(), 0));
        Assert.ThrowsException<DocumentException>(() => session.Use((f, _) => f.Save(f.Snapshot)));
        Assert.ThrowsException<InvalidOperationException>(() => session.Dispose());
        Assert.ThrowsException<DocumentException>(() => session.Unlock(Password()));
        Assert.IsTrue(session.HasDraft);
        session.Unlock(password);
        session.ReadDraft((content, _) => Assert.IsTrue(content.SequenceEqual(data)));
        session.ConfirmSavedOrDiscarded();
        session.Lock(LockReason.Suspending);
        Assert.AreEqual(2, invalidations);
        Assert.AreEqual(hash, Hash(path));
        NoCleartext();
    }

    [DataTestMethod]
    [DataRow("../file.pdf")]
    [DataRow("C:\\file.pdf")]
    [DataRow("COM1.png")]
    [DataRow("evil.pdf.exe")]
    [DataRow("x.pdf:alt")]
    [DataRow("x\u202Efdp.jpg")]
    [DataRow("x.unknown")]
    public void UnsafeNames(string name) => Assert.ThrowsException<DocumentException>(() => MonetaFile.ValidateAttachmentName(name));
}
