using System.Buffers.Binary;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moneta.App;
using Moneta.Core;
using Moneta.Infrastructure.Storage;

namespace Moneta.Tests;

[TestClass]
public sealed class Mission45Tests
{
    private static readonly char[] Password1 = "Moneta-M45-Passphrase-Alpha-01!".ToCharArray();
    private static readonly char[] Password2 = "Moneta-M45-Passphrase-Beta-02!".ToCharArray();
    private static readonly Currency Eur = new CurrencyRegistry().Get("EUR");

    private string _dir = null!;

    [TestInitialize]
    public void Setup()
    {
        _dir = Path.Combine(Path.GetTempPath(), "Moneta-M45-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    [TestCleanup]
    public void Cleanup()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    // ---- 1. Deterministic Save / Lock race & variants ----

    [TestMethod]
    public void SaveThenConcurrentLockAfterDiskCommit_SucceedsAsCommittedThenLocked()
    {
        var path = Path.Combine(_dir, "save-lock.moneta");
        using var ws = new DocumentWorkspace();
        ws.NewProtected("SaveLock", path, Password1);
        ws.Model!.AddAccount("Courant", Eur, "Courant", 1000m, "");
        ws.Save();

        var added = ws.Model.AddTransaction(new TransactionDraft(
            new(2026, 6, 1), 42.50m, TransactionDirection.Debit,
            "CommittedBeforeLock", "Vendor", "Food", null, "Card", "Note"));

        // Stage a pre-save sealed draft so we also prove the committed save clears it even while locking.
        ws.StageDraft(ws.CaptureCurrentDraft(
            new QuickEntryDraftState("01/06/2026", "PRE-SAVE", "Food", null, "Card", "10", "Note", false, ws.Model.SelectedAccountId),
            added.Id, 0)!);
        Assert.IsTrue(ws.HasDraft);

        Task? lockTask = null;
        var lockStarted = new ManualResetEventSlim(false);
        var previousProbe = MonetaFile.PublicationProbe.Value;
        SaveOutcome outcome = null!;
        MonetaFile.PublicationProbe.Value = stage =>
        {
            if (stage == "verified")
            {
                lockTask = Task.Run(() =>
                {
                    lockStarted.Set();
                    ws.Lock(LockReason.Manual);
                });
                lockStarted.Wait();
                SpinWait.SpinUntil(() => ws.IsLocked, TimeSpan.FromSeconds(2));
            }
        };

        try
        {
            outcome = ws.SaveWithOutcome();
        }
        finally
        {
            MonetaFile.PublicationProbe.Value = previousProbe;
        }

        Assert.IsNotNull(lockTask);
        Assert.IsTrue(lockTask.Wait(TimeSpan.FromSeconds(5)));
        Assert.AreEqual(SaveState.CommittedThenLocked, outcome.State);
        Assert.AreEqual(SaveState.CommittedThenLocked, ws.LastSaveState);
        Assert.IsTrue(ws.IsLocked, "Session must end locked.");
        Assert.IsNull(ws.Model, "Locked workspace must not retain Model.");
        Assert.IsNull(ws.SavedSnapshot, "Locked workspace must not retain SavedSnapshot.");
        Assert.IsFalse(ws.HasDraft, "Committed save must clear obsolete pre-save draft.");

        // Unlock and verify the committed transaction is persisted on disk.
        ws.Unlock(Password1);
        var page = ws.WithFile((f, _) => f.ReadPage(ws.Model!.SelectedAccount!.Account, 0, 50, []));
        Assert.IsTrue(page.Transactions.Any(t => t.Id == added.Id && t.Label == "CommittedBeforeLock"));
    }

    [TestMethod]
    public void SaveProtectedAsThenConcurrentLock_DisposesCopyKeepsOriginalDraft()
    {
        var source = Path.Combine(_dir, "orig.moneta");
        var target = Path.Combine(_dir, "copy.moneta");
        using var ws = new DocumentWorkspace();
        ws.NewProtected("Orig", source, Password1);
        ws.Model!.AddAccount("Courant", Eur, "Courant", 500m, "");
        ws.Save();

        var tx = ws.Model.AddTransaction(new TransactionDraft(
            new(2026, 6, 2), 99m, TransactionDirection.Credit,
            "CopyOnly", "Employer", "Income", null, "Transfer", ""));
        ws.StageDraft(ws.CaptureCurrentDraft(null, tx.Id, 0)!);

        Task? lockTask = null;
        var lockStarted = new ManualResetEventSlim(false);
        var previousProbe = MonetaFile.PublicationProbe.Value;
        SaveOutcome outcome;
        MonetaFile.PublicationProbe.Value = stage =>
        {
            if (stage == "verified")
            {
                lockTask = Task.Run(() =>
                {
                    lockStarted.Set();
                    ws.Lock(LockReason.SessionLocked);
                });
                lockStarted.Wait();
                SpinWait.SpinUntil(() => ws.IsLocked, TimeSpan.FromSeconds(2));
            }
        };

        try
        {
            outcome = ws.SaveWithOutcome(target, Password2);
        }
        finally
        {
            MonetaFile.PublicationProbe.Value = previousProbe;
        }

        Assert.IsTrue(lockTask!.Wait(TimeSpan.FromSeconds(5)));
        Assert.AreEqual(SaveState.CommittedThenLocked, outcome.State);
        Assert.IsTrue(outcome.IsNewCopy);
        Assert.IsTrue(ws.IsLocked);
        Assert.IsNull(ws.Model);
        Assert.IsTrue(ws.HasDraft, "Original file was not overwritten; its draft must remain sealed.");
        Assert.IsTrue(File.Exists(target));

        // Verify the saved copy opens cleanly with Password2 and holds the committed transaction.
        using (var reopenedCopy = MonetaFile.OpenProtected(target, Password2))
        {
            var page = reopenedCopy.ReadPage(reopenedCopy.Snapshot.Accounts[0], 0, 50, []);
            Assert.IsTrue(page.Transactions.Any(t => t.Id == tx.Id && t.Label == "CopyOnly"));
        }

        ws.Unlock(Password1);
        Assert.IsTrue(ws.Model!.IsDirty, "Original draft must be restored.");
        ws.ConfirmDraftSavedOrDiscarded();
    }

    [TestMethod]
    public void FailedSavePreservesDraftAndSetsFailedState()
    {
        var path = Path.Combine(_dir, "fail-save.moneta");
        using var ws = new DocumentWorkspace();
        ws.NewProtected("FailSave", path, Password1);
        ws.Model!.AddAccount("Courant", Eur, "Courant", 200m, "");
        ws.Save();

        var tx = ws.Model.AddTransaction(new TransactionDraft(
            new(2026, 6, 3), 15m, TransactionDirection.Debit,
            "UnsavedKeep", "Shop", "Food", null, "Card", ""));
        ws.StageDraft(ws.CaptureCurrentDraft(null, tx.Id, 0)!);
        var epochBefore = ws.CommitEpoch;

        var previousProbe = MonetaFile.PublicationProbe.Value;
        MonetaFile.PublicationProbe.Value = stage =>
        {
            if (stage == "partial")
                throw new IOException("Simulated disk full");
        };

        try
        {
            Assert.ThrowsException<DocumentException>(() => ws.SaveWithOutcome());
        }
        finally
        {
            MonetaFile.PublicationProbe.Value = previousProbe;
        }

        Assert.AreEqual(SaveState.Failed, ws.LastSaveState);
        Assert.AreEqual(epochBefore, ws.CommitEpoch, "Failed save must not advance CommitEpoch.");
        Assert.IsTrue(ws.HasDraft, "Failed save must preserve the sealed draft.");
        ws.ConfirmDraftSavedOrDiscarded();
    }

    [TestMethod]
    public void StaleDraftCannotOverwriteCommittedSaveViaCommitEpoch()
    {
        var path = Path.Combine(_dir, "epoch.moneta");
        using var ws = new DocumentWorkspace();
        ws.NewProtected("Epoch", path, Password1);
        ws.Model!.AddAccount("Courant", Eur, "Courant", 300m, "");
        ws.Save();

        var tx = ws.Model.AddTransaction(new TransactionDraft(
            new(2026, 6, 4), 25m, TransactionDirection.Debit,
            "AfterEdit", "Shop", "Food", null, "Card", ""));
        var (payload, capturedEpoch) = ws.CaptureSerializedDraftWithEpoch(null, tx.Id, 0);
        Assert.IsNotNull(payload);

        // Save commits BEFORE the captured draft is staged (simulates LockNowAsync racing with Save).
        var outcome = ws.SaveWithOutcome();
        Assert.AreEqual(SaveState.Committed, outcome.State);
        Assert.AreNotEqual(capturedEpoch, ws.CommitEpoch);

        try
        {
            var accepted = ws.StageDraftBytesIfCurrent(payload!, capturedEpoch);
            Assert.IsFalse(accepted, "Stale pre-save draft must be rejected.");
            Assert.IsFalse(ws.HasDraft, "No stale draft should be stored after save.");
        }
        finally
        {
            CryptographicOperations.ZeroMemory(payload!);
        }
    }

    [TestMethod]
    public void SaveWhenAlreadyLockedThrowsLockedAndReportsNotStarted()
    {
        var path = Path.Combine(_dir, "already-locked.moneta");
        using var ws = new DocumentWorkspace();
        ws.NewProtected("Locked", path, Password1);
        ws.Model!.AddAccount("Courant", Eur, "Courant", 100m, "");
        ws.Save();
        ws.Lock(LockReason.Manual);

        var ex = Assert.ThrowsException<DocumentException>(() => ws.SaveWithOutcome());
        Assert.AreEqual(DocumentError.Locked, ex.Error);
        Assert.AreEqual(SaveState.NotStarted, ws.LastSaveState);
    }

    // ---- 2. Binary draft v2 format (no Base64 inflation) & strict validation ----

    [TestMethod]
    public void DraftV2AcceptsOver55MiBRawAttachmentsWithoutBase64Inflation()
    {
        var path = Path.Combine(_dir, "v2-capacity.moneta");
        using var ws = new DocumentWorkspace();
        ws.NewProtected("Cap", path, Password1);
        ws.Model!.AddAccount("Courant", Eur, "Courant", 1000m, "");
        var tx = ws.Model.AddTransaction(new TransactionDraft(
            new(2026, 6, 5), 10m, TransactionDirection.Debit,
            "BigAtt", "V", "Food", null, "Card", ""));
        ws.Save();

        // 4 x 14 MiB = 56 MiB raw -> previously REJECTED in v1 JSON/Base64 (~74.7 MiB), MUST SUCCEED in v2!
        var addedIds = new List<Guid>();
        for (int i = 0; i < 4; i++)
        {
            var buf = new byte[14 * 1024 * 1024];
            buf[0] = (byte)'%'; buf[1] = (byte)'P'; buf[2] = (byte)'D'; buf[3] = (byte)'F';
            buf[4] = (byte)('0' + i);
            var item = ws.StageAttachmentAdd(tx.Id, $"doc-{i}.pdf", buf);
            addedIds.Add(item.Id);
        }

        // Adding another 10 MiB (total 66 MiB > 64 MiB) MUST be refused BEFORE integrating into _pendingAttachments!
        var overflow = new byte[10 * 1024 * 1024];
        overflow[0] = (byte)'%'; overflow[1] = (byte)'P'; overflow[2] = (byte)'D'; overflow[3] = (byte)'F';
        var ex = Assert.ThrowsException<DocumentException>(() => ws.StageAttachmentAdd(tx.Id, "overflow.pdf", overflow));
        Assert.AreEqual(DocumentError.SizeLimit, ex.Error);
        Assert.AreEqual(4, ws.PendingAttachments.Count, "Rejected attachment must never enter pending draft.");

        // Seal 56 MiB draft, lock, unlock, and verify exact binary round-trip!
        var (payload, epoch) = ws.CaptureSerializedDraftWithEpoch(null, tx.Id, 0);
        Assert.IsNotNull(payload);
        Assert.IsTrue(payload!.Length < DraftSnapshot.MaxDraftBytes);
        Assert.IsTrue(payload.Length > 56 * 1024 * 1024);
        Assert.IsTrue(ws.StageDraftBytesIfCurrent(payload, epoch));
        CryptographicOperations.ZeroMemory(payload);

        ws.Lock(LockReason.Manual);
        Assert.IsNull(ws.Model);
        Assert.IsTrue(ws.HasDraft);

        ws.Unlock(Password1);
        Assert.AreEqual(4, ws.PendingAttachments.Count);
        for (int i = 0; i < 4; i++)
        {
            Assert.AreEqual(addedIds[i], ws.PendingAttachments[i].Id);
            Assert.AreEqual(14 * 1024 * 1024, ws.PendingAttachments[i].Content!.Length);
            Assert.AreEqual((byte)('0' + i), ws.PendingAttachments[i].Content![4]);
        }

        ws.Save();
        Assert.AreEqual(0, ws.PendingAttachments.Count);
        Assert.AreEqual(4, ws.GetAttachmentCount(tx.Id));
    }

    [TestMethod]
    public void DraftV2RejectsTruncationTrailingBytesAndMaliciousLengths()
    {
        var path = Path.Combine(_dir, "v2-fuzz.moneta");
        using var ws = new DocumentWorkspace();
        ws.NewProtected("Fuzz", path, Password1);
        ws.Model!.AddAccount("Courant", Eur, "Courant", 500m, "");
        var tx = ws.Model.AddTransaction(new TransactionDraft(
            new(2026, 6, 6), 5m, TransactionDirection.Debit,
            "Fuzz", "V", "Food", null, "Card", ""));
        ws.Save();

        var att = Encoding.ASCII.GetBytes("%PDF-1.4 payload-check");
        ws.StageAttachmentAdd(tx.Id, "check.pdf", att);
        var (valid, _) = ws.CaptureSerializedDraftWithEpoch(null, tx.Id, 0);
        Assert.IsNotNull(valid);

        // 1. Truncated payload
        Assert.ThrowsException<DocumentException>(() => DraftSnapshot.Deserialize(valid!.AsSpan(0, valid.Length - 1)));
        Assert.ThrowsException<DocumentException>(() => DraftSnapshot.Deserialize(valid!.AsSpan(0, 10)));

        // 2. Trailing byte
        var trailing = new byte[valid!.Length + 1];
        valid.CopyTo(trailing, 0);
        Assert.ThrowsException<DocumentException>(() => DraftSnapshot.Deserialize(trailing));

        // 3. Unknown version
        var badVer = valid.ToArray();
        BinaryPrimitives.WriteInt32LittleEndian(badVer.AsSpan(8, 4), 99);
        Assert.ThrowsException<DocumentException>(() => DraftSnapshot.Deserialize(badVer));

        // 4. Malicious metadata length
        var badMetaLen = valid.ToArray();
        BinaryPrimitives.WriteInt32LittleEndian(badMetaLen.AsSpan(12, 4), int.MaxValue);
        Assert.ThrowsException<DocumentException>(() => DraftSnapshot.Deserialize(badMetaLen));

        // 5. Negative metadata length
        var negMetaLen = valid.ToArray();
        BinaryPrimitives.WriteInt32LittleEndian(negMetaLen.AsSpan(12, 4), -1);
        Assert.ThrowsException<DocumentException>(() => DraftSnapshot.Deserialize(negMetaLen));

        // 6. Legacy v1 JSON compatibility still works
        var legacy = new DraftSnapshot(
            DraftSnapshot.LegacyJsonVersion,
            ws.SavedSnapshot!.Id,
            ws.Model.CaptureDocument(),
            ws.Model.PendingChanges.ToArray(),
            ws.Model.PendingReconciliations,
            ws.Model.PendingTransfers.ToArray(),
            [SerializedAttachmentEdit.FromLegacyV1(ws.PendingAttachments[0])],
            null,
            new DraftSelectionState(ws.Model.SelectedAccountId, tx.Id, 0));
        var legacyJson = Encoding.UTF8.GetBytes(System.Text.Json.JsonSerializer.Serialize(legacy));
        var parsedLegacy = DraftSnapshot.Deserialize(legacyJson);
        Assert.AreEqual(DraftSnapshot.LegacyJsonVersion, parsedLegacy.Version);
        Assert.AreEqual(1, parsedLegacy.PendingAttachments.Length);
        CollectionAssert.AreEqual(att, parsedLegacy.MaterializeAttachmentEdit(parsedLegacy.PendingAttachments[0]).Content);

        ws.ClearPendingAttachments();
    }

    // ---- 3. Complex draft + modal state preservation & no cleartext leaks ----

    [TestMethod]
    public void ComplexDraftWithModalStatesRoundTripsAcrossMultipleLocksWithoutLeaks()
    {
        var secretMarker = "M45-SECRET-MODAL-MARKER-948271";
        var path = Path.Combine(_dir, "complex-modal.moneta");
        using var ws = new DocumentWorkspace();
        ws.NewProtected("Complex", path, Password1);
        var acc = ws.Model!.AddAccount("Courant", Eur, "Courant", 2000m, "");
        ws.Save();

        var tx = ws.Model.AddTransaction(new TransactionDraft(
            new(2026, 6, 7), 80m, TransactionDirection.Debit,
            "AcceptedEdit", "Vendor", "Food", null, "Card", secretMarker));
        var modals = new[]
        {
            new ModalDraftState(ModalDraftState.TransactionKind, null, new Dictionary<string, string?>
            {
                ["accountId"] = acc.Account.Id.ToString("D"),
                ["date"] = "07/06/2026",
                ["direction"] = "0",
                ["amount"] = "123,45",
                ["label"] = secretMarker,
                ["notes"] = "Unvalidated modal note"
            }),
            new ModalDraftState(ModalDraftState.TransferKind, null, new Dictionary<string, string?>
            {
                ["sourceAccountId"] = acc.Account.Id.ToString("D"),
                ["debit"] = "50,00",
                ["reference"] = "DraftTransfer"
            })
        };
        var quick = new QuickEntryDraftState("07/06/2026", "QuickPayee", "Food", null, "Card", "12,50", secretMarker, false, acc.Account.Id);

        for (int cycle = 0; cycle < 2; cycle++)
        {
            var (payload, epoch) = ws.CaptureSerializedDraftWithEpoch(quick, tx.Id, 0, modals);
            Assert.IsNotNull(payload);
            Assert.IsTrue(ws.StageDraftBytesIfCurrent(payload!, epoch));
            CryptographicOperations.ZeroMemory(payload!);

            ws.Lock(LockReason.SessionLocked);
            Assert.IsTrue(ws.IsLocked);
            Assert.IsNull(ws.Model);

            // Check no cleartext marker leaked to disk
            foreach (var f in Directory.EnumerateFiles(_dir, "*", SearchOption.AllDirectories))
            {
                var bytes = File.ReadAllBytes(f).AsSpan();
                Assert.AreEqual(-1, bytes.IndexOf(Encoding.UTF8.GetBytes(secretMarker)), $"UTF-8 leak in {f}");
                Assert.AreEqual(-1, bytes.IndexOf(Encoding.Unicode.GetBytes(secretMarker)), $"UTF-16 leak in {f}");
            }

            // Wrong password must fail without losing the draft
            Assert.ThrowsException<DocumentException>(() => ws.Unlock(Password2));
            Assert.IsTrue(ws.IsLocked);
            Assert.IsTrue(ws.HasDraft);

            DraftSnapshot? restored = null;
            ws.Unlock(Password1, d => restored = d);
            Assert.IsNotNull(restored);
            Assert.AreEqual("QuickPayee", restored!.QuickEntry?.Payee);
            Assert.IsNotNull(restored.Modals);
            Assert.AreEqual(2, restored.Modals!.Length);
            Assert.AreEqual(ModalDraftState.TransactionKind, restored.Modals[0].Kind);
            Assert.AreEqual("123,45", restored.Modals[0].Fields["amount"]);
            Assert.AreEqual(ModalDraftState.TransferKind, restored.Modals[1].Kind);
            Assert.AreEqual("DraftTransfer", restored.Modals[1].Fields["reference"]);

            // Verify unvalidated modal was NOT auto-committed to the ledger.
            Assert.AreEqual(1, ws.Model!.PendingChanges.Count);
        }

        ws.Save();
        Assert.IsFalse(ws.HasDraft);
    }

    // ---- 4. Real 15-language parity check for new M45 keys ----

    [TestMethod]
    public void LocalizationAll15LanguagesHaveNewM45SecurityKeysInNfc()
    {
        var keys = new[]
        {
            "Security.DraftSealFailedTitle",
            "Security.DraftSealFailedDetail",
            "Security.DraftCapacityRefused",
            "Security.SavedBeforeLockNotice",
            "Security.SavedCopyBeforeLockNotice",
            "Security.BackupSkippedLocked",
            "Security.ModalRestoredNotice"
        };
        var locales = new[] { "fr-FR", "en-US", "de", "es", "it", "pt", "nl", "pl", "cs", "ru", "uk", "be", "tr", "zh-Hans", "ja" };
        var previous = L.Current.CultureName;
        try
        {
            foreach (var loc in locales)
            {
                L.SetLocale(loc, L.AutoRegionalFormat);
                foreach (var k in keys)
                {
                    var val = L.Get(k);
                    Assert.IsFalse(string.IsNullOrWhiteSpace(val), $"Missing {k} in {loc}");
                    Assert.AreNotEqual(k, val, $"Raw key {k} in {loc}");
                    Assert.AreEqual(val.Normalize(NormalizationForm.FormC), val, $"Non-NFC {k} in {loc}");
                }
                Assert.IsTrue(L.Format("Security.SavedCopyBeforeLockNotice", "test.moneta").Contains("test.moneta"),
                    $"Missing placeholder in {loc}");
            }
        }
        finally
        {
            L.SetLocale(previous, L.AutoRegionalFormat);
        }
    }
}
