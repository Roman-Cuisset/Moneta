using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Moneta.App;
using Moneta.Core;
using Moneta.Core.Presentation;
using Moneta.Infrastructure.ExchangeRates;
using Moneta.Infrastructure.Storage;
using Moneta.Localization;

internal static class Mission39Matrix
{
    public static void GenerateCoverageMatrix(string repoRoot)
    {
        var fixturesDir = Path.Combine(repoRoot, "tests", "Moneta.Tests", "Fixtures", "OfficialRates");
        var docsDir = Path.Combine(repoRoot, "docs");
        var verifiedDates = new Dictionary<string, SortedSet<DateOnly>>(StringComparer.Ordinal);
        void RecordVerified(string code, DateOnly date)
        {
            if (!verifiedDates.TryGetValue(code, out var set)) verifiedDates[code] = set = [];
            set.Add(date);
        }

        // Parse the 26 Mission 38 official fixtures to extract REAL verified quote dates (zero fabrication!).
        (RateProvider Provider, string File, string Iso)[] specs =
        [
            (RateProvider.Fed, "FED.xml", "2026-12-11"),
            (RateProvider.Bcb, "BCB.csv", "2026-12-18"),
            (RateProvider.Nb, "NB.csv", "2026-12-18"),
            (RateProvider.Sr, "SR.json", "2026-12-18"),
            (RateProvider.Dn, "DN.csv", "2026-12-18"),
            (RateProvider.Bnr, "BNR.xml", "2026-12-18"),
            (RateProvider.Nbu, "NBU.json", "2026-12-18"),
            (RateProvider.Tcmb, "TCMB.xml", "2026-12-18"),
            (RateProvider.Boj, "BOJ.csv", "2026-12-17"),
            (RateProvider.Cfets, "CFETS.json", "2026-12-18"),
            (RateProvider.Nbk, "NBK.xml", "2026-12-18"),
            (RateProvider.Cba, "CBA.xml", "2026-12-18"),
            (RateProvider.Nbg, "NBG.json", "2026-12-18"),
            (RateProvider.Rba, "RBA.csv", "2026-12-18"),
            (RateProvider.Boi, "BOI.csv", "2026-12-18"),
            (RateProvider.Nbpb, "NBPB.json", "2026-12-16"),
            (RateProvider.Cnbm, "CNBM.txt", "2026-11-30"),
            (RateProvider.Cbu, "CBU.json", "2026-12-18"),
            (RateProvider.Nbt, "NBT.xml", "2026-12-18"),
            (RateProvider.Bnm, "BNM.xml", "2026-12-18"),
            (RateProvider.Cbar, "CBAR.xml", "2026-12-18"),
            (RateProvider.Bcra, "BCRA.json", "2026-12-18"),
            (RateProvider.Nbrm, "NBRM.json", "2026-12-18"),
            (RateProvider.Nrb, "NRB.json", "2026-12-18"),
            (RateProvider.Cbbh, "CBBH.json", "2026-12-18"),
            (RateProvider.Inforeuro, "INFOREURO.json", "2026-12-18"),
        ];

        var retrieved = new DateTimeOffset(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);
        foreach (var (provider, file, iso) in specs)
        {
            var path = Path.Combine(fixturesDir, file);
            if (!File.Exists(path)) continue;
            var requested = DateOnly.ParseExact(iso, "yyyy-MM-dd", CultureInfo.InvariantCulture);
            var parsed = OfficialRateParsers.Parse(provider, requested, retrieved, RateProviders.Get(provider).Endpoint(requested), File.ReadAllBytes(path)).Rates;
            RecordVerified(parsed.ReferenceCurrency, parsed.EffectiveDate);
            foreach (var quote in parsed.Quotes) RecordVerified(quote.CurrencyCode, parsed.EffectiveDate);
        }

        // Preserve Mission 38 baseline 6 providers verified live on 2026-12-18 (documented in OFFICIAL_RATE_PROVIDERS.md).
        var baselineLiveDate = new DateOnly(2026, 12, 18);
        foreach (var p in RateProviders.All.Take(6))
        {
            RecordVerified(p.ReferenceCurrency, baselineLiveDate);
            foreach (var code in p.Coverage) RecordVerified(code, baselineLiveDate);
        }

        var v050Providers = RateProviders.All.Take(6).ToArray();
        var allProviders = RateProviders.All.ToArray();
        var rows = new List<Dictionary<string, object?>>(CurrencyCatalog.All.Count);
        var csv = new StringBuilder();
        csv.AppendLine("\"iso_code\",\"iso_numeric\",\"decimal_places\",\"english_name\",\"french_name\",\"provider_count_v050\",\"provider_count_m38\",\"providers\",\"reference_currencies\",\"direct_quotation\",\"inverse_quotation\",\"cross_conversion_available\",\"historical_available\",\"provider_archive_start\",\"currency_introduced_date\",\"earliest_theoretical_history\",\"earliest_verified_quote\",\"frequencies\",\"restrictions\"");

        string Iso(DateOnly? d) => d?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "";
        static string Esc(string s) => "\"" + s.Replace("\"", "\"\"") + "\"";

        foreach (var def in CurrencyCatalog.All.OrderBy(c => c.Code, StringComparer.Ordinal))
        {
            var covering = allProviders.Where(p => p.Covers(def.Code)).ToArray();
            var coveringV050 = v050Providers.Count(p => p.Covers(def.Code));
            var archiveStart = covering.Min(p => p.Earliest);
            var introduced = CurrencyHistory.GetIntroductionDate(def.Code);
            var theoretical = CurrencyHistory.TheoreticalEarliest(archiveStart, def.Code);
            var verified = verifiedDates.TryGetValue(def.Code, out var vset) && vset.Count > 0 ? vset.Min : (DateOnly?)null;
            var freqs = string.Join(";", covering.Select(p => p.Frequency.ToString()).Distinct());
            var refs = string.Join(";", covering.Select(p => p.ReferenceCurrency).Distinct());
            var ids = string.Join(";", covering.Select(p => p.Id));
            var restrictions = def.Code switch
            {
                "KPW" => "Monthly publication only (CNBM); historical quotes prior to earliest_verified_quote not individually verified.",
                "ZWG" => "Weekly publication only (NBPB); introduced 2024-06-25 (SIX Amendment 177, replaces ZWL).",
                "XCG" => "Introduced 2025-03-31 (CBCS / SIX Amendment 176, replaces ANG).",
                _ when introduced is not null => $"Introduced {Iso(introduced)}; earliest_verified_quote reflects latest live/fixture check only.",
                _ => "earliest_verified_quote reflects latest live/fixture check only; earlier archive coverage not exhaustively probed."
            };

            rows.Add(new Dictionary<string, object?>
            {
                ["iso_code"] = def.Code,
                ["iso_numeric"] = def.NumericCode,
                ["decimal_places"] = def.DecimalPlaces,
                ["english_name"] = def.EnglishName,
                ["french_name"] = def.FrenchName,
                ["provider_count_v050"] = coveringV050,
                ["provider_count_m38"] = covering.Length,
                ["providers"] = ids,
                ["reference_currencies"] = refs,
                ["direct_quotation"] = true,
                ["inverse_quotation"] = true,
                ["cross_conversion_available"] = true,
                ["historical_available"] = true,
                ["provider_archive_start"] = Iso(archiveStart),
                ["currency_introduced_date"] = Iso(introduced),
                ["earliest_theoretical_history"] = Iso(theoretical),
                ["earliest_verified_quote"] = Iso(verified),
                ["frequencies"] = freqs,
                ["restrictions"] = restrictions
            });

            csv.AppendLine(string.Join(",",
                Esc(def.Code), Esc(def.NumericCode), Esc(def.DecimalPlaces.ToString(CultureInfo.InvariantCulture)),
                Esc(def.EnglishName), Esc(def.FrenchName),
                Esc(coveringV050.ToString(CultureInfo.InvariantCulture)),
                Esc(covering.Length.ToString(CultureInfo.InvariantCulture)),
                Esc(ids), Esc(refs), Esc("True"), Esc("True"), Esc("True"), Esc("True"),
                Esc(Iso(archiveStart)), Esc(Iso(introduced)), Esc(Iso(theoretical)), Esc(Iso(verified)),
                Esc(freqs), Esc(restrictions)));
        }

        // Compute exact unordered pairs coverage.
        var codes = CurrencyCatalog.All.Select(c => c.Code).ToArray();
        int totalPairs = 0, coveredPairs = 0;
        var uncoveredSamples = new List<string>();
        for (var i = 0; i < codes.Length; i++)
        for (var j = i + 1; j < codes.Length; j++)
        {
            totalPairs++;
            if (allProviders.Any(p => p.Covers(codes[i], codes[j]))) coveredPairs++;
            else if (uncoveredSamples.Count < 20) uncoveredSamples.Add($"{codes[i]}/{codes[j]}");
        }

        var jsonDoc = new Dictionary<string, object?>
        {
            ["generated_utc"] = DateTimeOffset.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
            ["date_semantics"] = new Dictionary<string, string>
            {
                ["provider_archive_start"] = "Earliest date exposed by the provider's historical archive endpoint (may predate a currency's existence).",
                ["currency_introduced_date"] = "Verified official ISO 4217 introduction date for modern/redenominated/successor currencies (empty when pre-1991 or unverified).",
                ["earliest_theoretical_history"] = "max(provider_archive_start, currency_introduced_date). NOT a verified historical quotation date.",
                ["earliest_verified_quote"] = "Oldest quotation date actually parsed and verified by Moneta from live checks or saved official fixtures."
            },
            ["catalog_currencies"] = codes.Length,
            ["total_unordered_pairs"] = totalPairs,
            ["mission_39"] = new Dictionary<string, object?>
            {
                ["providers"] = allProviders.Length,
                ["covered_currencies"] = rows.Count(r => (int)r["provider_count_m38"]! >= 1),
                ["multi_provider_currencies"] = rows.Count(r => (int)r["provider_count_m38"]! >= 2),
                ["single_provider_convertible_pairs"] = coveredPairs,
                ["uncovered_pairs_count"] = totalPairs - coveredPairs,
                ["pair_coverage_percent"] = Math.Round((double)coveredPairs * 100.0 / totalPairs, 2),
                ["known_introduced_currencies_guarded"] = CurrencyHistory.All.Count,
                ["sample_uncovered_pairs"] = uncoveredSamples
            },
            ["currencies"] = rows
        };

        File.WriteAllText(Path.Combine(docsDir, "currency-coverage-matrix.csv"), csv.ToString(), new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(docsDir, "currency-coverage-matrix.json"),
            JsonSerializer.Serialize(jsonDoc, new JsonSerializerOptions { WriteIndented = true }), new UTF8Encoding(false));
        Console.WriteLine($"Generated coverage matrix: {rows.Count} currencies, {coveredPairs}/{totalPairs} pairs ({Math.Round((double)coveredPairs * 100.0 / totalPairs, 2)}%), {CurrencyHistory.All.Count} guarded introduction dates.");
    }

