using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Moneta.Core;
using Moneta.Infrastructure.Storage;

namespace Moneta.App;

public partial class SettingsWindow : Window
{
    private readonly Action? _history;
    private readonly Func<string>? _backupInformation;

    public SettingsWindow(Func<string>? backupInformation = null, Action? history = null)
    {
        _history = history;
        _backupInformation = backupInformation;
        InitializeComponent();
        var settings = App.Settings.Current;
        LanguageChoice.SelectedIndex = settings.Language == L.English ? 1 : 0;
        Loaded += ReadLastRetrievals;
        App.Rates.Changed += RatesChanged;
        Closed += (_, _) =>
        {
            App.Rates.Changed -= RatesChanged;
            App.ApplyLanguage(App.Settings.Current.Language);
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

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (ThemeChoice.SelectedItem is not ComboBoxItem { Tag: string theme } ||
            LanguageChoice.SelectedItem is not ComboBoxItem { Tag: string language } ||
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
            CheckUpdatesAtStartup = CheckUpdates.IsChecked == true,
            RefreshRatesAtStartup = RefreshRates.IsChecked == true,
            RefreshRatesAtStartupChosen = true,
            RateSource = rateSource,
            Backups = backups
        };
        if (App.SaveSettings(settings, this))
        {
            DialogResult = true;
        }
    }

    private void LanguageChoice_SelectionChanged(object sender, SelectionChangedEventArgs args)
    {
        if (IsLoaded && LanguageChoice.SelectedItem is ComboBoxItem { Tag: string language })
        {
            App.ApplyLanguage(language);
            RefreshLanguageLabels();
        }
    }

    private readonly Dictionary<RateProvider, OfficialRateSet?> _last = [];

    private async void ReadLastRetrievals(object sender, RoutedEventArgs args)
    {
        foreach (var bank in Enum.GetValues<RateProvider>())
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
        RatesInformation.Text = string.Join("\n\n", Enum.GetValues<Moneta.Core.RateProvider>().Select(bank =>
        {
            var state = App.Rates.StateFor(bank);
            var name = Moneta.Core.RateRules.ProviderName(bank);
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
