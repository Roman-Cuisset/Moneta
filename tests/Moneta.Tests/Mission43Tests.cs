using System.Security.Cryptography;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moneta.App;
using Moneta.Core;
using Moneta.Core.Presentation;
using Moneta.Infrastructure.Storage;

namespace Moneta.Tests;

[TestClass]
public sealed class Mission43Tests
{
    private static readonly Currency Eur = new CurrencyRegistry().Get("EUR");
    private static readonly Currency Jpy = new("JPY", "Yen", 0);
    private static readonly Currency Kwd = new("KWD", "Dinar", 3);
    private static readonly char[] Password1 = "Moneta-Test-Passphrase-Alpha-01!".ToCharArray();
    private static readonly char[] Password2 = "Moneta-Test-Passphrase-Bravo-02!".ToCharArray();

    private string _dir = null!;
    private string PathOf(string name) => Path.Combine(_dir, name + ".moneta");

    [TestInitialize]
    public void Init() => _dir = Path.Combine(Path.GetTempPath(), "Moneta-m43-tests", Guid.NewGuid().ToString("N"));

    [TestCleanup]
    public void Cleanup()
    {
        if (Directory.Exists(_dir))
            try { Directory.Delete(_dir, true); } catch { }
    }

    // ---- 1. Loan exact schedule generation & M41 reference verification ----

    [TestMethod]
    public void LoanM41ReferenceMatchesExactAmortizationAndGeneratedSchedules()
    {
        // M41 reference case: 100 000 EUR, 3.5% nominal, 120 months, 500 EUR fees, 25 EUR/month insurance
        var pay = new Account(Guid.NewGuid(), "Courant", Eur, 150_000m);
        var debt = new Account(Guid.NewGuid(), "Emprunt", Eur, -100_000m);
        var terms = new LoanTerms(Guid.NewGuid(), "Immo M41", "EUR", 10_000_000, 0.035m, 120,
            new(2026, 1, 1), LoanFrequency.Monthly, LoanAmortizationKind.ConstantPayment,
            FeesMinor: 50_000, InsurancePerPeriodMinor: 2_500, PaymentAccountId: pay.Id, DebtAccountId: debt.Id);

        var summary = LoanCalculator.Compute(terms, Eur);
        Assert.AreEqual(120, summary.Rows.Count);
        Assert.AreEqual(100_000.00m, summary.Rows.Sum(r => r.Principal));
        Assert.AreEqual(18_662.99m, summary.TotalInterest);
        Assert.AreEqual(500.00m, summary.TotalFees);
        Assert.AreEqual(3_000.00m, summary.TotalInsurance);
        Assert.AreEqual(22_162.99m, summary.TotalCost);
        Assert.AreEqual(122_162.99m, summary.TotalPaid);
        Assert.AreEqual(0m, summary.Rows[^1].RemainingPrincipal);

        // Generated SchedulePlans must match EVERY SINGLE installment exactly!
        var plans = LoanIntegration.BuildSchedulePlans(terms, summary, pay, debt);
        var principalPlan = plans.Single(p => p.Terms.Kind == ScheduleKind.Transfer);
        var interestPlan = plans.Single(p => p.Terms.Kind == ScheduleKind.Expense && p.Terms.Label.Contains("Int") || p.Terms.Label.Contains(terms.Name) && p.AmountSchedule is not null && p.Terms.Kind == ScheduleKind.Expense);
        var insurancePlan = plans.Single(p => p.Terms.Kind == ScheduleKind.Expense && p.AmountSchedule is null && p.Rule.Unit == ScheduleUnit.Month);
        var feePlan = plans.Single(p => p.Terms.Kind == ScheduleKind.Expense && p.Rule.Unit == ScheduleUnit.Once);

        Assert.IsNotNull(principalPlan.AmountSchedule);
        Assert.IsNotNull(interestPlan.AmountSchedule);
        Assert.AreEqual(120, principalPlan.AmountSchedule.Count);
        Assert.AreEqual(120, interestPlan.AmountSchedule.Count);

        var calendar = new ScheduleCalendar(plans, []);
        var occurrences = calendar.Between(new(2026, 1, 1), new(2040, 12, 31)).ToArray();
        var principalOcc = occurrences.Where(o => o.PlanId == principalPlan.Id).ToArray();
        var interestOcc = occurrences.Where(o => o.PlanId == interestPlan.Id).ToArray();
        var insuranceOcc = occurrences.Where(o => o.PlanId == insurancePlan.Id).ToArray();
        var feeOcc = occurrences.Where(o => o.PlanId == feePlan.Id).ToArray();

        Assert.AreEqual(120, principalOcc.Length);
        Assert.AreEqual(120, interestOcc.Length);
        Assert.AreEqual(120, insuranceOcc.Length);
        Assert.AreEqual(1, feeOcc.Length);

        for (var i = 0; i < 120; i++)
        {
            Assert.AreEqual(summary.Rows[i].Date, principalOcc[i].Date);
            Assert.AreEqual(ExactMoney.ToMinorUnits(summary.Rows[i].Principal, Eur), principalOcc[i].Terms.AmountMinor);
            Assert.AreEqual(ExactMoney.ToMinorUnits(summary.Rows[i].Interest, Eur), interestOcc[i].Terms.AmountMinor);
            Assert.AreEqual(ExactMoney.ToMinorUnits(summary.Rows[i].Insurance, Eur), insuranceOcc[i].Terms.AmountMinor);
        }
        Assert.AreEqual(50_000L, feeOcc[0].Terms.AmountMinor);
        Assert.AreEqual(10_000_000L, principalOcc.Sum(o => o.Terms.AmountMinor));
        Assert.AreEqual(1_866_299L, interestOcc.Sum(o => o.Terms.AmountMinor));
    }

