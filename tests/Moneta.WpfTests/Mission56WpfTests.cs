using System.IO;
using System.Reflection;
using System.Windows;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moneta.App;
using Moneta.Core;
using Moneta.Infrastructure.Storage;
using Moneta.Updates;

namespace Moneta.WpfTests;

/// <summary>
/// Mission 56 WPF STA integration tests covering the full update-close flow
/// (MainWindow.OnClosing with _pendingUpdate -> ConfirmReplacement -> StartUpdateHost -> AuthorizeUpdate)
/// across Save / Discard / Cancel, plain &amp; protected documents, pending attachments, and save failures.
/// Note: uses internal test seams on MainWindow instead of live HTTP redirects; full interactive
/// OS-level execution with ZoneId=3 remains a separate interactive VM qualification step.
/// </summary>
[TestClass]
public sealed class Mission56WpfTests
{
    private const string SynthPassword = "M56!Wpf-Update-Password#2026";
    private static readonly FieldInfo PendingUpdateField =
        typeof(MainWindow).GetField("_pendingUpdate", BindingFlags.Instance | BindingFlags.NonPublic)!;
    private static readonly FieldInfo AllowCloseField =
        typeof(MainWindow).GetField("_allowClose", BindingFlags.Instance | BindingFlags.NonPublic)!;
    private static readonly FieldInfo BusyField =
        typeof(MainWindow).GetField("_busy", BindingFlags.Instance | BindingFlags.NonPublic)!;

    private static void SetPendingUpdate(MainWindow window, UpdateStage stage) =>
        PendingUpdateField.SetValue(window, stage);

    private static bool GetAllowClose(MainWindow window) =>
        (bool)AllowCloseField.GetValue(window)!;

