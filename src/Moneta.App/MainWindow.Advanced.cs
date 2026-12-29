using System.Windows;
using System.Windows.Input;
using Moneta.Core;
using Moneta.Core.Presentation;

namespace Moneta.App;

public partial class MainWindow
{
    private sealed record PayeeChoice(SchedulePlan? Template, Transaction? History, string Label);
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
            "Multiple" or "Use" or "LoadPayee" => true,
            "ExtraDefinitions" => true,
            "ExtraValues" => _workspace.Model?.ExtraFieldDefinitions.Count > 0 && TransactionsGrid.SelectedItems.Count > 0 &&
                TransactionsGrid.SelectedItems.OfType<LedgerRow>().All(row => row.TransferId is null && row.Transaction.Status != ReconciliationStatus.Reconciled),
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
                case "ExtraDefinitions":
                    new ExtraFieldsWindow(model) { Owner = this }.ShowDialog();
                    break;
                case "ExtraValues":
                    if (rows.Length > 1)
                    {
                        EditExtraGroup(model, rows);
                        break;
                    }
                    if (SingleSelectedRow is not { TransferId: null } row) break;
                    var fields = new TransactionWindow(model, row.Transaction, _workspace, _attachmentTemps) { Owner = this };
                    fields.EditExtraFields();
                    using (QuickTransaction.SuppressPrefill()) fields.ShowDialog();
                    break;
                case "Use": case "LoadPayee":
                    LoadPayeeTemplate(model, e.Parameter is "LoadPayee");
                    break;
                case "Multiple":
                    var drafts = new List<TransactionDraft>();
                    do
                    {
                        var input = new TransactionWindow(model, workspace: _workspace) { Owner = this, CollectOnly = true };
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

    private void EditExtraGroup(MainViewModel model, IReadOnlyList<Transaction> rows)
    {
        var title = L.Get("ExtraFields.Title");
        var field = PromptWindow.Choose(this, title, L.Get("Advanced.Field"),
            model.ExtraFieldDefinitions.Where(item => item.Formula is null), item => item.Name);
        if (field is null || _workspace.Model != model || !CanEditLedger) return;
        var input = new AdvancedWindow(field.Name) { Owner = this };
        string? entered = null;
        input.EnterExtraField(field, value => entered = value);
        if (input.ShowDialog() != true || _workspace.Model != model || !CanEditLedger) return;

        var chosen = ExtraFields.Decode(entered);
        var definitions = model.ExtraFieldDefinitions;
        var edits = new Dictionary<TransactionSelection, TransactionDraft>();
        var lines = new List<string>();
        foreach (var row in rows)
        {
            var original = ExtraFields.Decode(row.ExtraValues);
            var values = new Dictionary<Guid, string>(original);
            if (chosen.TryGetValue(field.Id, out var next)) values[field.Id] = next;
            else values.Remove(field.Id);
            var encoded = ExtraFields.Encode(values);
            var calculated = ExtraFields.Calculate(definitions, encoded, FinancialRules.SignedAmount(row));
            if (calculated == row.ExtraValues) continue;
            var updated = ExtraFields.Decode(calculated);
            string Format(ExtraFieldDefinition definition, IReadOnlyDictionary<Guid, string> data) =>
                !data.TryGetValue(definition.Id, out var value) ? "—" : value.Length == 0 ? "\"\"" :
                ExtraFields.FormatValue(definition.Kind, value, L.FormatCulture);
            var changes = definitions.Where(item => original.GetValueOrDefault(item.Id) != updated.GetValueOrDefault(item.Id))
                .Select(item => $"{item.Name} · {Format(item, original)} → {Format(item, updated)}");
            lines.Add(row.Label + " · " + string.Join(" / ", changes));
            edits.Add(new(row.Id, row.Revision), MainViewModel.DraftOf(row) with { ExtraValues = encoded, ReplacesExtraValues = true });
        }
        if (edits.Count == 0) return;
        var preview = new AdvancedWindow(title) { Owner = this };
        preview.ConfirmRows(lines, () =>
        {
            if (_workspace.Model != model || !CanEditLedger || !model.ExtraFieldDefinitions.SequenceEqual(definitions))
                throw new InvalidOperationException(L.Get("BankImport.DocumentChanged"));
            model.EditBatch(edits);
        });
        preview.ShowDialog();
    }

    private void LoadPayeeTemplate(MainViewModel model, bool namedPayeesOnly)
    {
        var account = model.SelectedAccountId;
        var accounts = model.Accounts.ToDictionary(item => item.Account.Id, item => item.Account.Currency);
        var title = L.Get(namedPayeesOnly ? "MainWindow.SelectAPayee" : "Advanced.Use");
        var candidates = model.Schedules.Where(item => item.IsTemplate && !item.Retired &&
            accounts.ContainsKey(item.Terms.AccountId) &&
            item.Terms.Kind is ScheduleKind.Income or ScheduleKind.Expense &&
            (!namedPayeesOnly || !string.IsNullOrWhiteSpace(item.Terms.Payee)))
            .OrderBy(item => item.Terms.Payee, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(item => item.Terms.Label, StringComparer.CurrentCultureIgnoreCase);
        var choices = candidates.Select(item =>
        {
            var terms = item.Terms;
            var currency = accounts[terms.AccountId];
            var amount = item.TemplateWithoutAmount ? null : MoneyFormatter.Format(ExactMoney.FromMinorUnits(terms.AmountMinor, currency), currency);
            return new PayeeChoice(item, null, string.Join(" · ", new[] { terms.Payee, terms.Label, amount }.Where(text => !string.IsNullOrEmpty(text))));
        }).ToList();
        if (namedPayeesOnly)
            choices.AddRange(model.RecentPayees().Select(row => new PayeeChoice(null, row,
                $"{row.Date.ToString(L.DatePattern, L.FormatCulture)} · {row.Payee.Name} · {row.Label}")));
        var picker = new AdvancedWindow(title) { Owner = this };
        PayeeChoice? selected = null;
        var edit = false;
        picker.Pick(choices, item => item.Label, item => selected = item, item => model.RetireSchedule(item.Template!.Id),
            item => { selected = item; edit = true; }, () => edit = true,
            item => item.Template?.Terms.AccountId == account, item => item.Template is not null);
        if (picker.ShowDialog() != true || selected is null && !edit || !CanEditLedger ||
            _workspace.Model != model || model.SelectedAccountId != account) return;
        var window = new TransactionWindow(model, workspace: _workspace) { Owner = this };
        if (edit) window.ConfigureTemplate(selected?.Template?.Id);
        var today = DateOnly.FromDateTime(DateTime.Today);
        if (selected?.Template is { } template)
        {
            var (draft, includeAmount) = model.PayeeTemplateDraft(template.Id, today);
            window.Prefill(draft, includeAmount);
        }
        else if (selected?.History is { } source)
            window.Prefill(MainViewModel.DraftOf(source) with { Date = today }, includeAmount: true);
        using (QuickTransaction.SuppressPrefill()) window.ShowDialog();
        QuickTransaction.RefreshSuggestions();
    }
}
