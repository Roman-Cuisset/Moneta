using System.Globalization;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using Moneta.Core;

namespace Moneta.Infrastructure.Exports;

internal static class ExcelExport
{
    private const int RowsPerSheet = 1_048_575;
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
    private const uint DateStyle = 1;
    private const uint HeadingStyle = 2;
    private const uint MoneyStyle = 3;

    internal static void Write(Stream stream, ExportLedger ledger, ExportOptions options, CultureInfo culture,
        Action<int> progress, CancellationToken token)
    {
        using var workbook = new WorkbookWriter(stream, token);
        var table = new LedgerTable(ledger);
        var headings = options.Columns.Select(column => LedgerTable.Heading(column, culture)).ToArray();
        IEnumerable<ExportCell[]> Rows(bool allocations)
        {
            var completed = 0;
            foreach (var row in ledger.Operations)
            {
                token.ThrowIfCancellationRequested();
                if (allocations)
                {
                    foreach (var child in row.Allocations)
                        yield return options.Columns.Select(column => table.Cell(row, child, column)).ToArray();
                }
                else
                {
                    yield return options.Columns.Select(column => table.Cell(row, null, column)).ToArray();
                    progress(++completed);
                }
            }
        }
        workbook.WriteSheets(L.Get("Export.Transactions", culture), headings, Rows(false));
        if (options.IncludeAllocations && ledger.Operations.Any(row => row.Allocations.Count > 0))
            workbook.WriteSheets(L.Get("Export.Allocations", culture), headings, Rows(true));

        var totals = ledger.NativeTotals(token);
        var currencies = ledger.Document.Currencies.ToDictionary(currency => currency.Code);
        workbook.WriteSheets(L.Get("Export.NativeTotals", culture),
            [L.Get("Export.Column.Currency", culture), L.Get("Export.Column.Amount", culture)],
            totals.OrderBy(pair => pair.Key).Select(pair =>
                new ExportCell[] { new(pair.Key), new(pair.Value, currencies[pair.Key].DecimalPlaces) }));
        if (ledger.ClosingBalances.Count > 0)
            workbook.WriteSheets(L.Get("Export.ClosingBalances", culture),
                [L.Get("Export.Column.Account", culture), L.Get("Export.Column.Currency", culture), L.Get("Export.Column.Amount", culture)],
                ledger.Accounts.Select(account => new ExportCell[] { new(account.Name), new(account.Currency.Code),
                    new(ledger.ClosingBalances[account.Id], account.Currency.DecimalPlaces) }));
    }

    internal static void WriteTables(Stream stream, PrintableContent content, CancellationToken token)
    {
        using var workbook = new WorkbookWriter(stream, token);
        foreach (var section in content.Sections)
            workbook.WriteSheets(section.Title, section.Headings, section.TypedRows ??
                section.Rows.Select(row => row.Select(text => new ExportCell(text)).ToArray()));
    }

    private sealed class WorkbookWriter : IDisposable
    {
        private readonly SpreadsheetDocument _document;
        private readonly WorkbookPart _book;
        private readonly Sheets _sheets;
        private readonly HashSet<string> _names = new(StringComparer.OrdinalIgnoreCase);
        private readonly CancellationToken _token;

        internal WorkbookWriter(Stream stream, CancellationToken token)
        {
            _token = token;
            _document = SpreadsheetDocument.Create(stream, SpreadsheetDocumentType.Workbook);
            _book = _document.AddWorkbookPart();
            _book.Workbook = new Workbook();
            _sheets = _book.Workbook.AppendChild(new Sheets());
            _book.AddNewPart<WorkbookStylesPart>().Stylesheet = CreateStyles();
        }

