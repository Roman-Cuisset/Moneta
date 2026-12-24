using System.Globalization;
using System.Text;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using DocumentFormat.OpenXml.Validation;
using Microsoft.Data.Sqlite;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moneta.Core;
using Moneta.Core.Imports;
using Moneta.Core.Presentation;
using Moneta.Infrastructure.Exports;
using Moneta.Infrastructure.Imports;
using Moneta.Infrastructure.Storage;
using PdfSharp.Pdf.IO;

namespace Moneta.Tests;

[TestClass]
public sealed class LedgerExportTests
{
    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");
    private static readonly DateOnly Day = new(2026, 12, 12);
    private DirectoryInfo _folder = null!;

    [TestInitialize]
    public void Start() => _folder = Directory.CreateTempSubdirectory("MonetaExport-");

    [TestCleanup]
    public void Finish()
    {
        foreach (var file in _folder.EnumerateFiles()) file.Delete();
        _folder.Delete();
    }

    private string PathFor(string file) => Path.Combine(_folder.FullName, file);

    [TestMethod]
    public void UnpagedSearchSelectedPageAndDateScopesHonorNativeAmounts()
    {
        var (document, account, second) = MakeDocument();
        var root = new LedgerCategory(Guid.NewGuid(), "Courses");
        var leaf = new LedgerCategory(Guid.NewGuid(), "Fruits", root.Id);
        document = document with { Categories = [root, leaf] };
        var records = Enumerable.Range(0, 152).Select(index => Row(index == 151 ? second : account,
            index is 0 or 151 ? "Outside" : "Find me", 0.25m + index,
            index == 0 ? Day.AddDays(-1) : Day) with { CategoryId = root.Id, Category = new Category(root.Name) }).ToArray();
        records[1] = records[1] with { CategoryId = null, Category = new("") };
        document = document with { Allocations = [new(records[1].Id, root.Id, leaf.Id, 80), new(records[1].Id, root.Id, null, 45)] };
        var path = PathFor("ledger.moneta");
        using var file = MonetaFile.Create(path, document, records.Select(row => new TransactionChange(row, 0)).ToArray());
        var saved = file.Snapshot;
        var criteria = new LedgerSearchCriteria { AccountIds = [account.Id], Text = "find ME", From = Day, Through = Day };
        Assert.AreEqual(100, MonetaFile.SearchOperations(path, saved.Id, criteria, 0).Rows.Count);
        var full = MonetaFile.ReadExport(path, saved, new(criteria));
        Assert.AreEqual(150, full.Operations.Count);
        var pageIds = full.Operations.Take(100).Select(row => row.Entry.Id).ToHashSet();
        Assert.AreEqual(100, MonetaFile.ReadExport(path, saved, new(criteria, pageIds)).Operations.Count);
        var selected = MonetaFile.ReadExport(path, saved, new(criteria, new HashSet<Guid> { records[1].Id }));
        Assert.AreEqual(-1.25m, selected.NativeTotals()["EUR"]);
        Assert.AreEqual(2, selected.Operations.Single().Allocations.Count);
        var category = MonetaFile.ReadExport(path, saved, new(criteria, Categories: new HashSet<Guid> { leaf.Id }));
        Assert.AreEqual(records[1].Id, category.Operations.Single().Entry.Id);
        Assert.ThrowsException<ArgumentException>(() => MonetaFile.ReadExport(path, saved,
            new(criteria, new HashSet<Guid> { records[0].Id })));
        Assert.AreEqual(saved.LedgerDigest, file.Snapshot.LedgerDigest);
    }

