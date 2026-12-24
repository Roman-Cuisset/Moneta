using System.Windows;
using System.Windows.Controls;
using Moneta.Core;
using Moneta.Core.Presentation;

namespace Moneta.App;

public partial class RulesWindow : Window
{
    private sealed record RuleItem(CategoryRule Rule, string Label);
    private sealed record RefChoice(Guid? Id, string Name);

    private readonly DocumentWorkspace _workspace;
    private readonly MainViewModel _model;
    private Guid _editingId = Guid.NewGuid();

    public RulesWindow(DocumentWorkspace workspace, MainViewModel model)
    {
        _workspace = workspace;
        _model = model;
        InitializeComponent();
        var ops = new[]
        {
            L.Get("Rules.OpContains"),
            L.Get("Rules.OpEquals"),
            L.Get("Rules.OpStartsWith"),
            L.Get("Rules.OpEndsWith")
        };
        PayeeOp.ItemsSource = ops;
        LabelOp.ItemsSource = ops;
        MethodOp.ItemsSource = ops;
        PayeeOp.SelectedIndex = LabelOp.SelectedIndex = MethodOp.SelectedIndex = 0;
        DirectionBox.SelectedIndex = 0;
        PopulateReferenceChoices();
        RefreshRulesList();
    }

    private void PopulateReferenceChoices()
    {
        var roots = new List<RefChoice> { new(null, "—") };
        roots.AddRange(_model.Categories.Where(c => c.ParentId is null)
            .OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase).Select(c => new RefChoice(c.Id, c.Name)));
        ActionCategory.ItemsSource = roots;
        ActionCategory.SelectedIndex = 0;

