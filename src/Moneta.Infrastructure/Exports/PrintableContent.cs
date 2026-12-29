using System.Globalization;
using System.Text.Json;
using Moneta.Core;

namespace Moneta.Infrastructure.Exports;

public sealed record PrintableSection(string Title, string[] Headings, double[] Widths, IEnumerable<string[]> Rows)
{
    public IEnumerable<ExportCell[]>? TypedRows { get; init; }
}

public sealed record PrintableContent(string Title, string Context, CultureInfo Culture, IReadOnlyList<PrintableSection> Sections)
{
    public IReadOnlyList<PrintableChart> Charts { get; init; } = [];
    public CultureInfo? FormatCulture { get; init; }
    internal CultureInfo EffectiveFormatCulture => FormatCulture ?? Culture;

    public static PrintableContent Ledger(ExportLedger ledger, CultureInfo culture, CultureInfo? formatCulture = null)
    {
        var fmt = formatCulture ?? culture;
        string Key(string value) => L.Get("Export." + value, culture);
        string Head(ExportColumn column) => LedgerTable.Heading(column, culture);
        string Date(DateOnly value) => value.ToString(L.DatePatternFor(fmt), fmt);
        string Amount(decimal amount, Currency currency) => amount.ToString("F" + currency.DecimalPlaces, fmt) + " " + currency.Code;
        var units = ledger.Document.Currencies.ToDictionary(currency => currency.Code);
        var dates = ledger.Scope.Criteria;
        var start = dates.From ?? ledger.Operations.Select(row => row.Entry.Date).DefaultIfEmpty().Min();
        var through = dates.Through ?? ledger.Operations.Select(row => row.Entry.Date).DefaultIfEmpty().Max();
        var dateText = start == default && through == default ? "" :
            (start == default ? "…" : Date(start)) + " – " + (through == default ? "…" : Date(through));
        var totals = ledger.NativeTotals();
        var sections = new List<PrintableSection>
        {
            new(Key("NativeTotals"), [Head(ExportColumn.Currency), Head(ExportColumn.Amount)], [1, 2],
                totals.OrderBy(item => item.Key).Select(item => new[] { item.Key, Amount(item.Value, units[item.Key]) }))
        };
        var groups = ledger.Operations.ToLookup(row => row.Account.Id);
        var categoryNames = ledger.Document.Categories.ToDictionary(item => item.Id, item => item.Name);
        foreach (var account in ledger.Accounts)
        {
            var title = account.Name + " · " + account.Currency.Code;
            if (ledger.ClosingBalances.TryGetValue(account.Id, out var balance))
                title += " · " + Key("ClosingBalances") + " " + Amount(balance, account.Currency);
            sections.Add(new(title,
                [Head(ExportColumn.Date), Head(ExportColumn.Label), Head(ExportColumn.Category), Head(ExportColumn.Amount)],
                [1.12, 3.8, 2.2, 1.65], groups[account.Id].Select(row =>
                {
                    var value = row.Entry;
                    var related = row.Transfer is { } transfer ? $"{transfer.Source.Name} → {transfer.Destination.Name}\n" +
                        $"{Amount(ExactMoney.FromMinorUnits(transfer.DebitedMinor, transfer.Source.Currency), transfer.Source.Currency)} → " +
                        Amount(ExactMoney.FromMinorUnits(transfer.CreditedMinor, transfer.Destination.Currency), transfer.Destination.Currency) : "";
                    var allocations = row.Allocations.Count == 0 ? "" : string.Join("\n", row.Allocations.Select(part =>
                        $"{categoryNames[part.SubcategoryId ?? part.CategoryId]} · " +
                        Amount(ExactMoney.FromMinorUnits(value.Direction == TransactionDirection.Debit ? -part.AmountMinor : part.AmountMinor,
                            value.Currency), value.Currency)));
                    return new[]
                    {
                        Date(value.Date), string.Join("\n", new[] { value.Label, value.Payee.Name == value.Label ? "" : value.Payee.Name,
                            value.Details, related }.Where(text => !string.IsNullOrEmpty(text))),
                        string.Join("\n", new[] { value.Category.Name, value.Category.Subcategory, allocations }.Where(text => !string.IsNullOrEmpty(text))),
                        Amount(FinancialRules.SignedAmount(value), value.Currency)
                    };
                })));
        }
        return new(Key(ledger.Scope.Statement ? "Statement" : "Transactions"), $"{ledger.Document.Name}   {dateText}", culture, sections)
        { FormatCulture = fmt };
    }

