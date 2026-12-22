using System.Windows;
using System.Windows.Input;
using Moneta.Core;
using Moneta.Core.Presentation;

namespace Moneta.App;

public partial class MainWindow
{
    private bool AdvancedKey(KeyEventArgs e)
    {
        if (IsTextEditing(e.OriginalSource as DependencyObject, TransactionsGrid)) return false;
        var action = Keyboard.Modifiers switch
        {
            ModifierKeys.None => e.Key switch { Key.F2 => "Multiple", Key.F6 => "Split", _ => null },
            ModifierKeys.Control => e.Key switch
            {
                Key.C => "Copy", Key.X => "Cut", Key.V => "Paste", Key.M => "Group",
                Key.R => "Replace", _ => null
            },
            _ => null
        };
        if (action == null) return false;
        e.Handled = true;
        if (!e.IsRepeat && WindowCommands.Advanced.CanExecute(action, TransactionsGrid))
            WindowCommands.Advanced.Execute(action, TransactionsGrid);
        return true;
    }

    private void Advanced_CanExecute(object sender, CanExecuteRoutedEventArgs e)
    {
        e.CanExecute = CanEditLedger && e.Parameter switch
        {
            "Paste" => _workspace.Model?.CanPaste == true,
            "Multiple" or "Use" => true,
            "Template" or "Schedule" or "Convert" or "Split" => TransactionsGrid.SelectedItems.Count == 1,
            _ => TransactionsGrid.SelectedItems.Count > 0
        };
        e.Handled = true;
    }

    private bool ConfirmAdvanced(string message, string title) =>
        MonetaDialog.Show(this, message, title, DialogButtons.YesNo, DialogKind.Question) == DialogChoice.Yes;

    private void OfferAutomatic(MainViewModel model)
    {
        if (_workspace.Model != model || !IsEnabled || !IsVisible || model.IsDirty) return;
        try
        {
            var today = DateOnly.FromDateTime(DateTime.Today);
            var due = model.DueAutomatic(today);
            if (due.Length == 0) return;
            var accounts = model.Accounts.ToDictionary(x => x.Account.Id);
            string Native(Guid id, long amount) => accounts[id].DisplayName + " " +
                MoneyFormatter.Format(ExactMoney.FromMinorUnits(amount, accounts[id].Account.Currency), accounts[id].Account.Currency);
            var preview = new AdvancedWindow(L.Get("Advanced.Due")) { Owner = this };
            preview.ConfirmRows(due.Select(x =>
            {
                var t = x.Terms;
                return $"{x.Date.ToString(L.DatePattern, L.FormatCulture)} · {t.Label} · {(t.Kind == ScheduleKind.Income ? "+" : "−")}{Native(t.AccountId, t.AmountMinor)}" +
                    (t.DestinationId is Guid target ? " → " + Native(target, t.DestinationMinor ?? t.AmountMinor) : "") +
                    (t.FeeAccountId is Guid fee ? " · " + L.Get("Common.TransferFees") + " " + Native(fee, t.FeeMinor) : "");
            }), () => model.StageAutomatic(due, today));
            preview.ShowDialog();
        }
        catch (Exception ex) when (IsLedgerError(ex))
        { MonetaDialog.Show(this, ex.Message, Title, DialogButtons.Ok, DialogKind.Warning); }
    }

    private void Advanced_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        if (!CanEditLedger || _workspace.Model is not { } model) return;
        var rows = TransactionsGrid.SelectedItems.OfType<LedgerRow>().Select(x => x.Transaction).ToArray();
        var selection = rows.Select(x => new TransactionSelection(x.Id, x.Revision)).ToArray();
        AdvancedWindow Dialog(string key) => new(L.Get(key)) { Owner = this };
        try
        {
            switch (e.Parameter)
            {
                case "Copy": case "Cut": model.CopyBatch(selection, e.Parameter is "Cut"); break;
                case "Paste":
                    if (!model.IsCut || ConfirmAdvanced(L.Get("Advanced.Confirm"), L.Get("Advanced.Move"))) model.PasteBatch();
                    break;
                case "Duplicate": model.DuplicateBatch(selection); break;
                case "Move":
                    var move = Dialog("Advanced.Move");
                    move.Pick(model.Accounts.Where(a => !a.Account.IsArchived && a.Account.Id != model.SelectedAccountId &&
                        a.Account.Currency == rows[0].Currency), a => a.DisplayName, a => model.MoveBatch(selection, a.Account.Id));
                    move.ShowDialog();
                    break;
                case "Group": case "Replace":
                    var replace = e.Parameter is "Replace";
                    var batch = Dialog(replace ? "Advanced.Replace" : "MainWindow.EditGroup");
                    batch.Batch(model, rows, replace);
                    batch.ShowDialog();
                    break;
                case "Split":
                    var split = Dialog("Advanced.Split");
                    split.Split(model, rows.Single());
                    split.ShowDialog();
                    break;
                case "Convert":
                    if (!ConfirmAdvanced(L.Get("Advanced.Change"), L.Get("MainWindow.ConvertALineToTransfer"))) break;
                    var transfer = new TransferWindow(model) { Owner = this };
                    transfer.ConvertFrom(rows.Single());
                    transfer.ShowDialog();
                    break;
                case "Schedule":
                    var edit = new ScheduleEditorWindow(model, model.ScheduleSeed(selection.Single())) { Owner = this };
                    if (edit.ShowDialog() == true)
                        model.AddSchedule(edit.Terms, edit.Rule, edit.Date, edit.Until, edit.AutoDraft.IsChecked == true);
                    break;
                case "Template": model.SaveTemplate(selection.Single()); break;
                case "Use":
                    var templates = Dialog("Advanced.Use");
                    templates.Pick(model.Schedules.Where(x => x.IsTemplate && !x.Retired && x.Terms.AccountId == model.SelectedAccountId),
                        x => x.Terms.Label + " · " + MoneyFormatter.Format(ExactMoney.FromMinorUnits(x.Terms.AmountMinor,
                            model.SelectedAccount!.Account.Currency), model.SelectedAccount.Account.Currency),
                        x => model.AddTransaction(model.TemplateDraft(x.Id, DateOnly.FromDateTime(DateTime.Today))),
                        x => model.RetireSchedule(x.Id));
                    templates.ShowDialog();
                    break;
                case "Multiple":
                    var drafts = new List<TransactionDraft>();
                    do
                    {
                        var input = new TransactionWindow(model) { Owner = this, CollectOnly = true };
                        if (input.ShowDialog() != true) return;
                        drafts.Add(input.Collected!);
                    } while (ConfirmAdvanced(L.Get("Advanced.Another"), L.Get("Advanced.Multiple")));
                    var review = Dialog("Advanced.Multiple");
                    review.ConfirmRows(drafts.Select(d => $"{d.Date.ToString(L.DatePattern, L.FormatCulture)} · {d.Label} · " +
                        MoneyFormatter.Format(d.Direction == TransactionDirection.Debit ? -d.Amount : d.Amount,
                            model.SelectedAccount!.Account.Currency)), () => model.AddBatch(drafts));
                    review.ShowDialog();
                    break;
            }
        }
        catch (Exception ex) when (IsLedgerError(ex))
        { MonetaDialog.Show(this, ex.Message, Title, DialogButtons.Ok, DialogKind.Warning); }
        finally { CommandManager.InvalidateRequerySuggested(); }
    }
}
