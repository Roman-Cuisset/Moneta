using System.Security.Cryptography;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moneta.Core;
using Moneta.Core.Imports;
using Moneta.Core.Presentation;
using Moneta.Infrastructure.Storage;

namespace Moneta.Tests;

public sealed partial class FinancialReportsTests
{
    [TestMethod]
    public async Task ProtectedStorageTests_EqualNativeAndHistoricalResults()
    {
        using var work = CreateRegistry();
        var ledger = Seed(work);
        var model = work.Model!;
        model.AddSchedule(new(ScheduleKind.Expense, ledger.Byn, 3000, "Synthetic"), new(ScheduleUnit.Once), ClockDay.AddDays(2));
        model.PutLoan(new(Guid.NewGuid(), "Synthetic", "EUR", 100000, 0m, 12,
            new(2026, 1, 1), LoanFrequency.Monthly, LoanAmortizationKind.ZeroInterest));
        work.Save();
        work.Close();
        var pass = Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToCharArray();
        using var safe = MonetaFile.ProtectCopy(PathToDocument, Path.Combine(_folder, "secured.moneta"), pass);
        using var plain = MonetaFile.Open(PathToDocument);
        var cache = OpenCache();
        cache.Store(HistoricalValuationTests.Nbrb(Day, 3));
        cache.Store(HistoricalValuationTests.Nbrb(Day.AddDays(1), 4));
        cache.Store(HistoricalValuationTests.Nbrb(End, 5));
        var criteria = Criteria([ledger.Eur, ledger.Byn, ledger.Rub]);
        var service = new ReportForecast(Valuation(cache));
        var future = criteria with { From = ClockDay, Through = ClockDay.AddMonths(1) };
        var first = await service.GenerateAsync(plain.Snapshot, future, ClockDay, false, HistoricalRateAccess.CacheOnly);
        var second = await service.GenerateAsync(safe.Snapshot, future, ClockDay, false, HistoricalRateAccess.CacheOnly);
        CollectionAssert.AreEqual(first.ToArray(), second.ToArray());
        Assert.AreEqual(1, first.Count);
        foreach (var file in new[] { plain, safe })
        {
            var report = await Engine(cache).GenerateAsync(criteria, MonetaFile.ReadReport(file.Reader, file.Snapshot, criteria), HistoricalRateAccess.CacheOnly);
            report.Verify();
            Assert.AreEqual(new ReportTotal(100m, 22.03m, 6, 0), report.Totals());
            Assert.AreEqual(19.8m, report.Balances.Single(r => r.Subject.AccountId == ledger.Byn).Converted);
            Assert.AreEqual(0m, LoanCalculator.Compute(file.Snapshot.Loans.Single(), Currencies.Get("EUR")).TotalInterest);
        }
        var exports = MonetaFile.ReadExport(plain.Reader, plain.Snapshot, new(new()));
        var protectedExports = MonetaFile.ReadExport(safe.Reader, safe.Snapshot, new(new()));
        CollectionAssert.AreEqual(exports.Operations.Select(o => (o.Entry.Id, o.SignedMinor, o.Entry.Currency.Code)).ToArray(),
            protectedExports.Operations.Select(o => (o.Entry.Id, o.SignedMinor, o.Entry.Currency.Code)).ToArray());
        Assert.AreNotEqual(plain.Snapshot.BackupFamilyId, safe.Snapshot.BackupFamilyId);
        Assert.AreEqual(MonetaBackup.Digest(plain.Snapshot with { BackupFamilyId = safe.Snapshot.BackupFamilyId }), MonetaBackup.Digest(safe.Snapshot));
    }
}

