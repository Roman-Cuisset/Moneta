using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Moneta.Core;

namespace Moneta.App;

public partial class ActiveCurrenciesWindow : Window
{
    private readonly Dictionary<CurrencyDefinition, CheckBox> _boxes = [];

    public ActiveCurrenciesWindow(IReadOnlyList<string> active, IReadOnlySet<string> required)
    {
        InitializeComponent();
        var choices = active.ToHashSet(StringComparer.Ordinal);
        foreach (var currency in CurrencyCatalog.All.OrderByDescending(currency => choices.Contains(currency.Code)))
        {
            var label = $"{currency.Code} · {currency.Name}";
            var box = new CheckBox
            {
                Content = required.Contains(currency.Code) ? L.Format("ActiveCurrencies.InUse", label) : label,
                IsChecked = choices.Contains(currency.Code),
                Margin = new Thickness(0, 3, 0, 3),
                ToolTip = string.IsNullOrEmpty(currency.NumericCode)
                    ? $"{currency.Code} · {currency.Name} ({currency.DecimalPlaces})"
                    : $"{currency.Code} (ISO {currency.NumericCode}) · {currency.Name} ({currency.DecimalPlaces})"
            };
            _boxes.Add(currency, box);
            CurrencyRows.Children.Add(box);
        }
        Loaded += (_, _) => Search.Focus();
    }

    private void Search_Changed(object sender, TextChangedEventArgs e)
    {
        var term = Search.Text.Trim();
        const CompareOptions comparison = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;
        var compare = L.Culture.CompareInfo;
        var invariant = CultureInfo.InvariantCulture.CompareInfo;
        foreach (var (currency, box) in _boxes)
            box.Visibility = term.Length == 0 ||
                currency.Code.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                currency.NumericCode.Contains(term, StringComparison.Ordinal) ||
                compare.IndexOf(currency.Name, term, comparison) >= 0 ||
                compare.IndexOf(currency.FrenchName, term, comparison) >= 0 ||
                invariant.IndexOf(currency.EnglishName, term, comparison) >= 0
                ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SelectAll_Click(object sender, RoutedEventArgs e) => SelectAll(true);
    private void ClearAll_Click(object sender, RoutedEventArgs e) => SelectAll(false);

    private void SelectAll(bool selected)
    {
        foreach (var box in _boxes.Values) box.IsChecked = selected;
    }

    private void Apply_Click(object sender, RoutedEventArgs e)
    {
        var selected = _boxes.Where(item => item.Value.IsChecked == true).Select(item => item.Key.Code).ToHashSet(StringComparer.Ordinal);
        var settings = App.Settings.Current;
        var codes = settings.ActiveCurrencyCodes.Where(selected.Remove).Concat(selected.Order(StringComparer.Ordinal)).ToArray();
        if (App.SaveSettings(settings with { ActiveCurrencyCodes = codes }, this)) DialogResult = true;
    }
}