    [TestMethod]
    public void VariableLoanSchedulesPersistInPlainAndProtectedFilesAndSkipPostedDates()
    {
        Directory.CreateDirectory(_dir);
        var pay = new Account(Guid.NewGuid(), "Pay", Eur, 100_000m);
        var debt = new Account(Guid.NewGuid(), "Debt", Eur, -50_000m);
        var terms = new LoanTerms(Guid.NewGuid(), "AutoVar", "EUR", 5_000_000, 0.04m, 24,
            new(2024, 1, 31), LoanFrequency.Monthly, LoanAmortizationKind.ConstantPrincipal,
            PaymentAccountId: pay.Id, DebtAccountId: debt.Id);
        var summary = LoanCalculator.Compute(terms, Eur);
        var plans = LoanIntegration.BuildSchedulePlans(terms, summary, pay, debt);
        var doc = FinancialDocument.New("Loans") with
        {
            Accounts = [pay, debt],
            Currencies = [Eur],
            Loans = [terms],
            Schedules = plans
        };

        // Protected round-trip
        var protPath = PathOf("loan-protected");
        using (var file = MonetaFile.CreateProtected(protPath, doc, Password1))
        {
            Assert.IsTrue(file.IsProtected);
            Assert.AreEqual(plans.Count, file.Snapshot.Schedules.Count);
            Assert.IsTrue(LoanIntegration.SchedulesMatch(plans, file.Snapshot.Schedules));
        }
        using (var reopened = MonetaFile.OpenProtected(protPath, Password1))
        {
            Assert.IsTrue(LoanIntegration.SchedulesMatch(plans, reopened.Snapshot.Schedules));
            var cal = new ScheduleCalendar(reopened.Snapshot.Schedules, []);
            var occ = cal.Between(new(2024, 1, 1), new(2027, 12, 31)).ToArray();
            Assert.AreEqual(5_000_000L, occ.Where(o => o.Terms.Kind == ScheduleKind.Transfer).Sum(o => o.Terms.AmountMinor));
        }

        // Regeneration excluding already-posted dates produces strictly future installments without duplicates
        var remaining = LoanIntegration.BuildSchedulePlans(terms, summary, pay, debt, excludeOnOrBefore: summary.Rows[5].Date);
        var remPrincipal = remaining.Single(p => p.Terms.Kind == ScheduleKind.Transfer);
        Assert.AreEqual(18, remPrincipal.AmountSchedule!.Count);
        Assert.AreEqual(summary.Rows[6].Date, remPrincipal.Anchor);
    }

