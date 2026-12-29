using System.Windows.Input;

namespace Moneta.App;

public partial class MainWindow
{
    private void LoanSimulator_CanExecute(object sender, CanExecuteRoutedEventArgs e)
    {
        e.CanExecute = !_busy;
        e.Handled = true;
    }

    private void LoanSimulator_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        if (_busy || _workspace.IsLocked) return;
        new LoanWindow(_workspace.Model is { IsDemo: false } m ? m : null, _workspace.DisclosureWarning) { Owner = this }.ShowDialog();
        CommandManager.InvalidateRequerySuggested();
    }

    private void Rules_CanExecute(object sender, CanExecuteRoutedEventArgs e)
    {
        e.CanExecute = !_busy && _workspace.Model is { IsDemo: false };
        e.Handled = true;
    }

    private void Rules_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        if (_busy || _workspace.Model is not { IsDemo: false } model) return;
        new RulesWindow(_workspace, model) { Owner = this }.ShowDialog();
        QuickTransaction.RefreshSuggestions();
        CommandManager.InvalidateRequerySuggested();
    }
}
