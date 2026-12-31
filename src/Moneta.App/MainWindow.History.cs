using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Moneta.Core.Presentation;

namespace Moneta.App;

public partial class MainWindow
{
    private void DraftHistory_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var operation = key switch { Key.F10 => "LoadPayee", Key.F3 => "ExtraValues", _ => null };
        if (operation is not null && Keyboard.Modifiers == ModifierKeys.None &&
            WindowCommands.Advanced.CanExecute(operation, this))
        {
            e.Handled = true;
            if (!e.IsRepeat) WindowCommands.Advanced.Execute(operation, this);
            return;
        }
        var command = (Keyboard.Modifiers, key) switch
        {
            (ModifierKeys.Control, Key.Z) => WindowCommands.FinancialUndo,
            (ModifierKeys.Control, Key.Y) => WindowCommands.FinancialRedo,
            (ModifierKeys.Control | ModifierKeys.Shift, Key.Z) => WindowCommands.FinancialRedo,
            _ => null
        };
        if (command is null || IsTextEditing(e.OriginalSource as DependencyObject, this)) return;
        e.Handled = true;
        if (!e.IsRepeat && command.CanExecute(null, this)) command.Execute(null, this);
    }

    private static bool IsTextEditing(DependencyObject? origin, DependencyObject root)
    {
        for (; origin is not null && origin != root;
             origin = origin is Visual ? VisualTreeHelper.GetParent(origin) : LogicalTreeHelper.GetParent(origin))
            if (origin is TextBoxBase or PasswordBox or ComboBox { IsEditable: true }) return true;
        return false;
    }

    private void DraftHistory_CanExecute(object sender, CanExecuteRoutedEventArgs e)
    {
        e.CanExecute = !_busy && _workspace.Model is { IsApplyingDraftHistory: false } model &&
            (e.Command == WindowCommands.FinancialUndo ? model.CanUndoDraft : model.CanRedoDraft);
        e.Handled = true;
    }

    private void DraftHistory_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        e.Handled = true;
        if (_busy || _workspace.Model is not { IsApplyingDraftHistory: false } model) return;
        var undo = e.Command == WindowCommands.FinancialUndo;
        var title = L.Get(undo ? "UndoRedo.Undo" : "UndoRedo.Redo");
        try
        {
            if (model.DraftHistoryChangesAccountCurrencyOrRemovesAccount(undo, QuickTransaction.HasUnvalidatedInputFor))
            {
                MonetaDialog.Show(this, L.Get("UndoRedo.QuickInput"), title, kind: DialogKind.Warning);
                return;
            }
            bool applied;
            using (QuickTransaction.SuppressPrefill())
                applied = undo ? model.UndoDraft() : model.RedoDraft();
            if (!applied) return;
            QuickTransaction.RefreshSuggestions();
            RefreshScheduleReminder();
            if (model.SelectedRow is { } selected) TransactionsGrid.ScrollIntoView(selected);
        }
        catch (Exception error) when (IsLedgerError(error))
        {
            MonetaDialog.Show(this, error.Message, title, kind: DialogKind.Warning);
        }
    }

    private void DraftHistoryChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => DraftHistoryChanged(sender, e));
            return;
        }
        if (_windowClosed || !ReferenceEquals(sender, _workspace.Model)) return;
        RefreshDocumentLabels();
        CommandManager.InvalidateRequerySuggested();
    }
}
