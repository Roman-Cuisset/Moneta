using System.Globalization;
using System.IO;
using System.Text;
using Microsoft.Data.Sqlite;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moneta.App;
using Moneta.Core;
using Moneta.Core.Presentation;
using Moneta.Infrastructure;
using Moneta.Infrastructure.Exports;
using Moneta.Infrastructure.Storage;

namespace Moneta.Tests;

/// <summary>
/// Mission 51 non-regression & empirical reproduction suite covering:
/// AUD-001, AUD-004, AUD-005, AUD-006, AUD-011, AUD-023, AUD-024, AUD-031, AUD-034, AUD-036, AUD-046.
/// Strictly synthetic isolated data; never accesses personal Moneta folders or real settings.json.
/// </summary>
[TestClass]
public sealed class Mission51IntegrityAndConcurrencyTests
{
    private const string SyntheticPass = "Synthetic M51 passphrase 2026!";
    private const string SyntheticPass2 = "Updated M51 passphrase 2026!!";
    private static readonly Currency Eur = new CurrencyRegistry().Get("EUR");
    private static readonly Currency Usd = CurrencyCatalog.TryGet("USD", out var usdDef) ? usdDef!.ToCurrency() : new("USD", "US Dollar", 2);

    private string _root = null!;

    [TestInitialize]
    public void Init()
    {
        L.SetLocale(L.French, L.French);
        _root = Path.Combine(Path.GetTempPath(), "MonetaM51Tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    [TestCleanup]
    public void Cleanup()
    {
        try
        {
            if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private string FileIn(string name) => Path.Combine(_root, name);

    // =========================================================================
    // AUD-001: Plain SaveAs must preserve staged attachments (Add/Rename/Remove)
    // and failure during Create+Attachments must not leak handles/locks.
    // =========================================================================

    [TestMethod]
    public void Aud001_PlainSaveAs_PreservesStagedAttachmentAddRenameRemove()
    {
        var src = FileIn("aud001-orig.moneta");
        var dst = FileIn("aud001-copy.moneta");

        var acc = new Account(Guid.NewGuid(), "Checking", Eur, 1000m) with
        {
            Coordinates = new BankCoordinates(BankCode: "12345", NationalAccount: "9876543210")
        };
        var doc = FinancialDocument.New("AUD-001 Synthetic") with { Accounts = [acc], SelectedAccountId = acc.Id };
        var tx = new Transaction(Guid.NewGuid(), acc.Id, new(2026, 3, 1), "Receipt test", new Payee(""), new Category(""),
            25m, Eur, TransactionDirection.Debit, ReconciliationStatus.Unmarked, "");
        using (var created = MonetaFile.Create(src, doc, [new TransactionChange(tx, 0)]))
        {
            var existingBytes = Encoding.UTF8.GetBytes("%PDF-1.4 existing invoice");
            var toRemoveBytes = Encoding.UTF8.GetBytes("%PDF-1.4 obsolete");
            created.Save(created.Snapshot, [], ReconciliationBatch.Empty, [], [
                new AttachmentEdit.Add(Guid.NewGuid(), tx.Id, "existing.pdf", existingBytes.Length, new MemoryStream(existingBytes)),
                new AttachmentEdit.Add(Guid.NewGuid(), tx.Id, "obsolete.pdf", toRemoveBytes.Length, new MemoryStream(toRemoveBytes))
            ]);
        }

        using var ws = new DocumentWorkspace();
        ws.Open(src);
        var initial = ws.GetAttachmentsForTransaction(tx.Id);
        var existingAtt = initial.Single(a => a.Name == "existing.pdf");
        var obsoleteAtt = initial.Single(a => a.Name == "obsolete.pdf");

        var stagedBytes = Encoding.UTF8.GetBytes("%PDF-1.4 newly staged receipt");
        var added = ws.StageAttachmentAdd(tx.Id, "staged.pdf", stagedBytes);
        ws.StageAttachmentRename(existingAtt.Id, tx.Id, "renamed.pdf");
        ws.StageAttachmentRemove(obsoleteAtt.Id, tx.Id);

        var outcome = ws.SaveWithOutcome(dst);
        Assert.AreEqual(SaveState.Committed, outcome.State);
        Assert.IsTrue(outcome.IsNewCopy);
        Assert.IsFalse(ws.HasUnsavedChanges);
        Assert.AreEqual(0, ws.PendingAttachments.Count);

        var inWorkspace = ws.GetAttachmentsForTransaction(tx.Id);
        Assert.AreEqual(2, inWorkspace.Count);
        ws.Close();

        // Reopen SaveAs copy from disk and verify attachments & SHA-256 digests
        using var reopenedCopy = MonetaFile.Open(dst);
        var onDisk = reopenedCopy.ListAttachments(tx.Id);
        Assert.AreEqual(2, onDisk.Count);
        Assert.IsTrue(onDisk.Any(a => a.Name == "staged.pdf" && a.Sha256 == added.Sha256));
        Assert.IsTrue(onDisk.Any(a => a.Name == "renamed.pdf" && a.Sha256 == existingAtt.Sha256));
        Assert.IsFalse(onDisk.Any(a => a.Id == obsoleteAtt.Id));

        // Original source file must remain untouched
        using var reopenedOrig = MonetaFile.Open(src);
        var origDisk = reopenedOrig.ListAttachments(tx.Id);
        Assert.AreEqual(2, origDisk.Count);
        Assert.IsTrue(origDisk.Any(a => a.Name == "existing.pdf"));
        Assert.IsTrue(origDisk.Any(a => a.Name == "obsolete.pdf"));
    }

    [TestMethod]
    public void Aud001_NewDocumentSaveWithInvalidAttachment_DoesNotPublishOrLeakLock()
    {
        var dst = FileIn("aud001-new-fail.moneta");
        using var ws = new DocumentWorkspace();
        ws.New("AUD-001 New Fail");
        ws.Model!.AddAccount(new AccountProperties("Main", null, null, null, null, null), Eur, 100m);
        var tx = ws.Model!.AddTransaction(new TransactionDraft(new(2026, 3, 2), 10m, TransactionDirection.Debit, "Op"));

        // Stage an attachment for a NON-EXISTENT transaction ID so attachment application MUST fail
        var bogusTxId = Guid.NewGuid();
        ws.StageAttachmentAdd(bogusTxId, "orphan.pdf", Encoding.UTF8.GetBytes("%PDF-1.4 orphan"));

        Assert.ThrowsException<DocumentException>(() => ws.SaveWithOutcome(dst));
        Assert.AreEqual(SaveState.Failed, ws.LastSaveState);
        Assert.IsNull(ws.FilePath);
        Assert.IsTrue(ws.HasPendingAttachments, "Pending attachments must stay intact on failed save.");
        Assert.IsFalse(File.Exists(dst), "Failed initial save must not leave a half-written destination file.");
        Assert.IsFalse(File.Exists(dst + ".lock"), "Failed initial save must release its .lock file.");

        // After undoing the invalid attachment and attaching to the real transaction, saving to the SAME path must succeed (no leaked lock)
        ws.ClearPendingAttachments();
        var goodPayload = Encoding.UTF8.GetBytes("%PDF-1.4 valid");
        ws.StageAttachmentAdd(tx.Id, "valid.pdf", goodPayload);
        var outcome = ws.SaveWithOutcome(dst);
        Assert.AreEqual(SaveState.Committed, outcome.State);
        ws.Close();

        using var reopened = MonetaFile.Open(dst);
        Assert.AreEqual(1, reopened.ListAttachments(tx.Id).Count);
    }

    // =========================================================================
    // AUD-005: Deleting middle/any empty account (N=3, N=5) plain & protected
    // =========================================================================

    [TestMethod]
    [DataRow(3, 0, false)]
    [DataRow(3, 1, false)]
    [DataRow(3, 2, false)]
    [DataRow(5, 2, false)]
    [DataRow(3, 1, true)]
    [DataRow(5, 2, true)]
    public void Aud005_DeleteEmptyAccountAtAnyIndex_SavesAndReopens(int totalAccounts, int indexToDelete, bool isProtected)
    {
        var path = FileIn($"aud005-n{totalAccounts}-del{indexToDelete}-p{isProtected}.moneta");
        var accounts = Enumerable.Range(0, totalAccounts)
            .Select(i => new Account(Guid.NewGuid(), $"Account {i}", Eur, 0m))
            .ToArray();
        var doc = FinancialDocument.New("AUD-005 Synthetic") with
        {
            Accounts = accounts,
            SelectedAccountId = accounts[0].Id
        };
        if (isProtected)
            MonetaFile.CreateProtected(path, doc, SyntheticPass).Dispose();
        else
            MonetaFile.Create(path, doc).Dispose();

        using (var ws = new DocumentWorkspace())
        {
            if (isProtected) ws.OpenProtected(path, SyntheticPass);
            else ws.Open(path);

            var removedId = accounts[indexToDelete].Id;
            ws.Model!.DeleteEmptyAccount(removedId);
            ws.Save();
            Assert.AreEqual(totalAccounts - 1, ws.Model.Accounts.Count);
            Assert.IsFalse(ws.Model.Accounts.Any(a => a.Account.Id == removedId));
        }

        using var reopened = isProtected ? MonetaFile.OpenProtected(path, SyntheticPass) : MonetaFile.Open(path);
        Assert.AreEqual(totalAccounts - 1, reopened.Snapshot.Accounts.Count);
        var expectedNames = accounts.Where((_, i) => i != indexToDelete).Select(a => a.Name).ToArray();
        CollectionAssert.AreEqual(expectedNames, reopened.Snapshot.Accounts.Select(a => a.Name).ToArray());
    }

    // =========================================================================
    // AUD-006: RuleEngine.PreviewBatch + ApplyRuleBatch + Save + Reopen + Undo
    // =========================================================================

    [TestMethod]
    public void Aud006_ApplyRuleBatch_SetsCatalogIdsIncrementsRevisionAndSaves()
    {
        var path = FileIn("aud006-rules.moneta");
        var acc = new Account(Guid.NewGuid(), "Main", Eur, 1000m);
        var catFood = new LedgerCategory(Guid.NewGuid(), "Alimentation");
        var subMarket = new LedgerCategory(Guid.NewGuid(), "Supermarché", catFood.Id);
        var catOther = new LedgerCategory(Guid.NewGuid(), "Divers");
        var subOther = new LedgerCategory(Guid.NewGuid(), "Autres", catOther.Id);
        var payee = new LedgerPayee(Guid.NewGuid(), "Supermarché Central");
        var method = new PaymentMethod(Guid.NewGuid(), "Carte bancaire");
        var rule = new CategoryRule(Guid.NewGuid(), "Auto Food", 0, true,
            new RuleConditions(LabelOperator: RuleTextOperator.Contains, LabelValue: "CARREFOUR"),
            CategoryId: catFood.Id, SubcategoryId: subMarket.Id, PayeeId: payee.Id, PaymentMethodId: method.Id,
            CreatedUtc: DateTimeOffset.UtcNow, ModifiedUtc: DateTimeOffset.UtcNow);
        var doc = FinancialDocument.New("AUD-006 Synthetic") with
        {
            Accounts = [acc],
            SelectedAccountId = acc.Id,
            Categories = [catFood, subMarket, catOther, subOther],
            Payees = [payee],
            PaymentMethods = [method],
            CategoryRules = [rule]
        };
        MonetaFile.Create(path, doc).Dispose();

        Guid txId;
        using (var ws = new DocumentWorkspace())
        {
            ws.Open(path);
            var tx = ws.Model!.AddTransaction(new TransactionDraft(new(2026, 3, 5), 42m, TransactionDirection.Debit, "CB CARREFOUR PARIS"));
            txId = tx.Id;
            ws.Save();

            var committed = ws.Model.Rows.Single().Transaction;
            var preview = RuleEngine.PreviewBatch(ws.Model.CategoryRules, [committed], ws.Model.CaptureDocument(),
                new HashSet<Guid>(), new HashSet<Guid>(), overwriteExistingCategory: false, CultureInfo.InvariantCulture);
            var applied = ws.Model.ApplyRuleBatch(preview);
            Assert.AreEqual(1, applied);

            var pending = ws.Model.PendingChanges.Single();
            Assert.AreEqual(committed.Revision + 1, pending.Value.Revision);
            Assert.AreEqual(committed.Revision, pending.ExpectedRevision);
            Assert.AreEqual(catFood.Id, pending.Value.CategoryId);
            Assert.AreEqual(subMarket.Id, pending.Value.SubcategoryId);
            Assert.AreEqual(payee.Id, pending.Value.PayeeId);
            Assert.AreEqual(method.Id, pending.Value.PaymentMethodId);
            Assert.IsTrue(pending.Value.ModifiedUtc >= committed.ModifiedUtc);

            // Undo & Redo must work cleanly before saving
            Assert.IsTrue(ws.Model.UndoDraft());
            Assert.AreEqual(0, ws.Model.PendingChanges.Count);
            Assert.IsTrue(ws.Model.RedoDraft());
            Assert.AreEqual(1, ws.Model.PendingChanges.Count);

            ws.Save();
        }

        using var reopened = MonetaFile.Open(path);
        var saved = reopened.GetTransaction(txId);
        Assert.IsNotNull(saved);
        Assert.AreEqual(catFood.Id, saved.CategoryId);
        Assert.AreEqual(subMarket.Id, saved.SubcategoryId);
        Assert.AreEqual(payee.Id, saved.PayeeId);
        Assert.AreEqual(method.Id, saved.PaymentMethodId);
        Assert.AreEqual("Alimentation", saved.Category.Name);
        Assert.AreEqual("Supermarché", saved.Category.Subcategory);
        Assert.AreEqual("Supermarché Central", saved.Payee.Name);
        Assert.AreEqual("Carte bancaire", saved.PaymentMode);
    }

    // =========================================================================
    // AUD-011: Attachments vs DeleteTransfer, MoveBatch, ConvertToTransfer, Undo
    // =========================================================================

    [TestMethod]
    public void Aud011_DeleteTransferWithAttachmentOnCreditOrFeeLeg_BlockedBeforeMutation()
    {
        var path = FileIn("aud011-del-transfer.moneta");
        var a1 = new Account(Guid.NewGuid(), "Source", Eur, 1000m);
        var a2 = new Account(Guid.NewGuid(), "Target", Eur, 0m);
        var doc = FinancialDocument.New("AUD-011 Transfer") with { Accounts = [a1, a2], SelectedAccountId = a1.Id };
        MonetaFile.Create(path, doc).Dispose();

        using var ws = new DocumentWorkspace();
        ws.Open(path);
        var tr = ws.Model!.CreateTransfer(new TransferDraft(a1.Id, a2.Id, new(2026, 3, 1), 100m, 100m, "Transfer", "", FeeAccountId: a1.Id, FeeAmount: 2m));
        ws.StageAttachmentAdd(tr.Credit.Id, "proof.pdf", Encoding.UTF8.GetBytes("%PDF-1.4 proof"));
        ws.Save();

        var reloadedTr = ws.Model.GetTransfer(tr.Value.Id);
        // Deleting transfer directly OR deleting via Debit leg MUST be blocked before mutating memory!
        Assert.ThrowsException<InvalidOperationException>(() => ws.Model.DeleteTransfer(reloadedTr.Value.Id, reloadedTr.Value.Revision));
        Assert.ThrowsException<InvalidOperationException>(() => ws.Model.DeleteTransactions([new TransactionSelection(reloadedTr.Debit.Id, reloadedTr.Debit.Revision)]));
        Assert.IsFalse(ws.HasUnsavedChanges, "Blocked deletion must leave workspace completely clean.");

        // After staging attachment removal, deletion and Ctrl+S must succeed!
        var att = ws.GetAttachmentsForTransaction(reloadedTr.Credit.Id).Single();
        ws.StageAttachmentRemove(att.Id, reloadedTr.Credit.Id);
        ws.Model.DeleteTransfer(reloadedTr.Value.Id, reloadedTr.Value.Revision);
        ws.Save();
    }

    [TestMethod]
    public void Aud011_MoveBatchWithCommittedAndStagedAttachments_MovesAttachmentsAndSupportsUndoSave()
    {
        var path = FileIn("aud011-move.moneta");
        var a1 = new Account(Guid.NewGuid(), "A1", Eur, 500m);
        var a2 = new Account(Guid.NewGuid(), "A2", Eur, 0m);
        var doc = FinancialDocument.New("AUD-011 Move") with { Accounts = [a1, a2], SelectedAccountId = a1.Id };
        MonetaFile.Create(path, doc).Dispose();

        var committedBytes = Encoding.UTF8.GetBytes("%PDF-1.4 committed receipt");
        var stagedBytes = Encoding.UTF8.GetBytes("%PDF-1.4 staged receipt");
        Guid movedTxId;
        string committedSha;
        string stagedSha;

        using (var ws = new DocumentWorkspace())
        {
            ws.Open(path);
            var tx = ws.Model!.AddTransaction(new TransactionDraft(new(2026, 3, 2), 50m, TransactionDirection.Debit, "Move me"));
            var cItem = ws.StageAttachmentAdd(tx.Id, "committed.pdf", committedBytes);
            committedSha = cItem.Sha256;
            ws.Save();

            var reloaded = ws.Model.Rows.Single().Transaction;
            var sItem = ws.StageAttachmentAdd(reloaded.Id, "staged.pdf", stagedBytes);
            stagedSha = sItem.Sha256;

            ws.Model.MoveBatch([new TransactionSelection(reloaded.Id, reloaded.Revision)], a2.Id);
            var newTx = ws.Model.PendingChanges.Single(c => !c.Value.IsDeleted).Value;
            movedTxId = newTx.Id;
            Assert.AreEqual(0, ws.GetAttachmentCount(reloaded.Id));
            Assert.AreEqual(2, ws.GetAttachmentCount(movedTxId));

            // Undo move -> attachments must return to original transaction
            Assert.IsTrue(ws.Model.UndoDraft());
            Assert.AreEqual(2, ws.GetAttachmentCount(reloaded.Id));
            Assert.AreEqual(0, ws.GetAttachmentCount(movedTxId));

            // Redo move -> attachments move back to new transaction and Save succeeds
            Assert.IsTrue(ws.Model.RedoDraft());
            Assert.AreEqual(0, ws.GetAttachmentCount(reloaded.Id));
            Assert.AreEqual(2, ws.GetAttachmentCount(movedTxId));

            ws.Save();
        }

        using var reopened = MonetaFile.Open(path);
        var diskAtts = reopened.ListAttachments(movedTxId);
        Assert.AreEqual(2, diskAtts.Count);
        Assert.IsTrue(diskAtts.Any(a => a.Name == "committed.pdf" && a.Sha256 == committedSha));
        Assert.IsTrue(diskAtts.Any(a => a.Name == "staged.pdf" && a.Sha256 == stagedSha));
    }

    [TestMethod]
    public void Aud011_ConvertToTransferWithAttachment_TransfersAttachmentAndSaves()
    {
        var path = FileIn("aud011-convert.moneta");
        var a1 = new Account(Guid.NewGuid(), "A1", Eur, 500m);
        var a2 = new Account(Guid.NewGuid(), "A2", Eur, 0m);
        var doc = FinancialDocument.New("AUD-011 Convert") with { Accounts = [a1, a2], SelectedAccountId = a1.Id };
        MonetaFile.Create(path, doc).Dispose();

        Guid debitLegId;
        using (var ws = new DocumentWorkspace())
        {
            ws.Open(path);
            var tx = ws.Model!.AddTransaction(new TransactionDraft(new(2026, 3, 2), 80m, TransactionDirection.Debit, "Wire"));
            ws.StageAttachmentAdd(tx.Id, "wire.pdf", Encoding.UTF8.GetBytes("%PDF-1.4 wire"));
            ws.Save();

            var reloaded = ws.Model.Rows.Single().Transaction;
            var converted = ws.Model.ConvertToTransfer(
                new TransactionSelection(reloaded.Id, reloaded.Revision),
                new TransferDraft(a1.Id, a2.Id, reloaded.Date, 80m, 80m, "Wire", ""));
            debitLegId = converted.Debit.Id;
            Assert.AreEqual(0, ws.GetAttachmentCount(reloaded.Id));
            Assert.AreEqual(1, ws.GetAttachmentCount(debitLegId));
            ws.Save();
        }

        using var reopened = MonetaFile.Open(path);
        var diskAtts = reopened.ListAttachments(debitLegId);
        Assert.AreEqual(1, diskAtts.Count);
        Assert.AreEqual("wire.pdf", diskAtts[0].Name);
    }

    [TestMethod]
    public void Aud011_UndoTransactionCreationWithStagedAttachment_BlockedCleanly()
    {
        var path = FileIn("aud011-undo-add.moneta");
        var a1 = new Account(Guid.NewGuid(), "A1", Eur, 500m);
        var doc = FinancialDocument.New("AUD-011 Undo") with { Accounts = [a1], SelectedAccountId = a1.Id };
        MonetaFile.Create(path, doc).Dispose();

        using var ws = new DocumentWorkspace();
        ws.Open(path);
        var tx = ws.Model!.AddTransaction(new TransactionDraft(new(2026, 3, 2), 30m, TransactionDirection.Debit, "New Op"));
        ws.StageAttachmentAdd(tx.Id, "doc.pdf", Encoding.UTF8.GetBytes("%PDF-1.4 doc"));

        // Undoing creation of tx while a staged attachment targets tx must fail cleanly without leaving orphan staged edits!
        Assert.ThrowsException<InvalidOperationException>(() => ws.Model.UndoDraft());
        Assert.AreEqual(1, ws.Model.PendingChanges.Count);
        // Save must still succeed cleanly
        ws.Save();
    }

    // =========================================================================
    // AUD-023: Accounts referenced by Portfolios, Loans, Rules + Loan currency
    // =========================================================================

    [TestMethod]
    public void Aud023_AccountsReferencedByPortfolioLoanOrRule_CannotBeDeletedOrChangeCurrency()
    {
        var path = FileIn("aud023-refs.moneta");
        var aMain = new Account(Guid.NewGuid(), "Main", Eur, 100m);
        var aCash = new Account(Guid.NewGuid(), "BrokerCash", Eur, 0m);
        var aDebt = new Account(Guid.NewGuid(), "MortgageDebt", Eur, 0m);
        var aRule = new Account(Guid.NewGuid(), "RuleAcc", Eur, 0m);
        var cat = new LedgerCategory(Guid.NewGuid(), "Food");
        var portfolio = new InvestmentPortfolio(Guid.NewGuid(), "PEA", "EUR", InvestmentCostMethod.Fifo, true, aCash.Id);
        var loan = new LoanTerms(Guid.NewGuid(), "Mortgage", "EUR", 100_000_00, 0.03m, 120, new(2026, 1, 1),
            LoanFrequency.Monthly, LoanAmortizationKind.ConstantPayment, DebtAccountId: aDebt.Id, PaymentAccountId: aMain.Id,
            CreatedUtc: DateTimeOffset.UtcNow, ModifiedUtc: DateTimeOffset.UtcNow);
        var rule = new CategoryRule(Guid.NewGuid(), "Only RuleAcc", 0, true,
            new RuleConditions(AccountIds: [aRule.Id]), CategoryId: cat.Id,
            CreatedUtc: DateTimeOffset.UtcNow, ModifiedUtc: DateTimeOffset.UtcNow);

        var doc = FinancialDocument.New("AUD-023 Synthetic") with
        {
            Currencies = [Eur, Usd],
            Accounts = [aMain, aCash, aDebt, aRule],
            SelectedAccountId = aMain.Id,
            Categories = [cat],
            Investments = new([portfolio], [], [], []),
            Loans = [loan],
            CategoryRules = [rule]
        };
        MonetaFile.Create(path, doc).Dispose();

        using var ws = new DocumentWorkspace();
        ws.Open(path);

        foreach (var protectedId in new[] { aCash.Id, aDebt.Id, aRule.Id })
        {
            var usage = ws.Model!.DescribeAccount(protectedId);
            Assert.IsNotNull(usage.DeletionBlocker, $"DeletionBlocker must be non-null for account {protectedId}.");
            Assert.IsNotNull(usage.CurrencyBlocker, $"CurrencyBlocker must be non-null for account {protectedId}.");
            Assert.ThrowsException<InvalidOperationException>(() => ws.Model.DeleteEmptyAccount(protectedId));
            Assert.ThrowsException<InvalidOperationException>(() =>
                ws.Model.EditAccount(protectedId, new AccountProperties("Renamed", null, null, null, null, null), Usd, 0m));
        }

        // LoanTerms must also reject mismatched currency accounts!
        var usdAccount = new Account(Guid.NewGuid(), "USD Acc", Usd, 0m);
        var docWithUsd = doc with { Accounts = [aMain, usdAccount] };
        var badLoan = loan with { DebtAccountId = usdAccount.Id };
        Assert.ThrowsException<ArgumentException>(() => badLoan.Validate(docWithUsd));
    }

    // =========================================================================
    // AUD-024: Protected check numbering + SQL prefilter + Export Label/Details
    // =========================================================================

    [TestMethod]
    public void Aud024_ProtectedCheckNumbering_SqlPrefilter_AndExportLabelFallback()
    {
        var path = FileIn("aud024-prot-checks.moneta");
        var acc = new Account(Guid.NewGuid(), "Checking", Eur, 1000m) with
        {
            Coordinates = new BankCoordinates(BankCode: "12345", NationalAccount: "9876543210")
        };
        var doc = FinancialDocument.New("AUD-024 Checks") with { Accounts = [acc], SelectedAccountId = acc.Id };
        MonetaFile.CreateProtected(path, doc, SyntheticPass).Dispose();

        using (var ws = new DocumentWorkspace())
        {
            ws.OpenProtected(path, SyntheticPass);
            ws.Model!.AddTransaction(new TransactionDraft(new(2026, 3, 1), 50m, TransactionDirection.Debit, "Loyer", Notes: "n° 1001"));
            ws.Model.AddTransaction(new TransactionDraft(new(2026, 3, 2), 60m, TransactionDirection.Debit, "no1002", Notes: ""));
            ws.Model.AddTransaction(new TransactionDraft(new(2026, 3, 3), 70m, TransactionDirection.Debit, "Facture", Notes: " n° 1003"));
            ws.Save();
        }

        using (var ws2 = new DocumentWorkspace())
        {
            ws2.OpenProtected(path, SyntheticPass);
            Assert.IsTrue(ws2.Model!.IsCheckNumberUsed(acc.Id, 1001), "Protected doc must detect committed 'n° 1001'.");
            Assert.IsTrue(ws2.Model.IsCheckNumberUsed(acc.Id, 1002), "SQL prefilter must detect 'no1002' without space.");
            Assert.IsTrue(ws2.Model.IsCheckNumberUsed(acc.Id, 1003), "SQL prefilter must detect leading space ' n° 1003'.");
            Assert.AreEqual(1004, ws2.Model.NextCheckNumber(acc.Id, 1001));

            // Also verify CSV/QIF/OFX export extracts check number when placed in Label (e.g. "no1002") or Details
            var ledger = ws2.WithReader((reader, ct) => MonetaFile.ReadExport(reader, ws2.SavedSnapshot!,
                new ExportScope(new LedgerSearchCriteria { AccountIds = [acc.Id] }), ct));
            var csvPath = FileIn("aud024.csv");
            ExportFiles.WriteLedger(csvPath, overwrite: true, ledger, ExportFormat.Csv,
                new ExportOptions { IncludeAllocations = false, Columns = [ExportColumn.Label, ExportColumn.CheckNumber] }, CultureInfo.InvariantCulture);
            var csv = File.ReadAllText(csvPath);
            StringAssert.Contains(csv, "1001");
            StringAssert.Contains(csv, "1002");
            StringAssert.Contains(csv, "1003");

            var qifPath = FileIn("aud024.qif");
            ExportFiles.WriteLedger(qifPath, overwrite: true, ledger, ExportFormat.Qif,
                new ExportOptions(), CultureInfo.InvariantCulture);
            var qif = File.ReadAllText(qifPath);
            StringAssert.Contains(qif, "N1001");
            StringAssert.Contains(qif, "N1002");
            StringAssert.Contains(qif, "N1003");

            var statementLedger = ws2.WithReader((reader, ct) => MonetaFile.ReadExport(reader, ws2.SavedSnapshot!,
                new ExportScope(new LedgerSearchCriteria { AccountIds = [acc.Id] }, Statement: true), ct));
            var ofxPath = FileIn("aud024.ofx");
            ExportFiles.WriteLedger(ofxPath, overwrite: true, statementLedger, ExportFormat.Ofx,
                new ExportOptions(), CultureInfo.InvariantCulture);
            var ofx = File.ReadAllText(ofxPath);
            StringAssert.Contains(ofx, "<CHECKNUM>1001");
            StringAssert.Contains(ofx, "<CHECKNUM>1002");
            StringAssert.Contains(ofx, "<CHECKNUM>1003");
        }
    }

    // =========================================================================
    // AUD-004: AB-BA deadlock stress test (_stateSync vs ProtectedSession.sync)
    // =========================================================================

    [TestMethod]
    public void Aud004_ConcurrentUseCommitAndStateReads_NeverDeadlocks()
    {
        var path = FileIn("aud004-deadlock.moneta");
        var acc = new Account(Guid.NewGuid(), "Main", Eur, 1000m);
        var doc = FinancialDocument.New("AUD-004 Stress") with { Accounts = [acc], SelectedAccountId = acc.Id };
        MonetaFile.CreateProtected(path, doc, SyntheticPass).Dispose();

        var ws = new DocumentWorkspace();
        ws.OpenProtected(path, SyntheticPass);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        using var startGate = new ManualResetEventSlim(false);
        var errors = new System.Collections.Concurrent.ConcurrentQueue<Exception>();

        // Thread A: repeatedly performs SaveWithOutcome (acquires session.sync -> _stateSync)
        var writerTask = Task.Run(() =>
        {
            startGate.Wait(cts.Token);
            for (int i = 0; i < 8 && !cts.IsCancellationRequested; i++)
            {
                try
                {
                    var tx = ws.Model!.AddTransaction(new TransactionDraft(new(2026, 3, 1 + i), 1m, TransactionDirection.Debit, $"Op {i}"));
                    ws.SaveWithOutcome();
                }
                catch (Exception ex) { errors.Enqueue(ex); break; }
            }
        });

        // Threads B & C: hammer SavedSnapshot, HasUnsavedChanges, PendingAttachments, IsLocked, HasDraft
        var readerTasks = Enumerable.Range(0, 4).Select(workerId => Task.Run(() =>
        {
            _ = workerId;
            startGate.Wait(cts.Token);
            while (!writerTask.IsCompleted && !cts.IsCancellationRequested)
            {
                try
                {
                    var snap = ws.SavedSnapshot;
                    var dirty = ws.HasUnsavedChanges;
                    var locked = ws.IsLocked;
                    var draft = ws.HasDraft;
                    var hasAtt = ws.HasPendingAttachments;
                    var att = ws.PendingAttachments;
                    GC.KeepAlive(snap);
                    GC.KeepAlive(att);
                    if (dirty && locked && draft && hasAtt) { }
                }
                catch (Exception ex) { errors.Enqueue(ex); break; }
            }
        })).ToArray();

        startGate.Set();
        var all = Task.WhenAll(readerTasks.Append(writerTask));
        var finished = all.Wait(TimeSpan.FromSeconds(10));
        if (finished) ws.Dispose();
        Assert.IsTrue(finished, "DEADLOCK DETECTED between DocumentWorkspace._stateSync and ProtectedSession.sync!");
        Assert.IsTrue(errors.IsEmpty, "Unexpected concurrency errors: " + string.Join("; ", errors.Select(e => e.ToString())));
    }

    // =========================================================================
    // AUD-031: Inactivity vs Unlock race, _pendingAttachments race, non-UI Model notify
    // =========================================================================

    [TestMethod]
    public void Aud031_CheckInactivityRaceWithActivityAndUnlock_DoesNotRelockFreshSession()
    {
        var path = FileIn("aud031-inactivity.moneta");
        var acc = new Account(Guid.NewGuid(), "Main", Eur, 100m);
        var doc = FinancialDocument.New("AUD-031 Inactivity") with { Accounts = [acc], SelectedAccountId = acc.Id };
        MonetaFile.CreateProtected(path, doc, SyntheticPass).Dispose();

        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 3, 1, 10, 0, 0, TimeSpan.Zero));
        var file = MonetaFile.OpenProtected(path, SyntheticPass);

        using var enteredHook = new ManualResetEventSlim(false);
        using var releaseHook = new ManualResetEventSlim(false);
        var lockCount = 0;

        using var session = new ProtectedSession(
            file,
            TimeSpan.FromMinutes(5),
            _ => Interlocked.Increment(ref lockCount),
            clock: clock,
            beforeInactivityLock: _ =>
            {
                enteredHook.Set();
                releaseHook.Wait(TimeSpan.FromSeconds(5));
            });

        // Advance time past inactivity timeout and trigger CheckInactivity on background thread
        clock.Advance(TimeSpan.FromMinutes(6));
        var inactivityTask = Task.Run(() => session.CheckInactivity());
        Assert.IsTrue(enteredHook.Wait(TimeSpan.FromSeconds(5)), "beforeInactivityLock was not entered.");

        // While CheckInactivity is paused inside beforeInactivityLock, simulate a manual Lock + fresh Unlock!
        session.Lock(LockReason.Manual);
        Assert.IsTrue(session.Locked);
        session.Unlock(SyntheticPass);
        Assert.IsFalse(session.Locked);

        // Now let the stale CheckInactivity resume — it MUST NOT re-lock the freshly unlocked session!
        releaseHook.Set();
        Assert.IsTrue(inactivityTask.Wait(TimeSpan.FromSeconds(5)));
        Assert.IsFalse(session.Locked, "Stale CheckInactivity must not re-lock a freshly unlocked session!");
        Assert.AreEqual(1, Volatile.Read(ref lockCount), "Only the manual lock should have invalidated the session.");
    }

    [TestMethod]
    public void Aud031_ClearViewStateAfterLock_DoesNotRaiseModelPropertyChanged()
    {
        var path = FileIn("aud031-model-notify.moneta");
        var acc = new Account(Guid.NewGuid(), "Main", Eur, 100m);
        var doc = FinancialDocument.New("AUD-031 Notify") with { Accounts = [acc], SelectedAccountId = acc.Id };
        MonetaFile.CreateProtected(path, doc, SyntheticPass).Dispose();

        using var ws = new DocumentWorkspace();
        ws.OpenProtected(path, SyntheticPass);
        var model = ws.Model!;
        model.AddTransaction(new TransactionDraft(new(2026, 3, 1), 10m, TransactionDirection.Debit, "Draft"));
        Assert.IsTrue(model.CanUndoDraft);

        var propertyChangedCalls = 0;
        model.PropertyChanged += (_, _) => Interlocked.Increment(ref propertyChangedCalls);

        // Locking from a background thread must NOT invoke PropertyChanged on the WPF-bound Model!
        Task.Run(() => ws.Lock(LockReason.Inactivity)).GetAwaiter().GetResult();
        Assert.AreEqual(0, propertyChangedCalls, "ClearViewStateAfterLock must not raise Model.PropertyChanged on background threads.");
    }

    [TestMethod]
    public void Aud031_PendingAttachments_ConcurrentCapacityAndCopyDuringSave_NeverThrows()
    {
        var path = FileIn("aud031-att-race.moneta");
        var acc = new Account(Guid.NewGuid(), "Main", Eur, 100m);
        var doc = FinancialDocument.New("AUD-031 AttRace") with { Accounts = [acc], SelectedAccountId = acc.Id };
        MonetaFile.Create(path, doc).Dispose();

        using var ws = new DocumentWorkspace();
        ws.Open(path);
        var tx = ws.Model!.AddTransaction(new TransactionDraft(new(2026, 3, 1), 10m, TransactionDirection.Debit, "Op"));
        ws.Save();

        var payload = Encoding.UTF8.GetBytes("%PDF-1.4 race test payload");
        var exceptions = new System.Collections.Concurrent.ConcurrentQueue<Exception>();

        for (int round = 0; round < 10; round++)
        {
            var item = ws.StageAttachmentAdd(tx.Id, $"doc{round}.pdf", (byte[])payload.Clone());
            using var start = new ManualResetEventSlim(false);
            var t1 = Task.Run(() =>
            {
                start.Wait();
                try { ws.Save(); }
                catch (Exception ex) { exceptions.Enqueue(ex); }
            });
            var t2 = Task.Run(() =>
            {
                start.Wait();
                for (int k = 0; k < 20; k++)
                {
                    try
                    {
                        _ = ws.GetAttachmentCapacity();
                        using var ms = new MemoryStream();
                        ws.CopyAttachmentTo(item.Id, ms);
                    }
                    catch (DocumentException) { /* acceptable if not yet committed right as cleared */ }
                    catch (Exception ex) { exceptions.Enqueue(ex); }
                }
            });
            start.Set();
            Task.WaitAll(t1, t2);
        }

        Assert.IsTrue(exceptions.IsEmpty, "Concurrent attachment access failed: " + string.Join("; ", exceptions.Select(e => e.ToString())));
    }

    // =========================================================================
    // AUD-034: Secret memory hygiene
    // =========================================================================

    [TestMethod]
    public void Aud034_PasswordPolicyZeroChars_ClearsAllCharacters()
    {
        var secret = "MyVerySecretPassphrase2026!".ToCharArray();
        PasswordPolicy.ZeroChars(secret);
        Assert.IsTrue(secret.All(c => c == '\0'));
    }

    // =========================================================================
    // AUD-036: Temp attachments hardening (ZoneId=3, NotContentIndexed, locked retry)
    // and plain .moneta hardening (ReparsePoint, bounded JSON / FrozenReports)
    // =========================================================================

    [TestMethod]
    public void Aud036_AttachmentTempManager_SetsHardeningAttributesAndRetriesLockedFiles()
    {
        var tempRoot = Path.Combine(_root, "temp-att");
        using var mgr = new AttachmentTempManager(tempRoot);
        var bytes = Encoding.UTF8.GetBytes("%PDF-1.4 temp test");
        var stagedPath = mgr.StageForExternalOpen("invoice.pdf", s => s.Write(bytes));

        Assert.IsTrue(File.Exists(stagedPath));
        if (OperatingSystem.IsWindows())
        {
            var attrs = File.GetAttributes(stagedPath);
            Assert.IsTrue((attrs & FileAttributes.NotContentIndexed) != 0, "Extracted temp attachment must have NotContentIndexed attribute.");
            var zonePath = stagedPath + ":Zone.Identifier";
            Assert.IsTrue(File.Exists(zonePath), "Extracted temp attachment must carry :Zone.Identifier ADS on NTFS.");
            var zoneText = File.ReadAllText(zonePath);
            StringAssert.Contains(zoneText, "ZoneId=3");
        }

        // Simulate external viewer locking the file during CleanupOwned (e.g. Lock event)
        using (var locker = new FileStream(stagedPath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            mgr.CleanupOwned();
            Assert.IsTrue(File.Exists(stagedPath), "File locked by external viewer cannot be deleted yet.");
        }

        // Once external viewer closes, a subsequent CleanupOwned / Dispose MUST still know about it and delete it!
        mgr.CleanupOwned();
        Assert.IsFalse(File.Exists(stagedPath), "Locked temp attachment must remain tracked in _owned and be deleted on retry!");
    }

    [TestMethod]
    public void Aud036_MaliciousPlainMoneta_OversizedBudgetJsonRejectedCleanly()
    {
        var path = FileIn("aud036-oversized-json.moneta");
        var acc = new Account(Guid.NewGuid(), "Main", Eur, 100m);
        var cat = new LedgerCategory(Guid.NewGuid(), "Food");
        var budget = new BudgetPlan(Guid.NewGuid(), "Annual", new(2026, 1, 1), "EUR", 1200_00, [acc.Id], [cat.Id])
        {
            PeriodKind = BudgetPeriodKind.Annual,
            MonthlyAllocationsMinor = Enumerable.Repeat(100_00L, 12).ToArray()
        };
        var doc = FinancialDocument.New("AUD-036 JSON") with
        {
            Accounts = [acc], SelectedAccountId = acc.Id, Categories = [cat], Budgets = [budget]
        };
        MonetaFile.Create(path, doc).Dispose();

        // Inject an oversized (> 4096 bytes) VALID 12-element JSON payload padded with whitespace
        // directly into BudgetDefinitions.monthly_allocations (bypasses Count==12 check unless SQL size bound fires!)
        using (var conn = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            conn.Open();
            using var cmd = conn.CreateCommand();
            var padding = new string(' ', 6000);
            var hugeValid = "[" + padding + string.Join(",", Enumerable.Repeat("10000", 12)) + "]";
            cmd.CommandText = "UPDATE BudgetDefinitions SET monthly_allocations=$huge;";
            cmd.Parameters.AddWithValue("$huge", hugeValid);
            cmd.ExecuteNonQuery();
        }

        var ex = Assert.ThrowsException<DocumentException>(() => MonetaFile.Inspect(path));
        Assert.AreEqual(DocumentError.Corrupt, ex.Error);
    }

    [TestMethod]
    public void Aud034_ZeroNativeMemory_ClearsNativeBufferCompletely()
    {
        const int length = 150_000;
        var ptr = System.Runtime.InteropServices.Marshal.AllocHGlobal(length);
        try
        {
            var data = Enumerable.Repeat((byte)0xA5, length).ToArray();
            System.Runtime.InteropServices.Marshal.Copy(data, 0, ptr, length);
            MonetaFile.ZeroNativeMemory(ptr, length);
            var verify = new byte[length];
            System.Runtime.InteropServices.Marshal.Copy(ptr, verify, 0, length);
            Assert.IsTrue(verify.All(b => b == 0), "Every byte of native buffer must be zeroed before free.");
        }
        finally
        {
            System.Runtime.InteropServices.Marshal.FreeHGlobal(ptr);
        }
    }

    [TestMethod]
    public void Aud036_PlainMonetaOpen_RejectsReparsePointDirectoryOrFile()
    {
        var realDir = Path.Combine(_root, "real-dir");
        var junctionDir = Path.Combine(_root, "junction-dir");
        Directory.CreateDirectory(realDir);
        var realFile = Path.Combine(realDir, "plain.moneta");
        var acc = new Account(Guid.NewGuid(), "Main", Eur, 0m);
        var doc = FinancialDocument.New("AUD-036 Reparse") with { Accounts = [acc], SelectedAccountId = acc.Id };
        MonetaFile.Create(realFile, doc).Dispose();

        // Create a directory junction (does not require admin privileges on Windows via mklink /J)
        var psi = new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{junctionDir}\" \"{realDir}\"")
        {
            CreateNoWindow = true, UseShellExecute = false
        };
        using (var p = System.Diagnostics.Process.Start(psi)!)
        {
            p.WaitForExit(5000);
            Assert.AreEqual(0, p.ExitCode, "mklink /J failed to create test junction.");
        }

        var linkedPath = Path.Combine(junctionDir, "plain.moneta");
        Assert.ThrowsException<DocumentException>(() => MonetaFile.Open(linkedPath));
    }

    // =========================================================================
    // AUD-046: Wrong password in ChangePassword / RemoveProtectionCopy keeps
    // active workspace open; BackupLibrary.Run cleans staging; Rotate ignores future
    // =========================================================================

    [TestMethod]
    public void Aud046_WrongPasswordOnChangeOrRemoveProtection_KeepsActiveWorkspaceOpen()
    {
        var path = FileIn("aud046-pwd.moneta");
        var plainDst = FileIn("aud046-plain.moneta");
        var acc = new Account(Guid.NewGuid(), "Main", Eur, 250m);
        var doc = FinancialDocument.New("AUD-046 Password") with { Accounts = [acc], SelectedAccountId = acc.Id };
        MonetaFile.CreateProtected(path, doc, SyntheticPass).Dispose();

        using var ws = new DocumentWorkspace();
        ws.OpenProtected(path, SyntheticPass);
        var origGen = ws.SessionGeneration;

        Assert.ThrowsException<DocumentException>(() => ws.ChangePassword(path, "Wrong passphrase 12345!", SyntheticPass2));
        Assert.IsTrue(ws.IsProtected, "Workspace must remain protected after wrong current password.");
        Assert.IsFalse(ws.IsLocked, "Workspace must remain unlocked and open after wrong current password.");
        Assert.IsNotNull(ws.Model, "Active Model must not be closed on password typo.");
        Assert.AreEqual(origGen, ws.SessionGeneration, "Active session should not even have been torn down on password typo.");

        Assert.ThrowsException<DocumentException>(() => ws.RemoveProtectionCopy(path, plainDst, "Wrong passphrase 12345!"));
        Assert.IsTrue(ws.IsProtected);
        Assert.IsFalse(ws.IsLocked);
        Assert.IsNotNull(ws.Model);
        Assert.AreEqual(origGen, ws.SessionGeneration);
        Assert.IsFalse(File.Exists(plainDst));
    }

    [TestMethod]
    public void Aud046_BackupLibraryRotate_IgnoresFutureTimestamps()
    {
        var docPath = FileIn("aud046-bak.moneta");
        var bakDir = Path.Combine(_root, "backups");
        Directory.CreateDirectory(bakDir);
        var acc = new Account(Guid.NewGuid(), "Main", Eur, 100m);
        var doc = FinancialDocument.New("AUD-046 Rotate") with { Accounts = [acc], SelectedAccountId = acc.Id };
        FinancialDocument snapshot;
        using (var created = MonetaFile.Create(docPath, doc))
            snapshot = created.Snapshot;

        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));
        var lib = new BackupLibrary(clock);
        var policy = new BackupPolicy { Enabled = true, AfterSave = true, Daily = true, IntervalMinutes = 1, VersionsToKeep = 2, DirectoryPath = bakDir };

        // Create 2 backups while clock was erroneously in the future (Dec 2026)
        var fut1 = lib.Run(policy, BackupKind.Manual, docPath, snapshot);
        clock.Advance(TimeSpan.FromMinutes(2));
        var fut2 = lib.Run(policy, BackupKind.Manual, docPath, snapshot);

        // Clock moves BACK to March 2026; create 2 valid current backups
        clock.SetUtcNow(new DateTimeOffset(2026, 3, 1, 10, 0, 0, TimeSpan.Zero));
        var cur1 = lib.Run(policy, BackupKind.Manual, docPath, snapshot);
        clock.Advance(TimeSpan.FromMinutes(2));
        var cur2 = lib.Run(policy, BackupKind.Manual, docPath, snapshot);

        var history = lib.History(policy, snapshot.Id);
        // Both current backups (cur1 and cur2) MUST be retained because VersionsToKeep == 2
        // and future-dated backups (fut1, fut2) must NOT displace current backups!
        Assert.IsTrue(history.Any(h => h.SnapshotId == cur1.Published!.SnapshotId), "cur1 was wrongly rotated out by future timestamps!");
        Assert.IsTrue(history.Any(h => h.SnapshotId == cur2.Published!.SnapshotId), "cur2 must be retained!");
    }

