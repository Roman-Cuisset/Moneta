using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Moneta.App;
using Moneta.Core;
using Moneta.Core.Presentation;
using Moneta.Infrastructure.ExchangeRates;
using Moneta.Localization;

internal static class Mission33BMatrix
{
    internal static void Run(string theme, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var language in new[] { L.French, L.English })
        {
            L.SetLanguage(language);
            var folder = Directory.CreateTempSubdirectory("Moneta33B-capture-").FullName;
            try
            {
                var euro = new CurrencyRegistry().Get("EUR");
                var account = new Account(Guid.NewGuid(), "Compte fictif", euro, 0);
                var alimentation = new LedgerCategory(Guid.NewGuid(), L.Get("ReferencesWindow.Categories"));
                var courses = new LedgerCategory(Guid.NewGuid(), "Courses", alimentation.Id);
                var loisirs = new LedgerCategory(Guid.NewGuid(), "Loisirs");
                var payee = new LedgerPayee(Guid.NewGuid(), "Marché fictif");
                var method = new PaymentMethod(Guid.NewGuid(), "Chèque");
                var document = FinancialDocument.New("Dossier fictif") with
                {
                    Accounts = [account], SelectedAccountId = account.Id,
                    Categories = [alimentation, courses, loisirs], Payees = [payee], PaymentMethods = [method]
                };
                var model = new MainViewModel(document);

                var references = new ReferencesWindow(model);
                var kindBox = (ComboBox)references.FindName("KindBox");
                kindBox.SelectedIndex = 1;
                Pump();
                if (((ListBox)references.FindName("ItemsList")).Items.Count != 1) throw new InvalidOperationException("subcategory list");
                kindBox.SelectedIndex = 0;
                Pump();
                Capture(references, "References", theme, language, destination);

                var checks = new CheckNumberingWindow(model);
                Capture(checks, "CheckNumbering", theme, language, destination);

                var calculator = new CalculatorWindow("12,5*2");
                calculator.Show();
                calculator.UpdateLayout();
                Pump();
                var equals = FindDescendants<Button>(calculator).First(button => Equals(button.Content, "=") && button.IsVisible);
                equals.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Pump();
                var result = (TextBlock)calculator.FindName("ResultText");
                if (string.IsNullOrWhiteSpace(result.Text) || result.Text.StartsWith('=') && result.Text.Length < 2)
                    throw new InvalidOperationException("calculator result");
                if (!result.Text.Contains("25", StringComparison.Ordinal)) throw new InvalidOperationException("calculator value: " + result.Text);
                Capture(calculator, "Calculator", theme, language, destination);

                var notesPath = Path.Combine(folder, "notes.txt");
                var notesStore = new NotesStore(notesPath);
                notesStore.Save("Notes fictives du dossier.\nSeconde ligne synthétique.");
                var notes = new NotesWindow(notesStore);
                Capture(notes, "Notes", theme, language, destination);

                // Reusable checklist: All mode vs explicit selection including every current entry.
                var pickerHost = new Window
                {
                    Title = "CheckListPicker", Width = 360, Height = 220, ShowInTaskbar = false,
                    WindowStartupLocation = WindowStartupLocation.CenterScreen
                };
                pickerHost.SetResourceReference(FrameworkElement.StyleProperty, "MonetaDialogWindow");
                pickerHost.Language = System.Windows.Markup.XmlLanguage.GetLanguage(L.Culture.Name);
                var picker = new CheckListPicker
                {
                    AllSummary = L.Get("ReportsWindow.AllCategories"), NoneSummary = L.Get("ReportsWindow.NoCategories"),
                    ManySummaryFormat = L.Get("ReportsWindow.CategoryCount"), Margin = new Thickness(0, 8, 0, 0)
                };
                var pickerPanel = new StackPanel { Margin = new Thickness(20) };
                pickerPanel.Children.Add(new TextBlock { Text = L.Get("ReportsWindow.FlowCategoriesAccessKey").Replace("_", ""), FontWeight = FontWeights.SemiBold });
                pickerPanel.Children.Add(picker);
                pickerPanel.Children.Add(new TextBlock { Text = L.Get("ReferencesWindow.DraftHint"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) });
                var choices = new[]
                {
                    new CheckListChoice(alimentation.Id, alimentation.Name),
                    new CheckListChoice(courses.Id, courses.Name, IsChild: true),
                    new CheckListChoice(loisirs.Id, loisirs.Name)
                };
                pickerHost.Content = pickerPanel;
                picker.SetItems(choices, true, null);
                if (picker.Selection is not null || picker.SummaryText != L.Get("ReportsWindow.AllCategories")) throw new InvalidOperationException("picker all summary");
                picker.ClearSelection();
                if (picker.Selection is null || picker.Selection.Count != 0 || picker.SummaryText != L.Get("ReportsWindow.NoCategories")) throw new InvalidOperationException("picker none summary");
                picker.SetSelection(false, [alimentation.Id]);
                if (picker.SummaryText != alimentation.Name) throw new InvalidOperationException("picker single summary");
                picker.SetSelection(false, [alimentation.Id, courses.Id, loisirs.Id]);
                if (picker.IsAllMode || picker.SummaryText != L.Get("ReportsWindow.AllCategories")) throw new InvalidOperationException("picker explicit all summary");
                var explicitAll = picker.Selection!.ToArray();
                var added = new CheckListChoice(Guid.NewGuid(), "Nouvelle");
                picker.UpdateChoices(choices.Append(added));
                if (picker.IsAllMode || !picker.Selection!.SequenceEqual(explicitAll)) throw new InvalidOperationException("picker explicit stays explicit");
                picker.SetAllMode();
                picker.UpdateChoices(choices.Append(added));
                if (picker.Selection is not null || picker.SummaryText != L.Get("ReportsWindow.AllCategories")) throw new InvalidOperationException("picker all mode summary");
                var pickerSearch = (TextBox)picker.FindName("Search");
                pickerSearch.Text = "lois";
                Pump();
                if (((ItemsControl)picker.FindName("Items")).Items.Count != 1) throw new InvalidOperationException("picker search");
                pickerSearch.Text = string.Empty;
                Pump();
                Capture(pickerHost, "CheckListPicker", theme, language, destination);

                var transaction = new TransactionWindow(model);
                if (transaction.FindName("AmountCalculator") is not Button) throw new InvalidOperationException("amount calculator button");
                Capture(transaction, "Transaction", theme, language, destination);

                // Ledger search: multi-account picker and saved filters area.
                using var work = new DocumentWorkspace();
                work.New("Dossier fictif");
                work.Model!.AddAccount("Compte A", euro, null, 0, null);
                work.Model.AddAccount("Compte B", euro, null, 0, null);
                work.Model.SelectedAccount = work.Model.Accounts[0];
                work.Model.AddTransaction(new TransactionDraft(new DateOnly(2026, 1, 12), 25m, TransactionDirection.Debit, "Achat fictif",
                    payee.Name, alimentation.Name, courses.Name, method.Name));
                var path = Path.Combine(folder, "dossier.moneta");
                work.Save(path);
                var snapshot = work.Model.CaptureDocument();
                var searchWindow = new LedgerSearchWindow(path, snapshot, _ => Task.FromResult(false),
                    () => (snapshot.Accounts[0].Id, snapshot.Accounts[0].Name));
                searchWindow.Show();
                searchWindow.UpdateLayout();
                Pump();
                var accountPicker = (CheckListPicker)searchWindow.FindName("AccountPicker")!;
                if (accountPicker.Selection is not null || accountPicker.SummaryText != L.Get("LedgerSearchWindow.AllAccounts"))
                    throw new InvalidOperationException("account picker all");
                accountPicker.SetSelection(false, snapshot.Accounts.Select(item => item.Id).ToArray());
                if (accountPicker.Selection!.Count != 2) throw new InvalidOperationException("account picker multi");
                Capture(searchWindow, "LedgerSearch", theme, language, destination);

                // Totals and reports: multi-category selector inside the existing perimeter panel.
                var valuation = new HistoricalValuation(new HistoricalRateResolver(new SqliteRateCache(Path.Combine(folder, "rates.sqlite")), []), TimeProvider.System, byPair: true);
                var reports = new ReportsWindow(work, new FinancialReportEngine(valuation), new ReportForecast(valuation),
                    RateProvider.Nbrb, () => Task.FromResult(true), tab: 3);
                var categoryPicker = (CheckListPicker)reports.FindName("CategoryFilter")!;
                if (categoryPicker.SummaryText != L.Get("ReportsWindow.AllCategories")) throw new InvalidOperationException("report categories summary");
                var firstCategory = snapshot.Categories.First().Id;
                categoryPicker.SetSelection(false, [firstCategory]);
                Pump();
                if (categoryPicker.SummaryText != snapshot.Categories.First().Name) throw new InvalidOperationException("report categories selection");
                Capture(reports, "Reports", theme, language, destination);
            }
            finally
            {
                try { Directory.Delete(folder, recursive: true); } catch (IOException) { }
            }
        }
    }

    private static IEnumerable<T> FindDescendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            if (child is T match) yield return match;
            foreach (var nested in FindDescendants<T>(child)) yield return nested;
        }
    }

    private static void Pump() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

    internal static void Capture(Window window, string name, string theme, string language, string destination, string prefix = "33B")
    {
        if (!window.IsVisible) window.Show();
        window.UpdateLayout();
        Pump();
        var content = (FrameworkElement)window.Content;
        if (content.ActualWidth < 150 || content.ActualHeight < 60) throw new InvalidOperationException(name + " layout");
        var originalWidth = window.Width;
        var originalHeight = window.Height;
        if (!double.IsNaN(window.MinWidth) && window.MinWidth > 0 && window.MinWidth < window.Width) window.Width = window.MinWidth;
        if (!double.IsNaN(window.MinHeight) && window.MinHeight > 0 && window.MinHeight < window.Height) window.Height = window.MinHeight;
        window.UpdateLayout();
        Pump();
        if (content.ActualWidth < 150 || content.ActualHeight < 60) throw new InvalidOperationException(name + " minimum layout");
        window.Width = originalWidth;
        window.Height = originalHeight;
        window.UpdateLayout();
        Pump();
        var image = new RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        image.Render(window);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(image));
        using var output = File.Create(Path.Combine(destination, $"{prefix}-{name}-{language}-{theme}.png"));
        png.Save(output);
        window.Close();
        Console.WriteLine($"{prefix}-{name} {language} {theme} OK");
    }
}