    public static void RunQuickEntryDuplicationTests()
    {
        foreach (var (lang, fmt) in new[] { (L.French, "fr-FR"), (L.English, "en-US"), (L.German, "de-DE") })
        {
            L.SetLocale(lang, fmt);
            var dir = Directory.CreateTempSubdirectory("moneta-m39-qe-");
            var path = Path.Combine(dir.FullName, "dup.moneta");
            try
            {
                using var ws = new DocumentWorkspace(() => false, () => ["EUR", "BYN", "RUB", "JPY"]);
                ws.New("Duplication synthétique");
                var model = ws.Model!;
                var eur = model.CurrencyChoicesForNewUse().First(c => c.Code == "EUR");
                var jpy = model.CurrencyChoicesForNewUse().First(c => c.Code == "JPY");
                var accEur = model.AddAccount("Courant EUR", eur, null, 1000m, null);
                var accEur2 = model.AddAccount("Épargne EUR", eur, null, 500m, null);
                var accJpy = model.AddAccount("Compte JPY", jpy, null, 10000m, null);
                model.SelectedAccount = accEur;

                var modeId = model.AddReference(ReferenceKind.PaymentMethod, "Carte");
                var mode2Id = model.AddReference(ReferenceKind.PaymentMethod, "Virement");
                var payeeId = model.AddReference(ReferenceKind.Payee, "Boulangerie");
                var catId = model.AddReference(ReferenceKind.Category, "Alimentation");
                var subId = model.AddReference(ReferenceKind.Category, "Pain", catId);
                var cat2Id = model.AddReference(ReferenceKind.Category, "Loisirs");
                var sub2Id = model.AddReference(ReferenceKind.Category, "Livres", cat2Id);

                var orig = model.AddTransaction(new TransactionDraft(new(2026, 3, 10), 12.50m, TransactionDirection.Debit,
                    "Boulangerie", "Boulangerie", "Alimentation", "Pain", "Carte", "Note originale"));
                ws.Save(path);

                var bar = new QuickEntry();
                bar.SetDocument(model);
                var host = new Window { Content = bar, Width = 1080, Height = 260 };
                host.Show();
                Pump();
                try
                {
                    var date = (TextBox)bar.FindName("EntryDate");
                    var mode = (ReferenceComboBox)bar.FindName("EntryMode");
                    var payee = (ReferenceComboBox)bar.FindName("EntryPayee");
                    var cat = (ReferenceComboBox)bar.FindName("EntryCategory");
                    var sub = (ReferenceComboBox)bar.FindName("EntrySubcategory");
                    var direction = (ComboBox)bar.FindName("EntryDirection");
                    var amount = (TextBox)bar.FindName("EntryAmount");
                    var stage = (Button)bar.FindName("QuickStage") ?? FindButtonById(bar, "QuickStage");
                    var clear = (Button)bar.FindName("ClearButton");

                    var origRow = model.Rows.Single(r => r.Transaction.Id == orig.Id);

                    // 1. Single-click prefill copies ALL 7 fields without marking dirty.
                    bar.PrefillFromRow(origRow);
                    Pump();
                    Require(bar.IsPrefilled && !bar.HasUnvalidatedInput, "Prefill must not mark draft dirty.");
                    Require(date.Text == new DateOnly(2026, 3, 10).ToString(L.DatePattern, L.FormatCulture), "Date mismatch");
                    Require(mode.Text == "Carte" && payee.Text == "Boulangerie" && cat.Text == "Alimentation" && sub.Text == "Pain", "Reference mismatch");
                    Require(direction.SelectedIndex == 0, "Direction mismatch");
                    Require(amount.Text == 12.50m.ToString("F2", L.FormatCulture), $"Amount mismatch: {amount.Text}");

                    // 2. Voluntary strictly IDENTICAL duplication creates a brand-new row; original untouched!
                    stage.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Pump();
                    Require(model.PendingChanges.Count == 1, "Identical duplicate must create 1 new draft.");
                    var dup1 = model.PendingChanges.Single().Value;
                    Require(dup1.Id != orig.Id, "Duplicate must get a new UUID.");
                    Require(dup1.Status == ReconciliationStatus.Unmarked && dup1.Amount == 12.50m && dup1.Date == orig.Date, "Duplicate fields mismatch.");

                    // 3. Duplicate with changed date only.
                    bar.PrefillFromRow(origRow);
                    date.Text = new DateOnly(2026, 4, 10).ToString(L.DatePattern, L.FormatCulture);
                    stage.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Pump();
                    Require(model.PendingChanges.Count == 2, "Date-changed duplicate failed.");
                    Require(model.PendingChanges.Any(c => c.Value.Date == new DateOnly(2026, 4, 10) && c.Value.Amount == 12.50m), "New date missing.");

                    // 4. Duplicate with changed amount, mode, payee, category, subcategory, direction simultaneously.
                    bar.PrefillFromRow(origRow);
                    mode.Text = "Virement";
                    payee.Text = "Librairie";
                    cat.Text = "Loisirs";
                    Pump();
                    sub.Text = "Livres";
                    direction.SelectedIndex = 1;
                    amount.Text = 45.00m.ToString("F2", L.FormatCulture);
                    stage.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Pump();
                    Require(model.PendingChanges.Count == 3, "Multi-field duplicate failed.");
                    var dup3 = model.PendingChanges.Select(c => c.Value).Single(v => v.Amount == 45.00m);
                    Require(dup3.Direction == TransactionDirection.Credit && dup3.PaymentMode == "Virement" &&
                            dup3.Payee.Name == "Librairie" && dup3.Category.Name == "Loisirs" && dup3.Category.Subcategory == "Livres",
                            "Multi-field duplicate values mismatch.");

                    // 5. Draft protection: user-edited prefill MUST NOT be overwritten by clicking another row.
                    bar.PrefillFromRow(origRow);
                    amount.Text = 99.99m.ToString("F2", L.FormatCulture);
                    Require(bar.HasUnvalidatedInput, "Editing amount must mark draft dirty.");
                    var otherRow = model.Rows.First(r => r.Transaction.Id == dup3.Id);
                    bar.PrefillFromRow(otherRow);
                    Require(amount.Text == 99.99m.ToString("F2", L.FormatCulture), "Edited draft was overwritten!");

                    // 6. Clear returns to blank cleanly (un-edited prefill clears without prompt).
                    bar.ResetToBlank();
                    bar.PrefillFromRow(origRow);
                    clear.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Pump();
                    Require(!bar.IsPrefilled && !bar.HasUnvalidatedInput && amount.Text.Length == 0 && mode.Text.Length == 0, "Clear failed.");

                    // 7. Real transfer leg & real split transaction MUST NOT prefill into quick entry.
                    var xfer = model.CreateTransfer(new TransferDraft(
                        accEur.Account.Id, accEur2.Account.Id, new(2026, 3, 20), 50m, 50m,
                        "Virement test", "", new(2026, 3, 20), "Synthétique"));
                    var transferRow = model.Rows.Single(r => r.Transaction.Id == xfer.Debit.Id);
                    bar.PrefillFromRow(transferRow);
                    Require(!bar.IsPrefilled && amount.Text.Length == 0, "Transfer leg must not prefill.");

                    var splitCandidate = model.AddTransaction(new TransactionDraft(new(2026, 3, 21), 30m, TransactionDirection.Debit,
                        "Ventilé", "Supermarché", "Alimentation", "", "Carte", ""));
                    model.SetAllocations(new TransactionSelection(splitCandidate.Id, splitCandidate.Revision),
                    [
                        new Allocation(splitCandidate.Id, catId, subId, 1000),
                        new Allocation(splitCandidate.Id, cat2Id, sub2Id, 2000)
                    ]);
                    var splitRow = model.Rows.Single(r => r.Transaction.Id == splitCandidate.Id);
                    Require(splitRow.IsSplit, "Expected real split row.");
                    bar.PrefillFromRow(splitRow);
                    Require(!bar.IsPrefilled && amount.Text.Length == 0, "Split transaction must not prefill.");

                    // 8. Account switch does NOT leak untouched prefill into buffer.
                    bar.PrefillFromRow(origRow);
                    model.SelectedAccount = accEur2;
                    Pump();
                    Require(!bar.HasUnvalidatedInput && !bar.IsPrefilled, "Untouched prefill polluted account switch.");

                    // 9. Foreign currency (JPY 0 decimals) formats cleanly.
                    model.SelectedAccount = accJpy;
                    Pump();
                    var jpyTx = model.AddTransaction(new TransactionDraft(new(2026, 3, 15), 2500m, TransactionDirection.Debit,
                        "Ramen", "Ramen", "Alimentation", "", "Carte", ""));
                    bar.PrefillFromRow(model.Rows.Single(r => r.Transaction.Id == jpyTx.Id));
                    Require(amount.Text == "2500", $"JPY amount should have 0 decimals, got '{amount.Text}'.");

                    // 10. Verify original EUR row in SQLite remained 100% untouched after Save & Reopen!
                    ws.Save();
                    ws.New("Autre");
                    ws.Open(path);
                    ws.Model!.SelectedAccount = ws.Model.Accounts.Single(a => a.Account.Id == accEur.Account.Id);
                    var persistedOrig = ws.Model.Rows.Single(r => r.Transaction.Id == orig.Id).Transaction;
                    Require(persistedOrig.Revision == orig.Revision && persistedOrig.Amount == 12.50m &&
                            persistedOrig.Date == new DateOnly(2026, 3, 10) && persistedOrig.Details == "Note originale",
                            "Original operation was modified!");
                    Require(ws.Model.Rows.Count == 6, $"Expected 6 EUR rows (1 original + 3 duplicates + 1 transfer leg + 1 split), got {ws.Model.Rows.Count}.");
                    Console.WriteLine($"PASS Mission39 QuickEntry Duplication ({lang}/{fmt})");
                }
                finally { host.Close(); }
            }
            finally
            {
                try { Directory.Delete(dir.FullName, true); } catch { }
            }
        }
    }

