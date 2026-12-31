using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moneta.App;
using Moneta.Core;
using Moneta.Core.Imports;
using Moneta.Infrastructure.Storage;
using Moneta.Localization;

namespace Moneta.WpfTests;

[TestClass]
public sealed class Mission55WpfTests
{
    private static readonly Currency Eur = WpfTestHarness.Eur;

    [TestMethod]
    public void WindowCommands_RefreshLanguage_UpdatesTextAndPreservesGestures()
    {
        WpfTestHarness.RunOnSta(() =>
        {
            var prevLang = L.Culture.Name;
            var prevFmt = L.RegionalFormat;
            try
            {
                var initialGestures = WindowCommands.Save.InputGestures.Count;
                L.SetLocale(L.French, L.AutoRegionalFormat);
                WindowCommands.RefreshLanguage();
                Assert.AreEqual(L.Get("Common.Save"), WindowCommands.Save.Text);
                Assert.AreEqual(initialGestures, WindowCommands.Save.InputGestures.Count);

                L.SetLocale(L.English, L.AutoRegionalFormat);
                WindowCommands.RefreshLanguage();
                Assert.AreEqual("Save", WindowCommands.Save.Text);
                Assert.AreEqual(initialGestures, WindowCommands.Save.InputGestures.Count);
            }
            finally
            {
                L.SetLocale(prevLang, prevFmt);
                WindowCommands.RefreshLanguage();
            }
        });
    }

    [TestMethod]
    public void DarkTheme_ImplicitListBoxAndAdvancedPick_UseReadableThemeBrushes()
    {
        WpfTestHarness.RunOnSta(() =>
        {
            WpfTestHarness.SetTheme("Dark");
            try
            {
                var implicitStyle = Application.Current.TryFindResource(typeof(ListBox)) as Style;
                Assert.IsNotNull(implicitStyle, "Implicit ListBox style must be defined.");
                var adv = new AdvancedWindow("M55 Pick")
                {
                    ShowInTaskbar = false,
                    Left = -20000,
                    Top = -20000
                };
                try
                {
                    adv.Pick(["Alpha", "Beta"], s => s, _ => { });
                    adv.Show();
                    adv.UpdateLayout();
                    WpfTestHarness.PumpDispatcher();
                    var list = FindVisualDescendant<ListBox>(adv);
                    Assert.IsNotNull(list);
                    Assert.AreNotSame(Brushes.Black, list.Foreground, "AdvancedWindow ListBox must not hardcode Brushes.Black.");
                    var bg = list.Background as SolidColorBrush;
                    var fg = list.Foreground as SolidColorBrush;
                    Assert.IsNotNull(bg);
                    Assert.IsNotNull(fg);
                    Assert.IsTrue(Contrast(fg.Color, bg.Color) >= 4.5, $"Insufficient dark mode ListBox contrast: {Contrast(fg.Color, bg.Color):0.00}");
                }
                finally
                {
                    if (adv.IsLoaded) adv.Close();
                    WpfTestHarness.PumpDispatcher();
                }
            }
            finally
            {
                WpfTestHarness.SetTheme("Light");
            }
        });
    }

    [TestMethod]
    public void BankImportWindow_FormatComboBox_UsesSelectedValueAndUppercaseLabels()
    {
        WpfTestHarness.RunOnSta(() =>
        {
            var dir = WpfTestHarness.CreateIsolatedTestDir("m55-imp", out _);
            var docPath = Path.Combine(dir, "imp.moneta");
            using (var created = MonetaFile.Create(docPath, FinancialDocument.New("M55 Import") with
            {
                Accounts = [new Account(Guid.NewGuid(), "Main", Eur, 100m)]
            }, [])) { }

            using var ws = new DocumentWorkspace();
            ws.Open(docPath);
            var win = new BankImportWindow(ws, BankImportFormat.Csv)
            {
                ShowInTaskbar = false,
                Left = -20000,
                Top = -20000
            };
            try
            {
                win.Show();
                win.UpdateLayout();
                WpfTestHarness.PumpDispatcher();
                var combo = (ComboBox)win.FindName("Format")!;
                Assert.AreEqual("Value", combo.SelectedValuePath);
                Assert.AreEqual("Label", combo.DisplayMemberPath);
                Assert.AreEqual(BankImportFormat.Csv, combo.SelectedValue);
                Assert.AreEqual("CSV", combo.Text);

                win.SelectSourceFile(Path.Combine(dir, "sample.qif"));
                WpfTestHarness.PumpDispatcher();
                Assert.AreEqual(BankImportFormat.Qif, combo.SelectedValue);

                win.SelectSourceFile(Path.Combine(dir, "sample.ofx"));
                WpfTestHarness.PumpDispatcher();
                Assert.AreEqual(BankImportFormat.Ofx, combo.SelectedValue);
            }
            finally
            {
                if (win.IsLoaded) win.Close();
                WpfTestHarness.PumpDispatcher();
            }
        });
    }

