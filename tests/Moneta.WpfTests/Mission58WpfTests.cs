using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moneta.App;
using Moneta.Core;
using Moneta.Infrastructure.Storage;

namespace Moneta.WpfTests;

[TestClass]
public sealed class Mission58WpfTests
{
    private static void ApplyTheme(string theme)
    {
        var dicts = Application.Current.Resources.MergedDictionaries;
        for (var i = dicts.Count - 1; i >= 0; i--)
        {
            var src = dicts[i].Source?.OriginalString ?? string.Empty;
            if (src.EndsWith("/Themes/Light.xaml", StringComparison.OrdinalIgnoreCase) ||
                src.EndsWith("/Themes/Dark.xaml", StringComparison.OrdinalIgnoreCase))
                dicts.RemoveAt(i);
        }
        if (!dicts.Any(d => (d.Source?.OriginalString ?? string.Empty).EndsWith("/Themes/Controls.xaml", StringComparison.OrdinalIgnoreCase)))
        {
            dicts.Insert(0, new ResourceDictionary
            {
                Source = new Uri("/Moneta.App;component/Themes/Controls.xaml", UriKind.Relative)
            });
        }
        dicts.Add(new ResourceDictionary
        {
            Source = new Uri($"/Moneta.App;component/Themes/{theme}.xaml", UriKind.Relative)
        });
    }