        var payees = new List<RefChoice> { new(null, "—") };
        payees.AddRange(_model.Payees.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).Select(p => new RefChoice(p.Id, p.Name)));
        ActionPayee.ItemsSource = payees;
        ActionPayee.SelectedIndex = 0;

        var methods = new List<RefChoice> { new(null, "—") };
        methods.AddRange(_model.PaymentMethods.OrderBy(m => m.Name, StringComparer.CurrentCultureIgnoreCase).Select(m => new RefChoice(m.Id, m.Name)));
        ActionMethod.ItemsSource = methods;
        ActionMethod.SelectedIndex = 0;
    }

    private void ActionCategory_Changed(object sender, SelectionChangedEventArgs e)
    {
        var subs = new List<RefChoice> { new(null, "—") };
        if (ActionCategory.SelectedItem is RefChoice { Id: { } parentId })
        {
            subs.AddRange(_model.Categories.Where(c => c.ParentId == parentId)
                .OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase).Select(c => new RefChoice(c.Id, c.Name)));
        }
        ActionSubcategory.ItemsSource = subs;
        ActionSubcategory.SelectedIndex = 0;
    }

    private void RefreshRulesList(Guid? selectId = null)
    {
        var items = _model.CategoryRules
            .OrderBy(r => r.Priority).ThenBy(r => r.Id)
            .Select(r => new RuleItem(r, $"{r.Priority + 1}. {(r.Enabled ? "" : "[" + L.Get("Rules.Disabled") + "] ")}{r.Name}"))
            .ToArray();
        RulesList.ItemsSource = items;
        if (selectId is { } id)
            RulesList.SelectedItem = items.FirstOrDefault(i => i.Rule.Id == id);
    }

    private void Rule_Selected(object sender, SelectionChangedEventArgs e)
    {
        if (RulesList.SelectedItem is not RuleItem { Rule: var r }) return;
        _editingId = r.Id;
        RuleName.Text = r.Name;
        RuleEnabled.IsChecked = r.Enabled;
        PayeeOp.SelectedIndex = (int)r.Conditions.PayeeOperator;
        PayeeValue.Text = r.Conditions.PayeeValue ?? "";
        LabelOp.SelectedIndex = (int)r.Conditions.LabelOperator;
        LabelValue.Text = r.Conditions.LabelValue ?? "";
        MethodOp.SelectedIndex = (int)r.Conditions.MethodOperator;
        MethodValue.Text = r.Conditions.MethodValue ?? "";
        DirectionBox.SelectedIndex = (int)r.Conditions.Direction;
        CaseSensitiveBox.IsChecked = r.Conditions.CaseSensitive;
        IgnoreAccentsBox.IsChecked = r.Conditions.IgnoreAccents;

        var currency = _model.SelectedAccount?.Account.Currency ?? new CurrencyRegistry().Get("EUR");
        MinAmountBox.Text = r.Conditions.MinAmountMinor is { } mn ? MoneyInput.FormatForEdit(ExactMoney.FromMinorUnits(mn, currency)) : "";
        MaxAmountBox.Text = r.Conditions.MaxAmountMinor is { } mx ? MoneyInput.FormatForEdit(ExactMoney.FromMinorUnits(mx, currency)) : "";

        ActionCategory.SelectedItem = ((IEnumerable<RefChoice>)ActionCategory.ItemsSource).FirstOrDefault(c => c.Id == r.CategoryId) ?? ((IEnumerable<RefChoice>)ActionCategory.ItemsSource).First();
        ActionCategory_Changed(ActionCategory, e);
        ActionSubcategory.SelectedItem = ((IEnumerable<RefChoice>)ActionSubcategory.ItemsSource).FirstOrDefault(c => c.Id == r.SubcategoryId) ?? ((IEnumerable<RefChoice>)ActionSubcategory.ItemsSource).First();
        ActionPayee.SelectedItem = ((IEnumerable<RefChoice>)ActionPayee.ItemsSource).FirstOrDefault(c => c.Id == r.PayeeId) ?? ((IEnumerable<RefChoice>)ActionPayee.ItemsSource).First();
        ActionMethod.SelectedItem = ((IEnumerable<RefChoice>)ActionMethod.ItemsSource).FirstOrDefault(c => c.Id == r.PaymentMethodId) ?? ((IEnumerable<RefChoice>)ActionMethod.ItemsSource).First();
    }

    private void NewRule_Click(object sender, RoutedEventArgs e)
    {
        RulesList.SelectedItem = null;
        _editingId = Guid.NewGuid();
        RuleName.Text = "";
        RuleEnabled.IsChecked = true;
        PayeeValue.Text = LabelValue.Text = MethodValue.Text = MinAmountBox.Text = MaxAmountBox.Text = "";
        DirectionBox.SelectedIndex = 0;
        ActionCategory.SelectedIndex = ActionPayee.SelectedIndex = ActionMethod.SelectedIndex = 0;
        RuleName.Focus();
    }

    private void DuplicateRule_Click(object sender, RoutedEventArgs e)
    {
        if (RulesList.SelectedItem is not RuleItem { Rule: var r }) return;
        var copy = r with { Id = Guid.NewGuid(), Name = r.Name + " (copy)", Priority = _model.CategoryRules.Count };
        _model.PutCategoryRule(copy);
        RefreshRulesList(copy.Id);
        RulesStatus.Text = L.Get("Rules.SavedDraft");
    }

    private void MoveUp_Click(object sender, RoutedEventArgs e) => MoveSelected(-1);
    private void MoveDown_Click(object sender, RoutedEventArgs e) => MoveSelected(1);

    private void MoveSelected(int delta)
    {
        if (RulesList.SelectedItem is not RuleItem { Rule: var r }) return;
        var ordered = _model.CategoryRules.OrderBy(x => x.Priority).ThenBy(x => x.Id).Select(x => x.Id).ToList();
        var idx = ordered.IndexOf(r.Id);
        var target = idx + delta;
        if (idx < 0 || target < 0 || target >= ordered.Count) return;
        (ordered[idx], ordered[target]) = (ordered[target], ordered[idx]);
        _model.ReorderCategoryRules(ordered);
        RefreshRulesList(r.Id);
    }

    private void DeleteRule_Click(object sender, RoutedEventArgs e)
    {
        if (RulesList.SelectedItem is not RuleItem { Rule: var r }) return;
        if (MonetaDialog.Show(this, L.Format("Rules.DeleteConfirm", r.Name), L.Get("Rules.WindowTitle"),
                DialogButtons.YesNo, DialogKind.Destructive) != DialogChoice.Yes) return;
        _model.RemoveCategoryRule(r.Id);
        _editingId = Guid.NewGuid();
        RefreshRulesList();
        RulesStatus.Text = L.Get("ReportsWindow.DraftRemovalCtrlSSavesTheDocument");
    }

    private void SaveRule_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var currency = _model.SelectedAccount?.Account.Currency ?? new CurrencyRegistry().Get("EUR");
            long? minMinor = string.IsNullOrWhiteSpace(MinAmountBox.Text) ? null : ExactMoney.ToMinorUnits(MoneyInput.ParseLocalized(MinAmountBox.Text, currency), currency);
            long? maxMinor = string.IsNullOrWhiteSpace(MaxAmountBox.Text) ? null : ExactMoney.ToMinorUnits(MoneyInput.ParseLocalized(MaxAmountBox.Text, currency), currency);
            var existing = _model.CategoryRules.FirstOrDefault(r => r.Id == _editingId);
            var conditions = new RuleConditions(
                (RuleTextOperator)PayeeOp.SelectedIndex, NullIfEmpty(PayeeValue.Text),
                (RuleTextOperator)LabelOp.SelectedIndex, NullIfEmpty(LabelValue.Text),
                (RuleTextOperator)MethodOp.SelectedIndex, NullIfEmpty(MethodValue.Text),
                Direction: (RuleDirectionMatch)DirectionBox.SelectedIndex,
                MinAmountMinor: minMinor, MaxAmountMinor: maxMinor,
                CaseSensitive: CaseSensitiveBox.IsChecked == true,
                IgnoreAccents: IgnoreAccentsBox.IsChecked == true);
            var rule = new CategoryRule(
                _editingId,
                RuleName.Text.Trim(),
                existing?.Priority ?? _model.CategoryRules.Count,
                RuleEnabled.IsChecked == true,
                conditions,
                (ActionCategory.SelectedItem as RefChoice)?.Id,
                (ActionSubcategory.SelectedItem as RefChoice)?.Id,
                (ActionPayee.SelectedItem as RefChoice)?.Id,
                (ActionMethod.SelectedItem as RefChoice)?.Id);
            _model.PutCategoryRule(rule);
            RefreshRulesList(rule.Id);
            RulesStatus.Text = L.Get("Rules.SavedDraft");
        }
        catch (Exception ex) when (ex is ArgumentException or OverflowException)
        {
            RulesStatus.Text = ex.Message;
        }
    }

    private void PreviewApply_Click(object sender, RoutedEventArgs e)
    {
        if (_model.SelectedAccount is null)
        {
            RulesStatus.Text = L.Get("Rules.SelectAccountFirst");
            return;
        }
        var doc = _model.CaptureDocument();
        var visible = _model.Rows;
        var transferIds = visible.Where(r => r.TransferId.HasValue).Select(r => r.Transaction.Id).ToHashSet();
        var splitIds = visible.Where(r => r.IsSplit).Select(r => r.Transaction.Id).ToHashSet();
        var preview = RuleEngine.PreviewBatch(_model.CategoryRules, visible.Select(r => r.Transaction).ToArray(),
            doc, transferIds, splitIds, overwriteExistingCategory: false, System.Globalization.CultureInfo.InvariantCulture);
        var proposed = preview.Count(p => p.Proposed is not null);
        var skipped = preview.Count - proposed;
        BatchSummaryText.Text = L.Format("Rules.BatchPreviewSummary", proposed, skipped);
        if (proposed == 0) return;

        if (MonetaDialog.Show(this, L.Format("Rules.BatchConfirm", proposed, skipped), L.Get("Rules.WindowTitle"),
                DialogButtons.YesNo, DialogKind.Question) != DialogChoice.Yes) return;
        var applied = _model.ApplyRuleBatch(preview);
        RulesStatus.Text = L.Format("Rules.BatchApplied", applied);
    }

    private static string? NullIfEmpty(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
