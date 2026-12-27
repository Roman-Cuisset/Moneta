using System.Globalization;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moneta.App;
using Moneta.Core;
using Moneta.Core.Presentation;
using Moneta.Infrastructure.ExchangeRates;
using Moneta.Infrastructure.Storage;

namespace Moneta.Tests;

[TestClass]
public sealed class Mission33BTests
{
    private static readonly DateOnly First = new(2026, 1, 1);
    private static readonly DateOnly Day = new(2026, 1, 12);
    private static readonly DateOnly End = new(2026, 1, 31);
    private static readonly DateOnly ClockDay = new(2026, 2, 1);
    private static readonly CurrencyRegistry Currencies = new();
    private string _folder = null!;
    private string PathToDocument => Path.Combine(_folder, "fictif.moneta");

    [TestInitialize]
    public void Init() => _folder = Directory.CreateTempSubdirectory("Moneta33B-").FullName;
    [TestCleanup]
    public void Cleanup() => Directory.Delete(_folder, recursive: true);

    private DocumentWorkspace CreateRegistry()
    {
        var work = new DocumentWorkspace();
        work.New("Dossier fictif");
        work.Model!.AddAccount("Compte A", Currencies.Get("EUR"), null, 0, null);
        work.Save(PathToDocument);
        return work;
    }

    private Guid AddSecondAccount(DocumentWorkspace work, string name)
    {
        var account = work.Model!.AddAccount(name, Currencies.Get("EUR"), null, 0, null);
        work.Save();
        return account.Account.Id;
    }

    private static TransactionSelection Select(Transaction row) => new(row.Id, row.Revision);
    private static ReportCriteria Criteria(params Guid[] accounts) =>
        new(First, End, accounts, false, null, Currencies.Get("EUR"), RateProvider.Nbrb, ClockDay);
    private FinancialReportEngine Engine() =>
        new(new HistoricalValuation(new HistoricalRateResolver(new SqliteRateCache(Path.Combine(_folder, "rates.sqlite")), []), TimeProvider.System, byPair: false));