    public static PrintableContent Coordinates(Account account, CultureInfo culture)
    {
        string Key(string value) => L.Get("BankCoordinates." + value, culture);
        return new(Key("Title"), account.Name, culture,
            [new(Key("Title"), [Key("Field"), Key("Value")], [1.4, 3], CoordinateRows(account, culture))]);
    }

    public static IEnumerable<string[]> CoordinateRows(Account account, CultureInfo culture)
    {
        var data = account.Coordinates;
        (string Key, string? Value)[] fields =
        [
            ("Holder", account.Holder), ("Bank", account.BankName), ("Address", data?.BankAddress),
            ("Iban", data?.Iban), ("Bic", data?.Bic), ("NationalAccount", data?.NationalAccount),
            ("BankCode", data?.BankCode), ("BranchCode", data?.BranchCode), ("RibKey", data?.RibKey),
            ("NationalIdentifier", data?.NationalIdentifier), ("LegacyReference", account.BankReference)
        ];
        return fields.Where(item => !string.IsNullOrWhiteSpace(item.Value))
            .Select(item => new[] { L.Get("BankCoordinates." + item.Key, culture), item.Value! });
    }

    public static PrintableContent Report(ReportContent report, string name, CultureInfo culture, CultureInfo? formatCulture = null,
        NetWorthSeries? netWorth = null, FinancialIndicators? indicators = null)
    {
        var fmt = formatCulture ?? culture;
        string Key(string value) => L.Get("Export." + value, culture);
        string Head(ExportColumn column) => LedgerTable.Heading(column, culture);
        var target = report.Criteria.Target;
        var totals = report.Totals();
        var amount = (decimal value) => value.ToString("F" + target.DecimalPlaces, fmt) + " " + target.Code;
        var lines = report.Flows.Concat(report.Balances);
        var sections = new List<PrintableSection>();
        var summary = new PrintableSection(Key("ReportTotals"),
            [Head(ExportColumn.Credit), Head(ExportColumn.Debit), Key("ConvertedNet"), Key("MissingConversions")], [1, 1, 1, 1],
            [new[] { amount(totals.Income), amount(totals.Expense), totals.Complete ? amount(totals.Net) : Key("Unavailable"), totals.Missing.ToString(fmt) }])
        { TypedRows = [new ExportCell[] { new(totals.Income, target.DecimalPlaces), new(totals.Expense, target.DecimalPlaces),
            new(totals.Complete ? totals.Net : null, target.DecimalPlaces), new((decimal)totals.Missing) }] };
        sections.Add(summary);

        if (indicators is not null)
        {
            var savingsRate = indicators.SavingsRate is { } sr ? sr.ToString("N1", fmt) + " %" : Key("Unavailable");
            var latest = netWorth?.Latest;
            var hasInvestments = latest is { Portfolios.Count: > 0 };
            var liquid = hasInvestments ? latest!.LiquidAssets : indicators.TotalAssets;
            var liabilities = hasInvestments ? latest!.Liabilities : indicators.TotalLiabilities;
            var net = hasInvestments ? latest!.NetWorth : indicators.NetWorth;
            var assets = liquid is { } a ? amount(a) : Key("Unavailable");
            var liab = liabilities is { } l ? amount(l) : Key("Unavailable");
            var nw = net is { } w ? amount(w) : Key("Unavailable");
            sections.Add(new(L.Get("Reports.Dashboard", culture),
                [L.Get(hasInvestments ? "Investments.Cash" : "Reports.Assets", culture), L.Get("Reports.Liabilities", culture),
                 L.Get("Reports.NetWorth", culture), L.Get("Reports.SavingsRate", culture)],
                [1, 1, 1, 1],
                [new[] { assets, liab, nw, savingsRate }])
            {
                TypedRows = [new ExportCell[] { new(liquid, target.DecimalPlaces),
                    new(liabilities, target.DecimalPlaces),
                    new(net, target.DecimalPlaces),
                    new(indicators.SavingsRate, 1) }]
            });
            if (hasInvestments)
                sections.Add(new(L.Get("Investments.Title", culture),
                    [L.Get("Investments.Portfolio", culture), L.Get("Investments.Value", culture)], [2, 1],
                    latest!.Portfolios.Select(item => new[] { item.Name, item.Value is { } val ? amount(val) : Key("Unavailable") }))
                {
                    TypedRows = latest.Portfolios.Select(item => new ExportCell[] { new(item.Name), new(item.Value, target.DecimalPlaces) })
                });
        }

        if (netWorth is { Points.Count: > 0 })
        {
            sections.Add(new(L.Get("Reports.NetWorthEvolution", culture),
                [Head(ExportColumn.Date), L.Get("Reports.Assets", culture), L.Get("Reports.Liabilities", culture),
                 L.Get("Reports.NetWorth", culture), Key("MissingConversions")],
                [1.1, 1.2, 1.2, 1.2, 1.5],
                netWorth.Points.Select(p => new[]
                {
                    p.Date.ToString(L.DatePatternFor(fmt), fmt),
                    p.Assets is { } a ? amount(a) : Key("Unavailable"),
                    p.Liabilities is { } l ? amount(l) : Key("Unavailable"),
                    p.NetWorth is { } w ? amount(w) : Key("Unavailable"),
                    Missing(p)
                }))
            {
                TypedRows = netWorth.Points.Select(p => new ExportCell[]
                {
                    new(p.Date),
                    new(p.Assets, target.DecimalPlaces),
                    new(p.Liabilities, target.DecimalPlaces),
                    new(p.NetWorth, target.DecimalPlaces),
                    new(Missing(p))
                })
            });
            string Missing(NetWorthPoint point)
            {
                var missing = string.Join(", ", point.MissingCurrencies);
                if (point.MissingInvestmentCount == 0) return missing;
                var positions = string.Format(fmt, L.Get("Investments.MissingPositions", culture), point.MissingInvestmentCount);
                return missing.Length == 0 ? positions : missing + " · " + positions;
            }
        }

        if (netWorth?.Decomposition is { } dec)
        {
            sections.Add(new(L.Get("Reports.FxDecomposition", culture),
                [L.Get("Reports.FlowEffect", culture), L.Get("Reports.FxEffect", culture),
                 L.Get("Reports.TotalChange", culture), L.Get("Reports.RoundingResidual", culture), L.Get("Export.Column.Notes", culture)],
                [1, 1, 1, 1, 2],
                [new[] { amount(dec.FlowEffect), amount(dec.FxEffect), amount(dec.TotalChange), amount(dec.RoundingResidual), L.Get("Reports.FlowEffectNote", culture) }])
            {
                TypedRows = [new ExportCell[] { new(dec.FlowEffect, target.DecimalPlaces), new(dec.FxEffect, target.DecimalPlaces),
                    new(dec.TotalChange, target.DecimalPlaces), new(dec.RoundingResidual, target.DecimalPlaces), new(L.Get("Reports.FlowEffectNote", culture)) }]
            });
        }

        string Evidence(ReportLine line) => report.QuoteFor(line) is { } quote ? $"{quote.Provider} · {quote.EffectiveDate:yyyy-MM-dd}" +
            (quote.FallbackFor is not null ? " · " + L.Get("RateSources.Fallback", culture) : "") +
            $"\n{quote.PublicationId:D}" :
            line.Failure is { } failure ? failure + " " + line.Detail : "";
        var movements = new PrintableSection(Key("ReportLines"), [Head(ExportColumn.Date), Head(ExportColumn.Account),
            Head(ExportColumn.Category), Head(ExportColumn.Currency), Key("NativeAmount"), Key("ConvertedAmount") + " " + target.Code, Key("Proof")],
            [1.1, 1.7, 1.5, 0.65, 1.3, 1.3, 2.2],
            lines.Select(line => new[]
            {
                line.Input.Date.ToString(L.DatePatternFor(fmt), fmt), line.Subject.Account,
                string.Join(" / ", new[] { line.Subject.Category, line.Subject.Subcategory }.OfType<string>()),
                line.Input.SourceCode, line.Input.NativeAmount.ToString("G29", fmt),
                line.Converted is { } converted ? amount(converted) : Key("Unavailable"),
                Evidence(line)
            }))
        {
            TypedRows = lines.Select(line => new ExportCell[]
            {
                new(line.Input.Date), new(line.Subject.Account),
                new(string.Join(" / ", new[] { line.Subject.Category, line.Subject.Subcategory }.OfType<string>())),
                new(line.Input.SourceCode),
                new(line.Input.NativeAmount, (decimal.GetBits(line.Input.NativeAmount)[3] >> 16) & 255),
                new(line.Converted, target.DecimalPlaces), new(Evidence(line))
            })
        };
        var json = new JsonSerializerOptions { WriteIndented = true };
        var proofs = new PrintableSection(Key("Proof"), [Key("Publication"), Key("StoredProof")], [1.2, 4],
            report.Quotations.Select(quote => new[]
            {
                quote.PublicationId.ToString("D"),
                JsonSerializer.Serialize(quote, json)
            }));
        sections.Add(movements);
        sections.Add(proofs);
        var period = $"{report.Criteria.From.ToString(L.DatePatternFor(fmt), fmt)} – {report.Criteria.Through.ToString(L.DatePatternFor(fmt), fmt)} · {target.Code}";
        return new(name, period, culture, sections) { FormatCulture = fmt };
    }

