using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moneta.App;
using Moneta.Core;
using Moneta.Core.Presentation;
using Moneta.Infrastructure.Storage;

namespace Moneta.Tests;

public sealed partial class FinancialReportsTests
{
    private static TransactionSelection Select(Transaction row) => new(row.Id, row.Revision);

    [TestMethod]
    public async Task SplitUsesExactRemainderAcrossSearchReportsAndBackup()
    {
        using var work = CreateRegistry();
        var m = work.Model!;
        m.SelectedAccount = m.Accounts[0];
        var row = m.AddTransaction(new(Day, 10.01m, TransactionDirection.Debit, "Achat", CategoryName: "Maison", SubcategoryName: "Bois"));
        m.AddTransaction(new(Day, 1, TransactionDirection.Credit, "Autre", CategoryName: "Jardin"));
        work.Save();
        var first = Allocation.Percentage(1001, 50m);
        Assert.AreEqual(501L, first);
        var lines = new Allocation[] { new(row.Id, row.CategoryId!.Value, row.SubcategoryId, first),
            new(row.Id, m.Categories.Single(x => x.Name == "Jardin").Id, null, 500) };
        Assert.ThrowsException<ArgumentException>(() => m.SetAllocations(Select(row), [lines[0], lines[1] with { AmountMinor = first }]));
        Assert.IsFalse(m.IsDirty);
        m.SetAllocations(Select(row), lines);
        Assert.IsTrue(m.UndoDraft());
        Assert.IsFalse(m.IsDirty);
        Assert.IsTrue(m.RedoDraft());
        work.Save();
        var saved = MonetaFile.Inspect(PathToDocument);
        Assert.AreEqual(-9.01m, saved.AccountBalances![row.AccountId]);
        var search = MonetaFile.SearchOperations(PathToDocument, saved.Id, new() { Text = "Bois", Category = "Maison" }, 0, default);
        Assert.AreEqual(1L, search.Total);
        var criteria = Criteria([row.AccountId]);
        var flows = MonetaFile.ReadReport(PathToDocument, saved, criteria);
        var report = await Engine(OpenCache()).GenerateAsync(criteria, flows, HistoricalRateAccess.CacheOnly);
        report.Verify();
        Assert.AreEqual(10.01m, report.Totals().Expense);
        var frozen = FrozenReport.Create("Parts", report);
        m.AddFrozenReport(frozen);
        work.Save();
        Assert.AreEqual(-5.01m, MonetaFile.ReadReport(PathToDocument, saved, criteria with { CategoryId = row.SubcategoryId }).Flows.Single().Input.NativeAmount);
        var backup = Path.Combine(_folder, "backup.moneta");
        var restored = Path.Combine(_folder, "restored.moneta");
        work.Backup(backup);
        DocumentWorkspace.Restore(backup, restored);
        CollectionAssert.AreEqual(lines, MonetaFile.Inspect(restored).Allocations.ToArray());
        var current = m.Rows.Single(x => x.Transaction.Id == row.Id).Transaction;
        m.DeleteTransactions([Select(current)]);
        Assert.AreEqual(0, m.Allocations.Count);
        Assert.IsTrue(m.UndoDraft());
        Assert.AreEqual(2, m.Allocations.Count);
        m.SetAllocations(Select(current), []);
        work.Save();
        Assert.AreEqual(0, MonetaFile.Inspect(PathToDocument).Allocations.Count);
        Assert.AreEqual(report.Totals(), MonetaFile.ReadFrozenReport(PathToDocument, saved.Id, frozen.Id).Totals());
    }