    [TestMethod]
    public async Task MultiCategoryFilterIsExactForEmptyParentLeafSplitsAndOthers()
    {
        using var work = CreateRegistry();
        var m = work.Model!;
        m.SelectedAccount = m.Accounts[0];
        var account = m.Accounts[0].Account.Id;
        var t1 = m.AddTransaction(new(Day, 10m, TransactionDirection.Debit, "Courses", CategoryName: "Alimentation", SubcategoryName: "Courses"));
        _ = m.AddTransaction(new(Day, 20m, TransactionDirection.Debit, "Alimentation racine", CategoryName: "Alimentation"));
        _ = m.AddTransaction(new(Day, 30m, TransactionDirection.Debit, "Sport", CategoryName: "Loisirs", SubcategoryName: "Sport"));
        _ = m.AddTransaction(new(Day, 40m, TransactionDirection.Debit, "Loisirs racine", CategoryName: "Loisirs"));
        _ = m.AddTransaction(new(Day, 5m, TransactionDirection.Debit, "Bois", CategoryName: "Maison", SubcategoryName: "Bois"));
        var alim = m.Categories.Single(x => x.Name == "Alimentation" && x.ParentId is null);
        var courses = m.Categories.Single(x => x.Name == "Courses" && x.ParentId == alim.Id);
        var loisirs = m.Categories.Single(x => x.Name == "Loisirs" && x.ParentId is null);
        var maison = m.Categories.Single(x => x.Name == "Maison" && x.ParentId is null);
        m.SetAllocations(Select(t1), [new(t1.Id, alim.Id, courses.Id, 400), new(t1.Id, maison.Id, m.Categories.Single(x => x.Name == "Bois").Id, 600)]);
        work.Save();
        var snapshot = MonetaFile.Inspect(PathToDocument);
        var bois = snapshot.Categories.Single(item => item.ParentId == maison.Id && item.Name == "Bois");
        var categoryCriteria = new LedgerSearchCriteria { CategoryId = alim.Id, SubcategoryId = courses.Id };
        Assert.AreEqual(t1.Id, MonetaFile.SearchOperations(PathToDocument, snapshot.Id, categoryCriteria, 0).Rows.Single().Id);
        Assert.AreEqual(0L, MonetaFile.SearchOperations(PathToDocument, snapshot.Id,
            categoryCriteria with { SubcategoryId = bois.Id }, 0).Total);
        var all = MonetaFile.ReadReport(PathToDocument, snapshot, Criteria(account)).Flows;
        Assert.AreEqual(6, all.Count, "Split replaces the parent line.");
        Assert.AreEqual(105m, all.Sum(row => Math.Abs(row.Input.NativeAmount)));

        var emptyCriteria = Criteria(account) with { CategoryIds = [] };
        var emptySource = MonetaFile.ReadReport(PathToDocument, snapshot, emptyCriteria);
        Assert.AreEqual(0, emptySource.Flows.Count);
        var emptyReport = await Engine().GenerateAsync(emptyCriteria, emptySource, HistoricalRateAccess.CacheOnly);
        emptyReport.Verify();
        Assert.AreEqual(new ReportTotal(0m, 0m, 0, 0), emptyReport.Totals());
        Assert.AreEqual(0, emptyReport.ExpenseDistribution().Count);
        Assert.AreEqual(0, emptyReport.Group(ReportGrouping.Category).Count);

        var alimSource = MonetaFile.ReadReport(PathToDocument, snapshot, Criteria(account) with { CategoryIds = [alim.Id] });
        Assert.AreEqual(2, alimSource.Flows.Count);
        Assert.AreEqual(24m, alimSource.Flows.Sum(row => Math.Abs(row.Input.NativeAmount)));
        var unionSource = MonetaFile.ReadReport(PathToDocument, snapshot, Criteria(account) with { CategoryIds = [alim.Id, courses.Id] });
        Assert.AreEqual(2, unionSource.Flows.Count, "Parent and child together never count a flow twice.");
        Assert.AreEqual(24m, unionSource.Flows.Sum(row => Math.Abs(row.Input.NativeAmount)));
        var leafSource = MonetaFile.ReadReport(PathToDocument, snapshot, Criteria(account) with { CategoryIds = [courses.Id] });
        Assert.AreEqual(1, leafSource.Flows.Count);
        Assert.AreEqual(-4m, leafSource.Flows.Single().Input.NativeAmount);

        var threeCriteria = Criteria(account) with { CategoryIds = [alim.Id, loisirs.Id, maison.Id] };
        var three = await Engine().GenerateAsync(threeCriteria, MonetaFile.ReadReport(PathToDocument, snapshot, threeCriteria, balances: false), HistoricalRateAccess.CacheOnly);
        three.Verify();
        var selectedExpense = three.Totals().Expense;
        Assert.AreEqual(105m, selectedExpense);
        var distribution = three.ExpenseDistribution(int.MaxValue);
        CollectionAssert.AreEquivalent(new[] { alim.Id.ToString("D"), loisirs.Id.ToString("D"), maison.Id.ToString("D") },
            distribution.Select(row => row.Key).ToArray());
        Assert.IsFalse(distribution.Any(row => row.Key == "others"));
        var grouped = three.ExpenseDistribution(2);
        Assert.AreEqual("others", grouped[^1].Key);
        Assert.AreEqual(70m, grouped[0].Total.Expense);
        Assert.AreEqual(35m, grouped[^1].Total.Expense, "Only selected categories contribute to the Others slice.");

        var frozen = FrozenReport.Create("Filtre multicatégorie", three);
        var reproduced = frozen.Reproduce(frozen.DraftPayload!);
        Assert.AreEqual(three.Totals(), reproduced.Totals());
        CollectionAssert.AreEqual(new[] { alim.Id, loisirs.Id, maison.Id }, reproduced.Criteria.CategoryIds!.ToArray());
    }

