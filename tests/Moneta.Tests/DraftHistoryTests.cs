using Microsoft.Data.Sqlite;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moneta.App;
using Moneta.Core;
using Moneta.Core.Presentation;
using Moneta.Infrastructure.Storage;

namespace Moneta.Tests;

[TestClass]
public sealed class DraftHistoryTests
{
    private static readonly DateOnly Day = new(2025, 2, 4);
    private string _directory = null!;
    private string Pathname => Path.Combine(_directory, "fictif.moneta");

    [TestInitialize]
    public void Initialize() => _directory = Directory.CreateTempSubdirectory("MonetaHistory-").FullName;

    [TestCleanup]
    public void Cleanup() => Directory.Delete(_directory, recursive: true);

    [TestMethod]
    public void HistoryIsDocumentWideAndAReplacementBranchDiscardsRedo()
    {
        using var work = CreateSaved();
        var model = work.Model!;
        Assert.IsFalse(model.UndoDraft());
        Assert.IsFalse(model.RedoDraft());
        var eur = model.Accounts[0];
        var byn = model.Accounts[1];
        model.SelectedAccount = eur;
        var debit = model.AddTransaction(new(Day, 7.01m, TransactionDirection.Debit, "Premier", "Fournisseur fictif"));
        model.SelectedAccount = byn;
        var credit = model.AddTransaction(new(Day, 12.34m, TransactionDirection.Credit, "Deuxième"));

        Assert.IsTrue(model.UndoDraft());
        Assert.IsTrue(model.UndoDraft());
        Assert.AreEqual(byn.Account.Id, model.SelectedAccountId);
        Assert.IsFalse(work.HasUnsavedChanges);
        Assert.AreEqual(100m, eur.Balance);
        Assert.AreEqual(100m, byn.Balance);
        Assert.AreEqual(0, model.Payees.Count);

        Assert.IsTrue(model.RedoDraft());
        Assert.AreEqual(debit, model.PendingChanges.Single().Value);
        Assert.IsTrue(model.RedoDraft());
        Assert.AreEqual(credit, model.Rows.Single().Transaction);
        Assert.IsTrue(model.UndoDraft());
        var replacement = model.AddTransaction(new(Day, 3.21m, TransactionDirection.Credit, "Nouveau"));
        Assert.IsFalse(model.CanRedoDraft);
        work.Save();
        Assert.IsFalse(model.CanUndoDraft);
        Assert.IsFalse(model.CanRedoDraft);
        work.New("Fermer");
        work.Open(Pathname);
        var rows = MonetaFile.SearchOperations(Pathname, work.Model!.DocumentId, new(), 0, default).Rows;
        CollectionAssert.AreEquivalent(new[] { debit.Id, replacement.Id }, rows.Select(x => x.Id).ToArray());
    }

    [TestMethod]
    public void CompleteEditsRestoreExactRecordsAndCatalogueReferences()
    {
        using var work = CreateSaved();
        var model = work.Model!;
        var firstDraft = new TransactionDraft(Day, 3.14m, TransactionDirection.Debit, "Avant",
            "Tiers A", "Famille A", "Sous-famille A", "Carte", "Notes A");
        var first = model.AddTransaction(firstDraft);
        var before = model.CaptureDocument();
        var edit = new TransactionDraft(Day.AddDays(1), 8.19m, TransactionDirection.Credit, "Après",
            "Tiers B", "Famille B", "Sous-famille B", "Espèces", "Notes B");
        var changed = model.EditTransaction(first.Id, first.Revision, edit);
        var after = model.CaptureDocument();
        Assert.AreEqual(changed, model.EditTransaction(changed.Id, changed.Revision, edit));
        Assert.ThrowsException<ArgumentException>(() => model.EditTransaction(changed.Id, changed.Revision, edit with { Label = "" }));

        Assert.IsTrue(model.UndoDraft());
        Assert.AreEqual(first, model.Rows.Single().Transaction);
        CollectionAssert.AreEqual(before.Categories.ToArray(), model.Categories.ToArray());
        CollectionAssert.AreEqual(before.Payees.ToArray(), model.Payees.ToArray());
        CollectionAssert.AreEqual(before.PaymentMethods.ToArray(), model.PaymentMethods.ToArray());
        Assert.IsTrue(model.RedoDraft());
        Assert.AreEqual(changed, model.Rows.Single().Transaction);
        CollectionAssert.AreEqual(after.Categories.ToArray(), model.Categories.ToArray());
        CollectionAssert.AreEqual(after.Payees.ToArray(), model.Payees.ToArray());
        Assert.AreEqual(108.19m, model.SelectedAccount!.Balance);
        model.DeleteTransaction(changed.Id, changed.Revision);
        Assert.AreEqual(0, model.Rows.Count);
        Assert.IsTrue(model.UndoDraft());
        Assert.AreEqual(changed, model.Rows.Single().Transaction);
        Assert.IsTrue(model.RedoDraft());
        Assert.AreEqual(0, model.Rows.Count);
    }

