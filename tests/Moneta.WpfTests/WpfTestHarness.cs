using System.IO;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moneta.App;
using Moneta.Core;
using MonetaApp = Moneta.App.App;

namespace Moneta.WpfTests;

/// <summary>
/// Isolated single-STA-thread WPF test host.
/// Guarantees zero access to %LOCALAPPDATA%\Moneta, real settings.json, real notes.txt,
/// or any personal user folder.
/// </summary>
[TestClass]
public static class WpfTestHarness
{
    private static readonly string Root = Path.Combine(
        Path.GetTempPath(), "MonetaWpfTests-" + Guid.NewGuid().ToString("N"));
    private static Thread? _staThread;
    private static Dispatcher? _dispatcher;
    private static Exception? _startupError;

    public static Currency Eur { get; } = new CurrencyRegistry().Get("EUR");

    [AssemblyInitialize]
    public static void AssemblyInit(TestContext _)
    {
        Directory.CreateDirectory(Root);
        var ready = new ManualResetEventSlim(false);
        _staThread = new Thread(() =>
        {
            try
            {
                var settingsPath = Path.Combine(Root, "assembly-settings.json");
                MonetaApp.UseSettingsStoreForTests(new SettingsStore(settingsPath));
                L.SetLocale(L.French, L.French);

                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                var dicts = app.Resources.MergedDictionaries;
                dicts.Add(new ResourceDictionary
                {
                    Source = new Uri("/Moneta.App;component/Themes/Controls.xaml", UriKind.Relative)
                });
                dicts.Add(new ResourceDictionary
                {
                    Source = new Uri("/Moneta.App;component/Themes/Light.xaml", UriKind.Relative)
                });

                _dispatcher = Dispatcher.CurrentDispatcher;
                ready.Set();
                Dispatcher.Run();
            }
            catch (Exception ex)
            {
                _startupError = ex;
                ready.Set();
            }
        })
        {
            IsBackground = true,
            Name = "Moneta.WpfTests.STA"
        };
        _staThread.SetApartmentState(ApartmentState.STA);
        _staThread.Start();
        if (!ready.Wait(TimeSpan.FromSeconds(15)))
            throw new TimeoutException("WPF STA test host failed to start within 15s.");
        if (_startupError is not null)
            ExceptionDispatchInfo.Capture(_startupError).Throw();
    }

    [AssemblyCleanup]
    public static void AssemblyCleanup()
    {
        if (_dispatcher is { HasShutdownStarted: false } dispatcher)
        {
            dispatcher.InvokeShutdown();
            _staThread?.Join(TimeSpan.FromSeconds(5));
        }
        try
        {
            if (Directory.Exists(Root)) Directory.Delete(Root, recursive: true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    public static string CreateIsolatedTestDir(string prefix, out SettingsStore settingsStore)
    {
        var dir = Path.Combine(Root, prefix + "-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        var settingsPath = Path.Combine(dir, "settings.json");
        settingsStore = new SettingsStore(settingsPath);
        settingsStore.Load();
        MonetaApp.UseSettingsStoreForTests(settingsStore);
        var localMoneta = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Moneta");
        Assert.IsFalse(
            Path.GetFullPath(MonetaApp.Settings.FilePath).StartsWith(Path.GetFullPath(localMoneta), StringComparison.OrdinalIgnoreCase),
            "Test safety violation: App.Settings must never point to user's personal Moneta folder.");
        return dir;
    }

    public static void RunOnSta(Action action, int timeoutSeconds = 15)
    {
        var dispatcher = _dispatcher ?? throw new InvalidOperationException("WPF STA host not initialized.");
        Exception? failure = null;
        var done = new ManualResetEventSlim(false);
        dispatcher.BeginInvoke(() =>
        {
            try { action(); }
            catch (Exception ex) { failure = ex; }
            finally { done.Set(); }
        });
        if (!done.Wait(TimeSpan.FromSeconds(timeoutSeconds)))
            throw new TimeoutException($"WPF STA test action timed out after {timeoutSeconds}s (possible UI deadlock or unexpected modal dialog).");
        if (failure is not null)
            ExceptionDispatchInfo.Capture(failure).Throw();
    }

    public static void RunOnStaAsync(Func<Task> action, int timeoutSeconds = 20)
    {
        var dispatcher = _dispatcher ?? throw new InvalidOperationException("WPF STA host not initialized.");
        Exception? failure = null;
        var done = new ManualResetEventSlim(false);
        dispatcher.BeginInvoke(async () =>
        {
            try { await action(); }
            catch (Exception ex) { failure = ex; }
            finally { done.Set(); }
        });
        if (!done.Wait(TimeSpan.FromSeconds(timeoutSeconds)))
            throw new TimeoutException($"WPF STA async test timed out after {timeoutSeconds}s (possible UI deadlock or blocking modal).");
        if (failure is not null)
            ExceptionDispatchInfo.Capture(failure).Throw();
    }

    public static void PumpDispatcher(DispatcherPriority priority = DispatcherPriority.ApplicationIdle)
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(priority, new DispatcherOperationCallback(_ =>
        {
            frame.Continue = false;
            return null;
        }), null);
        Dispatcher.PushFrame(frame);
    }

    public static void SetTheme(string theme)
    {
        var dicts = Application.Current.Resources.MergedDictionaries;
        dicts.Clear();
        dicts.Add(new ResourceDictionary
        {
            Source = new Uri($"/Moneta.App;component/Themes/{theme}.xaml", UriKind.Relative)
        });
        dicts.Add(new ResourceDictionary
        {
            Source = new Uri("/Moneta.App;component/Themes/Controls.xaml", UriKind.Relative)
        });
    }
}