    [TestMethod]
    public async Task MultiCategoryFilterFollowsRenamesMergesAndDeletions()
    {
        using var work = CreateRegistry();
        var m = work.Model!;
        m.SelectedAccount = m.Accounts[0];
        var account = m.Accounts[0].Account.Id;
        var row = m.AddTransaction(new(Day, 10m, TransactionDirection.Debit, "Courses", CategoryName: "Alimentation", SubcategoryName: "Courses"));
        _ = m.AddTransaction(new(Day, 20m, TransactionDirection.Debit, "Racine", CategoryName: "Alimentation"));
        var alim = m.Categories.Single(x => x.Name == "Alimentation" && x.ParentId is null);
        var courses = m.Categories.Single(x => x.Name == "Courses");
        work.Save();

        var singleCriteria = Criteria(account) with { CategoryIds = [courses.Id] };
        var singleReport = await Engine().GenerateAsync(singleCriteria,
            MonetaFile.ReadReport(PathToDocument, MonetaFile.Inspect(PathToDocument), singleCriteria, balances: false), HistoricalRateAccess.CacheOnly);
        var legacy = singleCriteria with { CategoryIds = null, CategoryId = courses.Id };
        var legacyReport = await Engine().GenerateAsync(legacy,
            MonetaFile.ReadReport(PathToDocument, MonetaFile.Inspect(PathToDocument), legacy, balances: false), HistoricalRateAccess.CacheOnly);
        Assert.AreEqual(singleReport.Totals(), legacyReport.Totals());
        var legacyFrozen = FrozenReport.Create("Ancien filtre", legacyReport);
        Assert.AreEqual(legacyReport.Totals(), legacyFrozen.Reproduce(legacyFrozen.DraftPayload!).Totals());

        m.RenameReference(ReferenceKind.Category, alim.Id, "Nourriture");
        work.Save();
        var renamed = MonetaFile.Inspect(PathToDocument);
        var renamedFlows = MonetaFile.ReadReport(PathToDocument, renamed, Criteria(account) with { CategoryIds = [alim.Id] }, balances: false).Flows;
        Assert.AreEqual(2, renamedFlows.Count);
        Assert.IsTrue(renamedFlows.All(line => line.Subject.Category == "Nourriture"));

        var bio = m.AddReference(ReferenceKind.Category, "Bio", alim.Id);
        work.Save();
        m.MergeReference(ReferenceKind.Category, courses.Id, bio);
        work.Save();
        var merged = MonetaFile.Inspect(PathToDocument);
        Assert.AreEqual(0, MonetaFile.ReadReport(PathToDocument, merged, Criteria(account) with { CategoryIds = [courses.Id] }, balances: false).Flows.Count);
        var bioFlows = MonetaFile.ReadReport(PathToDocument, merged, Criteria(account) with { CategoryIds = [bio] }, balances: false).Flows;
        Assert.AreEqual(1, bioFlows.Count);
        Assert.AreEqual(-10m, bioFlows.Single().Input.NativeAmount);
        var union = MonetaFile.ReadReport(PathToDocument, merged, Criteria(account) with { CategoryIds = [alim.Id, bio] }, balances: false).Flows;
        Assert.AreEqual(2, union.Count, "Parent plus promoted leaf stay counted once.");

        var temporary = m.AddReference(ReferenceKind.Category, "Temporaire");
        work.Save();
        m.DeleteReference(ReferenceKind.Category, temporary);
        work.Save();
        var afterDelete = MonetaFile.Inspect(PathToDocument);
        Assert.AreEqual(0, MonetaFile.ReadReport(PathToDocument, afterDelete, Criteria(account) with { CategoryIds = [temporary] }, balances: false).Flows.Count,
            "A deleted category identifier never falls back to all categories.");
        Assert.IsTrue(row.Id != Guid.Empty);
    }

