using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moneta.App;
using Moneta.Core;
using Moneta.Core.Presentation;
using Moneta.Infrastructure.Storage;

namespace Moneta.Tests;

[TestClass]
public sealed class Mission44AuditTests
{
    private static readonly Currency Eur = new CurrencyRegistry().Get("EUR");
    private static readonly Currency Jpy = new("JPY", "Yen", 0);
    private static readonly Currency Kwd = new("KWD", "Dinar", 3);
    private static readonly char[] Password1 = "Moneta-M44-Audit-Alpha-98765!".ToCharArray();
    private static readonly char[] Password2 = "Moneta-M44-Audit-Bravo-54321!".ToCharArray();

    private string _dir = null!;
    private string PathOf(string name) => Path.Combine(_dir, name + ".moneta");

    [TestInitialize]
    public void Init() => _dir = Path.Combine(Path.GetTempPath(), "Moneta-m44-tests", Guid.NewGuid().ToString("N"));

    [TestCleanup]
    public void Cleanup()
    {
        if (Directory.Exists(_dir))
            try { Directory.Delete(_dir, true); } catch { }
    }

    // ---- 1. Bounded generative / mutation fuzzing of ProtectedEnvelope header & body ----

    [TestMethod]
    public void ProtectedEnvelopeInspectAndReadSurviveBoundedMutationFuzzing()
    {
        Directory.CreateDirectory(_dir);
        var path = PathOf("valid");
        using (MonetaFile.CreateProtected(path, FinancialDocument.New("Fuzz"), Password1)) { }
        var baseline = File.ReadAllBytes(path);
        var rng = new Random(440070);

        // Deterministic mutated headers: verify zero crashes, zero huge allocations, clean rejection.
        for (int i = 0; i < 250; i++)
        {
            var mutated = baseline.ToArray();
            var flips = rng.Next(1, 5);
            for (int f = 0; f < flips; f++)
            {
                var pos = rng.Next(0, Math.Min(mutated.Length, 140));
                mutated[pos] ^= (byte)rng.Next(1, 256);
            }
            var format = ProtectedEnvelope.Inspect(mutated.AsSpan(0, 120), mutated.Length);
            if (format == MonetaFormat.Invalid) continue;
            // Even if Inspect accepts a header (e.g. random salt/nonce/tag), OpenProtected must reject it cleanly.
            var mutPath = PathOf($"mut-{i}");
            File.WriteAllBytes(mutPath, mutated);
            Assert.ThrowsException<DocumentException>(() => MonetaFile.OpenProtected(mutPath, Password1));
        }

        // Excessive PBKDF2 iteration counts and claimed huge lengths must be rejected BEFORE allocation or KDF.
        foreach (var badIterations in new[] { 0, -1, 1, 100_000, 1_199_999, 1_200_001, 50_000_000, int.MaxValue })
        {
            var header = baseline[..120].ToArray();
            BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(12), badIterations);
            Assert.AreEqual(MonetaFormat.Invalid, ProtectedEnvelope.Inspect(header, baseline.Length));
        }

