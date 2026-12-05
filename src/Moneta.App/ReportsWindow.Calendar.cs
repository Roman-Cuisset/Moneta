using System.Windows.Controls;
using System.Windows.Data;
using Moneta.Core;

namespace Moneta.App;

public partial class ReportsWindow
{
    private ReportCalendar? _calendar;

    private async void CalendarGrouping_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_report is not { } report || CalendarGrouping.SelectedIndex < 0) return;
        var grouping = (ReportGrouping)CalendarGrouping.SelectedIndex;
        if (grouping == report.Calendar.Grouping) return;
        var observed = report.Content.Criteria.ObservedThrough ?? Today;
        await Run(L.Get("ReportsWindow.ReportGeneration"), async token =>
        {
            var data = await Task.Run(() => report.Content.Calendar(grouping, report.Future, observed, token), token);
            token.ThrowIfCancellationRequested();
            _report = report with { Calendar = data };
            ShowCalendar(data);
            Status.Text = L.Get("ReportCalendar.TableReady");
        });
        if (!_closed && _calendar is { } current)
            CalendarGrouping.SelectedIndex = (int)current.Grouping;
    }

    private void CalendarAverage_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_calendar is { } calendar) ShowCalendar(calendar);
    }

    private void ClearCalendar(ReportCriteria criteria)
    {
        _calendar = null;
        CalendarGrid.ItemsSource = null;
        BuildCalendarColumns(ReportContent.CalendarMonths(criteria.From, criteria.Through));
        SetCalendarHeading(criteria);
        CalendarNotice.Text = "";
        CalendarNotice.Visibility = System.Windows.Visibility.Collapsed;
    }

    private void ShowCalendar(ReportCalendar data)
    {
        var criteria = _report!.Content.Criteria;
        var currency = criteria.Target;
        var observed = criteria.ObservedThrough ?? Today;
        _calendar = data;
        BuildCalendarColumns(data.Months);
        SetCalendarHeading(criteria);
        var periods = CalendarAverage.SelectedIndex switch
        {
            1 => data.MonthlyPeriods,
            2 => data.AnnualPeriods,
            _ => 0
        };
        CalendarGrid.ItemsSource = data.Rows.Select(row => new CalendarRowView(row, data.Months, currency, observed, periods)).ToArray();
        var details = new List<string>();
        if (data.Months[^1] > observed) details.Add(L.Get("ReportCalendar.BlankFuture"));
        if (data.FutureEntries > 0) details.Add(L.Get("ReportCalendar.FutureTableNote"));
        if (data.Missing > 0) details.Add(L.Format("ReportCalendar.Partial", data.Missing));
        if (CalendarAverage.SelectedIndex > 0) details.Add(L.Get("ReportCalendar.AverageRule"));
        CalendarNotice.Text = string.Join("  ", details);
        CalendarNotice.Visibility = details.Count == 0 ? System.Windows.Visibility.Collapsed : System.Windows.Visibility.Visible;
    }

    private void SetCalendarHeading(ReportCriteria criteria)
    {
        var period = criteria.From.Month == 1 && criteria.From.Day == 1 && criteria.Through.Month == 12 &&
            criteria.Through.Day == 31 && criteria.From.Year == criteria.Through.Year ? criteria.From.Year.ToString(DisplayCulture)
            : $"{criteria.From.ToString("d", DisplayCulture)} – {criteria.Through.ToString("d", DisplayCulture)}";
        CalendarScope.Text = $"{period}  ·  {criteria.Target.Code}";
    }

    private void BuildCalendarColumns(IReadOnlyList<DateOnly> months)
    {
        var group = L.Get("ReportsWindow.Group");
        var labels = months.Select(month => months[0].Year == months[^1].Year
            ? month.ToString("MMMM", DisplayCulture) : month.ToString("MMM yyyy", DisplayCulture)).ToArray();
        var average = CalendarAverage.SelectedIndex switch
        {
            1 => L.Get("ReportCalendar.AverageMonth"), 2 => L.Get("ReportCalendar.AverageYear"), _ => null
        };
        var headers = new[] { group }.Concat(labels).Append(L.Get("ReportCalendar.Total"));
        if (average is not null) headers = headers.Append(average);
        if (CalendarGrid.Columns.Select(column => column.Header as string).SequenceEqual(headers)) return;

        CalendarGrid.Columns.Clear();
        CalendarGrid.Columns.Add(new DataGridTextColumn
        {
            Header = group, Binding = new Binding(nameof(CalendarRowView.Label)), Width = 172,
            ElementStyle = (System.Windows.Style)FindResource("CalendarLabel")
        });
        for (var index = 0; index < labels.Length; index++) AddNumberColumn(labels[index], $"[{index}]", 91);
        AddNumberColumn(L.Get("ReportCalendar.Total"), nameof(CalendarRowView.Total), 104, emphasized: true);
        if (average is not null) AddNumberColumn(average, nameof(CalendarRowView.Average), 133, emphasized: true);
    }

    private void AddNumberColumn(string header, string path, int width, bool emphasized = false)
    {
        var column = new DataGridTextColumn
        {
            Header = header, Binding = new Binding(path), Width = width, MinWidth = 72,
            ElementStyle = (System.Windows.Style)FindResource(emphasized ? "CalendarTotal" : "CalendarNumber"),
            HeaderStyle = (System.Windows.Style)FindResource(emphasized ? "CalendarTotalHeader" : "CalendarNumberHeader")
        };
        if (emphasized) column.CellStyle = (System.Windows.Style)FindResource("CalendarTotalCell");
        CalendarGrid.Columns.Add(column);
    }

    private sealed class CalendarRowView(ReportCalendarRow row, IReadOnlyList<DateOnly> months, Currency currency,
        DateOnly today, int periods)
    {
        private readonly string _format = $"N{currency.DecimalPlaces}";

        public bool IsSummary => row.Group is null;
        public string Label => row.Group is { } group ? ReportPlots.GroupLabel(group.Key, group.Label) : row.Metric switch
        {
            ReportCalendarMetric.Income => L.Get("ReportCalendar.Income"),
            ReportCalendarMetric.Expense => L.Get("ReportCalendar.Expenses"),
            _ => L.Get("ReportsWindow.NetFlows")
        };
        public string this[int index]
        {
            get
            {
                var month = months[index];
                if (row.Months.TryGetValue(month, out var cell)) return Format(cell.Amount, cell);
                return month > today ? "" : 0m.ToString(_format, DisplayCulture);
            }
        }
        public string Total => Format(row.Total.Amount, row.Total);
        public string Average => periods == 0 ? "—" : Format(row.Total.Average(periods, currency), row.Total);

        private string Format(decimal amount, ReportCalendarCell cell) => cell.Missing switch
        {
            0 => amount.ToString(_format, DisplayCulture),
            _ when cell.Entries == cell.Missing => "—*",
            _ => amount.ToString(_format, DisplayCulture) + "*"
        };
    }
}