    [TestMethod]
    public void ReferenceCreationUsageAndProtectedRefusals()
    {
        using var work = CreateRegistry();
        var m = work.Model!;
        m.SelectedAccount = m.Accounts[0];
        var row = m.AddTransaction(new(Day, 10m, TransactionDirection.Debit, "Achat", "Alpha", "Catégorie A", "Sous A", "Carte"));
        work.Save();
        var usage = m.GetReferenceUsage(ReferenceKind.Payee, row.PayeeId!.Value);
        Assert.AreEqual(1, usage.ActiveTransactions);

        var beta = m.AddReference(ReferenceKind.Payee, "Beta");
        Assert.AreEqual(0, m.GetReferenceUsage(ReferenceKind.Payee, beta).Total);
        Assert.IsTrue(m.UndoDraft());
        Assert.IsFalse(m.Payees.Any(item => item.Id == beta));
        Assert.IsTrue(m.RedoDraft());
        Assert.IsTrue(m.Payees.Any(item => item.Id == beta));
        Assert.ThrowsException<ArgumentException>(() => m.AddReference(ReferenceKind.Payee, "  alpha  "));
        Assert.ThrowsException<InvalidOperationException>(() => m.AddReference(ReferenceKind.Category, "Orpheline", Guid.NewGuid()));
        var root = m.Categories.Single(item => item.ParentId is null && item.Name == "Catégorie A");
        var child = m.AddReference(ReferenceKind.Category, "Sous B", root.Id);
        Assert.AreEqual(root.Id, m.Categories.Single(item => item.Id == child).ParentId);
        Assert.ThrowsException<InvalidOperationException>(() => m.DeleteReference(ReferenceKind.Category, root.Id));
        var alphaId = row.PayeeId!.Value;
        Assert.ThrowsException<InvalidOperationException>(() => m.DeleteReference(ReferenceKind.Payee, alphaId));
        m.RenameReference(ReferenceKind.Payee, beta, "Beta 2");
        work.Save();
        var saved = MonetaFile.Inspect(PathToDocument);
        Assert.AreEqual("Beta 2", saved.Payees.Single(item => item.Id == beta).Name);
        Assert.IsTrue(saved.Categories.Any(item => item.Id == child));

        m.MergeReference(ReferenceKind.Payee, alphaId, beta);
        work.Save();
        var merged = MonetaFile.Inspect(PathToDocument);
        Assert.IsFalse(merged.Payees.Any(item => item.Id == alphaId));
        var search = MonetaFile.SearchOperations(PathToDocument, merged.Id, new LedgerSearchCriteria { PayeeId = beta }, 0);
        Assert.AreEqual(1L, search.Total);
    }

    [TestMethod]
    public void ReferenceMergeReachesTransactionsBeyondTheDisplayedPage()
    {
        using var work = CreateRegistry();
        var m = work.Model!;
        m.SelectedAccount = m.Accounts[0];
        var entries = Enumerable.Range(0, 130)
            .Select(index => new TransactionDraft(Day.AddDays(index % 10), 1m + index, TransactionDirection.Debit, $"Ligne {index}", "Foule"))
            .ToArray();
        m.AddBatch(entries);
        work.Save();
        var crowd = m.Payees.Single(item => item.Name == "Foule");
        var target = m.AddReference(ReferenceKind.Payee, "Cible");
        work.Save();
        m.MergeReference(ReferenceKind.Payee, crowd.Id, target);
        work.Save();
        var saved = MonetaFile.Inspect(PathToDocument);
        var page = MonetaFile.SearchOperations(PathToDocument, saved.Id, new LedgerSearchCriteria { PayeeId = target }, 0);
        Assert.AreEqual(130L, page.Total);
        Assert.AreEqual(0L, MonetaFile.SearchOperations(PathToDocument, saved.Id, new LedgerSearchCriteria { PayeeId = crowd.Id }, 0).Total);
    }

