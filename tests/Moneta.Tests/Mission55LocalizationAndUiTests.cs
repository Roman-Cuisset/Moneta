using System.Globalization;
using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moneta.App;
using Moneta.Core;
using Moneta.Core.Presentation;
using Moneta.Infrastructure.Storage;
using Moneta.Localization;

namespace Moneta.Tests;

[TestClass]
public sealed class Mission55LocalizationAndUiTests
{
    private static readonly Currency Eur = new CurrencyRegistry().Get("EUR");

    [TestMethod]
    public void ValidateAllResources_15Languages_ExactParityAndPlaceholderIndices()
    {
        var issues = L.ValidateAllResources();
        Assert.AreEqual(0, issues.Count, string.Join(Environment.NewLine, issues));
        Assert.AreEqual(15, L.SupportedLanguages.Count);
        var refCount = L.ReadResourceCatalog(L.French).Count;
        Assert.IsTrue(refCount >= 3164, $"Expected at least 3164 keys, got {refCount}.");
        foreach (var lang in L.SupportedLanguages)
        {
            Assert.AreEqual(refCount, L.ReadResourceCatalog(lang.Code).Count, $"Key count mismatch for {lang.Code}");
        }
    }

    [TestMethod]
    public void EnglishRefinements_AndNewLocalizedKeys_MatchExpectedTerminology()
    {
        var prevLang = L.Culture.Name;
        var prevFmt = L.RegionalFormat;
        try
        {
            L.SetLocale(L.English, L.AutoRegionalFormat);
            Assert.AreEqual("_Description (required)", L.Get("TransactionWindow.WordingMandatoryAccessKey"));
            Assert.AreEqual("_Direction", L.Get("TransactionWindow.SenseAccessKey"));
            Assert.AreEqual("S_ubcategory", L.Get("TransactionWindow.SOurCategoryAccessKey"));
            Assert.AreEqual("_Debited amount", L.Get("TransferWindow.DeBityAccessKey"));
            Assert.AreEqual("_Destination account (credit)", L.Get("TransferWindow.ReceivableAccountCreditAccessKey"));
            Assert.AreEqual("_Fee amount", L.Get("TransferWindow.FairAmountAccessKey"));
            Assert.AreEqual("Status", L.Get("LedgerSearchWindow.NpPR"));
            Assert.AreEqual("Type", L.Get("MainViewModel.TheGuy"));
            Assert.AreEqual("Clear selection", L.Get("ReconciliationWindow.EmptySelection"));
            Assert.AreEqual("No transactions in this account yet. Click New to get started.", L.Get("MainWindow.EmptyAccount"));
            Assert.AreEqual("This feature is not available in this version.", L.Get("Controls.UnavailableButton"));
            Assert.AreEqual("File → New document or Open to get started", L.Get("MainWindow.StatusStartHint"));

            L.SetLocale(L.French, L.AutoRegionalFormat);
            Assert.AreEqual("Aucune opération sur ce compte. Utilisez Nouvelle pour commencer.", L.Get("MainWindow.EmptyAccount"));
            Assert.AreEqual("Fonction non disponible dans cette version.", L.Get("Controls.UnavailableButton"));
            Assert.AreEqual("Fichier → Nouveau dossier ou Ouvrir pour commencer", L.Get("MainWindow.StatusStartHint"));
        }
        finally
        {
            L.SetLocale(prevLang, prevFmt);
        }
    }

    [TestMethod]
    public void FormatBytes_UsesActiveFormatCulture()
    {
        var prevLang = L.Culture.Name;
        var prevFmt = L.RegionalFormat;
        try
        {
            L.SetLocale(L.French, "fr-FR");
            Assert.AreEqual("512 B", AttachmentCapacity.FormatBytes(512));
            StringAssert.Contains(AttachmentCapacity.FormatBytes(1536), ",");
            StringAssert.EndsWith(AttachmentCapacity.FormatBytes(1536), "KiB");

            L.SetLocale(L.English, "en-US");
            Assert.AreEqual("1.5 KiB", AttachmentCapacity.FormatBytes(1536));
            Assert.AreEqual("2.0 MiB", AttachmentCapacity.FormatBytes(2 * 1024 * 1024));
        }
        finally
        {
            L.SetLocale(prevLang, prevFmt);
        }
    }

