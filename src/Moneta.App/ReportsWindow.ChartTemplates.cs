using System.Windows;
using Moneta.Core;

namespace Moneta.App;

public partial class ReportsWindow
{
    private sealed record TemplateAction(string Key);

    private async void ChartTemplates_Click(object sender, RoutedEventArgs e)
    {
        if (_closed || _workspace.IsProtected || _workspace.IsLocked || _operation is not null) return;
        var key = Saved.Id.ToString("D");
        var title = L.Get("Advanced.Template");
        var all = App.Settings.Current.ChartTemplates;
        var templates = all.TryGetValue(key, out var list) ? list.ToList() : [];
        TemplateAction[] actions = templates.Count == 0 ? [new("ReferencesWindow.New")] :
            [new("Common.Apply"), new("ReferencesWindow.New"), new("Advanced.Replace"), new("ReferencesWindow.Rename"), new("ReferencesWindow.Delete")];
        var action = PromptWindow.Choose(this, title, title, actions, item => L.Get(item.Key));
        if (action is null || _closed || _workspace.IsLocked) return;
        var template = action.Key == "ReferencesWindow.New" ? null :
            PromptWindow.Choose(this, title, title, templates.OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase), item => item.Name);
        if (template is null && action.Key != "ReferencesWindow.New" || _closed || _workspace.IsLocked) return;
        try
        {
            switch (action.Key)
            {
                case "Common.Apply":
                    await ApplyChartTemplateAsync(template!);
                    return;
                case "ReferencesWindow.Delete":
                case "Advanced.Replace":
                    if (MonetaDialog.Show(this, template!.Name, L.Get(action.Key), DialogButtons.YesNo,
                            DialogKind.Destructive) != DialogChoice.Yes || _closed || _workspace.IsLocked) return;
                    var index = templates.IndexOf(template);
                    if (action.Key == "ReferencesWindow.Delete") templates.RemoveAt(index);
                    else templates[index] = CaptureChartTemplate(template.Id, template.Name);
                    break;
                default:
                    var name = PromptWindow.Ask(this, title, L.Get("Common.NameAccessKey").Replace("_", ""), template?.Name ?? "",
                        validate: value => templates.Any(item => item.Id != template?.Id &&
                            FinancialRules.NameKey(item.Name) == FinancialRules.NameKey(value))
                            ? L.Get("LedgerSearchWindow.FilterNameDuplicated") : null);
                    if (name is null || _closed || _workspace.IsLocked) return;
                    if (template is null) templates.Add(CaptureChartTemplate(Guid.NewGuid(), name));
                    else templates[templates.IndexOf(template)] = template with { Name = name };
                    break;
            }
            var updated = new Dictionary<string, IReadOnlyList<ChartTemplate>>(App.Settings.Current.ChartTemplates) { [key] = templates };
            App.SaveSettings(App.Settings.Current with { ChartTemplates = updated }, this);
        }
        catch (ArgumentException error) { Status.Text = error.Message; }
    }

    private ChartTemplate CaptureChartTemplate(Guid id, string name)
    {
        var criteria = ReadCriteria();
        criteria.Validate();
        return new(id, name, criteria, SelectedComparison, PlotMode.SelectedIndex);
    }

    private async Task ApplyChartTemplateAsync(ChartTemplate template)
    {
        var criteria = template.Criteria;
        var snapshot = Saved;
        var target = _model.DisplayCurrencies.FirstOrDefault(item => item.Code == criteria.Target.Code);
        var validAccounts = snapshot.Accounts.Where(item => criteria.IncludeArchived || !item.IsArchived)
            .Select(item => item.Id).ToHashSet();
        var validCategories = snapshot.Categories.Select(item => item.Id).ToHashSet();
        var categories = criteria.CategoryIds ?? (criteria.CategoryId is { } category ? [category] : null);
        if (target is null || criteria.Accounts.Any(id => !validAccounts.Contains(id)) ||
            categories?.Any(id => !validCategories.Contains(id)) == true)
        {
            Status.Text = L.Get("LedgerSearchWindow.MissingReference");
            return;
        }
        _categoryRefreshTimer.Stop();
        _categorySaveTimer.Stop();
        Period.SelectedIndex = 4;
        ShowPeriod(criteria.From, criteria.Through);
        Archived.IsChecked = criteria.IncludeArchived;
        Accounts.SelectedItems.Clear();
        var selected = criteria.Accounts.ToHashSet();
        foreach (var item in Accounts.Items.Cast<BudgetEditorWindow.Choice>().Where(item => selected.Contains(item.Id)))
            Accounts.SelectedItems.Add(item);
        CategoryFilter.SetSelection(categories is null, categories);
        Target.SelectedItem = target;
        Provider.SelectedIndex = criteria.Provider == RateProvider.Cbr ? 1 : 0;
        CompareMode.SelectedIndex = (int)template.Comparison;
        PlotMode.SelectedIndex = template.Plot;
        Network.IsChecked = false;
        await Run(L.Get("ReportsWindow.ReportGeneration"), token =>
            GenerateReport(criteria with { Target = target }, HistoricalRateAccess.CacheOnly, null, token));
    }
}
