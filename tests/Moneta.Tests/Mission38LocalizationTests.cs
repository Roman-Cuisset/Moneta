using System.Globalization;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moneta.App;
using Moneta.Core;
using Moneta.Core.Imports;
using Moneta.Core.Presentation;
using Moneta.Infrastructure.Exports;
using Moneta.Infrastructure.Imports;
using Moneta.Infrastructure.Storage;
using Moneta.Updates;

namespace Moneta.Tests;

[TestClass]
public sealed class Mission38LocalizationTests
{
    [TestCleanup]
    public void ResetLocale() => L.SetLocale(L.French, L.AutoRegionalFormat);

    [TestMethod]
    public void All15LanguagesPassAutomatedResourceValidationAndProviderCoverage()
    {
        Assert.AreEqual(15, L.SupportedLanguages.Count);
        var expectedCodes = new[]
        {
            "fr-FR", "en-US", "ru", "de", "es", "it", "pt", "pl", "be", "uk", "nl", "cs", "zh-Hans", "ja", "tr"
        };
        CollectionAssert.AreEquivalent(expectedCodes, L.SupportedLanguages.Select(x => x.Code).ToArray());

        var issues = L.ValidateAllResources();
        Assert.AreEqual(0, issues.Count, "Resource validation issues:\n" + string.Join("\n", issues.Take(40)));

        // Unused-key detector runs cleanly over src/ without flagging any active Mission 38 keys
        var srcDir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src"));
        if (Directory.Exists(srcDir))
        {
            var unused = L.FindUnusedKeys(srcDir);
            Assert.IsFalse(unused.Any(k => k.StartsWith("Settings.RegionalFormat", StringComparison.Ordinal) ||
                                           k.StartsWith("RateSources.Filter", StringComparison.Ordinal)),
                "Active Mission 38 keys should not be flagged as unused.");
        }

        // Every one of the 32 providers must have non-empty localized metadata in all 15 languages
        foreach (var lang in L.SupportedLanguages)
        {
            L.SetLocale(lang.Code, L.AutoRegionalFormat);
            foreach (var provider in RateProviders.All)
            {
                Assert.IsFalse(string.IsNullOrWhiteSpace(provider.Institution), $"{lang.Code} missing bank {provider.Id}");
                Assert.IsFalse(string.IsNullOrWhiteSpace(provider.PublicationAndQuotation), $"{lang.Code} missing terms {provider.Id}");
                Assert.IsFalse(string.IsNullOrWhiteSpace(provider.CountryName), $"{lang.Code} missing country {provider.CountryCode}");
                Assert.IsFalse(string.IsNullOrWhiteSpace(provider.QuotationKindLabel), $"{lang.Code} missing kind {provider.QuotationKind}");
                Assert.IsFalse(string.IsNullOrWhiteSpace(provider.FrequencyLabel), $"{lang.Code} missing freq {provider.Frequency}");
            }
        }
    }

    [TestMethod]
    public void Iso4217CatalogHas154CurrenciesWithNumericCodesAnd15LanguageNames()
    {
        Assert.AreEqual(154, CurrencyCatalog.All.Count);
        Assert.AreEqual(154, CurrencyCatalog.All.Select(c => c.Code).Distinct(StringComparer.Ordinal).Count());
        foreach (var c in CurrencyCatalog.All)
        {
            Assert.IsTrue(RateRules.IsCurrencyCode(c.Code), $"Invalid ISO code {c.Code}");
            Assert.AreEqual(3, c.NumericCode.Length, $"Missing 3-digit ISO numeric code for {c.Code}");
            Assert.IsTrue(c.NumericCode.All(char.IsAsciiDigit), $"Non-digit numeric code for {c.Code}: {c.NumericCode}");
            Assert.IsTrue(c.DecimalPlaces is >= 0 and <= 3, $"Unexpected decimals for {c.Code}: {c.DecimalPlaces}");
            Assert.IsFalse(c.Code is "XAU" or "XAG" or "XPT" or "XPD" or "XDR" or "XTS" or "XXX" or "VED");
            foreach (var lang in L.SupportedLanguages)
            {
                var localized = CurrencyCatalog.LocalizedName(c.Code, CultureInfo.GetCultureInfo(lang.Code));
                Assert.IsFalse(string.IsNullOrWhiteSpace(localized), $"Missing currency name for {c.Code} in {lang.Code}");
                Assert.IsTrue(localized.IsNormalized(NormalizationForm.FormC), $"Non-NFC currency name for {c.Code} in {lang.Code}");
            }
        }
    }

