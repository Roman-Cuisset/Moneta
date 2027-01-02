using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moneta.App;
using Moneta.Core;
using Moneta.Infrastructure.Storage;
using Moneta.Updates;

namespace Moneta.Tests;

/// <summary>
/// Mission 54 non-regression, security and bounded concurrency test suite covering:
/// AUD-009 (no-op saves & protected backup verification cache),
/// AUD-021 (in-place streaming AES-GCM & zero-copy protected DocumentReader),
/// AUD-032 (SQLite validation, buffered hashing, fast culture-safe search & UTF-8 ExtraFields),
/// and 0.9.0+ bilingual release notes resolution across all 15 supported languages.
/// Strictly synthetic isolated data; never accesses real user files or %LOCALAPPDATA%\Moneta.
/// </summary>
[TestClass]
public sealed class Mission54PerformanceAndReliabilityTests
{
    private const string SyntheticPass = "Synthetic M54 Passphrase 2026!#";
    private const string SyntheticPass2 = "Rotated M54 Passphrase 2026!#";
    private const string SensitiveMarker = "M54-CONFIDENTIAL-MARKER-94102";
    private static readonly Currency Eur = new CurrencyRegistry().Get("EUR");

    private string _root = null!;

    [TestInitialize]
    public void Init()
    {
        L.SetLocale(L.French, L.French);
        _root = Path.Combine(Path.GetTempPath(), "MonetaM54Tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    [TestCleanup]
    public void Cleanup()
    {
        MonetaFile.PublicationProbe.Value = null;
        try
        {
            if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private string FileIn(string name) => Path.Combine(_root, name);

    private static string Sha256Of(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private static void AssertNoCleartextOnDisk(string folder, string marker)
    {
        var utf8 = Encoding.UTF8.GetBytes(marker);
        var utf16 = Encoding.Unicode.GetBytes(marker);
        foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
        {
            if (file.EndsWith(".lock", StringComparison.OrdinalIgnoreCase)) continue;
            var bytes = File.ReadAllBytes(file);
            Assert.IsFalse(bytes.AsSpan().IndexOf(utf8) >= 0, $"UTF-8 cleartext leaked in {Path.GetFileName(file)}");
            Assert.IsFalse(bytes.AsSpan().IndexOf(utf16) >= 0, $"UTF-16 cleartext leaked in {Path.GetFileName(file)}");
        }
    }

    // =========================================================================
    // Schema 14 invariance
    // =========================================================================

    [TestMethod]
    public void SchemaVersionRemains14()
    {
        // M58 consolidated Schema 15 (BackupFamilyId, Transfers.declared_rate, Attachments_Transaction index).
        Assert.AreEqual(15, MonetaFile.CurrentSchemaVersion);
    }

    // =========================================================================
    // AUD-009: No-op saves (plain & protected) & tampering detection
    // =========================================================================

    [TestMethod]
    public void PlainNoOpSaveSkipsRewritePreservesCommitEpochAndStillDetectsExternalCorruption()
    {
        var path = FileIn("noop-plain.moneta");
        var acc1 = new Account(Guid.NewGuid(), "Courant", Eur, 1000m);
        var acc2 = new Account(Guid.NewGuid(), "Epargne", Eur, 2500m);
        var payee = new LedgerPayee(Guid.NewGuid(), "Employeur");
        var cat = new LedgerCategory(Guid.NewGuid(), "Revenus");
        var doc = FinancialDocument.New("M54 Plain NoOp") with
        {
            Accounts = [acc1, acc2],
            SelectedAccountId = acc1.Id,
            Payees = [payee],
            Categories = [cat]
        };
        var tx = new Transaction(Guid.NewGuid(), acc1.Id, new(2026, 4, 1), "Salaire", new Payee(payee.Name), new Category(cat.Name),
            1500m, Eur, TransactionDirection.Credit, ReconciliationStatus.Unmarked, "Mensuel")
        {
            PayeeId = payee.Id,
            CategoryId = cat.Id
        };
        MonetaFile.Create(path, doc, [new TransactionChange(tx, 0)]).Dispose();

        using var ws = new DocumentWorkspace();
        ws.Open(path);
        var epochBefore = ws.CommitEpoch;
        var hashBefore = Sha256Of(path);

        var outcome = ws.SaveWithOutcome();
        Assert.AreEqual(SaveState.Committed, outcome.State);
        Assert.IsFalse(outcome.HadChanges, "Unmodified plain SaveWithOutcome must report HadChanges=false.");
        Assert.IsFalse(outcome.IsNewCopy);
        Assert.AreEqual(epochBefore, ws.CommitEpoch, "No-op save must not advance CommitEpoch.");
        Assert.AreEqual(hashBefore, Sha256Of(path), "No-op save must not rewrite the SQLite file.");

        // Changing SelectedAccountId IS a persisted change and must commit with HadChanges=true.
        ws.Model!.SelectedAccount = ws.Model.Accounts.Single(a => a.Account.Id == acc2.Id);
        var selectedOutcome = ws.SaveWithOutcome();
        Assert.AreEqual(SaveState.Committed, selectedOutcome.State);
        Assert.IsTrue(selectedOutcome.HadChanges, "SelectedAccountId change must report HadChanges=true.");
        Assert.AreEqual(epochBefore + 1, ws.CommitEpoch);

        // External tampering on disk must still be caught even on a subsequent no-op save.
        using (var external = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadWrite }.ToString()))
        {
            external.Open();
            using var cmd = external.CreateCommand();
            cmd.CommandText = "CREATE TRIGGER evil_trigger AFTER INSERT ON Accounts BEGIN SELECT 1; END;";
            cmd.ExecuteNonQuery();
        }
        var failed = Assert.ThrowsException<DocumentException>(() => ws.SaveWithOutcome());
        Assert.AreEqual(DocumentError.InvalidFormat, failed.Error);
    }

    [TestMethod]
    public void ProtectedNoOpSaveSkipsReencryptionPreservesFingerprintAndDetectsTampering()
    {
        var path = FileIn("noop-protected.moneta");
        var acc1 = new Account(Guid.NewGuid(), "Courant", Eur, 1000m);
        var acc2 = new Account(Guid.NewGuid(), "Livret", Eur, 500m);
        var payee = new LedgerPayee(Guid.NewGuid(), "Bailleur");
        var cat = new LedgerCategory(Guid.NewGuid(), "Logement");
        var doc = FinancialDocument.New(SensitiveMarker) with
        {
            Accounts = [acc1, acc2],
            SelectedAccountId = acc1.Id,
            Payees = [payee],
            Categories = [cat]
        };
        var tx = new Transaction(Guid.NewGuid(), acc1.Id, new(2026, 4, 2), "Loyer", new Payee(payee.Name), new Category(cat.Name),
            750m, Eur, TransactionDirection.Debit, ReconciliationStatus.Unmarked, "")
        {
            PayeeId = payee.Id,
            CategoryId = cat.Id
        };
        MonetaFile.CreateProtected(path, doc, SyntheticPass, [new TransactionChange(tx, 0)]).Dispose();

        using var ws = new DocumentWorkspace();
        ws.OpenProtected(path, SyntheticPass);
        var epochBefore = ws.CommitEpoch;
        var hashBefore = Sha256Of(path);

        var outcome = ws.SaveWithOutcome();
        Assert.AreEqual(SaveState.Committed, outcome.State);
        Assert.IsFalse(outcome.HadChanges, "Unmodified protected SaveWithOutcome must report HadChanges=false.");
        Assert.AreEqual(epochBefore, ws.CommitEpoch);
        Assert.AreEqual(hashBefore, Sha256Of(path), "Unmodified protected save must not re-encrypt or rewrite the file.");

        // Mutating an operation must commit and re-encrypt with HadChanges=true.
        ws.Model!.AddTransaction(new TransactionDraft(new(2026, 4, 3), 20m, TransactionDirection.Debit, "Boulangerie"));
        var dirtyOutcome = ws.SaveWithOutcome();
        Assert.AreEqual(SaveState.Committed, dirtyOutcome.State);
        Assert.IsTrue(dirtyOutcome.HadChanges);
        Assert.AreEqual(epochBefore + 1, ws.CommitEpoch);
        var hashAfterWrite = Sha256Of(path);
        Assert.AreNotEqual(hashBefore, hashAfterWrite);

        // Tampering the encrypted file on disk must be detected on the next no-op save.
        var tampered = File.ReadAllBytes(path);
        tampered[^1] ^= 0xFF;
        File.WriteAllBytes(path, tampered);
        Assert.ThrowsException<DocumentException>(() => ws.SaveWithOutcome());
        AssertNoCleartextOnDisk(_root, SensitiveMarker);
    }

    // =========================================================================
    // AUD-009: Protected backup verified cache & instant corruption detection
    // =========================================================================

    [TestMethod]
    public void ProtectedBackupCacheAcceleratesNoOpChecksAndDetectsTamperingImmediately()
    {
        var path = FileIn("backup-cache.moneta");
        var bakDir = FileIn("backups");
        Directory.CreateDirectory(bakDir);
        var acc = new Account(Guid.NewGuid(), "Principal", Eur, 1200m);
        var doc = FinancialDocument.New(SensitiveMarker) with { Accounts = [acc], SelectedAccountId = acc.Id };
        using var file = MonetaFile.CreateProtected(path, doc, SyntheticPass);

        var policy = new BackupPolicy { DirectoryPath = bakDir, Enabled = true, Daily = true, AfterSave = true, VersionsToKeep = 3 };
        var library = new BackupLibrary();

        var first = library.RunProtected(policy, BackupKind.AfterSave, file);
        Assert.IsNotNull(first.Published);
        Assert.AreEqual(0, first.Unverified);

        // Repeated scheduled Daily and AfterSave checks hit the verified cache and create no new files.
        var dailyNoOp = library.RunProtected(policy, BackupKind.Daily, file);
        Assert.IsNull(dailyNoOp.Published);
        Assert.AreEqual(0, dailyNoOp.Unverified);
        var afterSaveNoOp = library.RunProtected(policy, BackupKind.AfterSave, file);
        Assert.IsNull(afterSaveNoOp.Published);
        Assert.AreEqual(0, afterSaveNoOp.Unverified);

        // Appending 1 byte to the cached backup must immediately invalidate the cache and trigger a fresh verified backup.
        File.AppendAllText(first.Published.Path, "X");
        var repaired = library.RunProtected(policy, BackupKind.Daily, file);
        Assert.IsNotNull(repaired.Published, "Damaged cached backup must be detected and replaced by a new verified backup.");
        Assert.AreEqual(1, repaired.Unverified);
        Assert.AreNotEqual(first.Published.Path, repaired.Published.Path);

        // Truncating the newly cached backup must also be detected immediately.
        var raw = File.ReadAllBytes(repaired.Published.Path);
        File.WriteAllBytes(repaired.Published.Path, raw[..(raw.Length - 17)]);
        var repaired2 = library.RunProtected(policy, BackupKind.AfterSave, file);
        Assert.IsNotNull(repaired2.Published);
        Assert.AreEqual(2, repaired2.Unverified);

        var history = library.ProtectedHistory(policy, file, out var unverified);
        Assert.AreEqual(1, history.Count);
        Assert.AreEqual(2, unverified);
        Assert.AreEqual(repaired2.Published.Sha256, history[0].Sha256);
        AssertNoCleartextOnDisk(_root, SensitiveMarker);
    }

    // =========================================================================
    // AUD-021: Streaming in-place AES-GCM with 2 MiB attachment & zero-copy reader
    // =========================================================================

    [TestMethod]
    public void StreamingProtectedAesGcmRoundTripsLargeAttachmentAndEnforcesReadOnlyReaderLifecycle()
    {
        var path = FileIn("stream-2mib.moneta");
        var backupPath = FileIn("stream-2mib-manual.moneta");
        var restoredPath = FileIn("stream-2mib-restored.moneta");
        var acc = new Account(Guid.NewGuid(), "Patrimoine", Eur, 5000m);
        var payee1 = new LedgerPayee(Guid.NewGuid(), "Etude");
        var payee2 = new LedgerPayee(Guid.NewGuid(), "Tresor");
        var cat1 = new LedgerCategory(Guid.NewGuid(), "Immobilier");
        var cat2 = new LedgerCategory(Guid.NewGuid(), "Impots");
        var doc = FinancialDocument.New(SensitiveMarker) with
        {
            Accounts = [acc],
            SelectedAccountId = acc.Id,
            Payees = [payee1, payee2],
            Categories = [cat1, cat2]
        };
        var tx = new Transaction(Guid.NewGuid(), acc.Id, new(2026, 4, 5), "Acte notarie", new Payee(payee1.Name), new Category(cat1.Name),
            1250m, Eur, TransactionDirection.Debit, ReconciliationStatus.Unmarked, "Piece jointe 2 MiB")
        {
            PayeeId = payee1.Id,
            CategoryId = cat1.Id
        };

        // Deterministic incompressible 2 MiB synthetic PDF payload.
        var payload = new byte[2 * 1024 * 1024];
        Encoding.ASCII.GetBytes("%PDF-1.4\n").CopyTo(payload, 0);
        new Random(54021).NextBytes(payload.AsSpan(9));
        var expectedSha = Convert.ToHexString(SHA256.HashData(payload));
        var attId = Guid.NewGuid();

        using (var created = MonetaFile.CreateProtected(path, doc, SyntheticPass, [new TransactionChange(tx, 0)],
            attachments: [new AttachmentEdit.Add(attId, tx.Id, "acte.pdf", payload.Length, new MemoryStream(payload))]))
        {
            var reader = created.Reader;
            // Protected DocumentReader executes read-only queries with zero disk re-decrypt and rejects writes.
            var found = MonetaFile.SearchOperations(reader, created.Snapshot.Id, new LedgerSearchCriteria { Text = "notarie" }, 0);
            Assert.AreEqual(1L, found.Total);
            using (var lease = reader.Acquire())
            {
                using var cmd = lease.Connection.CreateCommand();
                cmd.CommandText = "UPDATE Document SET name='Hacked';";
                Assert.ThrowsException<SqliteException>(() => cmd.ExecuteNonQuery());
            }

            // Manual backup uses streaming in-place AES-GCM.
            var backup = created.BackupProtected(backupPath);
            Assert.AreEqual(MonetaFormat.ProtectedBackup, MonetaFile.Identify(backup.Path));
            var inspected = MonetaFile.InspectProtectedBackup(backup.Path, SyntheticPass);
            Assert.AreEqual(backup.Sha256, inspected.Sha256);

            // Save a second transaction and verify attachment stays intact.
            var tx2 = new Transaction(Guid.NewGuid(), acc.Id, new(2026, 4, 6), "Taxe", new Payee(payee2.Name), new Category(cat2.Name),
                300m, Eur, TransactionDirection.Debit, ReconciliationStatus.Unmarked, "")
            {
                PayeeId = payee2.Id,
                CategoryId = cat2.Id
            };
            created.Save(created.Snapshot, [new TransactionChange(tx2, 0)]);

            // Reader must throw ObjectDisposedException once file is disposed.
            var docId = created.Snapshot.Id;
            created.Dispose();
            Assert.ThrowsException<ObjectDisposedException>(() => MonetaFile.SearchOperations(reader, docId, new(), 0));
        }

        // Reopen and verify exact 2 MiB attachment bytes & balances.
        using (var reopened = MonetaFile.OpenProtected(path, SyntheticPass))
        {
            var atts = reopened.ListAttachments(tx.Id);
            Assert.AreEqual(1, atts.Count);
            Assert.AreEqual(expectedSha, atts[0].Sha256);
            using var exported = new MemoryStream();
            reopened.CopyAttachmentTo(attId, exported);
            CollectionAssert.AreEqual(payload, exported.ToArray());
            Assert.AreEqual(5000m - 1250m - 300m, reopened.Snapshot.AccountBalances![acc.Id]);
        }

        // ChangePassword and RestoreProtected round-trip.
        MonetaFile.ChangePassword(path, SyntheticPass, SyntheticPass2);
        Assert.ThrowsException<DocumentException>(() => MonetaFile.OpenProtected(path, SyntheticPass));
        using (var rotated = MonetaFile.OpenProtected(path, SyntheticPass2))
        {
            Assert.AreEqual(expectedSha, rotated.ListAttachments(tx.Id).Single().Sha256);
        }

        using (var restored = MonetaFile.RestoreProtected(backupPath, restoredPath, SyntheticPass))
        {
            Assert.AreEqual(expectedSha, restored.ListAttachments(tx.Id).Single().Sha256);
            Assert.AreEqual(5000m - 1250m, restored.Snapshot.AccountBalances![acc.Id]);
        }

        // Flipping 1 bit in the middle of the 2 MiB ciphertext must fail authentication before SQLite sees any byte.
        var corrupted = File.ReadAllBytes(restoredPath);
        corrupted[corrupted.Length / 2] ^= 0x01;
        File.WriteAllBytes(restoredPath, corrupted);
        var authErr = Assert.ThrowsException<DocumentException>(() => MonetaFile.OpenProtected(restoredPath, SyntheticPass));
        Assert.AreEqual(DocumentError.AuthenticationFailed, authErr.Error);
        AssertNoCleartextOnDisk(_root, SensitiveMarker);
    }

    // =========================================================================
    // Bounded concurrency & interruption stress tests
    // =========================================================================

    [TestMethod]
    public void BoundedConcurrentSearchSaveAndProtectedBackupPreserveExactBalances()
    {
        var path = FileIn("concurrent-protected.moneta");
        var bakDir = FileIn("concurrent-backups");
        Directory.CreateDirectory(bakDir);
        var acc = new Account(Guid.NewGuid(), "Concurrence", Eur, 10_000m);
        var doc = FinancialDocument.New(SensitiveMarker) with { Accounts = [acc], SelectedAccountId = acc.Id };
        MonetaFile.CreateProtected(path, doc, SyntheticPass).Dispose();

        using var ws = new DocumentWorkspace();
        ws.OpenProtected(path, SyntheticPass);
        var library = new BackupLibrary();
        var policy = new BackupPolicy { DirectoryPath = bakDir, Enabled = true, Daily = true, AfterSave = true, VersionsToKeep = 3 };

        const int writes = 12;
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        var writerDone = new ManualResetEventSlim(false);
        var errors = new System.Collections.Concurrent.ConcurrentQueue<Exception>();
        int searchesCompleted = 0;
        int backupsCompleted = 0;

        var searchTask = Task.Run(() =>
        {
            try
            {
                while (!writerDone.IsSet && !stop.IsCancellationRequested)
                {
                    ws.WithFile((file, ct) =>
                    {
                        var page = MonetaFile.SearchOperations(file.Reader, file.Snapshot.Id,
                            new LedgerSearchCriteria { Text = "Concurrent" }, 0, ct);
                        Assert.IsTrue(page.Total >= 0);
                        return 0;
                    }, stop.Token);
                    Interlocked.Increment(ref searchesCompleted);
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { errors.Enqueue(ex); }
        }, stop.Token);

        var backupTask = Task.Run(() =>
        {
            try
            {
                while (!writerDone.IsSet && !stop.IsCancellationRequested)
                {
                    ws.WithFile((file, ct) => library.RunProtected(policy, BackupKind.AfterSave, file, ct), stop.Token);
                    Interlocked.Increment(ref backupsCompleted);
                    Thread.Sleep(5);
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { errors.Enqueue(ex); }
        }, stop.Token);

        try
        {
            for (int i = 1; i <= writes; i++)
            {
                ws.Model!.AddTransaction(new TransactionDraft(new(2026, 4, (i % 28) + 1), i * 10m, TransactionDirection.Debit, $"Concurrent #{i}"));
                var outcome = ws.SaveWithOutcome();
                Assert.AreEqual(SaveState.Committed, outcome.State);
                Assert.IsTrue(outcome.HadChanges);
            }
        }
        finally
        {
            writerDone.Set();
        }

        Assert.IsTrue(Task.WaitAll([searchTask, backupTask], 15_000), "Concurrent workers timed out.");
        Assert.AreEqual(0, errors.Count, $"Concurrent worker failed: {string.Join("; ", errors)}");
        Assert.IsTrue(searchesCompleted > 0 || backupsCompleted > 0, "Background readers/backup workers should have executed.");

        // Lock during idle state must cleanly reject further reader operations and preserve disk integrity.
        var readerBeforeLock = ws.WithFile((f, _) => f.Reader);
        ws.Lock(LockReason.Manual);
        Assert.IsTrue(ws.IsLocked);
        Assert.ThrowsException<ObjectDisposedException>(() => MonetaFile.SearchOperations(readerBeforeLock, doc.Id, new(), 0));

        ws.Unlock(SyntheticPass);
        var expectedSpent = Enumerable.Range(1, writes).Sum(i => i * 10m);
        var actualBalance = ws.WithFile((f, _) => f.Snapshot.AccountBalances![acc.Id]);
        Assert.AreEqual(10_000m - expectedSpent, actualBalance);
        Assert.AreEqual((long)writes, ws.WithFile((f, _) =>
            MonetaFile.SearchOperations(f.Reader, f.Snapshot.Id, new LedgerSearchCriteria { Text = "Concurrent" }, 0).Total));
        AssertNoCleartextOnDisk(_root, SensitiveMarker);
    }

    [TestMethod]
    public void PublicationInterruptionLeavesZeroPartFilesAndZeroCleartext()
    {
        var path = FileIn("interrupt-protected.moneta");
        var acc = new Account(Guid.NewGuid(), "Secours", Eur, 800m);
        var doc = FinancialDocument.New(SensitiveMarker) with { Accounts = [acc], SelectedAccountId = acc.Id };
        using var file = MonetaFile.CreateProtected(path, doc, SyntheticPass);
        var hashBefore = Sha256Of(path);

        foreach (var probePhase in new[] { "partial", "verified" })
        {
            MonetaFile.PublicationProbe.Value = phase =>
            {
                if (phase != probePhase) return;
                throw phase == "partial" ? new IOException("Simulated disk full") : new UnauthorizedAccessException("Simulated ACL deny");
            };
            var tx = new Transaction(Guid.NewGuid(), acc.Id, new(2026, 4, 8), "Interrupted " + probePhase,
                new Payee(""), new Category(""), 50m, Eur, TransactionDirection.Debit, ReconciliationStatus.Unmarked, "");
            Assert.ThrowsException<DocumentException>(() => file.Save(file.Snapshot, [new TransactionChange(tx, 0)]));
            Assert.AreEqual(hashBefore, Sha256Of(path));
            Assert.AreEqual(0, Directory.GetFiles(_root, "*.part").Length, $"Leftover .part after {probePhase} fault.");
            AssertNoCleartextOnDisk(_root, SensitiveMarker);
        }
        MonetaFile.PublicationProbe.Value = null;

        // File must remain clean and writable after recovering from simulated faults.
        var okTx = new Transaction(Guid.NewGuid(), acc.Id, new(2026, 4, 9), "Recovered",
            new Payee(""), new Category(""), 100m, Eur, TransactionDirection.Debit, ReconciliationStatus.Unmarked, "");
        file.Save(file.Snapshot, [new TransactionChange(okTx, 0)]);
        Assert.AreEqual(700m, file.Snapshot.AccountBalances![acc.Id]);
    }

    // =========================================================================
    // AUD-032: FastContains equivalence across all 15 supported languages + Search
    // =========================================================================

    [TestMethod]
    public void FastContainsMatchesCompareInfoExactlyAcrossAll15Languages()
    {
        var haystacks = new[]
        {
            "Facture Électricité Paris 2026",
            "Bœuf bourguignon & Cœur",
            "Æther navigation",
            "Straße in München",
            "Cafe\u0301 creme", // NFD combining acute
            "Café crème",      // NFC
            "Покупка продуктов Ёлка",
            "İstanbul / ışık / IĞDIR / iğne",
            "Česká republika & Chata",
            "日本語のレシート 2026",
            "简体中文账单",
            "Zażółć gęślą jaźń"
        };
        var needles = new[]
        {
            "electricite", "électricité", "ÉLECTRICITÉ",
            "boeuf", "bœuf", "COEUR", "cœur", "ae", "æ",
            "strasse", "straße", "münchen",
            "café", "cafe\u0301", "ёлка", "ЁЛКА",
            "istanbul", "ISTANBUL", "ışık", "IŞIK",
            "chata", "česká", "レシート", "账单", "gęślą"
        };

        Assert.AreEqual(15, L.SupportedLanguages.Count);
        foreach (var lang in L.SupportedLanguages)
        {
            var culture = CultureInfo.GetCultureInfo(lang.Code);
            var compare = culture.CompareInfo;
            var safeCulture = MonetaFile.IsSafeFastCulture(compare);
            if (lang.Code is L.Turkish or L.Czech)
                Assert.IsFalse(safeCulture, $"{lang.Code} must NOT use OrdinalIgnoreCase fast path.");

            foreach (var needle in needles)
            {
                var normNeedle = needle.IsNormalized() ? needle : needle.Normalize();
                var needleSafe = normNeedle.AsSpan().IndexOfAnyExcept(
                    System.Buffers.SearchValues.Create(
                        "\n !\"#$%&'()*+,-./0123456789:;<=>?@ABCDEFGHIJKLMNOPQRSTUVWXYZ[\\]^_`abcdefghijklmnopqrstuvwxyz{|}~" +
                        "ÀÁÂÃÄÅÇÈÉÊËÌÍÎÏÑÒÓÔÕÖØÙÚÛÜÝàáâãäåçèéêëìíîïñòóôõöøùúûüý" +
                        "АБВГДЕЖЗИЙКЛМНОПРСТУФХЦЧШЩЪЫЬЭЮЯабвгдежзийклмнопрстуфхцчшщъыьэюяЁё")) < 0;
                foreach (var hay in haystacks)
                {
                    var normHay = hay.IsNormalized() ? hay : hay.Normalize();
                    var expected = compare.IndexOf(normHay, normNeedle, CompareOptions.IgnoreCase) >= 0;
                    var actual = MonetaFile.FastContains(compare, safeCulture, hay, normNeedle, needleSafe);
                    Assert.AreEqual(expected, actual,
                        $"FastContains mismatch for culture={lang.Code}, hay='{hay}', needle='{needle}'");
                }
            }
        }
    }

    [TestMethod]
    public void SearchOperationsHandlesExtraValuesEscapesAllocationsTransfersAllSortsAndPageClamping()
    {
        var path = FileIn("search-full.moneta");
        var acc1 = new Account(Guid.NewGuid(), "Courant", Eur, 1000m);
        var acc2 = new Account(Guid.NewGuid(), "Epargne", Eur, 500m);
        var catFood = new LedgerCategory(Guid.NewGuid(), "Alimentation");
        var catHome = new LedgerCategory(Guid.NewGuid(), "Logement");
        var payee1 = new LedgerPayee(Guid.NewGuid(), "Carrefour");
        var payee2 = new LedgerPayee(Guid.NewGuid(), "AutoPlus");
        var payee3 = new LedgerPayee(Guid.NewGuid(), "Hyper");
        var extraText = new ExtraFieldDefinition(Guid.NewGuid(), "Reference", ExtraFieldKind.Text);
        var extraNum = new ExtraFieldDefinition(Guid.NewGuid(), "Kilometres", ExtraFieldKind.Number);
        var doc = FinancialDocument.New("M54 Search Full") with
        {
            Accounts = [acc1, acc2],
            SelectedAccountId = acc1.Id,
            Payees = [payee1, payee2, payee3],
            Categories = [catFood, catHome],
            ExtraFieldDefinitions = [extraText, extraNum]
        };

        var extraVerbatim = ExtraFields.Encode([
            new(extraText.Id, "DOSSIER-ALPHA-42"),
            new(extraNum.Id, "125.5")
        ]);
        var extraWithQuoteAndBackslash = ExtraFields.Encode([
            new(extraText.Id, @"Facture ""Été"" \ 2026"),
            new(extraNum.Id, "42")
        ]);

        var tx1 = new Transaction(Guid.NewGuid(), acc1.Id, new(2026, 4, 1), "Supermarche", new Payee(payee1.Name), new Category(catFood.Name),
            85m, Eur, TransactionDirection.Debit, ReconciliationStatus.Marked, "Courses")
        {
            PayeeId = payee1.Id,
            CategoryId = catFood.Id,
            MarkedOn = new(2026, 4, 1),
            ExtraValues = extraVerbatim
        };
        var tx2 = new Transaction(Guid.NewGuid(), acc1.Id, new(2026, 4, 2), "Garage", new Payee(payee2.Name), new Category(catHome.Name),
            220m, Eur, TransactionDirection.Debit, ReconciliationStatus.Unmarked, "Entretien")
        {
            PayeeId = payee2.Id,
            CategoryId = catHome.Id,
            ExtraValues = extraWithQuoteAndBackslash
        };
        var tx3 = new Transaction(Guid.NewGuid(), acc1.Id, new(2026, 4, 3), "Ventile", new Payee(payee3.Name), new Category(""),
            100m, Eur, TransactionDirection.Debit, ReconciliationStatus.Unmarked, "")
        {
            PayeeId = payee3.Id
        };

        var trId = Guid.NewGuid();
        var nowUtc = DateTimeOffset.UtcNow;
        var trOut = new Transaction(Guid.NewGuid(), acc1.Id, new(2026, 4, 4), "Vers Epargne", new Payee(""), new Category(""),
            300m, Eur, TransactionDirection.Debit, ReconciliationStatus.Unmarked, "Epargne mensuelle")
        { CreatedUtc = nowUtc, ModifiedUtc = nowUtc };
        var trIn = new Transaction(Guid.NewGuid(), acc2.Id, new(2026, 4, 4), "Depuis Courant", new Payee(""), new Category(""),
            300m, Eur, TransactionDirection.Credit, ReconciliationStatus.Unmarked, "Epargne mensuelle")
        { CreatedUtc = nowUtc, ModifiedUtc = nowUtc };
        var transfer = new Transfer(trId, trOut.Id, trIn.Id, null, new(2026, 4, 4), "VIR-2026-04", "Epargne mensuelle", null, null, nowUtc, nowUtc);
        var docWithAlloc = doc with
        {
            Allocations =
            [
                new Allocation(tx3.Id, catFood.Id, null, 6000),
                new Allocation(tx3.Id, catHome.Id, null, 4000)
            ]
        };

        using var file = MonetaFile.Create(path, docWithAlloc,
            [
                new TransactionChange(tx1, 0),
                new TransactionChange(tx2, 0),
                new TransactionChange(tx3, 0),
                new TransactionChange(trOut, 0),
                new TransactionChange(trIn, 0)
            ],
            [new TransferChange(transfer, 0)]);

        // Search inside verbatim ExtraValues
        var byExtraVerbatim = MonetaFile.SearchOperations(file.Reader, file.Snapshot.Id, new LedgerSearchCriteria { Text = "alpha-42" }, 0);
        Assert.AreEqual(1L, byExtraVerbatim.Total);
        Assert.AreEqual(tx1.Id, byExtraVerbatim.Rows[0].Id);

        // Search inside JSON-escaped ExtraValues (quotes & backslashes)
        var byExtraEscaped = MonetaFile.SearchOperations(file.Reader, file.Snapshot.Id, new LedgerSearchCriteria { Text = "\"été\"" }, 0);
        Assert.AreEqual(1L, byExtraEscaped.Total);
        Assert.AreEqual(tx2.Id, byExtraEscaped.Rows[0].Id);

        // Search matching transfer reference
        var byTransfer = MonetaFile.SearchOperations(file.Reader, file.Snapshot.Id, new LedgerSearchCriteria { Text = "VIR-2026-04" }, 0);
        Assert.AreEqual(2L, byTransfer.Total);

        // Search matching split allocation category
        var byAllocation = MonetaFile.SearchOperations(file.Reader, file.Snapshot.Id, new LedgerSearchCriteria { Category = "Logement" }, 0);
        Assert.AreEqual(2L, byAllocation.Total); // tx2 + tx3 (split)

        // All 7 sort orders + out-of-range page clamping
        foreach (var sort in Enum.GetValues<LedgerSearchSort>())
        {
            var page = MonetaFile.SearchOperations(file.Reader, file.Snapshot.Id, new LedgerSearchCriteria { Sort = sort, Descending = true }, 0);
            Assert.AreEqual(5L, page.Total);
            Assert.AreEqual(5, page.Rows.Count);
        }

        var clamped = MonetaFile.SearchOperations(file.Reader, file.Snapshot.Id, new LedgerSearchCriteria(), index: 99);
        Assert.AreEqual(5L, clamped.Total);
        Assert.AreEqual(0, clamped.Index);
        Assert.AreEqual(5, clamped.Rows.Count);
    }

    // =========================================================================
    // AUD-032: UTF-8 ExtraFields.ValidateValues edge cases
    // =========================================================================

    [TestMethod]
    public void ExtraFieldsUtf8ValidatorRejectsNonCanonicalAndAcceptsValidCanonicalJson()
    {
        var idA = Guid.Parse("aaaaaaaa-1111-1111-1111-111111111111");
        var idB = Guid.Parse("bbbbbbbb-2222-2222-2222-222222222222");
        var idC = Guid.Parse("cccccccc-3333-3333-3333-333333333333");
        var defs = new Dictionary<Guid, ExtraFieldKind>
        {
            [idA] = ExtraFieldKind.Text,
            [idB] = ExtraFieldKind.Number,
            [idC] = ExtraFieldKind.Date
        };

        var canonical = ExtraFields.Encode([
            new(idB, "12.5"),
            new(idA, "Facture \"été\" 2026"),
            new(idC, "2026-04-01")
        ]);
        ExtraFields.ValidateValues(canonical, defs);
        ExtraFields.ValidateValues(null, defs);

        var invalidPayloads = new[]
        {
            "{}",                                                        // empty object not canonical (must be null)
            $"{{\"{idA.ToString("D").ToUpperInvariant()}\":\"ok\"}}",    // uppercase GUID
            $"{{\"{idB:D}\":\"1\",\"{idA:D}\":\"a\"}}",                  // unsorted keys
            $"{{\"{idA:D}\":\"a\",\"{idA:D}\":\"b\"}}",                  // duplicate key
            $"{{\"{idA:D}\":\"a\", \"{idB:D}\":\"1\"}}",                 // non-canonical whitespace
            $"{{\"{idB:D}\":\"012.50\"}}",                               // non-canonical number
            $"{{\"{idC:D}\":\"2026-13-01\"}}",                           // invalid date
            $"{{\"{idA:D}\":\"abc\\u0000def\"}}",                        // NUL control char
            $"{{\"{Guid.NewGuid():D}\":\"orphan\"}}",                    // unknown field id
            $"{{\"{idA:D}\":123}}",                                      // non-string JSON value
            "{\"\\u0061aaaaaaa-1111-1111-1111-111111111111\":\"ok\"}"    // escaped GUID key
        };

        foreach (var bad in invalidPayloads)
            Assert.ThrowsException<ArgumentException>(() => ExtraFields.ValidateValues(bad, defs), $"Expected rejection for: {bad}");
    }

    // =========================================================================
    // Section 10: Bilingual release notes resolution (0.9.0 EN-first & 0.8.2 FR-first)
    // =========================================================================

    [TestMethod]
    public void ReleaseNotesResolveUiLanguageWithEnglishFallbackAcrossAll15Languages()
    {
        var manifest090 = new UpdateManifest(
            Format: 1,
            Version: "0.9.0",
            Architecture: UpdateManifest.Target,
            Installer: UpdateManifest.InstallerName("0.9.0"),
            Size: 1024,
            Sha256: new string('a', 64),
            ReleaseNotes: """
                # Moneta 0.9.0 Beta

                ## English

                Faster saves and lower protected memory usage.

                ```markdown
                ## Français
                Code fence heading must not split sections.
                ```

                ---

                ## Français

                Enregistrements plus rapides et consommation mémoire réduite.
                """);

        var (enNotes, enFallback) = manifest090.ResolveReleaseNotes(CultureInfo.GetCultureInfo(L.English));
        Assert.IsFalse(enFallback);
        StringAssert.Contains(enNotes, "Faster saves");
        StringAssert.Contains(enNotes, "Code fence heading must not split sections.");
        Assert.IsFalse(enNotes.Contains("Enregistrements plus rapides", StringComparison.Ordinal));

        var (frNotes, frFallback) = manifest090.ResolveReleaseNotes(CultureInfo.GetCultureInfo(L.French));
        Assert.IsFalse(frFallback);
        StringAssert.Contains(frNotes, "Enregistrements plus rapides");
        Assert.IsFalse(frNotes.Contains("Faster saves", StringComparison.Ordinal));

        // All 13 other Moneta languages fall back to English with IsFallback=true.
        foreach (var lang in L.SupportedLanguages.Where(l => l.Code is not (L.English or L.French)))
        {
            var (notes, fallback) = manifest090.ResolveReleaseNotes(CultureInfo.GetCultureInfo(lang.Code));
            Assert.IsTrue(fallback, $"Expected IsFallback=true for {lang.Code}");
            StringAssert.Contains(notes, "Faster saves", $"Expected English fallback for {lang.Code}");
            Assert.IsFalse(notes.Contains("Enregistrements plus rapides", StringComparison.Ordinal),
                $"French section leaked into {lang.Code} fallback");
        }

        // Legacy 0.8.2 format (French first, English second) also resolves cleanly.
        var manifest082 = manifest090 with
        {
            Version = "0.8.2",
            Installer = UpdateManifest.InstallerName("0.8.2"),
            ReleaseNotes = "# Moneta 0.8.2 Alpha\n\n## Français\n\nTexte français.\n\n---\n\n## English\n\nEnglish text."
        };
        var (legacyEn, legacyEnFb) = manifest082.ResolveReleaseNotes(CultureInfo.GetCultureInfo(L.English));
        Assert.IsFalse(legacyEnFb);
        StringAssert.Contains(legacyEn, "English text.");
        Assert.IsFalse(legacyEn.Contains("Texte français.", StringComparison.Ordinal));

        var (legacyJa, legacyJaFb) = manifest082.ResolveReleaseNotes(CultureInfo.GetCultureInfo(L.Japanese));
        Assert.IsTrue(legacyJaFb);
        StringAssert.Contains(legacyJa, "English text.");

        // Monolingual notes remain untouched.
        var mono = manifest090 with { ReleaseNotes = "## Summary\nSingle-language release notes." };
        var (monoNotes, _) = mono.ResolveReleaseNotes(CultureInfo.GetCultureInfo(L.French));
        Assert.AreEqual(mono.ReleaseNotes, monoNotes);

        // Explicit LocalizedReleaseNotes always takes priority over Markdown extraction.
        var withLocalized = manifest090 with
        {
            LocalizedReleaseNotes = new Dictionary<string, string>
            {
                [L.German] = "Deutsche Hinweise für 0.9.0 Beta."
            }
        };
        var (deNotes, deFallback) = withLocalized.ResolveReleaseNotes(CultureInfo.GetCultureInfo(L.German));
        Assert.IsFalse(deFallback);
        Assert.AreEqual("Deutsche Hinweise für 0.9.0 Beta.", deNotes);
    }
}