    [TestMethod]
    public void BatchUndoRestoresMarkedEntryAndMulticurrencyTransferWithFeeTogether()
    {
        using var work = CreateSaved();
        var model = work.Model!;
        var entry = model.AddTransaction(new(Day, 6.25m, TransactionDirection.Credit, "Écriture fictive", Notes: "À conserver"));
        var transfer = model.CreateTransfer(CrossCurrency(model));
        work.Save();
        model.SetPointing([new(entry.Id, entry.Revision)], true, Day);
        work.Save();
        var original = model.GetTransfer(transfer.Value.Id);
        var originalEntry = model.Rows.Single(row => row.Transaction.Id == entry.Id).Transaction;
        var ledgerHash = MonetaFile.Inspect(Pathname).LedgerDigest;
        var oldBalances = model.Accounts.Select(account => account.Balance).ToArray();
        model.DeleteTransactions(model.Rows.Select(row => new TransactionSelection(row.Transaction.Id, row.Transaction.Revision)).ToArray());
        Assert.AreEqual(4, model.PendingChanges.Count);
        Assert.IsTrue(model.GetTransfer(transfer.Value.Id).Value.IsDeleted);
        model.SelectedAccount = model.Accounts[2];

        Assert.IsTrue(model.UndoDraft());
        Assert.IsFalse(model.CanUndoDraft);
        Assert.AreEqual(model.Accounts[2].Account.Id, model.SelectedAccountId);
        Assert.AreEqual(original, model.GetTransfer(transfer.Value.Id));
        CollectionAssert.AreEqual(oldBalances, model.Accounts.Select(account => account.Balance).ToArray());
        model.SelectedAccount = model.Accounts[0];
        Assert.AreEqual(originalEntry, model.Rows.Single(row => row.Transaction.Id == entry.Id).Transaction);
        Assert.AreEqual(100m - original.Debit.Amount + originalEntry.Amount, model.SelectedAccount!.Balance);
        Assert.AreEqual(106.25m, model.PointedBalance);
        Assert.AreEqual(ledgerHash, MonetaFile.Inspect(Pathname).LedgerDigest);

        Assert.IsTrue(model.RedoDraft());
        Assert.AreEqual(4, model.PendingChanges.Count);
        Assert.IsTrue(model.GetTransfer(transfer.Value.Id).Value.IsDeleted);
        work.Save();
        Assert.AreEqual(1L, MonetaFile.Inspect(Pathname).TransferCount);
    }

    [TestMethod]
    public void TransferUndoRestoresRevisionsAndRemovesOrReinstatesNewFees()
    {
        using var work = CreateSaved();
        var model = work.Model!;
        var draft = CrossCurrency(model) with { FeeAccountId = null, FeeAmount = 0 };
        var transfer = model.CreateTransfer(draft);
        Assert.IsTrue(model.UndoDraft());
        Assert.IsFalse(model.IsDirty);
        Assert.AreEqual(0, model.PendingChanges.Count);
        Assert.IsTrue(model.RedoDraft());
        Assert.AreEqual(transfer, model.GetTransfer(transfer.Value.Id));
        work.Save();

        var revised = model.EditTransfer(transfer.Value.Id, transfer.Value.Revision, CrossCurrency(model) with
        { CreditedAmount = 42.12m, ExchangeDate = Day.AddDays(-1), RateSource = "Taux déclaré fictif" });
        Assert.IsNotNull(revised.Fee);
        model.DeleteTransfer(revised.Value.Id, revised.Value.Revision);
        Assert.AreEqual(2, model.PendingChanges.Count);
        Assert.IsTrue(model.UndoDraft());
        Assert.AreEqual(revised, model.GetTransfer(transfer.Value.Id));
        Assert.IsTrue(model.UndoDraft());
        Assert.AreEqual(transfer, model.GetTransfer(transfer.Value.Id));
        Assert.AreEqual(100m, model.Accounts[2].Balance);
        Assert.IsTrue(model.RedoDraft());
        Assert.AreEqual(revised, model.GetTransfer(transfer.Value.Id));
        Assert.IsTrue(model.RedoDraft());
        Assert.AreEqual(2, model.PendingChanges.Count);
        Assert.IsTrue(model.GetTransfer(transfer.Value.Id).Value.IsDeleted);
    }

