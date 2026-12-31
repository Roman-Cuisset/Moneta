using System.Windows;
using Moneta.Core;
using System.Windows.Input;

namespace Moneta.App;

public partial class MainWindow
{
    private CancellationTokenSource? _rateSelection;
    private string? _rateSelectionKey;

    private async void RateTarget_Changed(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (_workspace.Model is not { DisplayCurrency: { } target } model)
        {
            _rateSelectionKey = null;
            _rateSelection?.Cancel();
            return;
        }
        var codes = model.VisibleAccounts.Select(account => account.CurrencyCode).Distinct().Order().ToArray();
        var key = App.Rates.Today.ToString("O") + "|" + App.RatePreferencesRevision + "|" + target.Code + "|" + string.Join(",", codes);
        if (_rateSelectionKey == key) return;
        _rateSelectionKey = key;
        _rateSelection?.Cancel();
        using var request = new CancellationTokenSource();
        _rateSelection = request;
        try
        {
            await Task.Delay(150, request.Token);
            await App.LoadNeededRates(codes, target.Code, token: request.Token);
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        finally { if (_rateSelection == request) _rateSelection = null; }
    }

    private void ManageRateSources_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _workspace.IsLocked) return;
        var choices = _workspace.Model?.DisplayCurrencies as IEnumerable<Currency> ??
            CurrencyCatalog.Choices(App.Settings.Current.ActiveCurrencyCodes);
        new RateSourcesWindow(choices) { Owner = this }.ShowDialog();
        _rateSelectionKey = null;
        RateTarget_Changed(this, new(nameof(Moneta.Core.Presentation.MainViewModel.DisplayCurrency)));
    }

    private void ManageCurrencies_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _workspace.IsLocked) return;
        var model = _workspace.Model;
        var required = (model?.Accounts.Select(account => account.CurrencyCode) ?? [])
            .Concat(model?.Budgets.Select(budget => budget.CurrencyCode) ?? []).ToHashSet(StringComparer.Ordinal);
        var window = new ActiveCurrenciesWindow(App.Settings.Current.ActiveCurrencyCodes, required) { Owner = this };
        if (window.ShowDialog() != true) return;
        model?.SetActiveCurrencies(App.Settings.Current.ActiveCurrencyCodes);
        if (_workspace.SavedSnapshot is { } snapshot) _searchWindow?.UpdateCurrencies(snapshot);
    }

    private void Rates_Changed(object? sender, EventArgs e)
    {
        if (Dispatcher.HasShutdownStarted) return;
        Dispatcher.BeginInvoke(() =>
        {
            RateActivityProgress.Visibility = App.Rates.IsRefreshing ? Visibility.Visible : Visibility.Collapsed;
            ApplyRateState();
            CommandManager.InvalidateRequerySuggested();
        });
    }

    private void ApplyRateState()
    {
        if (_workspace.Model is not { } model) return;
        model.SetRateResolver(static (source, target) =>
        {
            var route = OfficialRatePolicy.Route(source, target, App.SelectedRateProvider, App.Settings.Current.RatePairs, App.DisabledRateProviders());
            var today = App.Rates.Today;
            OfficialRateSet? Usable(RateSessionState state) => state.Rates is { } set && set.Provider == state.Provider &&
                set.EffectiveDate <= today && today.DayNumber - set.EffectiveDate.DayNumber <= RateRules.MaximumAgeDays &&
                OfficialRatePolicy.ContainsPair(set, source, target) ? set : null;
            var state = App.Rates.StateFor(route.Primary);
            var rates = Usable(state);
            if (rates is null && route.Fallback is { } fallback)
            {
                var secondary = App.Rates.StateFor(fallback);
                if (Usable(secondary) is { } candidate)
                    return new(candidate, fallback, today, secondary.FromCache,
                        L.Format("RateSources.FallbackUsed", RateRules.ProviderName(route.Primary), RateRules.ProviderName(fallback)) +
                            " " + secondary.Message, secondary.PublicationRejected);
            }
            return new(rates, route.Primary, today, state.FromCache, state.Message, state.PublicationRejected);
        });
    }

    private void ShowRates_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        using var session = App.CreateRateSession();
        var window = new RatesWindow(session, _workspace.Model?.DisplayCurrencies ??
            (IEnumerable<Currency>)CurrencyCatalog.Choices(App.Settings.Current.ActiveCurrencyCodes)) { Owner = this };
        _ = session.SelectAsync(App.SelectedRateProvider, App.Rates.Today);
        window.ShowDialog();
        // A historical date belongs to the tool. The register continues to show today's estimate.
        RateTarget_Changed(this, new(nameof(Moneta.Core.Presentation.MainViewModel.DisplayCurrency)));
    }

    private void RefreshRates_CanExecute(object sender, CanExecuteRoutedEventArgs e)
    {
        e.CanExecute = !_busy && !App.Rates.IsRefreshing;
        e.Handled = true;
    }

    private async void RefreshRates_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        if (_workspace.Model is { DisplayCurrency: { } target } model)
            await App.LoadNeededRates(model.VisibleAccounts.Select(account => account.CurrencyCode), target.Code, force: true);
        else ShowRates_Executed(sender, e);
    }
}
