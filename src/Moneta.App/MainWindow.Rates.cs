using System.Windows;
using Moneta.Core;
using System.Windows.Input;

namespace Moneta.App;

public partial class MainWindow
{
    private void Rates_Changed(object? sender, EventArgs e)
    {
        if (Dispatcher.HasShutdownStarted) return;
        Dispatcher.BeginInvoke(() =>
        {
            ApplyRateState();
            CommandManager.InvalidateRequerySuggested();
        });
    }

    private void ApplyRateState()
    {
        if (_workspace.Model is not { } model) return;
        model.SetRateResolver(static (source, target) =>
        {
            var bank = OfficialRatePolicy.Resolve(source, target, App.SelectedRateProvider);
            var state = App.Rates.StateFor(bank);
            var today = App.Rates.Today;
            var rates = state.Rates is { } set && set.Provider == bank && set.EffectiveDate <= today &&
                today.DayNumber - set.EffectiveDate.DayNumber <= RateRules.MaximumAgeDays ? set : null;
            return new(rates, bank, today, state.FromCache, state.Message, state.PublicationRejected);
        });
    }

    private async void ShowRates_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        using var session = App.CreateRateSession();
        var window = new RatesWindow(session, _workspace.Model?.DisplayCurrencies) { Owner = this };
        _ = session.SelectAsync(App.SelectedRateProvider, App.Rates.Today);
        window.ShowDialog();
        // A historical date belongs to the tool. The register continues to show today's estimate.
        if (!App.Rates.IsRefreshing)
            await App.Rates.LoadAsync(false);
    }

    private void RefreshRates_CanExecute(object sender, CanExecuteRoutedEventArgs e)
    {
        e.CanExecute = !_busy && !App.Rates.IsRefreshing;
        e.Handled = true;
    }

    private async void RefreshRates_Executed(object sender, ExecutedRoutedEventArgs e) =>
        await App.Rates.LoadAsync(true, force: true);
}
