namespace Moneta.Core;

public enum ReportCalendarMetric { Income, Expense, Net }

public sealed record ReportCalendarCell(decimal Amount, int Entries, int Missing)
{
    public decimal Average(int periods, Currency currency)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(periods, 0);
        return RateConverter.Average(Amount, periods, currency);
    }
}

public sealed record ReportCalendarRow((string Key, string Label)? Group, ReportCalendarMetric Metric,
    IReadOnlyDictionary<DateOnly, ReportCalendarCell> Months, ReportCalendarCell Total);

public sealed record ReportCalendar(ReportGrouping Grouping, IReadOnlyList<DateOnly> Months, IReadOnlyList<ReportCalendarRow> Rows,
    int MonthlyPeriods, int AnnualPeriods, int FutureEntries, int Missing);

public sealed partial record ReportContent
{
    public ReportCalendar Calendar(ReportGrouping grouping, IReadOnlyList<ReportLine> futureBooked,
        DateOnly today, CancellationToken token = default)
    {
        var months = CalendarMonths(Criteria.From, Criteria.Through);
        var elapsed = new DateOnly(today.Year, today.Month, 1);
        var rows = Flows.Concat(futureBooked).ToArray();
        var activity = rows.ToLookup(row => MonthOf(row.Input.Date));
        var counted = months.Where(month => month <= elapsed || activity.Contains(month)).ToArray();

        ReportCalendarRow MakeRow((string Key, string Label)? group, ReportCalendarMetric metric, IEnumerable<ReportLine> lines)
        {
            token.ThrowIfCancellationRequested();
            var selected = metric switch
            {
                ReportCalendarMetric.Income => lines.Where(row => row.Input.FlowKind == HistoricalFlowKind.Income),
                ReportCalendarMetric.Expense => lines.Where(row => row.Input.FlowKind != HistoricalFlowKind.Income),
                _ => lines
            };
            ReportCalendarCell Calculate(IEnumerable<ReportLine> entries)
            {
                var totals = Sum(entries, Criteria.Target);
                var amount = metric switch
                {
                    ReportCalendarMetric.Income => totals.Income,
                    ReportCalendarMetric.Expense => totals.Expense,
                    _ => totals.Net
                };
                return new(amount, totals.Eligible, totals.Missing);
            }
            var selectedRows = selected.ToArray();
            var cells = selectedRows.GroupBy(row => MonthOf(row.Input.Date)).ToDictionary(month => month.Key, Calculate);
            return new(group, metric, cells, Calculate(selectedRows));
        }

        var results = Enum.GetValues<ReportCalendarMetric>().Select(metric => MakeRow(null, metric, rows)).ToList();
        foreach (var group in rows.GroupBy(row => GroupKey(row, grouping))
            .OrderBy(group => grouping == ReportGrouping.Month ? group.Key.Key : group.Key.Label, StringComparer.OrdinalIgnoreCase)
            .ThenBy(group => group.Key.Key, StringComparer.Ordinal))
        {
            results.Add(MakeRow(group.Key, ReportCalendarMetric.Net, group));
        }
        return new(grouping, months, results, counted.Length, counted.Select(month => month.Year).Distinct().Count(),
            futureBooked.Count, results[2].Total.Missing);
    }

    public static DateOnly[] CalendarMonths(DateOnly from, DateOnly through)
    {
        var count = (through.Year - from.Year) * 12 + through.Month - from.Month + 1;
        if (through < from || count > ReportCriteria.MaximumMonths)
            throw new ArgumentException(L.Get("FinancialReports.ChooseAccountsACurrencyAndAMaximumPeriod"));
        var first = MonthOf(from);
        return Enumerable.Range(0, count).Select(first.AddMonths).ToArray();
    }

    public static ReportLine[] CalendarFutureFlows(IEnumerable<ReportInput> rows, Currency target) =>
        rows.Select(row =>
        {
            HistoricalValuation.Validate(row.Input, target);
            return row.Input.SourceCode == target.Code
                ? new ReportLine(row.Subject, row.Input, RateConverter.ConvertQuoted(row.Input.NativeAmount, target, null, null), null, null, null)
                : new ReportLine(row.Subject, row.Input, null, null, HistoricalFailure.Future, L.Get("ReportCalendar.FutureRate"));
        }).ToArray();

    private static DateOnly MonthOf(DateOnly date) => new(date.Year, date.Month, 1);
}
