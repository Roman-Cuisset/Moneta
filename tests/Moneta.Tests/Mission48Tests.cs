using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moneta.App;
using Moneta.Core;
using Moneta.Infrastructure.Storage;

namespace Moneta.Tests;

[TestClass]
public sealed class Mission48Tests
{
    [TestMethod]
    public void ManualRateUsesExactMoneyRounding()
    {
        var euro = new CurrencyRegistry().Get("EUR");
        Assert.AreEqual(2.50m, RateConverter.ConvertManual(10m, euro, 0.25m));
        Assert.AreEqual(10m, RateConverter.ConvertManual(2.50m, euro, 0.25m, inverse: true));
        Assert.AreEqual(0.02m, RateConverter.ConvertManual(1m, euro, 0.025m));
        Assert.AreEqual(0.04m, RateConverter.ConvertManual(1m, euro, 0.035m));
        Assert.ThrowsException<ArgumentException>(() => RateConverter.ConvertManual(1m, euro, 0m));
        Assert.ThrowsException<ArgumentException>(() => RateConverter.ConvertManual(1m, euro, -1m));
    }

    [TestMethod]
    public void WriteFailureDoesNotIncludeInternalDetails()
    {
        const string marker = "sensitive-test-marker";
        var translated = MonetaFile.Translate(new IOException(marker), DocumentError.WriteFailed);
        Assert.AreEqual(DocumentError.WriteFailed, translated.Error);
        Assert.IsFalse(translated.Message.Contains(marker, StringComparison.Ordinal));
        Assert.IsFalse(translated.Message.TrimEnd().EndsWith(':'));
    }

    [TestMethod]
    public void ChartAndRegisterPreferencesReopenWithTheOriginalScope()
    {
        var directory = Path.Combine(Path.GetTempPath(), "moneta-m48-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var path = Path.Combine(directory, "settings.json");
            var document = Guid.NewGuid().ToString("D");
            var category = Guid.NewGuid();
            var extra = Guid.NewGuid();
            var template = new ChartTemplate(Guid.NewGuid(), "Synthétique",
                new ReportCriteria(new(2026, 1, 1), new(2026, 2, 1), [Guid.NewGuid()], false, null,
                    new CurrencyRegistry().Get("EUR"), RateProvider.Nbrb) { CategoryIds = [category] },
                ReportComparisonMode.PreviousPeriod, 2);
            new SettingsStore(path).Save(new LocalSettings
            {
                SignedRegisterAmount = true,
                RegisterExtraColumns = { [document] = [extra] },
                ChartTemplates = { [document] = [template] }
            });
            var store = new SettingsStore(path);
            store.Load();
            Assert.IsTrue(store.Current.SignedRegisterAmount);
            Assert.AreEqual(extra, store.Current.RegisterExtraColumns[document].Single());
            var reopened = store.Current.ChartTemplates[document].Single();
            Assert.AreEqual(template.Id, reopened.Id);
            Assert.AreEqual(template.Comparison, reopened.Comparison);
            Assert.AreEqual(template.Plot, reopened.Plot);
            Assert.AreEqual(category, reopened.Criteria.CategoryIds!.Single());
            Assert.AreEqual(template.Criteria.Accounts.Single(), reopened.Criteria.Accounts.Single());
            Assert.AreEqual(template.Criteria.From, reopened.Criteria.From);
            Assert.AreEqual(template.Criteria.Through, reopened.Criteria.Through);
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    [TestMethod]
    public void ManualRateTransferRoundTripOrdinaryAndProtected()
    {
        var directory = Directory.CreateTempSubdirectory("moneta-m48-fx-");
        try
        {
            var currencies = new CurrencyRegistry();
            var eur = currencies.Get("EUR");
            var byn = currencies.Get("BYN");
            var day = new DateOnly(2026, 3, 15);
            var manualSource = L.Get("ManualFx.Source");
            var converted = RateConverter.ConvertManual(10m, byn, 3m);
            Assert.AreEqual(30m, converted);

            foreach (var isProtected in new[] { false, true })
            {
                var path = Path.Combine(directory.FullName, isProtected ? "protected.moneta" : "ordinary.moneta");
                const string password = "Synthetic M48 FX passphrase";
                Guid sourceId, targetId, transferId;
                using (var workspace = new DocumentWorkspace())
                {
                    if (isProtected) workspace.NewProtected("FX protected", path, password);
                    else workspace.New("FX ordinary");
                    var model = workspace.Model!;
                    sourceId = model.AddAccount("EUR account", eur, null, 100m, null).Account.Id;
                    targetId = model.AddAccount("BYN account", byn, null, 0m, null).Account.Id;
                    var created = model.CreateTransfer(new TransferDraft(sourceId, targetId, day, 10m, converted,
                        "REF-M48", "Manual FX note", day, manualSource, null, 0m));
                    transferId = created.Value.Id;
                    if (isProtected) workspace.Save();
                    else workspace.Save(path);
                    workspace.Close();
                }

                using (var workspace = new DocumentWorkspace())
                {
                    if (isProtected) workspace.OpenProtected(path, password);
                    else workspace.Open(path);
                    var model = workspace.Model!;
                    var reopened = model.GetTransfer(transferId);
                    Assert.AreEqual(10m, reopened.Debit.Amount);
                    Assert.AreEqual(30m, reopened.Credit.Amount);
                    Assert.AreEqual(day, reopened.Value.ExchangeDate);
                    Assert.AreEqual(manualSource, reopened.Value.RateSource);
                    Assert.AreEqual(90m, model.Accounts.Single(a => a.Account.Id == sourceId).Balance);
                    Assert.AreEqual(30m, model.Accounts.Single(a => a.Account.Id == targetId).Balance);

                    var updatedCredit = RateConverter.ConvertManual(10m, byn, 3.25m);
                    Assert.AreEqual(32.50m, updatedCredit);
                    model.EditTransfer(transferId, reopened.Value.Revision,
                        new TransferDraft(sourceId, targetId, day, 10m, updatedCredit,
                            "REF-M48", "Manual FX edited", day, manualSource, null, 0m));
                    workspace.Save();
                    workspace.Close();
                }

                using (var workspace = new DocumentWorkspace())
                {
                    if (isProtected) workspace.OpenProtected(path, password);
                    else workspace.Open(path);
                    var model = workspace.Model!;
                    var finalTransfer = model.GetTransfer(transferId);
                    Assert.AreEqual(10m, finalTransfer.Debit.Amount);
                    Assert.AreEqual(32.50m, finalTransfer.Credit.Amount);
                    Assert.AreEqual(manualSource, finalTransfer.Value.RateSource);
                    Assert.AreEqual("Manual FX edited", finalTransfer.Value.Notes);
                    Assert.AreEqual(32.50m, model.Accounts.Single(a => a.Account.Id == targetId).Balance);
                }
            }
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}