        // Out-of-range declared sizes (above 256 MiB + 136 or non-multiple of 512) rejected before allocation.
        var maxHeader = baseline[..120].ToArray();
        Assert.AreEqual(MonetaFormat.Protected, ProtectedEnvelope.Inspect(maxHeader, 136L + MonetaFile.MaxProtectedFileBytes));
        Assert.AreEqual(MonetaFormat.Invalid, ProtectedEnvelope.Inspect(maxHeader, 136L + MonetaFile.MaxProtectedFileBytes + 512));
        Assert.AreEqual(MonetaFormat.Invalid, ProtectedEnvelope.Inspect(maxHeader, 136L + MonetaFile.MaxProtectedFileBytes + 1));
        Assert.AreEqual(MonetaFormat.Invalid, ProtectedEnvelope.Inspect(maxHeader, 136L + 511));
        Assert.AreEqual(MonetaFormat.Invalid, ProtectedEnvelope.Inspect(maxHeader, 136L + 513));
        Assert.AreEqual(MonetaFormat.Invalid, ProtectedEnvelope.Inspect(maxHeader, 136L + 0));
    }

    // ---- 2. Auto-lock clears plaintext workspace state AND seals draft via beforeInactivityLock ----

    private sealed class FakeClock : TimeProvider
    {
        public long Ticks;
        public override long TimestampFrequency => 1;
        public override long GetTimestamp() => Ticks;
    }

    [TestMethod]
    public void InactivityLockClearsWorkspaceModelAndPendingAttachments()
    {
        Directory.CreateDirectory(_dir);
        var path = PathOf("autolock");
        LockReason? observed = null;
        using var ws = new DocumentWorkspace(() => false, null, () => TimeSpan.FromMinutes(1), r => observed = r);
        ws.NewProtected("AutoLock Doc", path, Password1);
        var acc = ws.Model!.AddAccount("Checking", Eur, "Courant", 500m, "");
        ws.Save();

        // Add unsaved transaction + staged attachment
        var tx = ws.Model!.AddTransaction(new TransactionDraft(
            new(2026, 5, 1), 15.00m, TransactionDirection.Debit, "SYNTHETIC-AUTOLOCK-LABEL", "Shop", "Food", null, "Card", "AutoLockNote"));
        ws.StageAttachmentAdd(tx.Id, "pending.pdf", Encoding.ASCII.GetBytes("%PDF-1.4 pending"));
        Assert.IsTrue(ws.HasPendingAttachments);

        // Lock via workspace (which invokes session.Lock -> HandleSessionInvalidated -> ClearViewStateAfterLock)
        ws.Lock(LockReason.Inactivity);
        Assert.AreEqual(LockReason.Inactivity, observed);
        Assert.IsTrue(ws.IsLocked);
        Assert.IsNull(ws.Model);
        Assert.IsNull(ws.SavedSnapshot);
        Assert.IsFalse(ws.HasPendingAttachments);

        // Unlock cleanly restores committed state without crashing
        ws.Unlock(Password1);
        Assert.IsFalse(ws.IsLocked);
        Assert.IsNotNull(ws.Model);
        Assert.IsNotNull(ws.SavedSnapshot);
    }

    [TestMethod]
    public void SymlinkSourceRejectedByProtectCopyWhenSupported()
    {
        Directory.CreateDirectory(_dir);
        var real = PathOf("real-plain");
        using (MonetaFile.Create(real, FinancialDocument.New("RealPlain"))) { }
        var link = PathOf("link-plain");
        try
        {
            File.CreateSymbolicLink(link, real);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Assert.Inconclusive("Symbolic link creation requires elevated privilege or Developer Mode on this host.");
            return;
        }
        Assert.ThrowsException<DocumentException>(() => MonetaFile.ProtectCopy(link, PathOf("dest-link"), Password1));
        Assert.IsFalse(File.Exists(PathOf("dest-link")));
    }

    [TestMethod]
    public void ProtectedSessionBeforeInactivityLockSealsDraftAndInvalidatesPlaintext()
    {
        Directory.CreateDirectory(_dir);
        var path = PathOf("inactivity-draft");
        var doc = FinancialDocument.New("Inactivity");
        var opened = MonetaFile.CreateProtected(path, doc, Password1);
        var clock = new FakeClock();
        var callbackInvoked = false;
        var invalidated = false;
        var draftBytes = Encoding.UTF8.GetBytes("SYNTHETIC-DRAFT-BEFORE-IDLE-LOCK");

        ProtectedSession? session = null;
        session = new ProtectedSession(
            opened,
            TimeSpan.FromSeconds(60),
            _ => invalidated = true,
            clock,
            beforeInactivityLock: _ =>
            {
                callbackInvoked = true;
                session!.StageDraft(draftBytes);
            });
        using (session)
        {
            clock.Ticks = 61;
            session.CheckInactivity();
            Assert.IsTrue(callbackInvoked);
            Assert.IsTrue(invalidated);
            Assert.IsTrue(session.Locked);
            Assert.IsTrue(session.HasDraft);

            // Unlock restores the exact sealed draft!
            session.Unlock(Password1);
            session.ReadDraft((span, _) => Assert.IsTrue(span.SequenceEqual(draftBytes)));
            session.ConfirmSavedOrDiscarded();
        }
    }

    [TestMethod]
    public void DraftExceeding64MiBIsRejectedAndPreservesPreviousStagedDraft()
    {
        Directory.CreateDirectory(_dir);
        var path = PathOf("draft-limit");
        using var ws = new DocumentWorkspace(() => false);
        ws.NewProtected("DraftLimit", path, Password1);
        ws.Model!.AddAccount("A", Eur, "A", 100m, "");
        ws.Save();

        var validDraft = ws.CaptureCurrentDraft(
            new QuickEntryDraftState("01/05/2026", "KEEP-ME", "Cat", null, "Card", "10", "Valid", false, ws.Model.SelectedAccountId),
            null, 0)!;
        ws.StageDraft(validDraft);
        Assert.IsTrue(ws.HasDraft);

        // Build an oversized DraftSnapshot (> 64 MiB UTF-8 serialized) and verify refusal preserves prior draft.
        var bigNote = new string('X', 65 * 1024 * 1024);
        var oversized = validDraft with { QuickEntry = validDraft.QuickEntry! with { Details = bigNote } };
        var ex = Assert.ThrowsException<DocumentException>(() => ws.StageDraft(oversized));
        Assert.AreEqual(DocumentError.SizeLimit, ex.Error);

        // Previous draft must still be intact!
        var readBack = ws.ReadDraft();
        Assert.IsNotNull(readBack);
        Assert.AreEqual("KEEP-ME", readBack!.QuickEntry!.Payee);

        ws.ConfirmDraftSavedOrDiscarded();
    }

    // ---- 3. Comprehensive cleartext marker sweep across all protected artifacts ----

    [TestMethod]
    public void SyntheticSensitiveMarkersNeverLeakInProtectedFilesOrBackups()
    {
        Directory.CreateDirectory(_dir);
        var markers = new[]
        {
            "M44-MKR-LABEL-918273",
            "M44-MKR-ACCT-445566",
            "M44-MKR-PAYEE-778899",
            "M44-MKR-IBAN-FR1420041010050500013M02606",
            "M44-MKR-NOTE-332211",
            "M44-MKR-ATTNAME-665544.pdf",
            "M44-MKR-ATTCONTENT-112233",
            "M44-MKR-DRAFT-990011"
        };
        var path = PathOf("leak-check");
        var backupDir = Path.Combine(_dir, "backups");
        var policy = new BackupPolicy { DirectoryPath = backupDir, Enabled = true, AfterSave = true, Daily = true, VersionsToKeep = 3 };
        var library = new BackupLibrary();

        using (var ws = new DocumentWorkspace(() => false))
        {
            ws.NewProtected(markers[1], path, Password1);
            var acc = ws.Model!.AddAccount(markers[1], Eur, "Courant", 1000m, "");
            ws.Model.EditBankCoordinates(acc.Account.Id, "Synth Holder", "Synth Bank",
                new BankCoordinates(Iban: "FR1420041010050500013M02606", BankAddress: markers[3]));
            var tx = ws.Model.AddTransaction(new TransactionDraft(
                new(2026, 6, 1), 42.50m, TransactionDirection.Debit, markers[0], markers[2], "Food", null, "Card", markers[4]));
            ws.StageAttachmentAdd(tx.Id, markers[5], Encoding.UTF8.GetBytes("%PDF-1.4 " + markers[6]));
            ws.Save();
            _ = ws.RunProtectedBackup(library, policy, BackupKind.Manual);

            // Stage a draft containing another marker, lock, unlock, change password
            ws.StageDraft(ws.CaptureCurrentDraft(
                new QuickEntryDraftState("02/06/2026", markers[7], "Food", null, "Card", "10", markers[7], false, acc.Account.Id),
                tx.Id, 0)!);
            ws.Lock(LockReason.Manual);
            AssertNoMarkersInDirectory(_dir, markers, Password1);
            ws.Unlock(Password1);
            ws.ConfirmDraftSavedOrDiscarded();
            ws.ChangePassword(path, Password1, Password2);
            AssertNoMarkersInDirectory(_dir, markers, Password1);
            AssertNoMarkersInDirectory(_dir, markers, Password2);
        }
    }

    private static void AssertNoMarkersInDirectory(string root, string[] markers, char[] password)
    {
        var pwUtf8 = Encoding.UTF8.GetBytes(password);
        var pwUtf16 = Encoding.Unicode.GetBytes(password);
        foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            var info = new FileInfo(file);
            if (info.Length == 0) continue; // empty .lock file
            var bytes = File.ReadAllBytes(file).AsSpan();
            Assert.AreEqual(-1, bytes.IndexOf(pwUtf8), $"UTF-8 password leaked in {file}");
            Assert.AreEqual(-1, bytes.IndexOf(pwUtf16), $"UTF-16 password leaked in {file}");
            foreach (var marker in markers)
            {
                Assert.AreEqual(-1, bytes.IndexOf(Encoding.UTF8.GetBytes(marker)), $"UTF-8 marker {marker} leaked in {file}");
                Assert.AreEqual(-1, bytes.IndexOf(Encoding.Unicode.GetBytes(marker)), $"UTF-16 marker {marker} leaked in {file}");
            }
        }
    }

    // ---- 4. Exact loan edge cases (zero rate, leap year, EOM, early repayment, legacy plan) ----

    [TestMethod]
    public void LoanEdgeCasesZeroRateLeapYearEndOfMonthAndEarlyRepayment()
    {
        // Zero interest rate: exact principal division, last installment absorbs remainder, 0 interest
        var zeroTerms = new LoanTerms(Guid.NewGuid(), "Zero", "EUR", 100_000, 0m, 3,
            new(2024, 1, 31), LoanFrequency.Monthly, LoanAmortizationKind.ConstantPayment);
        var zeroSummary = LoanCalculator.Compute(zeroTerms, Eur);
        Assert.AreEqual(0m, zeroSummary.TotalInterest);
        Assert.AreEqual(1000.00m, zeroSummary.Rows.Sum(r => r.Principal));
        Assert.AreEqual(0m, zeroSummary.Rows[^1].RemainingPrincipal);
        // Leap year 2024: StartDate 2024-01-31 -> Rows[0]=Feb 29 -> Rows[1]=Mar 31 -> Rows[2]=Apr 30
        Assert.AreEqual(new DateOnly(2024, 2, 29), zeroSummary.Rows[0].Date);
        Assert.AreEqual(new DateOnly(2024, 3, 31), zeroSummary.Rows[1].Date);
        Assert.AreEqual(new DateOnly(2024, 4, 30), zeroSummary.Rows[2].Date);

        // Early repayment: reduce term vs reduce payment
        var baseTerms = new LoanTerms(Guid.NewGuid(), "Base", "EUR", 10_000_000, 0.035m, 120,
            new(2026, 1, 1), LoanFrequency.Monthly, LoanAmortizationKind.ConstantPayment);
        var sBase = LoanCalculator.Compute(baseTerms, Eur);
        var cmpTerm = LoanCalculator.CompareEarlyRepayment(baseTerms, Eur,
            new EarlyRepaymentSpec(24, 20_000m, EarlyRepaymentMode.ReduceTerm, PenaltyAmount: 0m));
        var cmpPay = LoanCalculator.CompareEarlyRepayment(baseTerms, Eur,
            new EarlyRepaymentSpec(24, 20_000m, EarlyRepaymentMode.ReducePayment, PenaltyAmount: 0m));
        Assert.IsTrue(cmpTerm.After.Rows.Count < sBase.Rows.Count);
        Assert.AreEqual(0m, cmpTerm.After.Rows[^1].RemainingPrincipal);
        Assert.IsTrue(cmpTerm.InterestSaved > 0m);
        Assert.AreEqual(120, cmpPay.After.Rows.Count);
        Assert.IsTrue(cmpPay.After.Rows[30].TotalPayment < sBase.Rows[30].TotalPayment);
        Assert.AreEqual(0m, cmpPay.After.Rows[^1].RemainingPrincipal);
        Assert.AreEqual(80_000.00m, cmpTerm.After.Rows.Sum(r => r.Principal));
        Assert.AreEqual(80_000.00m, cmpPay.After.Rows.Sum(r => r.Principal));

        // Legacy SchedulePlan without AmountSchedule falls back to Terms verbatim
        var legacy = new SchedulePlan(Guid.NewGuid(),
            new ScheduleTerms(ScheduleKind.Expense, Guid.NewGuid(), 12345, "Legacy"),
            new ScheduleRule(ScheduleUnit.Month), new(2026, 1, 1));
        Assert.AreEqual(12345L, legacy.TermsAt(0).AmountMinor);
        Assert.AreEqual(12345L, legacy.TermsAt(50).AmountMinor);

        // Jpy (0 dec) & Kwd (3 dec) constant principal
        foreach (var (cur, amount) in new[] { (Jpy, 100_001L), (Kwd, 100_001L) })
        {
            var t = new LoanTerms(Guid.NewGuid(), cur.Code, cur.Code, amount, 0.05m, 7,
                new(2026, 1, 1), LoanFrequency.Monthly, LoanAmortizationKind.ConstantPrincipal);
            var s = LoanCalculator.Compute(t, cur);
            Assert.AreEqual(ExactMoney.FromMinorUnits(amount, cur), s.Rows.Sum(r => r.Principal));
            Assert.AreEqual(0m, s.Rows[^1].RemainingPrincipal);
        }
    }

    // ---- 5. Attachment 16 MiB exact boundary + Unicode NFC + malicious names ----

    [TestMethod]
    public void AttachmentExact16MiBBoundaryAndUnicodeNfcValidation()
    {
        Directory.CreateDirectory(_dir);
        var path = PathOf("att-boundary");
        var acc = new Account(Guid.NewGuid(), "Main", Eur, 100m);
        var payee = new LedgerPayee(Guid.NewGuid(), "P");
        var cat = new LedgerCategory(Guid.NewGuid(), "C");
        var tx = new Transaction(Guid.NewGuid(), acc.Id, new(2026, 5, 1), "Big", new Payee(payee.Name), new Category(cat.Name),
            1m, Eur, TransactionDirection.Debit, ReconciliationStatus.Unmarked, "")
        {
            PayeeId = payee.Id,
            CategoryId = cat.Id
        };
        var doc = FinancialDocument.New("AttBoundary") with { Accounts = [acc], Currencies = [Eur], Payees = [payee], Categories = [cat] };
        using var file = MonetaFile.CreateProtected(path, doc, Password1, [new TransactionChange(tx, 0)]);

        // Exactly 16 MiB succeeds
        var exact = new byte[MonetaFile.MaxAttachmentBytes];
        exact[0] = (byte)'%'; exact[1] = (byte)'P'; exact[2] = (byte)'D'; exact[3] = (byte)'F';
        using (var ms = new MemoryStream(exact, false))
        {
            file.Save(file.Snapshot, [], ReconciliationBatch.Empty, [],
                [new AttachmentEdit.Add(Guid.NewGuid(), tx.Id, "facture-éàü-領収書.pdf", exact.LongLength, ms)]);
        }
        Assert.AreEqual(1, file.ListAttachments(tx.Id).Count);

        // 16 MiB + 1 byte rejected cleanly without losing previous attachment
        var over = new byte[MonetaFile.MaxAttachmentBytes + 1];
        using (var msOver = new MemoryStream(over, false))
        {
            var err = Assert.ThrowsException<DocumentException>(() =>
                file.Save(file.Snapshot, [], ReconciliationBatch.Empty, [],
                    [new AttachmentEdit.Add(Guid.NewGuid(), tx.Id, "too-big.pdf", over.LongLength, msOver)]));
            Assert.AreEqual(DocumentError.InvalidAttachment, err.Error);
        }
        Assert.AreEqual(1, file.ListAttachments(tx.Id).Count);

        // NFD decomposed filename rejected (requires NFC)
        var nfd = "e\u0301.pdf";
        Assert.ThrowsException<DocumentException>(() => MonetaFile.ValidateAttachmentName(nfd));
        MonetaFile.ValidateAttachmentName(nfd.Normalize(NormalizationForm.FormC));
    }

    // ---- 6. 15-language key parity, NFC, and non-empty check ----

    [TestMethod]
    public void All15LanguageCatalogsHaveParityAndNfcNormalization()
    {
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "Moneta.Localization", "Resources"));
        if (!Directory.Exists(root)) Assert.Inconclusive("Resources directory not found.");
        var langs = new[] { "fr-FR", "en-US", "ru", "de", "es", "it", "pt", "pl", "be", "uk", "nl", "cs", "zh-Hans", "ja", "tr" };
        var baselineKeys = ReadResx(Path.Combine(root, "Strings.resx")).Keys.ToHashSet(StringComparer.Ordinal);
        Assert.IsTrue(baselineKeys.Count >= 3000, $"Expected >= 3000 keys, got {baselineKeys.Count}");
        foreach (var lang in langs)
        {
            var file = lang == "fr-FR" ? "Strings.resx" : $"Strings.{lang}.resx";
            var full = Path.Combine(root, file);
            Assert.IsTrue(File.Exists(full), $"Missing catalog {file}");
            var entries = ReadResx(full);
            var missing = baselineKeys.Except(entries.Keys).ToArray();
            Assert.AreEqual(0, missing.Length, $"{file} missing keys: {string.Join(", ", missing.Take(5))}");
            foreach (var (k, v) in entries)
            {
                Assert.IsFalse(string.IsNullOrEmpty(v), $"{file} has empty value for {k}");
                Assert.IsTrue(v.IsNormalized(NormalizationForm.FormC), $"{file} key {k} is not Unicode NFC");
            }
        }
    }

    private static Dictionary<string, string> ReadResx(string path)
    {
        var doc = XDocument.Load(path);
        return doc.Root!.Elements("data")
            .ToDictionary(e => e.Attribute("name")!.Value, e => e.Element("value")?.Value ?? "", StringComparer.Ordinal);
    }
}
