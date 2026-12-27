using System.Windows.Input;
using Moneta.Core;

namespace Moneta.App;

public partial class MainWindow
{
    private void Investments_CanExecute(object sender, CanExecuteRoutedEventArgs e)
    {
        e.CanExecute = !_busy && _workspace.CanSave;
        e.Handled = true;
    }

    private void Investments_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        if (_workspace.CanSave) CreateInvestmentsWindow().ShowDialog();
    }

    private InvestmentTrade? LinkedInvestment()
    {
        var model = _workspace.Model;
        return model?.SelectedRow?.Transaction.Id is { } id
            ? model.Investments.Trades.SingleOrDefault(item => item.LedgerId == id) : null;
    }

    private void LinkedInvestment_CanExecute(object sender, CanExecuteRoutedEventArgs e)
    {
        e.CanExecute = !_busy && _workspace.CanSave && LinkedInvestment() is not null;
        e.Handled = true;
    }

    private void LinkedInvestment_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        if (LinkedInvestment() is not { } item) return;
        var window = CreateInvestmentsWindow();
        window.SelectTrade(item);
        window.ShowDialog();
    }

    private InvestmentsWindow CreateInvestmentsWindow()
    {
        InvestmentsWindow? window = null;
        window = new InvestmentsWindow(_workspace, () => SaveAsync(dialogOwner: window),
            () => LockNowAsync()) { Owner = this };
        return window;
    }
}