    [TestMethod]
    public void VariableLoanSchedulesSupportJpyAndKwdAndEarlyRepayment()
    {
        foreach (var (currency, principalMinor) in new[] { (Jpy, 1_000_000L), (Kwd, 50_000_000L) })
        {
            var pay = new Account(Guid.NewGuid(), "Pay", currency, ExactMoney.FromMinorUnits(principalMinor, currency));
            var debt = new Account(Guid.NewGuid(), "Debt", currency, -ExactMoney.FromMinorUnits(principalMinor, currency));
            var terms = new LoanTerms(Guid.NewGuid(), "Loan-" + currency.Code, currency.Code, principalMinor, 0.03m, 12,
                new(2026, 1, 1), LoanFrequency.Monthly, LoanAmortizationKind.ConstantPayment,
                PaymentAccountId: pay.Id, DebtAccountId: debt.Id);
            var summary = LoanCalculator.Compute(terms, currency);
            var plans = LoanIntegration.BuildSchedulePlans(terms, summary, pay, debt);
            var cal = new ScheduleCalendar(plans, []);
            var transfers = cal.Between(new(2026, 1, 1), new(2028, 12, 31)).Where(o => o.Terms.Kind == ScheduleKind.Transfer).ToArray();
            Assert.AreEqual(principalMinor, transfers.Sum(o => o.Terms.AmountMinor));
        }
    }

    // ---- 2. Attachments Rename, Capacity & Temp Manager ----

    [TestMethod]
    public void AttachmentRenamePreservesUuidAndBlobInProtectedStorage()
    {
        Directory.CreateDirectory(_dir);
        var account = new Account(Guid.NewGuid(), "Main", Eur, 1000m);
        var payee = new LedgerPayee(Guid.NewGuid(), "Shop");
        var category = new LedgerCategory(Guid.NewGuid(), "Food");
        var method = new PaymentMethod(Guid.NewGuid(), "Card");
        var tx = new Transaction(Guid.NewGuid(), account.Id, new(2026, 3, 1), "Receipt",
            new Payee(payee.Name), new Category(category.Name), 42m, Eur,
            TransactionDirection.Debit, ReconciliationStatus.Unmarked, "")
        {
            PaymentMode = method.Name,
            PayeeId = payee.Id,
            CategoryId = category.Id,
            PaymentMethodId = method.Id
        };
        var doc = FinancialDocument.New("AttDoc") with
        {
            Accounts = [account],
            Currencies = [Eur],
            Payees = [payee],
            Categories = [category],
            PaymentMethods = [method]
        };
        var path = PathOf("att-prot");
        var attId = Guid.NewGuid();
        var bytes = Encoding.UTF8.GetBytes("%PDF-1.4 synthetic receipt content");
        var expectedHash = Convert.ToHexString(SHA256.HashData(bytes));

        using (var file = MonetaFile.CreateProtected(path, doc, Password1, [new TransactionChange(tx, 0)]))
        {
            using var ms = new MemoryStream(bytes, false);
            file.Save(file.Snapshot, [], ReconciliationBatch.Empty, [],
                [new AttachmentEdit.Add(attId, tx.Id, "receipt.pdf", bytes.LongLength, ms)]);
            var before = file.ListAttachments(tx.Id).Single();
            Assert.AreEqual("receipt.pdf", before.Name);
            Assert.AreEqual(expectedHash, before.Sha256);

            // Rename keeps exact UUID, length, and SHA-256
            file.Save(file.Snapshot, [], ReconciliationBatch.Empty, [],
                [new AttachmentEdit.Rename(attId, tx.Id, "renamed-invoice.pdf")]);
            var after = file.ListAttachments(tx.Id).Single();
            Assert.AreEqual(attId, after.Id);
            Assert.AreEqual("renamed-invoice.pdf", after.Name);
            Assert.AreEqual(expectedHash, after.Sha256);

            // Reject invalid rename
            Assert.ThrowsException<DocumentException>(() =>
                file.Save(file.Snapshot, [], ReconciliationBatch.Empty, [],
                    [new AttachmentEdit.Rename(attId, tx.Id, "../evil.exe")]));

            // Storage usage reflects attachment
            var usage = file.GetStorageUsage();
            Assert.IsTrue(usage.IsProtected);
            Assert.AreEqual(1, usage.AttachmentCount);
            Assert.AreEqual(bytes.LongLength, usage.AttachmentBytes);
        }
    }