    [TestMethod]
    public void CsvRoundTripPreservesDatesSignedMinorUnitsAndMultilineEscaping()
    {
        var (document, account, _) = MakeDocument();
        var entry = Row(account, "=1+2", 12.30m, Day) with { Details = "Ligne « un »; \"texte\"\nLigne deux" };
        var path = PathFor("sheet.csv");
        var options = new ExportOptions { IncludeAllocations = false, DateStyle = ExportDateStyle.DayFirst, DecimalSeparator = ',',
            Columns = [ExportColumn.Date, ExportColumn.Label, ExportColumn.Amount, ExportColumn.Currency, ExportColumn.Notes] };
        ExportFiles.WriteLedger(path, false, Direct(document, entry), ExportFormat.Csv, options, English);
        var imported = BankStatementReader.Read(path, new(BankImportFormat.Csv, Separator: ";", DecimalSeparator: ",",
            Columns: new(Currency: 4, Comment: 5)));
        var draft = imported.Rows.Single().Draft!;
        Assert.AreEqual(Day, draft.Date);
        Assert.AreEqual(12.30m, draft.Amount);
        Assert.AreEqual(TransactionDirection.Debit, draft.Direction);
        Assert.AreEqual("EUR", imported.Rows.Single().CurrencyCode);
        Assert.AreEqual("'=1+2", draft.Label);
        StringAssert.Contains(draft.Notes, "Ligne deux");
        StringAssert.Contains(File.ReadAllText(path), "-12,30");
    }

    [TestMethod]
    public void LegacyCsvEncodingsAreExplicitAndDoNotReplaceCharactersSilently()
    {
        var (document, account, _) = MakeDocument();
        var entry = Row(account, "Оплата", 1.20m, Day);
        var options = new ExportOptions { Encoding = CsvEncoding.Windows1251, IncludeAllocations = false,
            Columns = [ExportColumn.Date, ExportColumn.Label, ExportColumn.Amount] };
        var path = PathFor("cp.csv");
        ExportFiles.WriteLedger(path, false, Direct(document, entry), ExportFormat.Csv, options, English);
        var read = BankStatementReader.Read(path, new(BankImportFormat.Csv, ImportEncoding.Windows1251, Separator: ";", DateFormat: "yyyy-MM-dd"));
        Assert.AreEqual(entry.Label, read.Rows.Single().Draft!.Label);
        var bytes = File.ReadAllBytes(path);
        Assert.ThrowsException<EncoderFallbackException>(() => ExportFiles.WriteLedger(path, true, Direct(document, entry),
            ExportFormat.Csv, options with { Encoding = CsvEncoding.Windows1252 }, English));
        CollectionAssert.AreEqual(bytes, File.ReadAllBytes(path));
        Assert.AreEqual(0, _folder.GetFiles("*.tmp").Length);
    }

    [TestMethod]
    public void CancellationAndOverwriteRefusalPreserveTheExistingDestination()
    {
        var (document, account, _) = MakeDocument();
        var ledger = Direct(document, Row(account, "Ordinary entry", 5m, Day));
        var path = PathFor("existing.csv");
        File.WriteAllText(path, "existing");
        Assert.ThrowsException<IOException>(() => ExportFiles.WriteLedger(path, false, ledger, ExportFormat.Csv, new(), English));
        using var request = new CancellationTokenSource();
        Assert.ThrowsException<OperationCanceledException>(() => ExportFiles.WriteLedger(path, true, ledger, ExportFormat.Csv, new(), English,
            new CancelOnProgress(request), request.Token));
        Assert.AreEqual("existing", File.ReadAllText(path));
        Assert.AreEqual(0, _folder.GetFiles("*.tmp").Length);
        ExportFiles.WriteLedger(path, true, ledger, ExportFormat.Csv, new(), English);
        StringAssert.Contains(File.ReadAllText(path), "Ordinary entry");
    }

