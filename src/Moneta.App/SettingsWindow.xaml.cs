using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Moneta.Core;
using Moneta.Core.Presentation;
using Moneta.Infrastructure.Storage;

namespace Moneta.App;

public partial class SettingsWindow : Window
{
    private sealed record FormatChoice(string Code, string Label);
    private readonly Action? _history;
    private readonly Func<string>? _backupInformation;
    private readonly RateProvider[] _relevantProviders;
    private bool _updatingLocale;
    private bool _previewedLocale;

    public SettingsWindow(Func<string>? backupInformation = null, Action? history = null)
    {
        _history = history;
        _backupInformation = backupInformation;
        InitializeComponent();
        var settings = App.Settings.Current;
        _relevantProviders = ResolveRelevantProviders(settings);
        _updatingLocale = true;
        try
        {
            LanguageChoice.ItemsSource = L.SupportedLanguages;
            LanguageChoice.SelectedValue = L.ResolveLanguage(settings.Language);
            PopulateRegionalFormats(L.ResolveRegionalFormat(settings.RegionalFormat));
        }
        finally { _updatingLocale = false; }
        Loaded += ReadLastRetrievals;
        App.Rates.Changed += RatesChanged;
        Closed += (_, _) =>
        {
            App.Rates.Changed -= RatesChanged;
            if (_previewedLocale)
                App.ApplyLocale(App.Settings.Current.Language, App.Settings.Current.RegionalFormat);
        };
        ThemeChoice.SelectedIndex = settings.Theme == "Dark" ? 1 : 0;
        CheckUpdates.IsChecked = settings.CheckUpdatesAtStartup;
        RefreshRates.IsChecked = settings.RefreshRatesAtStartup;
        RateSourceChoice.SelectedIndex = settings.RateSource == "CBR" ? 1 : 0;
        var backups = settings.Backups;
        AutomaticBackup.IsChecked = backups.Enabled;
        BackupAfterSave.IsChecked = backups.AfterSave;
        BackupDaily.IsChecked = backups.Daily;
        BackupInterval.Text = backups.IntervalMinutes.ToString(CultureInfo.InvariantCulture);
        BackupRetention.Text = backups.VersionsToKeep.ToString(CultureInfo.InvariantCulture);
        BackupDestination.Text = backups.DirectoryPath ?? "";
        BackupHistory.IsEnabled = _history is not null;
        RefreshLanguageLabels();
        SettingsPath.Text = App.Settings.FilePath;
        if (App.Settings.LoadError is { } error)
        {
            LoadWarning.Text = error;
            LoadWarning.Visibility = Visibility.Visible;
        }
    }

    private static RateProvider[] ResolveRelevantProviders(LocalSettings settings)
    {
        var providers = new HashSet<RateProvider> { RateProvider.Nbrb, RateProvider.Cbr };
        foreach (var loaded in App.Rates.LoadedProviders) providers.Add(loaded);
        foreach (var route in settings.RatePairs.Values)
        {
            providers.Add(route.Primary);
            if (route.Fallback is { } fb) providers.Add(fb);
        }
        var active = settings.ActiveCurrencyCodes;
        if (active.Count > 1)
        {
            var disabled = App.DisabledRateProviders();
            var anchor = active[0];
            foreach (var item in OfficialRatePolicy.NeededFor(active, anchor, App.SelectedRateProvider, settings.RatePairs, disabled))
            {
                providers.Add(item.Route.Primary);
                if (item.Route.Fallback is { } fb) providers.Add(fb);
            }
        }
        return providers.OrderBy(p => (int)p).ToArray();
    }

    private void PopulateRegionalFormats(string selectedCode)
    {
        var items = L.SupportedRegionalFormats
            .Select(option => new FormatChoice(option.Code, L.FormatRegionalOptionLabel(option)))
            .ToArray();
        RegionalFormatChoice.ItemsSource = items;
        RegionalFormatChoice.SelectedValue = L.ResolveRegionalFormat(selectedCode);
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (ThemeChoice.SelectedItem is not ComboBoxItem { Tag: string theme } ||
            LanguageChoice.SelectedValue is not string language ||
            RegionalFormatChoice.SelectedValue is not string regionalFormat ||
            RateSourceChoice.SelectedItem is not ComboBoxItem { Tag: string rateSource })
        {
            return;
        }

        if (!int.TryParse(BackupInterval.Text, NumberStyles.None, CultureInfo.InvariantCulture, out var minutes) ||
            !int.TryParse(BackupRetention.Text, NumberStyles.None, CultureInfo.InvariantCulture, out var retention))
        {
            ReportBackupInput(L.Get("SettingsWindow.EnterIntegerNumbersForIntervalAndRetention"));
            return;
        }
        var backups = new BackupPolicy
        {
            Enabled = AutomaticBackup.IsChecked == true,
            AfterSave = BackupAfterSave.IsChecked == true,
            Daily = BackupDaily.IsChecked == true,
            IntervalMinutes = minutes,
            VersionsToKeep = retention,
            DirectoryPath = string.IsNullOrWhiteSpace(BackupDestination.Text) ? null : BackupDestination.Text.Trim()
        };
        try { backups.Validate(); }
        catch (ArgumentException error) { ReportBackupInput(error.Message); return; }
        var settings = App.Settings.Current with
        {
            Theme = theme,
            Language = language,
            RegionalFormat = regionalFormat,
            CheckUpdatesAtStartup = CheckUpdates.IsChecked == true,
            RefreshRatesAtStartup = RefreshRates.IsChecked == true,
            RefreshRatesAtStartupChosen = true,
            RateSource = rateSource,
            Backups = backups
        };
        if (App.SaveSettings(settings, this))
        {
            _previewedLocale = false;
            DialogResult = true;
        }
    }