    [TestMethod]
    public void MultiAccountSearchAndStableReferenceIdentifiers()
    {
        using var work = CreateRegistry();
        var m = work.Model!;
        var accountA = m.Accounts[0].Account.Id;
        var accountB = AddSecondAccount(work, "Compte B");
        var accountC = AddSecondAccount(work, "Compte C archivé");
        m.SelectedAccount = m.Accounts.Single(x => x.Account.Id == accountA);
        var a = m.AddTransaction(new(Day, 10m, TransactionDirection.Debit, "A", "Alpha", "Alimentation", "Courses", "Carte"));
        var alim = m.Categories.Single(x => x.Name == "Alimentation" && x.ParentId is null);
        var courses = m.Categories.Single(x => x.Name == "Courses");
        var bois = m.AddReference(ReferenceKind.Category, "Maison");
        var boisLeaf = m.AddReference(ReferenceKind.Category, "Planches", bois);
        m.SetAllocations(Select(a), [new(a.Id, alim.Id, courses.Id, 400), new(a.Id, bois, boisLeaf, 600)]);
        m.SelectedAccount = m.Accounts.Single(x => x.Account.Id == accountB);
        _ = m.AddTransaction(new(Day, 20m, TransactionDirection.Credit, "B", "Beta", "Loisirs", null, "Virement"));
        m.SelectedAccount = m.Accounts.Single(x => x.Account.Id == accountC);
        _ = m.AddTransaction(new(Day, 30m, TransactionDirection.Debit, "C", "Gamma", "Maison", null, "Espèces"));
        work.Save();
        m.SetAccountArchived(accountC, true);
        work.Save();
        var saved = MonetaFile.Inspect(PathToDocument);
        var id = saved.Id;

        Assert.AreEqual(2L, MonetaFile.SearchOperations(PathToDocument, id, new LedgerSearchCriteria { AccountIds = [accountA, accountB] }, 0).Total);
        Assert.AreEqual(0L, MonetaFile.SearchOperations(PathToDocument, id, new LedgerSearchCriteria { AccountIds = [] }, 0).Total);
        Assert.AreEqual(1L, MonetaFile.SearchOperations(PathToDocument, id, new LedgerSearchCriteria { AccountIds = [accountC] }, 0).Total);
        Assert.AreEqual(2L, MonetaFile.SearchOperations(PathToDocument, id, new LedgerSearchCriteria(), 0).Total);
        Assert.AreEqual(3L, MonetaFile.SearchOperations(PathToDocument, id, new LedgerSearchCriteria { IncludeArchived = true }, 0).Total);
        Assert.AreEqual(1L, MonetaFile.SearchOperations(PathToDocument, id, new LedgerSearchCriteria { AccountId = accountA }, 0).Total);
        Assert.AreEqual(1L, MonetaFile.SearchOperations(PathToDocument, id, new LedgerSearchCriteria { PayeeId = a.PayeeId }, 0).Total);
        Assert.AreEqual(1L, MonetaFile.SearchOperations(PathToDocument, id, new LedgerSearchCriteria { AccountIds = [accountA], PaymentMethodId = a.PaymentMethodId }, 0).Total);
        Assert.AreEqual(1L, MonetaFile.SearchOperations(PathToDocument, id, new LedgerSearchCriteria { AccountIds = [accountA], CategoryId = alim.Id }, 0).Total);
        Assert.AreEqual(1L, MonetaFile.SearchOperations(PathToDocument, id, new LedgerSearchCriteria { AccountIds = [accountA], SubcategoryId = courses.Id }, 0).Total);
        Assert.AreEqual(1L, MonetaFile.SearchOperations(PathToDocument, id, new LedgerSearchCriteria { AccountIds = [accountA], CategoryId = bois }, 0).Total,
            "Split allocations match the category identifier.");

        m.RenameReference(ReferenceKind.Payee, a.PayeeId!.Value, "Alpha renommé");
        m.RenameReference(ReferenceKind.PaymentMethod, a.PaymentMethodId!.Value, "Carte renommée");
        work.Save();
        Assert.AreEqual(1L, MonetaFile.SearchOperations(PathToDocument, id, new LedgerSearchCriteria { PayeeId = a.PayeeId, Payee = null }, 0).Total);
        Assert.AreEqual(1L, MonetaFile.SearchOperations(PathToDocument, id, new LedgerSearchCriteria { PaymentMethodId = a.PaymentMethodId }, 0).Total);
        Assert.ThrowsException<ArgumentException>(() => new LedgerSearchCriteria { AccountIds = [Guid.Empty] }.Validate());
        Assert.ThrowsException<ArgumentException>(() => new LedgerSearchCriteria { PayeeId = Guid.Empty }.Validate());
    }