    [TestMethod]
    public void AccountHistoryRestoresOrderIdentityOpeningCurrencyAndArchiveStatus()
    {
        using var work = CreateSaved();
        var model = work.Model!;
        var original = model.CaptureDocument().Accounts.ToArray();
        var first = original[0];
        model.EditAccount(first.Id, new("Corrigé", "Livret", "Note"), model.CurrencyRegistry.Get("BYN"), -7m);
        model.EditAccount(first.Id, new("Corrigé", "Livret", "Note"), model.CurrencyRegistry.Get("BYN"), 3m);
        model.MoveAccount(first.Id, 1);
        model.SetAccountArchived(first.Id, true);
        model.SetAccountArchived(first.Id, false);
        var blank = model.AddAccount("Vierge", model.CurrencyRegistry.Get("EUR"), null, 0m, null).Account;
        model.DeleteEmptyAccount(blank.Id);
        Assert.IsTrue(model.UndoDraft());
        Assert.AreEqual(blank, model.Accounts.Last().Account);
        Assert.IsTrue(model.RedoDraft());
        var final = model.CaptureDocument().Accounts.ToArray();
        while (model.UndoDraft()) { }
        CollectionAssert.AreEqual(original, model.CaptureDocument().Accounts.ToArray());
        Assert.IsFalse(model.IsDirty);
        Assert.AreEqual(100m, model.Accounts[0].Balance);
        while (model.RedoDraft()) { }
        CollectionAssert.AreEqual(final, model.CaptureDocument().Accounts.ToArray());
        Assert.AreEqual(3m, model.Accounts.Single(account => account.Account.Id == first.Id).Balance);
        Assert.ThrowsException<InvalidOperationException>(() => model.DeleteEmptyAccount(first.Id));
        work.Save();
        CollectionAssert.AreEqual(final, MonetaFile.Inspect(Pathname).Accounts.ToArray());
    }

    [TestMethod]
    public void PointingDateUndoAndRedoLeaveFormalReconciliationOutsideTheJournal()
    {
        using var work = CreateSaved();
        var model = work.Model!;
        var saved = model.AddTransaction(new(Day, 5m, TransactionDirection.Credit, "Écriture fictive"));
        work.Save();
        model.SetPointing([new(saved.Id, saved.Revision)], true, Day);
        var marked = model.Rows.Single().Transaction;
        model.ChangeMarkingDate(new(marked.Id, marked.Revision), Day.AddDays(1));
        Assert.IsTrue(model.UndoDraft());
        Assert.AreEqual(marked, model.Rows.Single().Transaction);
        Assert.IsTrue(model.RedoDraft());
        Assert.AreEqual(Day.AddDays(1), model.Rows.Single().Transaction.MarkedOn);
        Assert.IsTrue(model.UndoDraft());
        Assert.IsTrue(model.UndoDraft());
        Assert.IsTrue(model.CanRedoDraft);
        Assert.IsFalse(model.IsDirty);
        var statement = model.StageReconciliation(new(Day, 105m), [saved.Id]);
        Assert.IsFalse(model.CanUndoDraft);
        Assert.IsFalse(model.CanRedoDraft);
        Assert.AreEqual(L.Get("UndoRedo.ReconciliationBoundary"), model.DraftHistoryNotice);
        Assert.IsTrue(model.IsDirty);
        work.Save();
        Assert.AreEqual(statement.Id, model.Rows.Single().Transaction.ReconciliationId);
    }