    [TestMethod]
    public void ExcelFreezesHeaderAndPreservesLargeExactValuesAsTextWithNoFormulas()
    {
        var (document, account, _) = MakeDocument();
        var ledger = Direct(document, Row(account, "+danger", 11.80m, Day), Row(account, "Large", 92233720368547758.07m, Day));
        var path = PathFor("excel.xlsx");
        ExportFiles.WriteLedger(path, false, ledger, ExportFormat.Excel, new() { Columns = [ExportColumn.RowType, ExportColumn.Date, ExportColumn.Label,
            ExportColumn.Amount, ExportColumn.Currency] }, English);
        using var workbook = SpreadsheetDocument.Open(path, false);
        var issues = new OpenXmlValidator().Validate(workbook).Select(error => error.Description).ToArray();
        Assert.AreEqual(0, issues.Length, string.Join("\n", issues));
        var sheet = workbook.WorkbookPart!.WorksheetParts.First().Worksheet!;
        Assert.IsNotNull(sheet.GetFirstChild<AutoFilter>());
        Assert.AreEqual(PaneStateValues.Frozen, sheet.Descendants<Pane>().Single().State!.Value);
        Assert.AreEqual(0, sheet.Descendants<CellFormula>().Count());
        var first = sheet.Descendants<Row>().Skip(1).First().Elements<Cell>().ToArray();
        var last = sheet.Descendants<Row>().Last().Elements<Cell>().ToArray();
        Assert.AreEqual(CellValues.Number, first[1].DataType!.Value);
        Assert.AreEqual(CellValues.Number, first[3].DataType!.Value);
        Assert.AreEqual("-11.80", first[3].CellValue!.Text);
        Assert.AreEqual("+danger", first[2].InlineString!.InnerText);
        Assert.AreEqual("-92233720368547758.07", last[3].InlineString!.InnerText);
    }

    [TestMethod]
    public void ExcelAndOfxRepairInvalidXmlWithoutChangingValidUnicode()
    {
        var (document, account, _) = MakeDocument();
        const string label = "Été\tПлатёж ₽ \U0001F4B6 \u0001 \uD800 \uDC00 \uFFFE";
        const string repaired = "Été\tПлатёж ₽ \U0001F4B6 \uFFFD \uFFFD \uFFFD \uFFFD";
        var ledger = Direct(document, Row(account, label, 12.30m, Day));

        var excel = PathFor("unicode.xlsx");
        ExportFiles.WriteLedger(excel, false, ledger, ExportFormat.Excel,
            new() { IncludeAllocations = false, Columns = [ExportColumn.Label] }, English);
        using var workbook = SpreadsheetDocument.Open(excel, false);
        var labelCell = workbook.WorkbookPart!.WorksheetParts.First().Worksheet!.Descendants<Row>().ElementAt(1).Elements<Cell>().Single();
        Assert.AreEqual(repaired, labelCell.InlineString!.InnerText);

        var ofx = PathFor("unicode.ofx");
        ExportFiles.WriteLedger(ofx, false, ledger with
        {
            Accounts = [account],
            ClosingBalances = new Dictionary<Guid, decimal> { [account.Id] = -12.30m },
            Scope = new(new(), Statement: true)
        }, ExportFormat.Ofx, new(), English);
        var xml = System.Xml.Linq.XDocument.Load(ofx);
        Assert.AreEqual(repaired, xml.Descendants("NAME").Single().Value);
    }

    [TestMethod]
    public void QifReimportsAmountsSplitsChequeAndLinkedAccountsWithoutGuessingCurrency()
    {
        var (document, account, second) = MakeDocument();
        var root = new LedgerCategory(Guid.NewGuid(), "Courses");
        var leaf = new LedgerCategory(Guid.NewGuid(), "Fruits", root.Id);
        var model = new MainViewModel(document with { Categories = [root, leaf] });
        var entry = model.AddTransaction(new(Day, 12m, TransactionDirection.Debit, "Achat", "Magasin", "", "", "Chèque", "n° 4"));
        model.SetAllocations(new(entry.Id, entry.Revision), [new(entry.Id, root.Id, leaf.Id, 700), new(entry.Id, root.Id, null, 500)]);
        model.CreateTransfer(new(account.Id, second.Id, Day, 4m, 4m, "Référence de virement"));
        var path = PathFor("source.moneta");
        using var file = MonetaFile.Create(path, model.CaptureDocument(), model.PendingChanges, model.PendingTransfers);
        var ledger = MonetaFile.ReadExport(path, file.Snapshot, new(new()));
        var destination = PathFor("statement.qif");
        ExportFiles.WriteLedger(destination, false, ledger, ExportFormat.Qif, new() { DateStyle = ExportDateStyle.MonthFirst }, English);
        var import = BankStatementReader.Read(destination, new(BankImportFormat.Qif, DateFormat: "MM/dd/yyyy"));
        Assert.AreEqual(2, import.Accounts.Count);
        Assert.AreEqual(3, import.Rows.Count);
        Assert.IsTrue(import.Rows.All(item => item.Draft is not null));
        var ordinary = import.Rows.Single(item => item.Splits?.Count == 2);
        Assert.AreEqual(12m, ordinary.Draft!.Amount);
        Assert.AreEqual("4", ordinary.BankReference);
        Assert.AreEqual("Fruits", ordinary.Splits![0].Subcategory);
        Assert.AreEqual(-7m, ordinary.Splits[0].SignedAmount);
        Assert.AreEqual(2, import.Rows.Count(row => row.TransferReference is not null));
        var selected = ledger with { Operations = ledger.Operations.Where(row => row.Transfer?.Role == LedgerTransferLeg.Debit).ToArray() };
        Assert.ThrowsException<ArgumentException>(() => ExportFiles.Warnings(selected, ExportFormat.Qif, new(), English));
    }