        internal void WriteSheets(string name, string[] headings, IEnumerable<ExportCell[]> rows)
        {
            using var source = rows.GetEnumerator();
            var more = source.MoveNext();
            do
            {
                _token.ThrowIfCancellationRequested();
                var part = _book.AddNewPart<WorksheetPart>();
                _sheets.Append(new Sheet { Id = _book.GetIdOfPart(part), SheetId = (uint)_sheets.Count() + 1, Name = UniqueName(name) });
                using var writer = OpenXmlWriter.Create(part);
                writer.WriteStartElement(new Worksheet());
                writer.WriteElement(new SheetViews(new SheetView(new Pane
                {
                    VerticalSplit = 1, TopLeftCell = "A2", ActivePane = PaneValues.BottomLeft, State = PaneStateValues.Frozen
                }) { WorkbookViewId = 0 }));
                var columns = new Columns();
                for (var index = 0; index < headings.Length; index++)
                {
                    var width = Math.Clamp(headings[index].Length + 5, 14, 46);
                    if (headings[index].Contains("ID", StringComparison.OrdinalIgnoreCase)) width = Math.Max(width, 38);
                    columns.Append(new Column { Min = (uint)index + 1, Max = (uint)index + 1, Width = width, CustomWidth = true });
                }
                writer.WriteElement(columns);
                writer.WriteStartElement(new SheetData());
                writer.WriteStartElement(new Row());
                foreach (var heading in headings) writer.WriteElement(Text(heading, HeadingStyle));
                writer.WriteEndElement();
                var count = 0;
                while (more && count < RowsPerSheet)
                {
                    _token.ThrowIfCancellationRequested();
                    writer.WriteStartElement(new Row());
                    foreach (var cell in source.Current) writer.WriteElement(ConvertCell(cell));
                    writer.WriteEndElement();
                    count++;
                    more = source.MoveNext();
                }
                writer.WriteEndElement();
                writer.WriteElement(new AutoFilter { Reference = $"A1:{ColumnName(headings.Length)}{count + 1}" });
                writer.WriteEndElement();
            } while (more);
        }

        private string UniqueName(string proposed)
        {
            var name = string.Concat(BankExchangeExport.XmlText(proposed)
                .Where(character => !"[]:*?/\\'".Contains(character))).Trim();
            if (name.Length == 0) name = "Moneta";
            var prefix = name[..Math.Min(26, name.Length)];
            var result = prefix;
            for (var suffix = 2; !_names.Add(result); suffix++) result = prefix + " " + suffix.ToString(Invariant);
            return result;
        }

        public void Dispose()
        {
            _book.Workbook!.Save();
            _document.Dispose();
        }
    }

    private static Cell ConvertCell(ExportCell item)
    {
        switch (item.Value)
        {
            case decimal number:
                // Excel stores numeric values with up to 15 significant decimal digits.
                var roundTrip = ((double)number).ToString("G15", Invariant);
                var exact = number.ToString("F" + item.DecimalPlaces, Invariant);
                return decimal.TryParse(roundTrip, NumberStyles.Float, Invariant, out var recovered) && recovered == number
                    ? new Cell { DataType = CellValues.Number, CellValue = new CellValue(exact), StyleIndex = MoneyStyle + (uint)item.DecimalPlaces }
                    : Text(exact);
            case DateOnly date when date >= new DateOnly(1900, 1, 1):
                var serial = date.DayNumber - new DateOnly(1899, 12, 31).DayNumber + (date >= new DateOnly(1900, 3, 1) ? 1 : 0);
                return new Cell { DataType = CellValues.Number, CellValue = new(serial.ToString(Invariant)), StyleIndex = DateStyle };
            case DateOnly date: return Text(date.ToString("yyyy-MM-dd", Invariant));
            case string text: return Text(text);
            default: return new Cell();
        }
    }

    private static Cell Text(string value, uint style = 0) => new()
    {
        DataType = CellValues.InlineString,
        InlineString = new InlineString(new Text(BankExchangeExport.XmlText(value)) { Space = SpaceProcessingModeValues.Preserve }),
        StyleIndex = style
    };

    private static string ColumnName(int column)
    {
        var name = "";
        do { column--; name = (char)('A' + column % 26) + name; column /= 26; } while (column > 0);
        return name;
    }

    private static Stylesheet CreateStyles()
    {
        var numbers = new NumberingFormats(new NumberingFormat { NumberFormatId = 164, FormatCode = "yyyy-mm-dd" });
        var fonts = new Fonts(new Font(new FontName { Val = "Calibri" }), new Font(new Bold(), new FontName { Val = "Calibri" }));
        var fills = new Fills(new Fill(new PatternFill { PatternType = PatternValues.None }),
            new Fill(new PatternFill { PatternType = PatternValues.Gray125 }));
        var borders = new Borders(new Border());
        var styles = new CellStyleFormats(new CellFormat());
        var cells = new CellFormats(new CellFormat(), new CellFormat { NumberFormatId = 164, ApplyNumberFormat = true },
            new CellFormat { FontId = 1, ApplyFont = true });
        for (uint places = 0; places <= 28; places++)
        {
            numbers.Append(new NumberingFormat { NumberFormatId = 165 + places, FormatCode = places == 0 ? "#,##0" : "#,##0." + new string('0', (int)places) });
            cells.Append(new CellFormat { NumberFormatId = 165 + places, ApplyNumberFormat = true });
        }
        return new Stylesheet(numbers, fonts, fills, borders, styles, cells,
            new CellStyles(new CellStyle { Name = "Normal", FormatId = 0, BuiltinId = 0 }));
    }
}