    [TestMethod]
    public void SavedDisplayPreferencesRoundTripAndLegacySettingsLoadDefaults()
    {
        var path = Path.Combine(_folder, "settings.json");
        var store = new SettingsStore(path);
        store.Load();
        var documentId = Guid.NewGuid().ToString("D");
        var categoryId = Guid.NewGuid();
        var accountId = Guid.NewGuid();
        var payeeId = Guid.NewGuid();
        var criteria = new LedgerSearchCriteria
        {
            AccountIds = [accountId], IncludeArchived = true, PayeeId = payeeId, Text = "marché",
            From = First, Through = End, Kind = LedgerSearchKind.Expense, Sort = LedgerSearchSort.Amount, Descending = false
        };
        var settings = store.Current with
        {
            ReportCategoryFilters = new() { [documentId] = new CategoryFilterPreference(false, [categoryId]) },
            SavedLedgerFilters = new() { [documentId] = [new SavedLedgerFilter(Guid.NewGuid(), "Courses", criteria)] },
            RegisterLayouts = new() { [documentId] = [new RegisterColumnPreference("Mode", false, 112, "Pixel", 1)] },
            CheckNumbering = new() { [$"{documentId}|{accountId:D}"] = new CheckNumberingPreference(true, 1001, "Chèque") }
        };
        store.Save(settings);
        var reopened = new SettingsStore(path);
        reopened.Load();
        Assert.IsFalse(reopened.Current.ReportCategoryFilters[documentId].All);
        CollectionAssert.AreEqual(new[] { categoryId }, reopened.Current.ReportCategoryFilters[documentId].Ids.ToArray());
        var saved = reopened.Current.SavedLedgerFilters[documentId].Single();
        Assert.AreEqual("Courses", saved.Name);
        CollectionAssert.AreEqual(new[] { accountId }, saved.Criteria.AccountIds!.ToArray());
        Assert.AreEqual(payeeId, saved.Criteria.PayeeId);
        Assert.AreEqual(LedgerSearchStatus.All, saved.Criteria.Status);
        Assert.IsFalse(reopened.Current.RegisterLayouts[documentId].Single().Visible);
        Assert.AreEqual(1001, reopened.Current.CheckNumbering[$"{documentId}|{accountId:D}"].StartNumber);

        File.WriteAllText(path, """{"SchemaVersion":2,"Theme":"Light","CheckUpdatesAtStartup":true,"RefreshRatesAtStartup":true,"RateSource":"NBRB"}""");
        var legacy = new SettingsStore(path);
        legacy.Load();
        Assert.AreEqual(0, legacy.Current.SavedLedgerFilters.Count);
        Assert.AreEqual(0, legacy.Current.ReportCategoryFilters.Count);
        Assert.AreEqual(0, legacy.Current.CheckNumbering.Count);
        Assert.ThrowsException<SettingsException>(() => legacy.Save(legacy.Current with
        {
            SavedLedgerFilters = new() { [documentId] = [new SavedLedgerFilter(Guid.NewGuid(), "Invalide", new LedgerSearchCriteria { AccountIds = [Guid.Empty] })] }
        }));
    }

    [TestMethod]
    public void CalculatorEvaluatesDecimalArithmeticAndMoneyInputExpressions()
    {
        var french = CultureInfo.GetCultureInfo("fr-FR");
        var english = CultureInfo.GetCultureInfo("en-US");
        Assert.AreEqual(14m, FinancialCalculator.Evaluate("2+3*4", french));
        Assert.AreEqual(20m, FinancialCalculator.Evaluate("(2+3)*4", french));
        Assert.AreEqual(2.5m, FinancialCalculator.Evaluate("10/4", french));
        Assert.AreEqual(30m, FinancialCalculator.Evaluate("200*15%", french));
        Assert.AreEqual(100.10m, FinancialCalculator.Evaluate("100+10%", french));
        Assert.AreEqual(-3m, FinancialCalculator.Evaluate("-5+2", french));
        Assert.AreEqual(3m, FinancialCalculator.Evaluate(" 1,5 * 2 ", french));
        Assert.AreEqual(3m, FinancialCalculator.Evaluate(" 1.5 * 2 ", english));
        Assert.AreEqual(0.5m, FinancialCalculator.Evaluate(".5", english));
        Assert.AreEqual(4m, FinancialCalculator.Evaluate("2--2", french));
        foreach (var invalid in new[] { "", "2+", "(2", "2..3", "abc", "2 3", "5/0", "79228162514264337593543950335*2", "(((((1" })
            Assert.IsFalse(FinancialCalculator.TryEvaluate(invalid, french, out _, out var error) && error is null, invalid);

        var euro = Currencies.Get("EUR");
        Assert.AreEqual(16m, MoneyInput.ParseLocalized("10+2*3", euro));
        Assert.AreEqual(15m, MoneyInput.ParseLocalized("100*15%", euro));
        Assert.AreEqual(3m, MoneyInput.ParseLocalized("1,5*2", euro));
        Assert.ThrowsException<ArgumentException>(() => MoneyInput.ParseLocalized("10/3", euro));
        Assert.ThrowsException<ArgumentException>(() => MoneyInput.ParseLocalized("2-5", euro));
        Assert.ThrowsException<ArgumentException>(() => MoneyInput.ParseLocalized("2+", euro));
        Assert.IsFalse(FinancialCalculator.TryEvaluate("2+", french, out _, out var message));
        Assert.IsNotNull(message);
    }