    private static async Task WaitUntilAsync(Func<bool> condition, int timeoutMs = 5000)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (!condition() && Environment.TickCount64 < deadline)
        {
            await Task.Delay(25);
            WpfTestHarness.PumpDispatcher();
        }
    }

    [TestMethod]
    public void UpdateCloseFlow_PlainDocument_CancelDoesNotCloseOrStartHelper()
    {
        WpfTestHarness.RunOnStaAsync(async () =>
        {
            var dir = WpfTestHarness.CreateIsolatedTestDir("M56PlainCancel", out _);
            var docPath = Path.Combine(dir, "plain.moneta");
            var stagingRoot = Path.Combine(dir, "stage");
            var stage = new UpdateStage(Guid.NewGuid(), stagingRoot);
            Directory.CreateDirectory(stage.Directory);

            using var ws = new DocumentWorkspace();
            ws.New("M56Cancel");
            var model = ws.Model!;
            model.AddAccount("Courant", WpfTestHarness.Eur, null, 1000m, null);
            model.SelectedAccount = model.Accounts[0];
            ws.Save(docPath);

            model.AddTransaction(new TransactionDraft(new(2026, 6, 1), 100m, TransactionDirection.Debit, "Unsaved"));
            Assert.IsTrue(ws.HasUnsavedChanges);

            var window = new MainWindow(new BackupLibrary(), () => new BackupPolicy { Enabled = false },
                workspace: ws, persistWindowPreferences: false);
            var helperStarted = false;
            var authorized = false;
            var promptCalls = 0;
            window.PendingChangesPromptForTests = () => { promptCalls++; return DialogChoice.Cancel; };
            window.StartUpdateHostForTests = _ => { helperStarted = true; return Task.FromResult(true); };
            window.AuthorizeUpdateForTests = _ => { authorized = true; return true; };

            try
            {
                window.Show();
                SetPendingUpdate(window, stage);
                window.Close();
                await Task.Delay(150);
                WpfTestHarness.PumpDispatcher();

                Assert.AreEqual(1, promptCalls);
                Assert.IsFalse(GetAllowClose(window), "Cancel must keep Moneta open.");
                Assert.IsFalse(helperStarted, "Cancel must never launch UpdateHost.");
                Assert.IsFalse(authorized, "Cancel must never authorize update.");
                Assert.IsTrue(ws.HasUnsavedChanges);
                Assert.IsFalse(Directory.Exists(stage.Directory), "Cancelled update stage must be cleaned.");
            }
            finally
            {
                AllowCloseField.SetValue(window, true);
                window.Close();
            }
        });
    }

    [TestMethod]
    public void UpdateCloseFlow_PlainDocument_DiscardClosesWithoutSavingAndAuthorizesUpdate()
    {
        WpfTestHarness.RunOnStaAsync(async () =>
        {
            var dir = WpfTestHarness.CreateIsolatedTestDir("M56PlainDiscard", out _);
            var docPath = Path.Combine(dir, "plain.moneta");
            var stagingRoot = Path.Combine(dir, "stage");
            var stage = new UpdateStage(Guid.NewGuid(), stagingRoot);
            Directory.CreateDirectory(stage.Directory);

            using var ws = new DocumentWorkspace();
            ws.New("M56Discard");
            var model = ws.Model!;
            model.AddAccount("Courant", WpfTestHarness.Eur, null, 1000m, null);
            model.SelectedAccount = model.Accounts[0];
            ws.Save(docPath);

            model.AddTransaction(new TransactionDraft(new(2026, 6, 1), 100m, TransactionDirection.Debit, "DiscardMe"));

            var window = new MainWindow(new BackupLibrary(), () => new BackupPolicy { Enabled = false },
                workspace: ws, persistWindowPreferences: false);
            var events = new List<string>();
            window.PendingChangesPromptForTests = () => { events.Add("prompt-no"); return DialogChoice.No; };
            window.StartUpdateHostForTests = _ => { events.Add("start-host"); return Task.FromResult(true); };
            window.AuthorizeUpdateForTests = _ => { events.Add("authorize"); return true; };

            window.Show();
            SetPendingUpdate(window, stage);
            window.Close();
            await WaitUntilAsync(() => GetAllowClose(window) && events.Contains("authorize"));

            CollectionAssert.AreEqual(new[] { "prompt-no", "start-host", "authorize" }, events);
            Assert.IsTrue(GetAllowClose(window));
            using var reopened = MonetaFile.Open(docPath);
            Assert.AreEqual(0, reopened.Snapshot.OperationCount, "Discarded draft must not be persisted.");
        });
    }

    [TestMethod]
    public void UpdateCloseFlow_PlainDocumentWithAttachment_SaveCommitsBeforeAuthorizingUpdate()
    {
        WpfTestHarness.RunOnStaAsync(async () =>
        {
            var dir = WpfTestHarness.CreateIsolatedTestDir("M56PlainSaveAtt", out _);
            var docPath = Path.Combine(dir, "plain-att.moneta");
            var stagingRoot = Path.Combine(dir, "stage");
            var stage = new UpdateStage(Guid.NewGuid(), stagingRoot);
            Directory.CreateDirectory(stage.Directory);

            using var ws = new DocumentWorkspace();
            ws.New("M56SaveAtt");
            var model = ws.Model!;
            model.AddAccount("Courant", WpfTestHarness.Eur, null, 1000m, null);
            model.SelectedAccount = model.Accounts[0];
            ws.Save(docPath);

            var tx = model.AddTransaction(new TransactionDraft(new(2026, 6, 2), 200m, TransactionDirection.Debit, "SavedBeforeUpdate"));
            ws.StageAttachmentAdd(tx.Id, "receipt.pdf", "%PDF-1.4 m56"u8.ToArray());

            var window = new MainWindow(new BackupLibrary(), () => new BackupPolicy { Enabled = false },
                workspace: ws, persistWindowPreferences: false);
            var events = new List<string>();
            window.PendingChangesPromptForTests = () => { events.Add("prompt-save"); return DialogChoice.Yes; };
            window.StartUpdateHostForTests = _ => { events.Add("start-host"); return Task.FromResult(true); };
            window.AuthorizeUpdateForTests = _ => { events.Add("authorize"); return true; };

            window.Show();
            SetPendingUpdate(window, stage);
            window.Close();
            await WaitUntilAsync(() => GetAllowClose(window) && events.Contains("authorize"));

            CollectionAssert.AreEqual(new[] { "prompt-save", "start-host", "authorize" }, events);
            using var reopened = MonetaFile.Open(docPath);
            Assert.AreEqual(1, reopened.Snapshot.OperationCount);
            Assert.AreEqual(1, reopened.ListAttachments(tx.Id).Count, "Staged attachment must be persisted before update.");
        });
    }

    [TestMethod]
    public void UpdateCloseFlow_ProtectedDocument_SavePersistsAndAuthorizesUpdate()
    {
        WpfTestHarness.RunOnStaAsync(async () =>
        {
            var dir = WpfTestHarness.CreateIsolatedTestDir("M56ProtSave", out _);
            var docPath = Path.Combine(dir, "prot.moneta");
            var stagingRoot = Path.Combine(dir, "stage");
            var stage = new UpdateStage(Guid.NewGuid(), stagingRoot);
            Directory.CreateDirectory(stage.Directory);

            using var ws = new DocumentWorkspace();
            ws.NewProtected("M56Prot", docPath, SynthPassword);
            var model = ws.Model!;
            model.AddAccount("Protégé", WpfTestHarness.Eur, null, 500m, null);
            model.SelectedAccount = model.Accounts[0];
            ws.Save();

            model.AddTransaction(new TransactionDraft(new(2026, 6, 3), 50m, TransactionDirection.Debit, "ProtectedEdit"));

            var window = new MainWindow(new BackupLibrary(), () => new BackupPolicy { Enabled = false },
                workspace: ws, persistWindowPreferences: false);
            var authorized = false;
            window.PendingChangesPromptForTests = () => DialogChoice.Yes;
            window.StartUpdateHostForTests = _ => Task.FromResult(true);
            window.AuthorizeUpdateForTests = _ => { authorized = true; return true; };

            window.Show();
            SetPendingUpdate(window, stage);
            window.Close();
            await WaitUntilAsync(() => GetAllowClose(window) && authorized);

            Assert.IsTrue(authorized);
            using var reopened = MonetaFile.OpenProtected(docPath, SynthPassword);
            Assert.AreEqual(1, reopened.Snapshot.OperationCount);
            Assert.AreEqual(450m, reopened.ReadPage(reopened.Snapshot.Accounts[0], 0, 10, []).AccountBalance);
        });
    }

    [TestMethod]
    public void UpdateCloseFlow_SaveFailure_BlocksCloseAndUpdate()
    {
        WpfTestHarness.RunOnStaAsync(async () =>
        {
            var dir = WpfTestHarness.CreateIsolatedTestDir("M56SaveFail", out _);
            var docPath = Path.Combine(dir, "locked.moneta");
            var stagingRoot = Path.Combine(dir, "stage");
            var stage = new UpdateStage(Guid.NewGuid(), stagingRoot);
            Directory.CreateDirectory(stage.Directory);

            using var ws = new DocumentWorkspace();
            ws.New("M56Fail");
            var model = ws.Model!;
            model.AddAccount("Courant", WpfTestHarness.Eur, null, 500m, null);
            model.SelectedAccount = model.Accounts[0];
            ws.Save(docPath);

            model.AddTransaction(new TransactionDraft(new(2026, 6, 4), 25m, TransactionDirection.Debit, "MustNotBeLost"));

            var window = new MainWindow(new BackupLibrary(), () => new BackupPolicy { Enabled = false },
                workspace: ws, persistWindowPreferences: false);
            var helperStarted = false;
            var saveErrorSeen = false;
            window.PendingChangesPromptForTests = () => DialogChoice.Yes;
            window.SaveErrorNotificationForTests = _ => saveErrorSeen = true;
            window.StartUpdateHostForTests = _ => { helperStarted = true; return Task.FromResult(true); };

            // Simulate an external SQLite schema conflict so SaveAsync deterministically fails with DocumentException.
            using (var external = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={docPath};Pooling=False"))
            {
                external.Open();
                using var cmd = external.CreateCommand();
                cmd.CommandText = "CREATE TRIGGER FailM56 BEFORE INSERT ON Transactions BEGIN SELECT RAISE(ABORT, 'simulated-write-failure'); END;";
                cmd.ExecuteNonQuery();
            }
            try
            {
                window.Show();
                SetPendingUpdate(window, stage);
                window.Close();
                await WaitUntilAsync(() => saveErrorSeen);
                await Task.Delay(100);
                WpfTestHarness.PumpDispatcher();

                Assert.IsTrue(saveErrorSeen, "Save failure must surface an error.");
                Assert.IsFalse(GetAllowClose(window), "Save failure must block closing.");
                Assert.IsFalse(helperStarted, "Save failure must block UpdateHost launch.");
                Assert.IsTrue(ws.HasUnsavedChanges, "Unsaved edit must remain in memory.");
            }
            finally
            {
                AllowCloseField.SetValue(window, true);
                window.Close();
            }
        });
    }

    [TestMethod]
    public void UpdateCloseFlow_WhileBusySaving_RefusesConcurrentUpdate()
    {
        WpfTestHarness.RunOnStaAsync(async () =>
        {
            var dir = WpfTestHarness.CreateIsolatedTestDir("M56Busy", out _);
            var stage = new UpdateStage(Guid.NewGuid(), Path.Combine(dir, "stage"));
            Directory.CreateDirectory(stage.Directory);

            using var ws = new DocumentWorkspace();
            ws.New("M56Busy");
            var window = new MainWindow(new BackupLibrary(), () => new BackupPolicy { Enabled = false },
                workspace: ws, persistWindowPreferences: false);
            var prompted = false;
            var helperStarted = false;
            window.PendingChangesPromptForTests = () => { prompted = true; return DialogChoice.Yes; };
            window.StartUpdateHostForTests = _ => { helperStarted = true; return Task.FromResult(true); };

            try
            {
                window.Show();
                BusyField.SetValue(window, true);
                SetPendingUpdate(window, stage);
                window.Close();
                await Task.Delay(100);
                WpfTestHarness.PumpDispatcher();

                Assert.IsFalse(prompted);
                Assert.IsFalse(helperStarted);
                Assert.IsFalse(GetAllowClose(window));
            }
            finally
            {
                BusyField.SetValue(window, false);
                AllowCloseField.SetValue(window, true);
                window.Close();
            }
        });
    }

    [TestMethod]
    public void UpdateCloseFlow_UnvalidatedQuickEntryRefused_BlocksCloseAndUpdate()
    {
        WpfTestHarness.RunOnStaAsync(async () =>
        {
            var dir = WpfTestHarness.CreateIsolatedTestDir("M56QuickRefuse", out _);
            var stage = new UpdateStage(Guid.NewGuid(), Path.Combine(dir, "stage"));
            Directory.CreateDirectory(stage.Directory);

            using var ws = new DocumentWorkspace();
            ws.New("M56Quick");
            var model = ws.Model!;
            model.AddAccount("Courant", WpfTestHarness.Eur, null, 500m, null);
            model.SelectedAccount = model.Accounts[0];

            var window = new MainWindow(new BackupLibrary(), () => new BackupPolicy { Enabled = false },
                workspace: ws, persistWindowPreferences: false);
            var quickPrompted = false;
            var helperStarted = false;
            window.UnvalidatedQuickEntryPromptForTests = () => { quickPrompted = true; return DialogChoice.No; };
            window.StartUpdateHostForTests = _ => { helperStarted = true; return Task.FromResult(true); };

            try
            {
                window.Show();
                WpfTestHarness.PumpDispatcher();
                var amountBox = window.QuickTransaction.FindName("EntryAmount") as System.Windows.Controls.TextBox;
                Assert.IsNotNull(amountBox, "QuickEntry EntryAmount must exist.");
                amountBox.Text = "42,50";
                Assert.IsTrue(window.QuickTransaction.HasUnvalidatedInput);

                SetPendingUpdate(window, stage);
                window.Close();
                await Task.Delay(150);
                WpfTestHarness.PumpDispatcher();

                Assert.IsTrue(quickPrompted);
                Assert.IsFalse(helperStarted);
                Assert.IsFalse(GetAllowClose(window));
                Assert.IsFalse(Directory.Exists(stage.Directory));
            }
            finally
            {
                AllowCloseField.SetValue(window, true);
                window.Close();
            }
        });
    }
}