public sealed partial class ProtectedStorageTests
{
    [TestMethod]
    public void ProtectedDraftUndoRedoImportAndSaveAs()
    {
        var path = PathOf("db");
        using var file = Create(path);
        var before = Hash(path);
        var model = new MainViewModel(file.Snapshot, file);
        model.SelectedAccount = model.Accounts.Single();
        var account = model.SelectedAccount.Account;
        var day = new DateOnly(2026, 2, 1);
        var item = model.AddTransaction(new(day, 20.45m, TransactionDirection.Credit, Marker, CategoryName: "Test"));
        Assert.IsTrue(model.UndoDraft());
        Assert.IsTrue(model.RedoDraft());
        var category = model.Categories.Single();
        model.PutCategoryRule(new(Guid.NewGuid(), "Test", 0, true, new(LabelValue: Marker), category.Id, null, null, null));
        Assert.AreEqual(before, Hash(path));
        file.Save(model.CaptureDocument(), model.PendingChanges);
        Assert.AreEqual(100m - 15.55m + 20.45m, file.Snapshot.AccountBalances![account.Id]);
        var source = MonetaFile.ImportLedger(file.Reader, file.Snapshot);
        Assert.AreEqual(item.Id, source.ReadImportCandidates([item.Id], new HashSet<Guid> { account.Id }, day, day, default).Single().Id);
        var statement = new BankImportStatement(BankImportFormat.Csv, new string('0', 64),
            [new("A", "Synthetic", "EUR")], [new(1, "A", "EUR", new(day.AddDays(1), 5m, TransactionDirection.Debit, Marker))]);
        var preview = BankImportPlanner.Preview(statement, [new("A", account.Id)], [account], [], source, default, file.Snapshot);
        Assert.AreEqual("Test", preview.Rows.Single().Source.Draft!.CategoryName);
        using var copy = file.SaveProtectedAs(PathOf("new"), Password(), file.Snapshot, []);
        Assert.AreEqual(file.GetTransaction(item.Id), copy.GetTransaction(item.Id));
        Assert.AreEqual(file.Snapshot.LedgerDigest, copy.Snapshot.LedgerDigest);
        foreach (var destination in Enum.GetValues<Disclosure>()) Assert.IsNotNull(file.DisclosureWarning(destination));
        NoCleartext();
    }

    [TestMethod]
    public void AttachmentsAreTransactionalAcrossOwnersAndBackups()
    {
        var model = Model();
        var first = model.PendingChanges.Single().Value;
        var second = model.AddTransaction(new(first.Date, 3m, TransactionDirection.Debit, "Synthetic"));
        var id = Guid.NewGuid();
        using var file = MonetaFile.CreateProtected(PathOf("db"), model.CaptureDocument(), password, model.PendingChanges);
        var baseline = Hash(file.FilePath);
        foreach (var length in new long[] { 0, 2, 9, MonetaFile.MaxAttachmentBytes + 1 })
        {
            using var input = new MemoryStream([1, 2, 3]);
            Assert.ThrowsException<DocumentException>(() => file.Save(file.Snapshot, attachments:
                [new AttachmentEdit.Add(id, first.Id, "test.pdf", length, input)]));
            Assert.AreEqual(baseline, Hash(file.FilePath));
        }
        using var data = new MemoryStream([1, 2, 3]);
        file.Save(file.Snapshot, attachments: [new AttachmentEdit.Add(id, first.Id, "test.pdf", 3, data)]);
        var deletion = new TransactionChange(first with { IsDeleted = true, Revision = 2, ModifiedUtc = first.ModifiedUtc.AddMinutes(1) }, 1);
        Assert.ThrowsException<DocumentException>(() => file.Save(file.Snapshot, [deletion]));
        Assert.IsNotNull(file.GetTransaction(first.Id));
        file.Save(file.Snapshot, [deletion], attachments: [new AttachmentEdit.Move(id, first.Id, second.Id)]);
        var saved = file.BackupProtected(PathOf("backup"));
        using var copy = MonetaFile.RestoreProtected(saved.Path, PathOf("copy"), password, saved);
        Assert.AreEqual(id, copy.ListAttachments(second.Id).Single().Id);
        Assert.IsNull(copy.GetTransaction(first.Id));
        using var output = new MemoryStream();
        copy.CopyAttachmentTo(id, output);
        CollectionAssert.AreEqual(data.ToArray(), output.ToArray());
        NoCleartext();
    }
}