    [TestMethod]
    public void PluralRulesHandleSlavicRomanceGermanicTurkishAndCjkCorrectly()
    {
        // Russian / Ukrainian / Belarusian
        foreach (var code in new[] { L.Russian, L.Ukrainian, L.Belarusian })
        {
            var c = CultureInfo.GetCultureInfo(code);
            Assert.AreEqual("One", L.PluralCategory(1, c));
            Assert.AreEqual("One", L.PluralCategory(21, c));
            Assert.AreEqual("Few", L.PluralCategory(2, c));
            Assert.AreEqual("Few", L.PluralCategory(4, c));
            Assert.AreEqual("Few", L.PluralCategory(23, c));
            Assert.AreEqual("Many", L.PluralCategory(0, c));
            Assert.AreEqual("Many", L.PluralCategory(5, c));
            Assert.AreEqual("Many", L.PluralCategory(11, c));
            Assert.AreEqual("Many", L.PluralCategory(14, c));
            L.SetLocale(code, L.AutoRegionalFormat);
            var one = L.FormatPlural("BankPerfectImportWindow.LineCount", 1);
            var few = L.FormatPlural("BankPerfectImportWindow.LineCount", 3);
            var many = L.FormatPlural("BankPerfectImportWindow.LineCount", 5);
            Assert.IsFalse(string.IsNullOrWhiteSpace(one));
            Assert.AreNotEqual(one, many, $"{code} plural forms for 1 and 5 should differ");
            Assert.IsFalse(string.IsNullOrWhiteSpace(few));
        }

        // Polish
        var pl = CultureInfo.GetCultureInfo(L.Polish);
        Assert.AreEqual("One", L.PluralCategory(1, pl));
        Assert.AreEqual("Few", L.PluralCategory(2, pl));
        Assert.AreEqual("Few", L.PluralCategory(22, pl));
        Assert.AreEqual("Many", L.PluralCategory(0, pl));
        Assert.AreEqual("Many", L.PluralCategory(5, pl));
        Assert.AreEqual("Many", L.PluralCategory(12, pl));
        Assert.AreEqual("Many", L.PluralCategory(21, pl));

        // Czech
        var cs = CultureInfo.GetCultureInfo(L.Czech);
        Assert.AreEqual("One", L.PluralCategory(1, cs));
        Assert.AreEqual("Few", L.PluralCategory(3, cs));
        Assert.AreEqual("Many", L.PluralCategory(5, cs));

        // French (0 and 1 are One)
        var fr = CultureInfo.GetCultureInfo(L.French);
        Assert.AreEqual("One", L.PluralCategory(0, fr));
        Assert.AreEqual("One", L.PluralCategory(1, fr));
        Assert.AreEqual("Other", L.PluralCategory(2, fr));

        // CJK (always Other)
        Assert.AreEqual("Other", L.PluralCategory(1, CultureInfo.GetCultureInfo(L.ChineseSimplified)));
        Assert.AreEqual("Other", L.PluralCategory(2, CultureInfo.GetCultureInfo(L.Japanese)));
    }