    [TestMethod]
    public void CreateQuickDraft_SeparatesFormatCultureFromUiCulture()
    {
        var input = new TransactionEntry("12/31/2026", 0, "42.50", "", "Card", "", "Food", "");
        var enUs = CultureInfo.GetCultureInfo("en-US");
        var frFr = CultureInfo.GetCultureInfo("fr-FR");

        var draft = input.CreateQuickDraft(Eur, formatCulture: enUs, uiCulture: frFr);
        Assert.AreEqual(new DateOnly(2026, 12, 31), draft.Date);
        Assert.AreEqual(42.50m, draft.Amount);
        Assert.AreEqual(L.Get("QuickEntry.DefaultLabel", frFr), draft.Label);
    }

    [TestMethod]
    public void LedgerRow_IsSplit_PreservedAcrossShowMarkingDatesToggle()
    {
        using var ws = new DocumentWorkspace();
        ws.New("M55Split");
        var model = ws.Model!;
        model.AddAccount("Checking", Eur, null, 1000m, null);
        model.SelectedAccount = model.Accounts[0];
        var tx = model.AddTransaction(new TransactionDraft(
            new DateOnly(2026, 12, 1), 100m, TransactionDirection.Debit, "Split purchase", "Store", "Food"));
        var food = model.Categories.Single(c => c.Name == "Food");
        model.SetAllocations(new TransactionSelection(tx.Id, tx.Revision),
        [
            new Allocation(tx.Id, food.Id, null, 6000),
            new Allocation(tx.Id, food.Id, null, 4000)
        ]);
        Assert.IsTrue(model.Rows[0].IsSplit);

        model.ShowMarkingDates = true;
        Assert.IsTrue(model.Rows[0].IsSplit, "IsSplit must remain true after ShowMarkingDates = true.");
        model.ShowMarkingDates = false;
        Assert.IsTrue(model.Rows[0].IsSplit, "IsSplit must remain true after ShowMarkingDates = false.");
    }

    [TestMethod]
    public void ProtectedSession_UpdateTimeout_TakesEffectImmediately()
    {
        var dir = Path.Combine(Path.GetTempPath(), "MonetaM55Sess-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "protected.moneta");
            var doc = FinancialDocument.New("M55 Protected");
            var pwd = "M55!TestPassword#2026".ToCharArray();
            using (var created = MonetaFile.CreateProtected(path, doc, pwd))
            {
                Assert.AreEqual(MonetaFile.CurrentSchemaVersion, created.Snapshot.SchemaVersion);
            }

            var header = File.ReadAllBytes(path);
            CollectionAssert.AreEqual(System.Text.Encoding.ASCII.GetBytes("MONETASE"), header[..8]);

            var opened = MonetaFile.OpenProtected(path, pwd);
            var clock = new TestClock();
            using var session = new ProtectedSession(opened, TimeSpan.FromMinutes(10), _ => { }, clock);
            clock.Advance(TimeSpan.FromMinutes(6));
            Assert.IsFalse(session.Locked);

            session.UpdateTimeout(TimeSpan.FromMinutes(20));
            clock.Advance(TimeSpan.FromMinutes(8)); // total 14 min > original 10, < new 20
            Assert.IsFalse(session.Locked, "Extending timeout must keep session unlocked past original deadline.");

            session.UpdateTimeout(TimeSpan.FromMinutes(12)); // total 14 min >= new 12
            Assert.IsTrue(session.Locked, "Shortening timeout below elapsed time must mark session locked.");
            Assert.ThrowsException<ArgumentOutOfRangeException>(() => session.UpdateTimeout(TimeSpan.Zero));
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    private sealed class TestClock : TimeProvider
    {
        private long _ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => Interlocked.Read(ref _ticks);
        public void Advance(TimeSpan delta) => Interlocked.Add(ref _ticks, delta.Ticks);
    }
}