    [TestMethod]
    public void CalculatorWindow_DecimalKeyTag_MatchesActiveFormatCulture()
    {
        WpfTestHarness.RunOnSta(() =>
        {
            var origLang = L.Culture.Name;
            var origFmt = L.RegionalFormat;
            try
            {
                L.SetLocale(L.French, "fr-FR");
                var frCalc = new CalculatorWindow("1,5", _ => { });
                var frKey = (Button)frCalc.FindName("DecimalKey")!;
                Assert.AreEqual(",", frKey.Tag);

                L.SetLocale(L.English, "en-US");
                var enCalc = new CalculatorWindow("1.5", _ => { });
                var enKey = (Button)enCalc.FindName("DecimalKey")!;
                Assert.AreEqual(".", enKey.Tag);
            }
            finally
            {
                L.SetLocale(origLang, origFmt);
            }
        });
    }

    [TestMethod]
    public void SettingsWindow_ClosingWithoutPreview_PreservesActiveLocale()
    {
        WpfTestHarness.RunOnSta(() =>
        {
            var origLang = L.Culture.Name;
            var origFmt = L.RegionalFormat;
            try
            {
                L.SetLocale(L.English, "en-US");
                var win = new SettingsWindow
                {
                    ShowInTaskbar = false,
                    Left = -20000,
                    Top = -20000
                };
                win.Show();
                WpfTestHarness.PumpDispatcher();
                win.Close();
                WpfTestHarness.PumpDispatcher();
                Assert.AreEqual(L.English, L.Culture.Name, "Closing SettingsWindow without previewing must not revert L.Culture.");
            }
            finally
            {
                L.SetLocale(origLang, origFmt);
            }
        });
    }

    [TestMethod]
    public void ExtraFieldsWindow_AndReportsWindow_ApplyErgonomicGuards()
    {
        WpfTestHarness.RunOnSta(() =>
        {
            var dir = WpfTestHarness.CreateIsolatedTestDir("m55-ergo", out _);
            var docPath = Path.Combine(dir, "ergo.moneta");
            using (var created = MonetaFile.Create(docPath, FinancialDocument.New("M55 Ergo") with
            {
                Accounts = [new Account(Guid.NewGuid(), "Main", Eur, 100m)],
                ExtraFieldDefinitions = [new ExtraFieldDefinition(Guid.NewGuid(), "Ref", ExtraFieldKind.Text)]
            }, [])) { }

            using var ws = new DocumentWorkspace();
            ws.Open(docPath);

            var extra = new ExtraFieldsWindow(ws.Model!)
            {
                ShowInTaskbar = false,
                Left = -20000,
                Top = -20000
            };
            try
            {
                extra.Show();
                extra.UpdateLayout();
                WpfTestHarness.PumpDispatcher();
                Assert.IsTrue(extra.Width >= 680);
                var buttons = FindVisualDescendants<Button>(extra).ToList();
                var formulaBtn = buttons.First(b => string.Equals(b.Content?.ToString(), L.Get("ExtraFields.Formula"), StringComparison.Ordinal));
                var upBtn = buttons.First(b => string.Equals(b.Content?.ToString(), L.Get("Rules.MoveUp"), StringComparison.Ordinal));
                var downBtn = buttons.First(b => string.Equals(b.Content?.ToString(), L.Get("Rules.MoveDown"), StringComparison.Ordinal));
                Assert.IsFalse(formulaBtn.IsEnabled, "Formula button must be disabled for Text field.");
                Assert.IsFalse(upBtn.IsEnabled, "MoveUp must be disabled for single-item list.");
                Assert.IsFalse(downBtn.IsEnabled, "MoveDown must be disabled for single-item list.");
            }
            finally
            {
                if (extra.IsLoaded) extra.Close();
                WpfTestHarness.PumpDispatcher();
            }

            var rep = new ReportsWindow(ws, new FinancialReportEngine(Moneta.App.App.HistoricalFx),
                new ReportForecast(Moneta.App.App.HistoricalFx), Moneta.Core.RateProvider.Nbrb, () => Task.FromResult(false), 0)
            {
                ShowInTaskbar = false,
                Left = -20000,
                Top = -20000
            };
            try
            {
                rep.Show();
                rep.UpdateLayout();
                WpfTestHarness.PumpDispatcher();
                var providerPanel = (FrameworkElement)rep.FindName("ProviderPanel")!;
                Assert.AreEqual(Visibility.Collapsed, providerPanel.Visibility, "RUB/BYN provider panel should be hidden when document has neither RUB nor BYN.");
            }
            finally
            {
                if (rep.IsLoaded) rep.Close();
                WpfTestHarness.PumpDispatcher();
            }
        });
    }