    [TestMethod]
    public void BatchCutRejectsChangedSourceAndWrongCurrency()
    {
        using var work = CreateRegistry();
        var m = work.Model!;
        var target = m.AddAccount("Deux", Currencies.Get("EUR"), null, 0, null);
        m.SelectedAccount = m.Accounts[0];
        var draft = new TransactionDraft(Day, 9, TransactionDirection.Debit, "Lot");
        m.AddBatch([draft, draft with { Amount = 2 }]);
        work.Save();
        var rows = m.Rows.Select(x => x.Transaction).ToArray();
        var ids = rows.Select(Select).ToArray();
        m.DuplicateBatch(ids);
        Assert.AreEqual(4, m.Rows.Count);
        Assert.IsTrue(m.UndoDraft());
        m.CopyBatch(ids, true);
        m.SelectedAccount = m.Accounts[1];
        Assert.ThrowsException<InvalidOperationException>(m.PasteBatch);
        Assert.IsFalse(m.IsDirty);
        m.SelectedAccount = m.Accounts[0];
        m.EditBatch(rows.ToDictionary(Select, x => MainViewModel.DraftOf(x) with { Label = "Nouveau" }));
        m.SelectedAccount = target;
        Assert.ThrowsException<InvalidOperationException>(m.PasteBatch);
        Assert.IsTrue(m.UndoDraft());
        m.PasteBatch();
        Assert.AreEqual(2, m.Rows.Count);
        Assert.IsTrue(m.UndoDraft());
        Assert.IsTrue(m.RedoDraft());
        work.Save();
        var saved = MonetaFile.Inspect(PathToDocument);
        Assert.AreEqual(-11m, saved.AccountBalances![target.Account.Id]);
        Assert.AreEqual(0m, saved.AccountBalances[rows[0].AccountId]);
    }

