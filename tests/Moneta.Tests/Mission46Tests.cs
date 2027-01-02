using System.Globalization;
using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moneta.App;
using Moneta.Core;
using Moneta.Core.Presentation;
using Moneta.Infrastructure.Exports;
using Moneta.Infrastructure.Storage;

namespace Moneta.Tests;

public sealed partial class FinancialReportsTests
{
    [TestMethod]
    public void CategoryPreviewRetainsIdentitiesAndPromotionPersistsInSiblingOrder()
    {
        using var work = CreateRegistry();
        var model = work.Model!;
        var preview = model.PreviewCategoryText("Maison\n\tJardin\n\tÉnergie\nMAISON\n\tJardin\nDivers");
        Assert.AreEqual(4, preview.NewCount);
        Assert.IsFalse(model.IsDirty);
        model.ApplyCategoryText(preview);
        Assert.AreEqual(0, model.PreviewCategoryText(model.ExportCategoryText()).NewCount);
        Assert.ThrowsException<InvalidOperationException>(() => model.ApplyCategoryText(preview));
        Assert.ThrowsException<ArgumentException>(() => model.PreviewCategoryText("\tOrpheline"));
        var root = model.Categories.Single(item => item.Name == "Maison");
        var energy = model.Categories.Single(item => item.Name == "Énergie");
        var garden = model.Categories.Single(item => item.Name == "Jardin");
        Assert.IsTrue(model.MoveCategoryInOrder(energy.Id, -1));
        Assert.IsTrue(model.UndoDraft());
        Assert.IsTrue(model.RedoDraft());
        work.Save();
        model.DeleteCategoryAndPromoteFirst(root.Id);
        work.Save();
        var saved = MonetaFile.Inspect(PathToDocument);
        Assert.IsFalse(saved.Categories.Any(item => item.Id == root.Id));
        Assert.IsNull(saved.Categories.Single(item => item.Id == energy.Id).ParentId);
        Assert.AreEqual(energy.Id, saved.Categories.Single(item => item.Id == garden.Id).ParentId);
        model.SelectedAccount = model.Accounts[0];
        model.AddTransaction(new(Day, 5m, TransactionDirection.Debit, "Synthétique", CategoryName: energy.Name, SubcategoryName: garden.Name));
        work.Save();
        Assert.ThrowsException<InvalidOperationException>(() => model.MoveCategoryToParent(garden.Id, null));
        Assert.ThrowsException<InvalidOperationException>(() => model.DeleteCategoryAndPromoteFirst(energy.Id));
        Assert.IsFalse(model.IsDirty);
    }

    [TestMethod]
    public void ExtraValuesKeepAbsenceAndEmptyAcrossHistorySaveDuplicateAndTemplate()
    {
        using var work = CreateRegistry();
        var model = work.Model!;
        model.SelectedAccount = model.Accounts[0];
        var memo = new ExtraFieldDefinition(Guid.NewGuid(), "Mémo fictif", ExtraFieldKind.Text);
        var date = new ExtraFieldDefinition(Guid.NewGuid(), "Date fictive", ExtraFieldKind.Date);
        model.SetExtraFieldDefinitions([memo, date]);
        Assert.IsTrue(model.UndoDraft());
        Assert.AreEqual(0, model.ExtraFieldDefinitions.Count);
        Assert.IsTrue(model.RedoDraft());
        var row = model.AddTransaction(new(Day, 12m, TransactionDirection.Debit, "Synthétique", "Tiers fictif")
        {
            ExtraValues = ExtraFields.Encode(new Dictionary<Guid, string> { [memo.Id] = "" }), ReplacesExtraValues = true
        });
        model.SaveTemplate(new(row.Id, row.Revision));
        work.Save();
        var saved = model.Rows.Single(item => item.Transaction.Id == row.Id).Transaction;
        var values = ExtraFields.Decode(saved.ExtraValues);
        Assert.AreEqual("", values[memo.Id]);
        Assert.IsFalse(values.ContainsKey(date.Id));
        Assert.ThrowsException<InvalidOperationException>(() => model.SetExtraFieldDefinitions([date]));
        model.SetExtraFieldDefinitions([memo with { Name = "Mémo renommé" }, date]);
        model.DuplicateBatch([new(saved.Id, saved.Revision)]);
        work.Save();
        Assert.AreEqual(2, model.Rows.Count(item => item.Transaction.ExtraValues == saved.ExtraValues));
        var plan = model.Schedules.Single();
        model.SelectedAccount = model.Accounts[1];
        var (crossCurrency, includeAmount) = model.PayeeTemplateDraft(plan.Id, Day);
        Assert.IsFalse(includeAmount);
        Assert.AreEqual(0m, crossCurrency.Amount);
        Assert.AreEqual("Tiers fictif", crossCurrency.PayeeName);
        Assert.AreEqual(saved.ExtraValues, crossCurrency.ExtraValues);
        Assert.IsFalse(model.IsDirty);
    }