    [TestMethod]
    public void ScheduleOccurrenceAndTransferReplayAsOneDecisionWithoutDuplicates()
    {
        using var work = CreateSaved();
        var model = work.Model!;
        var terms = new ScheduleTerms(ScheduleKind.Transfer, model.Accounts[0].Account.Id, 1000, "Fictif",
            DestinationId: model.Accounts[1].Account.Id, DestinationMinor: 3200,
            FeeAccountId: model.Accounts[2].Account.Id, FeeMinor: 235);
        var plan = model.AddSchedule(terms, new(ScheduleUnit.Month), Day);
        work.Save();
        var occurrence = model.ScheduleCalendar().Between(Day, Day).Single();
        model.DeferScheduleOccurrence(occurrence, Day.AddDays(2));
        Assert.IsTrue(model.UndoDraft());
        Assert.AreEqual(occurrence, model.ScheduleCalendar().Between(Day, Day).Single());
        Assert.IsTrue(model.RedoDraft());
        var deferred = model.ScheduleCalendar().Between(Day.AddDays(2), Day.AddDays(2)).Single();
        model.PostScheduleOccurrence(deferred, terms, Day.AddDays(2), "Source déclarée fictive");
        var posted = model.ScheduleHistory.Last();
        var linked = model.GetTransfer(posted.TransferId!.Value);
        Assert.IsTrue(model.UndoDraft());
        Assert.AreEqual(1, model.ScheduleHistory.Count);
        Assert.AreEqual(deferred, model.ScheduleCalendar().Between(Day.AddDays(2), Day.AddDays(2)).Single());
        Assert.AreEqual(0, model.PendingTransfers.Count);
        Assert.AreEqual(0, model.PendingChanges.Count);
        Assert.IsTrue(model.RedoDraft());
        Assert.AreEqual(posted, model.ScheduleHistory.Last());
        Assert.AreEqual(linked, model.GetTransfer(posted.TransferId.Value));
        Assert.ThrowsException<InvalidOperationException>(() => model.PostScheduleOccurrence(deferred, terms, Day.AddDays(2)));
        work.Save();
        var snapshot = MonetaFile.Inspect(Pathname);
        Assert.AreEqual(3L, snapshot.OperationCount);
        Assert.AreEqual(1L, snapshot.TransferCount);
        Assert.AreEqual(posted, snapshot.ScheduleHistory.Single(item => item.PlanId == plan.Id && item.Outcome == ScheduleOutcome.Posted));
    }

    [TestMethod]
    public void FailedCursorAndExternalSaveLeaveDraftsAndHistoryInPlace()
    {
        using var work = CreateSaved();
        var model = work.Model!;
        var entry = model.AddTransaction(new(Day, 1m, TransactionDirection.Credit, "Fictif"));
        Assert.IsTrue(model.UndoDraft());
        ExecuteOutside("UPDATE Document SET name='Document externe';");
        Assert.ThrowsException<DocumentException>(() => model.RedoDraft());
        Assert.IsFalse(model.IsDirty);
        Assert.IsTrue(model.CanRedoDraft);
        Assert.AreEqual(0, model.Rows.Count);

        work.New("Fermer");
        work.Open(Pathname);
        model = work.Model!;
        entry = model.AddTransaction(new(Day, 1m, TransactionDirection.Credit, "Nouvelle copie"));
        ExecuteOutside("UPDATE Document SET name='Autre document externe';");
        Assert.ThrowsException<DocumentException>(() => model.UndoDraft());
        Assert.ThrowsException<DocumentException>(() => work.Save());
        Assert.IsTrue(model.CanUndoDraft);
        Assert.AreEqual(entry, model.PendingChanges.Single().Value);
        Assert.AreEqual(entry, model.Rows.Single().Transaction);
        Assert.AreEqual(0L, MonetaFile.Inspect(Pathname).OperationCount);
    }