    [DataTestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void ConversionPreservesNativeAmountAndBothLinks(bool foreign)
    {
        using var work = CreateRegistry();
        var m = work.Model!;
        var target = foreign ? m.Accounts[1] : m.AddAccount("Deux", Currencies.Get("EUR"), null, 0, null);
        m.SelectedAccount = m.Accounts[0];
        var row = m.AddTransaction(new(Day, 12, TransactionDirection.Debit, "Test"));
        work.Save();
        var draft = new TransferDraft(row.AccountId, target.Account.Id, Day, 12, foreign ? 36 : 12, FeeAccountId: row.AccountId, FeeAmount: 1);
        Assert.ThrowsException<InvalidOperationException>(() => m.ConvertToTransfer(Select(row), draft with { DebitedAmount = 9 }));
        var result = m.ConvertToTransfer(Select(row), draft);
        Assert.IsTrue(m.UndoDraft());
        Assert.IsFalse(m.IsDirty);
        Assert.IsTrue(m.RedoDraft());
        work.Save();
        Assert.AreEqual(result.Value.Id, m.FindTransferId(result.Credit.Id));
        Assert.AreEqual(result.Value.Id, m.FindTransferId(result.Debit.Id));
        var saved = MonetaFile.Inspect(PathToDocument);
        Assert.AreEqual(-13m, saved.AccountBalances![row.AccountId]);
        Assert.AreEqual(foreign ? 136m : 12m, saved.AccountBalances[target.Account.Id]);
    }

    [TestMethod]
    public void AutoMonthEndAndTemplateStaySeparateAndCannotReplay()
    {
        using var work = CreateRegistry();
        var m = work.Model!;
        m.SelectedAccount = m.Accounts[0];
        var row = m.AddTransaction(new(Day, 3, TransactionDirection.Debit, "Frais"));
        m.SaveTemplate(Select(row));
        var template = m.Schedules.Single();
        m.AddSchedule(template.Terms, new(ScheduleUnit.Month, 1, true), End, automatic: true);
        work.Save();
        var date = new DateOnly(2026, 3, 31);
        var due = m.DueAutomatic(date);
        Assert.AreEqual(3, due.Length);
        Assert.AreEqual(28, due[1].Date.Day);
        m.StageAutomatic(due, date);
        Assert.AreEqual(3, m.ScheduleHistory.Count);
        Assert.IsTrue(m.UndoDraft());
        Assert.IsFalse(m.IsDirty);
        Assert.IsTrue(m.RedoDraft());
        work.Save();
        Assert.ThrowsException<InvalidOperationException>(() => m.StageAutomatic(due, date));
        Assert.AreEqual(0, m.DueAutomatic(date).Length);
        Assert.AreEqual(3m, m.TemplateDraft(template.Id, Day).Amount);
    }

    [TestMethod]
    public void ReferenceMergeRewritesSavedRowsAndActiveTermsInOneDraft()
    {
        using var work = CreateRegistry();
        var m = work.Model!;
        m.SelectedAccount = m.Accounts[0];
        var a = m.AddTransaction(new(Day, 1, TransactionDirection.Credit, "A", "Alpha", "C", "S", "Carte"));
        var b = m.AddTransaction(new(Day, 2, TransactionDirection.Credit, "B", "Beta"));
        m.SaveTemplate(Select(a));
        work.Save();
        Assert.ThrowsException<InvalidOperationException>(() => m.DeleteReference(ReferenceKind.Category, a.CategoryId!.Value));
        m.MergeReference(ReferenceKind.Payee, a.PayeeId!.Value, b.PayeeId!.Value);
        Assert.IsTrue(m.UndoDraft());
        Assert.IsTrue(m.RedoDraft());
        m.RenameReference(ReferenceKind.PaymentMethod, a.PaymentMethodId!.Value, "CB");
        m.RenameReference(ReferenceKind.Category, a.SubcategoryId!.Value, "Sous");
        work.Save();
        Assert.AreEqual("Beta", m.Schedules.Single().Terms.Payee);
        Assert.AreEqual("Sous", m.Schedules.Single().Terms.Subcategory);
        Assert.AreEqual(1, m.Payees.Count);
        Assert.AreEqual(2L, MonetaFile.SearchOperations(PathToDocument, m.DocumentId, new() { Payee = "Beta" }, 0, default).Total);
    }

    [TestMethod]
    public void ReconciledEntryBlocksWholeBatchAndCatalogueMutation()
    {
        using var work = CreateRegistry();
        var m = work.Model!;
        m.SelectedAccount = m.Accounts[0];
        var locked = m.AddTransaction(new(Day, 20, TransactionDirection.Credit, "R", "Historique"));
        var free = m.AddTransaction(new(Day.AddDays(1), 2, TransactionDirection.Credit, "NP"));
        work.Save();
        m.StageReconciliation(new(Day, 20), [locked.Id]);
        work.Save();
        var current = m.Rows.Single(x => x.Transaction.Id == locked.Id).Transaction;
        Assert.ThrowsException<InvalidOperationException>(() => m.EditBatch(new Dictionary<TransactionSelection, TransactionDraft>
        {
            [Select(free)] = MainViewModel.DraftOf(free) with { Label = "Test" },
            [Select(current)] = MainViewModel.DraftOf(current) with { Label = "Interdit" }
        }));
        Assert.ThrowsException<InvalidOperationException>(() => m.RenameReference(ReferenceKind.Payee, locked.PayeeId!.Value, "Test"));
        Assert.ThrowsException<InvalidOperationException>(() => m.SetAllocations(Select(current), []));
        Assert.ThrowsException<InvalidOperationException>(() => m.ConvertToTransfer(Select(current),
            new(m.Accounts[1].Account.Id, locked.AccountId, Day, 60, 20)));
        Assert.IsFalse(m.IsDirty);
        Assert.AreEqual(0, m.PendingChanges.Count);
        m.ReopenReconciliation(current.ReconciliationId!.Value, 1, "Test");
        work.Save();
        var reopened = m.Rows.Single(x => x.Transaction.Id == current.Id).Transaction;
        m.EditTransaction(reopened.Id, reopened.Revision, MainViewModel.DraftOf(reopened) with { PayeeName = null });
        work.Save();
        Assert.ThrowsException<InvalidOperationException>(() => m.DeleteReference(ReferenceKind.Payee, locked.PayeeId!.Value));
        Assert.IsFalse(m.IsDirty);
    }

    [TestMethod]
    public void InvalidAllocationAfterSqlWritesRollsEverythingBack()
    {
        using (var work = CreateRegistry())
        {
            work.Model!.SelectedAccount = work.Model.Accounts[0];
            work.Model.AddTransaction(new(Day, 10, TransactionDirection.Debit, "Initial", CategoryName: "A"));
            work.Save();
        }
        using var file = MonetaFile.Open(PathToDocument);
        var model = new MainViewModel(file.Snapshot, file);
        var row = model.Rows.Single().Transaction;
        model.EditTransaction(row.Id, row.Revision, MainViewModel.DraftOf(row) with { Label = "Modifié", CategoryName = null });
        var invalid = model.CaptureDocument() with { Allocations = [new(row.Id, row.CategoryId!.Value, null, 999)] };
        Assert.ThrowsException<DocumentException>(() => file.Save(invalid, model.PendingChanges));
        var after = MonetaFile.Inspect(PathToDocument);
        Assert.AreEqual(file.Snapshot.LedgerDigest, after.LedgerDigest);
        Assert.AreEqual(0, after.Allocations.Count);
        Assert.IsTrue(model.IsDirty);
        file.Save(model.CaptureDocument(), model.PendingChanges);
    }

    [TestMethod]
    public void MigrateVersionEightOnCopyWithVerifiedRecovery()
    {
        using (var work = CreateRegistry())
        {
            work.Model!.SelectedAccount = work.Model.Accounts[0];
            work.Model.AddTransaction(new(Day, 7, TransactionDirection.Credit, "V8"));
            work.Save();
        }
        using (var sql = Raw())
        {
            using var command = sql.CreateCommand();
            command.CommandText = """
                DROP INDEX IF EXISTS Attachments_Transaction; ALTER TABLE Transfers DROP COLUMN declared_rate; ALTER TABLE Document DROP COLUMN backup_family_id;
                DROP TABLE InvestmentTrades; DROP TABLE InvestmentQuotes; DROP TABLE InvestmentAssets; DROP TABLE InvestmentPortfolios;
                DROP TABLE ExtraFieldDefinitions; ALTER TABLE Transactions DROP COLUMN extra_values;
                DROP TABLE Attachments; DROP TABLE Loans; DROP TABLE CategoryRules; DROP TABLE BudgetDefinitions; DROP TABLE Allocations;
                ALTER TABLE Accounts DROP COLUMN bank_coordinates;
                UPDATE Document SET schema_version=8,min_reader=8,min_writer=8,creator_version='Moneta-8';
                UPDATE MigrationHistory SET version=8,migration_id='create-v8',definition='native-accounts-v8';
                PRAGMA user_version=8;
                """;
            command.ExecuteNonQuery();
        }
        var original = File.ReadAllBytes(PathToDocument);
        using var copy = new DocumentWorkspace();
        copy.OpenMigratedCopy(PathToDocument, Path.Combine(_folder, "v9.moneta"));
        CollectionAssert.AreEqual(original, File.ReadAllBytes(PathToDocument));
        var recovery = MonetaBackup.Inspect(Path.Combine(_folder, "v9.avant-migration.moneta")).Snapshot;
        Assert.AreEqual(8, recovery.SchemaVersion);
        Assert.AreEqual(recovery.LedgerDigest, copy.Model!.CaptureDocument().LedgerDigest);
        Assert.AreEqual(MonetaFile.CurrentSchemaVersion, copy.Model.CaptureDocument().SchemaVersion);
    }

    [TestMethod]
    public void AutomaticTransferRequiresBothNativeAmountsAndPersistsFeeOnce()
    {
        using var work = CreateRegistry();
        var model = work.Model!;
        var eur = model.Accounts[0].Account.Id;
        var byn = model.Accounts[1].Account.Id;
        var terms = new ScheduleTerms(ScheduleKind.Transfer, eur, 1000, "Test", DestinationId: byn, FeeAccountId: eur, FeeMinor: 5);
        Assert.ThrowsException<ArgumentException>(() => model.AddSchedule(terms, new(ScheduleUnit.Once), Day, automatic: true));
        model.AddSchedule(terms with { DestinationMinor = 3000 }, new(ScheduleUnit.Once), Day, automatic: true);
        work.Save();
        model.StageAutomatic(model.DueAutomatic(Day), Day);
        work.Save();
        var saved = MonetaFile.Inspect(PathToDocument);
        Assert.AreEqual(1L, saved.TransferCount);
        Assert.AreEqual(-10.05m, saved.AccountBalances![eur]);
        Assert.AreEqual(130m, saved.AccountBalances[byn]);
        Assert.AreEqual(0, model.DueAutomatic(Day).Length);
    }
}