    public static PrintableContent BudgetAnnual(int year, IReadOnlyList<AnnualBudgetRow> rows, CultureInfo culture, CultureInfo? formatCulture = null)
    {
        var fmt = formatCulture ?? culture;
        var monthHeaders = Enumerable.Range(1, 12).Select(m => fmt.DateTimeFormat.GetAbbreviatedMonthName(m)).ToArray();
        var headings = new[] { L.Get("Common.Budget", culture) }
            .Concat(monthHeaders)
            .Concat([L.Get("ReportCalendar.Total", culture), L.Get("ReportsWindow.KnownAchievement", culture), L.Get("ReportsWindow.Stay", culture), L.Get("ReportsWindow.Use", culture)])
            .ToArray();
        var widths = new[] { 2.0 }.Concat(Enumerable.Repeat(0.72, 12)).Concat([1.0, 1.0, 1.0, 0.8]).ToArray();
        var tableRows = rows.Select(row =>
        {
            var cur = row.Currency;
            var cells = new List<string>(17) { row.Plan.Name };
            foreach (var cell in row.Months)
                cells.Add(cell.Planned.ToString("F" + cur.DecimalPlaces, fmt));
            cells.Add(row.TotalPlanned.ToString("F" + cur.DecimalPlaces, fmt) + " " + cur.Code);
            cells.Add(row.TotalActual.ToString("F" + cur.DecimalPlaces, fmt) + " " + cur.Code);
            cells.Add(row.TotalRemaining is { } rem ? rem.ToString("F" + cur.DecimalPlaces, fmt) + " " + cur.Code : L.Get("Export.Unavailable", culture));
            cells.Add(row.TotalPercent is { } pct ? pct.ToString("N1", fmt) + " %" : "—");
            return cells.ToArray();
        }).ToArray();
        return new(L.Get("Budget.AnnualTitle", culture), year.ToString(fmt), culture,
            [new(L.Get("Budget.AnnualTitle", culture), headings, widths, tableRows)]) { FormatCulture = fmt };
    }