    private static void CaptureIfRequested(Window window, string fileName)
    {
        var dir = Environment.GetEnvironmentVariable("MONETA_M58_CAPTURE_DIR");
        if (string.IsNullOrWhiteSpace(dir)) return;
        Directory.CreateDirectory(dir);
        window.UpdateLayout();
        WpfTestHarness.PumpDispatcher();
        var width = (int)Math.Ceiling(window.ActualWidth);
        var height = (int)Math.Ceiling(window.ActualHeight);
        if (width <= 0 || height <= 0) return;
        var rtb = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(window);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(rtb));
        using var fs = File.Create(Path.Combine(dir, fileName));
        encoder.Save(fs);
    }

    [TestMethod]
    public void MigrationDialog_ReadyAndBlockedFallback_AndHonestStepProgress_InFrAndEnLightAndDark()
    {
        WpfTestHarness.RunOnSta(() =>
        {
            var prevLang = L.Culture.Name;
            var prevFmt = L.RegionalFormat;
            try
            {
                var dir = WpfTestHarness.CreateIsolatedTestDir("M58MigDlg", out _);
                var longPath = Path.Combine(dir, "DossierFinancierTresLongPourTesterTroncatureEtInfoBulle", "PatrimoineFamilial_2026_v14.moneta");
                var policy = new BackupPolicy { DirectoryPath = Path.Combine(dir, "SauvegardesLocales") };

                var readyAssessment = new MigrationAssessment(
                    longPath, MonetaFormat.Sqlite, 14, 15,
                    NeedsMigration: true, CanMigrateInPlace: true, CanFallbackToCopy: true,
                    RequiresRecoveryFirst: false, Recovery: null,
                    12 * 1024 * 1024, 500 * 1024 * 1024, 12 * 1024 * 1024, 500 * 1024 * 1024,
                    null, "All preconditions verified.");

                var blockedAssessment = readyAssessment with
                {
                    CanMigrateInPlace = false,
                    BlockingReason = L.Get("Migration.BlockedReadOnly"),
                    TechnicalDetails = "Target file has ReadOnly attribute."
                };

                foreach (var (lang, tag) in new[] { (L.French, "fr"), (L.English, "en") })
                {
                    L.SetLocale(lang, lang);
                    foreach (var theme in new[] { "Light", "Dark" })
                    {
                        ApplyTheme(theme);

                        var dlg = new MigrationDialog(readyAssessment, policy);
                        dlg.Show();
                        try
                        {
                            Assert.AreEqual(Visibility.Visible, dlg.InPlaceButton.Visibility);
                            Assert.AreEqual(Visibility.Visible, dlg.CopyButton.Visibility);
                            Assert.AreEqual(Visibility.Collapsed, dlg.BlockedBanner.Visibility);
                            Assert.AreEqual(longPath, dlg.TargetPathText.Text);
                            CaptureIfRequested(dlg, $"migration-ready-{tag}-{theme.ToLowerInvariant()}.png");

                            dlg.SetRunningStepForDisplay(MigrationStep.CreateAndVerifyPreMigrationBackup);
                            Assert.AreEqual(Visibility.Visible, dlg.ProgressPanel.Visibility);
                            Assert.IsTrue(dlg.ProgressIndicator.IsIndeterminate, "Progress must be honest indeterminate, never fake percentage.");
                            Assert.IsFalse(dlg.ProgressStepText.Text.Contains('%'));
                        }
                        finally { dlg.Close(); }

                        var blocked = new MigrationDialog(blockedAssessment with { BlockingReason = L.Get("Migration.BlockedReadOnly") }, policy);
                        blocked.Show();
                        try
                        {
                            Assert.AreEqual(Visibility.Collapsed, blocked.InPlaceButton.Visibility);
                            Assert.AreEqual(Visibility.Visible, blocked.BlockedBanner.Visibility);
                            Assert.AreEqual(Visibility.Visible, blocked.CopyButton.Visibility);
                            CaptureIfRequested(blocked, $"migration-blocked-{tag}-{theme.ToLowerInvariant()}.png");
                        }
                        finally { blocked.Close(); }
                    }
                }
            }
            finally
            {
                ApplyTheme("Light");
                L.SetLocale(prevLang, prevFmt);
            }
        });
    }

    [TestMethod]
    public void RecoveryDialog_InterruptedAndAmbiguousStates_ConservativeDefaultsAndVisuals()
    {
        WpfTestHarness.RunOnSta(() =>
        {
            var prevLang = L.Culture.Name;
            var prevFmt = L.RegionalFormat;
            try
            {
                var dir = WpfTestHarness.CreateIsolatedTestDir("M58RecDlg", out _);
                var target = Path.Combine(dir, "MonPatrimoine.moneta");
                var journalPath = MigrationRecovery.JournalPathFor(target);
                var journal = new MigrationJournal(1, Guid.NewGuid(), false, 14, 15, "MonPatrimoine.moneta",
                    new DateTimeOffset(2026, 7, 1, 9, 30, 0, TimeSpan.Zero), MigrationJournalPhase.SwapCompleted,
                    new string('A', 64), 368640, PreMigrationBackupPath: Path.Combine(dir, "pre-migration", "dossier.moneta"),
                    PreMigrationBackupSha256: new string('A', 64), TempMigratedFileName: ".MonPatrimoine.tmp",
                    TempMigratedSha256: new string('B', 64), TempMigratedLength: 372736, BackupSwapFileName: ".MonPatrimoine.bak");

                var artifacts = new[]
                {
                    new RecoveryFileArtifact("Target", target, true, 372736, new string('B', 64), true, MonetaFormat.Sqlite, 15, "SQLite (v15) · SHA-256 OK"),
                    new RecoveryFileArtifact("SwapBackup", Path.Combine(dir, ".MonPatrimoine.bak"), true, 368640, new string('A', 64), true, MonetaFormat.Sqlite, 14, "SQLite (v14) · SHA-256 OK"),
                    new RecoveryFileArtifact("PreMigrationBackup", Path.Combine(dir, "pre-migration", "dossier.moneta"), true, 368640, new string('A', 64), true, MonetaFormat.Sqlite, 14, "SQLite (v14) · SHA-256 OK")
                };

                foreach (var (lang, tag) in new[] { (L.French, "fr"), (L.English, "en") })
                {
                    L.SetLocale(lang, lang);
                    var afterSwapReport = new RecoveryReport(
                        target, journalPath, RecoveryStatus.FinalizableAfterSwap, journal, artifacts,
                        RecoveryActionKind.FinalizeMigratedFile,
                        [RecoveryActionKind.FinalizeMigratedFile, RecoveryActionKind.RollbackToOriginal, RecoveryActionKind.PreserveAllForManualInspection],
                        L.Get("Recovery.AfterSwapHeadline"), L.Get("Recovery.AfterSwapExplanation"), L.Get("Recovery.AfterSwapRisk"),
                        $"Target: {target}\nPhase: SwapCompleted");

                    var ambiguousReport = new RecoveryReport(
                        target, journalPath, RecoveryStatus.Ambiguous, null, artifacts[..2],
                        RecoveryActionKind.PreserveAllForManualInspection,
                        [RecoveryActionKind.PreserveAllForManualInspection, RecoveryActionKind.CopyArtifactToNewFile],
                        L.Get("Recovery.AmbiguousHeadline"), L.Get("Recovery.AmbiguousExplanation"), L.Get("Recovery.AmbiguousRisk"),
                        $"Target: {target}\nStatus: Ambiguous");

                    foreach (var theme in new[] { "Light", "Dark" })
                    {
                        ApplyTheme(theme);

                        var dlg = new RecoveryDialog(afterSwapReport);
                        dlg.Show();
                        try
                        {
                            Assert.AreEqual(3, dlg.FilesGrid.Items.Count);
                            Assert.AreEqual(3, dlg.ActionsHost.Children.Count);
                            CaptureIfRequested(dlg, $"recovery-afterswap-{tag}-{theme.ToLowerInvariant()}.png");
                        }
                        finally { dlg.Close(); }

                        var amb = new RecoveryDialog(ambiguousReport);
                        amb.Show();
                        try
                        {
                            Assert.AreEqual(2, amb.ActionsHost.Children.Count);
                            var firstRadio = (RadioButton)amb.ActionsHost.Children[0];
                            Assert.AreEqual(true, firstRadio.IsChecked);
                            Assert.AreEqual(RecoveryActionKind.PreserveAllForManualInspection, firstRadio.Tag);
                            CaptureIfRequested(amb, $"recovery-ambiguous-{tag}-{theme.ToLowerInvariant()}.png");
                        }
                        finally { amb.Close(); }
                    }
                }
            }
            finally
            {
                ApplyTheme("Light");
                L.SetLocale(prevLang, prevFmt);
            }
        });
    }

    [TestMethod]
    public void BackupHistoryWindow_PreMigrationTab_ShowsRetentionAndGatesExplicitDeletion()
    {
        WpfTestHarness.RunOnSta(() =>
        {
            var prevLang = L.Culture.Name;
            var prevFmt = L.RegionalFormat;
            try
            {
                var dir = WpfTestHarness.CreateIsolatedTestDir("M58BkHist", out _);
                var policy = new BackupPolicy { DirectoryPath = Path.Combine(dir, "bk") };
                var famId = Guid.NewGuid();
                var migId1 = Guid.NewGuid();
                var migId2 = Guid.NewGuid();
                var now = new DateTimeOffset(2026, 8, 15, 10, 0, 0, TimeSpan.Zero);

                foreach (var (lang, tag) in new[] { (L.French, "fr"), (L.English, "en") })
                {
                    L.SetLocale(lang, lang);
                    var waiting = new PreMigrationBackupEntry(
                        migId1,
                        new PreMigrationMetadata(1, migId1, famId.ToString("N"), false, 14, 15, now.AddDays(-10), true, new string('A', 64), 368640, PreMigrationBackupRole.PreMigration, "dossier.moneta", famId, famId),
                        Path.Combine(dir, "pm1"), Path.Combine(dir, "pm1", "dossier.moneta"),
                        PreMigrationIntegrityStatus.Verified,
                        new PreMigrationRetentionStatus(now.AddDays(-10), now.AddDays(20), TimeSpan.FromDays(10), TimeSpan.FromDays(20), false, true, Path.Combine(dir, "v15.moneta"), now, false),
                        L.Format("PreMigration.StatusWaitingAge", 20));

                    var eligible = new PreMigrationBackupEntry(
                        migId2,
                        new PreMigrationMetadata(1, migId2, famId.ToString("N"), false, 13, 15, now.AddDays(-45), true, new string('B', 64), 320000, PreMigrationBackupRole.PreMigration, "dossier.moneta", famId, famId),
                        Path.Combine(dir, "pm2"), Path.Combine(dir, "pm2", "dossier.moneta"),
                        PreMigrationIntegrityStatus.Verified,
                        new PreMigrationRetentionStatus(now.AddDays(-45), now.AddDays(-15), TimeSpan.FromDays(45), TimeSpan.Zero, true, true, Path.Combine(dir, "v15.moneta"), now, true),
                        L.Get("PreMigration.StatusEligible"));

                    foreach (var theme in new[] { "Light", "Dark" })
                    {
                        ApplyTheme(theme);
                        var win = new BackupHistoryWindow(
                            new BackupLibrary(), policy, famId, L.Get("PreMigration.SectionTitle"),
                            () => null, () => { }, () => L.Get("PreMigration.SectionTitle"),
                            loadPreMigration: _ => [waiting, eligible],
                            deletePreMigration: (_, _, _) => { });
                        win.Show();
                        try
                        {
                            WpfTestHarness.PumpDispatcher();
                            // Switch to Pre-migration backups tab.
                            win.HistoryTabs.SelectedItem = win.PreMigrationTab;
                            WpfTestHarness.PumpDispatcher();
                            Assert.AreEqual(2, win.PreMigrationVersions.Items.Count);
                            win.PreMigrationVersions.SelectedIndex = 0;
                            WpfTestHarness.PumpDispatcher();
                            Assert.AreEqual(Visibility.Visible, win.DeletePreMigration.Visibility);
                            Assert.IsFalse(win.DeletePreMigration.IsEnabled, "Delete must be disabled while < 30 days.");
                            win.PreMigrationVersions.SelectedIndex = 1;
                            WpfTestHarness.PumpDispatcher();
                            Assert.IsTrue(win.DeletePreMigration.IsEnabled, "Delete must be enabled when >= 30 days + verified v15 backup.");
                            CaptureIfRequested(win, $"backup-history-premig-{tag}-{theme.ToLowerInvariant()}.png");
                        }
                        finally { win.Close(); }
                    }
                }
            }
            finally
            {
                ApplyTheme("Light");
                L.SetLocale(prevLang, prevFmt);
            }
        });
    }

    [TestMethod]
    public void TransferWindow_DeclaredRateDisplayAndModalDraftRoundTrip()
    {
        WpfTestHarness.RunOnSta(() =>
        {
            var prevLang = L.Culture.Name;
            var prevFmt = L.RegionalFormat;
            try
            {
                L.SetLocale(L.French, L.French);
                using var ws = new DocumentWorkspace();
                ws.New("M58 FX UI");
                var m = ws.Model!;
                var eur = m.AddAccount("EUR", WpfTestHarness.Eur, null, 1000m, null);
                var byn = m.AddAccount("BYN", m.CurrencyRegistry.Get("BYN"), null, 100m, null);
                var details = m.CreateTransfer(new TransferDraft(
                    eur.Account.Id, byn.Account.Id, new DateOnly(2026, 6, 15), 33.33m, 36.25m,
                    "Virement", "", new DateOnly(2026, 6, 15), "Taux manuel", DeclaredRate: 1.0875m));

                var win = new TransferWindow(m, details);
                win.Show();
                try
                {
                    WpfTestHarness.PumpDispatcher();
                    StringAssert.Contains(win.RateDescription.Text, "1,0875");
                    StringAssert.Contains(win.RateDescription.Text, "0,003625");
                    var state = win.CaptureDraftState();
                    Assert.IsNotNull(state);
                    Assert.AreEqual("1.0875", state.Fields["declaredRate"]);
                }
                finally { win.Close(); }
            }
            finally
            {
                L.SetLocale(prevLang, prevFmt);
            }
        });
    }
}