    [TestMethod]
    public void PageFailureDoesNotPublishPartOfAnUndoOrRedo()
    {
        using (var work = CreateSaved())
        {
            var model = work.Model!;
            model.AddAccount("Deuxième EUR", model.CurrencyRegistry.Get("EUR"), null, 0m, null);
            model.SelectedAccount = model.Accounts[0];
            work.Save();
        }
        using var file = MonetaFile.Open(Pathname);
        var source = new FailingLedger(file);
        var view = new MainViewModel(file.Snapshot, source);
        var original = view.Accounts.Select(account => account.Balance).ToArray();
        var transfer = view.CreateTransfer(new(view.Accounts[0].Account.Id, view.Accounts[3].Account.Id, Day, 10.01m, 10.01m));
        var applied = view.Accounts.Select(account => account.Balance).ToArray();
        source.Blocked = view.Accounts[3].Account.Id;
        Assert.ThrowsException<IOException>(() => view.UndoDraft());
        Assert.IsTrue(view.CanUndoDraft);
        Assert.IsFalse(view.CanRedoDraft);
        Assert.AreEqual(transfer, view.GetTransfer(transfer.Value.Id));
        CollectionAssert.AreEqual(applied, view.Accounts.Select(account => account.Balance).ToArray());
        source.Blocked = null;
        Assert.IsTrue(view.UndoDraft());
        source.Blocked = view.Accounts[3].Account.Id;
        Assert.ThrowsException<IOException>(() => view.RedoDraft());
        Assert.IsFalse(view.CanUndoDraft);
        Assert.IsTrue(view.CanRedoDraft);
        Assert.IsFalse(view.IsDirty);
        Assert.AreEqual(0, view.PendingChanges.Count);
        CollectionAssert.AreEqual(original, view.Accounts.Select(account => account.Balance).ToArray());
        source.Blocked = null;
        Assert.IsTrue(view.RedoDraft());
        Assert.AreEqual(transfer, view.GetTransfer(transfer.Value.Id));
    }

    [TestMethod]
    public void BudgetActionsReplayAndFrozenProofCutsBothHistories()
    {
        using var work = CreateSaved();
        var model = work.Model!;
        var account = model.Accounts[0].Account;
        model.AddTransaction(new(Day, 10m, TransactionDirection.Debit, "Catégorisation", CategoryName: "Famille fictive"));
        work.Save();
        var plan = new BudgetPlan(Guid.NewGuid(), "Budget fictif", new(Day.Year, Day.Month, 1),
            account.Currency.Code, 3000, [account.Id], [model.Categories.Single().Id]);
        model.PutBudget(plan);
        model.PutBudget(plan with { PlannedMinor = 4000 });
        model.RemoveBudget(plan.Id);
        Assert.IsTrue(model.UndoDraft());
        Assert.AreEqual(4000L, model.Budgets.Single().PlannedMinor);
        Assert.IsTrue(model.UndoDraft());
        Assert.AreEqual(3000L, model.Budgets.Single().PlannedMinor);
        Assert.IsTrue(model.CanUndoDraft);
        Assert.IsTrue(model.CanRedoDraft);
        var criteria = new ReportCriteria(Day, Day, [account.Id], false, null, account.Currency, RateProvider.Nbrb);
        var proof = FrozenReport.Create("Preuve fictive", new(ReportContent.CurrentVersion, criteria, [], [], []));
        model.AddFrozenReport(proof);
        Assert.IsFalse(model.CanUndoDraft);
        Assert.IsFalse(model.CanRedoDraft);
        Assert.AreEqual(L.Get("UndoRedo.FrozenBoundary"), model.DraftHistoryNotice);
        model.RemoveBudget(plan.Id);
        Assert.IsTrue(model.UndoDraft());
        Assert.IsTrue(model.IsDirty);
        Assert.AreEqual(proof, model.FrozenReports.Single());
        work.Save();
        Assert.AreEqual(proof.Sha256, MonetaFile.Inspect(Pathname).FrozenReports.Single().Sha256);
    }