    public static PrintableContent Forecast(CashFlowProjectionResult projection, ScenarioComparison? comparison,
        CultureInfo culture, CultureInfo? formatCulture = null)
    {
        var fmt = formatCulture ?? culture;
        var cur = projection.Target;
        var sections = new List<PrintableSection>
        {
            new(L.Get("Forecast.ProjectionSummary", culture),
                [L.Get("Common.Date", culture), L.Get("Forecast.ConsolidatedBalance", culture), L.Get("Forecast.Events", culture)],
                [1.0, 1.3, 3.0],
                projection.Points.Select(p => new[]
                {
                    p.Date.ToString(L.DatePatternFor(fmt), fmt),
                    p.ConsolidatedBalance is { } b ? b.ToString("F" + cur.DecimalPlaces, fmt) + " " + cur.Code : L.Get("Export.Unavailable", culture),
                    p.EventsSummary
                }))
        };
        if (comparison is not null)
        {
            sections.Add(new(L.Get("Scenario.ComparisonTitle", culture),
                [L.Get("Scenario.Metric", culture), L.Get("Scenario.Baseline", culture), L.Get("Scenario.Modified", culture), L.Get("Scenario.Delta", culture)],
                [1.6, 1.2, 1.2, 1.2],
                new[]
                {
                    new[]
                    {
                        L.Get("Forecast.FinalBalance", culture),
                        comparison.Baseline.FinalBalance is { } bf ? bf.ToString("F" + cur.DecimalPlaces, fmt) + " " + cur.Code : L.Get("Export.Unavailable", culture),
                        comparison.Modified.FinalBalance is { } mf ? mf.ToString("F" + cur.DecimalPlaces, fmt) + " " + cur.Code : L.Get("Export.Unavailable", culture),
                        comparison.FinalBalanceDelta is { } df ? df.ToString("F" + cur.DecimalPlaces, fmt) + " " + cur.Code : L.Get("Export.Unavailable", culture)
                    },
                    new[]
                    {
                        L.Get("Forecast.MinimumBalance", culture),
                        comparison.Baseline.MinimumBalance is { } bm ? bm.ToString("F" + cur.DecimalPlaces, fmt) + " " + cur.Code : L.Get("Export.Unavailable", culture),
                        comparison.Modified.MinimumBalance is { } mm ? mm.ToString("F" + cur.DecimalPlaces, fmt) + " " + cur.Code : L.Get("Export.Unavailable", culture),
                        comparison.MinimumBalanceDelta is { } dm ? dm.ToString("F" + cur.DecimalPlaces, fmt) + " " + cur.Code : L.Get("Export.Unavailable", culture)
                    }
                }));
        }
        return new(L.Get("ReportsWindow.Projections", culture),
            $"{projection.StartDate.ToString(L.DatePatternFor(fmt), fmt)} – {projection.EndDate.ToString(L.DatePatternFor(fmt), fmt)} · {projection.FxAssumptionNote}",
            culture, sections) { FormatCulture = fmt };
    }

