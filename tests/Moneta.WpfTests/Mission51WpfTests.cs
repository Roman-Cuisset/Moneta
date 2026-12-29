using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moneta.App;
using Moneta.Core;
using Moneta.Core.Presentation;
using Moneta.Infrastructure.Exports;
using Moneta.Infrastructure.Storage;
using MonetaApp = Moneta.App.App;

namespace Moneta.WpfTests;

/// <summary>
/// Permanent isolated WPF STA non-regression suite for Mission 51:
/// AUD-002, AUD-003, AUD-015, AUD-016, AUD-017, AUD-034, AUD-046.
/// Every test runs in a private temporary folder with isolated App.Settings and AttachmentTempManager.
/// </summary>
[TestClass]
public sealed class Mission51WpfTests
{
    private const string SyntheticPass = "Synthetic WPF M51 passphrase 2026!";
    private static readonly Currency Eur = WpfTestHarness.Eur;

    private static string CreateProtectedFile(string dir, string name, out Account acc1, out Account acc2, out LedgerCategory catFood)
    {
        var path = Path.Combine(dir, name);
        acc1 = new Account(Guid.NewGuid(), "Checking", Eur, 1000m);
        acc2 = new Account(Guid.NewGuid(), "Savings", Eur, 500m);
        catFood = new LedgerCategory(Guid.NewGuid(), "Alimentation");
        var doc = FinancialDocument.New("Synthetic WPF Protected") with
        {
            Accounts = [acc1, acc2],
            SelectedAccountId = acc1.Id,
            Categories = [catFood]
        };
        MonetaFile.CreateProtected(path, doc, SyntheticPass).Dispose();
        return path;
    }

    // =========================================================================
    // AUD-003: AccountTotalsView.WorkspaceChanged from ThreadPool thread
    // =========================================================================

    [TestMethod]
    public void Aud003_AccountTotalsView_WorkspaceChangedFromBackgroundThread_DoesNotThrow()
    {
        WpfTestHarness.RunOnSta(() =>
        {
            var dir = WpfTestHarness.CreateIsolatedTestDir("aud003", out _);
            var path = Path.Combine(dir, "plain.moneta");
            var acc = new Account(Guid.NewGuid(), "Main", Eur, 500m);
            var doc = FinancialDocument.New("AUD-003") with { Accounts = [acc], SelectedAccountId = acc.Id };
            MonetaFile.Create(path, doc).Dispose();

            using var ws = new DocumentWorkspace();
            ws.Open(path);

            var view = new AccountTotalsView();
            view.Connect(ws, compact: false, currency: Eur);
            var host = new Window { Content = view, Width = 600, Height = 400, ShowInTaskbar = false, Left = -20000, Top = -20000 };
            try
            {
                host.Show();
                WpfTestHarness.PumpDispatcher();

                // Trigger DocumentWorkspace.Changed from a ThreadPool thread (exact Save/Lock path!)
                Exception? bgException = null;
                Task.Run(() =>
                {
                    try
                    {
                        var tx = ws.Model!.AddTransaction(new TransactionDraft(new(2026, 3, 5), 10m, TransactionDirection.Debit, "BG Op"));
                        ws.Save();
                    }
                    catch (Exception ex) { bgException = ex; }
                }).GetAwaiter().GetResult();

                WpfTestHarness.PumpDispatcher();
                Assert.IsNull(bgException, $"Background WorkspaceChanged threw cross-thread exception: {bgException}");
            }
            finally
            {
                host.Close();
                WpfTestHarness.PumpDispatcher();
            }
        });
    }

    // =========================================================================
    // AUD-002: QuickEntry other-account buffers preserved across lock/unlock
    // =========================================================================

    [TestMethod]
    public void Aud002_QuickEntry_PreservesOtherAccountBuffersAcrossCaptureAndRestore()
    {
        WpfTestHarness.RunOnSta(() =>
        {
            var dir = WpfTestHarness.CreateIsolatedTestDir("aud002-qe", out _);
            var path = CreateProtectedFile(dir, "qe.moneta", out var acc1, out var acc2, out _);

            using var ws = new DocumentWorkspace();
            ws.OpenProtected(path, SyntheticPass);

            var qe = new QuickEntry();
            var host = new Window { Content = qe, Width = 900, Height = 200, ShowInTaskbar = false, Left = -20000, Top = -20000 };
            try
            {
                host.Show();
                qe.SetDocument(ws.Model);
                WpfTestHarness.PumpDispatcher();

                // Enter draft in Account 1
                qe.EntryAmount.Text = "42,50";
                qe.EntryPayee.Text = "Boulangerie";
                Assert.IsTrue(qe.HasUnvalidatedInputFor(acc1.Id));

                // Switch to Account 2 (Account 1 moves to _buffers!) and leave Account 2 blank
                ws.Model!.SelectedAccount = ws.Model.Accounts.Single(a => a.Account.Id == acc2.Id);
                WpfTestHarness.PumpDispatcher();
                Assert.IsTrue(qe.HasUnvalidatedInputFor(acc1.Id));

                var captured = qe.CaptureDraftState();
                Assert.IsNotNull(captured, "CaptureDraftState must capture buffered drafts for other accounts even when current account is blank!");

                // Simulate Lock -> ClearSensitiveState -> Unlock -> RestoreDraftState
                qe.ClearSensitiveState();
                qe.SetDocument(ws.Model);
                qe.RestoreDraftState(captured);
                WpfTestHarness.PumpDispatcher();

                Assert.IsTrue(qe.HasUnvalidatedInputFor(acc1.Id), "Account 1 buffer must survive Lock/Unlock!");

                // Switch back to Account 1 and verify the exact typed values are restored!
                ws.Model.SelectedAccount = ws.Model.Accounts.Single(a => a.Account.Id == acc1.Id);
                WpfTestHarness.PumpDispatcher();
                Assert.AreEqual("42,50", qe.EntryAmount.Text);
                Assert.AreEqual("Boulangerie", qe.EntryPayee.Text);
            }
            finally
            {
                host.Close();
                WpfTestHarness.PumpDispatcher();
            }
        });
    }