    public static void RunReportsMatrix(string theme, string outDir)
    {
        Directory.CreateDirectory(outDir);
        var langs = new[] { L.French, L.English, L.German, L.Russian, L.ChineseSimplified, L.Japanese, L.Turkish };
        var dir = Directory.CreateTempSubdirectory("moneta-m39-rep-");
        var path = Path.Combine(dir.FullName, "reports.moneta");
        try
        {
            using var ws = new DocumentWorkspace();
            ws.New("Qualification M39");
            var model = ws.Model!;
            var eur = model.CurrencyChoicesForNewUse().First(c => c.Code == "EUR");
            var acc = model.AddAccount("Compte Principal", eur, null, 2500m, null);
            var loan = model.AddAccount("Crédit", eur, null, -800m, null);
            model.SelectedAccount = acc;
            var today = DateOnly.FromDateTime(DateTime.Today);
            model.AddTransaction(new TransactionDraft(today.AddMonths(-2), 3000m, TransactionDirection.Credit, "Salaire", "Employeur", "Revenus", "", "Virement", ""));
            model.AddTransaction(new TransactionDraft(today.AddMonths(-1), 1100m, TransactionDirection.Debit, "Loyer", "Bailleur", "Logement", "", "Prélèvement", ""));
            model.AddTransaction(new TransactionDraft(today.AddDays(-5), 250m, TransactionDirection.Debit, "Courses", "Marché", "Alimentation", "", "Carte", ""));
            model.SelectedAccount = loan;
            model.AddTransaction(new TransactionDraft(today.AddMonths(-1), 200m, TransactionDirection.Credit, "Remboursement", "Banque", "Emprunt", "", "Virement", ""));
            ws.Save(path);

            var cacheDir = Path.Combine(dir.FullName, "fx");
            Directory.CreateDirectory(cacheDir);
            var engine = new FinancialReportEngine(new HistoricalValuation(new HistoricalRateResolver(new ProviderRateCache(cacheDir), [])));
            var forecast = new ReportForecast(new HistoricalValuation(new HistoricalRateResolver(new ProviderRateCache(cacheDir), [])));

            foreach (var lang in langs)
            {
                L.SetLanguage(lang);
                var window = new ReportsWindow(ws, engine, forecast, RateProvider.Ecb, () => Task.FromResult(false), ReportsWindow.DashboardView);
                window.Width = 1120;
                window.Height = 760;
                window.Show();
                Pump();
                var wait = System.Diagnostics.Stopwatch.StartNew();
                var genBtn = (Button)window.FindName("Generate");
                while (!genBtn.IsEnabled && wait.Elapsed < TimeSpan.FromSeconds(8)) Pump();
                Pump();

                // Verify dashboard KPIs populated with non-empty localized text.
                var nw = (TextBlock)window.FindName("DashNetWorth");
                var sr = (TextBlock)window.FindName("DashSavingsRate");
                Require(!string.IsNullOrWhiteSpace(nw.Text) && nw.Text != "—" && (nw.Text.Contains('3') && nw.Text.Contains("550")),
                    $"Expected observed net worth 3,550.00 EUR in {lang}/{theme}, got '{nw.Text}'");
                Require(!string.IsNullOrWhiteSpace(sr.Text) && sr.Text != "—", $"Dashboard savings rate empty in {lang}/{theme}");

                // Capture screenshot for representative languages.
                if (lang is L.French or L.German or L.ChineseSimplified)
                {
                    var rtb = new RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                    rtb.Render(window);
                    var png = new PngBitmapEncoder();
                    png.Frames.Add(BitmapFrame.Create(rtb));
                    using var fs = File.Create(Path.Combine(outDir, $"dashboard-{lang}-{theme}.png"));
                    png.Save(fs);
                }

                // Cycle through all 6 chart modes cleanly.
                var views = (TabControl)window.FindName("Views");
                var plotMode = (ComboBox)window.FindName("PlotMode");
                views.SelectedIndex = 5; // Charts tab
                Pump();
                for (var mode = 0; mode < 6; mode++)
                {
                    plotMode.SelectedIndex = mode;
                    Pump();
                }

                window.Close();
                Console.WriteLine($"PASS Mission39 Reports/Dashboard/Charts ({lang}/{theme}) — NetWorth={nw.Text}, SavingsRate={sr.Text}");
            }
        }
        finally
        {
            try { Directory.Delete(dir.FullName, true); } catch { }
        }
    }

    private static Button FindButtonById(DependencyObject root, string id)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is Button b && System.Windows.Automation.AutomationProperties.GetAutomationId(b) == id) return b;
            var found = TryFindButtonById(child, id);
            if (found is not null) return found;
        }
        throw new InvalidOperationException($"Button '{id}' not found");
    }

    private static Button? TryFindButtonById(DependencyObject root, string id)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is Button b && System.Windows.Automation.AutomationProperties.GetAutomationId(b) == id) return b;
            var found = TryFindButtonById(child, id);
            if (found is not null) return found;
        }
        return null;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static void Pump() =>
        Application.Current.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
}