    public static PrintableContent LoanSchedule(LoanTerms terms, LoanScheduleSummary summary,
        EarlyRepaymentComparison? early, CultureInfo culture, CultureInfo? formatCulture = null)
    {
        var fmt = formatCulture ?? culture;
        var cur = summary.Currency;
        string Amt(decimal v) => v.ToString("F" + cur.DecimalPlaces, fmt) + " " + cur.Code;
        var sections = new List<PrintableSection>
        {
            new(L.Get("Loan.SummaryTitle", culture),
                [L.Get("Loan.InitialPrincipal", culture), L.Get("Loan.TotalInterest", culture), L.Get("Loan.TotalFees", culture), L.Get("Loan.TotalInsurance", culture), L.Get("Loan.TotalCost", culture), L.Get("Loan.TotalPaid", culture)],
                [1, 1, 1, 1, 1, 1],
                [new[] { Amt(summary.InitialPrincipal), Amt(summary.TotalInterest), Amt(summary.TotalFees), Amt(summary.TotalInsurance), Amt(summary.TotalCost), Amt(summary.TotalPaid) }]),
            new(L.Get("Loan.AmortizationTable", culture),
                ["#", L.Get("Common.Date", culture), L.Get("Loan.Payment", culture), L.Get("Loan.Principal", culture), L.Get("Loan.Interest", culture), L.Get("Loan.Insurance", culture), L.Get("Loan.Fees", culture), L.Get("Loan.Remaining", culture)],
                [0.45, 0.95, 1.0, 1.0, 0.95, 0.9, 0.8, 1.05],
                summary.Rows.Select(r => new[]
                {
                    r.Number.ToString(fmt),
                    r.Date.ToString(L.DatePatternFor(fmt), fmt),
                    Amt(r.TotalPayment), Amt(r.Principal), Amt(r.Interest), Amt(r.Insurance), Amt(r.Fees), Amt(r.RemainingPrincipal)
                }))
        };
        if (early is not null)
        {
            sections.Add(new(L.Get("Loan.EarlyRepaymentTitle", culture),
                [L.Get("Loan.TotalInterest", culture), L.Get("Loan.TotalCost", culture), L.Get("Loan.InterestSaved", culture)],
                [1.2, 1.2, 1.2],
                [new[] { Amt(early.After.TotalInterest), Amt(early.After.TotalCost), Amt(early.InterestSaved) }]));
        }
        return new(terms.Name, $"{summary.ConventionsNote} · {summary.NominalAnnualRate * 100m:N3} %", culture, sections) { FormatCulture = fmt };
    }
}