    // =========================================================================
    // AUD-002: Recursive capture of grandchild modals + Transfer conversion
    // =========================================================================

    [TestMethod]
    public void Aud002_CaptureOpenModalDrafts_CapturesGrandchildBudgetEditorWindow()
    {
        WpfTestHarness.RunOnSta(() =>
        {
            var dir = WpfTestHarness.CreateIsolatedTestDir("aud002-grand", out _);
            var path = CreateProtectedFile(dir, "grand.moneta", out var acc1, out _, out var catFood);
            var bakDir = Path.Combine(dir, "bak");
            Directory.CreateDirectory(bakDir);
            using var ws = new DocumentWorkspace();
            ws.OpenProtected(path, SyntheticPass);
            using var temps = new AttachmentTempManager(Path.Combine(dir, "temps"));

            var main = new MainWindow(new BackupLibrary(), () => new BackupPolicy { DirectoryPath = bakDir },
                workspace: ws, persistWindowPreferences: false, attachmentTemps: temps)
            { ShowInTaskbar = false, Left = -20000, Top = -20000 };
            Window? parent = null;
            BudgetEditorWindow? child = null;
            try
            {
                main.Show();
                parent = new Window { Owner = main, Width = 300, Height = 200, ShowInTaskbar = false, Left = -20000, Top = -20000 };
                parent.Show();
                child = new BudgetEditorWindow(ws.Model!.CaptureDocument(), new(2026, 3, 1))
                { Owner = parent, ShowInTaskbar = false, Left = -20000, Top = -20000 };
                child.Show();
                child.NameInput.Text = "Grandchild Budget";
                child.AmountInput.Text = "350,00";
                WpfTestHarness.PumpDispatcher();

                var captureMethod = typeof(MainWindow).GetMethod("CaptureOpenModalDrafts", BindingFlags.Instance | BindingFlags.NonPublic)!;
                var modals = (ModalDraftState[]?)captureMethod.Invoke(main, null);
                Assert.IsNotNull(modals, "CaptureOpenModalDrafts must traverse grandchild OwnedWindows!");
                Assert.IsTrue(modals.Any(m => m.Kind == ModalDraftState.BudgetKind && m.Fields["name"] == "Grandchild Budget"),
                    "Grandchild BudgetEditorWindow draft was missed!");
            }
            finally
            {
                child?.Close();
                parent?.Close();
                ForceCloseMain(main);
            }
        });
    }

    [TestMethod]
    public void Aud002_TransferConversion_RestorePreservesConversionWithoutDuplicatingTransaction()
    {
        WpfTestHarness.RunOnSta(() =>
        {
            var dir = WpfTestHarness.CreateIsolatedTestDir("aud002-conv", out _);
            var path = CreateProtectedFile(dir, "conv.moneta", out var acc1, out var acc2, out _);

            using var ws = new DocumentWorkspace();
            ws.OpenProtected(path, SyntheticPass);
            var origTx = ws.Model!.AddTransaction(new TransactionDraft(new(2026, 3, 4), 120m, TransactionDirection.Debit, "Convert Me"));
            ws.Save();
            var committed = ws.Model.Rows.Single().Transaction;

            var trWin = new TransferWindow(ws.Model) { ShowInTaskbar = false, Left = -20000, Top = -20000 };
            try
            {
                trWin.Show();
                trWin.ConvertFrom(committed);
                trWin.EntryNotes.Text = "Converted note";
                WpfTestHarness.PumpDispatcher();

                var captured = trWin.CaptureDraftState();
                Assert.IsNotNull(captured);
                Assert.AreEqual(committed.Id.ToString("D"), captured.Fields["conversionId"]);
                trWin.Close();

                // Restore on a fresh TransferWindow (before fix: TransferWindow.RestoreDraftState ignores conversionId!)
                var restoredTransfer = new TransferWindow(ws.Model) { ShowInTaskbar = false, Left = -20000, Top = -20000 };
                try
                {
                    restoredTransfer.Show();
                    restoredTransfer.RestoreDraftState(captured);
                    var convField = typeof(TransferWindow).GetField("_conversion", BindingFlags.Instance | BindingFlags.NonPublic)!;
                    var restoredConv = (Transaction?)convField.GetValue(restoredTransfer);
                    Assert.IsNotNull(restoredConv, "Restored TransferWindow lost _conversion and would create a duplicate transfer!");
                    Assert.AreEqual(committed.Id, restoredConv.Id);
                }
                finally { restoredTransfer.Close(); }
            }
            finally
            {
                if (trWin.IsLoaded) trWin.Close();
            }
        });
    }

    // =========================================================================
    // AUD-015: Lock closes dirty NotesWindow & grandchild windows & wipes RAM/UI
    // =========================================================================