    [TestMethod]
    public void ExtraFormulasRequireExactResultsAndRejectCycles()
    {
        var rate = new ExtraFieldDefinition(Guid.NewGuid(), "Taux", ExtraFieldKind.Number);
        var result = new ExtraFieldDefinition(Guid.NewGuid(), "Résultat", ExtraFieldKind.Number, "abs({amount}) * {" + rate.Id + "}");
        ExtraFields.ValidateDefinitions([rate, result]);
        var input = ExtraFields.Encode(new Dictionary<Guid, string> { [rate.Id] = "0.25" });
        var output = ExtraFields.Decode(ExtraFields.Calculate([rate, result], input, -90m));
        Assert.AreEqual("22.5", output[result.Id]);
        Assert.IsNull(ExtraFields.Calculate([rate, result], null, -90m));
        Assert.ThrowsException<ArgumentException>(() => ExtraFields.ValidateDefinitions([result]));
        Assert.ThrowsException<ArgumentException>(() => ExtraFields.ValidateDefinitions([rate with { Formula = "{" + result.Id + "}" }, result]));
        Assert.ThrowsException<ArgumentException>(() => ExtraFields.Calculate([result with { Formula = "1 / 0" }], null, 0));
        Assert.ThrowsException<ArgumentException>(() => ExtraFields.Calculate([result with { Formula = "1 / 3" }], null, 0));
        Assert.ThrowsException<ArgumentException>(() => ExtraFields.Canonicalize(ExtraFieldKind.Number, "1.123456789012345678901234567890",
            CultureInfo.InvariantCulture));
        Assert.AreEqual(12m, FinancialCalculator.Evaluate("3,5 * 2 + 5", CultureInfo.GetCultureInfo("fr-FR")));
    }

