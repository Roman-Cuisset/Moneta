using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Moneta.App;
using Moneta.Core;
using Moneta.Core.Presentation;
using Moneta.Infrastructure.ExchangeRates;
using Moneta.Infrastructure.Exports;
using Moneta.Infrastructure.Storage;
using Moneta.Localization;

internal static class Mission41Matrix
{
    public static void RunAutocompleteBenchmark(string outputJson)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(outputJson)!);
        var dicts = Application.Current.Resources.MergedDictionaries;
        if (dicts.Count == 0)
            dicts.Add(new ResourceDictionary { Source = new Uri("/Moneta.App;component/Themes/Controls.xaml", UriKind.Relative) });
        if (dicts.Count < 2)
            dicts.Add(new ResourceDictionary { Source = new Uri("/Moneta.App;component/Themes/Light.xaml", UriKind.Relative) });

        var refs = Enumerable.Range(0, 10_000)
            .Select(i => new EntryReference(Guid.NewGuid(), i % 25 == 0 ? $"Café Étoile {i}" : i % 17 == 0 ? $"İstanbul Market {i}" : $"Référence synthétique {i}"))
            .ToArray();

        var results = new Dictionary<string, object>();
        foreach (var lang in new[] { "fr-FR", "en-US", "tr" })
        {
            L.SetLocale(lang, L.AutoRegionalFormat);
            var box = new ReferenceComboBox { IsEditable = true, Width = 220, MaxInputLength = 120 };
            var win = new Window { Content = box, Width = 320, Height = 120, ShowInTaskbar = false };
            win.Show();
            Pump();
            box.SetReferences(refs, "");
            box.Focus();
            Pump();

            // Cold run
            var sw = Stopwatch.StartNew();
            var allocBefore = GC.GetTotalAllocatedBytes(true);
            box.Text = "cafe";
            Pump();
            sw.Stop();
            var coldMs = sw.Elapsed.TotalMilliseconds;
            var coldAlloc = GC.GetTotalAllocatedBytes(true) - allocBefore;
            var coldCount = box.Items.Count;

            // 15 warm runs alternating representative queries
            var queries = new[] { "cafe", "mar", "ref", "ist", "999" };
            var samples = new List<double>(15);
            var allocSamples = new List<long>(15);
            for (var r = 0; r < 15; r++)
            {
                box.Text = "";
                Pump();
                var q = queries[r % queries.Length];
                allocBefore = GC.GetTotalAllocatedBytes(true);
                sw.Restart();
                box.Text = q;
                Pump();
                sw.Stop();
                samples.Add(sw.Elapsed.TotalMilliseconds);
                allocSamples.Add(GC.GetTotalAllocatedBytes(true) - allocBefore);
            }
            win.Close();
            samples.Sort();
            allocSamples.Sort();
            var median = samples[samples.Count / 2];
            var q1 = samples[samples.Count / 4];
            var q3 = samples[samples.Count * 3 / 4];
            results[lang] = new
            {
                referenceCount = refs.Length,
                coldMs = Math.Round(coldMs, 2),
                coldAllocKiB = Math.Round(coldAlloc / 1024.0, 1),
                coldMatches = coldCount,
                warmRuns = 15,
                warmMedianMs = Math.Round(median, 2),
                warmMinMs = Math.Round(samples[0], 2),
                warmMaxMs = Math.Round(samples[^1], 2),
                warmIqrMs = Math.Round(q3 - q1, 2),
                warmMedianAllocKiB = Math.Round(allocSamples[allocSamples.Count / 2] / 1024.0, 1),
                samplesMs = samples.Select(x => Math.Round(x, 2)).ToArray()
            };
            Console.WriteLine($"AUTOCOMPLETE {lang,-6} cold={coldMs,6:F2} ms | warm median={median,6:F2} ms (min={samples[0]:F2}, max={samples[^1]:F2}, IQR={q3 - q1:F2}) | alloc={allocSamples[allocSamples.Count / 2] / 1024.0:F1} KiB");
        }
        File.WriteAllText(outputJson, JsonSerializer.Serialize(results, new JsonSerializerOptions { WriteIndented = true }));
    }

    public static void RunScaleBenchmarks(string outputJson)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(outputJson)!);
        var eur = new CurrencyRegistry().Get("EUR");
        var usd = new Currency("USD", "Dollar US", 2);
        var reportRows = new List<object>();

        foreach (var count in new[] { 50_000, 100_000 })
        {
            var dir = Directory.CreateTempSubdirectory($"moneta-m41-scale-{count}-").FullName;
            var path = Path.Combine(dir, "corpus.moneta");
            var bakPath = Path.Combine(dir, "corpus.bak.moneta");
            try
            {
                var acc1 = new Account(Guid.NewGuid(), "Courant EUR", eur, 10_000m)
                { Coordinates = new(NationalAccount: "0000123", BankCode: "00101") };
                var acc2 = new Account(Guid.NewGuid(), "Épargne EUR", eur, 25_000m);
                var acc3 = new Account(Guid.NewGuid(), "Voyage USD", usd, 5_000m);
                var catFood = new LedgerCategory(Guid.NewGuid(), "Alimentation");
                var catRent = new LedgerCategory(Guid.NewGuid(), "Logement");
                var catIncome = new LedgerCategory(Guid.NewGuid(), "Revenus");
                var payee1 = new LedgerPayee(Guid.NewGuid(), "Marché");
                var payee2 = new LedgerPayee(Guid.NewGuid(), "Bailleur");
                var method = new PaymentMethod(Guid.NewGuid(), "Carte");
                var budget = new BudgetPlan(Guid.NewGuid(), "Alimentation Annuel", new(2026, 1, 1), "EUR", 600_000, [acc1.Id], [catFood.Id])
                {
                    PeriodKind = BudgetPeriodKind.Annual,
                    MonthlyAllocationsMinor = BudgetAllocation.SplitAnnualExact(600_000)
                };
                var rule = new CategoryRule(Guid.NewGuid(), "Marché", 0, true, new(LabelValue: "Marché"), catFood.Id, null, payee1.Id, method.Id);
                var doc = FinancialDocument.New($"Scale-{count}") with
                {
                    Currencies = [eur, usd],
                    Accounts = [acc1, acc2, acc3],
                    SelectedAccountId = acc1.Id,
                    Categories = [catFood, catRent, catIncome],
                    Payees = [payee1, payee2],
                    PaymentMethods = [method],
                    Budgets = [budget],
                    CategoryRules = [rule]
                };

                var now = DateTimeOffset.UtcNow;
                var startDay = new DateOnly(2024, 1, 1);
                var accounts = new[] { acc1, acc2, acc3 };
                var cats = new[] { (catFood, "Alimentation"), (catRent, "Logement"), (catIncome, "Revenus") };
                var changes = new TransactionChange[count];
                for (var i = 0; i < count; i++)
                {
                    var a = accounts[i % 3];
                    var (c, cname) = cats[i % 3];
                    var isInc = i % 3 == 2;
                    var tx = new Transaction(
                        Guid.NewGuid(), a.Id, startDay.AddDays(i % 900),
                        i % 5 == 0 ? $"Marché synthétique {i}" : $"Opération {i}",
                        new Payee(i % 2 == 0 ? payee1.Name : payee2.Name),
                        new Category(cname),
                        10m + (i % 150),
                        a.Currency,
                        isInc ? TransactionDirection.Credit : TransactionDirection.Debit,
                        ReconciliationStatus.Unmarked, "")
                    {
                        PayeeId = i % 2 == 0 ? payee1.Id : payee2.Id,
                        CategoryId = c.Id,
                        PaymentMethodId = method.Id,
                        PaymentMode = method.Name,
                        CreatedUtc = now, ModifiedUtc = now, Revision = 1
                    };
                    changes[i] = new TransactionChange(tx, 0);
                }

                // Corpus generation is excluded from timing!
                using (var createFile = MonetaFile.Create(path, doc, changes)) { }
                changes = [];
                GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();

                var metrics = new Dictionary<string, object>();
                long Measure(string name, Action action)
                {
                    using var proc = Process.GetCurrentProcess();
                    var cpuStart = proc.TotalProcessorTime;
                    var allocStart = GC.GetTotalAllocatedBytes(true);
                    var sw = Stopwatch.StartNew();
                    action();
                    sw.Stop();
                    proc.Refresh();
                    var cpuMs = (proc.TotalProcessorTime - cpuStart).TotalMilliseconds;
                    var allocMiB = (GC.GetTotalAllocatedBytes(true) - allocStart) / (1024.0 * 1024.0);
                    var wsMiB = proc.WorkingSet64 / (1024.0 * 1024.0);
                    metrics[name] = new
                    {
                        elapsedMs = sw.ElapsedMilliseconds,
                        cpuMs = Math.Round(cpuMs, 1),
                        allocatedMiB = Math.Round(allocMiB, 2),
                        workingSetMiB = Math.Round(wsMiB, 1)
                    };
                    Console.WriteLine($"SCALE {count,6} {name,-26} {sw.ElapsedMilliseconds,6} ms | CPU={cpuMs,6:F1} ms | alloc={allocMiB,6:F2} MiB | WS={wsMiB,6:F1} MiB");
                    return sw.ElapsedMilliseconds;
                }

                MonetaFile? opened = null;
                Measure("Open", () => opened = MonetaFile.Open(path));
                using var fileHandle = opened!;
                {
                    var snap = fileHandle.Snapshot;
                    Measure("RegisterPage1", () => _ = fileHandle.ReadPage(acc1, 0, 100, []));
                    Measure("RegisterPage200", () => _ = fileHandle.ReadPage(acc1, 200, 100, []));
                    Measure("SearchText", () => _ = MonetaFile.SearchOperations(path, snap.Id, new LedgerSearchCriteria { Text = "Marché" }, 0));
                    Measure("FilterCategory", () => _ = MonetaFile.SearchOperations(path, snap.Id, new LedgerSearchCriteria { CategoryId = catFood.Id }, 0));
                    Measure("FilterMultiAccount", () => _ = MonetaFile.SearchOperations(path, snap.Id, new LedgerSearchCriteria { AccountIds = [acc1.Id, acc2.Id] }, 0));

                    var snapDates = NetWorthSeries.BuildSnapshotDates(new(2025, 1, 1), new(2026, 6, 30), new(2026, 6, 30));
                    Measure("NetWorthHistorySinglePass", () => _ = MonetaFile.ReadNetWorthHistory(path, snap, [acc1.Id, acc2.Id, acc3.Id], false, snapDates));

                    var repCrit = new ReportCriteria(new(2026, 1, 1), new(2026, 12, 31), [acc1.Id, acc2.Id], false, null, eur, RateProvider.Nbrb, new(2026, 12, 31));
                    Measure("ReadReportFullYear", () => _ = MonetaFile.ReadReport(path, snap, repCrit));

                    var annualCrit = new ReportCriteria(new(2026, 1, 1), new(2026, 12, 31), [acc1.Id], true, null, eur, RateProvider.Nbrb, new(2026, 12, 31));
                    Measure("AnnualBudgetEval", () =>
                    {
                        var src = MonetaFile.ReadReport(path, snap, annualCrit, balances: false);
                        var content = new ReportContent(ReportContent.CurrentVersion, annualCrit, [], [], []);
                        _ = BudgetAllocation.EvaluateAnnual(budget, content, new(2026, 12, 31));
                        _ = src.Flows.Count;
                    });

                    Measure("ForecastProjection12M", () =>
                    {
                        var sched = Enumerable.Range(0, 12).Select(m =>
                            new ForecastRow(new DateOnly(2026, 1, 15).AddMonths(m), "Loyer", acc1.Id, "Courant", 900m, "EUR", false, false, ForecastValuation.Native, 900m, Category: "Logement")).ToArray();
                        _ = CashFlowProjectionEngine.Project(new(2026, 1, 1), new(2026, 12, 31), eur,
                            new Dictionary<string, decimal> { ["EUR"] = 10_000m }, [eur], sched, [budget], snap.Categories,
                            ForecastSourceMode.Combined, ForecastFxMode.NativeOnly);
                    });

                    Measure("BulkRulesPreview100", () =>
                    {
                        var page = fileHandle.ReadPage(acc1, 0, 100, []);
                        _ = RuleEngine.PreviewBatch(snap.CategoryRules, page.Transactions.ToArray(), snap,
                            new HashSet<Guid>(), new HashSet<Guid>());
                    });

                    Measure("BackupCreate", () => _ = MonetaBackup.Create(fileHandle, bakPath));
                    var restoredPath = Path.Combine(dir, "restored.moneta");
                    Measure("BackupRestore", () => { using var r = MonetaBackup.Restore(bakPath, restoredPath); });

                    var exportData = MonetaFile.ReadExport(path, snap, new(new LedgerSearchCriteria { AccountIds = [acc1.Id] }, Statement: true));
                    var opts = new ExportOptions { IncludeAllocations = false, Columns = [ExportColumn.Date, ExportColumn.Label, ExportColumn.Amount, ExportColumn.Currency] };
                    Measure("ExportCsv", () =>
                    {
                        var f = Path.Combine(dir, "e.csv");
                        ExportFiles.WriteLedger(f, false, exportData, ExportFormat.Csv, opts, CultureInfo.GetCultureInfo("fr-FR"));
                        File.Delete(f);
                    });
                    Measure("ExportXlsx", () =>
                    {
                        var f = Path.Combine(dir, "e.xlsx");
                        ExportFiles.WriteLedger(f, false, exportData, ExportFormat.Excel, opts, CultureInfo.GetCultureInfo("fr-FR"));
                        File.Delete(f);
                    });
                    Measure("ExportOfx", () =>
                    {
                        var f = Path.Combine(dir, "e.ofx");
                        ExportFiles.WriteLedger(f, false, exportData, ExportFormat.Ofx, opts, CultureInfo.GetCultureInfo("fr-FR"));
                        File.Delete(f);
                    });
                }

                reportRows.Add(new { operations = count, metrics });
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch { }
            }
        }

        File.WriteAllText(outputJson, JsonSerializer.Serialize(new
        {
            measuredUtc = DateTimeOffset.UtcNow.ToString("O"),
            configuration = "Release",
            runs = reportRows
        }, new JsonSerializerOptions { WriteIndented = true }));
    }

    public static void RunVisualMatrix(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var themes = new[] { "Light", "Dark" };
        var captureLangs = new HashSet<string>(StringComparer.Ordinal) { "fr-FR", "en-US", "de", "ru", "zh-Hans", "ja", "tr" };
        var dir = Directory.CreateTempSubdirectory("moneta-m41-vis-").FullName;
        var docPath = Path.Combine(dir, "synthetic.moneta");

        try
        {
            using var ws = new DocumentWorkspace(() => false, () => ["EUR", "USD", "BYN", "RUB"]);
            ws.New("Moneta 0.6.0 Synthétique");
            var model = ws.Model!;
            var eur = model.CurrencyChoicesForNewUse().First(c => c.Code == "EUR");
            var usd = model.CurrencyChoicesForNewUse().First(c => c.Code == "USD");
            var accEur = model.AddAccount("Compte Courant", eur, null, 4500m, null);
            var accDebt = model.AddAccount("Crédit Immobilier", eur, null, -120000m, null);
            var accUsd = model.AddAccount("Compte USD", usd, null, 1800m, null);
            model.SelectedAccount = accEur;

            var catFood = model.AddReference(ReferenceKind.Category, "Alimentation");
            model.AddReference(ReferenceKind.Category, "Logement");
            model.AddReference(ReferenceKind.Category, "Revenus");
            var payee = model.AddReference(ReferenceKind.Payee, "Supermarché Synthétique");
            var method = model.AddReference(ReferenceKind.PaymentMethod, "Carte bancaire");

            var today = DateOnly.FromDateTime(DateTime.Today);
            model.AddTransaction(new TransactionDraft(today.AddDays(-25), 3200m, TransactionDirection.Credit, "Salaire", "Employeur", "Revenus", "", "Virement", ""));
            model.AddTransaction(new TransactionDraft(today.AddDays(-12), 1150m, TransactionDirection.Debit, "Loyer", "Bailleur", "Logement", "", "Prélèvement", ""));
            model.AddTransaction(new TransactionDraft(today.AddDays(-4), 148.50m, TransactionDirection.Debit, "Courses", "Supermarché Synthétique", "Alimentation", "", "Carte bancaire", ""));
            model.PutBudget(new BudgetPlan(Guid.NewGuid(), "Budget Alimentation", new(today.Year, 1, 1), "EUR", 600000, [accEur.Account.Id], [catFood])
            {
                PeriodKind = BudgetPeriodKind.Annual,
                MonthlyAllocationsMinor = BudgetAllocation.SplitAnnualExact(600000)
            });
            model.PutCategoryRule(new CategoryRule(Guid.NewGuid(), "Courses Auto", 0, true,
                new RuleConditions(LabelValue: "Supermarché"), catFood, null, payee, method));
            model.PutLoan(new LoanTerms(Guid.NewGuid(), "Crédit Maison", "EUR", 15_000_000, 0.035m, 240,
                today.AddMonths(-6), LoanFrequency.Monthly, LoanAmortizationKind.ConstantPayment,
                PaymentAccountId: accEur.Account.Id, DebtAccountId: accDebt.Account.Id));
            ws.Save(docPath);

            var cacheDir = Path.Combine(dir, "fx");
            Directory.CreateDirectory(cacheDir);
            var engine = new FinancialReportEngine(new HistoricalValuation(new HistoricalRateResolver(new ProviderRateCache(cacheDir), [])));
            var forecast = new ReportForecast(new HistoricalValuation(new HistoricalRateResolver(new ProviderRateCache(cacheDir), [])));

            var dicts = Application.Current.Resources.MergedDictionaries;
            if (dicts.Count == 0)
                dicts.Add(new ResourceDictionary { Source = new Uri("/Moneta.App;component/Themes/Controls.xaml", UriKind.Relative) });
            var checks = 0;
            foreach (var theme in themes)
            {
                if (dicts.Count > 1) dicts.RemoveAt(1);
                dicts.Add(new ResourceDictionary { Source = new Uri($"/Moneta.App;component/Themes/{theme}.xaml", UriKind.Relative) });

                foreach (var lang in L.SupportedLanguages)
                {
                    L.SetLocale(lang.Code, L.AutoRegionalFormat);
                    void ExerciseWindow(string name, Func<Window> factory, bool capture = false)
                    {
                        var w = factory();
                        w.WindowStartupLocation = WindowStartupLocation.Manual;
                        w.Left = -2000;
                        w.Top = 0;
                        w.Show();
                        Pump();
                        if (w.ActualWidth <= 0 || w.ActualHeight <= 0)
                            throw new InvalidOperationException($"Invalid size for {name} ({lang.Code}/{theme})");
                        if (capture && captureLangs.Contains(lang.Code))
                        {
                            var rtb = new RenderTargetBitmap((int)Math.Max(1, w.ActualWidth), (int)Math.Max(1, w.ActualHeight), 96, 96, PixelFormats.Pbgra32);
                            rtb.Render(w);
                            var enc = new PngBitmapEncoder();
                            enc.Frames.Add(BitmapFrame.Create(rtb));
                            using var fs = File.Create(Path.Combine(outDir, $"{name}-{lang.Code}-{theme}.png"));
                            enc.Save(fs);
                        }
                        w.Close();
                        checks++;
                    }

                    var capMain = lang.Code is "fr-FR" or "en-US" or "de" or "ru" or "zh-Hans" or "ja" or "tr";
                    ExerciseWindow("loan", () => new LoanWindow(model), capMain && theme == "Light" || (lang.Code is "fr-FR" or "en-US"));
                    ExerciseWindow("rules", () => new RulesWindow(ws, model), lang.Code is "fr-FR" or "en-US" or "tr");
                    ExerciseWindow("scenario", () => new ScenarioWindow(today, today.AddMonths(6), eur,
                        new Dictionary<string, decimal> { ["EUR"] = 4500m }, [eur, usd], [], model.Budgets, model.Categories,
                        ForecastSourceMode.BudgetAssumptions, ForecastFxMode.NativeOnly, null, null), lang.Code is "fr-FR" or "en-US");
                    ExerciseWindow("budget", () => new BudgetEditorWindow(model.CaptureDocument(), new(today.Year, 1, 1),
                        model.Budgets[0], false, model.CurrencyChoicesForNewUse(), BudgetPeriodKind.Annual), lang.Code is "fr-FR" or "en-US");
                    ExerciseWindow("tx", () => new TransactionWindow(model), lang.Code is "fr-FR" or "en-US");
                    ExerciseWindow("settings", () => new SettingsWindow(), lang.Code is "fr-FR" or "en-US" or "zh-Hans");
                    ExerciseWindow("currencies", () => new ActiveCurrenciesWindow(["EUR", "USD", "BYN", "RUB"], new HashSet<string>(["EUR", "USD"])), lang.Code is "fr-FR");
                    ExerciseWindow("providers", () => new RateSourcesWindow([eur, usd]), lang.Code is "fr-FR");
                }
                Console.WriteLine($"PASS Visual Matrix 15 languages x 8 windows ({theme})");
            }
            Console.WriteLine($"TOTAL Visual Matrix checks passed: {checks}");
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    private static void Pump() =>
        Application.Current.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
}
