using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Moneta.Core;

namespace Moneta.App;

public partial class CalculatorWindow : Window
{
    private readonly Action<string>? _transfer;
    private decimal? _value;

    public CalculatorWindow(string? initial = null, Action<string>? transfer = null)
    {
        _transfer = transfer;
        InitializeComponent();
        var sep = L.FormatCulture.NumberFormat.NumberDecimalSeparator;
        DecimalKey.Content = sep;
        DecimalKey.Tag = sep;
        Entry.Text = initial ?? string.Empty;
        UseResult.Visibility = transfer is null ? Visibility.Collapsed : Visibility.Visible;
        Loaded += (_, _) => { Entry.Focus(); Entry.CaretIndex = Entry.Text.Length; };
        Entry.TextChanged += (_, _) => { _value = null; };
        Entry.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { e.Handled = true; Evaluate(); }
        };
    }

    private void Key_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string text }) return;
        Insert(text);
    }

    private void Insert(string text)
    {
        var start = Entry.SelectionStart;
        var length = Entry.SelectionLength;
        Entry.Text = Entry.Text.Remove(start, length).Insert(start, text);
        Entry.SelectionStart = start + text.Length;
        Entry.SelectionLength = 0;
        Entry.Focus();
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        Entry.Clear();
        _value = null;
        ResultText.Text = string.Empty;
        ResultText.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
        Entry.Focus();
    }

    private void Backspace_Click(object sender, RoutedEventArgs e)
    {
        if (Entry.SelectionLength > 0) Insert(string.Empty);
        else if (Entry.Text.Length > 0)
        {
            Entry.Text = Entry.Text[..^1];
            Entry.CaretIndex = Entry.Text.Length;
        }
        Entry.Focus();
    }

    private void Equals_Click(object sender, RoutedEventArgs e) => Evaluate();

    private bool Evaluate()
    {
        if (FinancialCalculator.TryEvaluate(Entry.Text, L.FormatCulture, out var value, out var error))
        {
            _value = value;
            ResultText.Text = MoneyInput.FormatForEdit(value);
            ResultText.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            return true;
        }
        _value = null;
        ResultText.Text = error ?? L.Get("Calculator.InvalidExpression");
        ResultText.SetResourceReference(TextBlock.ForegroundProperty, "NegativeBrush");
        return false;
    }

    private void UseResult_Click(object sender, RoutedEventArgs e)
    {
        if (_transfer is null) return;
        if (_value is null && !Evaluate()) return;
        var value = _value ?? 0m;
        _transfer(MoneyInput.FormatForEdit(value));
        DialogResult = true;
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { e.Handled = true; DialogResult = false; }
    }
}
