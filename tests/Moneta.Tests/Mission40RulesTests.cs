using System.Globalization;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moneta.Core;
using Moneta.Core.Imports;
using Moneta.Core.Presentation;
using Moneta.Infrastructure.Storage;

namespace Moneta.Tests;

[TestClass]
public sealed class Mission40RulesTests
{
    private static readonly Currency Eur = new CurrencyRegistry().Get("EUR");

    private static (FinancialDocument Doc, Account Acc, LedgerCategory Food, LedgerCategory Resto, LedgerCategory Tech, LedgerPayee Payee, PaymentMethod Card) Seed()
    {
        var acc = new Account(Guid.NewGuid(), "Courant", Eur, 1000m);
        var food = new LedgerCategory(Guid.NewGuid(), "Alimentation");
        var resto = new LedgerCategory(Guid.NewGuid(), "Restaurant", food.Id);
        var tech = new LedgerCategory(Guid.NewGuid(), "Tech");
        var payee = new LedgerPayee(Guid.NewGuid(), "Boulangerie");
        var card = new PaymentMethod(Guid.NewGuid(), "Carte");
        var doc = FinancialDocument.New("Rules") with
        {
            Accounts = [acc],
            Categories = [food, resto, tech],
            Payees = [payee],
            PaymentMethods = [card]
        };
        return (doc, acc, food, resto, tech, payee, card);
    }

    [TestMethod]
    public void MatchesOperatorsCaseAccentsAndTurkishCulture()
    {
        var (doc, acc, food, resto, _, payee, card) = Seed();
        var rule = new CategoryRule(Guid.NewGuid(), "Café", 0, true,
            new RuleConditions(PayeeOperator: RuleTextOperator.Contains, PayeeValue: "cafe", IgnoreAccents: true, CaseSensitive: false),
            food.Id, resto.Id, payee.Id, card.Id);

        var match = RuleEngine.Match([rule], new(acc.Id, "EUR", TransactionDirection.Debit, 500, "CAFÉ DE PARIS", "", ""), CultureInfo.GetCultureInfo("fr-FR"));
        Assert.IsNotNull(match);
        Assert.AreEqual(food.Id, match.CategoryId);
        Assert.AreEqual(resto.Id, match.SubcategoryId);

        // Disabled rule never matches
        var disabled = rule with { Enabled = false };
        Assert.IsNull(RuleEngine.Match([disabled], new(acc.Id, "EUR", TransactionDirection.Debit, 500, "CAFÉ", "", "")));

        // Priority order and Turkish culture explicit matching vs invariant default stability across UI language changes
        var trRule = new CategoryRule(Guid.NewGuid(), "TR", 0, true,
            new RuleConditions(LabelOperator: RuleTextOperator.StartsWith, LabelValue: "istanbul", CaseSensitive: false, IgnoreAccents: false),
            food.Id);
        Assert.IsNotNull(RuleEngine.Match([trRule], new(acc.Id, "EUR", TransactionDirection.Debit, 100, "", "İstanbul Market", ""), CultureInfo.GetCultureInfo("tr-TR")));

        // Default matching uses InvariantCulture so changing L.Culture (e.g. fr-FR -> tr-TR) never silently alters results
        var invRule = new CategoryRule(Guid.NewGuid(), "INV", 0, true,
            new RuleConditions(LabelOperator: RuleTextOperator.Contains, LabelValue: "internet", CaseSensitive: false, IgnoreAccents: true),
            food.Id);
        var prevCulture = L.Culture;
        try
        {
            L.SetLanguage("fr-FR");
            var frMatch = RuleEngine.Match([invRule], new(acc.Id, "EUR", TransactionDirection.Debit, 100, "", "INTERNET BOX", ""));
            L.SetLanguage("tr");
            var trMatch = RuleEngine.Match([invRule], new(acc.Id, "EUR", TransactionDirection.Debit, 100, "", "INTERNET BOX", ""));
            Assert.IsNotNull(frMatch);
            Assert.IsNotNull(trMatch);
            Assert.AreEqual(frMatch.Rule.Id, trMatch.Rule.Id);
        }
        finally
        {
            L.SetLanguage(prevCulture.Name);
        }
    }

    [TestMethod]
    public void PriorityOrderDeterminesWinnerAndReportsConflicts()
    {
        var (_, acc, food, _, tech, _, _) = Seed();
        var r1 = new CategoryRule(Guid.NewGuid(), "High", 0, true, new(LabelValue: "Amazon"), tech.Id);
        var r2 = new CategoryRule(Guid.NewGuid(), "Low", 1, true, new(LabelValue: "Amazon"), food.Id);

        var match = RuleEngine.Match([r2, r1], new(acc.Id, "EUR", TransactionDirection.Debit, 2000, "", "Amazon Order", ""));
        Assert.IsNotNull(match);
        Assert.AreEqual(r1.Id, match.Rule.Id);
        Assert.AreEqual(tech.Id, match.CategoryId);
        CollectionAssert.AreEqual(new[] { r2.Id }, match.ConflictingRuleIds.ToArray());
    }