    [TestMethod]
    public void OfxReimportsNativeBalancesAndStableFitIds()
    {
        var (document, account, second) = MakeDocument();
        var transactions = new[] { Row(account, "Achat", 2m, Day), Row(second, "Autre", 5m, Day.AddDays(-1)) };
        var path = PathFor("source.moneta");
        using var file = MonetaFile.Create(path, document, transactions.Select(row => new TransactionChange(row, 0)).ToArray());
        var ledger = MonetaFile.ReadExport(path, file.Snapshot, new(new() { From = Day, Through = Day }, Statement: true));
        var destination = PathFor("statement.ofx");
        ExportFiles.WriteLedger(destination, false, ledger, ExportFormat.Ofx, new(), English);
        var import = BankStatementReader.Read(destination, new(BankImportFormat.Ofx));
        Assert.AreEqual(2, import.Accounts.Count);
        var row = import.Rows.Single();
        Assert.AreEqual("MONETA-" + transactions[0].Id.ToString("N"), row.ExternalId);
        Assert.AreEqual(2m, row.Draft!.Amount);
        Assert.AreEqual("EUR", row.CurrencyCode);
        Assert.AreEqual(-5m, import.Accounts.Single(item => item.Label.Contains("0000002", StringComparison.Ordinal)).StatementBalance);
        ExportFiles.WriteLedger(destination, true, ledger, ExportFormat.Ofx, new(), English);
        Assert.AreEqual(row.ExternalId, BankStatementReader.Read(destination, new(BankImportFormat.Ofx)).Rows.Single().ExternalId);
        Assert.ThrowsException<ArgumentException>(() => ExportFiles.Warnings(ledger with { Scope = new(new()) }, ExportFormat.Ofx, new(), English));
    }

    [TestMethod]
    public void CrossCurrencyTransfersPreserveNativeLegsAndSeparateFeesWithNoCombinedTotal()
    {
        var model = new MainViewModel(FinancialDocument.New("Flux natifs synthétiques"));
        model.SetActiveCurrencies(["EUR", "KWD", "JPY"]);
        var choices = model.CurrencyChoicesForNewUse().ToDictionary(item => item.Code);
        var euro = model.AddAccount("Source", choices["EUR"], null, 0, null).Account;
        var kuwait = model.AddAccount("Destination", choices["KWD"], null, 0, null).Account;
        model.AddAccount("Compte JPY", choices["JPY"], null, 0, null);
        var yen = model.Accounts.Single(item => item.CurrencyCode == "JPY");
        model.SelectedAccount = yen;
        model.AddTransaction(new(Day, 1, TransactionDirection.Debit, "Zéro décimale"));
        var transfer = model.CreateTransfer(new(euro.Id, kuwait.Id, Day, 123.45m, 40.123m, "Référence",
            ExchangeDate: Day, RateSource: "Taux effectif synthétique", FeeAccountId: euro.Id, FeeAmount: 2.25m));
        var path = PathFor("multi.moneta");
        using var file = MonetaFile.Create(path, model.CaptureDocument(), model.PendingChanges, model.PendingTransfers);
        var ledger = MonetaFile.ReadExport(path, file.Snapshot, new(new()));
        Assert.AreEqual(4, ledger.Operations.Count);
        Assert.AreEqual(3, ledger.NativeTotals().Count);
        Assert.AreEqual(-125.70m, ledger.NativeTotals()["EUR"]);
        Assert.AreEqual(40.123m, ledger.NativeTotals()["KWD"]);
        Assert.AreEqual(-1m, ledger.NativeTotals()["JPY"]);
        foreach (var row in ledger.Operations.Where(item => item.Transfer is not null))
        {
            Assert.AreEqual(transfer.Value.Id, row.Transfer!.Id);
            Assert.AreEqual(12345L, row.Transfer.DebitedMinor);
            Assert.AreEqual(40123L, row.Transfer.CreditedMinor);
            Assert.AreEqual("Taux effectif synthétique", row.Transfer.RateSource);
        }
        Assert.AreEqual(-225L, ledger.Operations.Single(item => item.Transfer?.Role == LedgerTransferLeg.Fee).SignedMinor);
        Assert.ThrowsException<ArgumentException>(() => ExportFiles.Warnings(ledger, ExportFormat.Qif, new(), English));
    }

