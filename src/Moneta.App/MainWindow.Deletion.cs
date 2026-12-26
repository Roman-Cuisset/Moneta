using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Moneta.Core;
using Moneta.Core.Presentation;

namespace Moneta.App;

public partial class MainWindow
{
    private void DeleteTransaction_CanExecute(object sender, CanExecuteRoutedEventArgs e)
    {
        e.CanExecute = CanEditLedger && TransactionsGrid.SelectedItems.Count > 0;
        e.Handled = true;
    }

    private void Register_DeleteKeyDown(object sender, KeyEventArgs e)
    {
        if (AdvancedKey(e)) return;
        if (e.Key != Key.Delete || Keyboard.Modifiers is not (ModifierKeys.None or ModifierKeys.Control)) return;
        if (IsTextEditing(e.OriginalSource as DependencyObject, TransactionsGrid)) return;

        e.Handled = true;
        if (!e.IsRepeat && WindowCommands.DeleteTransaction.CanExecute(null, TransactionsGrid))
            WindowCommands.DeleteTransaction.Execute(null, TransactionsGrid);
    }

    private void DeleteTransaction_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        if (!CanEditLedger || _workspace.Model is not { } model) return;
        var rows = TransactionsGrid.SelectedItems.OfType<LedgerRow>().ToArray();
        if (rows.Length == 0) return;
        if (rows.Any(r => _workspace.GetAttachmentCount(r.Transaction.Id) > 0))
        {
            MonetaDialog.Show(this, L.Get("Attachments.DeleteBlockedMessage"),
                L.Get("MainWindow.MonetaDiscontinuedDeletion"), DialogButtons.Ok, DialogKind.Warning);
            return;
        }
        var selection = rows.Select(row => new TransactionSelection(row.Transaction.Id, row.Transaction.Revision)).ToArray();
        try
        {
            var impact = model.DescribeDeletion(selection);
            var message = L.Format("LedgerDeletion.Confirm", impact.SelectedRows, impact.AffectedRows);
            if (rows.Length == 1) message += $"\n{rows[0].Transaction.Label} · {rows[0].DateText}";
            if (impact.Transfers > 0) message += "\n\n" + L.Format("LedgerDeletion.Transfers", impact.Transfers, impact.Fees);
            if (impact.MarkedRows > 0) message += "\n\n" + L.Format("LedgerDeletion.Marked", impact.MarkedRows);
            message += "\n\n" + L.Get("LedgerDeletion.SaveDraft");
            if (MonetaDialog.Show(this, message, L.Get("MainWindow.MonetaConfirmDeletion"),
                DialogButtons.YesNo, DialogKind.Destructive) != DialogChoice.Yes) return;
            model.DeleteTransactions(selection);
        }
        catch (Exception error) when (IsLedgerError(error))
        {
            MonetaDialog.Show(this, L.Get("LedgerDeletion.NoneDeleted") + "\n\n" + error.Message,
                L.Get("MainWindow.MonetaDiscontinuedDeletion"), DialogButtons.Ok, DialogKind.Warning);
        }
        finally { CommandManager.InvalidateRequerySuggested(); }
    }
}
