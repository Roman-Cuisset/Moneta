using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moneta.App;
using Moneta.Core;
using Moneta.Core.Presentation;
using Moneta.Infrastructure.Storage;

namespace Moneta.Tests;

[TestClass]
public sealed class Mission58DurableFormatAndRecoveryTests
{
    private sealed class FakeClock(DateTimeOffset startUtc) : TimeProvider
    {
        public DateTimeOffset UtcNow { get; set; } = startUtc;
        public override DateTimeOffset GetUtcNow() => UtcNow;
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    private sealed class SimulatedCrashException(string phase) : Exception("Simulated crash at " + phase);

    private static readonly Currency Eur = new CurrencyRegistry().Get("EUR");
    private static readonly DateOnly Day = new(2026, 6, 15);
    private const string Pw1 = "Moneta-M58-Synthetic-Pass-One-01!";
    private const string Pw2 = "Moneta-M58-Synthetic-Pass-Two-02!";

    private string _dir = null!;

    [TestInitialize]
    public void Init() => _dir = Directory.CreateTempSubdirectory("Moneta-M58-").FullName;

    [TestCleanup]
    public void Cleanup()
    {
        InPlaceMigration.MigrationProbe.Value = null;
        InPlaceMigration.FreeSpaceProbe.Value = null;
        InPlaceMigration.ReplaceFileOverride.Value = null;
        MonetaFile.PublicationProbe.Value = null;
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    private string FileIn(string name) => Path.Combine(_dir, name);
    private BackupPolicy PolicyIn(string sub = "backups", int keep = 3) => new()
    {
        Enabled = true,
        AfterSave = true,
        Daily = true,
        VersionsToKeep = keep,
        DirectoryPath = Path.Combine(_dir, sub)
    };

    private static string Sha(string path)
    {
        using var s = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(s));
    }