    [TestMethod]
    public void FrozenReportExportsStoredAmountsAndDistinguishesMissingConversion()
    {
        var (document, account, _) = MakeDocument();
        var subject = new ReportSubject(account.Id, account.Name);
        var stored = new ReportLine(subject, new(HistoricalUse.Flow, Day, -13.27m, "USD", FlowKind: HistoricalFlowKind.Expense),
            -12.34m, null, null, null);
        var unavailable = new ReportLine(subject, new(HistoricalUse.Flow, Day, 2.50m, "BYN", FlowKind: HistoricalFlowKind.Income),
            null, null, HistoricalFailure.MissingRate, "No quote");
        var report = new ReportContent(2, new(Day, Day, [account.Id], false, null, account.Currency, RateProvider.Ecb),
            [], [stored, unavailable], []);
        var destination = PathFor("report.csv");
        ExportFiles.WriteTable(destination, false, PrintableContent.Report(report, document.Name, English), ExportFormat.Csv, new());
        var csv = File.ReadAllText(destination);
        StringAssert.Contains(csv, "USD;-13.27;-12.34;");
        StringAssert.Contains(csv, "BYN;2.50;;MissingRate No quote");
    }

    [TestMethod]
    public void BankDetailsValidateCountryPatternsAndSurviveBackupAndRestore()
    {
        Assert.IsTrue(BankCoordinates.IsValidIban("FR14 2004 1010 0505 0001 3M02 606"));
        Assert.IsTrue(BankCoordinates.IsValidIban("BY13 NBRB 3600 9000 0000 2Z00 AB00"));
        Assert.IsFalse(BankCoordinates.IsValidIban("FR15 2004 1010 0505 0001 3M02 606"));
        Assert.IsFalse(BankCoordinates.IsValidIban("XX90 2004 1010 0505 0001 3M02 606"));
        Assert.IsTrue(BankCoordinates.IsValidBic("PSSTFRPPMON"));
        Assert.IsFalse(BankCoordinates.IsValidBic("PSST12PP"));
        var (document, account, _) = MakeDocument();
        var model = new MainViewModel(document);
        var coordinates = account.Coordinates! with { Iban = "FR14 2004 1010 0505 0001 3M02 606", BankAddress = "Adresse\nПариж",
            BranchCode = "00008", RibKey = "02" };
        model.EditBankCoordinates(account.Id, "Titulaire fictif", "Banque fictive", coordinates);
        Assert.IsTrue(model.UndoDraft());
        Assert.IsTrue(model.RedoDraft());
        var backup = PathFor("bank.backup.moneta");
        using (var file = MonetaFile.Create(PathFor("bank.moneta"), model.CaptureDocument()))
            MonetaBackup.Create(file, backup);
        using var restored = MonetaBackup.Restore(backup, PathFor("restored.moneta"));
        var actual = restored.Snapshot.Accounts.Single(item => item.Id == account.Id);
        Assert.AreEqual("00008", actual.Coordinates!.BranchCode);
        Assert.AreEqual("02", actual.Coordinates.RibKey);
        Assert.AreEqual("FR1420041010050500013M02606", actual.Coordinates.Iban);
        Assert.AreEqual(coordinates.BankAddress, actual.Coordinates.BankAddress);
    }