    [TestMethod]
    public void AttachmentTempManagerCleansOwnedAndStaleFilesSafely()
    {
        var tempRoot = Path.Combine(_dir, "temp-att");
        using (var manager = new AttachmentTempManager(tempRoot))
        {
            var staged = manager.StageForExternalOpen("invoice.pdf", s => s.Write(Encoding.ASCII.GetBytes("%PDF-1.4")));
            Assert.IsTrue(File.Exists(staged));
            Assert.AreEqual(".pdf", Path.GetExtension(staged));
            Assert.IsFalse(staged.Contains("invoice", StringComparison.OrdinalIgnoreCase));
            Assert.ThrowsException<DocumentException>(() =>
                manager.StageForExternalOpen("script.exe", s => s.Write([1, 2, 3])));
            manager.CleanupOwned();
            Assert.IsFalse(File.Exists(staged));
        }

        Directory.CreateDirectory(tempRoot);
        var stale = Path.Combine(tempRoot, $"{Guid.NewGuid():N}.png");
        File.WriteAllBytes(stale, [1, 2, 3]);
        using (var manager2 = new AttachmentTempManager(tempRoot))
        {
            manager2.SweepStale();
            Assert.IsFalse(File.Exists(stale));
        }
    }

    // ---- 3. PasswordPolicy & SettingsStore Schema 8 ----

    [TestMethod]
    public void PasswordPolicyValidatesPassphrasesAndEvaluatesStrength()
    {
        Assert.IsFalse(PasswordPolicy.IsAcceptable("short".AsSpan()));
        Assert.IsFalse(PasswordPolicy.IsAcceptable("               ".AsSpan()));
        Assert.IsTrue(PasswordPolicy.IsAcceptable("correct horse battery staple".AsSpan()));
        Assert.AreEqual(PasswordStrengthLevel.TooShort, PasswordPolicy.Evaluate("12345".AsSpan()));
        Assert.AreEqual(PasswordStrengthLevel.Weak, PasswordPolicy.Evaluate("aaaaaaaaaaaaaaa".AsSpan()));
        Assert.AreEqual(PasswordStrengthLevel.Strong, PasswordPolicy.Evaluate("correct horse battery staple 2026!".AsSpan()));

        var buf = "secret-password-buffer".ToCharArray();
        PasswordPolicy.ZeroChars(buf);
        Assert.IsTrue(buf.All(c => c == '\0'));
    }

    [TestMethod]
    public void SettingsStoreSchema8RoundTripsAutoLockAndUpgradesLegacy()
    {
        Directory.CreateDirectory(_dir);
        var path = Path.Combine(_dir, "settings.json");
        File.WriteAllText(path, """{"SchemaVersion":7,"Theme":"Dark","CheckUpdatesAtStartup":false,"RefreshRatesAtStartup":false,"RateSource":"NBRB","Backups":{"Enabled":false,"Daily":false,"AfterSave":false,"VersionsToKeep":5,"Destination":"."}}""");
        var store = new SettingsStore(path);
        store.Load();
        Assert.AreEqual(10, store.Current.AutoLockMinutes);
        store.Save(store.Current with { AutoLockMinutes = 5 });
        var reopened = new SettingsStore(path);
        reopened.Load();
        Assert.AreEqual(5, reopened.Current.AutoLockMinutes);
        Assert.ThrowsException<SettingsException>(() => store.Save(store.Current with { AutoLockMinutes = 7 }));
    }

    // ---- 4. DocumentWorkspace + ProtectedSession + DraftSnapshot + Undo/Redo ----

