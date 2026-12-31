using System.ComponentModel;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moneta.App;
using Moneta.Core;
using Moneta.Infrastructure.Storage;
using Moneta.Updates;

namespace Moneta.WpfTests;

/// <summary>
/// Permanent isolated WPF STA non-regression suite for Mission 54:
/// UpdateWindow scrolling & bilingual notes rendering, no-op Save without artificial AfterSave backup,
/// async AttachmentsWindow & ReconciliationWindow cancellation on close,
/// CurrentRates disposal safety and MainWindow column descriptor cleanup.
/// </summary>
[TestClass]
public sealed class Mission54WpfTests
{
    private static readonly Currency Eur = WpfTestHarness.Eur;

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Moneta.slnx")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Could not locate Moneta repository root.");
    }

    private static UpdateWindow CreateUpdateWindow(string version, string releaseNotes)
    {
        var client = new UpdateClient(UpdateChannel.Current);
        var manifest = new UpdateManifest(
            Format: 1,
            Version: version,
            Architecture: UpdateManifest.Target,
            Installer: UpdateManifest.InstallerName(version),
            Size: 1024,
            Sha256: new string('a', 64),
            ReleaseNotes: releaseNotes);
        var offer = new UpdateOffer(manifest, []);
        return new UpdateWindow(client, offer, new Version(0, 8, 1))
        {
            ShowInTaskbar = false,
            Left = -20000,
            Top = -20000
        };
    }

    private static T? FindVisualDescendant<T>(DependencyObject root) where T : DependencyObject
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) return match;
            if (FindVisualDescendant<T>(child) is { } nested) return nested;
        }
        return null;
    }

    private static bool ContainsBlockUiContainer(BlockCollection blocks)
    {
        foreach (var block in blocks)
        {
            if (block is BlockUIContainer) return true;
            if (block is Section section && ContainsBlockUiContainer(section.Blocks)) return true;
            if (block is List list && list.ListItems.Any(li => ContainsBlockUiContainer(li.Blocks))) return true;
        }
        return false;
    }

    // =========================================================================
    // Section 9: UpdateWindow real scroll step, no BlockUIContainer, FR/EN/fallback, Light & Dark
    // =========================================================================

    [TestMethod]
    public void UpdateWindow_Long082Notes_ScrollsAtNativeWheelStepAndAvoidsBlockUiContainers()
    {
        var notes082 = File.ReadAllText(Path.Combine(FindRepoRoot(), "docs", "releases", "0.8.2.md"));

        WpfTestHarness.RunOnSta(() =>
        {
            var originalLang = L.Culture.Name;
            try
            {
                foreach (var theme in new[] { "Light", "Dark" })
                {
                    WpfTestHarness.SetTheme(theme);
                    foreach (var lang in new[] { L.French, L.English, L.German })
                    {
                        L.SetLocale(lang, lang);
                        var win = CreateUpdateWindow("0.8.2", notes082);
                        try
                        {
                            win.Show();
                            win.UpdateLayout();
                            WpfTestHarness.PumpDispatcher();

                            var notes = win.Notes;
                            Assert.IsNotNull(notes.Document);
                            Assert.IsFalse(ContainsBlockUiContainer(notes.Document.Blocks),
                                $"ReleaseNotesDocument must not embed BlockUIContainer ({theme}/{lang}).");

                            var renderedText = new TextRange(notes.Document.ContentStart, notes.Document.ContentEnd).Text;
                            if (lang == L.French)
                            {
                                StringAssert.Contains(renderedText, "Intégrité des données");
                                Assert.IsFalse(renderedText.Contains("Key Improvements", StringComparison.Ordinal),
                                    "French UI must not render duplicate English section.");
                            }
                            else if (lang == L.English)
                            {
                                StringAssert.Contains(renderedText, "Key Improvements");
                                Assert.IsFalse(renderedText.Contains("Intégrité des données", StringComparison.Ordinal),
                                    "English UI must not render duplicate French section.");
                            }
                            else
                            {
                                StringAssert.Contains(renderedText, "Key Improvements");
                                StringAssert.Contains(renderedText, L.Get("UpdateWindow.ReleaseNotesFallbackNotice"));
                            }

                            var sv = FindVisualDescendant<ScrollViewer>(notes);
                            Assert.IsNotNull(sv, "FlowDocumentScrollViewer must contain a ScrollViewer.");
                            Assert.IsTrue(sv.ScrollableHeight > 200,
                                $"Long 0.8.2 release notes should be scrollable ({theme}/{lang}), got {sv.ScrollableHeight}.");

                            // Simulate one standard wheel notch (delta = -120)
                            var lineHeight = notes.Document.LineHeight;
                            var wheelLines = SystemParameters.WheelScrollLines;
                            var expectedNotch = wheelLines < 0
                                ? Math.Max(lineHeight, sv.ViewportHeight - lineHeight)
                                : Math.Max(1, wheelLines) * lineHeight;

                            var notchArgs = new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, -120)
                            {
                                RoutedEvent = UIElement.PreviewMouseWheelEvent,
                                Source = notes
                            };
                            notes.RaiseEvent(notchArgs);
                            Assert.IsTrue(notchArgs.Handled, "Notes_PreviewMouseWheel must handle standard wheel scrolling.");
                            WpfTestHarness.PumpDispatcher();
                            Assert.AreEqual(Math.Min(expectedNotch, sv.ScrollableHeight), sv.VerticalOffset, 0.5,
                                $"One wheel notch must scroll by {expectedNotch} DIPs, not WPF's hardcoded 16 DIPs ({theme}/{lang}).");

                            // Simulate two rapid high-resolution precision touchpad events within the same frame (-30 each = 1/2 notch total)
                            var beforeTouchpad = sv.VerticalOffset;
                            for (var burst = 0; burst < 2; burst++)
                            {
                                var touchpadArgs = new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, -30)
                                {
                                    RoutedEvent = UIElement.PreviewMouseWheelEvent,
                                    Source = notes
                                };
                                notes.RaiseEvent(touchpadArgs);
                                Assert.IsTrue(touchpadArgs.Handled);
                            }
                            WpfTestHarness.PumpDispatcher();
                            Assert.AreEqual(Math.Min(beforeTouchpad + expectedNotch * 0.5, sv.ScrollableHeight), sv.VerticalOffset, 0.5);
                        }
                        finally
                        {
                            win.Close();
                            WpfTestHarness.PumpDispatcher();
                        }
                    }
                }
            }
            finally
            {
                L.SetLocale(originalLang, originalLang);
                WpfTestHarness.SetTheme("Light");
            }
        });
    }

    [TestMethod]
    public void UpdateWindow_ShortBilingual090Notes_RendersCleanlyInLightAndDark()
    {
        const string shortNotes = """
            # Moneta 0.9.0 Beta

            ## English

            - Faster saves and lower memory footprint.

            ---

            ## Français

            - Enregistrements plus rapides et empreinte mémoire réduite.
            """;

        WpfTestHarness.RunOnSta(() =>
        {
            var originalLang = L.Culture.Name;
            try
            {
                foreach (var (theme, lang, expected) in new[]
                {
                    ("Light", L.English, "Faster saves"),
                    ("Dark", L.French, "Enregistrements plus rapides")
                })
                {
                    WpfTestHarness.SetTheme(theme);
                    L.SetLocale(lang, lang);
                    var win = CreateUpdateWindow("0.9.0", shortNotes);
                    try
                    {
                        win.Show();
                        win.UpdateLayout();
                        WpfTestHarness.PumpDispatcher();
                        var text = new TextRange(win.Notes.Document.ContentStart, win.Notes.Document.ContentEnd).Text;
                        StringAssert.Contains(text, expected);
                        Assert.IsFalse(ContainsBlockUiContainer(win.Notes.Document.Blocks));
                    }
                    finally
                    {
                        win.Close();
                        WpfTestHarness.PumpDispatcher();
                    }
                }
            }
            finally
            {
                L.SetLocale(originalLang, originalLang);
                WpfTestHarness.SetTheme("Light");
            }
        });
    }

    // =========================================================================
    // AUD-009: MainWindow no-op SaveAsync must NOT create an AfterSave backup
    // + MainWindow Closed disposes DependencyPropertyDescriptor listeners
    // =========================================================================

    [TestMethod]
    public void MainWindow_NoOpSaveSkipsAfterSaveBackupAndClosedDisposesColumnDescriptor()
    {
        WpfTestHarness.RunOnStaAsync(async () =>
        {
            var dir = WpfTestHarness.CreateIsolatedTestDir("m54-main-noop", out _);
            var docPath = Path.Combine(dir, "noop-ui.moneta");
            var bakDir = Path.Combine(dir, "backups");
            Directory.CreateDirectory(bakDir);

            var acc = new Account(Guid.NewGuid(), "Courant", Eur, 1000m);
            var doc = FinancialDocument.New("M54 UI NoOp") with { Accounts = [acc], SelectedAccountId = acc.Id };
            MonetaFile.Create(docPath, doc).Dispose();

            using var ws = new DocumentWorkspace();
            ws.Open(docPath);
            using var temps = new AttachmentTempManager(Path.Combine(dir, "temps"));
            var policy = new BackupPolicy { DirectoryPath = bakDir, Enabled = true, Daily = false, AfterSave = true, VersionsToKeep = 5 };

            var main = new MainWindow(new BackupLibrary(), () => policy,
                workspace: ws, persistWindowPreferences: false, attachmentTemps: temps)
            {
                ShowInTaskbar = false,
                Left = -20000,
                Top = -20000
            };
            try
            {
                main.Show();
                WpfTestHarness.PumpDispatcher();

                var descField = typeof(MainWindow).GetField("_columnWidthDescriptor", BindingFlags.Instance | BindingFlags.NonPublic)!;
                Assert.IsNotNull(descField.GetValue(main), "Column width descriptor should be registered while MainWindow is open.");

                var saveMethod = typeof(MainWindow).GetMethod("SaveAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
                var saveTask = (Task<bool>)saveMethod.Invoke(main, [false, null])!;
                var saved = await saveTask;
                Assert.IsTrue(saved);

                var backupWorkField = typeof(MainWindow).GetField("_backupWork", BindingFlags.Instance | BindingFlags.NonPublic)!;
                if (backupWorkField.GetValue(main) is Task pending) await pending;
                WpfTestHarness.PumpDispatcher();

                Assert.AreEqual(0, Directory.GetFiles(bakDir, "*.moneta", SearchOption.AllDirectories).Length,
                    "No-op Ctrl+S must NOT trigger an artificial AfterSave backup.");
            }
            finally
            {
                typeof(MainWindow).GetField("_stopBackupRequests", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(main, true);
                typeof(MainWindow).GetField("_allowClose", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(main, true);
                if (main.IsLoaded) main.Close();
                WpfTestHarness.PumpDispatcher();

                var descAfter = typeof(MainWindow).GetField("_columnWidthDescriptor", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(main);
                Assert.IsNull(descAfter, "MainWindow.Closed must unsubscribe and clear _columnWidthDescriptor.");
            }
        });
    }

    // =========================================================================
    // AUD-045: Async AttachmentsWindow & ReconciliationWindow clean cancellation on close
    // =========================================================================

    [TestMethod]
    public void AttachmentsAndReconciliationWindows_LoadAsyncAndCancelCleanlyOnImmediateClose()
    {
        WpfTestHarness.RunOnStaAsync(async () =>
        {
            var dir = WpfTestHarness.CreateIsolatedTestDir("m54-async-dialogs", out _);
            var path = Path.Combine(dir, "dialogs.moneta");
            var acc = new Account(Guid.NewGuid(), "Courant", Eur, 1000m);
            var payee = new LedgerPayee(Guid.NewGuid(), "EDF");
            var cat = new LedgerCategory(Guid.NewGuid(), "Energie");
            var doc = FinancialDocument.New("M54 Async Dialogs") with
            {
                Accounts = [acc],
                SelectedAccountId = acc.Id,
                Payees = [payee],
                Categories = [cat]
            };
            var tx = new Transaction(Guid.NewGuid(), acc.Id, new(2026, 4, 1), "Facture", new Payee(payee.Name), new Category(cat.Name),
                75m, Eur, TransactionDirection.Debit, ReconciliationStatus.Unmarked, "")
            {
                PayeeId = payee.Id,
                CategoryId = cat.Id
            };
            MonetaFile.Create(path, doc, [new TransactionChange(tx, 0)]).Dispose();

            using var ws = new DocumentWorkspace();
            ws.Open(path);
            using var temps = new AttachmentTempManager(Path.Combine(dir, "temps"));

            // 1) Immediate close during initial async load must not throw or leave stale callbacks.
            var attQuick = new AttachmentsWindow(ws, temps, tx.Id, "Facture") { ShowInTaskbar = false, Left = -20000, Top = -20000 };
            attQuick.Show();
            attQuick.Close();

            var recQuick = new ReconciliationWindow(ws.Model!) { ShowInTaskbar = false, Left = -20000, Top = -20000 };
            recQuick.Show();
            recQuick.Close();
            await Task.Delay(80);
            WpfTestHarness.PumpDispatcher();

            // 2) Full async load populates controls cleanly without blocking the Dispatcher.
            var attFull = new AttachmentsWindow(ws, temps, tx.Id, "Facture") { ShowInTaskbar = false, Left = -20000, Top = -20000 };
            var recFull = new ReconciliationWindow(ws.Model!) { ShowInTaskbar = false, Left = -20000, Top = -20000 };
            try
            {
                attFull.Show();
                recFull.Show();
                var deadline = DateTime.UtcNow.AddSeconds(5);
                while (DateTime.UtcNow < deadline &&
                       (string.IsNullOrWhiteSpace(attFull.CapacityText.Text) ||
                        string.IsNullOrWhiteSpace(recFull.StatementOpeningBalance.Text)))
                {
                    await Task.Delay(25);
                    WpfTestHarness.PumpDispatcher();
                }
                Assert.IsFalse(string.IsNullOrWhiteSpace(attFull.CapacityText.Text), "AttachmentsWindow should populate CapacityText asynchronously.");
                Assert.IsFalse(string.IsNullOrWhiteSpace(recFull.StatementOpeningBalance.Text), "ReconciliationWindow should populate opening balance asynchronously.");
            }
            finally
            {
                attFull.Close();
                recFull.Close();
                WpfTestHarness.PumpDispatcher();
            }
        });
    }

    // =========================================================================
    // CurrentRates SemaphoreSlim disposal safety
    // =========================================================================

    [TestMethod]
    public async Task CurrentRates_DisposeAfterLoadIsSafeAndIdempotent()
    {
        var rates = CurrentRates.CreateLazy(provider =>
            new ExchangeRateSession(new EmptyRateCache(), Array.Empty<IOfficialRateSource>()));
        await rates.LoadAsync(automatic: false, force: false, providers: [RateProvider.Nbrb]);
        Assert.IsFalse(rates.IsRefreshing);
        rates.Dispose();
        rates.Dispose(); // idempotent
        Assert.IsFalse(rates.IsRefreshing);
        await rates.LoadAsync(automatic: false, force: false, providers: [RateProvider.Nbrb]); // no ObjectDisposedException
    }

    private sealed class EmptyRateCache : IRateCache
    {
        public OfficialRateSet? Find(RateProvider provider, DateOnly date, int maximumAgeDays = 31, CancellationToken cancellationToken = default) => null;
        public void Store(RateDownload download, CancellationToken cancellationToken = default) { }
        public IReadOnlyList<RateHistoryEntry> ReadHistory(RateProvider provider, int offset = 0, int count = 100, CancellationToken cancellationToken = default) => [];
    }
}