    [TestMethod]
    public void SchemaNineMigrationUsesACopyAndPreservesLegacyCoordinates()
    {
        var (document, account, _) = MakeDocument();
        var original = document with
        {
            SchemaVersion = 9,
            Accounts = [account with { Coordinates = null, BankReference = "000043", BankName = "Ancienne banque" }]
        };
        var source = PathFor("v9.moneta");
        BackupRestoreTests.BuildLegacy(source, original, 9);
        using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = source, Pooling = false }.ToString()))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "UPDATE Accounts SET bank_reference=$reference,bank_name=$bank";
            command.Parameters.AddWithValue("$reference", "000043");
            command.Parameters.AddWithValue("$bank", "Ancienne banque");
            command.ExecuteNonQuery();
        }
        var oldBytes = File.ReadAllBytes(source);
        using var migrated = MonetaBackup.Migrate(source, PathFor("v11.moneta"));
        Assert.AreEqual(MonetaFile.CurrentSchemaVersion, migrated.Snapshot.SchemaVersion);
        Assert.AreEqual("000043", migrated.Snapshot.Accounts.Single().BankReference);
        Assert.IsNull(migrated.Snapshot.Accounts.Single().Coordinates);
        CollectionAssert.AreEqual(oldBytes, File.ReadAllBytes(source));
    }

    [TestMethod]
    public void PdfPaginatesAndRetainsSelectableUnicodeContent()
    {
        var (document, account, _) = MakeDocument();
        var entries = Enumerable.Range(1, 150).Select(index => Row(account, "Épicerie • Платёж ₽ " + index, index, Day)).ToArray();
        var content = PrintableContent.Ledger(Direct(document, entries), English);
        var pages = DocumentExport.Paginate(content, new(ExportPaper.Letter, Landscape: true));
        Assert.IsTrue(pages.Pages.Count > 1);
        Assert.IsTrue(pages.Pages.SelectMany(page => page.Text).Any(item => item.Text.Contains("Платёж ₽", StringComparison.Ordinal)));
        Assert.IsTrue(pages.Pages.All(page => page.Text.All(item => item.X >= 0 && item.Y < pages.Height)));
        var path = PathFor("unicode.pdf");
        ExportFiles.WritePdf(path, false, pages);
        using var reopened = PdfReader.Open(path, PdfDocumentOpenMode.Import);
        Assert.AreEqual(pages.Pages.Count, reopened.PageCount);
        Assert.AreEqual(792d, reopened.Pages[0].Width.Point, .1);
        Assert.IsTrue(reopened.Pages[0].Contents.Elements.Count > 0);
    }

    private static (FinancialDocument, Account, Account) MakeDocument()
    {
        var euro = new CurrencyRegistry().Get("EUR");
        var first = new Account(Guid.NewGuid(), "Compte A", euro, 0m)
        { Coordinates = new(NationalAccount: "0000001", BankCode: "00101") };
        var second = new Account(Guid.NewGuid(), "Compte B", euro, 0m)
        { Coordinates = new(NationalAccount: "0000002", BankCode: "00202") };
        return (FinancialDocument.New("Essais synthétiques") with { Accounts = [first, second], SelectedAccountId = first.Id },
            first, second);
    }

    internal static Transaction Row(Account account, string label, decimal amount, DateOnly date) => new(Guid.NewGuid(), account.Id,
        date, label, new(""), new(""), amount, account.Currency, TransactionDirection.Debit, ReconciliationStatus.Unmarked, "");

    private static ExportLedger Direct(FinancialDocument document, params Transaction[] entries) => new(document, new(new()),
        document.Accounts, entries.Select(row => new ExportOperation(row, document.Accounts.Single(item => item.Id == row.AccountId), [], null)).ToArray(),
        new Dictionary<Guid, decimal>());

    private sealed class CancelOnProgress(CancellationTokenSource request) : IProgress<ExportProgress>
    {
        public void Report(ExportProgress value) => request.Cancel();
    }
}