    [TestMethod]
    public void MainWindow_DeadMenusRemoved_AndInvestmentsSetsEmptyDonutMessage()
    {
        WpfTestHarness.RunOnSta(() =>
        {
            var dir = WpfTestHarness.CreateIsolatedTestDir("m55-main", out _);
            var docPath = Path.Combine(dir, "main.moneta");
            using (var created = MonetaFile.Create(docPath, FinancialDocument.New("M55 Main") with
            {
                Accounts = [new Account(Guid.NewGuid(), "Main", Eur, 100m)]
            }, [])) { }

            using var ws = new DocumentWorkspace();
            ws.Open(docPath);
            using var temps = new AttachmentTempManager(Path.Combine(dir, "temps"));
            var policy = new BackupPolicy { DirectoryPath = Path.Combine(dir, "backups"), Enabled = false };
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
                main.UpdateLayout();
                WpfTestHarness.PumpDispatcher();
                var menu = FindVisualDescendant<Menu>(main);
                Assert.IsNotNull(menu);
                var topHeaders = menu.Items.OfType<MenuItem>().Select(m => m.Header?.ToString() ?? "").ToList();
                Assert.IsFalse(topHeaders.Any(h => h.Contains("Plugin", StringComparison.OrdinalIgnoreCase)), "Dead Plugins menu must be removed.");
                Assert.IsFalse(topHeaders.Any(h => h.Contains("Internet", StringComparison.OrdinalIgnoreCase)), "Dead Internet menu must be removed.");
            }
            finally
            {
                typeof(MainWindow).GetField("_stopBackupRequests", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(main, true);
                typeof(MainWindow).GetField("_allowClose", BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(main, true);
                if (main.IsLoaded) main.Close();
                WpfTestHarness.PumpDispatcher();
            }

            var inv = new InvestmentsWindow(ws, () => Task.FromResult(false), () => Task.CompletedTask)
            {
                ShowInTaskbar = false,
                Left = -20000,
                Top = -20000
            };
            try
            {
                inv.Show();
                inv.UpdateLayout();
                WpfTestHarness.PumpDispatcher();
                var plot = inv.FindName("AllocationPlot");
                Assert.IsNotNull(plot);
                var keyProp = plot.GetType().GetProperty("EmptyDonutMessageKey", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                Assert.AreEqual("ReportPlots.NoAmountToBeRepresented", keyProp?.GetValue(plot)?.ToString());
            }
            finally
            {
                if (inv.IsLoaded) inv.Close();
                WpfTestHarness.PumpDispatcher();
            }
        });
    }

    private static T? FindVisualDescendant<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) return match;
            if (FindVisualDescendant<T>(child) is { } nested) return nested;
        }
        return null;
    }

    private static IEnumerable<T> FindVisualDescendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var nested in FindVisualDescendants<T>(child)) yield return nested;
        }
    }

    private static double Contrast(Color a, Color b)
    {
        var l1 = Luminance(a);
        var l2 = Luminance(b);
        return (Math.Max(l1, l2) + 0.05) / (Math.Min(l1, l2) + 0.05);
    }

    private static double Luminance(Color c)
    {
        static double Channel(byte v)
        {
            var s = v / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Channel(c.R) + 0.7152 * Channel(c.G) + 0.0722 * Channel(c.B);
    }
}