    [TestMethod]
    public void Aud001_PlainSaveAs_WriteFailureLeavesSourceAndAttachmentsIntact()
    {
        var srcPath = FileIn("aud001-fail-src.moneta");
        var existingDest = FileIn("aud001-fail-existing.moneta");
        File.WriteAllText(existingDest, "do-not-overwrite");

        var pdfBytes = Encoding.UTF8.GetBytes("%PDF-1.4 AUD001-FAIL");
        var pdfSha = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(pdfBytes));

        var acc = new Account(Guid.NewGuid(), "Main", Eur, 200m);
        var doc = FinancialDocument.New("Source Intact") with { Accounts = [acc], SelectedAccountId = acc.Id };
        MonetaFile.Create(srcPath, doc).Dispose();

        using var ws = new DocumentWorkspace();
        ws.Open(srcPath);
        var tx = ws.Model!.AddTransaction(new TransactionDraft(new(2026, 3, 2), 25m, TransactionDirection.Debit, "Taxi"));
        ws.StageAttachmentAdd(tx.Id, "receipt-fail.pdf", pdfBytes);

        Assert.ThrowsException<DocumentException>(() => ws.Save(existingDest));
        Assert.AreEqual(srcPath, ws.FilePath);
        Assert.AreEqual("do-not-overwrite", File.ReadAllText(existingDest));
        Assert.AreEqual(1, ws.GetAttachmentCount(tx.Id));