    [TestMethod]
    public void Version12MigratesOnCopyWithoutChangingSourceOrLedger()
    {
        Guid rowId;
        using (var work = CreateRegistry())
        {
            rowId = work.Model!.AddTransaction(new(Day, 1.23m, TransactionDirection.Debit, "Historique synthétique")).Id;
            work.Save();
        }
        using (var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = PathToDocument, Pooling = false }.ToString()))
        {
            db.Open();
            using var downgrade = db.CreateCommand();
            downgrade.CommandText = """
                ALTER TABLE Transactions DROP COLUMN extra_values;
                DROP INDEX IF EXISTS Attachments_Transaction; ALTER TABLE Transfers DROP COLUMN declared_rate; ALTER TABLE Document DROP COLUMN backup_family_id;
                DROP TABLE InvestmentTrades; DROP TABLE InvestmentQuotes; DROP TABLE InvestmentAssets; DROP TABLE InvestmentPortfolios;
                DROP TABLE ExtraFieldDefinitions;
                UPDATE Document SET schema_version=12,min_reader=12,min_writer=12,creator_version='Moneta-12';
                UPDATE MigrationHistory SET version=12,migration_id='create-v12',definition='native-accounts-v12';
                PRAGMA user_version=12;
                PRAGMA journal_mode=DELETE;
                """;
            downgrade.ExecuteNonQuery();
        }
        var baseline = SHA256.HashData(File.ReadAllBytes(PathToDocument));
        var destination = Path.Combine(_folder, "converted.moneta");
        var backup = Path.Combine(_folder, "before.moneta");
        using var converted = MonetaBackup.Migrate(PathToDocument, destination, backup);
        Assert.AreEqual(MonetaFile.CurrentSchemaVersion, converted.Snapshot.SchemaVersion);
        Assert.AreEqual(0, converted.Snapshot.ExtraFieldDefinitions.Count);
        Assert.AreEqual(1.23m, converted.GetTransaction(rowId)!.Amount);
        Assert.IsNull(converted.GetTransaction(rowId)!.ExtraValues);
        CollectionAssert.AreEqual(baseline, SHA256.HashData(File.ReadAllBytes(PathToDocument)));
        Assert.IsTrue(File.Exists(backup));

        const string password = "fictitious legacy encrypted test 46";
        var protectedSource = Path.Combine(_folder, "legacy-protected.moneta");
        var protectedDestination = Path.Combine(_folder, "converted-protected.moneta");
        var protectedRecovery = Path.Combine(_folder, "original-protected.moneta");
        using (var key = ProtectionKey.Derive(password))
            File.WriteAllBytes(protectedSource, ProtectedEnvelope.Seal(key, File.ReadAllBytes(PathToDocument)).Bytes);
        var originalEnvelope = File.ReadAllBytes(protectedSource);
        using var protectedCopy = MonetaFile.MigrateProtectedCopy(protectedSource, protectedDestination, protectedRecovery, password);
        Assert.AreEqual(MonetaFile.CurrentSchemaVersion, protectedCopy.Snapshot.SchemaVersion);
        Assert.AreEqual(1.23m, protectedCopy.GetTransaction(rowId)!.Amount);
        CollectionAssert.AreEqual(originalEnvelope, File.ReadAllBytes(protectedSource));
        CollectionAssert.AreEqual(originalEnvelope, File.ReadAllBytes(protectedRecovery));
    }

    [TestMethod]
    public void TypedSearchAndExportDistinguishMissingFromEmptyAndSortDecimals()
    {
        using var work = CreateRegistry();
        var model = work.Model!;
        model.SelectedAccount = model.Accounts[0];
        var text = new ExtraFieldDefinition(Guid.NewGuid(), "Mémo", ExtraFieldKind.Text);
        var number = new ExtraFieldDefinition(Guid.NewGuid(), "Poids", ExtraFieldKind.Number);
        model.SetExtraFieldDefinitions([text, number]);
        TransactionDraft Entry(string name, params (Guid Id, string Value)[] fields) =>
            new(Day, 1m, TransactionDirection.Debit, name)
            {
                ExtraValues = ExtraFields.Encode(fields.Select(field => new KeyValuePair<Guid, string>(field.Id, field.Value))),
                ReplacesExtraValues = true
            };
        model.AddTransaction(Entry("Fictif A", (text.Id, ""), (number.Id, "10")));
        model.AddTransaction(Entry("Fictif B", (text.Id, "été"), (number.Id, "2")));
        model.AddTransaction(Entry("Fictif C"));
        work.Save();
        var search = new LedgerSearchCriteria { Extra = new(number.Id, ExtraFilterMode.Present, Sort: true), Descending = false };
        var ordered = MonetaFile.SearchOperations(PathToDocument, model.DocumentId, search, 0);
        CollectionAssert.AreEqual(new[] { "Fictif B", "Fictif A" }, ordered.Rows.Select(item => item.Label).ToArray());
        Assert.AreEqual("Fictif A", MonetaFile.SearchOperations(PathToDocument, model.DocumentId,
            search with { Extra = new(text.Id, ExtraFilterMode.Equal, "") }, 0).Rows.Single().Label);
        Assert.AreEqual("Fictif C", MonetaFile.SearchOperations(PathToDocument, model.DocumentId,
            search with { Extra = new(text.Id, ExtraFilterMode.Missing) }, 0).Rows.Single().Label);
        Assert.AreEqual("Fictif A", MonetaFile.SearchOperations(PathToDocument, model.DocumentId,
            search with { Extra = new(number.Id, ExtraFilterMode.AtLeast, "9.99", Sort: true) }, 0).Rows.Single().Label);
        Assert.AreEqual("Fictif B", MonetaFile.SearchOperations(PathToDocument, model.DocumentId,
            search with { Extra = new(number.Id, ExtraFilterMode.AtMost, "9.99") }, 0).Rows.Single().Label);
        Assert.AreEqual("Fictif B", MonetaFile.SearchOperations(PathToDocument, model.DocumentId,
            search with { Extra = new(text.Id, ExtraFilterMode.Contains, "ÉT") }, 0).Rows.Single().Label);
        Assert.ThrowsException<ArgumentException>(() => MonetaFile.SearchOperations(PathToDocument, model.DocumentId,
            search with { Extra = new(Guid.NewGuid(), ExtraFilterMode.Missing) }, 0));
        Assert.AreEqual(1L, MonetaFile.SearchOperations(PathToDocument, model.DocumentId, search with { Extra = null, Text = "été" }, 0).Total);
        var data = MonetaFile.ReadExport(PathToDocument, work.SavedSnapshot!, new(search));
        Assert.AreEqual(2, data.Operations.Count);
        Assert.IsTrue(data.Operations.All(item => item.Entry.ExtraValues is not null));
        Assert.AreEqual(1, MonetaFile.ReadExport(PathToDocument, work.SavedSnapshot!,
            new(search with { Extra = new(number.Id, ExtraFilterMode.AtLeast, "9.99") })).Operations.Count);
        Assert.IsFalse(model.IsDirty);
    }

    [TestMethod]
    public void ExtraProtectedDraftRestoresDefinitionsUndoAndBackup()
    {
        const string password = "fictitious test phrase extra 46";
        const string marker = "M46-SYNTHETIC-EXTRA-85751";
        var path = Path.Combine(_folder, "protected.moneta");
        using var work = new DocumentWorkspace();
        work.NewProtected("Test fictif", path, password);
        work.Model!.AddAccount("Compte", Currencies.Get("EUR"), null, 0m, null);
        work.Save();
        var field = new ExtraFieldDefinition(Guid.NewGuid(), "Mémo fictif", ExtraFieldKind.Text);
        work.Model!.SetExtraFieldDefinitions([field]);
        var encoded = ExtraFields.Encode(new Dictionary<Guid, string> { [field.Id] = marker });
        var row = work.Model.AddTransaction(new(Day, 1m, TransactionDirection.Debit, "Fictif")
            { ExtraValues = encoded, ReplacesExtraValues = true });
        work.StageDraft(work.CaptureCurrentDraft(null, row.Id, 0)!);
        work.Lock(LockReason.Manual);
        Assert.IsNull(work.Model);
        try
        {
            work.Unlock(password);
            Assert.AreEqual(encoded, work.Model!.Rows.Single().Transaction.ExtraValues);
            Assert.IsTrue(work.Model.UndoDraft());
            Assert.IsTrue(work.Model.UndoDraft());
            Assert.AreEqual(0, work.Model.ExtraFieldDefinitions.Count);
            Assert.IsTrue(work.Model.RedoDraft());
            Assert.IsTrue(work.Model.RedoDraft());
            work.Save();
        }
        finally
        {
            if (work.HasDraft && !work.IsLocked) work.ConfirmDraftSavedOrDiscarded();
        }
        var bytes = File.ReadAllBytes(path);
        Assert.AreEqual(-1, bytes.AsSpan().IndexOf(System.Text.Encoding.UTF8.GetBytes(marker)));
        var backup = Path.Combine(_folder, "protected-backup.moneta");
        work.BackupProtected(backup);
        var restore = Path.Combine(_folder, "protected-restored.moneta");
        DocumentWorkspace.RestoreProtected(backup, restore, password);
        using var reopened = new DocumentWorkspace();
        reopened.OpenProtected(restore, password);
        Assert.AreEqual(encoded, reopened.Model!.Rows.Single().Transaction.ExtraValues);
    }
}