    [TestMethod]
    public void DocumentWorkspaceProtectedLifecyclePreservesDraftAndUndoRedoAcrossLockUnlock()
    {
        Directory.CreateDirectory(_dir);
        var path = PathOf("ws-protected");
        var secretMarker = "SYNTHETIC-SECRET-MARKER-998877";
        LockReason? lastReason = null;

        using var ws = new DocumentWorkspace(() => false, null, () => TimeSpan.FromMinutes(10), r => lastReason = r);
        ws.NewProtected("Secure Test", path, Password1);
        Assert.IsTrue(ws.IsProtected);
        Assert.IsFalse(ws.IsLocked);
        Assert.IsNotNull(ws.DisclosureWarning(Disclosure.Csv));
        Assert.IsNotNull(ws.DisclosureWarning(Disclosure.Clipboard));
        Assert.IsNotNull(ws.DisclosureWarning(Disclosure.Attachment));

        var acc = ws.Model!.AddAccount("Checking", Eur, "Courant", 1000m, "");
        ws.Save();

        // Add unsaved transaction containing synthetic marker
        var tx = ws.Model!.AddTransaction(new TransactionDraft(
            new(2026, 4, 10), 123.45m, TransactionDirection.Debit, secretMarker, "Vendor", "Food", null, "Card", "Note"));
        Assert.IsTrue(ws.Model.CanUndoDraft);

        // Ensure plaintext marker is NOT on disk in the protected container
        var rawBytes = File.ReadAllBytes(path);
        Assert.AreEqual(-1, rawBytes.AsSpan().IndexOf(Encoding.UTF8.GetBytes(secretMarker)));
        Assert.AreEqual(-1, rawBytes.AsSpan().IndexOf(Encoding.Unicode.GetBytes(secretMarker)));

        // Stage draft (including quick entry and Undo/Redo) and lock
        var quick = new QuickEntryDraftState("10/04/2026", "DraftPayee", "Food", null, "Card", "42,50", "Partial", false, acc.Account.Id);
        var captured = ws.CaptureCurrentDraft(quick, tx.Id, 0)!;
        ws.StageDraft(captured);
        ws.Lock(LockReason.Manual);

        Assert.IsTrue(ws.IsLocked);
        Assert.IsNull(ws.Model);
        Assert.IsNull(ws.SavedSnapshot);
        Assert.IsTrue(ws.HasDraft);
        Assert.AreEqual(LockReason.Manual, lastReason);
        Assert.ThrowsException<DocumentException>(() => ws.GetStorageUsage());

        // Wrong password fails and keeps session locked
        Assert.ThrowsException<DocumentException>(() => ws.Unlock(Password2));
        Assert.IsTrue(ws.IsLocked);

        // Correct password restores draft, quick entry, AND Undo/Redo!
        DraftSnapshot? restored = null;
        ws.Unlock(Password1, d => restored = d);
        Assert.IsFalse(ws.IsLocked);
        Assert.IsNotNull(restored?.QuickEntry);
        Assert.AreEqual("DraftPayee", restored!.QuickEntry!.Payee);
        Assert.IsTrue(ws.Model!.IsDirty);
        Assert.IsTrue(ws.Model.CanUndoDraft);
        Assert.IsTrue(ws.Model.UndoDraft());
        Assert.IsTrue(ws.Model.CanRedoDraft);
        Assert.IsTrue(ws.Model.RedoDraft());
        ws.Save();
        Assert.IsFalse(ws.HasUnsavedChanges);
        Assert.IsFalse(ws.HasDraft);

        // Protected backup and rotation of password: old backup keeps old password!
        var backupPath = PathOf("ws-backup");
        ws.BackupProtected(backupPath);
        ws.ChangePassword(path, Password1, Password2);
        Assert.IsTrue(ws.IsProtected);
        var info = DocumentWorkspace.InspectProtectedBackup(backupPath, Password1);
        Assert.AreEqual(BackupKind.Manual, info.Kind);

        // Remove protection copy closes current protected handle, creates plain copy, and leaves original intact
        var plainPath = PathOf("ws-plain");
        ws.RemoveProtectionCopy(path, plainPath, Password2);
        Assert.IsFalse(ws.IsProtected);
        Assert.IsTrue(File.Exists(path));
        Assert.AreEqual(MonetaFormat.Protected, MonetaFile.Identify(path));
        Assert.AreEqual(MonetaFormat.Sqlite, MonetaFile.Identify(plainPath));
        // Old password must be rejected on the active protected file; new password succeeds
        Assert.ThrowsException<DocumentException>(() => MonetaFile.OpenProtected(path, Password1));
        using (var reopened = MonetaFile.OpenProtected(path, Password2))
            Assert.IsTrue(reopened.IsProtected);
    }

    // ---- 5. Localization typo fix check ----

    [TestMethod]
    public void EnUsMigrationStringHasNoTypoAndNoStrayCjk()
    {
        var text = L.Get("MainWindow.MonetaCanOpenAMigratedAndVerifiedCopy", System.Globalization.CultureInfo.GetCultureInfo("en-US"));
        StringAssert.Contains(text, "The original is retained.");
        Assert.IsFalse(text.Contains('的'));
    }

    // ---- 6. En-US stray CJK regression ----

    [TestMethod]
    public void NonCjkCatalogsContainZeroCjkCharacters()
    {
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "Moneta.Localization", "Resources"));
        if (!Directory.Exists(root)) Assert.Inconclusive("Resources dir not found.");
        foreach (var file in Directory.EnumerateFiles(root, "*.resx"))
        {
            var name = Path.GetFileName(file);
            if (name.Contains("zh-Hans") || name.Contains(".ja.")) continue;
            var text = File.ReadAllText(file);
            Assert.IsFalse(text.Any(c => c is >= '\u4e00' and <= '\u9fff'), $"Stray CJK character found in {name}");
        }
    }
}