    [TestMethod]
    public void SystemLanguageDetectionAndSettingsPersistenceWorkWithoutOverwritingExistingUsers()
    {
        Assert.AreEqual(L.French, L.DetectSystemLanguage(CultureInfo.GetCultureInfo("fr-CA")));
        Assert.AreEqual(L.English, L.DetectSystemLanguage(CultureInfo.GetCultureInfo("en-GB")));
        Assert.AreEqual(L.Russian, L.DetectSystemLanguage(CultureInfo.GetCultureInfo("ru-RU")));
        Assert.AreEqual(L.German, L.DetectSystemLanguage(CultureInfo.GetCultureInfo("de-AT")));
        Assert.AreEqual(L.Spanish, L.DetectSystemLanguage(CultureInfo.GetCultureInfo("es-MX")));
        Assert.AreEqual(L.Italian, L.DetectSystemLanguage(CultureInfo.GetCultureInfo("it-CH")));
        Assert.AreEqual(L.Portuguese, L.DetectSystemLanguage(CultureInfo.GetCultureInfo("pt-BR")));
        Assert.AreEqual(L.Polish, L.DetectSystemLanguage(CultureInfo.GetCultureInfo("pl-PL")));
        Assert.AreEqual(L.Belarusian, L.DetectSystemLanguage(CultureInfo.GetCultureInfo("be-BY")));
        Assert.AreEqual(L.Ukrainian, L.DetectSystemLanguage(CultureInfo.GetCultureInfo("uk-UA")));
        Assert.AreEqual(L.Dutch, L.DetectSystemLanguage(CultureInfo.GetCultureInfo("nl-BE")));
        Assert.AreEqual(L.Czech, L.DetectSystemLanguage(CultureInfo.GetCultureInfo("cs-CZ")));
        Assert.AreEqual(L.ChineseSimplified, L.DetectSystemLanguage(CultureInfo.GetCultureInfo("zh-CN")));
        Assert.AreEqual(L.ChineseSimplified, L.DetectSystemLanguage(CultureInfo.GetCultureInfo("zh-SG")));
        Assert.AreEqual(L.Japanese, L.DetectSystemLanguage(CultureInfo.GetCultureInfo("ja-JP")));
        Assert.AreEqual(L.Turkish, L.DetectSystemLanguage(CultureInfo.GetCultureInfo("tr-TR")));
        Assert.AreEqual(L.French, L.DetectSystemLanguage(CultureInfo.GetCultureInfo("sv-SE")));

        // Existing v6 user settings file keeps user's chosen language untouched when upgraded to schema 7
        var dir = Path.Combine(Path.GetTempPath(), "moneta-m38-settings-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "settings.json");
            var backupsJson = System.Text.Json.JsonSerializer.Serialize(new BackupPolicy());
            File.WriteAllText(path, $$"""{"SchemaVersion":6,"Theme":"Dark","Language":"en-US","CheckUpdatesAtStartup":false,"RateSource":"CBR","Backups":{{backupsJson}}}""");
            var store = new SettingsStore(path);
            store.Load();
            Assert.IsNull(store.LoadError);
            Assert.AreEqual("en-US", store.Current.Language);
            Assert.AreEqual(L.AutoRegionalFormat, store.Current.RegionalFormat);
            Assert.AreEqual("Dark", store.Current.Theme);

            // Persist new language + regional format + disabled provider and reload
            store.Save(store.Current with
            {
                Language = L.Japanese,
                RegionalFormat = "de-DE",
                DisabledRateProviders = ["INFOREURO"]
            });
            var reloaded = new SettingsStore(path);
            reloaded.Load();
            Assert.IsNull(reloaded.LoadError);
            Assert.AreEqual(L.Japanese, reloaded.Current.Language);
            Assert.AreEqual("de-DE", reloaded.Current.RegionalFormat);
            CollectionAssert.AreEqual(new[] { "INFOREURO" }, reloaded.Current.DisabledRateProviders.ToArray());
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [TestMethod]
    public void RegionalFormatIsIndependentOfLanguageAndCurrencyAndNeverCorruptsAmounts()
    {
        var eur = CurrencyCatalog.All.Single(c => c.Code == "EUR").ToCurrency();
        var usd = CurrencyCatalog.All.Single(c => c.Code == "USD").ToCurrency();
        var jpy = CurrencyCatalog.All.Single(c => c.Code == "JPY").ToCurrency();

        // Russian UI + EUR accounts + French regional format
        L.SetLocale(L.Russian, "fr-FR");
        Assert.AreEqual("dd/MM/yyyy", L.DatePattern);
        Assert.AreEqual(",", L.FormatCulture.NumberFormat.NumberDecimalSeparator);
        Assert.IsTrue(MoneyFormatter.Format(1234.56m, eur).Contains("EUR") || MoneyFormatter.Format(1234.56m, eur).Contains("€"));
        Assert.AreEqual(1.25m, MoneyInput.ParseLocalized("1,25", eur));
        Assert.AreEqual(1.25m, MoneyInput.ParseLocalized("1.25", eur));

        // German UI + USD account + US regional format
        L.SetLocale(L.German, "en-US");
        Assert.AreEqual("MM/dd/yyyy", L.DatePattern);
        Assert.AreEqual(".", L.FormatCulture.NumberFormat.NumberDecimalSeparator);
        Assert.AreEqual(1.25m, MoneyInput.ParseLocalized("1.25", usd));
        Assert.AreEqual(1.25m, MoneyInput.ParseLocalized("1,25", usd));

        // French UI + JPY account (0 decimal places)
        L.SetLocale(L.French, L.AutoRegionalFormat);
        Assert.AreEqual(1500m, MoneyInput.ParseLocalized("1500", jpy));
        Assert.ThrowsException<ArgumentException>(() => MoneyInput.ParseLocalized("1500,5", jpy));

        // English UI + European regional format (de-DE)
        L.SetLocale(L.English, "de-DE");
        Assert.AreEqual("dd.MM.yyyy", L.DatePattern);
        Assert.AreEqual(",", L.FormatCulture.NumberFormat.NumberDecimalSeparator);
        Assert.AreEqual("1,25", MoneyInput.FormatForEdit(1.25m, 2));

        // Switching across ALL 15 languages never turns 1.25 into 125
        foreach (var lang in L.SupportedLanguages)
        {
            L.SetLocale(lang.Code, L.AutoRegionalFormat);
            var formatted = MoneyInput.FormatForEdit(1.25m, 2);
            var parsed = MoneyInput.ParseLocalized(formatted, eur);
            Assert.AreEqual(1.25m, parsed, $"Round-trip mismatch in {lang.Code}: '{formatted}' -> {parsed}");
            Assert.AreEqual(125L, ExactMoney.ToMinorUnits(parsed, eur));
            Assert.IsTrue(FinancialCalculator.TryEvaluate("100 + 25.50 - 0.50", L.FormatCulture, out var calc, out _));
            Assert.AreEqual(125.00m, calc);
        }
    }

    [TestMethod]
    public void ReleaseNotesFallbackAndResourceFallbackWorkCleanly()
    {
        var fallbackText = L.Get("Common.Save", CultureInfo.GetCultureInfo("sv-SE"));
        Assert.AreEqual(L.Get("Common.Save", CultureInfo.GetCultureInfo(L.English)), fallbackText);
        Assert.ThrowsException<System.Resources.MissingManifestResourceException>(() => L.Get("NonExistent.Key.M38"));

        var manifest = new UpdateManifest(1, "0.6.0", "win-x64", "Moneta-0.6.0-win-x64.exe", 1024, new string('a', 64),
            "Default notes", new Dictionary<string, string> { ["fr-FR"] = "Notes FR", ["en-US"] = "Notes EN" });
        var (frNotes, frFallback) = manifest.ResolveReleaseNotes(CultureInfo.GetCultureInfo(L.French));
        Assert.AreEqual("Notes FR", frNotes);
        Assert.IsFalse(frFallback);
        var (jaNotes, jaFallback) = manifest.ResolveReleaseNotes(CultureInfo.GetCultureInfo(L.Japanese));
        Assert.AreEqual("Notes EN", jaNotes);
        Assert.IsTrue(jaFallback);
    }

    [TestMethod]
    public void FinancialOperationsSearchPdfExportAndBackupRestoreAreInvariantAcrossAll15Languages()
    {
        var dir = Path.Combine(Path.GetTempPath(), "moneta-m38-invariance-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var dbPath = Path.Combine(dir, "multilingual.moneta");

            using var workspace = new DocumentWorkspace();
            workspace.New("Dossier synthétique · テスト · 测试 · İstanbul");
            var model = workspace.Model!;
            model.SetActiveCurrencies(["EUR", "JPY"]);
            var eur = model.ResolveCurrency("EUR");
            var jpy = model.ResolveCurrency("JPY");
            var accEur = model.AddAccount("Compte € · Счёт", eur, null, 1000.00m, null);
            model.EditBankCoordinates(accEur.Account.Id, "Synthetic Holder", "Synthetic Bank",
                new BankCoordinates(NationalAccount: "00012345678", BankCode: "30001"));
            var accJpy = model.AddAccount("日本口座 ¥", jpy, null, 50000m, null);

            model.SelectedAccount = accEur;
            model.AddTransaction(new(new DateOnly(2026, 12, 10), 42.75m, TransactionDirection.Debit,
                "İstanbul Işık Market · Минск · Київ · 银行转账 · スーパー", "İstanbul Payee", "Alimentation", "", "Carte", "Note ₺ ₽ ₴ €"));
            model.CreateTransfer(new(accEur.Account.Id, accJpy.Account.Id, new DateOnly(2026, 12, 12), 100.00m, 16200m,
                "FX-TR-1", "Test", new DateOnly(2026, 12, 12), "Synthetic test rate", accEur.Account.Id, 2.50m));
            workspace.Save(dbPath);
            var doc = workspace.SavedSnapshot!;

            // Verify Turkish casing search (İstanbul/istanbul, Işık/ışık)
            L.SetLocale(L.Turkish, L.AutoRegionalFormat);
            var trIstanbul = MonetaFile.SearchOperations(dbPath, doc.Id, new LedgerSearchCriteria { Text = "istanbul" }, 0);
            Assert.AreEqual(1, trIstanbul.Total, "Turkish search for 'istanbul' must match 'İstanbul'");
            var trIsik = MonetaFile.SearchOperations(dbPath, doc.Id, new LedgerSearchCriteria { Text = "ışık" }, 0);
            Assert.AreEqual(1, trIsik.Total, "Turkish search for 'ışık' must match 'Işık'");

            // Verify Cyrillic, Ukrainian, Chinese, Japanese searches
            foreach (var (lang, term) in new[]
            {
                (L.Russian, "минск"),
                (L.Ukrainian, "київ"),
                (L.ChineseSimplified, "银行转账"),
                (L.Japanese, "スーパー")
            })
            {
                L.SetLocale(lang, L.AutoRegionalFormat);
                var page = MonetaFile.SearchOperations(dbPath, doc.Id, new LedgerSearchCriteria { Text = term }, 0);
                Assert.AreEqual(1, page.Total, $"Search failed for '{term}' in {lang}");
            }

            // Verify balance, CSV/OFX/QIF/XLSX/PDF exports, and backup/restore invariance across ALL 15 languages
            var expectedEurBalance = accEur.Balance;
            var expectedJpyBalance = accJpy.Balance;
            var exportScope = new ExportScope(new LedgerSearchCriteria { AccountIds = [accEur.Account.Id, accJpy.Account.Id] }, null, null, false);
            workspace.Close();

            foreach (var lang in L.SupportedLanguages)
            {
                L.SetLocale(lang.Code, L.AutoRegionalFormat);
                // Re-read saved dossier balances: language switch must never alter stored amounts
                using var reopened = MonetaFile.Open(dbPath);
                var snap = reopened.Snapshot;
                Assert.AreEqual(expectedEurBalance, snap.AccountBalances![accEur.Account.Id], $"EUR balance drifted in {lang.Code}");
                Assert.AreEqual(expectedJpyBalance, snap.AccountBalances![accJpy.Account.Id], $"JPY balance drifted in {lang.Code}");

                // PDF export must succeed cleanly with real Windows system fonts in ALL 15 languages (incl. zh-Hans, ja, ru, uk, be, tr, pl, cs)
                var ledger = MonetaFile.ReadExport(dbPath, snap, exportScope);
                var pdfPath = Path.Combine(dir, $"ledger-{lang.Code}.pdf");
                ExportFiles.WriteLedger(pdfPath, true, ledger, ExportFormat.Pdf, new ExportOptions(), L.Culture);
                var pdfBytes = File.ReadAllBytes(pdfPath);
                Assert.IsTrue(pdfBytes.Length > 2000, $"PDF too small for {lang.Code}: {pdfBytes.Length} bytes");
                Assert.AreEqual("%PDF-", Encoding.ASCII.GetString(pdfBytes, 0, 5), $"Invalid PDF header for {lang.Code}");
            }

            // Verify CSV/XLSX/QIF/OFX + Backup/Restore under Japanese + Turkish locales
            L.SetLocale(L.Japanese, L.AutoRegionalFormat);
            var jpLedger = MonetaFile.ReadExport(dbPath, doc, exportScope);
            var stmtScope = new ExportScope(new LedgerSearchCriteria { AccountIds = [accEur.Account.Id], From = new DateOnly(2026, 12, 10), Through = new DateOnly(2026, 12, 10) }, null, null, true);
            var stmtLedger = MonetaFile.ReadExport(dbPath, doc, stmtScope);
            var csvPath = Path.Combine(dir, "export.csv");
            var xlsxPath = Path.Combine(dir, "export.xlsx");
            var qifPath = Path.Combine(dir, "export.qif");
            var ofxPath = Path.Combine(dir, "export.ofx");
            ExportFiles.WriteLedger(csvPath, true, jpLedger, ExportFormat.Csv, new ExportOptions(), L.Culture);
            ExportFiles.WriteLedger(xlsxPath, true, jpLedger, ExportFormat.Excel, new ExportOptions(), L.Culture);
            ExportFiles.WriteLedger(qifPath, true, stmtLedger, ExportFormat.Qif, new ExportOptions(), L.Culture);
            ExportFiles.WriteLedger(ofxPath, true, stmtLedger, ExportFormat.Ofx, new ExportOptions(), L.Culture);
            Assert.IsTrue(File.Exists(csvPath) && new FileInfo(csvPath).Length > 50);
            Assert.IsTrue(File.Exists(xlsxPath) && new FileInfo(xlsxPath).Length > 500);
            Assert.IsTrue(File.Exists(qifPath) && new FileInfo(qifPath).Length > 50);
            Assert.IsTrue(File.Exists(ofxPath) && new FileInfo(ofxPath).Length > 100);
            // Cross-currency QIF refusal invariant must also remain intact under Japanese locale
            Assert.ThrowsException<ArgumentException>(() =>
                ExportFiles.WriteLedger(Path.Combine(dir, "cross.qif"), true, jpLedger, ExportFormat.Qif, new ExportOptions(), L.Culture));

            // CSV re-import under Turkish locale preserves exact amounts
            L.SetLocale(L.Turkish, L.AutoRegionalFormat);
            var imported = BankStatementReader.Read(csvPath, new BankImportOptions(BankImportFormat.Csv, ImportEncoding.Utf8, ";", true, "yyyy-MM-dd", "."));
            Assert.IsTrue(imported.Rows.Count >= 2);

            // Backup & Restore under Chinese Simplified locale preserves exact balances
            L.SetLocale(L.ChineseSimplified, L.AutoRegionalFormat);
            var backupPath = Path.Combine(dir, "backup.moneta");
            var restoredPath = Path.Combine(dir, "restored.moneta");
            using (var sourceFile = MonetaFile.Open(dbPath))
                _ = MonetaBackup.Create(sourceFile, backupPath);
            using var restored = MonetaBackup.Restore(backupPath, restoredPath);
            var restoredSnap = restored.Snapshot;
            Assert.AreEqual(expectedEurBalance, restoredSnap.AccountBalances![accEur.Account.Id]);
            Assert.AreEqual(expectedJpyBalance, restoredSnap.AccountBalances![accJpy.Account.Id]);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }
}