    [TestMethod]
    public void ManualChoicesAreNeverOverwrittenByRules()
    {
        var (doc, acc, food, _, tech, payee, card) = Seed();
        var rule = new CategoryRule(Guid.NewGuid(), "R", 0, true, new(LabelValue: "Shop"), tech.Id, null, payee.Id, card.Id);
        var match = RuleEngine.Match([rule], new(acc.Id, "EUR", TransactionDirection.Debit, 1000, "", "Shop", ""))!;

        var draftManual = new TransactionDraft(new(2026, 3, 1), 10m, TransactionDirection.Debit, "Shop", CategoryName: "Alimentation");
        var applied = RuleEngine.ApplyToDraft(draftManual, match, doc);
        Assert.AreEqual("Alimentation", applied.CategoryName, "Manual category must not be overwritten.");
        Assert.AreEqual("Boulangerie", applied.PayeeName);
        Assert.AreEqual("Carte", applied.PaymentMode);
    }

    [TestMethod]
    public void BatchPreviewProtectsReconciledTransfersSplitsAndDeletedRows()
    {
        var (doc, acc, food, _, tech, _, _) = Seed();
        var rule = new CategoryRule(Guid.NewGuid(), "Auto", 0, true, new(LabelValue: "Item"), tech.Id);
        var now = DateTimeOffset.UtcNow;

        Transaction MakeTx(ReconciliationStatus status = ReconciliationStatus.Unmarked, bool deleted = false, string cat = "") =>
            new(Guid.NewGuid(), acc.Id, new(2026, 3, 1), "Item",
                new Payee(""), new Category(cat), 10m, Eur, TransactionDirection.Debit, status, "")
            { CreatedUtc = now, ModifiedUtc = now, Revision = 1, IsDeleted = deleted };

        var ok = MakeTx();
        var reconciled = MakeTx(ReconciliationStatus.Reconciled);
        var deleted = MakeTx(deleted: true);
        var transfer = MakeTx();
        var split = MakeTx();
        var manual = MakeTx(cat: "Alimentation");

        var preview = RuleEngine.PreviewBatch([rule], [ok, reconciled, deleted, transfer, split, manual], doc,
            new HashSet<Guid> { transfer.Id }, new HashSet<Guid> { split.Id });

        Assert.AreEqual(1, preview.Count(p => p.Proposed is not null));
        Assert.AreEqual(ok.Id, preview.Single(p => p.Proposed is not null).Original.Id);
        Assert.AreEqual("Tech", preview.Single(p => p.Proposed is not null).Proposed!.Category.Name);
        Assert.IsNull(preview.Single(p => p.Original.Id == reconciled.Id).Proposed);
        Assert.IsNull(preview.Single(p => p.Original.Id == deleted.Id).Proposed);
        Assert.IsNull(preview.Single(p => p.Original.Id == transfer.Id).Proposed);
        Assert.IsNull(preview.Single(p => p.Original.Id == split.Id).Proposed);
        Assert.IsNull(preview.Single(p => p.Original.Id == manual.Id).Proposed);
    }

