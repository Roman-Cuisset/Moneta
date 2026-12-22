using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Moneta.App;

public partial class TransactionCalendar : UserControl
{
    public static readonly DependencyProperty DateInputProperty = DependencyProperty.Register(
        nameof(DateInput), typeof(TextBox), typeof(TransactionCalendar));

    public static readonly DependencyProperty PlacementProperty = DependencyProperty.Register(
        nameof(Placement), typeof(PlacementMode), typeof(TransactionCalendar), new PropertyMetadata(PlacementMode.Bottom));

    public TransactionCalendar()
    {
        InitializeComponent();
        Days.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(Calendar_Click), handledEventsToo: true);
        Days.AddHandler(PreviewMouseUpEvent, new MouseButtonEventHandler(Calendar_PreviewMouseUp), handledEventsToo: true);
        Unloaded += (_, _) => CalendarPopup.IsOpen = false;
        IsEnabledChanged += (_, _) => { if (!IsEnabled) CalendarPopup.IsOpen = false; };
    }

    public TextBox? DateInput
    {
        get => (TextBox?)GetValue(DateInputProperty);
        set => SetValue(DateInputProperty, value);
    }

    public PlacementMode Placement
    {
        get => (PlacementMode)GetValue(PlacementProperty);
        set => SetValue(PlacementProperty, value);
    }

    internal bool IsOpen => CalendarPopup.IsOpen;

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        if (DateInput is not { } input) return;
        if (IsOpen)
        {
            CloseCalendar();
            return;
        }

        var culture = L.FormatCulture;
        var selected = DateOnly.TryParseExact(input.Text.Trim(), TransactionEntry.DatePattern(culture), culture,
            DateTimeStyles.None, out var date) && date != default ? date.ToDateTime(TimeOnly.MinValue) : (DateTime?)null;
        Days.FirstDayOfWeek = culture.DateTimeFormat.FirstDayOfWeek;
        Days.DisplayMode = CalendarMode.Month;
        Days.SelectedDate = selected;
        Days.DisplayDate = selected ?? DateTime.Today;
        CalendarPopup.IsOpen = true;
    }

    private void Popup_Opened(object? sender, EventArgs e) => Days.Focus();

    private void Popup_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            CloseCalendar();
        }
        else if (e.Key is Key.Enter or Key.Space && FocusedDay() is { } date)
        {
            e.Handled = true;
            SelectDate(date);
        }
    }

    private void Calendar_Click(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is CalendarDayButton { DataContext: DateTime date })
            SelectDate(date);
    }

    private void Calendar_PreviewMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left) return;
        for (var current = e.OriginalSource as Visual; current is not null; current = VisualTreeHelper.GetParent(current) as Visual)
        {
            if (current == Days) return;
            if (current is not CalendarDayButton { DataContext: DateTime date }) continue;
            // Let Calendar finish its own mouse selection and release capture before closing the popup.
            Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => SelectDate(date)));
            return;
        }
    }

    private static DateTime? FocusedDay() =>
        Keyboard.FocusedElement is CalendarDayButton { DataContext: DateTime date } ? date : null;

    private void Today_Click(object sender, RoutedEventArgs e) => SelectDate(DateTime.Today);

    private void SelectDate(DateTime value)
    {
        if (!IsOpen || DateInput is not { } input) return;
        input.Text = value.ToString(TransactionEntry.DatePattern(L.FormatCulture), L.FormatCulture);
        CloseCalendar();
    }

    private void CloseCalendar()
    {
        CalendarPopup.IsOpen = false;
        DateInput?.Focus();
    }
}