    private static void DowngradeV15ToV14(string plainPath)
    {
        SqliteConnection.ClearAllPools();
        using var conn = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = plainPath, Pooling = false }.ToString());
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            DROP INDEX IF EXISTS Attachments_Transaction;
            ALTER TABLE Transfers DROP COLUMN declared_rate;
            ALTER TABLE Document DROP COLUMN backup_family_id;
            UPDATE Document SET schema_version=14, min_reader=14, min_writer=14, creator_version='Moneta-14';
            UPDATE MigrationHistory SET version=14, migration_id='create-v14', definition='native-accounts-v14' WHERE from_version=0;
            DELETE FROM MigrationHistory WHERE version=15;
            PRAGMA user_version=14;
            PRAGMA wal_checkpoint(TRUNCATE);
            PRAGMA journal_mode=DELETE;
            """;
        cmd.ExecuteNonQuery();
    }

    private (string PlainPath, string ProtectedPath, Guid AccountEurId, Guid AccountUsdId, Guid TxId, Guid AttachmentId, byte[] AttachmentBytes)
        CreateRichV14Fixtures(string prefix = "rich")
    {
        var plainPath = FileIn(prefix + "-v14.moneta");
        var protPath = FileIn(prefix + "-v14-protected.moneta");
        var pdfBytes = Encoding.UTF8.GetBytes("%PDF-1.4\n%M58 synthetic attachment payload\n%%EOF\n");
        var attId = Guid.NewGuid();
        Guid eurId, usdId, txId;

        using (var ws = new DocumentWorkspace())
        {
            ws.New("Dossier M58 Synthétique");
            var m = ws.Model!;
            var eur = m.AddAccount("Compte Courant EUR", Eur, "Courant", 2500m, "Compte synthétique");
            var byn = m.AddAccount("Compte BYN", m.CurrencyRegistry.Get("BYN"), "Devise", 500m, null);
            eurId = eur.Account.Id;
            usdId = byn.Account.Id;
            m.SelectedAccount = eur;
            var extra = new ExtraFieldDefinition(Guid.NewGuid(), "Projet", ExtraFieldKind.Text);
            m.SetExtraFieldDefinitions([extra]);
            var tx = m.AddTransaction(new TransactionDraft(Day, 125.40m, TransactionDirection.Debit, "Achat synthétique", "Fournisseur", "Alimentation")
            {
                ExtraValues = ExtraFields.Encode(new Dictionary<Guid, string> { [extra.Id] = "M58" }),
                ReplacesExtraValues = true
            });
            txId = tx.Id;
            _ = m.CreateTransfer(new TransferDraft(eurId, usdId, Day.AddDays(1), 100m, 108.50m, "Virement v14", "Notes", Day.AddDays(1), "Banque", eurId, 1.50m));
            var portfolio = new InvestmentPortfolio(Guid.NewGuid(), "PEA Synth", "EUR", InvestmentCostMethod.Fifo, true);
            var asset = new InvestmentAsset(Guid.NewGuid(), "Action Synth", "SYN", InvestmentAssetKind.Stock, "EUR", 4);
            var t1 = new InvestmentTrade(Guid.NewGuid(), 1, portfolio.Id, Day.AddDays(-20), InvestmentKind.Buy, asset.Id, 2m, 50m, 100m, 0m, "EUR", 1m, 1m);
            m.StageInvestments(new InvestmentBook([portfolio], [asset], [t1], []));
            ws.StageAttachmentAdd(txId, "justificatif-m58.pdf", pdfBytes.ToArray());
            ws.Save(plainPath);
        }

        DowngradeV15ToV14(plainPath);
        var v14Bytes = File.ReadAllBytes(plainPath);
        using (var key = ProtectionKey.Derive(Pw1))
            File.WriteAllBytes(protPath, ProtectedEnvelope.Seal(key, v14Bytes).Bytes);
        return (plainPath, protPath, eurId, usdId, txId, attId, pdfBytes);
    }

    // =========================================================================
    // 1. BackupFamilyId lifecycle, isolation & confidentiality
    // =========================================================================

    [TestMethod]
    public void BackupFamilyId_Lifecycle_MoveRenameMigrateRotateRestore_AndIsolation()
    {
        var policy = PolicyIn("fam-backups", keep: 2);
        var clock = new FakeClock(new DateTimeOffset(2026, 6, 1, 10, 0, 0, TimeSpan.Zero));
        var lib = new BackupLibrary(clock);

        // Plain new: BackupFamilyId == DocumentId, stable across move/rename/restore; isolated on SaveAs & DuplicateIndependent.
        var p1 = FileIn("plain-orig.moneta");
        Guid origDocId, origFamId;
        using (var f = MonetaFile.Create(p1, FinancialDocument.New("Famille Plain")))
        {
            origDocId = f.Snapshot.Id;
            origFamId = f.Snapshot.BackupFamilyId;
            Assert.AreEqual(origDocId, origFamId);
            var b1 = lib.Run(policy, BackupKind.Manual, p1, f.Snapshot).Published!;
            Assert.AreEqual(origFamId, b1.BackupFamilyId);
            Assert.AreEqual(2, b1.FormatVersion);

            // SaveAs rotates BackupFamilyId by default (prevents cross-deletion with original).
            var saveAsPath = FileIn("plain-saveas.moneta");
            using (var copy = MonetaBackup.SaveAs(f, saveAsPath, f.Snapshot, []))
            {
                Assert.AreEqual(origDocId, copy.Snapshot.Id);
                Assert.AreNotEqual(origFamId, copy.Snapshot.BackupFamilyId);
                clock.UtcNow = clock.UtcNow.AddMinutes(5);
                var cb1 = lib.Run(policy, BackupKind.Manual, saveAsPath, copy.Snapshot).Published!;
                Assert.AreEqual(copy.Snapshot.BackupFamilyId, cb1.BackupFamilyId);
                // Rotate copy 4 times — original's backups must remain completely untouched.
                for (int i = 0; i < 4; i++)
                {
                    clock.UtcNow = clock.UtcNow.AddMinutes(5);
                    _ = lib.Run(policy, BackupKind.Manual, saveAsPath, copy.Snapshot);
                }
                Assert.AreEqual(2, lib.History(policy, copy.Snapshot).Count);
                Assert.AreEqual(1, lib.History(policy, f.Snapshot).Count);
            }

            // DuplicateIndependent mints BOTH new DocumentId and new BackupFamilyId.
            var dupPath = FileIn("plain-dup.moneta");
            using (var dup = MonetaBackup.DuplicateIndependent(f, dupPath))
            {
                Assert.AreNotEqual(origDocId, dup.Snapshot.Id);
                Assert.AreNotEqual(origFamId, dup.Snapshot.BackupFamilyId);
                Assert.AreNotEqual(dup.Snapshot.Id, dup.Snapshot.BackupFamilyId);
            }
        }

        // Move & rename preserves BackupFamilyId and continues the exact same backup history.
        var moved = FileIn("plain-moved-renamed.moneta");
        File.Move(p1, moved);
        using (var reopened = MonetaFile.Open(moved))
        {
            Assert.AreEqual(origFamId, reopened.Snapshot.BackupFamilyId);
            clock.UtcNow = clock.UtcNow.AddMinutes(5);
            _ = lib.Run(policy, BackupKind.Manual, moved, reopened.Snapshot);
            Assert.AreEqual(2, lib.History(policy, reopened.Snapshot).Count);

            // Restore preserves BackupFamilyId by default; detachBackupFamily=true mints a fresh one.
            var latestSnapId = lib.History(policy, reopened.Snapshot)[0].SnapshotId;
            var restoredSame = FileIn("plain-restored-same.moneta");
            lib.Restore(policy, origFamId, latestSnapId, restoredSame, detachBackupFamily: false);
            Assert.AreEqual(origFamId, MonetaFile.Inspect(restoredSame).BackupFamilyId);

            var restoredDetached = FileIn("plain-restored-detached.moneta");
            lib.Restore(policy, origFamId, latestSnapId, restoredDetached, detachBackupFamily: true);
            Assert.AreEqual(origDocId, MonetaFile.Inspect(restoredDetached).Id);
            Assert.AreNotEqual(origFamId, MonetaFile.Inspect(restoredDetached).BackupFamilyId);
        }

        // Protected new: BackupFamilyId != DocumentId, survives password rotation in the SAME secure-<familyHash> folder,
        // and rotation NEVER deletes prior-password archives!
        var protPath = FileIn("prot-orig.moneta");
        Guid protDocId, protFamId;
        string protGroupBefore;
        using (var ws = new DocumentWorkspace())
        {
            ws.NewProtected("Famille Protégée", protPath, Pw1);
            protDocId = ws.SavedSnapshot!.Id;
            protFamId = ws.SavedSnapshot.BackupFamilyId;
            Assert.AreNotEqual(protDocId, protFamId);
            protGroupBefore = ws.WithFile((f, _) => f.BackupGroup);
            var r1 = ws.RunProtectedBackup(lib, policy, BackupKind.Manual);
            Assert.IsNotNull(r1.Published);
            ws.ChangePassword(protPath, Pw1, Pw2);
            Assert.AreEqual(protFamId, ws.SavedSnapshot!.BackupFamilyId);
            Assert.AreEqual(protGroupBefore, ws.WithFile((f, _) => f.BackupGroup),
                "Protected backup family directory must stay identical across password rotations.");

            // Run 4 backups under Pw2 with VersionsToKeep = 2 -> prior-password archive under Pw1 MUST NOT be deleted!
            for (int i = 0; i < 4; i++)
            {
                clock.UtcNow = clock.UtcNow.AddMinutes(5);
                var r = ws.RunProtectedBackup(lib, policy, BackupKind.Manual);
                Assert.AreEqual(1, r.PriorPasswordCount);
            }
            var detailed = ws.GetProtectedHistoryDetailed(lib, policy);
            Assert.AreEqual(2, detailed.Count(e => e.Status == ProtectedBackupStatus.VerifiedActiveKey));
            Assert.AreEqual(1, detailed.Count(e => e.Status == ProtectedBackupStatus.PriorPasswordKey));
            // Prior-password archive is still verifiable & restorable using Pw1!
            var oldArchive = detailed.Single(e => e.Status == ProtectedBackupStatus.PriorPasswordKey);
            var verifiedOld = MonetaFile.InspectProtectedBackup(oldArchive.Path, Pw1);
            Assert.AreEqual(oldArchive.Generation, verifiedOld.Generation);

            // RestoreProtected preserves BackupFamilyId by default; detachBackupFamily mints fresh one.
            var protRestored = FileIn("prot-restored.moneta");
            using (var rr = MonetaFile.RestoreProtected(oldArchive.Path, protRestored, Pw1, verifiedOld, detachBackupFamily: false))
                Assert.AreEqual(protFamId, rr.Snapshot.BackupFamilyId);
            var protDetached = FileIn("prot-detached.moneta");
            using (var rd = MonetaFile.RestoreProtected(oldArchive.Path, protDetached, Pw1, verifiedOld, detachBackupFamily: true))
                Assert.AreNotEqual(protFamId, rd.Snapshot.BackupFamilyId);

            // SaveProtectedAs isolates BackupFamilyId; DuplicateProtectedIndependent mints BOTH new IDs.
            var saveAsProt = FileIn("prot-saveas.moneta");
            ws.WithFile((f, _) =>
            {
                using var sa = f.SaveProtectedAs(saveAsProt, Pw2, f.Snapshot, []);
                Assert.AreEqual(protDocId, sa.Snapshot.Id);
                Assert.AreNotEqual(protFamId, sa.Snapshot.BackupFamilyId);
                var dupProt = FileIn("prot-dup.moneta");
                using var dp = f.DuplicateProtectedIndependent(dupProt, Pw2);
                Assert.AreNotEqual(protDocId, dp.Snapshot.Id);
                Assert.AreNotEqual(protFamId, dp.Snapshot.BackupFamilyId);
                return true;
            });
        }

        // Confidentiality check: MONETASE v1 header never exposes raw BackupFamilyId or DocumentId!
        var headerBytes = File.ReadAllBytes(protPath).AsSpan(0, ProtectedEnvelope.HeaderSize);
        Assert.AreEqual(-1, headerBytes.IndexOf(protFamId.ToByteArray()));
        Assert.AreEqual(-1, headerBytes.IndexOf(protDocId.ToByteArray()));
        Assert.AreEqual(-1, headerBytes.IndexOf(Encoding.UTF8.GetBytes(protFamId.ToString("D"))));
    }

    // =========================================================================
    // 2. Schema 15, Attachments_Transaction index, future refusal & real fixtures
    // =========================================================================

    [TestMethod]
    public void Schema15_AttachmentIndexActive_AndFutureSchemasRefusedWithoutModification()
    {
        var path = FileIn("index-check.moneta");
        var pdf = Encoding.UTF8.GetBytes("%PDF-1.4\nindexed\n");
        Guid txId;
        using (var ws = new DocumentWorkspace())
        {
            ws.New("Index Test");
            var acc = ws.Model!.AddAccount("Courant", Eur, null, 100m, null);
            ws.Model.SelectedAccount = acc;
            txId = ws.Model.AddTransaction(new TransactionDraft(Day, 10m, TransactionDirection.Debit, "A")).Id;
            ws.StageAttachmentAdd(txId, "doc.pdf", pdf);
            ws.Save(path);
        }

        // Verify EXPLAIN QUERY PLAN uses Attachments_Transaction index (no linear SCAN Attachments).
        using (var file = MonetaFile.Open(path))
        {
            using var cmd = file.Connection.CreateCommand();
            cmd.CommandText = "EXPLAIN QUERY PLAN SELECT attachment_id FROM Attachments WHERE transaction_id=$tx;";
            cmd.Parameters.AddWithValue("$tx", txId.ToString("D"));
            var planLines = new List<string>();
            using var reader = cmd.ExecuteReader();
            while (reader.Read()) planLines.Add(reader.GetString(3));
            var plan = string.Join(" | ", planLines);
            StringAssert.Contains(plan, "Attachments_Transaction", $"Expected index usage, got: {plan}");
        }

        // Future schema v16 refused cleanly with 0 bytes changed.
        var futurePlain = FileIn("future-v16.moneta");
        File.Copy(path, futurePlain);
        using (var conn = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = futurePlain, Pooling = false }.ToString()))
        {
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "UPDATE Document SET schema_version=16, min_reader=16, min_writer=16; PRAGMA user_version=16; PRAGMA journal_mode=DELETE;";
            cmd.ExecuteNonQuery();
        }
        var beforePlain = File.ReadAllBytes(futurePlain);
        Assert.AreEqual(DocumentError.UnsupportedVersion, Assert.ThrowsException<DocumentException>(() => MonetaFile.Open(futurePlain)).Error);
        Assert.AreEqual(DocumentError.UnsupportedVersion, Assert.ThrowsException<DocumentException>(() => InPlaceMigration.Assess(futurePlain, PolicyIn())).Error);
        CollectionAssert.AreEqual(beforePlain, File.ReadAllBytes(futurePlain));

        // Future MONETASE v2 refused cleanly with 0 bytes changed.
        var futureProt = FileIn("future-monetase-v2.moneta");
        using (var f = MonetaFile.CreateProtected(futureProt, FinancialDocument.New("FutureProt"), Pw1)) { }
        var protBytes = File.ReadAllBytes(futureProt);
        protBytes[8] = 2; // version = 2
        File.WriteAllBytes(futureProt, protBytes);
        Assert.AreEqual(MonetaFormat.FutureProtected, MonetaFile.Identify(futureProt));
        Assert.AreEqual(DocumentError.UnsupportedVersion, Assert.ThrowsException<DocumentException>(() => MonetaFile.OpenProtected(futureProt, Pw1)).Error);
        CollectionAssert.AreEqual(protBytes, File.ReadAllBytes(futureProt));
    }

    [TestMethod]
    public void RealHistoricalFixtures_070And090Beta_MigrateCleanlyAnd090BetaRefusesV15()
    {
        var repoRoot = FindRepoRoot();
        var policy = PolicyIn("hist-backups");

        // A. Real 0.7.0 fixtures (private/m45-qual/compat-070-fixtures) when present locally (copied ONLY, originals hashed before & after).
        var dir070 = Path.Combine(repoRoot, "private", "m45-qual", "compat-070-fixtures");
        if (Directory.Exists(dir070))
        {
            const string pw070One = "Moneta-M45-Qual-Passphrase-One-01!";
            const string pw070Two = "Moneta-M45-Qual-Passphrase-Two-02!";
            var originals = new[] { "plain-070.moneta", "protected-070.moneta", "backup-070.moneta", "rotated-070.moneta" }
                .Select(n => Path.Combine(dir070, n))
                .Where(File.Exists)
                .ToDictionary(p => p, Sha);

            // plain-070.moneta (has NO attachment!)
            var plainCopy = FileIn("copy-plain-070.moneta");
            File.Copy(Path.Combine(dir070, "plain-070.moneta"), plainCopy);
            foreach (var suf in new[] { "-wal", "-shm" })
                if (File.Exists(Path.Combine(dir070, "plain-070.moneta" + suf)))
                    File.Copy(Path.Combine(dir070, "plain-070.moneta" + suf), plainCopy + suf);

            using (var res = InPlaceMigration.MigratePlainInPlace(plainCopy, policy).OpenedDocument)
            {
                Assert.AreEqual(15, res.Snapshot.SchemaVersion);
                Assert.AreEqual(res.Snapshot.Id, res.Snapshot.BackupFamilyId);
                Assert.AreEqual(0, res.ListAllAttachments().Count, "plain-070.moneta must have 0 attachments.");
            }

            // protected-070.moneta (contains doc070.pdf = 31 bytes!)
            var protCopy = FileIn("copy-protected-070.moneta");
            File.Copy(Path.Combine(dir070, "protected-070.moneta"), protCopy);
            using (var res = InPlaceMigration.MigrateProtectedInPlace(protCopy, pw070One, policy).OpenedDocument)
            {
                Assert.AreEqual(15, res.Snapshot.SchemaVersion);
                var att = res.ListAllAttachments().Single();
                Assert.AreEqual("doc070.pdf", att.Name);
                Assert.AreEqual(31L, att.Length);
            }

            // rotated-070.moneta (pw2, contains doc070.pdf = 31 bytes!)
            var rotCopy = FileIn("copy-rotated-070.moneta");
            File.Copy(Path.Combine(dir070, "rotated-070.moneta"), rotCopy);
            using (var res = InPlaceMigration.MigrateProtectedInPlace(rotCopy, pw070Two, policy).OpenedDocument)
            {
                Assert.AreEqual(15, res.Snapshot.SchemaVersion);
                var att = res.ListAllAttachments().Single();
                Assert.AreEqual("doc070.pdf", att.Name);
                Assert.AreEqual(31L, att.Length);
            }

            // Verify EVERY 0.7.0 original remained byte-for-byte untouched!
            foreach (var (origPath, expectedHash) in originals)
                Assert.AreEqual(expectedHash, Sha(origPath), $"Original 0.7.0 fixture was modified: {origPath}");
        }

        // B. Optional local frozen authentic 0.9.0 Beta (schema 14) fixtures & 0.9.0 Beta binary refusing v15
        // (configured via MONETA_M58_090_FIXTURES_DIR / MONETA_M58_090_BIN_EXE or repo-local gitignored private/m58-qual/).
        var dir090 = Environment.GetEnvironmentVariable("MONETA_M58_090_FIXTURES_DIR")
            ?? Path.Combine(repoRoot, "private", "m58-qual", "fixtures-090-beta");
        var exe090 = Environment.GetEnvironmentVariable("MONETA_M58_090_BIN_EXE")
            ?? Path.Combine(repoRoot, "private", "m58-qual", "bin-090-beta", "Gen090Fixtures.exe");
        if (Directory.Exists(dir090) && File.Exists(exe090))
        {
            const string pw090One = "Moneta-090-Beta-Fixture-Pass-One-01!";
            const string pw090Two = "Moneta-090-Beta-Fixture-Pass-Two-02!";
            var orig090 = Directory.GetFiles(dir090, "*.moneta").ToDictionary(p => p, Sha);

            var plain090 = FileIn("copy-plain-090.moneta");
            File.Copy(Path.Combine(dir090, "plain-090-beta.moneta"), plain090);
            using (var res = InPlaceMigration.MigratePlainInPlace(plain090, policy).OpenedDocument)
            {
                Assert.AreEqual(15, res.Snapshot.SchemaVersion);
                Assert.AreEqual("doc090.pdf", res.ListAllAttachments().Single().Name);
            }

            var prot090 = FileIn("copy-prot-090.moneta");
            File.Copy(Path.Combine(dir090, "protected-090-beta.moneta"), prot090);
            using (var res = InPlaceMigration.MigrateProtectedInPlace(prot090, pw090One, policy).OpenedDocument)
            {
                Assert.AreEqual(15, res.Snapshot.SchemaVersion);
                Assert.AreEqual("doc090.pdf", res.ListAllAttachments().Single().Name);
            }

            var rot090 = FileIn("copy-rot-090.moneta");
            File.Copy(Path.Combine(dir090, "rotated-090-beta.moneta"), rot090);
            using (var res = InPlaceMigration.MigrateProtectedInPlace(rot090, pw090Two, policy).OpenedDocument)
            {
                Assert.AreEqual(15, res.Snapshot.SchemaVersion);
                Assert.AreEqual("doc090.pdf", res.ListAllAttachments().Single().Name);
            }

            // Prove real frozen 0.9.0 Beta reader refuses v15 plain & protected with UnsupportedVersion and 0 bytes changed!
            Run090RefuseCheck(exe090, _dir, plain090, null);
            Run090RefuseCheck(exe090, _dir, prot090, pw090One);

            foreach (var (origPath, expectedHash) in orig090)
                Assert.AreEqual(expectedHash, Sha(origPath), $"Original 0.9.0 Beta fixture was modified: {origPath}");
        }
    }

    private static void Run090RefuseCheck(string exe, string scratchWorkDir, string v15Path, string? password)
    {
        var before = Sha(v15Path);
        var psi = new ProcessStartInfo(exe) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        psi.ArgumentList.Add(scratchWorkDir);
        psi.ArgumentList.Add("--verify-refuse-v15");
        psi.ArgumentList.Add(v15Path);
        if (password is not null) psi.ArgumentList.Add(password);
        using var proc = Process.Start(psi)!;
        var stdout = proc.StandardOutput.ReadToEnd();
        var stderr = proc.StandardError.ReadToEnd();
        Assert.IsTrue(proc.WaitForExit(30000), "0.9.0 Beta check timed out.");
        Assert.AreEqual(0, proc.ExitCode, $"0.9.0 Beta check failed: {stdout} {stderr}");
        StringAssert.Contains(stdout, "REFUSED:UnsupportedVersion:UNCHANGED=True");
        Assert.AreEqual(before, Sha(v15Path), "0.9.0 Beta reader must never modify a Schema 15 file.");
    }

    // =========================================================================
    // 3. Atomic in-place migration (plain, protected, WAL, preconditions & fallbacks)
    // =========================================================================

    [TestMethod]
    public void InPlaceMigration_PlainAndProtected_WithAttachments_PreservesPathDataAndCreatesVerifiedPreMigrationBackup()
    {
        var (plainPath, protPath, eurId, _, txId, _, pdfBytes) = CreateRichV14Fixtures("inplace");
        var policy = PolicyIn("inplace-backups");
        var steps = new List<MigrationStep>();

        // Plain in-place migration
        var assessPlain = InPlaceMigration.Assess(plainPath, policy);
        Assert.IsTrue(assessPlain.NeedsMigration);
        Assert.IsTrue(assessPlain.CanMigrateInPlace);
        Assert.AreEqual(14, assessPlain.SourceSchemaVersion);
        Assert.AreEqual(15, assessPlain.TargetSchemaVersion);

        var plainRes = InPlaceMigration.MigratePlainInPlace(plainPath, policy, steps.Add);
        using (var f = plainRes.OpenedDocument)
        {
            Assert.AreEqual(Path.GetFullPath(plainPath), f.FilePath);
            Assert.AreEqual(15, f.Snapshot.SchemaVersion);
            Assert.AreEqual(f.Snapshot.Id, f.Snapshot.BackupFamilyId);
            Assert.AreEqual(1, f.ListAttachments(txId).Count);
            using var ms = new MemoryStream();
            f.CopyAttachmentTo(f.ListAttachments(txId)[0].Id, ms);
            CollectionAssert.AreEqual(pdfBytes, ms.ToArray());
            Assert.IsTrue(plainRes.CleanupComplete);
            Assert.IsFalse(File.Exists(MigrationRecovery.JournalPathFor(plainPath)));
            Assert.IsTrue(File.Exists(plainRes.PreMigrationBackup.ArchivePath));
            Assert.IsTrue(steps.Contains(MigrationStep.CreateAndVerifyPreMigrationBackup));
            Assert.IsTrue(steps.Contains(MigrationStep.ReplaceOriginalFile));
            Assert.IsTrue(steps.Contains(MigrationStep.Complete));
            // Verify pre-migration backup independently
            var inspectedPm = new BackupLibrary().VerifyPlainPreMigrationBackup(policy, f.Snapshot.BackupFamilyId, plainRes.MigrationId);
            Assert.AreEqual(14, inspectedPm.Snapshot.SchemaVersion);
        }

        // Protected in-place migration
        var assessProt = InPlaceMigration.Assess(protPath, policy, Pw1);
        Assert.IsTrue(assessProt.NeedsMigration && assessProt.CanMigrateInPlace);
        var protRes = InPlaceMigration.MigrateProtectedInPlace(protPath, Pw1, policy);
        using (var pf = protRes.OpenedDocument)
        {
            Assert.AreEqual(Path.GetFullPath(protPath), pf.FilePath);
            Assert.AreEqual(15, pf.Snapshot.SchemaVersion);
            Assert.AreEqual(1, pf.ListAttachments(txId).Count);
            Assert.IsTrue(protRes.CleanupComplete);
            Assert.IsFalse(File.Exists(MigrationRecovery.JournalPathFor(protPath)));
            // Verify protected pre-migration metadata leaks NO sensitive IDs or names!
            var metaJson = File.ReadAllText(protRes.PreMigrationBackup.MetadataPath);
            Assert.IsFalse(metaJson.Contains(pf.Snapshot.Id.ToString("D"), StringComparison.OrdinalIgnoreCase));
            Assert.IsFalse(metaJson.Contains(pf.Snapshot.BackupFamilyId.ToString("D"), StringComparison.OrdinalIgnoreCase));
            Assert.IsFalse(metaJson.Contains("Synthétique", StringComparison.OrdinalIgnoreCase));
            Assert.IsNull(protRes.PreMigrationBackup.Metadata.DocumentId);
            Assert.IsNull(protRes.PreMigrationBackup.Metadata.BackupFamilyId);
            // Verify protected pre-migration backup can be decrypted and verified with Pw1.
            var verifiedPmSnap = new BackupLibrary().VerifyProtectedPreMigrationBackup(policy, pf.Snapshot.BackupFamilyId, protRes.MigrationId, Pw1);
            Assert.AreEqual(14, verifiedPmSnap.SchemaVersion);
        }
    }

    [TestMethod]
    public void InPlaceMigration_PlainWithHotWal_ConsolidatesFramesAndLeavesNoStaleWal()
    {
        var (seedPath, _, _, _, _, _, _) = CreateRichV14Fixtures("wal-seed");
        var sourcePath = FileIn("hot-wal-v14.moneta");

        // Create a real v14 file with uncheckpointed WAL frames (open reader prevents checkpoint while writer commits).
        using (var readerConn = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = seedPath, Pooling = false }.ToString()))
        {
            readerConn.Open();
            using var walCmd = readerConn.CreateCommand();
            walCmd.CommandText = "PRAGMA journal_mode=WAL;";
            _ = walCmd.ExecuteScalar();
            using var rtx = readerConn.BeginTransaction(deferred: true);
            using var sel = readerConn.CreateCommand();
            sel.Transaction = rtx;
            sel.CommandText = "SELECT name FROM Document;";
            _ = sel.ExecuteScalar();

            using (var writerConn = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = seedPath, Pooling = false }.ToString()))
            {
                writerConn.Open();
                using var upd = writerConn.CreateCommand();
                upd.CommandText = "UPDATE Document SET name='Nom Commit WAL v14';";
                upd.ExecuteNonQuery();
                File.Copy(seedPath, sourcePath);
                File.Copy(seedPath + "-wal", sourcePath + "-wal");
            }
        }
        Assert.IsTrue(File.Exists(sourcePath + "-wal"));

        var policy = PolicyIn("wal-backups");
        var res = InPlaceMigration.MigratePlainInPlace(sourcePath, policy);
        using (var migrated = res.OpenedDocument)
        {
            Assert.AreEqual(15, migrated.Snapshot.SchemaVersion);
            Assert.AreEqual("Nom Commit WAL v14", migrated.Snapshot.Name);
        }
        Assert.IsFalse(File.Exists(sourcePath + "-wal"), "No stale -wal may remain after clean close.");
        Assert.IsFalse(File.Exists(sourcePath + "-shm"), "No stale -shm may remain after clean close.");
    }

    [TestMethod]
    public void InPlaceMigration_Preconditions_DiskFull_ReadOnly_Locked_ReplaceFallback_ExternalEdit_WrongPassword_Tampered_ReparsePoint()
    {
        var (plainPath, protPath, _, _, _, _, _) = CreateRichV14Fixtures("precond");
        var policy = PolicyIn("precond-backups");
        var plainHash = Sha(plainPath);
        var protHash = Sha(protPath);

        // 1. Simulated disk full
        InPlaceMigration.FreeSpaceProbe.Value = _ => 1024;
        var assessFull = InPlaceMigration.Assess(plainPath, policy);
        Assert.IsFalse(assessFull.CanMigrateInPlace);
        Assert.IsTrue(assessFull.CanFallbackToCopy);
        Assert.AreEqual(DocumentError.WriteFailed, Assert.ThrowsException<DocumentException>(() => InPlaceMigration.MigratePlainInPlace(plainPath, policy)).Error);
        Assert.AreEqual(plainHash, Sha(plainPath));
        InPlaceMigration.FreeSpaceProbe.Value = null;

        // 2. ReadOnly file -> in-place blocked, copy fallback available
        File.SetAttributes(plainPath, File.GetAttributes(plainPath) | FileAttributes.ReadOnly);
        try
        {
            var assessRo = InPlaceMigration.Assess(plainPath, policy);
            Assert.IsFalse(assessRo.CanMigrateInPlace);
            Assert.IsTrue(assessRo.CanFallbackToCopy);
            Assert.AreEqual(DocumentError.AccessDenied, Assert.ThrowsException<DocumentException>(() => InPlaceMigration.MigratePlainInPlace(plainPath, policy)).Error);
            Assert.AreEqual(plainHash, Sha(plainPath));
        }
        finally
        {
            File.SetAttributes(plainPath, File.GetAttributes(plainPath) & ~FileAttributes.ReadOnly);
        }

        // 3. Concurrent reader holding lock
        using (var concurrent = new FileStream(plainPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            var assessLocked = InPlaceMigration.Assess(plainPath, policy);
            Assert.IsFalse(assessLocked.CanMigrateInPlace);
            Assert.ThrowsException<DocumentException>(() => InPlaceMigration.MigratePlainInPlace(plainPath, policy));
            Assert.AreEqual(plainHash, Sha(plainPath));
        }

        // 4. Wrong password & tampered protected ciphertext
        Assert.AreEqual(DocumentError.AuthenticationFailed, Assert.ThrowsException<DocumentException>(() => InPlaceMigration.MigrateProtectedInPlace(protPath, Pw2, policy)).Error);
        Assert.AreEqual(protHash, Sha(protPath));
        var tamperedProt = FileIn("tampered-prot.moneta");
        var bytes = File.ReadAllBytes(protPath);
        bytes[^1] ^= 0xFF;
        File.WriteAllBytes(tamperedProt, bytes);
        Assert.AreEqual(DocumentError.AuthenticationFailed, Assert.ThrowsException<DocumentException>(() => InPlaceMigration.MigrateProtectedInPlace(tamperedProt, Pw1, policy)).Error);
        CollectionAssert.AreEqual(bytes, File.ReadAllBytes(tamperedProt));

        // 5. External concurrent modification detected right before swap -> aborts cleanly without overwriting!
        var extPath = FileIn("ext-edit.moneta");
        File.Copy(plainPath, extPath);
        InPlaceMigration.MigrationProbe.Value = phase =>
        {
            if (phase == "before-swap")
            {
                // Modify a harmless byte in DB via SQLite right before swap check.
                using var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = extPath, Pooling = false }.ToString());
                c.Open();
                using var cmd = c.CreateCommand();
                cmd.CommandText = "UPDATE Document SET name='Modifié en externe'; PRAGMA journal_mode=DELETE;";
                cmd.ExecuteNonQuery();
            }
        };
        Assert.AreEqual(DocumentError.VerificationFailed, Assert.ThrowsException<DocumentException>(() => InPlaceMigration.MigratePlainInPlace(extPath, policy)).Error);
        InPlaceMigration.MigrationProbe.Value = null;
        using (var checkExt = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = extPath, Pooling = false }.ToString()))
        {
            checkExt.Open();
            using var cmd = checkExt.CreateCommand();
            cmd.CommandText = "SELECT name FROM Document;";
            Assert.AreEqual("Modifié en externe", cmd.ExecuteScalar());
        }

        // 6. File.Replace fallback via ReplaceFileOverride returning false -> safe two-step File.Move succeeds!
        var fallbackPath = FileIn("replace-fallback.moneta");
        File.Copy(plainPath, fallbackPath);
        InPlaceMigration.ReplaceFileOverride.Value = (_, _, _) => false;
        using (var fb = InPlaceMigration.MigratePlainInPlace(fallbackPath, policy).OpenedDocument)
            Assert.AreEqual(15, fb.Snapshot.SchemaVersion);
        InPlaceMigration.ReplaceFileOverride.Value = null;

        // 7. ReparsePoint (NTFS directory junction) rejected cleanly!
        var realSub = Directory.CreateDirectory(FileIn("real-sub")).FullName;
        var insideReal = Path.Combine(realSub, "target.moneta");
        File.Copy(plainPath, insideReal);
        var junctionDir = FileIn("junction-sub");
        if (TryCreateDirectoryJunction(junctionDir, realSub))
        {
            try
            {
                var viaJunction = Path.Combine(junctionDir, "target.moneta");
                Assert.AreEqual(DocumentError.AccessDenied, Assert.ThrowsException<DocumentException>(() => InPlaceMigration.Assess(viaJunction, policy)).Error);
            }
            finally
            {
                if (Directory.Exists(junctionDir))
                    Directory.Delete(junctionDir, recursive: false);
            }
        }
    }

    private static bool TryCreateDirectoryJunction(string junctionPath, string targetDir)
    {
        if (!OperatingSystem.IsWindows()) return false;
        try
        {
            var psi = new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{junctionPath}\" \"{targetDir}\"")
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
            };
            using var p = Process.Start(psi)!;
            p.WaitForExit(5000);
            return p.ExitCode == 0 && Directory.Exists(junctionPath);
        }
        catch { return false; }
    }

    // =========================================================================
    // 4. 30-day + independent new-format backup retention policy (controllable clock)
    // =========================================================================

    [TestMethod]
    public void PreMigrationRetention_PlainAndProtected_EnforcesBothConditionsAndExplicitDeletionOnly()
    {
        var (plainPath, protPath, _, _, _, _, _) = CreateRichV14Fixtures("ret");
        var policy = PolicyIn("ret-backups", keep: 1);
        var t0 = new DateTimeOffset(2026, 7, 1, 12, 0, 0, TimeSpan.Zero);
        var clock = new FakeClock(t0);
        var lib = new BackupLibrary(clock);

        // --- PLAIN ---
        var plainRes = InPlaceMigration.MigratePlainInPlace(plainPath, policy, clock: clock);
        using (var plain = plainRes.OpenedDocument)
        {
            var migId = plainRes.MigrationId;
            // Day 0 + create independent verified v15 backup -> still NOT eligible (< 30 days).
            var v15Backup = lib.Run(policy, BackupKind.Manual, plainPath, plain.Snapshot).Published!;
            var list0 = lib.ListPlainPreMigrationBackups(policy, plain.Snapshot, plainPath, t0);
            Assert.AreEqual(1, list0.Count);
            Assert.IsFalse(list0[0].Retention!.HasMinimumAgeMet);
            Assert.IsTrue(list0[0].Retention!.HasIndependentVerifiedNewFormatBackup);
            Assert.IsFalse(list0[0].Retention!.IsEligibleForExplicitDeletion);
            Assert.ThrowsException<DocumentException>(() => lib.DeletePlainPreMigrationBackup(policy, plain.Snapshot, plainPath, migId, true, t0));

            // Ordinary backup rotation (VersionsToKeep = 1, 4 new backups) NEVER deletes pre-migration backup!
            for (int i = 1; i <= 4; i++)
            {
                clock.UtcNow = t0.AddDays(i);
                _ = lib.Run(policy, BackupKind.Manual, plainPath, plain.Snapshot);
            }
            Assert.IsTrue(File.Exists(plainRes.PreMigrationBackup.ArchivePath));

            // Day 29 23:59 -> still NOT eligible!
            clock.UtcNow = t0.AddDays(30).AddMinutes(-1);
            Assert.IsFalse(lib.ListPlainPreMigrationBackups(policy, plain.Snapshot, plainPath, t0)[0].Retention!.IsEligibleForExplicitDeletion);

            // Backward clock jump (before creation) -> NOT eligible!
            clock.UtcNow = t0.AddDays(-5);
            Assert.IsFalse(lib.ListPlainPreMigrationBackups(policy, plain.Snapshot, plainPath, t0)[0].Retention!.HasMinimumAgeMet);

            // Day 31, but corrupt the only v15 backup -> NOT eligible (live verification catches corruption!).
            clock.UtcNow = t0.AddDays(31);
            var latestDir = lib.History(policy, plain.Snapshot).Single().DirectoryPath;
            var latestArchive = Path.Combine(latestDir, "dossier.moneta");
            var savedGoodBytes = File.ReadAllBytes(latestArchive);
            File.AppendAllText(latestArchive, "corrupt");
            var listCorrupt = lib.ListPlainPreMigrationBackups(policy, plain.Snapshot, plainPath, t0);
            Assert.IsTrue(listCorrupt[0].Retention!.HasMinimumAgeMet);
            Assert.IsFalse(listCorrupt[0].Retention!.HasIndependentVerifiedNewFormatBackup);
            Assert.IsFalse(listCorrupt[0].Retention!.IsEligibleForExplicitDeletion);
            Assert.ThrowsException<DocumentException>(() => lib.DeletePlainPreMigrationBackup(policy, plain.Snapshot, plainPath, migId, true, t0));
            // Restore good v15 backup bytes.
            File.WriteAllBytes(latestArchive, savedGoodBytes);

            // Tamper resistance: even if pre-migration.json CreatedUtc is backdated 60 days,
            // a recent dbMigrationAppliedUtc (day 20) prevents premature deletion at day 31!
            Assert.IsFalse(lib.ListPlainPreMigrationBackups(policy, plain.Snapshot, plainPath, t0.AddDays(20))[0].Retention!.HasMinimumAgeMet);

            // Day 31 + valid v15 backup + userConfirmed: false -> REFUSED!
            Assert.ThrowsException<DocumentException>(() => lib.DeletePlainPreMigrationBackup(policy, plain.Snapshot, plainPath, migId, userConfirmed: false, t0));

            // Day 31 + valid v15 backup + userConfirmed: true -> SUCCEEDS!
            var listEligible = lib.ListPlainPreMigrationBackups(policy, plain.Snapshot, plainPath, t0);
            Assert.IsTrue(listEligible[0].Retention!.IsEligibleForExplicitDeletion);
            lib.DeletePlainPreMigrationBackup(policy, plain.Snapshot, plainPath, migId, userConfirmed: true, t0);
            Assert.IsFalse(Directory.Exists(plainRes.PreMigrationBackup.DirectoryPath));
        }

        // --- PROTECTED ---
        clock.UtcNow = t0;
        var protRes = InPlaceMigration.MigrateProtectedInPlace(protPath, Pw1, policy, clock: clock);
        using (var prot = protRes.OpenedDocument)
        {
            var migId = protRes.MigrationId;
            // Day 35 with NO v15 backup -> NOT eligible!
            clock.UtcNow = t0.AddDays(35);
            var listNoBk = lib.ListProtectedPreMigrationBackups(policy, prot, t0);
            Assert.IsTrue(listNoBk[0].Retention!.HasMinimumAgeMet);
            Assert.IsFalse(listNoBk[0].Retention!.HasIndependentVerifiedNewFormatBackup);
            Assert.IsFalse(listNoBk[0].Retention!.IsEligibleForExplicitDeletion);
            Assert.ThrowsException<DocumentException>(() => lib.DeleteProtectedPreMigrationBackup(policy, prot, migId, true, t0));

            // Create verified independent protected v15 backup -> NOW eligible!
            var pub = lib.RunProtected(policy, BackupKind.Manual, prot).Published;
            Assert.IsNotNull(pub);
            var listOk = lib.ListProtectedPreMigrationBackups(policy, prot, t0);
            Assert.IsTrue(listOk[0].Retention!.IsEligibleForExplicitDeletion);
            lib.DeleteProtectedPreMigrationBackup(policy, prot, migId, userConfirmed: true, t0);
            Assert.IsFalse(Directory.Exists(protRes.PreMigrationBackup.DirectoryPath));
        }
    }

    [TestMethod]
    public void PreMigrationRetention_MissingCorruptInvalidMetadataAndUnknownFiles_PreservedConservatively()
    {
        var (plainPath, _, _, _, _, _, _) = CreateRichV14Fixtures("pm-edge");
        var policy = PolicyIn("pm-edge-backups");
        var t0 = new DateTimeOffset(2026, 7, 1, 12, 0, 0, TimeSpan.Zero);
        var clock = new FakeClock(t0);
        var lib = new BackupLibrary(clock);
        var res = InPlaceMigration.MigratePlainInPlace(plainPath, policy, clock: clock);
        using var plain = res.OpenedDocument;
        clock.UtcNow = t0.AddDays(40);
        _ = lib.Run(policy, BackupKind.Manual, plainPath, plain.Snapshot);

        // Unknown user file in pre-migration directory -> explicit delete REFUSED!
        var extraUserFile = Path.Combine(res.PreMigrationBackup.DirectoryPath, "note-perso.txt");
        File.WriteAllText(extraUserFile, "ne pas supprimer");
        Assert.ThrowsException<DocumentException>(() => lib.DeletePlainPreMigrationBackup(policy, plain.Snapshot, plainPath, res.MigrationId, true, t0));
        Assert.IsTrue(File.Exists(extraUserFile));
        File.Delete(extraUserFile);

        // Corrupt archive -> reported CorruptOrModified, preserved, not deletable!
        var savedArchive = File.ReadAllBytes(res.PreMigrationBackup.ArchivePath);
        File.AppendAllText(res.PreMigrationBackup.ArchivePath, "x");
        var corruptEntry = lib.ListPlainPreMigrationBackups(policy, plain.Snapshot, plainPath, t0).Single();
        Assert.AreEqual(PreMigrationIntegrityStatus.CorruptOrModified, corruptEntry.Integrity);
        Assert.IsFalse(corruptEntry.Retention!.IsEligibleForExplicitDeletion);
        Assert.ThrowsException<DocumentException>(() => lib.DeletePlainPreMigrationBackup(policy, plain.Snapshot, plainPath, res.MigrationId, true, t0));

        // Moved/missing archive -> reported MissingArchive, preserved!
        File.Delete(res.PreMigrationBackup.ArchivePath);
        var missingEntry = lib.ListPlainPreMigrationBackups(policy, plain.Snapshot, plainPath, t0).Single();
        Assert.AreEqual(PreMigrationIntegrityStatus.MissingArchive, missingEntry.Integrity);

        // Corrupt pre-migration.json -> reported InvalidMetadata, preserved!
        File.WriteAllBytes(res.PreMigrationBackup.ArchivePath, savedArchive);
        File.WriteAllText(res.PreMigrationBackup.MetadataPath, "{ not json");
        var badMeta = lib.ListPlainPreMigrationBackups(policy, plain.Snapshot, plainPath, t0).Single();
        Assert.AreEqual(PreMigrationIntegrityStatus.InvalidMetadata, badMeta.Integrity);
        Assert.IsTrue(File.Exists(res.PreMigrationBackup.ArchivePath));
    }

    // =========================================================================
    // 5. Deterministic recovery at every interruption phase + ambiguous cases
    // =========================================================================

    [TestMethod]
    public void DeterministicRecovery_EveryInterruptionPhase_AndAmbiguousStates_NeverPicksByTimestamp()
    {
        var (seedPlain, seedProt, _, _, _, _, _) = CreateRichV14Fixtures("rec-seed");
        var policy = PolicyIn("rec-backups");

        // Test every probe phase on plain v14 migration:
        foreach (var phase in new[]
        {
            "before-backup", "during-backup", "after-backup",
            "during-migrate", "after-migrate", "before-swap",
            "during-swap", "mid-two-step-swap", "after-swap", "during-cleanup"
        })
        {
            var workPath = FileIn($"plain-phase-{phase}.moneta");
            File.Copy(seedPlain, workPath);
            var origHash = Sha(workPath);

            if (phase == "mid-two-step-swap")
                InPlaceMigration.ReplaceFileOverride.Value = (_, _, _) => false;
            InPlaceMigration.MigrationProbe.Value = p =>
            {
                if (p == phase) throw new SimulatedCrashException(phase);
            };

            if (phase == "during-cleanup")
            {
                // During-cleanup catches IOException internally; simulate throwing IOException to verify delayed cleanup recovery!
                InPlaceMigration.MigrationProbe.Value = p =>
                {
                    if (p == phase) throw new IOException("Simulated locked swap backup during cleanup");
                };
                var res = InPlaceMigration.MigratePlainInPlace(workPath, policy);
                res.OpenedDocument.Dispose();
                Assert.IsFalse(res.CleanupComplete);
                var rep = MigrationRecovery.Inspect(workPath);
                Assert.AreEqual(RecoveryStatus.FinalizableCleanup, rep.Status);
                var exec = MigrationRecovery.Execute(workPath, RecoveryActionKind.FinalizeMigratedFile);
                Assert.IsTrue(exec.Succeeded);
                Assert.AreEqual(RecoveryStatus.None, MigrationRecovery.Inspect(workPath).Status);
                using var reopened = MonetaFile.Open(workPath);
                Assert.AreEqual(15, reopened.Snapshot.SchemaVersion);
            }
            else
            {
                Assert.ThrowsException<DocumentException>(() => InPlaceMigration.MigratePlainInPlace(workPath, policy));
                InPlaceMigration.MigrationProbe.Value = null;
                InPlaceMigration.ReplaceFileOverride.Value = null;

                var rep = MigrationRecovery.Inspect(workPath);
                if (phase is "before-backup" or "during-backup" or "after-backup" or "during-migrate" or "after-migrate" or "before-swap")
                {
                    // Clean failure before swap auto-cleaned temp & left original 100% intact.
                    Assert.AreEqual(RecoveryStatus.None, rep.Status, $"Phase {phase} should leave clean untouched original.");
                    Assert.AreEqual(origHash, Sha(workPath));
                }
                else if (phase == "during-swap")
                {
                    // Crashed right after writing Swapping journal, before File.Replace moved target.
                    Assert.AreEqual(RecoveryStatus.InterruptedBeforeSwapWithVerifiedTemp, rep.Status);
                    Assert.AreEqual(RecoveryActionKind.KeepOriginalAndCleanTemp, rep.RecommendedAction);
                    var exec = MigrationRecovery.Execute(workPath, rep.RecommendedAction);
                    Assert.IsTrue(exec.Succeeded);
                    Assert.AreEqual(origHash, Sha(workPath));
                    Assert.AreEqual(RecoveryStatus.None, MigrationRecovery.Inspect(workPath).Status);
                }
                else if (phase == "mid-two-step-swap")
                {
                    // Crashed while target was moved to .pre-swap.bak and temp had not yet moved to target!
                    Assert.AreEqual(RecoveryStatus.InterruptedDuringSwapTargetMissing, rep.Status);
                    Assert.AreEqual(RecoveryActionKind.RestoreOriginalFromSwapBackup, rep.RecommendedAction);
                    var exec = MigrationRecovery.Execute(workPath, RecoveryActionKind.RestoreOriginalFromSwapBackup);
                    Assert.IsTrue(exec.Succeeded);
                    Assert.AreEqual(origHash, Sha(workPath));
                    Assert.AreEqual(RecoveryStatus.None, MigrationRecovery.Inspect(workPath).Status);
                }
                else if (phase == "after-swap")
                {
                    Assert.AreEqual(RecoveryStatus.FinalizableAfterSwap, rep.Status);
                    Assert.AreEqual(RecoveryActionKind.FinalizeMigratedFile, rep.RecommendedAction);
                    Assert.IsTrue(rep.AvailableActions.Contains(RecoveryActionKind.RollbackToOriginal));
                    // Test FinalizeMigratedFile cleanly verifies v15 and cleans swap backup!
                    var exec = MigrationRecovery.Execute(workPath, RecoveryActionKind.FinalizeMigratedFile);
                    Assert.IsTrue(exec.Succeeded);
                    Assert.AreEqual(RecoveryStatus.None, MigrationRecovery.Inspect(workPath).Status);
                    using var reopened = MonetaFile.Open(workPath);
                    Assert.AreEqual(15, reopened.Snapshot.SchemaVersion);
                }
            }
            InPlaceMigration.MigrationProbe.Value = null;
            InPlaceMigration.ReplaceFileOverride.Value = null;
        }

        // Protected RollbackToOriginal after swap + verifying protected pre-migration backup intact.
        var protWork = FileIn("prot-rollback.moneta");
        File.Copy(seedProt, protWork);
        var protOrigHash = Sha(protWork);
        InPlaceMigration.MigrationProbe.Value = p => { if (p == "after-swap") throw new SimulatedCrashException(p); };
        Assert.ThrowsException<DocumentException>(() => InPlaceMigration.MigrateProtectedInPlace(protWork, Pw1, policy));
        InPlaceMigration.MigrationProbe.Value = null;
        var protRep = MigrationRecovery.Inspect(protWork);
        Assert.AreEqual(RecoveryStatus.FinalizableAfterSwap, protRep.Status);
        var rb = MigrationRecovery.Execute(protWork, RecoveryActionKind.RollbackToOriginal);
        Assert.IsTrue(rb.Succeeded);
        Assert.AreEqual(protOrigHash, Sha(protWork));
        Assert.AreEqual(RecoveryStatus.None, MigrationRecovery.Inspect(protWork).Status);

        // Corrupt journal -> preserves all files!
        var corruptTarget = FileIn("corrupt-j.moneta");
        File.Copy(seedPlain, corruptTarget);
        File.WriteAllText(MigrationRecovery.JournalPathFor(corruptTarget), "{ broken");
        var repCorrupt = MigrationRecovery.Inspect(corruptTarget);
        Assert.AreEqual(RecoveryStatus.CorruptJournal, repCorrupt.Status);
        Assert.AreEqual(RecoveryActionKind.PreserveAllForManualInspection, repCorrupt.RecommendedAction);

        // Ambiguous multi-file state (orphaned .pre-swap.bak with deliberately newer timestamp!) -> NEVER picks by mtime!
        var ambigTarget = FileIn("ambig.moneta");
        File.Copy(seedPlain, ambigTarget);
        var orphanBak = Path.Combine(_dir, $".ambig.moneta.{Guid.NewGuid():N}.pre-swap.bak");
        File.Copy(seedPlain, orphanBak);
        File.SetLastWriteTimeUtc(orphanBak, DateTime.UtcNow.AddYears(2)); // Artificially newer!
        var repAmbig = MigrationRecovery.Inspect(ambigTarget);
        Assert.AreEqual(RecoveryStatus.Ambiguous, repAmbig.Status);
        Assert.AreEqual(RecoveryActionKind.PreserveAllForManualInspection, repAmbig.RecommendedAction);
        Assert.IsTrue(File.Exists(ambigTarget) && File.Exists(orphanBak));

        // CopyArtifactToNewFile copies selected artifact cleanly without touching originals.
        var exported = FileIn("ambig-export.moneta");
        var copyRes = MigrationRecovery.Execute(ambigTarget, RecoveryActionKind.CopyArtifactToNewFile,
            artifactSourcePath: orphanBak, copyDestinationPath: exported);
        Assert.IsTrue(copyRes.Succeeded);
        Assert.AreEqual(Sha(orphanBak), Sha(exported));
        Assert.IsTrue(File.Exists(ambigTarget) && File.Exists(orphanBak));

        // Protected file with stray -wal -> ProtectedWithStrayCompanions, never auto-deleted!
        var strayProt = FileIn("stray-prot.moneta");
        File.Copy(seedProt, strayProt);
        File.WriteAllBytes(strayProt + "-wal", [1, 2, 3, 4]);
        var repStray = MigrationRecovery.Inspect(strayProt);
        Assert.AreEqual(RecoveryStatus.ProtectedWithStrayCompanions, repStray.Status);
        Assert.IsTrue(File.Exists(strayProt + "-wal"));
    }

    // =========================================================================
    // 6. Financial accuracy: Reverse split inter-lots & Declared exchange rate
    // =========================================================================

    [TestMethod]
    public void ReverseSplitInterLots_FifoAndWeightedAverage_ConservesTotalBasisAndSupportsCashInLieu()
    {
        var stock = new InvestmentAsset(Guid.NewGuid(), "Action Consolidée", "CON", InvestmentAssetKind.Stock, "EUR", 0);

        // Case 1: 2 FIFO lots of 1 share each (cost 100 + 120 = 220 EUR) -> 1:2 reverse split -> 1 share, exact 220 EUR basis!
        var pFifo = new InvestmentPortfolio(Guid.NewGuid(), "FIFO", "EUR", InvestmentCostMethod.Fifo, true);
        var pAvg = new InvestmentPortfolio(Guid.NewGuid(), "AVG", "EUR", InvestmentCostMethod.WeightedAverage, true);
        InvestmentTrade Buy(int seq, InvestmentPortfolio p, decimal qty, decimal price) =>
            new(Guid.NewGuid(), seq, p.Id, Day.AddDays(seq), InvestmentKind.Buy, stock.Id, qty, price, qty * price, 0m, "EUR", 1m, 1m);

        var t1 = Buy(1, pFifo, 1m, 100m);
        var t2 = Buy(2, pFifo, 1m, 120m);
        var rev12 = new InvestmentTrade(Guid.NewGuid(), 3, pFifo.Id, Day.AddDays(3), InvestmentKind.Split, stock.Id, SplitNumerator: 1, SplitDenominator: 2);
        var sell1 = new InvestmentTrade(Guid.NewGuid(), 4, pFifo.Id, Day.AddDays(4), InvestmentKind.Sell, stock.Id, 1m, 250m, 250m, 0m, "EUR", 1m, 1m);

        var doc1 = FinancialDocument.New("RS-2x1") with { Investments = new([pFifo], [stock], [t1, t2, rev12, sell1], []) };
        var eng1 = new InvestmentEngine(doc1);
        eng1.ValidateHistory();
        var snaps1 = eng1.History([Day.AddDays(3), Day.AddDays(4)]);
        Assert.AreEqual(1m, snaps1[0].Positions.Single().Quantity);
        Assert.AreEqual(220m, snaps1[0].Positions.Single().Cost);
        Assert.AreEqual(30m, snaps1[1].Activity[pFifo.Id].Realized);

        // Case 2: 3+3 shares -> 1:2 reverse split -> 3 shares across FIFO lots (lot1=3@100=300, lot2=3@200=600 -> total 900)
        // Selling 1 share consumes lot1 whole (200); selling 2nd share consumes bridge lot (100 from lot1 + 200 from lot2 = 300); 3rd share consumes lot2 whole (400)! Total = 900!
        var m1 = Buy(1, pFifo, 3m, 100m);
        var m2 = Buy(2, pFifo, 3m, 200m);
        var mSplit = new InvestmentTrade(Guid.NewGuid(), 3, pFifo.Id, Day.AddDays(3), InvestmentKind.Split, stock.Id, SplitNumerator: 1, SplitDenominator: 2);
        var mSell1 = new InvestmentTrade(Guid.NewGuid(), 4, pFifo.Id, Day.AddDays(4), InvestmentKind.Sell, stock.Id, 1m, 300m, 300m, 0m, "EUR", 1m, 1m);
        var mSell2 = new InvestmentTrade(Guid.NewGuid(), 5, pFifo.Id, Day.AddDays(5), InvestmentKind.Sell, stock.Id, 1m, 350m, 350m, 0m, "EUR", 1m, 1m);
        var mSell3 = new InvestmentTrade(Guid.NewGuid(), 6, pFifo.Id, Day.AddDays(6), InvestmentKind.Sell, stock.Id, 1m, 450m, 450m, 0m, "EUR", 1m, 1m);

        var doc2 = FinancialDocument.New("RS-3+3") with { Investments = new([pFifo], [stock], [m1, m2, mSplit, mSell1, mSell2, mSell3], []) };
        var snaps2 = new InvestmentEngine(doc2).History([Day.AddDays(3), Day.AddDays(4), Day.AddDays(5), Day.AddDays(6)]);
        Assert.AreEqual(3m, snaps2[0].Positions.Single().Quantity);
        Assert.AreEqual(900m, snaps2[0].Positions.Single().Cost);
        // After sell 1 (cost 200, proceeds 300 => realized 100, remaining basis 700):
        Assert.AreEqual(100m, snaps2[1].Activity[pFifo.Id].Realized);
        Assert.AreEqual(700m, snaps2[1].Positions.Single().Cost);
        // After sell 2 (bridge lot cost 300, proceeds 350 => cumulative realized 150, remaining basis 400):
        Assert.AreEqual(150m, snaps2[2].Activity[pFifo.Id].Realized);
        Assert.AreEqual(400m, snaps2[2].Positions.Single().Cost);
        // After sell 3 (last lot cost 400, proceeds 450 => cumulative realized 200 = 1100 - 900 exact!):
        Assert.AreEqual(200m, snaps2[3].Activity[pFifo.Id].Realized);
        Assert.AreEqual(0, snaps2[3].Positions.Count);

        // Case 3: 3-lot 1:3 reverse split (1@10 + 1@20 + 1@30 = 60 -> 1 share, basis 60)
        var r1 = Buy(1, pFifo, 1m, 10m);
        var r2 = Buy(2, pFifo, 1m, 20m);
        var r3 = Buy(3, pFifo, 1m, 30m);
        var rev13 = new InvestmentTrade(Guid.NewGuid(), 4, pFifo.Id, Day.AddDays(4), InvestmentKind.Split, stock.Id, SplitNumerator: 1, SplitDenominator: 3);
        var doc3 = FinancialDocument.New("RS-1to3") with { Investments = new([pFifo], [stock], [r1, r2, r3, rev13], []) };
        var pos3 = new InvestmentEngine(doc3).History([Day.AddDays(4)])[0].Positions.Single();
        Assert.AreEqual(1m, pos3.Quantity);
        Assert.AreEqual(60m, pos3.Cost);

        // Case 4: Cash-in-lieu settlement (5 shares: 2@100 + 3@120 = 560 EUR -> 1:2 reverse split -> 2 shares + 0.5 cash-in-lieu for 115 EUR, fee 5 EUR)
        // FIFO disposes oldest 1 pre-split share (cost 100) -> realized = 115 - 5 - 100 = +10, remaining basis = 460 (2 shares)!
        // WeightedAverage disposes 1/5 of 560 = 112 -> realized = 115 - 5 - 112 = -2, remaining basis = 448 (2 shares)!
        var cF1 = Buy(1, pFifo, 2m, 100m);
        var cF2 = Buy(2, pFifo, 3m, 120m);
        var cilFifo = new InvestmentTrade(Guid.NewGuid(), 3, pFifo.Id, Day.AddDays(3), InvestmentKind.Split, stock.Id,
            Gross: 115m, Fee: 5m, SettlementCode: "EUR", ReferencePerSettlement: 1m, SplitNumerator: 1, SplitDenominator: 2);
        var docCilFifo = FinancialDocument.New("CIL-FIFO") with { Investments = new([pFifo], [stock], [cF1, cF2, cilFifo], []) };
        var resFifo = new InvestmentEngine(docCilFifo).History([Day.AddDays(3)])[0];
        Assert.AreEqual(2m, resFifo.Positions.Single().Quantity);
        Assert.AreEqual(460m, resFifo.Positions.Single().Cost);
        Assert.AreEqual(10m, resFifo.Activity[pFifo.Id].Realized);
        Assert.AreEqual(5m, resFifo.Activity[pFifo.Id].Fees);

        var cA1 = Buy(1, pAvg, 2m, 100m);
        var cA2 = Buy(2, pAvg, 3m, 120m);
        var cilAvg = new InvestmentTrade(Guid.NewGuid(), 3, pAvg.Id, Day.AddDays(3), InvestmentKind.Split, stock.Id,
            Gross: 115m, Fee: 5m, SettlementCode: "EUR", ReferencePerSettlement: 1m, SplitNumerator: 1, SplitDenominator: 2);
        var docCilAvg = FinancialDocument.New("CIL-AVG") with { Investments = new([pAvg], [stock], [cA1, cA2, cilAvg], []) };
        var resAvg = new InvestmentEngine(docCilAvg).History([Day.AddDays(3)])[0];
        Assert.AreEqual(2m, resAvg.Positions.Single().Quantity);
        Assert.AreEqual(448m, resAvg.Positions.Single().Cost);
        Assert.AreEqual(-2m, resAvg.Activity[pAvg.Id].Realized);

        // Uncompensated fractional remainder (5 shares 1:2 with Gross=0) MUST be rejected!
        var badNoCil = cilFifo with { Gross = 0m, Fee = 0m, SettlementCode = null, ReferencePerSettlement = null };
        Assert.ThrowsException<ArgumentException>(() => new InvestmentEngine(
            FinancialDocument.New("Bad-NoCil") with { Investments = new([pFifo], [stock], [cF1, cF2, badNoCil], []) }).ValidateHistory());

        // Unnecessary cash-in-lieu (4 shares 1:2 with Gross > 0) MUST be rejected!
        var cExact = Buy(1, pFifo, 4m, 100m);
        Assert.ThrowsException<ArgumentException>(() => new InvestmentEngine(
            FinancialDocument.New("Bad-ExtraCil") with { Investments = new([pFifo], [stock], [cExact, cilFifo], []) }).ValidateHistory());

        // Persist cash-in-lieu split with linked bank ledger entry to SQLite v15 and confirm capital=1 & round-trip!
        var cilPath = FileIn("cil-v15.moneta");
        using (var ws = new DocumentWorkspace())
        {
            ws.New("CIL Storage");
            var bank = ws.Model!.AddAccount("Espèces PEA", Eur, null, 1000m, null);
            ws.Model.SelectedAccount = bank;
            var bankCredit = ws.Model.AddTransaction(new TransactionDraft(Day.AddDays(3), 110m, TransactionDirection.Credit, "Rompus reverse split"));
            var linkedCil = cilFifo with { LedgerId = bankCredit.Id };
            ws.Model.StageInvestments(new InvestmentBook([pFifo], [stock], [cF1, cF2, linkedCil], []));
            ws.Save(cilPath);
        }
        using (var reopened = MonetaFile.Open(cilPath))
        {
            var split = reopened.Snapshot.Investments.Trades.Single(t => t.Kind == InvestmentKind.Split);
            Assert.AreEqual(115m, split.Gross);
            Assert.AreEqual(5m, split.Fee);
            Assert.IsNotNull(split.LedgerId);
            using var cmd = reopened.Connection.CreateCommand();
            cmd.CommandText = "SELECT capital FROM InvestmentTrades WHERE id=$id;";
            cmd.Parameters.AddWithValue("$id", split.Id.ToString("D"));
            Assert.AreEqual(1L, Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture));
        }
    }

    [TestMethod]
    public void DeclaredExchangeRate_PersistsDistinctFromEffectiveRate_PreservesHistoricalV14Transfers()
    {
        var path = FileIn("declared-fx.moneta");
        Guid transferId;

        using (var ws = new DocumentWorkspace())
        {
            ws.New("Taux Déclaré");
            var m = ws.Model!;
            var eur = m.AddAccount("EUR", Eur, null, 1000m, null);
            var bynCur = m.CurrencyRegistry.Get("BYN");
            var usd = m.AddAccount("BYN", bynCur, null, 100m, null);
            var feeAcc = m.AddAccount("Frais EUR", Eur, null, 50m, null);

            // 33.33 EUR * 1.0875 = 36.246375 BYN -> rounded credit = 36.25 BYN; rounding diff = +0.003625 BYN!
            var credited = RateConverter.ConvertManual(33.33m, bynCur, 1.0875m);
            Assert.AreEqual(36.25m, credited);
            var roundingDiff = TransferRules.ComputeRoundingDifference(33.33m, credited, 1.0875m);
            Assert.AreEqual(0.003625m, roundingDiff);

            var details = m.CreateTransfer(new TransferDraft(
                eur.Account.Id, usd.Account.Id, Day, 33.33m, credited,
                "Virement taux déclaré", "Notes", Day, "Taux manuel",
                FeeAccountId: feeAcc.Account.Id, FeeAmount: 2.50m, DeclaredRate: 1.087500m));
            transferId = details.Value.Id;
            Assert.AreEqual(1.0875m, details.Value.DeclaredRate);

            // Same-currency transfer with DeclaredRate MUST be rejected.
            var eur2 = m.AddAccount("EUR 2", Eur, null, 100m, null);
            Assert.ThrowsException<ArgumentException>(() => m.CreateTransfer(new TransferDraft(
                eur.Account.Id, eur2.Account.Id, Day, 10m, 10m, "Bad", "", DeclaredRate: 1m)));
            // Non-positive DeclaredRate MUST be rejected.
            Assert.ThrowsException<ArgumentException>(() => m.CreateTransfer(new TransferDraft(
                eur.Account.Id, usd.Account.Id, Day, 10m, 11m, "BadNeg", "", Day, "Manual", DeclaredRate: -1.1m)));

            ws.Save(path);
        }

        // Reopen, backup, restore, protect & unprotect -> DeclaredRate preserved exactly!
        using (var reopened = MonetaFile.Open(path))
        {
            var t = reopened.ReadTransfer(transferId)!;
            Assert.AreEqual(1.0875m, t.Value.DeclaredRate);
            Assert.AreEqual(33.33m, t.Debit.Amount);
            Assert.AreEqual(36.25m, t.Credit.Amount);
            Assert.AreEqual(2.50m, t.Fee!.Amount);

            var bk = FileIn("declared-fx-bk.moneta");
            MonetaBackup.Create(reopened, bk);
            var restored = FileIn("declared-fx-restored.moneta");
            using var r = MonetaBackup.Restore(bk, restored);
            Assert.AreEqual(1.0875m, r.ReadTransfer(transferId)!.Value.DeclaredRate);
        }
        var prot = FileIn("declared-fx-prot.moneta");
        using (var p = MonetaFile.ProtectCopy(path, prot, Pw1))
            Assert.AreEqual(1.0875m, p.ReadTransfer(transferId)!.Value.DeclaredRate);

        // Historical v14 transfer migrates cleanly with DeclaredRate == null and ZERO retroactive recalculation!
        var (v14Plain, _, _, _, _, _, _) = CreateRichV14Fixtures("hist-fx");
        using (var mig = InPlaceMigration.MigratePlainInPlace(v14Plain, PolicyIn("hist-fx-bk")).OpenedDocument)
        {
            Assert.AreEqual(1L, mig.Snapshot.TransferCount);
            using var cmd = mig.Connection.CreateCommand();
            cmd.CommandText = "SELECT transfer_id, declared_rate FROM Transfers;";
            using var reader = cmd.ExecuteReader();
            Assert.IsTrue(reader.Read());
            var id = Guid.Parse(reader.GetString(0));
            Assert.IsTrue(reader.IsDBNull(1), "Historical v14 transfer must keep declared_rate = NULL.");
            var details = mig.ReadTransfer(id)!;
            Assert.IsNull(details.Value.DeclaredRate);
            Assert.AreEqual(100m, details.Debit.Amount);
            Assert.AreEqual(108.50m, details.Credit.Amount);
            Assert.AreEqual(1.50m, details.Fee!.Amount);
        }
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Moneta.slnx")))
            dir = dir.Parent;
        return dir?.FullName ?? Directory.GetCurrentDirectory();
    }
}