    [TestMethod]
    public void Aud015_LockNowAsync_ClosesDirtyNotesWindowAndGrandchildrenAndRevokesKey()
    {
        WpfTestHarness.RunOnStaAsync(async () =>
        {
            var dir = WpfTestHarness.CreateIsolatedTestDir("aud015", out _);
            var path = CreateProtectedFile(dir, "lock.moneta", out _, out _, out _);
            var notesPath = Path.Combine(dir, "notes.txt");
            var bakDir = Path.Combine(dir, "bak");
            Directory.CreateDirectory(bakDir);

            using var ws = new DocumentWorkspace();
            ws.OpenProtected(path, SyntheticPass);
            using var temps = new AttachmentTempManager(Path.Combine(dir, "temps"));

            var main = new MainWindow(new BackupLibrary(), () => new BackupPolicy { DirectoryPath = bakDir },
                workspace: ws, persistWindowPreferences: false, attachmentTemps: temps)
            { ShowInTaskbar = false, Left = -20000, Top = -20000 };
            try
            {
                main.Show();
                // Open dirty NotesWindow owned by MainWindow (previously blocked LockNowAsync forever with modal prompt!)
                var notes = new NotesWindow(new NotesStore(notesPath))
                { Owner = main, ShowInTaskbar = false, Left = -20000, Top = -20000 };
                notes.Show();
                notes.Body.Text = "Unsaved sensitive note";

                // Open a parent + grandchild window (simulating SettingsWindow -> BackupHistoryWindow)
                var parent = new Window { Owner = main, Width = 300, Height = 200, ShowInTaskbar = false, Left = -20000, Top = -20000 };
                parent.Show();
                var grandChild = new Window { Owner = parent, Width = 250, Height = 150, ShowInTaskbar = false, Left = -20000, Top = -20000 };
                grandChild.Show();
                WpfTestHarness.PumpDispatcher();

                // Watchdog: if a blocking modal (e.g. NotesWindow unsaved prompt) opens during LockNowAsync,
                // record the violation and dismiss it so the test fails deterministically instead of hanging.
                var blockingModalDetected = false;
                var watchdog = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Send)
                { Interval = TimeSpan.FromMilliseconds(300) };
                watchdog.Tick += (_, _) =>
                {
                    foreach (var w in Application.Current.Windows.Cast<Window>().ToArray())
                    {
                        if (w is MonetaDialog dlg)
                        {
                            blockingModalDetected = true;
                            dlg.Close();
                        }
                    }
                };
                watchdog.Start();
                try
                {
                    await main.LockNowAsync(LockReason.SessionLocked);
                }
                finally { watchdog.Stop(); }
                WpfTestHarness.PumpDispatcher();

                Assert.IsFalse(blockingModalDetected, "LockNowAsync triggered a blocking modal dialog (e.g. NotesWindow unsaved prompt)!");

                Assert.IsTrue(ws.IsLocked, "ProtectedSession must be locked and AES key wiped!");
                Assert.IsFalse(notes.IsVisible, "Dirty NotesWindow must be force-closed on lock without blocking!");
                Assert.IsFalse(grandChild.IsVisible, "Grandchild window must be closed on lock!");
                Assert.IsFalse(parent.IsVisible, "Child window must be closed on lock!");
                Assert.AreEqual(Visibility.Visible, main.LockedOverlay.Visibility);
                Assert.AreEqual(Visibility.Collapsed, main.StartPanel.Visibility, "StartPanel must stay collapsed while locked!");
                Assert.AreEqual(Visibility.Collapsed, main.AccountRegisterLayout.Visibility);
                StringAssert.Contains(main.Title, L.Get("Security.LockedTitle"));
                Assert.IsFalse(File.Exists(notesPath), "Unsaved notes must NOT be auto-written to disk on lock.");
                Assert.IsTrue(ws.HasDraft, "Dirty NotesWindow text must be sealed into the encrypted RAM draft on lock!");

                // Verify unlock recovers the sealed NotesWindow draft cleanly without writing plaintext to disk
                DraftSnapshot? recovered = null;
                ws.Unlock(SyntheticPass.ToCharArray(), d => recovered = d);
                Assert.IsNotNull(recovered?.Modals);
                Assert.IsTrue(recovered!.Modals!.Any(m => m.Kind == ModalDraftState.NotesKind && m.Fields["body"] == "Unsaved sensitive note"),
                    "Unlocked draft must preserve dirty NotesWindow content!");
                ws.ConfirmDraftSavedOrDiscarded();
            }
            finally
            {
                ForceCloseMain(main);
            }
        });
    }

    // =========================================================================
    // AUD-016: Zero plaintext metadata written to settings.json for protected doc
    // =========================================================================

    [TestMethod]
    public void Aud016_ProtectedDocument_DoesNotLeakLayoutOrBankProfileToSettingsJson()
    {
        WpfTestHarness.RunOnSta(() =>
        {
            var dir = WpfTestHarness.CreateIsolatedTestDir("aud016", out var store);
            var path = CreateProtectedFile(dir, "privacy.moneta", out _, out _, out _);
            var bakDir = Path.Combine(dir, "bak");
            Directory.CreateDirectory(bakDir);

            using var ws = new DocumentWorkspace();
            ws.OpenProtected(path, SyntheticPass);
            var protectedDocId = ws.SavedSnapshot!.Id.ToString("D");
            using var temps = new AttachmentTempManager(Path.Combine(dir, "temps"));

            // 1. Register column layout save on MainWindow MUST NOT write protectedDocId to settings.json
            var main = new MainWindow(new BackupLibrary(), () => new BackupPolicy { DirectoryPath = bakDir },
                workspace: ws, persistWindowPreferences: true, attachmentTemps: temps)
            { ShowInTaskbar = false, Left = -20000, Top = -20000 };
            try
            {
                main.Show();
                WpfTestHarness.PumpDispatcher();
                var saveLayout = typeof(MainWindow).GetMethod("SaveRegisterColumnLayout", BindingFlags.Instance | BindingFlags.NonPublic)!;
                saveLayout.Invoke(main, null);

                Assert.IsFalse(MonetaApp.Settings.Current.RegisterLayouts.ContainsKey(protectedDocId),
                    "Protected DocumentId leaked into settings.json RegisterLayouts!");
                if (File.Exists(store.FilePath))
                {
                    var raw = File.ReadAllText(store.FilePath);
                    Assert.IsFalse(raw.Contains(protectedDocId, StringComparison.OrdinalIgnoreCase),
                        "Protected DocumentId leaked on disk into settings.json!");
                }

                // 2. BankImportWindow.SaveProfile on protected doc MUST NOT write profile/merchant rules to settings.json
                var importWin = new BankImportWindow(ws, Moneta.Core.Imports.BankImportFormat.Csv)
                { Owner = main, ShowInTaskbar = false, Left = -20000, Top = -20000 };
                try
                {
                    importWin.Show();
                    importWin.ProfileName.Text = "Secret Private Bank";
                    importWin.SaveProfile(Guid.NewGuid());

                    Assert.AreEqual(L.Get("Security.PreferencesProtectedNotice"), importWin.StatusText.Text);
                    Assert.AreEqual(0, MonetaApp.Settings.Current.BankImportProfiles.Count,
                        "BankImportWindow wrote bank profile metadata to settings.json for a protected document!");
                    if (File.Exists(store.FilePath))
                    {
                        var raw = File.ReadAllText(store.FilePath);
                        Assert.IsFalse(raw.Contains("Secret Private Bank", StringComparison.OrdinalIgnoreCase),
                            "Bank profile name leaked on disk into settings.json!");
                    }
                }
                finally { importWin.Close(); }

                // 3. LedgerSearchWindow.SaveFilter_Click on protected doc must refuse persistence and keep notice
                var searchWin = new LedgerSearchWindow(path, ws.SavedSnapshot!, _ => Task.FromResult(false),
                    () => (null, null), isProtected: true)
                { Owner = main, ShowInTaskbar = false, Left = -20000, Top = -20000 };
                try
                {
                    searchWin.Show();
                    var saveFilterClick = typeof(LedgerSearchWindow).GetMethod("SaveFilter_Click", BindingFlags.Instance | BindingFlags.NonPublic)!;
                    saveFilterClick.Invoke(searchWin, [searchWin, new RoutedEventArgs()]);
                    Assert.AreEqual(L.Get("Security.PreferencesProtectedNotice"), searchWin.SearchStatus.Text,
                        "LedgerSearchWindow must show protected notice and not overwrite it with FilterSaved.");
                    Assert.IsFalse(MonetaApp.Settings.Current.SavedLedgerFilters.ContainsKey(protectedDocId));
                }
                finally { searchWin.Close(); }
            }
            finally
            {
                ForceCloseMain(main);
            }
        });
    }

    [TestMethod]
    public void Aud016_OpeningProtectedDocument_ScrubsLegacyMetadataWithoutDeletingUnrelatedPreferences()
    {
        WpfTestHarness.RunOnSta(() =>
        {
            var dir = WpfTestHarness.CreateIsolatedTestDir("aud016-scrub", out var store);
            var path = CreateProtectedFile(dir, "scrub.moneta", out var acc1, out _, out var catFood);
            var bakDir = Path.Combine(dir, "bak");
            Directory.CreateDirectory(bakDir);

            Guid protectedDocId;
            using (var probe = new DocumentWorkspace())
            {
                probe.OpenProtected(path, SyntheticPass);
                protectedDocId = probe.SavedSnapshot!.Id;
            }
            var plainDocId = Guid.NewGuid();
            var pKey = protectedDocId.ToString("D");
            var uKey = plainDocId.ToString("D");

            // Pre-populate legacy leaked settings + unrelated plain doc settings
            store.Save(store.Current with
            {
                Theme = "Dark",
                RegisterLayouts = new()
                {
                    [pKey] = [new RegisterColumnPreference("Date", true, 110, "Pixel", 0)],
                    [uKey] = [new RegisterColumnPreference("Date", true, 120, "Pixel", 0)]
                },
                CheckNumbering = new()
                {
                    [$"{pKey}|{acc1.Id:D}"] = new CheckNumberingPreference(true, 1001, "Chèque")
                }
            });

            using var ws = new DocumentWorkspace();
            ws.OpenProtected(path, SyntheticPass);
            using var temps = new AttachmentTempManager(Path.Combine(dir, "temps"));

            var main = new MainWindow(new BackupLibrary(), () => new BackupPolicy { DirectoryPath = bakDir },
                workspace: ws, persistWindowPreferences: true, attachmentTemps: temps)
            { ShowInTaskbar = false, Left = -20000, Top = -20000 };
            try
            {
                main.Show();
                WpfTestHarness.PumpDispatcher();

                Assert.IsFalse(store.Current.RegisterLayouts.ContainsKey(pKey), "Legacy protected layout should be scrubbed.");
                Assert.IsFalse(store.Current.CheckNumbering.Keys.Any(k => k.StartsWith(pKey, StringComparison.OrdinalIgnoreCase)),
                    "Legacy protected check numbering should be scrubbed.");
                Assert.IsTrue(store.Current.RegisterLayouts.ContainsKey(uKey), "Unrelated plain doc layout must be preserved.");
                Assert.AreEqual("Dark", store.Current.Theme, "User global preference must be preserved.");
            }
            finally { ForceCloseMain(main); }
        });
    }

    // =========================================================================
    // AUD-002: Restored Budget/Schedule/Transfer/Notes modals commit only on OK
    // =========================================================================

    [TestMethod]
    public void Aud002_CreateRestoredModal_CommitsBudgetAndScheduleOnlyOnConfirmAndRestoresNotes()
    {
        WpfTestHarness.RunOnSta(() =>
        {
            var dir = WpfTestHarness.CreateIsolatedTestDir("aud002-restore", out _);
            var path = CreateProtectedFile(dir, "restore.moneta", out var acc1, out var acc2, out var catFood);
            var bakDir = Path.Combine(dir, "bak");
            Directory.CreateDirectory(bakDir);
            var notesPath = Path.Combine(dir, "isolated-notes.txt");

            using var ws = new DocumentWorkspace();
            ws.OpenProtected(path, SyntheticPass);
            using var temps = new AttachmentTempManager(Path.Combine(dir, "temps"));

            var main = new MainWindow(new BackupLibrary(), () => new BackupPolicy { DirectoryPath = bakDir },
                workspace: ws, persistWindowPreferences: false, attachmentTemps: temps)
            {
                ShowInTaskbar = false, Left = -20000, Top = -20000,
                NotesStoreFactoryForTests = () => new NotesStore(notesPath)
            };
            try
            {
                main.Show();
                WpfTestHarness.PumpDispatcher();

                // 1. Budget restoration: must NOT auto-commit before confirm, MUST commit on confirm
                var budgetState = new ModalDraftState(ModalDraftState.BudgetKind, null, new Dictionary<string, string?>
                {
                    ["name"] = "Courses Restored",
                    ["amount"] = "450",
                    ["month"] = "04/2026",
                    ["currency"] = "EUR"
                });
                var budgetWin = main.CreateRestoredModal(budgetState, out var onBudgetConfirmed);
                Assert.IsInstanceOfType<BudgetEditorWindow>(budgetWin);
                Assert.IsNotNull(onBudgetConfirmed, "Budget restoration must provide a commit callback for OK!");
                Assert.AreEqual(0, ws.Model!.Budgets.Count, "Budget must NOT be auto-committed before user confirms!");
                try
                {
                    var typedBudget = (BudgetEditorWindow)budgetWin;
                    Assert.AreEqual("Courses Restored", typedBudget.NameInput.Text);
                    // Simulate user clicking OK by constructing Result via private Ok_Click or setting valid Result
                    var prop = typeof(BudgetEditorWindow).GetProperty(nameof(BudgetEditorWindow.Result))!;
                    prop.SetValue(typedBudget, new BudgetPlan(Guid.NewGuid(), "Courses Restored", new(2026, 4, 1), "EUR", 45000, [acc1.Id], [catFood.Id]));
                    onBudgetConfirmed(typedBudget);
                    Assert.AreEqual(1, ws.Model.Budgets.Count, "Confirming restored BudgetEditorWindow must commit the budget!");
                    Assert.AreEqual("Courses Restored", ws.Model.Budgets[0].Name);
                }
                finally { budgetWin.Close(); }

                // 2. Schedule restoration (new mode): must NOT auto-commit before confirm, MUST commit on confirm
                var schedOrig = new ScheduleEditorWindow(ws.Model) { Owner = main, ShowInTaskbar = false, Left = -20000, Top = -20000 };
                ModalDraftState? schedState;
                try
                {
                    schedOrig.Show();
                    schedOrig.LabelText.Text = "Loyer Mensuel";
                    schedOrig.Amount.Text = "800";
                    schedState = schedOrig.CaptureDraftState();
                }
                finally { schedOrig.Close(); }

                Assert.IsNotNull(schedState);
                var schedWin = main.CreateRestoredModal(schedState, out var onSchedConfirmed);
                Assert.IsInstanceOfType<ScheduleEditorWindow>(schedWin);
                Assert.IsNotNull(onSchedConfirmed, "Schedule restoration must provide a commit callback!");
                Assert.AreEqual(0, ws.Model.Schedules.Count, "Schedule must NOT auto-commit on restore!");
                try
                {
                    var typedSched = (ScheduleEditorWindow)schedWin;
                    Assert.AreEqual("Loyer Mensuel", typedSched.LabelText.Text);
                    typeof(ScheduleEditorWindow).GetProperty(nameof(ScheduleEditorWindow.Terms))!
                        .SetValue(typedSched, new ScheduleTerms(ScheduleKind.Expense, acc1.Id, 80000, "Loyer Mensuel"));
                    typeof(ScheduleEditorWindow).GetProperty(nameof(ScheduleEditorWindow.Rule))!
                        .SetValue(typedSched, new ScheduleRule(ScheduleUnit.Month, 1));
                    typeof(ScheduleEditorWindow).GetProperty(nameof(ScheduleEditorWindow.Date))!
                        .SetValue(typedSched, new DateOnly(2026, 4, 1));
                    onSchedConfirmed(typedSched);
                    Assert.AreEqual(1, ws.Model.Schedules.Count, "Confirming restored ScheduleEditorWindow must commit the schedule!");
                    Assert.AreEqual("Loyer Mensuel", ws.Model.Schedules[0].Terms.Label);
                }
                finally { schedWin.Close(); }

                // 3. Notes restoration: restores unsaved text without touching disk
                var notesState = new ModalDraftState(ModalDraftState.NotesKind, null, new Dictionary<string, string?>
                {
                    ["body"] = "Draft secret note"
                });
                var notesWin = main.CreateRestoredModal(notesState, out _);
                Assert.IsInstanceOfType<NotesWindow>(notesWin);
                try
                {
                    Assert.AreEqual("Draft secret note", ((NotesWindow)notesWin).Body.Text);
                    Assert.IsFalse(File.Exists(notesPath), "Restoring NotesWindow must NOT write plaintext to disk.");
                }
                finally
                {
                    ((ILockClosable)notesWin).ForceCloseForLock();
                }

                // 4. Stale/deleted conversion target returns null (prevents silent duplicate transfer!)
                var staleConv = new ModalDraftState(ModalDraftState.TransferKind, null, new Dictionary<string, string?>
                {
                    ["conversionId"] = Guid.NewGuid().ToString("D"),
                    ["conversionAccountId"] = acc1.Id.ToString("D"),
                    ["conversionRevision"] = "1"
                });
                var staleWin = main.CreateRestoredModal(staleConv, out _);
                Assert.IsNull(staleWin, "Conversion restore for missing/deleted transaction must abort instead of creating a duplicate transfer!");
            }
            finally { ForceCloseMain(main); }
        });
    }

    // =========================================================================
    // AUD-015: Busy secondary windows & search snapshot cleared on lock
    // =========================================================================

    [TestMethod]
    public void Aud015_LockNowAsync_ForceClosesBusySecondaryWindowsAndClearsSearchCache()
    {
        WpfTestHarness.RunOnStaAsync(async () =>
        {
            var dir = WpfTestHarness.CreateIsolatedTestDir("aud015-busy", out _);
            var path = CreateProtectedFile(dir, "lock-busy.moneta", out _, out _, out _);
            var bakDir = Path.Combine(dir, "bak");
            Directory.CreateDirectory(bakDir);

            using var ws = new DocumentWorkspace();
            ws.OpenProtected(path, SyntheticPass);
            using var temps = new AttachmentTempManager(Path.Combine(dir, "temps"));

            var main = new MainWindow(new BackupLibrary(), () => new BackupPolicy { DirectoryPath = bakDir },
                workspace: ws, persistWindowPreferences: false, attachmentTemps: temps)
            { ShowInTaskbar = false, Left = -20000, Top = -20000 };
            try
            {
                main.Show();
                // Open LedgerSearchWindow through MainWindow so _searchWindow/_searchSnapshot/_searchPath are populated
                var openSearch = typeof(MainWindow).GetMethod("OpenRegisterSearch", BindingFlags.Instance | BindingFlags.NonPublic)!;
                openSearch.Invoke(main, [false, false]);

                // Open ScheduleWindow marked _busy = true (would normally cancel Closing!)
                var schedWin = new ScheduleWindow(ws.Model!, () => Task.FromResult(true))
                { Owner = main, ShowInTaskbar = false, Left = -20000, Top = -20000 };
                schedWin.Show();
                typeof(ScheduleWindow).GetField("_busy", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(schedWin, true);

                // Open BankImportWindow with active _work CancellationTokenSource (would normally cancel Closing!)
                var importWin = new BankImportWindow(ws, Moneta.Core.Imports.BankImportFormat.Csv)
                { Owner = main, ShowInTaskbar = false, Left = -20000, Top = -20000 };
                importWin.Show();
                using var fakeWork = new CancellationTokenSource();
                typeof(BankImportWindow).GetField("_work", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(importWin, fakeWork);

                WpfTestHarness.PumpDispatcher();

                await main.LockNowAsync(LockReason.Inactivity);
                WpfTestHarness.PumpDispatcher();

                Assert.IsTrue(ws.IsLocked);
                Assert.IsFalse(schedWin.IsVisible, "Busy ScheduleWindow must be force-closed on lock!");
                Assert.IsFalse(importWin.IsVisible, "Busy BankImportWindow must be force-closed on lock!");
                Assert.IsTrue(fakeWork.IsCancellationRequested, "In-flight BankImport work must be cancelled on lock!");
                Assert.IsNull(typeof(MainWindow).GetField("_searchWindow", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(main));
                Assert.IsNull(typeof(MainWindow).GetField("_searchSnapshot", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(main),
                    "_searchSnapshot must be cleared on lock to release sensitive FinancialDocument!");
                Assert.IsNull(typeof(MainWindow).GetField("_searchPath", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(main));
            }
            finally { ForceCloseMain(main); }
        });
    }

    // =========================================================================
    // AUD-017: Centralized disclosure warning blocks export when declined
    // =========================================================================

    [TestMethod]
    public void Aud017_ExportPreviewAndHistoricalValuation_GateProtectedDisclosures()
    {
        WpfTestHarness.RunOnSta(() =>
        {
            var dir = WpfTestHarness.CreateIsolatedTestDir("aud017", out _);
            var protectedPath = CreateProtectedFile(dir, "prot.moneta", out _, out _, out _);
            var plainPath = Path.Combine(dir, "plain.moneta");
            var plainAcc = new Account(Guid.NewGuid(), "Plain", Eur, 100m);
            MonetaFile.Create(plainPath, FinancialDocument.New("Plain") with { Accounts = [plainAcc], SelectedAccountId = plainAcc.Id }).Dispose();

            using var protWs = new DocumentWorkspace();
            protWs.OpenProtected(protectedPath, SyntheticPass);
            using var plainWs = new DocumentWorkspace();
            plainWs.Open(plainPath);

            var content = new PrintableContent("Protected Report", "Context", L.Culture,
                [new PrintableSection("Section", ["Col1"], [1], [new[] { "Secret 1000 EUR" }])]);

            // 1. Protected ExportPreviewWindow: every destination (PDF, CSV, Excel, Printing) prompts & respects Cancel/Confirm
            var protPreview = new ExportPreviewWindow(content, exportTable: true, disclosureWarning: protWs.DisclosureWarning);
            var promptedDestinations = new List<string>();
            foreach (var dest in new[] { Disclosure.Pdf, Disclosure.Csv, Disclosure.Excel, Disclosure.Printing })
            {
                var declined = protPreview.ConfirmDisclosure(dest, (_, warning, _) =>
                {
                    promptedDestinations.Add(warning);
                    return DialogChoice.Cancel;
                });
                Assert.IsFalse(declined, $"Protected export for {dest} must be blocked when user declines disclosure!");

                var confirmed = protPreview.ConfirmDisclosure(dest, (_, _, _) => DialogChoice.Confirm);
                Assert.IsTrue(confirmed, $"Protected export for {dest} must proceed when user confirms disclosure!");
            }
            Assert.AreEqual(4, promptedDestinations.Count);
            Assert.IsTrue(promptedDestinations.All(w => !string.IsNullOrWhiteSpace(w)));

            // 2. Plain ExportPreviewWindow: proceeds without blocking prompt
            var plainPreview = new ExportPreviewWindow(content, exportTable: true, disclosureWarning: plainWs.DisclosureWarning);
            var plainPrompted = false;
            Assert.IsTrue(plainPreview.ConfirmDisclosure(Disclosure.Pdf, (_, _, _) => { plainPrompted = true; return DialogChoice.Cancel; }));
            Assert.IsFalse(plainPrompted, "Unprotected document should not trigger protected disclosure warning.");

            // 3. HistoricalValuationWindow (.fxproof.json): gated by centralized disclosureWarning
            var histEngine = new HistoricalValuation(new HistoricalRateResolver(new EmptyRateCache(), []));
            var histWin = new HistoricalValuationWindow(histEngine, [Eur], RateProvider.Nbrb,
                disclosureWarning: protWs.DisclosureWarning);
            var histPrompted = false;
            Assert.IsFalse(histWin.ConfirmDisclosure(Disclosure.Report, (_, warning, _) =>
            {
                histPrompted = !string.IsNullOrWhiteSpace(warning);
                return DialogChoice.Cancel;
            }), "Protected .fxproof.json export must be blocked when disclosure is declined!");
            Assert.IsTrue(histPrompted);
            Assert.IsTrue(histWin.ConfirmDisclosure(Disclosure.Report, (_, _, _) => DialogChoice.Confirm));
        });
    }

    // =========================================================================
    // AUD-046: Manual backup request is queued when another backup is running
    // =========================================================================

    [TestMethod]
    public void Aud046_ManualBackup_QueuedAndExecutedWhenAnotherBackupIsRunning()
    {
        WpfTestHarness.RunOnStaAsync(async () =>
        {
            var dir = WpfTestHarness.CreateIsolatedTestDir("aud046-queue", out _);
            var plainPath = Path.Combine(dir, "queue.moneta");
            var bakDir = Path.Combine(dir, "bak");
            Directory.CreateDirectory(bakDir);
            var acc = new Account(Guid.NewGuid(), "Main", Eur, 100m);
            var doc = FinancialDocument.New("Backup Queue") with { Accounts = [acc], SelectedAccountId = acc.Id };
            MonetaFile.Create(plainPath, doc).Dispose();

            var lib = new BackupLibrary();
            var policy = new BackupPolicy { Enabled = true, AfterSave = true, Daily = true, DirectoryPath = bakDir, VersionsToKeep = 5 };
            using var ws = new DocumentWorkspace();
            ws.Open(plainPath);
            using var temps = new AttachmentTempManager(Path.Combine(dir, "temps"));

            var main = new MainWindow(lib, () => policy, workspace: ws, persistWindowPreferences: false, attachmentTemps: temps)
            { ShowInTaskbar = false, Left = -20000, Top = -20000 };
            try
            {
                main.Show();
                WpfTestHarness.PumpDispatcher();

                // Kick off an AfterSave backup and IMMEDIATELY request a Manual backup while the first is in flight
                var first = main.RequestBackup(BackupKind.AfterSave);
                var manual = main.RequestBackup(BackupKind.Manual);
                Assert.IsNotNull(manual, "Manual backup must be queued (return awaitable Task) instead of returning null when another backup is running!");

                if (first is not null) await first;
                await manual;

                var history = lib.History(policy, doc.Id);
                Assert.IsTrue(history.Any(h => h.Version?.Kind == BackupKind.Manual),
                    "Queued manual backup must execute after the running backup finishes!");
            }
            finally { ForceCloseMain(main); }
        });
    }

    // =========================================================================
    // AUD-034: Password reveal TextBoxes must disable Undo buffer
    // =========================================================================

    [TestMethod]
    public void Aud034_PasswordRevealTextBoxes_DisableUndoHistory()
    {
        WpfTestHarness.RunOnSta(() =>
        {
            _ = WpfTestHarness.CreateIsolatedTestDir("aud034-ui", out _);
            var pwdDialog = new PasswordDialog(PasswordDialogMode.Change);
            Assert.IsFalse(pwdDialog.CurrentRevealBox.IsUndoEnabled, "CurrentRevealBox must set IsUndoEnabled=False.");
            Assert.IsFalse(pwdDialog.PasswordRevealBox.IsUndoEnabled, "PasswordRevealBox must set IsUndoEnabled=False.");
            Assert.IsFalse(pwdDialog.ConfirmRevealBox.IsUndoEnabled, "ConfirmRevealBox must set IsUndoEnabled=False.");

            var newDocDialog = new NewDocumentWindow();
            Assert.IsFalse(newDocDialog.PasswordRevealBox.IsUndoEnabled, "NewDocumentWindow.PasswordRevealBox must set IsUndoEnabled=False.");
            Assert.IsFalse(newDocDialog.ConfirmRevealBox.IsUndoEnabled, "NewDocumentWindow.ConfirmRevealBox must set IsUndoEnabled=False.");
        });
    }

    private static void ForceCloseMain(MainWindow main)
    {
        var allowClose = typeof(MainWindow).GetField("_allowClose", BindingFlags.Instance | BindingFlags.NonPublic)!;
        allowClose.SetValue(main, true);
        if (main.IsLoaded) main.Close();
        WpfTestHarness.PumpDispatcher();
    }

    // =========================================================================
    // Visual Verification: render modified dialogs in Light & Dark themes
    // =========================================================================

    [TestMethod]
    public void VisualAudit_RenderModifiedWindows_LightAndDark_CleanLayout()
    {
        WpfTestHarness.RunOnStaAsync(async () =>
        {
            var captureDir = Environment.GetEnvironmentVariable("MONETA_M51_CAPTURE_DIR");
            if (!string.IsNullOrWhiteSpace(captureDir))
                Directory.CreateDirectory(captureDir);

            var dir = WpfTestHarness.CreateIsolatedTestDir("visual-audit", out _);
            var path = CreateProtectedFile(dir, "visual.moneta", out _, out _, out _);
            var bakDir = Path.Combine(dir, "bak");
            Directory.CreateDirectory(bakDir);

            try
            {
                foreach (var theme in new[] { "Light", "Dark" })
                {
                    WpfTestHarness.SetTheme(theme);
                    L.SetLocale(theme == "Light" ? L.French : "en-US", theme == "Light" ? L.French : "en-US");

                    // 1. PasswordDialog (Change mode with reveal toggled on)
                    var pwd = new PasswordDialog(PasswordDialogMode.Change) { ShowInTaskbar = false, Left = -20000, Top = -20000 };
                    try
                    {
                        pwd.Show();
                        pwd.CurrentBox.Password = "SyntheticCurrent123!";
                        pwd.PasswordBox.Password = "SyntheticNewPassphrase2026!";
                        pwd.ConfirmBox.Password = "SyntheticNewPassphrase2026!";
                        pwd.RevealBtn.IsChecked = true;
                        WpfTestHarness.PumpDispatcher();
                        Assert.IsTrue(pwd.ActualWidth > 300 && pwd.ActualHeight > 200);
                        SaveShot(pwd, captureDir, $"PasswordDialog_Change_{theme}.png");
                    }
                    finally { pwd.Close(); }

                    // 2. NewDocumentWindow (Protected mode expanded)
                    var newDoc = new NewDocumentWindow { ShowInTaskbar = false, Left = -20000, Top = -20000 };
                    try
                    {
                        newDoc.Show();
                        newDoc.DocumentName.Text = "Dossier Synthétique 2026";
                        newDoc.ModeProtected.IsChecked = true;
                        newDoc.PasswordBox.Password = "SyntheticPassphrase2026!";
                        newDoc.ConfirmBox.Password = "SyntheticPassphrase2026!";
                        WpfTestHarness.PumpDispatcher();
                        Assert.IsTrue(newDoc.ActualWidth > 400 && newDoc.ActualHeight > 300);
                        SaveShot(newDoc, captureDir, $"NewDocumentWindow_Protected_{theme}.png");
                    }
                    finally { newDoc.ClearSensitiveState(); newDoc.Close(); }

                    // 3. ExportPreviewWindow (Protected table preview)
                    using var ws = new DocumentWorkspace();
                    ws.OpenProtected(path, SyntheticPass);
                    var content = new PrintableContent("Synthèse Protégée", "Compte Courant · EUR", L.Culture,
                        [new PrintableSection("Opérations", ["Date", "Libellé", "Montant"], [1, 2, 1],
                            [new[] { "01/03/2026", "Loyer synthétique", "-850,00 EUR" },
                             new[] { "05/03/2026", "Salaire synthétique", "2 400,00 EUR" }])]);
                    var preview = new ExportPreviewWindow(content, exportTable: true, disclosureWarning: ws.DisclosureWarning)
                    { ShowInTaskbar = false, Left = -20000, Top = -20000 };
                    try
                    {
                        preview.Show();
                        await Task.Delay(250);
                        WpfTestHarness.PumpDispatcher();
                        Assert.IsTrue(preview.ActualWidth > 600 && preview.ActualHeight > 400);
                        SaveShot(preview, captureDir, $"ExportPreviewWindow_{theme}.png");
                    }
                    finally { ((ILockClosable)preview).ForceCloseForLock(); }

                    // 4. BankImportWindow showing protected-preferences notice
                    var bankWin = new BankImportWindow(ws, Moneta.Core.Imports.BankImportFormat.Csv)
                    { ShowInTaskbar = false, Left = -20000, Top = -20000 };
                    try
                    {
                        bankWin.Show();
                        bankWin.ProfileName.Text = "Profil Banque Synthétique";
                        bankWin.SaveProfile(Guid.NewGuid());
                        WpfTestHarness.PumpDispatcher();
                        Assert.IsTrue(bankWin.ActualWidth > 500 && bankWin.ActualHeight > 400);
                        SaveShot(bankWin, captureDir, $"BankImportWindow_ProtectedNotice_{theme}.png");
                    }
                    finally { ((ILockClosable)bankWin).ForceCloseForLock(); }

                    // 5. MainWindow in Locked state
                    using var temps = new AttachmentTempManager(Path.Combine(dir, "temps-" + theme));
                    var main = new MainWindow(new BackupLibrary(), () => new BackupPolicy { DirectoryPath = bakDir },
                        workspace: ws, persistWindowPreferences: false, attachmentTemps: temps)
                    { ShowInTaskbar = false, Left = -20000, Top = -20000, Width = 1120, Height = 700 };
                    try
                    {
                        main.Show();
                        WpfTestHarness.PumpDispatcher();
                        await main.LockNowAsync(LockReason.Manual);
                        WpfTestHarness.PumpDispatcher();
                        Assert.AreEqual(Visibility.Visible, main.LockedOverlay.Visibility);
                        SaveShot(main, captureDir, $"MainWindow_Locked_{theme}.png");
                    }
                    finally { ForceCloseMain(main); }
                }
            }
            finally
            {
                WpfTestHarness.SetTheme("Light");
                L.SetLocale(L.French, L.French);
            }
        }, timeoutSeconds: 45);
    }

    private static void SaveShot(Window window, string? captureDir, string fileName)
    {
        if (string.IsNullOrWhiteSpace(captureDir)) return;
        window.UpdateLayout();
        var root = window.Content as FrameworkElement ?? window;
        var w = Math.Max(1, (int)Math.Ceiling(root.ActualWidth));
        var h = Math.Max(1, (int)Math.Ceiling(root.ActualHeight));
        var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            var bg = window.Background ?? Brushes.White;
            dc.DrawRectangle(bg, null, new Rect(0, 0, w, h));
            dc.DrawRectangle(new VisualBrush(root), null, new Rect(0, 0, w, h));
        }
        rtb.Render(dv);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(rtb));
        using var fs = File.Create(Path.Combine(captureDir, fileName));
        encoder.Save(fs);
    }

    private sealed class EmptyRateCache : IHistoricalRateCache
    {
        public OfficialRateSet? FindForRequestedDate(RateProvider provider, DateOnly date, CancellationToken cancellationToken = default) => null;
        public void Store(RateDownload download, CancellationToken cancellationToken = default) { }
    }
}
