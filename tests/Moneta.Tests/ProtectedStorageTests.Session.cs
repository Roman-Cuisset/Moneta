using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moneta.Core;
using Moneta.Infrastructure.Storage;

namespace Moneta.Tests;

public sealed partial class ProtectedStorageTests
{
    [TestMethod]
    public async Task LockCancelsAndDrainsWorkBeforeReleasingTheKey()
    {
        using var started = new ManualResetEventSlim();
        bool finished = false;
        bool cleared = false;
        var opened = Create(PathOf("ledger"));
        using var session = new ProtectedSession(opened, TimeSpan.FromMinutes(1), _ => cleared = finished);
        var worker = Task.Run(() => session.Use((_, token) =>
        {
            started.Set();
            Assert.IsTrue(token.WaitHandle.WaitOne(TimeSpan.FromSeconds(10)));
            finished = true;
        }));
        Assert.IsTrue(started.Wait(TimeSpan.FromSeconds(10)));
        session.Lock(LockReason.SessionLocked);
        await worker;
        Assert.IsTrue(cleared);
        Assert.ThrowsException<ObjectDisposedException>(() => opened.ValidateDraftHistoryReference());
        session.Lock(LockReason.Resuming);
        Assert.IsTrue(session.Locked);
    }

    [TestMethod]
    public void RejectSubstitutionOnResumeAndNoImplicitRecreation()
    {
        var path = PathOf("source");
        var other = PathOf("other");
        using var session = new ProtectedSession(Create(path), TimeSpan.FromMinutes(1), _ => { });
        session.Lock();
        using (Create(other)) { }
        File.Copy(other, path, true);
        Assert.ThrowsException<DocumentException>(() => session.Unlock(password));
        Assert.IsTrue(session.Locked);
        File.Delete(path);
        Assert.ThrowsException<DocumentException>(() => session.Unlock(password));
        Assert.IsFalse(File.Exists(path));
    }

    [TestMethod]
    public void PrivateImagesAreRandomizedAndProtectedFromLegacyBackupPaths()
    {
        var path = PathOf("source");
        using var file = Create(path);
        var first = File.ReadAllBytes(path);
        file.Save(file.Snapshot);
        var second = File.ReadAllBytes(path);
        Assert.IsFalse(first.AsSpan(48, 32).SequenceEqual(second.AsSpan(48, 32)));
        Assert.IsFalse(first.AsSpan(80, 12).SequenceEqual(second.AsSpan(80, 12)));
        Assert.ThrowsException<DocumentException>(() => MonetaFile.Inspect(path));
        Assert.ThrowsException<DocumentException>(() => MonetaBackup.CreateFromCommitted(path, file.Snapshot, PathOf("plain"), default, null));
        Assert.IsFalse(File.Exists(PathOf("plain")));
        Assert.ThrowsException<DocumentException>(() => MonetaFile.CreateProtected(PathOf("bad"), file.Snapshot, Array.Empty<char>()));
        Assert.ThrowsException<DocumentException>(() => MonetaFile.CreateProtected(PathOf("bad"), file.Snapshot, new char[513]));
        NoCleartext();
    }
}
