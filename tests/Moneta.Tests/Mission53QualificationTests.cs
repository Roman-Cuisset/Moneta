using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moneta.App;
using Moneta.Core;
using Moneta.Core.Presentation;
using Moneta.Infrastructure.Storage;

namespace Moneta.Tests;

[TestClass]
public sealed class Mission53QualificationTests
{
    private static readonly Currency Eur = new CurrencyRegistry().Get("EUR");
    private const string TestPassword = "M53!Synth-Qual-Password#2026";

    private static string TempDir(string prefix = "MonetaM53-")
    {
        var dir = Path.Combine(Path.GetTempPath(), prefix + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void InjectLegacyFormula(string path, Guid fieldId, string formula)
    {
        using var conn = new SqliteConnection($"Data Source={path};Pooling=False");
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE ExtraFieldDefinitions SET formula = $f WHERE field_id = $id;";
        cmd.Parameters.AddWithValue("$f", formula);
        cmd.Parameters.AddWithValue("$id", fieldId.ToString("D"));
        Assert.AreEqual(1, cmd.ExecuteNonQuery());
    }

    [TestMethod]
    public void Aud042_Legacy081DocumentWithDivThreeOrDivZero_OpensAndSavesWithoutDataLoss()
    {
        var dir = TempDir("MonetaM53Aud042-");
        try
        {
            var plainPath = Path.Combine(dir, "legacy-081-extra.moneta");
            var fDivThree = new ExtraFieldDefinition(Guid.NewGuid(), "Tiers", ExtraFieldKind.Number, "{amount} / 2");
            var fDivZero = new ExtraFieldDefinition(Guid.NewGuid(), "ZeroLegacy", ExtraFieldKind.Number, "{amount} / 4");
            var fOther = new ExtraFieldDefinition(Guid.NewGuid(), "Note", ExtraFieldKind.Text);

            using (var ws = new DocumentWorkspace())
            {
                ws.New("Legacy081");
                var model = ws.Model!;
                model.AddAccount("Courant", Eur, null, 1000m, null);
                model.SelectedAccount = model.Accounts[0];
                model.SetExtraFieldDefinitions([fDivThree, fDivZero, fOther]);
                // Amount 30 is exactly divisible by 3, so a 0.8.1 file could have both definition and historical value
                model.AddTransaction(new TransactionDraft(new(2026, 4, 1), 30m, TransactionDirection.Debit, "Test historique"));
                ws.Save(plainPath);
            }

            // Simulate what Moneta 0.8.1 allowed on disk before AUD-042 tightened validateOnly
            InjectLegacyFormula(plainPath, fDivThree.Id, "{amount} / 3");
            InjectLegacyFormula(plainPath, fDivZero.Id, "{amount} / 0");

            // 1. Opening must succeed without deleting, modifying, or recalculating legacy definitions
            using (var ws = new DocumentWorkspace())
            {
                ws.Open(plainPath);
                var model = ws.Model!;
                var defs = model.ExtraFieldDefinitions.ToDictionary(d => d.Id);
                Assert.AreEqual("{amount} / 3", defs[fDivThree.Id].Formula);
                Assert.AreEqual("{amount} / 0", defs[fDivZero.Id].Formula);

                // 2. Creating a NEW /3 or /0 formula must still be strictly rejected with localized error
                var exThree = Assert.ThrowsException<ArgumentException>(() =>
                    model.SetExtraFieldDefinitions([.. model.ExtraFieldDefinitions,
                        new ExtraFieldDefinition(Guid.NewGuid(), "NewDiv3", ExtraFieldKind.Number, "{amount} / 3")]));
                Assert.AreEqual(L.Get("ExtraFields.Inexact"), exThree.Message);

                var exZero = Assert.ThrowsException<ArgumentException>(() =>
                    model.SetExtraFieldDefinitions([.. model.ExtraFieldDefinitions,
                        new ExtraFieldDefinition(Guid.NewGuid(), "NewDiv0", ExtraFieldKind.Number, "{amount} / 0")]));
                Assert.AreEqual(L.Get("Calculator.DivisionByZero"), exZero.Message);

                // 3. Changing an existing legacy formula to another invalid formula must be rejected
                Assert.ThrowsException<ArgumentException>(() =>
                    model.SetExtraFieldDefinitions(model.ExtraFieldDefinitions
                        .Select(d => d.Id == fDivThree.Id ? d with { Formula = "{amount} / 7" } : d).ToArray()));

                // 4. Renaming an unrelated field while keeping legacy formulas intact must succeed and save cleanly
                model.SetExtraFieldDefinitions(model.ExtraFieldDefinitions
                    .Select(d => d.Id == fOther.Id ? d with { Name = "Note modifiée" } : d).ToArray());
                ws.Save();
            }

            // 5. Reopen to verify legacy definitions stayed completely untouched on disk
            using (var ws = new DocumentWorkspace())
            {
                ws.Open(plainPath);
                var defs = ws.Model!.ExtraFieldDefinitions.ToDictionary(d => d.Id);
                Assert.AreEqual("{amount} / 3", defs[fDivThree.Id].Formula);
                Assert.AreEqual("{amount} / 0", defs[fDivZero.Id].Formula);
                Assert.AreEqual("Note modifiée", defs[fOther.Id].Name);
            }

            // 6. Protecting a copy of that legacy 0.8.1 file and reopening it must also work cleanly
            var protectedPath = Path.Combine(dir, "legacy-081-extra-protected.moneta");
            using (var prot = MonetaFile.ProtectCopy(plainPath, protectedPath, TestPassword))
            {
                var defs = prot.Snapshot.ExtraFieldDefinitions.ToDictionary(d => d.Id);
                Assert.AreEqual("{amount} / 3", defs[fDivThree.Id].Formula);
                Assert.AreEqual("{amount} / 0", defs[fDivZero.Id].Formula);
            }

            using (var reopened = MonetaFile.OpenProtected(protectedPath, TestPassword))
            {
                var defs = reopened.Snapshot.ExtraFieldDefinitions.ToDictionary(d => d.Id);
                Assert.AreEqual("{amount} / 3", defs[fDivThree.Id].Formula);
                Assert.AreEqual("{amount} / 0", defs[fDivZero.Id].Formula);
            }
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [TestMethod]
    public void Aud042_ErrorMessages_AreClearAndLocalizedInFrenchAndEnglish()
    {
        var previous = L.Culture.Name;
        try
        {
            L.SetLanguage("fr-FR");
            Assert.IsTrue(L.Get("ExtraFields.Inexact").Contains("exact", StringComparison.OrdinalIgnoreCase));
            Assert.IsFalse(string.IsNullOrWhiteSpace(L.Get("Calculator.DivisionByZero")));

            L.SetLanguage("en-US");
            Assert.IsTrue(L.Get("ExtraFields.Inexact").Contains("exact", StringComparison.OrdinalIgnoreCase));
            Assert.IsFalse(string.IsNullOrWhiteSpace(L.Get("Calculator.DivisionByZero")));
        }
        finally { L.SetLanguage(previous); }
    }

    [TestMethod]
    public void Aud011_DeleteBlockedMessageAndUndoRedo_StayConsistentWithoutPartialMutation()
    {
        var previous = L.Culture.Name;
        var dir = TempDir("MonetaM53Aud011-");
        try
        {
            L.SetLanguage("fr-FR");
            var fr = L.Get("Attachments.DeleteBlockedMessage");
            Assert.IsTrue(fr.Contains("pièces jointes", StringComparison.OrdinalIgnoreCase));
            Assert.IsTrue(fr.Contains("Retirez", StringComparison.OrdinalIgnoreCase));

            L.SetLanguage("en-US");
            var en = L.Get("Attachments.DeleteBlockedMessage");
            Assert.IsTrue(en.Contains("attachments", StringComparison.OrdinalIgnoreCase));
            Assert.IsTrue(en.Contains("Remove", StringComparison.OrdinalIgnoreCase));

            var docPath = Path.Combine(dir, "transfer-att.moneta");
            var attBytes = "%PDF-1.4 M53 synthetic receipt"u8.ToArray();

            Guid creditId, transferId;
            long transferRev;
            using (var ws = new DocumentWorkspace())
            {
                ws.New("Aud011M53");
                var model = ws.Model!;
                model.AddAccount("A", Eur, null, 500m, null);
                model.AddAccount("B", Eur, null, 100m, null);
                var a = model.Accounts[0].Account.Id;
                var b = model.Accounts[1].Account.Id;
                var tr = model.CreateTransfer(new TransferDraft(a, b, new(2026, 5, 1), 100m, 100m, "Virement test", ""));
                transferId = tr.Value.Id;
                creditId = tr.Credit.Id;
                transferRev = tr.Value.Revision;
                ws.StageAttachmentAdd(creditId, "receipt.pdf", attBytes);
                ws.Save(docPath);

                // Blocked transfer deletion must not mutate transfer or attachment count or undo stack
                var undoBefore = model.CanUndoDraft;
                Assert.ThrowsException<InvalidOperationException>(() => model.DeleteTransfer(transferId, transferRev));
                Assert.AreEqual(1, ws.GetAttachmentCount(creditId));
                Assert.IsNotNull(model.GetTransfer(transferId));
                Assert.AreEqual(undoBefore, model.CanUndoDraft);
                Assert.IsFalse(ws.HasUnsavedChanges);

                // Remove attachment, delete transfer, verify undo/redo restores coherently
                var item = ws.GetAttachmentsForTransaction(creditId).Single();
                ws.StageAttachmentRemove(item.Id, creditId);
                model.DeleteTransfer(transferId, transferRev);
                Assert.IsTrue(model.GetTransfer(transferId).Value.IsDeleted);

                Assert.IsTrue(model.UndoDraft());
                Assert.IsFalse(model.GetTransfer(transferId).Value.IsDeleted);
                Assert.IsTrue(model.RedoDraft());
                Assert.IsTrue(model.GetTransfer(transferId).Value.IsDeleted);
                ws.Save();
            }

            using (var ws = new DocumentWorkspace())
            {
                ws.Open(docPath);
                Assert.IsTrue(ws.Model!.GetTransfer(transferId).Value.IsDeleted);
            }
        }
        finally
        {
            L.SetLanguage(previous);
            Directory.Delete(dir, recursive: true);
        }
    }

    [TestMethod]
    public void M51Stress_ConcurrentBackupsLockUnlockAttachmentsAndReads_StayDeadlockFree()
    {
        var dir = TempDir("MonetaM53Stress-");
        try
        {
            var docPath = Path.Combine(dir, "stress-protected.moneta");
            var backupDir = Path.Combine(dir, "backups");
            Directory.CreateDirectory(backupDir);
            var attBytes = "%PDF-1.4 M53 stress proof"u8.ToArray();
            Guid txId;

            using var ws = new DocumentWorkspace();
            ws.NewProtected("StressM53", docPath, TestPassword);
            var model = ws.Model!;
            model.AddAccount("Courant", Eur, null, 2000m, null);
            model.SelectedAccount = model.Accounts[0];
            txId = model.AddTransaction(new TransactionDraft(new(2026, 5, 2), 50m, TransactionDirection.Debit, "Op")).Id;
            ws.StageAttachmentAdd(txId, "proof.pdf", attBytes);
            ws.Save();

            var library = new BackupLibrary();
            var policy = new BackupPolicy { Enabled = true, DirectoryPath = backupDir, VersionsToKeep = 5 };
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(25));
            var errors = new ConcurrentBag<Exception>();

            var reader = Task.Run(() =>
            {
                try
                {
                    for (var i = 0; i < 300 && !cts.IsCancellationRequested; i++)
                    {
                        _ = ws.IsLocked;
                        _ = ws.HasDraft;
                        _ = ws.HasUnsavedChanges;
                        _ = ws.SavedSnapshot;
                        _ = ws.GetAttachmentCount(txId);
                        _ = ws.GetAttachmentCapacity();
                    }
                }
                catch (Exception ex) when (ex is DocumentException or ObjectDisposedException or InvalidOperationException)
                {
                    // Expected when reading protected attachment metadata concurrently with Lock().
                }
                catch (Exception ex)
                {
                    errors.Add(ex);
                }
            }, cts.Token);

            var worker = Task.Run(() =>
            {
                try
                {
                    for (var i = 0; i < 4 && !cts.IsCancellationRequested; i++)
                    {
                        ws.Model!.AddTransaction(new TransactionDraft(new(2026, 5, 3 + i), 10m + i, TransactionDirection.Debit, $"Stress {i}"));
                        var outcome = ws.SaveWithOutcome();
                        Assert.AreEqual(SaveState.Committed, outcome.State);
                        var backupResult = ws.RunProtectedBackup(library, policy, BackupKind.Manual, cts.Token);
                        Assert.IsNotNull(backupResult.Published);
                        ws.Lock(LockReason.Manual);
                        Assert.IsTrue(ws.IsLocked);
                        ws.Unlock(TestPassword);
                        Assert.IsFalse(ws.IsLocked);
                    }
                }
                catch (Exception ex) { errors.Add(ex); }
            }, cts.Token);

            Assert.IsTrue(Task.WaitAll(new[] { reader, worker }, TimeSpan.FromSeconds(25)), "Bounded stress test timed out.");
            Assert.AreEqual(0, errors.Count, string.Join(Environment.NewLine, errors));
            Assert.AreEqual(1, ws.GetAttachmentCount(txId));
            Assert.AreEqual(5, ws.Model!.Rows.Count);
        }
        finally { Directory.Delete(dir, recursive: true); }
    }
}