    [TestMethod]
    public void BoundedHistoryDoesNotEraseFinancialDraftsAndBackupDoesNotClearRedo()
    {
        using var work = CreateSaved();
        var model = work.Model!;
        for (var index = 0; index < 205; index++)
            model.EditAccount(model.Accounts[0].Account.Id, new($"Fictif {index}", null, null));
        Assert.AreEqual(L.Get("UndoRedo.OlderEntries"), model.DraftHistoryNotice);
        var restored = 0;
        while (model.UndoDraft()) restored++;
        Assert.AreEqual(200, restored);
        Assert.AreEqual("Fictif 4", model.Accounts[0].Name);
        Assert.IsTrue(work.HasUnsavedChanges);
        work.Save();
        Assert.IsFalse(model.CanRedoDraft);
        model.AddTransaction(new(Day, 1m, TransactionDirection.Credit, "Brouillon fictif"));
        Assert.IsTrue(model.UndoDraft());
        var backup = Path.Combine(_directory, "sauvegarde.moneta");
        work.Backup(backup);
        Assert.IsTrue(model.CanRedoDraft);
        work.New("Autre dossier");
        Assert.IsFalse(model.CanRedoDraft);
        Assert.IsFalse(work.Model!.CanRedoDraft);
    }

    [TestMethod]
    public void OneOversizedActionClearsTheJournalWithoutDiscardingTheDraft()
    {
        var saved = FinancialDocument.New("Historique volumineux fictif");
        var currency = saved.Currencies.Single(item => item.Code == "EUR");
        var first = new Account(Guid.NewGuid(), "Premier", currency, 100m);
        var last = new Account(Guid.NewGuid(), "Dernier", currency, 200m);
        var accounts = new List<Account> { first };
        // Moving past hidden accounts changes one contiguous slice of the order in the journal.
        for (var index = 0; index < 2200; index++)
            accounts.Add(new(Guid.NewGuid(), $"Archivé {index}", currency, 0m)
            {
                IsArchived = true, Notes = new string('a', 2000)
            });
        accounts.Add(last);
        var model = new MainViewModel(saved with { Accounts = accounts, SelectedAccountId = first.Id });
        model.EditAccount(first.Id, new("Premier brouillon", null, null));
        model.EditAccount(last.Id, new("Autre brouillon", null, null));
        Assert.IsTrue(model.UndoDraft());
        Assert.IsTrue(model.CanUndoDraft);
        Assert.IsTrue(model.CanRedoDraft);

        model.MoveAccount(first.Id, 1);

        Assert.AreEqual(L.Get("UndoRedo.Oversized"), model.DraftHistoryNotice);
        Assert.IsFalse(model.UndoDraft());
        Assert.IsFalse(model.RedoDraft());
        Assert.IsTrue(model.IsDirty);
        Assert.AreEqual(last.Id, model.Accounts[0].Account.Id);
        Assert.AreEqual(first.Id, model.Accounts[^1].Account.Id);
        Assert.AreEqual("Premier brouillon", model.Accounts[^1].Name);
        Assert.AreEqual(100m, model.Accounts[^1].Balance);
        Assert.AreEqual(200m, model.Accounts[0].Balance);
        CollectionAssert.AreEqual(accounts.Skip(1).SkipLast(1).ToArray(),
            model.Accounts.Skip(1).SkipLast(1).Select(summary => summary.Account).ToArray());
    }

    private DocumentWorkspace CreateSaved()
    {
        var work = new DocumentWorkspace();
        work.New("Mission 29 fictive");
        var model = work.Model!;
        foreach (var code in new[] { "EUR", "BYN", "RUB" })
            model.AddAccount(code, model.CurrencyRegistry.Get(code), null, 100m, null);
        model.SelectedAccount = model.Accounts[0];
        work.Save(Pathname);
        return work;
    }

    private static TransferDraft CrossCurrency(MainViewModel model) =>
        new(model.Accounts[0].Account.Id, model.Accounts[1].Account.Id, Day, 10.11m, 34.21m, "Référence fictive",
            "Note fictive", Day, "Taux déclaré fictif", model.Accounts[2].Account.Id, 1.23m);

    private void ExecuteOutside(string sql)
    {
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = Pathname, Pooling = false }.ToString());
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private sealed class FailingLedger(ILedgerSource source) : ILedgerSource
    {
        public Guid? Blocked { get; set; }

        public LedgerPage ReadPage(Account account, int offset, int pageSize, IReadOnlyCollection<TransactionChange> pending,
            Guid? anchorId = null, bool newestFirst = false) => account.Id == Blocked
            ? throw new IOException("Lecture fictive interrompue.")
            : source.ReadPage(account, offset, pageSize, pending, anchorId, newestFirst);
    }
}