    [TestMethod]
    public void ChequeNumberingProposesFirstFreeNumberWithoutRenumberingHistory()
    {
        Assert.IsTrue(CheckNumbering.TryParse("n° 42", out var parsed));
        Assert.AreEqual(42, parsed);
        Assert.IsTrue(CheckNumbering.TryParse("N°12 courses", out parsed));
        Assert.AreEqual(12, parsed);
        Assert.IsFalse(CheckNumbering.TryParse("42", out _));
        Assert.AreEqual("n° 7", CheckNumbering.Format(7));
        Assert.AreEqual(6, CheckNumbering.Next(1, ["n° 5"]));
        Assert.AreEqual(100, CheckNumbering.Next(100, ["n° 5"]));
        Assert.AreEqual(21, CheckNumbering.Next(1, ["n° 5", "n° 20"]));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => CheckNumbering.Format(0));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => CheckNumbering.Next(0, []));

        using var work = CreateRegistry();
        var m = work.Model!;
        m.SelectedAccount = m.Accounts[0];
        var account = m.Accounts[0].Account.Id;
        _ = m.AddTransaction(new(Day, 10m, TransactionDirection.Debit, "Chèque", PaymentMode: "Chèque", Notes: "n° 5"));
        work.Save();
        Assert.AreEqual(6, m.NextCheckNumber(account, 1));
        Assert.IsTrue(m.IsCheckNumberUsed(account, 5));
        var pending = m.AddTransaction(new(Day.AddDays(1), 12m, TransactionDirection.Debit, "Chèque suivant", PaymentMode: "Chèque", Notes: "n° 6"));
        Assert.AreEqual(7, m.NextCheckNumber(account, 1));
        Assert.IsTrue(m.UndoDraft());
        Assert.AreEqual(6, m.NextCheckNumber(account, 1));
        Assert.IsTrue(m.RedoDraft());
        Assert.AreEqual(7, m.NextCheckNumber(account, 1));
        var editing = m.Rows.Single(row => row.Transaction.Id == pending.Id).Transaction;
        Assert.IsFalse(m.IsCheckNumberUsed(account, 6, editing.Id));
        Assert.IsTrue(m.IsCheckNumberUsed(account, 6));
        work.Save();
        var saved = MonetaFile.Inspect(PathToDocument);
        Assert.AreEqual(7, m.NextCheckNumber(account, 1));
        var notes = MonetaFile.SearchOperations(PathToDocument, saved.Id, new LedgerSearchCriteria { AccountIds = [account] }, 0).Rows.Select(row => row.Notes).ToArray();
        CollectionAssert.AreEquivalent(new[] { "n° 5", "n° 6" }, notes, "Historical cheque numbers stay untouched.");
    }

    [TestMethod]
    public void NotesStoreSavesAtomicallyAndRejectsOversizedContent()
    {
        var path = Path.Combine(_folder, "notes", "notes.txt");
        var store = new NotesStore(path);
        Assert.AreEqual(string.Empty, store.Load());
        store.Save("Première ligne\nDeuxième ligne é");
        store.Save("Remplacement complet ✓");
        Assert.AreEqual("Remplacement complet ✓", store.Load());
        Assert.AreEqual(1, Directory.GetFiles(Path.GetDirectoryName(path)!).Length);
        Assert.ThrowsException<InvalidOperationException>(() => store.Save(new string('a', NotesStore.MaximumLength + 1)));
        Assert.ThrowsException<InvalidOperationException>(() => store.Save("texte\0interdit"));
        Assert.AreEqual("Remplacement complet ✓", store.Load());
    }
}
