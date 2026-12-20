using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Moneta.App;
using Moneta.Core;
using Moneta.Core.Presentation;
using Moneta.Localization;

internal static class Mission34Matrix
{
    internal static void Run(string theme, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var language in new[] { L.French, L.English })
        {
            L.SetLanguage(language);
            var folder = Directory.CreateTempSubdirectory("Moneta34-capture-").FullName;
            try
            {
                var euro = new CurrencyRegistry().Get("EUR");
                var account = new Account(Guid.NewGuid(), "Compte fictif", euro, 0);
                var alimentation = new LedgerCategory(Guid.NewGuid(), "Alimentation");
                var courses = new LedgerCategory(Guid.NewGuid(), "Courses", alimentation.Id);
                var loisirs = new LedgerCategory(Guid.NewGuid(), "Loisirs");
                var payee = new LedgerPayee(Guid.NewGuid(), "Marché fictif");
                var method = new PaymentMethod(Guid.NewGuid(), "Carte");
                var document = FinancialDocument.New("Dossier fictif") with
                {
                    Accounts = [account], SelectedAccountId = account.Id,
                    Categories = [alimentation, courses, loisirs], Payees = [payee], PaymentMethods = [method]
                };
                var model = new MainViewModel(document);
                model.SelectedAccount = model.Accounts[0];

                var bar = new QuickEntry();
                bar.SetDocument(model);
                var barHost = new Window
                {
                    Title = "QuickEntry", Width = 980, Height = 210, ShowInTaskbar = false,
                    WindowStartupLocation = WindowStartupLocation.CenterScreen,
                    Background = (Brush)Application.Current!.FindResource("CanvasBrush")
                };
                barHost.Language = XmlLanguage.GetLanguage(L.Culture.Name);
                barHost.Content = new Border { Padding = new Thickness(18), Child = bar };
                barHost.Show();
                barHost.UpdateLayout();
                Pump();

                var subcategory = (ComboBox)bar.FindName("EntrySubcategory");
                var category = (ComboBox)bar.FindName("EntryCategory");
                if (subcategory.IsEnabled || !string.IsNullOrEmpty(subcategory.Text) || subcategory.Items.Count != 0)
                    throw new InvalidOperationException("empty subcategory must be clean and disabled");
                if (subcategory.IsDropDownOpen) throw new InvalidOperationException("empty subcategory dropdown");
                Capture(barHost, "QuickEntryEmpty", theme, language, destination);

                category.Text = "Alimentation";
                Pump();
                if (!subcategory.IsEnabled || subcategory.Items.Count != 1 ||
                    subcategory.Items[0] is not EntryReference { Name: "Courses" })
                    throw new InvalidOperationException("subcategory availability did not recover");
                subcategory.SelectedIndex = 0;
                Pump();
                Capture(barHost, "QuickEntryFilled", theme, language, destination);

                category.Text = "Alim";
                Pump();
                if (subcategory.IsEnabled || subcategory.Text != string.Empty)
                    throw new InvalidOperationException("partial category keeps an empty disabled subcategory");
                category.Text = "Alimentation";
                Pump();
                if (!subcategory.IsEnabled) throw new InvalidOperationException("subcategory did not re-enable");
                subcategory.Focus();
                Pump();
                Capture(barHost, "QuickEntryFocused", theme, language, destination);
                bar.IsEnabled = false;
                Pump();
                if (subcategory.IsEnabled) throw new InvalidOperationException("disabled quick entry still enables its children");
                Capture(barHost, "QuickEntryDisabled", theme, language, destination);
                bar.IsEnabled = true;
                Pump();

                var calculator = new CalculatorWindow(language == L.French ? "12,5*2" : "12.5*2");
                calculator.Show();
                calculator.UpdateLayout();
                Pump();
                var equals = FindDescendants<Button>(calculator).First(button => Equals(button.Content, "=") && button.IsVisible);
                equals.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Pump();
                var result = (TextBlock)calculator.FindName("ResultText");
                if (!result.Text.Contains("25", StringComparison.Ordinal))
                    throw new InvalidOperationException("calculator result: " + result.Text);
                var decimalKey = (Button)calculator.FindName("DecimalKey");
                var expectedSeparator = L.Culture.NumberFormat.NumberDecimalSeparator;
                if (!Equals(decimalKey.Content, expectedSeparator))
                    throw new InvalidOperationException("calculator decimal separator");
                var standaloneUse = (Button)calculator.FindName("UseResult");
                if (standaloneUse.IsVisible) throw new InvalidOperationException("standalone transfer command visible");
                Capture(calculator, "CalculatorStandalone", theme, language, destination);

                var integrated = new CalculatorWindow(language == L.French ? "12,5*2" : "12.5*2", _ => { });
                integrated.Show();
                integrated.UpdateLayout();
                Pump();
                var integratedUse = (Button)integrated.FindName("UseResult");
                if (!integratedUse.IsVisible) throw new InvalidOperationException("integrated transfer command missing");
                FindDescendants<Button>(integrated).First(button => Equals(button.Content, "=") && button.IsVisible)
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Pump();
                Capture(integrated, "CalculatorIntegrated", theme, language, destination);

                var longExpression = new CalculatorWindow(new string('9', 90) + "+1");
                longExpression.Show();
                longExpression.UpdateLayout();
                Pump();
                if (Math.Abs(longExpression.ActualWidth - 340) > 1 || longExpression.Entry.TextWrapping != TextWrapping.NoWrap)
                    throw new InvalidOperationException("long calculator expression changed the window width");
                longExpression.Close();

                // Shared editable combos without suggestions must not render an empty popup border.
                var noSuggestions = FinancialDocument.New("Sans référentiel") with
                {
                    Accounts = [account], SelectedAccountId = account.Id,
                    Categories = [], Payees = [], PaymentMethods = []
                };
                var sparse = new QuickEntry();
                sparse.SetDocument(new MainViewModel(noSuggestions));
                var sparseHost = new Window
                {
                    Title = "QuickEntryEmptyLists", Width = 980, Height = 210, ShowInTaskbar = false,
                    WindowStartupLocation = WindowStartupLocation.CenterScreen,
                    Background = (Brush)Application.Current.FindResource("CanvasBrush"), Content = new Border { Padding = new Thickness(18), Child = sparse }
                };
                sparseHost.Language = XmlLanguage.GetLanguage(L.Culture.Name);
                sparseHost.Show();
                sparseHost.UpdateLayout();
                Pump();
                foreach (var name in new[] { "EntryMode", "EntryPayee", "EntryCategory", "EntrySubcategory" })
                {
                    var box = (ComboBox)sparse.FindName(name);
                    box.Template.FindName("Toggle", box);
                    if (box.Template.FindName("PopupBorder", box) is not Border { Visibility: Visibility.Collapsed })
                        throw new InvalidOperationException(name + " empty popup border visible");
                }
                sparseHost.Close();

                // CheckListPicker closed and open states.
                var pickerHost = new Window
                {
                    Title = "CheckListPicker", Width = 380, Height = 150, ShowInTaskbar = false,
                    WindowStartupLocation = WindowStartupLocation.CenterScreen,
                    Background = (Brush)Application.Current.FindResource("CanvasBrush")
                };
                pickerHost.Language = XmlLanguage.GetLanguage(L.Culture.Name);
                var picker = new CheckListPicker
                {
                    AllSummary = L.Get("ReportsWindow.AllCategories"), NoneSummary = L.Get("ReportsWindow.NoCategories"),
                    ManySummaryFormat = L.Get("ReportsWindow.CategoryCount")
                };
                pickerHost.Content = new Border { Padding = new Thickness(18), Child = picker };
                picker.SetItems(new[]
                {
                    new CheckListChoice(alimentation.Id, alimentation.Name),
                    new CheckListChoice(courses.Id, courses.Name, IsChild: true),
                    new CheckListChoice(loisirs.Id, loisirs.Name)
                }, true, null);
                pickerHost.Show();
                pickerHost.UpdateLayout();
                Pump();
                Capture(pickerHost, "CheckListPickerClosed", theme, language, destination);

                pickerHost.Width = 380;
                pickerHost.Height = 150;
                var popup = (Popup)picker.FindName("Popup");
                popup.IsOpen = true;
                Pump();
                if (popup.Child is not Border border || border.CornerRadius.TopLeft < 8)
                    throw new InvalidOperationException("picker popup style");
                var popupRoot = (FrameworkElement)popup.Child;
                popupRoot.UpdateLayout();
                Pump();
                CaptureElement(popupRoot, $"34-CheckListPickerOpen-{language}-{theme}.png", destination);
                var search = (TextBox)picker.FindName("Search");
                search.Text = "Cours";
                Pump();
                if (((ItemsControl)picker.FindName("Items")).Items.Count != 1)
                    throw new InvalidOperationException("picker search filter");
                search.Text = string.Empty;
                Pump();
                var escape = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(popupRoot),
                    Environment.TickCount, Key.Escape) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
                popupRoot.RaiseEvent(escape);
                Pump();
                if (popup.IsOpen) throw new InvalidOperationException("Escape did not close the picker");
                Console.WriteLine($"34-QuickEntry/Calculator/Picker {language} {theme} OK");

                barHost.Close();
                calculator.Close();
                integrated.Close();
                pickerHost.Close();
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

    private static void Capture(Window window, string name, string theme, string language, string destination)
    {
        window.UpdateLayout();
        Pump();
        var content = (FrameworkElement)window.Content;
        if (content.ActualWidth < 150 || content.ActualHeight < 40) throw new InvalidOperationException(name + " layout");
        if (!double.IsNaN(window.MinWidth) && window.MinWidth > 0 && window.MinWidth < window.Width) window.Width = window.MinWidth;
        if (!double.IsNaN(window.MinHeight) && window.MinHeight > 0 && window.MinHeight < window.Height) window.Height = window.MinHeight;
        window.UpdateLayout();
        Pump();
        if (content.ActualWidth < 150 || content.ActualHeight < 40) throw new InvalidOperationException(name + " minimum layout");
        var image = new RenderTargetBitmap((int)Math.Ceiling(window.ActualWidth), (int)Math.Ceiling(window.ActualHeight),
            96, 96, PixelFormats.Pbgra32);
        image.Render(window);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(image));
        using var output = File.Create(Path.Combine(destination, $"34-{name}-{language}-{theme}.png"));
        png.Save(output);
    }

    private static void CaptureElement(FrameworkElement element, string fileName, string destination)
    {
        element.UpdateLayout();
        Pump();
        var width = Math.Max(1, (int)Math.Ceiling(element.ActualWidth));
        var height = Math.Max(1, (int)Math.Ceiling(element.ActualHeight));
        var image = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        image.Render(element);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(image));
        using var output = File.Create(Path.Combine(destination, fileName));
        png.Save(output);
    }
}