        ws.Save();
        ws.Close();
        using var verify = MonetaFile.Open(srcPath);
        var saved = verify.ListAttachments(tx.Id);
        Assert.AreEqual(1, saved.Count);
        Assert.AreEqual(pdfSha, saved[0].Sha256);
    }

    [TestMethod]
    public void Aud016_ScrubProtectedDocumentMetadata_RemovesOnlyTargetedEntriesAndPreservesUserPrefs()
    {
        var protectedDocId = Guid.NewGuid();
        var plainDocId = Guid.NewGuid();
        var protectedAccId = Guid.NewGuid();
        var protectedCatId = Guid.NewGuid();
        var plainAccId = Guid.NewGuid();
        var plainCatId = Guid.NewGuid();

        var pKey = protectedDocId.ToString("D");
        var uKey = plainDocId.ToString("D");

        var settings = new LocalSettings
        {
            Theme = "Dark",
            Language = "en-US",
            CompactRegister = true,
            AutoLockMinutes = 15,
            RegisterLayouts = new()
            {
                [pKey] = [new RegisterColumnPreference("Date", true, 100, "Pixel", 0)],
                [uKey] = [new RegisterColumnPreference("Date", true, 120, "Pixel", 0)]
            },
            RegisterExtraColumns = new()
            {
                [pKey] = [Guid.NewGuid()],
                [uKey] = [Guid.NewGuid()]
            },
            ReportCategoryFilters = new()
            {
                [pKey] = new CategoryFilterPreference(false, [protectedCatId]),
                [uKey] = new CategoryFilterPreference(false, [plainCatId])
            },
            SavedLedgerFilters = new()
            {
                [pKey] = [new SavedLedgerFilter(Guid.NewGuid(), "Secret Filter", new LedgerSearchCriteria { Text = "secret" })],
                [uKey] = [new SavedLedgerFilter(Guid.NewGuid(), "Plain Filter", new LedgerSearchCriteria { Text = "plain" })]
            },
            ChartTemplates = new()
            {
                [pKey] = [new ChartTemplate(Guid.NewGuid(), "Secret Chart", new ReportCriteria(new(2026, 1, 1), new(2026, 12, 31), [protectedAccId], false, null, Eur, RateProvider.Nbrb, new(2026, 3, 1)), ReportComparisonMode.None, 0)],
                [uKey] = [new ChartTemplate(Guid.NewGuid(), "Plain Chart", new ReportCriteria(new(2026, 1, 1), new(2026, 12, 31), [plainAccId], false, null, Eur, RateProvider.Nbrb, new(2026, 3, 1)), ReportComparisonMode.None, 0)]
            },
            CheckNumbering = new()
            {
                [$"{pKey}|{protectedAccId:D}"] = new CheckNumberingPreference(true, 1001, "Chèque"),
                [$"{uKey}|{plainAccId:D}"] = new CheckNumberingPreference(true, 500, "Chèque")
            },
            BankImportProfiles =
            [
                new Moneta.Core.Imports.BankImportProfile(
                    Guid.NewGuid(),
                    "Shared CSV",
                    new Moneta.Core.Imports.BankImportOptions(Moneta.Core.Imports.BankImportFormat.Csv),
                    [
                        new Moneta.Core.Imports.ImportReferenceRule(Moneta.Core.Imports.ImportReferenceKind.Category, "SECRET SHOP", protectedCatId),
                        new Moneta.Core.Imports.ImportReferenceRule(Moneta.Core.Imports.ImportReferenceKind.Category, "PLAIN SHOP", plainCatId)
                    ])
            ]
        };

        var catalogIds = new HashSet<Guid> { protectedAccId, protectedCatId };
        var cleaned = SettingsStore.ScrubProtectedDocumentMetadata(settings, protectedDocId, catalogIds, out var report);

        Assert.AreEqual(1, report.RegisterLayoutsRemoved);
        Assert.AreEqual(1, report.RegisterExtraColumnsRemoved);
        Assert.AreEqual(1, report.ReportCategoryFiltersRemoved);
        Assert.AreEqual(1, report.SavedLedgerFiltersRemoved);
        Assert.AreEqual(1, report.ChartTemplatesRemoved);
        Assert.AreEqual(1, report.CheckNumberingRemoved);
        Assert.AreEqual(1, report.BankImportProfileReferencesRemoved);
        Assert.AreEqual(7, report.TotalRemoved);

        Assert.IsFalse(cleaned.RegisterLayouts.ContainsKey(pKey));
        Assert.IsFalse(cleaned.RegisterExtraColumns.ContainsKey(pKey));
        Assert.IsFalse(cleaned.ReportCategoryFilters.ContainsKey(pKey));
        Assert.IsFalse(cleaned.SavedLedgerFilters.ContainsKey(pKey));
        Assert.IsFalse(cleaned.ChartTemplates.ContainsKey(pKey));
        Assert.IsFalse(cleaned.CheckNumbering.Keys.Any(k => k.StartsWith(pKey, StringComparison.OrdinalIgnoreCase)));
        Assert.AreEqual(1, cleaned.BankImportProfiles[0].References!.Count);
        Assert.AreEqual(plainCatId, cleaned.BankImportProfiles[0].References![0].TargetId);

        Assert.IsTrue(cleaned.RegisterLayouts.ContainsKey(uKey));
        Assert.IsTrue(cleaned.RegisterExtraColumns.ContainsKey(uKey));
        Assert.IsTrue(cleaned.ReportCategoryFilters.ContainsKey(uKey));
        Assert.IsTrue(cleaned.SavedLedgerFilters.ContainsKey(uKey));
        Assert.IsTrue(cleaned.ChartTemplates.ContainsKey(uKey));
        Assert.IsTrue(cleaned.CheckNumbering.ContainsKey($"{uKey}|{plainAccId:D}"));
        Assert.AreEqual("Dark", cleaned.Theme);
        Assert.AreEqual("en-US", cleaned.Language);
        Assert.IsTrue(cleaned.CompactRegister);
        Assert.AreEqual(15, cleaned.AutoLockMinutes);

        var cleanedAgain = SettingsStore.ScrubProtectedDocumentMetadata(cleaned, protectedDocId, catalogIds, out var report2);
        Assert.AreEqual(0, report2.TotalRemoved);
        Assert.AreSame(cleaned, cleanedAgain);
    }

    [TestMethod]
    public void Aud036_MaliciousPlainMoneta_ExcessiveFrozenReportsRejectedCleanly()
    {
        var path = FileIn("aud036-frozen-reports.moneta");
        var acc = new Account(Guid.NewGuid(), "Main", Eur, 100m);
        var doc = FinancialDocument.New("Frozen Bound") with { Accounts = [acc], SelectedAccountId = acc.Id };
        MonetaFile.Create(path, doc).Dispose();

        using (var conn = new SqliteConnection($"Data Source={path};Mode=ReadWrite;Pooling=False"))
        {
            conn.Open();
            using var tx = conn.BeginTransaction();
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "INSERT INTO FrozenReports (report_id, predecessor_id, name, captured_utc, sha256, payload) VALUES ($id, NULL, $name, $created, $sha, $payload)";
            var pId = cmd.Parameters.Add("$id", SqliteType.Text);
            var pName = cmd.Parameters.Add("$name", SqliteType.Text);
            var pCreated = cmd.Parameters.Add("$created", SqliteType.Text);
            var pSha = cmd.Parameters.Add("$sha", SqliteType.Text);
            var pPayload = cmd.Parameters.Add("$payload", SqliteType.Text);
            var emptySha = new string('a', 64);
            for (var i = 0; i < 257; i++)
            {
                pId.Value = Guid.NewGuid().ToString("D");
                pName.Value = $"Report {i}";
                pCreated.Value = "2026-03-01T00:00:00Z";
                pSha.Value = emptySha;
                pPayload.Value = "{}";
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
        }

        var ex = Assert.ThrowsException<DocumentException>(() => MonetaFile.Open(path).Dispose());
        Assert.AreEqual(DocumentError.SizeLimit, ex.Error);
    }

    [TestMethod]
    public void Aud046_BackupLibraryRun_CleansStagingDirectoryOnCancellation()
    {
        var srcPath = FileIn("aud046-cancel.moneta");
        var bakRoot = Path.Combine(_root, "bak-cancel");
        Directory.CreateDirectory(bakRoot);
        var acc = new Account(Guid.NewGuid(), "Main", Eur, 100m);
        var doc = FinancialDocument.New("Cancel Test") with { Accounts = [acc], SelectedAccountId = acc.Id };
        MonetaFile.Create(srcPath, doc).Dispose();
        var policy = new BackupPolicy { Enabled = true, DirectoryPath = bakRoot, VersionsToKeep = 5 };

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var lib = new BackupLibrary();
        Assert.ThrowsException<OperationCanceledException>(() => lib.Run(policy, BackupKind.Manual, srcPath, doc, cts.Token));

        var docDir = Path.Combine(bakRoot, doc.Id.ToString("D"));
        if (Directory.Exists(docDir))
        {
            var leakedStaging = Directory.GetDirectories(docDir, ".staging-*");
            Assert.AreEqual(0, leakedStaging.Length, "Cancelled backup must never leave orphan .staging-* directories!");
        }
    }

    [TestMethod]
    public void Aud004_Aud031_Stress_ConcurrentSavesLockUnlockAndStateReads_CompletesWithinDeadline()
    {
        var path = FileIn("aud004-031-stress.moneta");
        var acc = new Account(Guid.NewGuid(), "Main", Eur, 1000m);
        var doc = FinancialDocument.New("Stress Lock/Save") with { Accounts = [acc], SelectedAccountId = acc.Id };
        MonetaFile.CreateProtected(path, doc, SyntheticPass).Dispose();

        using var ws = new DocumentWorkspace();
        ws.OpenProtected(path, SyntheticPass);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        using var startGate = new ManualResetEventSlim(false);
        var errors = new System.Collections.Concurrent.ConcurrentQueue<Exception>();

        var readerTask = Task.Run(() =>
        {
            startGate.Wait(cts.Token);
            for (var i = 0; i < 400 && !cts.IsCancellationRequested; i++)
            {
                try
                {
                    _ = ws.IsLocked;
                    _ = ws.HasDraft;
                    _ = ws.HasUnsavedChanges;
                    _ = ws.SavedSnapshot;
                    _ = ws.CanSave;
                    _ = ws.SessionGeneration;
                }
                catch (Exception ex) { errors.Enqueue(ex); }
            }
        });

        var lifecycleTask = Task.Run(() =>
        {
            startGate.Wait(cts.Token);
            for (var i = 0; i < 8 && !cts.IsCancellationRequested; i++)
            {
                try
                {
                    _ = ws.SaveWithOutcome();
                    ws.Lock(LockReason.Manual);
                    Assert.IsTrue(ws.IsLocked);
                    ws.Unlock(SyntheticPass.ToCharArray());
                    Assert.IsFalse(ws.IsLocked);
                }
                catch (Exception ex) { errors.Enqueue(ex); }
            }
        });

        startGate.Set();
        var finished = Task.WaitAll([readerTask, lifecycleTask], TimeSpan.FromSeconds(15));
        Assert.IsTrue(finished, "Concurrent Save/Lock/Unlock + state reads hit a deadlock!");
        Assert.AreEqual(0, errors.Count, $"Unexpected stress errors: {string.Join("; ", errors.Select(e => e.Message))}");

        ws.Close();
        using var verifyWs = new DocumentWorkspace();
        verifyWs.OpenProtected(path, SyntheticPass);
        Assert.AreEqual(1, verifyWs.SavedSnapshot!.Accounts.Count);
    }

    // =========================================================================
    // Helper: deterministic TimeProvider for concurrency & backup tests
    // =========================================================================

    private sealed class FakeTimeProvider(DateTimeOffset start) : TimeProvider
    {
        private long _utcTicks = start.UtcTicks;

        public override DateTimeOffset GetUtcNow() => new(Interlocked.Read(ref _utcTicks), TimeSpan.Zero);
        public override long GetTimestamp() => Interlocked.Read(ref _utcTicks);
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public void Advance(TimeSpan delta) => Interlocked.Add(ref _utcTicks, delta.Ticks);
        public void SetUtcNow(DateTimeOffset value) => Interlocked.Exchange(ref _utcTicks, value.UtcTicks);
    }
}
