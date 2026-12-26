using System.Windows;
using System.Windows.Input;
using Moneta.Core.Presentation;

namespace Moneta.App;

public partial class MainWindow
{
    private void References_CanExecute(object sender, CanExecuteRoutedEventArgs e)
    {
        e.CanExecute = !_busy && _workspace.Model is { IsDemo: false };
        e.Handled = true;
    }

    private void References_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        if (_busy || _workspace.Model is not { IsDemo: false } model) return;
        var kind = e.Parameter switch
        {
            "Category" => ReferenceKind.Category,
            "PaymentMethod" => ReferenceKind.PaymentMethod,
            _ => ReferenceKind.Payee
        };
        new ReferencesWindow(model, kind, allowTextExport: !_workspace.IsProtected) { Owner = this }.ShowDialog();
        QuickTransaction.RefreshSuggestions();
        CommandManager.InvalidateRequerySuggested();
    }

    private void Calculator_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        if (_busy) return;
        new CalculatorWindow { Owner = this }.ShowDialog();
    }

    private void Notes_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        if (_busy) return;
        if (_workspace.IsProtected)
            MonetaDialog.Show(this, L.Get("Security.NotesExternalWarning"), L.Get("Notes.Title"), DialogButtons.Ok, DialogKind.Information);
        new NotesWindow { Owner = this }.ShowDialog();
    }

    private void CheckNumbering_CanExecute(object sender, CanExecuteRoutedEventArgs e)
    {
        e.CanExecute = !_busy && _workspace.Model is { IsDemo: false, Accounts.Count: > 0 };
        e.Handled = true;
    }

    private void CheckNumbering_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        if (_busy || _workspace.Model is not { IsDemo: false, Accounts.Count: > 0 } model) return;
        if (_workspace.IsProtected)
        {
            MonetaDialog.Show(this, L.Get("Security.PreferencesProtectedNotice"), L.Get("CheckNumbering.Title"), DialogButtons.Ok, DialogKind.Information);
            return;
        }
        new CheckNumberingWindow(model) { Owner = this }.ShowDialog();
        QuickTransaction.RefreshSuggestions();
        CommandManager.InvalidateRequerySuggested();
    }
}
