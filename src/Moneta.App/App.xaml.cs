using System.Globalization;
using System.Windows;
using Moneta.Core.Presentation;
using Moneta.Infrastructure;
using Moneta.Core;
using Moneta.Infrastructure.ExchangeRates;
using Moneta.Updates;

namespace Moneta.App;

public partial class App : Application
{
    private Mutex? _running;
    private FileActivation? _fileActivation;
    public static ThemeController ThemeController { get; } = new();
    public static SettingsStore Settings { get; } = new();
    private static readonly OfficialRateClient[] RateClients = RateProviders.All.Select(info => new OfficialRateClient(info.Provider)).ToArray();
    internal static readonly ProviderRateCache RateCache = new();
    public static CurrentRates Rates { get; } = new(RateProviders.All.ToDictionary(info => info.Provider, _ => CreateRateSession()));
    internal static ExchangeRateSession CreateRateSession() => new(RateCache, RateClients);
    public static HistoricalValuation HistoricalFx { get; } = new(new HistoricalRateResolver(RateCache, RateClients), byPair: true, currentPreferences: () => Settings.Current.RatePairs);
    public static RateProvider SelectedRateProvider => Settings.Current.RateSource == "CBR" ? RateProvider.Cbr : RateProvider.Nbrb;
    internal static int RatePreferencesRevision { get; private set; }

    internal static async Task LoadNeededRates(IEnumerable<string> source, string target, bool force = false,
        CancellationToken token = default)
    {
        var settings = Settings.Current;
        var automatic = settings.RefreshRatesAtStartup && Settings.LoadError is null;
        var pairs = OfficialRatePolicy.NeededFor(source, target, SelectedRateProvider, settings.RatePairs);
        var primary = pairs.Select(item => item.Route.Primary).Distinct().ToArray();
        await Rates.LoadAsync(automatic, force, primary, token);
        if (token.IsCancellationRequested) return;
        var fallback = pairs.Where(item => item.Route.Fallback.HasValue &&
            (Rates.StateFor(item.Route.Primary).Rates is not { } rates || !OfficialRatePolicy.ContainsPair(rates, item.Code, target)))
            .Select(item => item.Route.Fallback!.Value).Distinct().Except(primary).ToArray();
        await Rates.LoadAsync(automatic, force, fallback, token);
    }

    public static bool ChangeTheme(string mode) =>
        SaveSettings(Settings.Current with { Theme = mode });

    public static bool SaveSettings(LocalSettings settings, Window? owner = null)
    {
        var previous = Settings.Current;
        try
        {
            Settings.Save(settings);
        }
        catch (SettingsException ex)
        {
            ShowSettingsError(ex.Message, owner);
            return false;
        }

        ThemeController.Apply(settings.Theme);
        ApplyLanguage(settings.Language);
        if (previous.RateSource != settings.RateSource || !ReferenceEquals(previous.RatePairs, settings.RatePairs) ||
            previous.RefreshRatesAtStartup != settings.RefreshRatesAtStartup)
        {
            RatePreferencesRevision++;
            Rates.NotifyPreferenceChanged();
        }
        return true;
    }

    internal static void SaveWindowGeometry(double left, double top, double width, double height, bool maximized)
    {
        try
        {
            Settings.Save(Settings.Current with
            {
                WindowLeft = left,
                WindowTop = top,
                WindowWidth = width,
                WindowHeight = height,
                WindowMaximized = maximized
            });
        }
        catch (SettingsException)
        {
            // Window placement must never prevent closing a document or the application.
        }
    }

    private static void ShowSettingsError(string message, Window? owner = null) =>
        MonetaDialog.Show(owner ?? Current?.MainWindow, message, L.Get("App.LocalPreferencesMoneta"), kind: DialogKind.Warning);

    internal static void ApplyLanguage(string language)
    {
        var culture = CultureInfo.GetCultureInfo(L.ResolveLanguage(language));
        CultureInfo.DefaultThreadCurrentCulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;
        L.SetLanguage(culture.Name);
    }

    protected override async void OnStartup(StartupEventArgs e)
    {
        string? settingsError = null;
        try
        {
            Settings.Load();
        }
        catch (SettingsException ex)
        {
            settingsError = ex.Message;
        }

        ApplyLanguage(Settings.Current.Language);
        base.OnStartup(e);
        ThemeController.Apply(Settings.Current.Theme);

        var activation = _fileActivation = new FileActivation();
        var path = e.Args.Length == 1 && !e.Args[0].StartsWith("--", StringComparison.Ordinal) ? e.Args[0] : string.Empty;
        if (!activation.IsPrimary)
        {
            if (!await activation.ForwardAsync(path))
                MonetaDialog.Show(null, L.Get("FileActivation.HandoffFailed"), L.Get("FileActivation.Title"), kind: DialogKind.Warning);
            Shutdown();
            return;
        }

        _running = new Mutex(false, UpdateChannel.RunningMutex);
        var window = new MainWindow();
        MainWindow = window;
        window.Show();
        activation.Listen(request => Dispatcher.InvokeAsync(() => window.QueueActivation(request)).Task);
        if (path.Length > 0) window.QueueActivation(path);
        window.InitializeUpdates(e.Args);
        if (settingsError is not null)
        {
            ShowSettingsError(settingsError, MainWindow);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Rates.Dispose();
        foreach (var client in RateClients) client.Dispose();
        ThemeController.Dispose();
        _fileActivation?.Dispose();
        _running?.Dispose();
        base.OnExit(e);
    }
}