    private void LanguageChoice_SelectionChanged(object sender, SelectionChangedEventArgs args)
    {
        if (!IsLoaded || _updatingLocale || LanguageChoice.SelectedValue is not string language) return;
        var currentFormat = RegionalFormatChoice.SelectedValue as string ?? L.RegionalFormat;
        _previewedLocale = true;
        _updatingLocale = true;
        try
        {
            App.ApplyLocale(language, currentFormat);
            PopulateRegionalFormats(currentFormat);
        }
        finally { _updatingLocale = false; }
        RefreshLanguageLabels();
    }

    private void RegionalFormatChoice_SelectionChanged(object sender, SelectionChangedEventArgs args)
    {
        if (!IsLoaded || _updatingLocale || RegionalFormatChoice.SelectedValue is not string format) return;
        var currentLang = LanguageChoice.SelectedValue as string ?? L.Culture.Name;
        _previewedLocale = true;
        App.ApplyLocale(currentLang, format);
        RefreshLanguageLabels();
    }

    private readonly Dictionary<RateProvider, OfficialRateSet?> _last = [];

    private async void ReadLastRetrievals(object sender, RoutedEventArgs args)
    {
        foreach (var bank in _relevantProviders)
        {
            try { _last[bank] = await Task.Run(() => App.RateCache.LastRetrieved(bank)); }
            catch (RateException) { continue; } // The session reports cache errors independently.
            if (!IsLoaded) return;
            RefreshRateLabels();
        }
    }

    private void RatesChanged(object? sender, EventArgs args) =>
        Dispatcher.BeginInvoke(() => { if (IsVisible) RefreshRateLabels(); });

    private void RefreshRateLabels()
    {
        RatesInformation.Text = string.Join("\n\n", _relevantProviders.Select(bank =>
        {
            var state = App.Rates.StateFor(bank);
            var name = RateRules.ProviderName(bank);
            var latest = _last.GetValueOrDefault(bank);
            if (latest is null || state.Rates?.RetrievedUtc > latest.RetrievedUtc) latest = state.Rates;
            return (latest is { } rates
                ? L.Format("Fx.Status", name, rates.EffectiveDate, rates.RetrievedUtc.ToLocalTime())
                : name + " · " + L.Get("SettingsWindow.NoApplicableExchangeRateLoaded")) +
                (state.Rates is { } current && current.EffectiveDate != latest?.EffectiveDate
                    ? " · " + L.Format("RateDisplay.SourceAndDate", name, current.EffectiveDate) : "") + "\n" + state.Message;
        }));
    }

    private void RefreshLanguageLabels()
    {
        var sampleDate = new DateOnly(2026, 12, 31).ToString(L.DatePattern, L.FormatCulture);
        var euro = CurrencyCatalog.TryGet("EUR", out var def) ? def!.ToCurrency() : new Currency("EUR", "Euro", 2);
        var sampleAmount = MoneyFormatter.Format(-1234.56m, euro);
        FormatPreview.Text = L.Format("Settings.FormatExample", sampleDate, sampleAmount, L.FormatCulture.Name);
        BackupDefaultPath.Text = L.Get("SettingsWindow.ByDefault") + new BackupPolicy().Destination;
        BackupInformation.Text = _backupInformation?.Invoke() ?? "";
        RefreshRateLabels();
    }

    private void ReportBackupInput(string error)
    {
        BackupValidation.Text = error;
        if (BackupValidation.Parent is FrameworkElement element)
            element.BringIntoView();
    }

    private void BrowseBackups_Click(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFolderDialog { Title = L.Get("SettingsWindow.DestinationOfMonetaBackups") };
        if (picker.ShowDialog(this) == true) BackupDestination.Text = picker.FolderName;
    }

    private void BackupHistory_Click(object sender, RoutedEventArgs e) => _history?.Invoke();
}