    [TestMethod]
    public void RulesPersistThroughCurrentSchemaAndApplyInBankImportWithoutOverwriting()
    {
        var (doc, acc, food, _, _, payee, card) = Seed();
        var rule = new CategoryRule(Guid.NewGuid(), "Courses", 0, true, new(LabelValue: "Supermarket"), food.Id, null, payee.Id, card.Id);
        doc = doc with { CategoryRules = [rule] };

        var dir = Directory.CreateTempSubdirectory("MonetaRulesM40-").FullName;
        try
        {
            var path = Path.Combine(dir, "rules.moneta");
            using (var file = MonetaFile.Create(path, doc))
            {
                Assert.AreEqual(MonetaFile.CurrentSchemaVersion, file.Snapshot.SchemaVersion);
                Assert.AreEqual(1, file.Snapshot.CategoryRules.Count);
                Assert.AreEqual("Courses", file.Snapshot.CategoryRules[0].Name);
            }

            // Re-open and confirm persistence
            var inspected = MonetaFile.Inspect(path);
            Assert.AreEqual(1, inspected.CategoryRules.Count);
            Assert.AreEqual(food.Id, inspected.CategoryRules[0].CategoryId);
        }
        finally { Directory.Delete(dir, recursive: true); }

        // Test BankImportPlanner respects rules without overwriting explicit categories
        var statement = new BankImportStatement(
            BankImportFormat.Csv,
            "0".PadLeft(64, '0'),
            [new BankImportAccount("A1", "Main", "EUR")],
            [
                new BankImportRow(1, "A1", "EUR", new TransactionDraft(new(2026, 3, 1), 42m, TransactionDirection.Debit, "Supermarket Paris"), ExternalId: "e1"),
                new BankImportRow(2, "A1", "EUR", new TransactionDraft(new(2026, 3, 2), 15m, TransactionDirection.Debit, "Supermarket Lyon", CategoryName: "Tech"), ExternalId: "e2")
            ]);
        var preview = BankImportPlanner.Preview(statement, [new BankImportDestination("A1", acc.Id)], [acc], [], null, default, doc);
        Assert.AreEqual(2, preview.Rows.Count);
        Assert.AreEqual(ImportDuplicate.New, preview.Rows[0].State);
        Assert.AreEqual("Alimentation", preview.Rows[0].Source.Draft!.CategoryName, "Rule must fill empty category on imported rows.");
        Assert.AreEqual("Tech", preview.Rows[1].Source.Draft!.CategoryName, "Explicit category on imported rows must never be overwritten.");
    }

    [TestMethod]
    public void MigrationV10ToV11PreservesAllDataAndCreatesPlanningTables()
    {
        var dir = Directory.CreateTempSubdirectory("MonetaMig11-").FullName;
        try
        {
            var v10Path = Path.Combine(dir, "synthetic-v10.moneta");
            var preBackup = Path.Combine(dir, "before-mig.moneta");
            var upgradedPath = Path.Combine(dir, "upgraded-v14.moneta");

            var stamp = new DateTimeOffset(2026, 4, 1, 10, 0, 0, TimeSpan.Zero);
            var acc = new Account(Guid.NewGuid(), "Courant", Eur, 1234.56m) { CreatedUtc = stamp, ModifiedUtc = stamp };
            var tx = new Transaction(Guid.NewGuid(), acc.Id, new(2026, 4, 2), "Loyer",
                new Payee(""), new Category(""), 500m, Eur,
                TransactionDirection.Debit, ReconciliationStatus.Unmarked, "Synth v10")
            {
                CreatedUtc = stamp,
                ModifiedUtc = stamp,
                Revision = 1
            };
            var doc = new FinancialDocument(Guid.NewGuid(), "SyntheticLegacyV10", stamp, stamp, [Eur], [acc])
            {
                SelectedAccountId = acc.Id,
                OperationCount = 1
            };

            // Reconstructed synthetic v10 SQLite file using MonetaFile.SchemaSql(10)
            // (not an original binary produced by an archived 0.5.0 executable).
            BackupRestoreTests.BuildLegacy(v10Path, doc, version: 10, rows: [tx]);
            var sourceHashBefore = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(v10Path)));

            var err = Assert.ThrowsException<DocumentException>(() => MonetaFile.Open(v10Path));
            Assert.AreEqual(DocumentError.MigrationRequired, err.Error);

            using (var migrated = MonetaBackup.Migrate(v10Path, upgradedPath, preBackup))
            {
                Assert.AreEqual(MonetaFile.CurrentSchemaVersion, migrated.Snapshot.SchemaVersion);
                Assert.AreEqual(1, migrated.Snapshot.Accounts.Count);
                Assert.AreEqual(1234.56m, migrated.Snapshot.Accounts[0].OpeningBalance);
                Assert.AreEqual(1, migrated.Snapshot.OperationCount);
                Assert.AreEqual(734.56m, migrated.ReadPage(acc, 0, 10, []).AccountBalance);
            }

            // Confirm planning tables created by v10->v11 actually exist and source is bit-for-bit intact.
            using (var raw = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={upgradedPath};Mode=ReadOnly;Pooling=False"))
            {
                raw.Open();
                foreach (var table in new[] { "BudgetDefinitions", "CategoryRules", "Loans" })
                {
                    using var cmd = raw.CreateCommand();
                    cmd.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name=$n;";
                    cmd.Parameters.AddWithValue("$n", table);
                    Assert.AreEqual(1L, (long)cmd.ExecuteScalar()!, $"Missing planning table {table} after v10 migration.");
                }
            }
            var sourceHashAfter = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(v10Path)));
            Assert.AreEqual(sourceHashBefore, sourceHashAfter, "Source v10 file must remain byte-for-byte unchanged.");
            Assert.IsTrue(File.Exists(preBackup));
        }
        finally { Directory.Delete(dir, recursive: true); }
    }
}
