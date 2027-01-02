using Microsoft.Data.Sqlite;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moneta.App;
using Moneta.Core;
using Moneta.Core.Presentation;
using Moneta.Infrastructure.Storage;

namespace Moneta.Tests;

[TestClass]
public sealed class Mission34Tests
{
    private static readonly DateOnly Day = new(2026, 1, 15);
    private string _folder = null!;

    [TestInitialize]
    public void Init() => _folder = Directory.CreateTempSubdirectory("Moneta34-").FullName;
    [TestCleanup]
    public void Cleanup()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(_folder, recursive: true);
    }

    [TestMethod]
    public void StartupRateRefreshDefaultsToTrueAndPreservesHistoricalOrExplicitChoices()
    {
        var freshPath = Path.Combine(_folder, "fresh.json");
        var fresh = new SettingsStore(freshPath);
        fresh.Load();
        Assert.IsTrue(fresh.Current.RefreshRatesAtStartup);
        Assert.IsFalse(fresh.Current.RefreshRatesAtStartupChosen);
        Assert.IsFalse(File.Exists(freshPath));

        var missingPath = Path.Combine(_folder, "missing-field.json");
        File.WriteAllText(missingPath, """{"SchemaVersion":2,"Theme":"Light","CheckUpdatesAtStartup":true,"RateSource":"NBRB"}""");
        var missing = new SettingsStore(missingPath);
        missing.Load();
        Assert.IsTrue(missing.Current.RefreshRatesAtStartup, "Absent field uses the new default.");
        Assert.IsFalse(missing.Current.RefreshRatesAtStartupChosen);

        // Older versions stored the then-default false on any save; the value cannot be
        // distinguished from a deliberate opt-out, so a cautious upgrade keeps it.
        var legacyPath = Path.Combine(_folder, "legacy.json");
        File.WriteAllText(legacyPath, """{"SchemaVersion":2,"Theme":"Light","CheckUpdatesAtStartup":true,"RefreshRatesAtStartup":false,"RateSource":"NBRB"}""");
        var legacy = new SettingsStore(legacyPath);
        legacy.Load();
        Assert.IsFalse(legacy.Current.RefreshRatesAtStartup);
        Assert.IsTrue(legacy.Current.RefreshRatesAtStartupChosen);

        var explicitPath = Path.Combine(_folder, "explicit.json");
        var store = new SettingsStore(explicitPath);
        store.Load();
        store.Save(store.Current with { RefreshRatesAtStartup = false, RefreshRatesAtStartupChosen = true });
        var reopened = new SettingsStore(explicitPath);
        reopened.Load();
        Assert.IsFalse(reopened.Current.RefreshRatesAtStartup);
        Assert.IsTrue(reopened.Current.RefreshRatesAtStartupChosen);
        reopened.Save(reopened.Current with { Theme = "Dark" });
        var afterTheme = new SettingsStore(explicitPath);
        afterTheme.Load();
        Assert.AreEqual("Dark", afterTheme.Current.Theme);
        Assert.IsFalse(afterTheme.Current.RefreshRatesAtStartup, "Unrelated saves keep the explicit opt-out.");
        Assert.IsTrue(afterTheme.Current.RefreshRatesAtStartupChosen);
    }

    [TestMethod]
    public async Task AutomaticStartupRefreshLoadsBothBanksOnceAndRespectsDisabledStartup()
    {
        var now = new DateTimeOffset(2026, 4, 3, 12, 0, 0, TimeSpan.Zero);
        var today = new DateOnly(2026, 4, 3);

        var disabledCache = new TestCache();
        var disabledNbrb = new TestSource(RateProvider.Nbrb);
        var disabledCbr = new TestSource(RateProvider.Cbr);
        using (var disabled = new CurrentRates(
            new ExchangeRateSession(disabledCache, [disabledNbrb], new FixedClock(now)),
            new ExchangeRateSession(disabledCache, [disabledCbr], new FixedClock(now))))
        {
            await disabled.LoadAsync(false);
            Assert.AreEqual(0, disabledNbrb.Requests);
            Assert.AreEqual(0, disabledCbr.Requests);
            Assert.IsNull(disabled.StateFor(RateProvider.Nbrb).Rates);
        }

        var cache = new TestCache();
        var nbrb = new TestSource(RateProvider.Nbrb);
        var cbr = new TestSource(RateProvider.Cbr);
        using (var automatic = new CurrentRates(
            new ExchangeRateSession(cache, [nbrb], new FixedClock(now)),
            new ExchangeRateSession(cache, [cbr], new FixedClock(now))))
        {
            await automatic.LoadAsync(true);
            Assert.AreEqual(1, nbrb.Requests);
            Assert.AreEqual(1, cbr.Requests);
            Assert.AreEqual(today, automatic.StateFor(RateProvider.Nbrb).Rates!.EffectiveDate);
            Assert.AreEqual(today, automatic.StateFor(RateProvider.Cbr).Rates!.EffectiveDate);
            Assert.IsTrue(automatic.StateFor(RateProvider.Nbrb).IsPersistent);
            Assert.IsTrue(automatic.StateFor(RateProvider.Cbr).IsPersistent);

            await automatic.LoadAsync(true);
            Assert.AreEqual(1, nbrb.Requests, "Fresh automatic publications are reused for six hours.");
            Assert.AreEqual(1, cbr.Requests);
            await automatic.LoadAsync(false);
            Assert.AreEqual(1, nbrb.Requests);
            Assert.AreEqual(1, cbr.Requests);
            Assert.IsFalse(automatic.IsRefreshing);

            await automatic.LoadAsync(true, force: true);
            Assert.AreEqual(2, nbrb.Requests, "Manual refresh remains explicit.");
            Assert.AreEqual(2, cbr.Requests);
        }

        var gatedCache = new TestCache();
        var gatedNbrb = new GatedSource(RateProvider.Nbrb);
        var gatedCbr = new GatedSource(RateProvider.Cbr);
        using (var gated = new CurrentRates(
            new ExchangeRateSession(gatedCache, [gatedNbrb], new FixedClock(now)),
            new ExchangeRateSession(gatedCache, [gatedCbr], new FixedClock(now))))
        {
            var pending = gated.LoadAsync(true);
            Assert.IsFalse(pending.IsCompleted, "Startup refresh must return before either provider answers.");
            gatedNbrb.Release(ExchangeRateSessionTests.Sample(RateProvider.Nbrb));
            gatedCbr.Release(ExchangeRateSessionTests.Sample(RateProvider.Cbr));
            await pending.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.AreEqual(1, gatedNbrb.Requests);
            Assert.AreEqual(1, gatedCbr.Requests);
            Assert.IsNotNull(gated.StateFor(RateProvider.Nbrb).Rates);
            Assert.IsNotNull(gated.StateFor(RateProvider.Cbr).Rates);
        }
    }

    [TestMethod]
    public async Task SchemaEightMigrationKeepsRichLedgerBackupIntegrityAndRestore()
    {
        var source = Path.Combine(_folder, "v8-source.moneta");
        var migrated = Path.Combine(_folder, "v9-copy.moneta");
        var restoredPath = Path.Combine(_folder, "v9-restored.moneta");
        FinancialDocument before;
        TransferDetails savedTransfer;
        FrozenReport proof;
        ReportCriteria criteria;

        {
            using var work = new DocumentWorkspace();
            work.New("Dossier synthetique migration 8 vers 9");
            var model = work.Model!;
            var euro = model.CurrencyRegistry.Get("EUR");
            var bynCurrency = model.CurrencyRegistry.Get("BYN");
            var rubCurrency = model.CurrencyRegistry.Get("RUB");
            var eur = model.AddAccount("Courant EUR", euro, null, 100m, null);
            var byn = model.AddAccount("Épargne BYN", bynCurrency, null, 5000m, null);
            _ = model.AddAccount("Espèces RUB", rubCurrency, null, 1000m, null);
            model.SelectedAccount = model.Accounts.Single(item => item.Account.Id == eur.Account.Id);
            var income = model.AddTransaction(new(Day, 250m, TransactionDirection.Credit, "Recette fictive", CategoryName: "Revenus"));
            var expense = model.AddTransaction(new(Day, 45.5m, TransactionDirection.Debit, "Dépense fictive",
                "Marché fictif", "Maison", "Quotidien", "Carte"));
            work.Save(source);

            var transfer = model.CreateTransfer(new(eur.Account.Id, byn.Account.Id, Day, 100m, 300m,
                "Virement fictif", "Notes de virement", null, null, eur.Account.Id, 2m));
            work.Save();
            savedTransfer = model.GetTransfer(transfer.Value.Id);

            _ = model.StageReconciliation(new(Day, 304.5m, "RELEVE-FICTIF"), [income.Id, expense.Id]);
            work.Save();

            var euroCurrency = model.CurrencyRegistry.Get("EUR");
            criteria = new ReportCriteria(new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 31),
                [eur.Account.Id], false, null, euroCurrency, RateProvider.Nbrb, new DateOnly(2026, 2, 1));
            proof = FrozenReport.Create("Rapport figé fictif",
                new ReportContent(ReportContent.CurrentVersion, criteria, [], [], []));
            model.PutBudget(new BudgetPlan(Guid.NewGuid(), "Budget fictif", new DateOnly(2026, 1, 1), "EUR", 50000,
                [eur.Account.Id], [model.Categories.Single(item => item.Name == "Maison").Id]));
            model.AddFrozenReport(proof);
            model.AddSchedule(new ScheduleTerms(ScheduleKind.Expense, eur.Account.Id, 500, "Échéance fictive"),
                new(ScheduleUnit.Once), Day.AddDays(20));
            work.Save();
            before = MonetaFile.Inspect(source);
            Assert.AreEqual(MonetaFile.CurrentSchemaVersion, before.SchemaVersion);
            Assert.AreEqual(1L, before.TransferCount);
            Assert.AreEqual(1L, before.ReconciliationCount);
            Assert.AreEqual(1, before.Budgets.Count);
            Assert.AreEqual(1, before.FrozenReports.Count);
            Assert.AreEqual(1, before.Schedules.Count);
        }

        SqliteConnection.ClearAllPools();
        using (var sql = new SqliteConnection($"Data Source={source}"))
        {
            sql.Open();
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
        SqliteConnection.ClearAllPools();
        var originalBytes = File.ReadAllBytes(source);
        Assert.ThrowsException<DocumentException>(() => MonetaFile.Open(source), "Schema 8 requires a copy migration in 0.4.0.");

        using (var copy = new DocumentWorkspace())
        {
            copy.OpenMigratedCopy(source, migrated);
            CollectionAssert.AreEqual(originalBytes, File.ReadAllBytes(source), "The schema 8 original is never modified.");

            var recoveryPath = Path.Combine(_folder, "v9-copy.avant-migration.moneta");
            var recovery = MonetaBackup.Inspect(recoveryPath);
            Assert.AreEqual(8, recovery.Snapshot.SchemaVersion);
            Assert.AreEqual(before.LedgerDigest, recovery.Snapshot.LedgerDigest);

            var after = copy.Model!.CaptureDocument();
            Assert.AreEqual(MonetaFile.CurrentSchemaVersion, after.SchemaVersion);
            Assert.AreEqual(before.LedgerDigest, after.LedgerDigest);
            Assert.AreEqual(before.OperationCount, after.OperationCount);
            Assert.AreEqual(before.TransferCount, after.TransferCount);
            Assert.AreEqual(before.ReconciliationCount, after.ReconciliationCount);
            Assert.AreEqual(before.ReconciliationEventCount, after.ReconciliationEventCount);
            CollectionAssert.AreEquivalent(before.AccountBalances!.ToArray(), after.AccountBalances!.ToArray());
            CollectionAssert.AreEquivalent(before.AccountPointedBalances!.ToArray(), after.AccountPointedBalances!.ToArray());
            CollectionAssert.AreEquivalent(before.Accounts.ToArray(), after.Accounts.ToArray());
            CollectionAssert.AreEquivalent(before.Categories.ToArray(), after.Categories.ToArray());
            CollectionAssert.AreEquivalent(before.Payees.ToArray(), after.Payees.ToArray());
            CollectionAssert.AreEquivalent(before.PaymentMethods.ToArray(), after.PaymentMethods.ToArray());
            AssertBudgets(before.Budgets, after.Budgets);
            CollectionAssert.AreEqual(before.FrozenReports.ToArray(), after.FrozenReports.ToArray());
            CollectionAssert.AreEqual(before.Schedules.ToArray(), after.Schedules.ToArray());
            Assert.AreEqual(0, after.Allocations.Count);
            Assert.AreEqual(savedTransfer, copy.Model.GetTransfer(savedTransfer.Value.Id));
            Assert.IsTrue(savedTransfer.Fee is not null);
            Assert.AreEqual(proof.Sha256, after.FrozenReports.Single(report => report.Id == proof.Id).Sha256);
            var replayed = MonetaFile.ReadFrozenReport(migrated, after.Id, proof.Id);
            CollectionAssert.AreEqual(criteria.Accounts.ToArray(), replayed.Criteria.Accounts.ToArray());
            Assert.AreEqual(new ReportTotal(0m, 0m, 0, 0), replayed.Totals());

            using (var check = new SqliteConnection($"Data Source={migrated};Mode=ReadOnly"))
            {
                check.Open();
                using var integrity = check.CreateCommand();
                integrity.CommandText = "PRAGMA integrity_check;";
                Assert.AreEqual("ok", integrity.ExecuteScalar());
                using var version = check.CreateCommand();
                version.CommandText = "SELECT schema_version, min_reader, min_writer FROM Document;";
                using var reader = version.ExecuteReader();
                Assert.IsTrue(reader.Read());
                Assert.AreEqual((long)MonetaFile.CurrentSchemaVersion, reader.GetInt64(0));
                Assert.AreEqual((long)MonetaFile.CurrentSchemaVersion, reader.GetInt64(1), "Older Alphas must refuse this copy.");
                Assert.AreEqual((long)MonetaFile.CurrentSchemaVersion, reader.GetInt64(2));
            }

            var backup = copy.Backup(Path.Combine(_folder, "v9-backup.moneta"));
            DocumentWorkspace.Restore(backup.FilePath, restoredPath);
            var restored = MonetaFile.Inspect(restoredPath);
            Assert.AreEqual(after.LedgerDigest, restored.LedgerDigest);
            Assert.AreEqual(after.OperationCount, restored.OperationCount);
            CollectionAssert.AreEquivalent(after.AccountBalances!.ToArray(), restored.AccountBalances!.ToArray());
            using var secure = MonetaFile.ProtectCopy(restoredPath, Path.Combine(_folder, "secured.moneta"),
                Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)));
            Assert.AreNotEqual(restored.BackupFamilyId, secure.Snapshot.BackupFamilyId);
            Assert.AreEqual(MonetaBackup.Digest(restored with { BackupFamilyId = secure.Snapshot.BackupFamilyId }), MonetaBackup.Digest(secure.Snapshot));
            Assert.AreEqual(savedTransfer, secure.ReadTransfer(savedTransfer.Value.Id));
            Assert.AreEqual(1L, secure.Snapshot.ReconciliationCount);
            CollectionAssert.AreEquivalent(after.AccountPointedBalances!.ToArray(), secure.Snapshot.AccountPointedBalances!.ToArray());
            AssertBudgets(after.Budgets, restored.Budgets);
            CollectionAssert.AreEqual(after.FrozenReports.ToArray(), restored.FrozenReports.ToArray());
            CollectionAssert.AreEqual(after.Schedules.ToArray(), restored.Schedules.ToArray());
        }
    }

    private static void AssertBudgets(IReadOnlyList<BudgetPlan> expected, IReadOnlyList<BudgetPlan> actual)
    {
        Assert.AreEqual(expected.Count, actual.Count);
        for (var index = 0; index < expected.Count; index++)
        {
            var left = expected[index];
            var right = actual[index];
            Assert.AreEqual(left.Id, right.Id);
            Assert.AreEqual(left.Name, right.Name);
            Assert.AreEqual(left.Month, right.Month);
            Assert.AreEqual(left.CurrencyCode, right.CurrencyCode);
            Assert.AreEqual(left.PlannedMinor, right.PlannedMinor);
            CollectionAssert.AreEqual(left.Accounts.ToArray(), right.Accounts.ToArray());
            CollectionAssert.AreEqual(left.Categories.ToArray(), right.Categories.ToArray());
        }
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class GatedSource(RateProvider provider) : IOfficialRateSource
    {
        private readonly TaskCompletionSource<RateDownload> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public RateProvider Provider => provider;
        public int Requests { get; private set; }
        public void Release(RateDownload download) => _completion.TrySetResult(download);
        public Task<RateDownload> FetchAsync(DateOnly date, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Requests++;
            return _completion.Task.WaitAsync(cancellationToken);
        }
    }

    private sealed class TestSource(RateProvider provider) : IOfficialRateSource
    {
        public RateProvider Provider => provider;
        public int Requests { get; private set; }
        public Task<RateDownload> FetchAsync(DateOnly date, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Requests++;
            return Task.FromResult(ExchangeRateSessionTests.Sample(provider, date));
        }
    }

    private sealed class TestCache : IRateCache
    {
        public List<RateDownload> Stored { get; } = [];
        public OfficialRateSet? Find(RateProvider provider, DateOnly date, int maximumAgeDays = 31,
            CancellationToken cancellationToken = default) =>
            Stored.Select(item => item.Rates).FirstOrDefault(set => set.Provider == provider &&
                set.EffectiveDate <= date && date.DayNumber - set.EffectiveDate.DayNumber <= maximumAgeDays);
        public void Store(RateDownload download, CancellationToken cancellationToken = default) => Stored.Add(download);
        public IReadOnlyList<RateHistoryEntry> ReadHistory(RateProvider provider, int offset = 0, int count = 100,
            CancellationToken cancellationToken = default) => [];
    }
}
