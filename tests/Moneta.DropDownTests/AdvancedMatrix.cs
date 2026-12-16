using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Moneta.App;
using Moneta.Core;
using Moneta.Core.Presentation;
using Moneta.Localization;

internal static class AdvancedMatrix
{
    internal static void Run(string theme, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var language in new[] { L.French, L.English })
        {
            L.SetLanguage(language);
            var model = new MainViewModel(FinancialDocument.New("Test"));
            var registry = new CurrencyRegistry();
            model.SelectedAccount = model.AddAccount("A", registry.Get("EUR"), null, 0, null);
            var date = new DateOnly(2026, 1, 31);
            var row = model.AddTransaction(new(date, 15.01m, TransactionDirection.Debit, "Marché", CategoryName: "Maison"));
            var second = model.AddTransaction(new(date, 5, TransactionDirection.Debit, "Marché local", CategoryName: "Jardin"));
            var id = new TransactionSelection(row.Id, row.Revision);
            model.SetAllocations(id, [new(row.Id, row.CategoryId!.Value, null, 750), new(row.Id, second.CategoryId!.Value, null, 751)]);
            var split = new AdvancedWindow(L.Get("Advanced.Split"));
            split.Split(model, row);
            Capture(split, "Split");
            var replace = new AdvancedWindow(L.Get("Advanced.Replace"));
            replace.Batch(model, [row, second], true);
            var fields = ((StackPanel)((ScrollViewer)((DockPanel)replace.Content).Children[2]).Content).Children.OfType<TextBox>().ToArray();
            fields[0].Text = "Marché";
            fields[1].Text = "Halles";
            if (!fields[2].Text.Contains("Halles local", StringComparison.Ordinal)) throw new InvalidOperationException();
            Capture(replace, "Replace");
            Capture(new ScheduleEditorWindow(model), "Schedule");

            void Capture(Window window, string name)
            {
                window.Show();
                window.UpdateLayout();
                Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                var content = (FrameworkElement)window.Content;
                if (content.ActualWidth < 250 || content.ActualHeight < 200) throw new InvalidOperationException(name);
                var image = new RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                image.Render(window);
                var png = new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(image));
                using var output = File.Create(Path.Combine(destination, $"{name}-{language}-{theme}.png"));
                png.Save(output);
                window.Close();
                Console.WriteLine($"{name} {language} {theme} OK");
            }
        }
    }
}
