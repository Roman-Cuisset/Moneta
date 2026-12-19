using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moneta.App;
using Moneta.Core;
using Moneta.Core.Imports;
using Moneta.Core.Presentation;
using Moneta.Infrastructure.ExchangeRates;
using Moneta.Infrastructure.Imports;
using Moneta.Infrastructure.Storage;

namespace Moneta.Tests;

[TestClass]
public sealed class Mission35Tests
{
    private static readonly DateOnly Day = new(2026, 12, 17);
    private string _folder = "";
    public TestContext TestContext { get; set; } = null!;

    [TestInitialize]
    public void Init() => _folder = Directory.CreateTempSubdirectory("Moneta35-").FullName;

    [TestCleanup]
    public void Cleanup() => Directory.Delete(_folder, recursive: true);

    [TestMethod]
    public void ActivePreferenceDistinguishesDefaultEmptyAndOldProfile()
    {
        var path = Path.Combine(_folder, "settings.json");
        var store = new SettingsStore(path);
        store.Load();
        CollectionAssert.AreEqual(new[] { "EUR", "BYN", "RUB" }, store.Current.ActiveCurrencyCodes.ToArray());
        var id = Guid.NewGuid();
        var profile = new BankImportProfile(id, "Relevé de test", new(BankImportFormat.Qif, ImportEncoding.Windows1251),
            [new(ImportReferenceKind.Payee, "Nom source", Guid.NewGuid())]);
        store.Save(store.Current with
        {
            ActiveCurrencyCodes = [],
            RatePairs = new() { ["EUR/USD"] = new(RateProvider.Ecb, RateProvider.Boc) },
            BankImportProfiles = [profile],
            RateSource = "CBR"
        });
        store.Load();
        Assert.AreEqual(0, store.Current.ActiveCurrencyCodes.Count);
        Assert.AreEqual(RateProvider.Boc, store.Current.RatePairs["EUR/USD"].Fallback);
        Assert.AreEqual(id, store.Current.BankImportProfiles[0].Id);
        Assert.AreEqual(profile.References![0], store.Current.BankImportProfiles[0].References![0]);
        Assert.ThrowsException<SettingsException>(() => store.Save(store.Current with { ActiveCurrencyCodes = ["XAU"] }));
        var old = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        old["SchemaVersion"] = 5;
        old.Remove("ActiveCurrencyCodes");
        File.WriteAllText(path, old.ToJsonString());
        store.Load();
        CollectionAssert.AreEqual(new[] { "EUR", "BYN", "RUB" }, store.Current.ActiveCurrencyCodes.ToArray());
        Assert.AreEqual("CBR", store.Current.RateSource);
    }

