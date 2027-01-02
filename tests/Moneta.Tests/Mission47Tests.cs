using System.Globalization;
using System.Text;
using Microsoft.Data.Sqlite;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moneta.App;
using Moneta.Core;
using Moneta.Infrastructure.Imports;
using Moneta.Infrastructure.ExchangeRates;
using Moneta.Infrastructure.Storage;

namespace Moneta.Tests;

[TestClass]
public sealed class Mission47Tests
{
    private static readonly DateOnly Day = new(2025, 1, 8);
    private static readonly Currency Eur = new CurrencyRegistry().Get("EUR");
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "moneta-m47-" + Guid.NewGuid().ToString("N"));

    internal const string DowngradeFromV15ToV14 = """
        DROP INDEX IF EXISTS Attachments_Transaction;
        ALTER TABLE Document RENAME TO Document_v15;
        CREATE TABLE Document (
            singleton INTEGER NOT NULL PRIMARY KEY CHECK(singleton=1),
            format TEXT NOT NULL CHECK(format='Moneta'),
            document_id TEXT NOT NULL UNIQUE,
            name TEXT NOT NULL,
            schema_version INTEGER NOT NULL,
            min_reader INTEGER NOT NULL,
            min_writer INTEGER NOT NULL,
            creator_version TEXT NOT NULL,
            created_utc TEXT NOT NULL,
            modified_utc TEXT NOT NULL,
            selected_account_id TEXT
        ) STRICT;
        INSERT INTO Document(singleton,format,document_id,name,schema_version,min_reader,min_writer,creator_version,created_utc,modified_utc,selected_account_id)
        SELECT singleton,format,document_id,name,schema_version,min_reader,min_writer,creator_version,created_utc,modified_utc,selected_account_id FROM Document_v15;
        DROP TABLE Document_v15;
        ALTER TABLE Transfers DROP COLUMN declared_rate;
        """;

    internal const string DropInvestmentTables = DowngradeFromV15ToV14 + """
        DROP TABLE InvestmentTrades;
        DROP TABLE InvestmentQuotes;
        DROP TABLE InvestmentAssets;
        DROP TABLE InvestmentPortfolios;
        """;

    [TestInitialize]
    public void Init() => Directory.CreateDirectory(_folder);

    [TestCleanup]
    public void Clean() => Directory.Delete(_folder, recursive: true);

    [DataTestMethod]
    [DataRow(InvestmentCostMethod.Fifo)]
    [DataRow(InvestmentCostMethod.WeightedAverage)]
    public void BasisAndRealizedForPartialSale(InvestmentCostMethod method)
    {
        var portfolio = Portfolio(method);
        var asset = Asset();
        var document = Document([portfolio], [asset],
        [
            Trade(1, portfolio, asset, InvestmentKind.Buy, 10, 10, 1),
            Trade(2, portfolio, asset, InvestmentKind.Buy, 10, 20, 1),
            Trade(3, portfolio, asset, InvestmentKind.Sell, 11, 26, 4),
            Income(4, portfolio, asset, InvestmentKind.Dividend, 5, 1),
            Income(5, portfolio, asset, InvestmentKind.Coupon, 2, 0),
            Income(6, portfolio, asset, InvestmentKind.Income, 1, 0),
            Income(7, portfolio, asset, InvestmentKind.Fee, 0, 2)
        ], [new(Guid.NewGuid(), asset.Id, Day.AddDays(7), 24, "Synthetic close")]);
        var engine = new InvestmentEngine(document);
        engine.ValidateHistory();
        var snapshot = engine.History([Day.AddDays(7)]).Single();
        var position = snapshot.Positions.Single();
        // Costs 101 and 201, then proceeds 282. FIFO removes 121.10 and average removes 166.10.
        var exactRemaining = method == InvestmentCostMethod.Fifo ? 180.90m : 135.90m;
        var exactRealized = method == InvestmentCostMethod.Fifo ? 160.90m : 115.90m;
        Assert.AreEqual(9m, position.Quantity);
        Assert.AreEqual(exactRemaining, position.Cost);
        Assert.AreEqual(exactRemaining / 9, position.AveragePrice);
        Assert.AreEqual(216m, position.NativeValue);
        Assert.AreEqual(exactRealized, snapshot.Activity[portfolio.Id].Realized);
        Assert.AreEqual(7m, snapshot.Activity[portfolio.Id].Income);
        Assert.AreEqual(9m, snapshot.Activity[portfolio.Id].Fees);
        Assert.AreEqual(exactRealized + 5, snapshot.Activity[portfolio.Id].Result);
    }

    [TestMethod]
    public void FractionalTransferAndSplitPreserveBasisAndRejectHistoricalOversale()
    {
        var first = Portfolio();
        var second = Portfolio(InvestmentCostMethod.WeightedAverage);
        var asset = Asset();
        var opening = Trade(1, first, asset, InvestmentKind.Opening, 2.125m, 8) with { Notes = "Synthetic opening statement" };
        var transfer = new InvestmentTrade(Guid.NewGuid(), 2, first.Id, Day.AddDays(2), InvestmentKind.Transfer, asset.Id, 0.625m,
            TargetPortfolioId: second.Id);
        var split = new InvestmentTrade(Guid.NewGuid(), 3, second.Id, Day.AddDays(3), InvestmentKind.Split, asset.Id,
            SplitNumerator: 2, SplitDenominator: 1);
        var sell = Trade(4, second, asset, InvestmentKind.Sell, 1.25m, 5.6m);
        var document = Document([first, second], [asset], [opening, transfer, split, sell],
            [new(Guid.NewGuid(), asset.Id, Day.AddDays(2), 9, "Synthetic close")]);
        var engine = new InvestmentEngine(document);
        engine.ValidateHistory();
        var snapshots = engine.History([Day.AddDays(2), Day.AddDays(3), Day.AddDays(4)]);
        var imported = snapshots[0].Positions.Single(item => item.PortfolioId == second.Id);
        Assert.AreEqual(0.625m, imported.Quantity);
        Assert.AreEqual(5m, imported.Cost);
        var adjusted = snapshots[1].Positions.Single(item => item.PortfolioId == second.Id);
        Assert.AreEqual(1.25m, adjusted.Quantity);
        Assert.AreEqual(5m, adjusted.Cost);
        Assert.IsNull(adjusted.Quote);
        Assert.AreEqual(12m, snapshots[2].Positions.Single().Cost);
        Assert.AreEqual(2m, snapshots[2].Activity[second.Id].Realized);
        Assert.AreEqual(0m, snapshots[2].Activity[first.Id].Realized);
        Assert.ThrowsException<ArgumentException>(() => new InvestmentEngine(document with
        {
            Investments = document.Investments with { Trades = [opening, split, sell] }
        }).ValidateHistory());
        Assert.ThrowsException<ArgumentException>(() => new InvestmentEngine(document with
        {
            Investments = document.Investments with { Trades = [opening, transfer, split with { SplitNumerator = 1, SplitDenominator = 3 }] }
        }).ValidateHistory());
    }

    [TestMethod]
    public async Task HistoricalCurrencyIsFrozenAndMissingIsNotZero()
    {
        var portfolio = Portfolio();
        var asset = Asset() with { CurrencyCode = "USD" };
        var purchase = Trade(1, portfolio, asset, InvestmentKind.Buy, 2.5m, 10.01m, 0.08m) with
        { Gross = 20.02m, SettlementPerQuote = 0.8m, RateSource = "Synthetic settlement" };
        var quotes = new InvestmentQuote(Guid.NewGuid(), asset.Id, Day.AddDays(2), 12, "Synthetic close");
        var document = Document([portfolio], [asset], [purchase], [quotes]);
        document = document with { Currencies = [.. document.Currencies, new Currency("USD", "Synthetic dollar", 2)] };
        var engine = new InvestmentEngine(document);
        engine.ValidateHistory();
        var history = engine.History([Day.AddDays(1), Day.AddDays(2)]);
        Assert.AreEqual(20.10m, history[1].Positions.Single().Cost);
        Assert.AreEqual(25.12m, history[1].Positions.Single().QuoteCurrencyCost);
        Assert.AreEqual(30m, history[1].Positions.Single().NativeValue);
        Assert.IsNull(history[0].Positions.Single().NativeValue);
        var valuation = Valuation();
        var result = await valuation.ValuePortfolioAsync(document, portfolio, [Day.AddDays(1), Day.AddDays(2)], RateProvider.Nbrb, HistoricalRateAccess.CacheOnly);
        Assert.IsNull(result[0].Value);
        Assert.IsNull(result[1].Value);
        Assert.IsNull(result[1].Positions.Single().FxEffect);
        Assert.AreEqual(20.10m, result[1].Cost);
        var valued = await Valuation(FxPublication(Day.AddDays(2))).ValuePortfolioAsync(document, portfolio,
            [Day.AddDays(2)], RateProvider.Nbrb, HistoricalRateAccess.CacheOnly);
        Assert.AreEqual(27m, valued[0].Value);
        Assert.AreEqual(6.90m, valued[0].Unrealized);
        Assert.AreEqual(2.51m, valued[0].Positions[0].FxEffect);
        Assert.AreEqual(20.10m, valued[0].Cost);
    }

    [TestMethod]
    public async Task ExistingAndNewCashLinksAreAtomicWithUndoAndNetWorth()
    {
        using var workspace = NewWorkspace();
        var model = workspace.Model!;
        var bank = model.Accounts.Single().Account;
        var owner = Portfolio() with { CashAccountId = bank.Id };
        var asset = Asset();
        var imported = model.AddTransaction(new(Day.AddDays(1), 101, TransactionDirection.Debit, "Existing synthetic debit"));
        workspace.Save();
        var purchase = Trade(1, owner, asset, InvestmentKind.Buy, 10, 10, 1) with { LedgerId = imported.Id };
        var sale = Trade(2, owner, asset, InvestmentKind.Sell, 2, 12, 1);
        model.StageInvestments(new([owner], [asset], [purchase], [new(Guid.NewGuid(), asset.Id, Day.AddDays(2), 12, "Fixture")]));
        model.StageInvestments(model.Investments with { Trades = [purchase, sale] }, bank.Id, sale.Id);
        var linked = model.Investments.Trades.Single(item => item.Id == sale.Id);
        Assert.IsNotNull(linked.LedgerId);
        Assert.AreEqual(1, model.PendingChanges.Count);
        Assert.IsTrue(model.UndoDraft());
        Assert.AreEqual(0, model.PendingChanges.Count);
        Assert.AreEqual(1, model.Investments.Trades.Count);
        Assert.IsTrue(model.RedoDraft());
        Assert.AreEqual(linked.LedgerId, model.PendingChanges.Single().Value.Id);
        workspace.Save();
        var snapshot = MonetaFile.Inspect(workspace.FilePath!);
        Assert.AreEqual(2L, snapshot.OperationCount);
        Assert.AreEqual(922m, snapshot.AccountBalances![bank.Id]);
        var date = Day.AddDays(2);
        var criteria = new ReportCriteria(Day, date, [bank.Id], false, null, Eur, RateProvider.Nbrb);
        var report = MonetaFile.ReadReport(workspace.FilePath!, snapshot, criteria);
        Assert.AreEqual(0, report.Flows.Count);
        var bankPoint = new NetWorthPoint(date, [], 922, 0, 922, [], false, false);
        var bankHistory = new NetWorthSeries(Eur, [bankPoint], null, [], []);
        var consolidated = await Valuation().IncludeInNetWorthAsync(snapshot, bankHistory, [date], Eur, RateProvider.Nbrb,
            HistoricalRateAccess.CacheOnly);
        Assert.AreEqual(96m, consolidated.Latest!.Investments);
        Assert.AreEqual(922m, consolidated.Latest.LiquidAssets);
        Assert.AreEqual(1018m, consolidated.Latest.NetWorth);
        var excluded = snapshot with { Investments = snapshot.Investments with { Portfolios = [owner with { IncludeInNetWorth = false }] } };
        Assert.AreEqual(922m, (await Valuation().IncludeInNetWorthAsync(excluded, bankHistory, [date], Eur, RateProvider.Nbrb,
            HistoricalRateAccess.CacheOnly)).Latest!.NetWorth);
        var noQuote = snapshot with { Investments = snapshot.Investments with { Quotes = [] } };
        var incomplete = await Valuation().IncludeInNetWorthAsync(noQuote, bankHistory, [date], Eur, RateProvider.Nbrb,
            HistoricalRateAccess.CacheOnly);
        Assert.IsNull(incomplete.Latest!.NetWorth);
        Assert.AreEqual(1, incomplete.Latest.MissingInvestmentCount);
        Assert.AreEqual(922m, incomplete.Latest.LiquidAssets);
        model.NavigateToInvestmentLedger(imported.Id);
        Assert.AreEqual(imported.Id, model.SelectedRow!.Transaction.Id);
        Assert.ThrowsException<ArgumentException>(() => model.EditTransaction(imported.Id, 1, new(Day.AddDays(1), 200,
            TransactionDirection.Debit, "Rejected change")));
        workspace.WithFile((file, _) =>
        {
            var tampered = file.Snapshot with { Investments = file.Snapshot.Investments with { Trades =
                [purchase with { LedgerId = Guid.NewGuid() }, linked] } };
            Assert.ThrowsException<DocumentException>(() => file.Save(tampered));
            Assert.IsTrue(file.Snapshot.Investments.ContentEquals(snapshot.Investments));
            return true;
        });
    }

    [TestMethod]
    public void Schema13CopyMigrationPreservesOrdinaryAndProtectedOriginal()
    {
        var source = Path.Combine(_folder, "before.moneta");
        var fixture = FinancialDocument.New("Synthetic schema 13");
        using (var file = MonetaFile.Create(source, fixture)) { }
        using (var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = source, Pooling = false }.ToString()))
        {
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = DropInvestmentTables + """
                UPDATE Document SET schema_version=13,min_reader=13,min_writer=13,creator_version='Moneta-13';
                UPDATE MigrationHistory SET version=13,migration_id='create-v13',definition='native-accounts-v13';
                PRAGMA user_version=13;
                PRAGMA journal_mode=DELETE;
                """;
            command.ExecuteNonQuery();
        }
        var original = File.ReadAllBytes(source);
        using (var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = source, Pooling = false }.ToString()))
        {
            db.Open();
            using var wal = db.CreateCommand();
            wal.CommandText = "PRAGMA journal_mode=WAL;";
            Assert.AreEqual("wal", wal.ExecuteScalar());
        }
        var originalWal = File.ReadAllBytes(source);
        var migratedPath = Path.Combine(_folder, "after.moneta");
        var recoveryPath = Path.Combine(_folder, "recovery.moneta");
        using var upgraded = MonetaBackup.Migrate(source, migratedPath, recoveryPath);
        Assert.AreEqual(MonetaFile.CurrentSchemaVersion, upgraded.Snapshot.SchemaVersion);
        Assert.AreEqual(fixture.Id, upgraded.Snapshot.Id);
        Assert.AreEqual(0L, upgraded.Snapshot.OperationCount);
        Assert.IsTrue(upgraded.Snapshot.Investments.ContentEquals(InvestmentBook.Empty));
        CollectionAssert.AreEqual(originalWal, File.ReadAllBytes(source));
        upgraded.Close();
        Assert.IsTrue(File.Exists(recoveryPath + ".manifest.json"));
        foreach (var path in new[] { source, migratedPath, recoveryPath })
        {
            Assert.IsFalse(File.Exists(path + "-wal"));
            Assert.IsFalse(File.Exists(path + "-shm"));
            if (OperatingSystem.IsWindows()) Assert.IsFalse(File.Exists(path + ".lock"));
        }

        const string password = "synthetic M47 migration phrase";
        var protectedSource = Path.Combine(_folder, "before-protected.moneta");
        var protectedRecovery = Path.Combine(_folder, "recovery-protected.moneta");
        using (var key = ProtectionKey.Derive(password))
            File.WriteAllBytes(protectedSource, ProtectedEnvelope.Seal(key, original).Bytes);
        var envelope = File.ReadAllBytes(protectedSource);
        var protectedTarget = Path.Combine(_folder, "after-protected.moneta");
        using var protectedCopy = MonetaFile.MigrateProtectedCopy(protectedSource, protectedTarget,
            protectedRecovery, password);
        Assert.AreEqual(upgraded.Snapshot.LedgerDigest, protectedCopy.Snapshot.LedgerDigest);
        CollectionAssert.AreEqual(envelope, File.ReadAllBytes(protectedSource));
        CollectionAssert.AreEqual(envelope, File.ReadAllBytes(protectedRecovery));
        protectedCopy.Close();
        foreach (var path in new[] { protectedSource, protectedTarget, protectedRecovery })
        {
            Assert.IsFalse(File.Exists(path + "-wal"));
            Assert.IsFalse(File.Exists(path + "-shm"));
            if (OperatingSystem.IsWindows()) Assert.IsFalse(File.Exists(path + ".lock"));
        }
    }

    [TestMethod]
    public void CsvRejectsWrongIdentityDuplicateAndInvalidColumns()
    {
        var asset = Asset();
        var other = asset with { Id = Guid.NewGuid(), Exchange = "OTHER" };
        var book = new InvestmentBook([], [asset, other], [], []);
        var header = "asset_id,date,currency,price,source,observed_at\n";
        var valid = $"{other.Id:D},2025-01-08,EUR,12.123456789012,\"Source, example\",2025-01-08T18:00:00+01:00\n";
        using var import = Input(header + valid);
        var item = InvestmentQuoteCsv.Parse(import, book).Single();
        Assert.AreEqual(other.Id, item.AssetId);
        Assert.AreEqual(12.123456789012m, item.Price);
        Assert.AreEqual("Source, example", item.Source);
        foreach (var invalid in new[] { header + valid + valid, header + valid.Replace("EUR", "USD"),
                     header + valid.Replace("12.123456789012", "12.1234567890123"), "bad header\n" + valid })
        {
            using var stream = Input(invalid);
            Assert.ThrowsException<ArgumentException>(() => InvestmentQuoteCsv.Parse(stream, book));
        }
    }

    [TestMethod]
    public async Task ProviderTimeoutUnavailableAndInvalidResponseDoNotInventQuotes()
    {
        var request = new InvestmentQuoteRequest("SYN", "PLACE", "EUR", Day);
        var service = new InvestmentQuoteProviderService(TimeSpan.FromMilliseconds(100));
        var asset = Guid.NewGuid();
        Assert.IsNull(await service.FetchAsync(new QuoteProvider((_, _) => Task.FromResult<InvestmentProviderQuote?>(null)), request, asset));
        await Assert.ThrowsExceptionAsync<ArgumentException>(() => service.FetchAsync(new QuoteProvider((row, _) =>
            Task.FromResult<InvestmentProviderQuote?>(new(row with { CurrencyCode = "USD" }, 1, null))), request, asset));
        try
        {
            await service.FetchAsync(new QuoteProvider(async (_, token) =>
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
                return null;
            }), request, asset);
            Assert.Fail("Provider timeout was ignored.");
        }
        catch (OperationCanceledException) { }
    }

    [TestMethod]
    public void ProtectedDraftRestoresInvestmentHistoryAndUnvalidatedForm()
    {
        const string password = "fictitious M47 local portfolio phrase";
        const string marker = "M47-SYNTHETIC-PORTFOLIO-1609";
        var path = Path.Combine(_folder, "protected.moneta");
        using var work = new DocumentWorkspace();
        work.NewProtected("Synthetic", path, password);
        var portfolio = Portfolio() with { Name = marker };
        var asset = Asset();
        var trade = Trade(1, portfolio, asset, InvestmentKind.Buy, 10, 10);
        work.Model!.StageInvestments(new([portfolio], [asset], [trade], []));
        var modal = new ModalDraftState(ModalDraftState.InvestmentsKind, trade.Id,
            new() { ["mode"] = "trade", ["price"] = "partial synthetic input" });
        work.StageDraft(work.CaptureCurrentDraft(null, null, 0, [modal])!);
        work.Lock(LockReason.Manual);
        Assert.IsNull(work.Model);
        DraftSnapshot? restored = null;
        work.Unlock(password, value => restored = value);
        Assert.AreEqual("partial synthetic input", restored!.Modals!.Single().Fields["price"]);
        Assert.AreEqual(100m, work.Model!.Investments.Trades.Single().Gross);
        Assert.IsTrue(work.Model.UndoDraft());
        Assert.AreEqual(0, work.Model.Investments.Trades.Count);
        Assert.IsTrue(work.Model.RedoDraft());
        work.Save();
        Assert.AreEqual(-1, File.ReadAllBytes(path).AsSpan().IndexOf(Encoding.UTF8.GetBytes(marker)));
        var backup = Path.Combine(_folder, "protected-backup.moneta");
        var copy = Path.Combine(_folder, "protected-restored.moneta");
        work.BackupProtected(backup);
        DocumentWorkspace.RestoreProtected(backup, copy, password);
        using var reopened = new DocumentWorkspace();
        reopened.OpenProtected(copy, password);
        Assert.AreEqual(trade.Id, reopened.Model!.Investments.Trades.Single().Id);
        Assert.AreEqual(marker, reopened.Model.Investments.Portfolios.Single().Name);
    }

    [TestMethod]
    public void CashTransfersAndReconciliationProtectLedgerAndPortfolio()
    {
        using var workspace = NewWorkspace();
        var model = workspace.Model!;
        var source = model.Accounts.Single().Account;
        var settlement = model.AddAccount("Synthetic settlement", Eur, null, 0, null).Account;
        workspace.Save();
        var deposit = model.CreateTransfer(new(source.Id, settlement.Id, Day, 200, 200));
        var withdrawal = model.CreateTransfer(new(settlement.Id, source.Id, Day.AddDays(1), 30, 30));
        var portfolio = Portfolio() with { CashAccountId = settlement.Id };
        var asset = Asset();
        var incoming = new InvestmentTrade(Guid.NewGuid(), 1, portfolio.Id, Day, InvestmentKind.Deposit,
            Gross: 200, SettlementCode: "EUR", ReferencePerSettlement: 1, LedgerId: deposit.Credit.Id);
        var outgoing = new InvestmentTrade(Guid.NewGuid(), 2, portfolio.Id, Day.AddDays(1), InvestmentKind.Withdrawal,
            Gross: 30, SettlementCode: "EUR", ReferencePerSettlement: 1, LedgerId: withdrawal.Debit.Id);
        var book = new InvestmentBook([portfolio], [asset], [incoming, outgoing], []);
        Assert.ThrowsException<ArgumentException>(() => model.StageInvestments(book with
        {
            Trades = [incoming with { LedgerId = deposit.Debit.Id }, outgoing]
        }));
        model.StageInvestments(book);
        Assert.ThrowsException<ArgumentException>(() => model.DeleteTransfer(deposit.Value.Id, deposit.Value.Revision));
        workspace.Save();
        var saved = MonetaFile.Inspect(workspace.FilePath!);
        Assert.AreEqual(1000m, saved.AccountBalances!.Values.Sum());
        Assert.AreEqual(4L, saved.OperationCount);
        var net = new InvestmentEngine(saved).History([Day.AddDays(1)])[0].Activity[portfolio.Id];
        Assert.AreEqual(200m, net.Deposits);
        Assert.AreEqual(30m, net.Withdrawals);
        Assert.AreEqual(0m, net.Result);
        var criteria = new ReportCriteria(Day, Day.AddDays(1), [source.Id, settlement.Id], false, null, Eur, RateProvider.Nbrb);
        Assert.AreEqual(0, MonetaFile.ReadReport(workspace.FilePath!, saved, criteria).Flows.Count);
        model.NavigateToInvestmentLedger(deposit.Credit.Id);
        model.StageReconciliation(new(Day.AddDays(1), 200, "Synthetic checking"), [deposit.Credit.Id]);
        workspace.Save();
        Assert.ThrowsException<ArgumentException>(() => model.StageInvestments(book with { Trades = [outgoing] }));
        var amendedNotes = incoming with { Notes = "Synthetic note" };
        model.StageInvestments(book with { Trades = [amendedNotes, outgoing] });
        workspace.Save();
        Assert.AreEqual(ReconciliationStatus.Reconciled, model.InvestmentLedgerRow(deposit.Credit.Id)!.Status);
    }

    private DocumentWorkspace NewWorkspace()
    {
        var work = new DocumentWorkspace();
        work.New("Synthetic M47");
        work.Model!.AddAccount("Synthetic bank", Eur, null, 1000, null);
        work.Save(Path.Combine(_folder, "registry.moneta"));
        return work;
    }

    private static MemoryStream Input(string text) => new(Encoding.UTF8.GetBytes(text));
    internal static InvestmentPortfolio Portfolio(InvestmentCostMethod method = InvestmentCostMethod.Fifo) =>
        new(Guid.NewGuid(), "Synthetic portfolio", "EUR", method, true);
    internal static InvestmentAsset Asset() => new(Guid.NewGuid(), "Synthetic instrument", "SYN", InvestmentAssetKind.Etf, "EUR", 4);
    internal static FinancialDocument Document(InvestmentPortfolio[] portfolios, InvestmentAsset[] assets, InvestmentTrade[] trades, InvestmentQuote[] quotes) =>
        FinancialDocument.New("Synthetic M47 fixture") with { Investments = new(portfolios, assets, trades, quotes) };
    internal static InvestmentTrade Trade(int sequence, InvestmentPortfolio portfolio, InvestmentAsset asset, InvestmentKind kind,
        decimal quantity, decimal price, decimal fee = 0) => new(Guid.NewGuid(), sequence, portfolio.Id, Day.AddDays(sequence), kind,
        asset.Id, quantity, price, InvestmentRules.Round(quantity * price, Eur), fee, "EUR", 1, 1);
    private static InvestmentTrade Income(int sequence, InvestmentPortfolio portfolio, InvestmentAsset asset, InvestmentKind kind,
        decimal gross, decimal fee) => new(Guid.NewGuid(), sequence, portfolio.Id, Day.AddDays(sequence), kind, asset.Id,
        Gross: gross, Fee: fee, SettlementCode: "EUR", ReferencePerSettlement: 1);

    private sealed class QuoteProvider(Func<InvestmentQuoteRequest, CancellationToken, Task<InvestmentProviderQuote?>> fetch) : IInvestmentQuoteProvider
    {
        public string Source => "Synthetic provider";
        public Task<InvestmentProviderQuote?> FetchAsync(InvestmentQuoteRequest request, CancellationToken token) => fetch(request, token);
    }

    private static InvestmentValuation Valuation(OfficialRateSet? set = null) => new(new(new HistoricalRateResolver(new HistoryCache(set), []), byPair: false));
    private static OfficialRateSet FxPublication(DateOnly date)
    {
        var day = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var payload = $$"""
            [{"Date":"{{day}}T00:00:00","Cur_ID":1,"Cur_Abbreviation":"EUR","Cur_Scale":1,"Cur_OfficialRate":3},
             {"Date":"{{day}}T00:00:00","Cur_ID":2,"Cur_Abbreviation":"USD","Cur_Scale":1,"Cur_OfficialRate":2.7}]
            """;
        return OfficialRateParsers.Parse(RateProvider.Nbrb, date, date.ToDateTime(new TimeOnly(12, 0), DateTimeKind.Utc),
            $"https://api.nbrb.by/exrates/rates?ondate={day}&periodicity=0", Encoding.UTF8.GetBytes(payload)).Rates;
    }
    private sealed class HistoryCache(OfficialRateSet? set) : IHistoricalRateCache
    {
        public OfficialRateSet? FindForRequestedDate(RateProvider provider, DateOnly date, CancellationToken token) =>
            set?.RequestedDate == date && set.Provider == provider ? set : null;
        public void Store(RateDownload download, CancellationToken token) { }
    }
}
