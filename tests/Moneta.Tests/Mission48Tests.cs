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
}