    [TestMethod]
    public void CatalogUsesIsoPrecisionAndExcludesSpecialCodes()
    {
        Assert.AreEqual(154, CurrencyCatalog.All.Count);
        foreach (var excluded in new[] { "XAU", "XDR", "CLF", "VED", "XXX", "BGN" })
            Assert.IsFalse(CurrencyCatalog.TryGet(excluded, out _), excluded);
        Assert.AreEqual(0, Iso("JPY").DecimalPlaces);
        Assert.AreEqual(2, Iso("USD").DecimalPlaces);
        Assert.AreEqual(3, Iso("KWD").DecimalPlaces);
        Assert.AreEqual(long.MaxValue, ExactMoney.ToMinorUnits(ExactMoney.FromMinorUnits(long.MaxValue, Iso("KWD")), Iso("KWD")));
        Assert.ThrowsException<ArgumentException>(() => ExactMoney.ToMinorUnits(1.01m, Iso("JPY")));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => ExactMoney.ToMinorUnits(9_223_372_036_854_776m, Iso("KWD")));
    }

    [TestMethod]
    public void DeactivationKeepsLegacyDefinitionAndNativeData()
    {
        var old = new Currency("USD", "USD historique", 3);
        var account = new Account(Guid.NewGuid(), "Ancien", old, 1.234m) { IsArchived = true };
        var snapshot = FinancialDocument.New("Ancien") with { Currencies = [old], Accounts = [account] };
        var model = new MainViewModel(snapshot);
        model.SetActiveCurrencies(["JPY", "USD"]);
        Assert.AreSame(old, model.DisplayCurrencies.Single(currency => currency.Code == "USD"));
        model.SetActiveCurrencies([]);
        CollectionAssert.AreEqual(new[] { "USD" }, model.DisplayCurrencies.Select(currency => currency.Code).ToArray());
        Assert.AreEqual(0, model.CurrencyChoicesForNewUse().Length);
        Assert.AreSame(old, model.CurrencyChoicesForNewUse(old).Single());
        Assert.IsFalse(model.IsDirty);
        Assert.AreEqual(1.234m, model.CaptureDocument().Accounts.Single().OpeningBalance);
        model.SetActiveCurrencies(["KWD"]);
        Assert.AreEqual("KWD", model.CurrencyChoicesForNewUse().Single().Code);
        Assert.AreEqual(1, model.CaptureDocument().Currencies.Count);
    }

    [TestMethod]
    public void NewCurrenciesSurviveTransferSaveAndReopenWithTheirOwnUnits()
    {
        var path = Path.Combine(_folder, "precision.moneta");
        using var workspace = new DocumentWorkspace();
        workspace.New("Précision");
        var model = workspace.Model!;
        model.SetActiveCurrencies(["JPY", "KWD"]);
        model.AddAccount("Yen", Iso("JPY"), null, 100m, null);
        var yen = model.Accounts[0].Account;
        var dinar = model.AddAccount("Dinar", Iso("KWD"), null, 1.234m, null).Account;
        Assert.IsTrue(model.UndoDraft());
        Assert.IsFalse(model.CaptureDocument().Currencies.Any(currency => currency.Code == "KWD"));
        Assert.IsTrue(model.RedoDraft());
        var transfer = model.CreateTransfer(new(yen.Id, dinar.Id, Day, 10m, 0.021m));
        workspace.Save(path);
        workspace.OpenDemo();
        workspace.Open(path);
        model = workspace.Model!;
        model.SetActiveCurrencies([]);
        Assert.AreEqual(90m, model.Accounts.Single(account => account.CurrencyCode == "JPY").Balance);
        Assert.AreEqual(1.255m, model.Accounts.Single(account => account.CurrencyCode == "KWD").Balance);
        Assert.AreEqual(2, model.DisplayCurrencies.Count);
        var detail = model.GetTransfer(transfer.Value.Id);
        Assert.AreEqual(10m, detail.Debit.Amount);
        Assert.AreEqual(0.021m, detail.Credit.Amount);
    }

    [DataTestMethod]
    [DataRow(RateProvider.Ecb, "EUR", "USD", "1.25", 1)]
    [DataRow(RateProvider.Boc, "CAD", "USD", "1.42", 1)]
    [DataRow(RateProvider.Nbp, "PLN", "USD", "4.01", 1)]
    [DataRow(RateProvider.Cnb, "CZK", "JPY", "14.796", 100)]
    public void OfficialSchemasPreserveNominalAndUnmodifiedCache(RateProvider provider, string reference, string code, string value, int nominal)
    {
        var download = Rate(provider);
        var quote = download.Rates.Quotes.Single(item => item.CurrencyCode == code);
        Assert.AreEqual(nominal, quote.Nominal);
        Assert.AreEqual(RateRules.ParseOfficialDecimal(value), quote.OfficialValue);
        Assert.AreEqual(reference, download.Rates.ReferenceCurrency);
        Assert.AreEqual(Day, download.Rates.EffectiveDate);
        var cache = new ProviderRateCache(_folder);
        cache.Store(download);
        var reloaded = new ProviderRateCache(_folder).FindForRequestedDate(provider, Day)!;
        Assert.AreEqual(download.Rates.Id, reloaded.Id);
        Assert.AreEqual(download.Rates.PayloadSha256, reloaded.PayloadSha256);
        Assert.AreEqual(quote, reloaded.Quotes.Single(item => item.CurrencyCode == code));
        Assert.IsNull(cache.Find(provider == RateProvider.Ecb ? RateProvider.Cnb : RateProvider.Ecb, Day));
    }

    [TestMethod]
    public void EcbUsesExactInverseAndRoundOnlyAtTarget()
    {
        var rates = Rate(RateProvider.Ecb).Rates;
        Assert.AreEqual(100m, RateConverter.ConvertAmount(125m, "USD", Iso("EUR"), rates));
        Assert.AreEqual(125m, RateConverter.ConvertAmount(100m, "EUR", Iso("USD"), rates));
        Assert.AreEqual(12_800m, RateConverter.ConvertAmount(100m, "USD", Iso("JPY"), rates));
        Assert.AreEqual(2m, RateConverter.ConvertAmount(2.5m, "JPY", Iso("JPY"), rates));
        Assert.ThrowsException<RateException>(() => RateConverter.ConvertAmount(1m, "BYN", Iso("EUR"), rates));
        Assert.ThrowsException<RateException>(() => OfficialRateParsers.Parse(RateProvider.Ecb, Day.AddDays(1),
            DateTimeOffset.UtcNow, RateProviders.Get(RateProvider.Ecb).Endpoint(Day.AddDays(1)), Rate(RateProvider.Ecb).Payload));
    }

    [TestMethod]
    public async Task ConfiguredFallbackAttestsActualBankAndProofReplays()
    {
        var cache = new ProviderRateCache(_folder);
        cache.Store(Rate(RateProvider.Boc));
        var settings = new Dictionary<string, RatePairPreference> { ["EUR/USD"] = new(RateProvider.Ecb, RateProvider.Boc) };
        var valuation = new HistoricalValuation(new HistoricalRateResolver(cache, []), currentPreferences: () => settings);
        var input = new HistoricalInput(HistoricalUse.Conversion, Day, 100m, "EUR");
        var result = await valuation.ValueAsync(input, Iso("USD"), RateProvider.Nbrb, HistoricalRateAccess.CacheOnly);
        Assert.AreEqual(RateProvider.Ecb, result.Proof!.Quotation!.FallbackFor);
        Assert.AreEqual(RateProvider.Boc, result.Proof.Quotation.Provider);
        Assert.AreEqual(109.15m, result.Proof.Reproduce());
        settings.Clear();
        result = await valuation.ValueAsync(input, Iso("USD"), RateProvider.Nbrb, HistoricalRateAccess.CacheOnly);
        Assert.AreEqual(HistoricalFailure.MissingRate, result.Failure);
        Assert.AreEqual(RateProvider.Cbr, OfficialRatePolicy.Route("RUB", "EUR", RateProvider.Nbrb).Primary);
        Assert.AreEqual(RateProvider.Cbr, OfficialRatePolicy.Route("BYN", "RUB", RateProvider.Cbr).Primary);
        Assert.IsFalse(OfficialRatePolicy.Compatible("RUB", "EUR").Any(info => info.Provider == RateProvider.Ecb));
    }

    [TestMethod]
    public async Task FrozenReportReplaysItsFallbackAfterPreferencesChange()
    {
        var cache = new ProviderRateCache(_folder);
        cache.Store(Rate(RateProvider.Boc));
        var preferences = new Dictionary<string, RatePairPreference> { ["EUR/USD"] = new(RateProvider.Ecb, RateProvider.Boc) };
        var account = Guid.NewGuid();
        var engine = new FinancialReportEngine(new(new(cache, []), currentPreferences: () => preferences));
        var criteria = new ReportCriteria(Day, Day, [account], false, null, Iso("USD"), RateProvider.Nbrb, Day);
        var input = new HistoricalInput(HistoricalUse.Flow, Day, 100m, "EUR", Guid.NewGuid(), 1, HistoricalFlowKind.Income);
        var content = await engine.GenerateAsync(criteria, new([new(new(account, "Synthétique"), input)], []), HistoricalRateAccess.CacheOnly);
        var frozen = FrozenReport.Create("Preuve synthétique", content);
        preferences.Clear();
        var replay = frozen.Reproduce(frozen.DraftPayload!);
        Assert.AreEqual(109.15m, replay.Totals().Income);
        Assert.AreEqual(RateProvider.Ecb, replay.Quotations.Single().FallbackFor);
        cache.Store(Rate(RateProvider.Ecb));
        var defaults = await engine.GenerateAsync(criteria, new([new(new(account, "Synthétique"), input)], []), HistoricalRateAccess.CacheOnly);
        Assert.AreEqual(new RatePairPreference(RateProvider.Ecb), defaults.Criteria.RatePairs!["EUR/USD"]);
    }

    [TestMethod]
    public void BudgetCurrencyIsAvailableWhenInactiveAndUndoDoesNotKeepAnUnusedDefinition()
    {
        var currency = new CurrencyRegistry().Get("EUR");
        var account = new Account(Guid.NewGuid(), "Synthétique", currency, 0m);
        var category = new LedgerCategory(Guid.NewGuid(), "Synthétique");
        var document = FinancialDocument.New("Budget") with { Accounts = [account], Categories = [category] };
        var model = new MainViewModel(document);
        model.SetActiveCurrencies(["KWD"]);
        var budget = new BudgetPlan(Guid.NewGuid(), "Test", new(2026, 12, 1), "KWD", 1_234, [account.Id], [category.Id]);
        model.PutBudget(budget);
        model.SetActiveCurrencies([]);
        Assert.IsTrue(model.DisplayCurrencies.Any(item => item.Code == "KWD"));
        Assert.AreEqual(1.234m, ExactMoney.FromMinorUnits(budget.PlannedMinor, model.ResolveCurrency("KWD")));
        Assert.IsTrue(model.UndoDraft());
        Assert.IsFalse(model.IsDirty);
        Assert.IsFalse(model.CaptureDocument().Currencies.Any(item => item.Code == "KWD"));
        Assert.IsTrue(model.RedoDraft());
        Assert.IsTrue(model.DisplayCurrencies.Any(item => item.Code == "KWD"));
    }

    [TestMethod]
    public void CsvSupportsMultilineFieldAndReportsInvalidDebitCredit()
    {
        var bytes = Encoding.UTF8.GetBytes("Date;Libellé;Débit;Crédit;Devise\r\n17/12/2026;\"Ligne 1\nLigne \"\"2\"\"\";12,34;;EUR\n18/12/2026;Ambigu;1,20;2,40;EUR");
        var options = new BankImportOptions(BankImportFormat.Csv, Separator: ";", DecimalSeparator: ",",
            Columns: new(Amount: 0, Debit: 3, Credit: 4, Currency: 5));
        var result = BankStatementReader.Read(bytes, options);
        var first = result.Rows[0];
        Assert.AreEqual("Ligne 1\nLigne \"2\"", first.Draft!.Label);
        Assert.AreEqual(12.34m, first.Draft.Amount);
        Assert.AreEqual(TransactionDirection.Debit, first.Draft.Direction);
        Assert.IsNotNull(result.Rows[1].Issue);
    }

    [DataTestMethod]
    [DataRow(1251, ImportEncoding.Windows1251, "Платёж")]
    [DataRow(1252, ImportEncoding.Windows1252, "Déjeuner")]
    public void CsvDecodesSelectedWindowsEncoding(int codePage, ImportEncoding encoding, string name)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var bytes = Encoding.GetEncoding(codePage).GetBytes("date;label;amount\n17/12/2026;" + name + ";10.25");
        var result = BankStatementReader.Read(bytes, new(BankImportFormat.Csv, encoding, Separator: ";"));
        Assert.AreEqual(name, result.Rows.Single().Draft!.Label);
    }

    [TestMethod]
    public void QifPreservesSplitsMarksAndTransferReference()
    {
        var statement = Read("""
            !Account
            NCourant
            TBank
            ^
            !Type:Bank
            D12/17'26
            T-12.40
            PTest
            C*
            SRepas:Midi
            EPart 1
            $-2.40
            STransport
            $-10
            ^
            D12/17'26
            T20
            PInterne
            L[Epargne]
            ^
            """, BankImportFormat.Qif, "M/d/yy");
        var split = statement.Rows[0];
        Assert.AreEqual(ReconciliationStatus.Marked, split.Status);
        Assert.AreEqual("Midi", split.Splits![0].Subcategory);
        Assert.AreEqual(-2.40m, split.Splits[0].SignedAmount);
        Assert.AreEqual("[Epargne]", statement.Rows[1].TransferReference);
    }

    [DataTestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void OfxParsesBothStatementSyntaxesWithoutUsingTheBalanceToOverwriteLedger(bool sgml)
    {
        var text = Ofx("TEST-1", 1.25m, sgml);
        var result = Read(text, BankImportFormat.Ofx);
        Assert.AreEqual("TEST-1", result.Rows.Single().ExternalId);
        Assert.AreEqual(1.25m, result.Rows.Single().Draft!.Amount);
        Assert.AreEqual("EUR", result.Accounts.Single().CurrencyCode);
        Assert.AreEqual(12.50m, result.Accounts.Single().StatementBalance);
    }

    [TestMethod]
    public void OfxCorrectionsRequireManualReview()
    {
        var text = Ofx("TEST-2", 1.25m, false).Replace("<NAME>Test</NAME>",
            "<NAME>Test</NAME><CORRECTFITID>TEST-1</CORRECTFITID><CORRECTACTION>REPLACE</CORRECTACTION>");
        var row = Read(text, BankImportFormat.Ofx).Rows.Single();
        Assert.IsNull(row.Draft);
        Assert.IsNotNull(row.Issue);
    }

    [TestMethod]
    public void ImportRejectsTruncationExternalDeclarationsAndExcessiveDepth()
    {
        Assert.ThrowsException<FormatException>(() => Read("!Type:Bank\nD17/12/2026\nT3", BankImportFormat.Qif));
        Assert.ThrowsException<FormatException>(() => Read("<!DOCTYPE OFX><OFX/>", BankImportFormat.Ofx));
        Assert.ThrowsException<FormatException>(() => Read(string.Concat(Enumerable.Repeat("<OFX>", 41)) +
            string.Concat(Enumerable.Repeat("</OFX>", 41)), BankImportFormat.Ofx));
    }

    [TestMethod]
    public async Task NewAccountAndOfxRowsAreOneUndoableDraftAndSurviveBackupAndRestore()
    {
        var path = Path.Combine(_folder, "bank.moneta");
        using var workspace = new DocumentWorkspace();
        workspace.New("Synthétique");
        var statement = Read(Ofx("FIT-A", 1.25m, false), BankImportFormat.Ofx);
        var destination = new BankImportDestination(statement.Accounts[0].Key, Guid.NewGuid(), new("Synthétique", null, null), workspace.Model!.CurrencyRegistry.Get("EUR"), 50m);
        var preview = await workspace.PreviewBankImportAsync(statement, [destination], CancellationToken.None);
        var id = preview.Rows.Single().Id;
        Assert.AreEqual(ImportDuplicate.New, preview.Rows.Single().State);
        Assert.AreEqual(0, workspace.Model!.Accounts.Count);
        Assert.AreEqual(1, workspace.StageBankImport(preview, new HashSet<Guid> { id }));
        Assert.AreEqual(51.25m, workspace.Model.Accounts.Single().Balance);
        Assert.IsTrue(workspace.Model.UndoDraft());
        Assert.AreEqual(0, workspace.Model.Accounts.Count);
        Assert.AreEqual(0, workspace.Model.PendingChanges.Count);
        Assert.IsTrue(workspace.Model.RedoDraft());
        Assert.AreEqual(id, workspace.Model.Rows.Single().Transaction.Id);
        workspace.Save(path);
        var changed = Read(Ofx("FIT-A", 1.26m, false), BankImportFormat.Ofx);
        var mapped = destination with { NewAccount = null };
        var duplicate = await workspace.PreviewBankImportAsync(changed, [mapped], CancellationToken.None);
        Assert.AreEqual(ImportDuplicate.Certain, duplicate.Rows.Single().State);
        Assert.ThrowsException<InvalidOperationException>(() => workspace.StageBankImport(duplicate, new HashSet<Guid> { id }));
        Assert.AreEqual(51.25m, workspace.Model.Accounts.Single().Balance);
        var backup = Path.Combine(_folder, "save.zip");
        workspace.Backup(backup);
        var restored = Path.Combine(_folder, "restored.moneta");
        DocumentWorkspace.Restore(backup, restored);
        workspace.Open(restored);
        Assert.AreEqual(id, workspace.Model!.Rows.Single().Transaction.Id);
        Assert.AreEqual(51.25m, workspace.Model.Accounts.Single().Balance);
    }

    [TestMethod]
    public async Task InvalidCurrencyAndDuplicateFitidNeverPublishAnything()
    {
        using var workspace = new DocumentWorkspace();
        workspace.New("Synthétique");
        var account = workspace.Model!.AddAccount("Roubles", workspace.Model.CurrencyRegistry.Get("RUB"), null, 5m, null).Account;
        var source = Read(Ofx("FIT-A", 2m, false), BankImportFormat.Ofx);
        var mismatch = await workspace.PreviewBankImportAsync(source, [new(source.Accounts[0].Key, account.Id)], CancellationToken.None);
        Assert.AreEqual(ImportDuplicate.Invalid, mismatch.Rows.Single().State);
        var euro = workspace.Model.AddAccount("Euros", workspace.Model.CurrencyRegistry.Get("EUR"), null, 0m, null).Account;
        var repeated = source with { Rows = [source.Rows[0], source.Rows[0] with { Line = 2 }] };
        var result = await workspace.PreviewBankImportAsync(repeated, [new(source.Accounts[0].Key, euro.Id)], CancellationToken.None);
        Assert.IsTrue(result.Rows.All(row => row.State == ImportDuplicate.Invalid));
        Assert.AreEqual(0, workspace.Model.PendingChanges.Count);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsExceptionAsync<TaskCanceledException>(() =>
            workspace.PreviewBankImportAsync(source, [new(source.Accounts[0].Key, euro.Id)], cancelled.Token));
    }

    [TestMethod]
    public async Task ChangedDuplicateAssessmentRequiresAnotherExplicitPreview()
    {
        using var workspace = new DocumentWorkspace();
        workspace.New("Synthétique");
        var model = workspace.Model!;
        var account = model.AddAccount("Euros", model.CurrencyRegistry.Get("EUR"), null, 0, null).Account;
        var statement = Read(Ofx("NEW", 1.25m, false), BankImportFormat.Ofx);
        var mapping = new[] { new BankImportDestination(statement.Accounts[0].Key, account.Id) };
        var preview = await workspace.PreviewBankImportAsync(statement, mapping, CancellationToken.None);
        var existing = model.AddTransaction(new(Day, 1.25m, TransactionDirection.Credit, "Test"));
        var selected = new HashSet<Guid> { preview.Rows[0].Id };
        Assert.ThrowsException<InvalidOperationException>(() => workspace.StageBankImport(preview, selected));
        Assert.AreEqual(existing.Id, model.PendingChanges.Single().Value.Id);
        var updated = await workspace.PreviewBankImportAsync(statement, mapping, CancellationToken.None);
        Assert.AreEqual(ImportDuplicate.Probable, updated.Rows.Single().State);
        Assert.AreEqual(1, workspace.StageBankImport(updated, selected));
    }

    [DataTestMethod]
    [DataRow(BankImportFormat.Qif, 50_000)]
    [DataRow(BankImportFormat.Ofx, 50_000)]
    public void StructuredFormatsPreviewPerformance(BankImportFormat format, int count)
    {
        var ofx = format == BankImportFormat.Ofx;
        var text = new StringBuilder(ofx
            ? "<OFX><STMTRS><CURDEF>EUR</CURDEF><BANKACCTFROM><ACCTID>SYNTHETIC</ACCTID></BANKACCTFROM><BANKTRANLIST>"
            : "!Type:Bank\n");
        for (var index = 1; index <= count; index++)
        {
            if (ofx)
                text.Append("<STMTTRN><DTPOSTED>20261217</DTPOSTED><TRNAMT>").Append(index)
                    .Append("</TRNAMT><FITID>").Append(index).Append("</FITID><NAME>Test</NAME></STMTTRN>");
            else text.Append("D17/12/2026\nT").Append(index).Append("\nPTest\n^\n");
        }
        if (ofx) text.Append("</BANKTRANLIST></STMTRS></OFX>");
        var bytes = Encoding.UTF8.GetBytes(text.ToString());
        var watch = Stopwatch.StartNew();
        var statement = BankStatementReader.Read(bytes, new(format));
        var parsed = watch.Elapsed;
        var account = new Account(Guid.NewGuid(), "Synthétique", Iso("EUR"), 0m);
        var preview = BankImportPlanner.Preview(statement, [new(statement.Accounts.Single().Key, account.Id)], [account], []);
        Assert.AreEqual(count, preview.Rows.Count);
        Assert.IsTrue(preview.Rows.All(row => row.State == ImportDuplicate.New));
        TestContext.WriteLine($"Mission 35 {format} {count:N0}: lecture {parsed.TotalMilliseconds:N0} ms, aperçu {(watch.Elapsed - parsed).TotalMilliseconds:N0} ms");
    }

    [DataTestMethod]
    [DataRow(50_000)]
    [DataRow(100_000)]
    public void CsvPreviewPerformance(int count)
    {
        var csv = new StringBuilder("date;label;amount\n");
        for (var index = 1; index <= count; index++) csv.Append("17/12/2026;Synthétique ").Append(index).Append(';').Append(index).Append("\n");
        var bytes = Encoding.UTF8.GetBytes(csv.ToString());
        var watch = Stopwatch.StartNew();
        var statement = BankStatementReader.Read(bytes, new(BankImportFormat.Csv, Separator: ";"));
        var parsed = watch.Elapsed;
        var account = new Account(Guid.NewGuid(), "Synthétique", Iso("EUR"), 0m);
        var preview = BankImportPlanner.Preview(statement, [new("", account.Id)], [account], []);
        Assert.AreEqual(count, preview.Rows.Count);
        Assert.IsTrue(preview.Rows.All(row => row.State == ImportDuplicate.New));
        TestContext.WriteLine($"Mission 35 CSV {count:N0}: lecture {parsed.TotalMilliseconds:N0} ms, aperçu {(watch.Elapsed - parsed).TotalMilliseconds:N0} ms");
    }

    private static Currency Iso(string code)
    {
        Assert.IsTrue(CurrencyCatalog.TryGet(code, out var value));
        return value!.ToCurrency();
    }

    private static BankImportStatement Read(string text, BankImportFormat format, string date = "dd/MM/yyyy") =>
        BankStatementReader.Read(Encoding.UTF8.GetBytes(text), new(format, DateFormat: date));

    private static string Ofx(string id, decimal amount, bool sgml)
    {
        var value = amount.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return sgml
            ? $"OFXHEADER:100\nDATA:OFXSGML\nVERSION:102\n\n<OFX><BANKMSGSRSV1><STMTTRNRS><STMTRS><CURDEF>EUR<BANKACCTFROM><BANKID>00001<ACCTID>SYNTHETIC</BANKACCTFROM><BANKTRANLIST><STMTTRN><TRNTYPE>CREDIT<DTPOSTED>20261217120000.000[0:GMT]<TRNAMT>{value}<FITID>{id}<NAME>Test</STMTTRN></BANKTRANLIST><LEDGERBAL><BALAMT>12.50<DTASOF>20261217</LEDGERBAL></STMTRS></STMTTRNRS></BANKMSGSRSV1></OFX>"
            : $"<?xml version=\"1.0\"?><OFX><BANKMSGSRSV1><STMTTRNRS><STMTRS><CURDEF>EUR</CURDEF><BANKACCTFROM><BANKID>00001</BANKID><ACCTID>SYNTHETIC</ACCTID></BANKACCTFROM><BANKTRANLIST><STMTTRN><TRNTYPE>CREDIT</TRNTYPE><DTPOSTED>20261217</DTPOSTED><TRNAMT>{value}</TRNAMT><FITID>{id}</FITID><NAME>Test</NAME></STMTTRN></BANKTRANLIST><LEDGERBAL><BALAMT>12.50</BALAMT><DTASOF>20261217</DTASOF></LEDGERBAL></STMTRS></STMTTRNRS></BANKMSGSRSV1></OFX>";
    }

    private static RateDownload Rate(RateProvider provider)
    {
        var body = provider switch
        {
            RateProvider.Ecb => "FREQ,CURRENCY,CURRENCY_DENOM,EXR_TYPE,EXR_SUFFIX,TIME_PERIOD,OBS_VALUE,UNIT_MULT\nD,USD,EUR,SP00,A,2026-12-17,1.25,0\nD,JPY,EUR,SP00,A,2026-12-17,160,0",
            RateProvider.Boc => """{ "observations": [{ "d":"2026-12-17","FXUSDCAD":{"v":"1.42"},"FXEURCAD":{"v":"1.55"}}] }""",
            RateProvider.Nbp => """[{ "table":"A","no":"001/A/NBP/2026","effectiveDate":"2026-12-17","rates":[{"code":"USD","currency":"dolar","mid":4.01}]}]""",
            RateProvider.Cnb => "17 Dec 2026 #242\nCountry|Currency|Amount|Code|Rate\nJapan|yen|100|JPY|14.796",
            _ => throw new ArgumentOutOfRangeException(nameof(provider))
        };
        return OfficialRateParsers.Parse(provider, Day, new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero),
            RateProviders.Get(provider).Endpoint(Day), Encoding.UTF8.GetBytes(body));
    }
}
