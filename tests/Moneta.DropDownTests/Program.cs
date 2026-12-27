using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Moneta.App;

internal static partial class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        if (args.Length is 2 or 3 && args[0] == "--mission36-benchmark")
        {
            Mission36Benchmarks.Run(args[1], onlyLargestPdf: args is [_, _, "pdf-100000"]);
            return 0;
        }
        if (args is ["--mission38-benchmark", var m38BenchOut])
        {
            Mission38Matrix.RunBenchmarks(m38BenchOut);
            return 0;
        }
        if (args is ["--mission47-benchmark", var m47BenchOut])
        {
            Mission47Matrix.Benchmark(m47BenchOut);
            return 0;
        }
        if (args is ["--mission47-benchmark-pages", var m47PagesOut])
        {
            Mission47Matrix.BenchmarkPages(m47PagesOut);
            return 0;
        }
        if (args is ["--generate-coverage-matrix", var repoRoot])
        {
            Mission39Matrix.GenerateCoverageMatrix(repoRoot);
            return 0;
        }
        if (args is ["--mission41-auto", var m41Auto])
        {
            Mission41Matrix.RunAutocompleteBenchmark(m41Auto);
            return 0;
        }
        if (args is ["--mission41-scale", var m41Scale])
        {
            Mission41Matrix.RunScaleBenchmarks(m41Scale);
            return 0;
        }
        if (args is ["--mission41-visual", var m41Visual])
        {
            Mission41Matrix.RunVisualMatrix(m41Visual);
            return 0;
        }
        if (args is ["--mission43-visual", var m43Visual])
        {
            Mission43Matrix.RunVisualMatrix(m43Visual);
            return 0;
        }
        var dictionaries = app.Resources.MergedDictionaries;
        ResourceDictionary Theme(string name) => new()
        {
            Source = new Uri($"/Moneta.App;component/Themes/{name}.xaml", UriKind.Relative)
        };
        dictionaries.Add(Theme("Controls"));
        int failures = 0, cases = 0;
        foreach (var theme in new[] { "Light", "Dark" })
        {
            dictionaries.Add(Theme(theme));
            if (args is ["--mission48", var mission48Destination])
            {
                Mission48Matrix.Run(theme, mission48Destination);
                dictionaries.RemoveAt(1);
                continue;
            }
            if (args is ["--mission48-benchmark", var mission48Benchmark])
            {
                Mission48Matrix.Benchmark(mission48Benchmark);
                return 0;
            }
            if (args is ["--mission36", var exportDestination])
            {
                Mission36Matrix.Run(theme, exportDestination);
                dictionaries.RemoveAt(1);
                continue;
            }
            if (args is ["--mission36-entry"])
            {
                ExerciseRepeatedEntry(theme);
                dictionaries.RemoveAt(1);
                continue;
            }
            if (args is ["--advanced", var advancedDestination])
            {
                AdvancedMatrix.Run(theme, advancedDestination);
                dictionaries.RemoveAt(1);
                continue;
            }
            if (args is ["--mission33b", var missionDestination])
            {
                Mission33BMatrix.Run(theme, missionDestination);
                dictionaries.RemoveAt(1);
                continue;
            }
            if (args is ["--mission46", var m46Destination])
            {
                Mission46Matrix.Run(theme, m46Destination);
                dictionaries.RemoveAt(1);
                continue;
            }
            if (args is ["--mission47", var m47Destination])
            {
                Mission47Matrix.Run(theme, m47Destination);
                dictionaries.RemoveAt(1);
                continue;
            }
            if (args is ["--mission34", var qualificationDestination])
            {
                Mission34Matrix.Run(theme, qualificationDestination);
                dictionaries.RemoveAt(1);
                continue;
            }
            if (args is ["--mission35", var currencyDestination])
            {
                Mission35Matrix.Run(theme, currencyDestination);
                dictionaries.RemoveAt(1);
                continue;
            }
            if (args is ["--mission38", var m38Destination])
            {
                Mission38Matrix.Run(theme, m38Destination);
                dictionaries.RemoveAt(1);
                continue;
            }
            if (args is ["--mission39-entry"])
            {
                if (theme == "Light") Mission39Matrix.RunQuickEntryDuplicationTests();
                dictionaries.RemoveAt(1);
                continue;
            }
            if (args is ["--mission39-reports", var m39Out])
            {
                Mission39Matrix.RunReportsMatrix(theme, m39Out);
                dictionaries.RemoveAt(1);
                continue;
            }
            var bar = new QuickEntry();
            var normal = new ComboBox { IsEditable = true, Width = 130, Name = "Standard" };
            var panel = new StackPanel { Children = { bar, normal } };
            var boxes = new[] { "Mode", "Payee", "Category", "Subcategory", "Direction" }
                .Select(name => (ComboBox)bar.FindName("Entry" + name)).Append(normal).ToArray();
            var window = new Window { Content = panel, Width = 900, Height = 480, Top = 60, Left = 20 };
            panel.VerticalAlignment = VerticalAlignment.Bottom;
            window.Show();
            Pump();
            foreach (var width in new[] { 1024, 1280, 1366, 1920, 2560 })
            foreach (var scale in new[] { 1, 1.25, 1.5, 1.75, 2 })
            {
                panel.Width = width / scale;
                panel.UpdateLayout();
                if (Math.Abs(panel.ActualWidth - width / scale) > 1) throw new InvalidOperationException("layout");
                foreach (var box in boxes)
                {
                    cases++;
                    var toggle = (ToggleButton)box.Template.FindName("Toggle", box);
                    var popup = (Popup)box.Template.FindName("PART_Popup", box);
                    if (popup.Placement != (box == normal ? PlacementMode.Bottom : PlacementMode.Top))
                        throw new InvalidOperationException(box.Name);
                    // Probe pixel centers across the whole arrow button, including its left edge.
                    var missed = false;
                    for (double x = .5 / scale; x < 23; x += 1 / scale)
                    foreach (var y in new[] { 5, box.ActualHeight / 2, box.ActualHeight - 5 })
                    {
                        var hit = box.InputHitTest(new Point(box.ActualWidth - x, y)) as DependencyObject;
                        while (hit != null && hit != toggle) hit = VisualTreeHelper.GetParent(hit);
                        if (hit != toggle) missed = true;
                    }
                    if (missed)
                    {
                        Console.WriteLine($"{theme} {box.Name} width={width} scale={scale} missed");
                        failures++;
                    }
                }
            }
            panel.Width = double.NaN;
            window.Topmost = true;
            window.Activate();
            window.Focus();
            window.InvalidateMeasure();
            window.UpdateLayout();
            Pump();
            Exercise(boxes);
            window.Close();
            dictionaries.RemoveAt(1);
        }
        if (args is ["--advanced", _] or ["--mission33b", _] or ["--mission34", _] or ["--mission35", _] or ["--mission36", _] or ["--mission36-entry"] or ["--mission38", _] or ["--mission46", _] or ["--mission47", _] or ["--mission48", _]) return 0;
        Console.WriteLine($"Failed {failures}/{cases}");
        return failures == 0 ? 0 : 1;
    }

    static void Pump() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

    static void ClickArrow(ComboBox box, double fromRight)
    {
        // Start at the window to catch siblings or overlays intercepting the click.
        var window = Window.GetWindow(box);
        var point = box.TranslatePoint(new Point(box.ActualWidth - fromRight, box.ActualHeight / 2), window);
            var target = window.InputHitTest(point);
            foreach (var action in new[] { Mouse.MouseDownEvent, Mouse.MouseUpEvent })
            {
                target.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
                    { RoutedEvent = action });
                Pump();
            }
            Thread.Sleep(10);
            Pump();
    }

    static void Exercise(ComboBox[] boxes)
    {
        foreach (var box in boxes)
        {
            if (!box.IsEnabled)
            {
                if (box.IsDropDownOpen) throw new InvalidOperationException($"{box.Name}: disabled box opened");
                continue;
            }
            if (box.IsEditable) box.ItemsSource = new[] { "A", "B" };
            var popup = (Popup)box.Template.FindName("PART_Popup", box);
            void Check(bool condition, string action)
            {
                if (!condition) throw new InvalidOperationException($"{box.Name}: {action}");
            }
            void Press(Key key)
            {
                var target = (UIElement)Keyboard.FocusedElement;
                var args = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(target),
                    Environment.TickCount, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
                target.RaiseEvent(args);
                if (!args.Handled)
                {
                    args.RoutedEvent = Keyboard.KeyDownEvent;
                    target.RaiseEvent(args);
                }
                Pump();
            }

            for (int cycle = 0; cycle < 4; cycle++)
            {
                box.SelectedIndex = 0;
                if (cycle == 0) Window.GetWindow(box).Focus();
                else box.Focus();
                Pump();
                ClickArrow(box, new[] { 20, 11, 3, 18 }[cycle]);
                Pump();
                Check(box.IsDropDownOpen && popup.IsOpen, "open");
                Check(Mouse.Captured == box, "capture");
                Check(box.IsKeyboardFocusWithin, "focus");
                if (box is UpwardComboBox)
                    Check(popup.Child.PointToScreen(new Point()).Y < box.PointToScreen(new Point()).Y, "above");
                if (cycle == 0) Press(Key.Escape);
                if (cycle == 1)
                {
                    Press(Key.Down);
                    Press(Key.Enter);
                    Check(box.SelectedIndex == 1, "keyboard selection");
                }
                if (cycle == 2) ClickArrow(box, 11);
                if (cycle == 3)
                {
                    var item = (ComboBoxItem)box.ItemContainerGenerator.ContainerFromIndex(1);
                    var target = popup.Child.InputHitTest(item.TranslatePoint(
                        new Point(item.ActualWidth / 2, item.ActualHeight / 2), popup.Child));
                    target.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
                        { RoutedEvent = Mouse.MouseUpEvent });
                    Pump();
                    Check(box.SelectedIndex == 1, "mouse selection");
                }
                Pump();
                Check(!box.IsDropDownOpen && !popup.IsOpen && Mouse.Captured == null, "close");
            }
        }
    }
}
