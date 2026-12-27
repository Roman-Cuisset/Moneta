using System.Globalization;
using System.Text;
using Moneta.Core;

namespace Moneta.Infrastructure.Exports;

public readonly record struct ExportProgress(int Completed, int Total);

public static class ExportFiles
{
    public static void WriteCategoryText(string destination, string text, bool overwrite)
    {
        ArgumentNullException.ThrowIfNull(text);
        WriteAtomic(destination, ".txt", overwrite, stream => stream.Write(new UTF8Encoding(false, true).GetBytes(text)), default);
    }

    public static string Extension(ExportFormat format) => format switch
    {
        ExportFormat.Csv => ".csv", ExportFormat.Excel => ".xlsx", ExportFormat.Qif => ".qif",
        ExportFormat.Ofx => ".ofx", ExportFormat.Pdf => ".pdf",
        _ => throw new ArgumentOutOfRangeException(nameof(format))
    };

    public static IReadOnlyList<string> Warnings(ExportLedger ledger, ExportFormat format, ExportOptions options, CultureInfo culture)
    {
        var notices = new List<string>();
        if (format == ExportFormat.Qif) notices.Add(L.Get("Export.QifLimits", culture));
        if (format == ExportFormat.Ofx) notices.Add(L.Get("Export.OfxLimits", culture));
        if (format == ExportFormat.Csv) notices.Add(L.Get("Export.CsvLimits", culture));
        if (format == ExportFormat.Excel) notices.Add(L.Get("Export.ExcelLimits", culture));
        if (format is ExportFormat.Csv or ExportFormat.Excel && !options.IncludeAllocations && ledger.Operations.Any(row => row.Allocations.Count > 0))
            notices.Add(L.Get("Export.ExcludedAllocations", culture));
        BankExchangeExport.Validate(ledger, format, options, culture);
        return notices;
    }

    public static void WriteLedger(string destination, bool overwrite, ExportLedger ledger, ExportFormat format,
        ExportOptions options, CultureInfo culture, IProgress<ExportProgress>? progress = null, CancellationToken token = default)
    {
        _ = Warnings(ledger, format, options, culture);
        if (format is ExportFormat.Csv or ExportFormat.Excel) ValidateColumns(options);
        var lastReported = 0;
        void Report(int count)
        {
            if (count != ledger.Operations.Count && count - lastReported < 256) return;
            lastReported = count;
            progress?.Report(new(count, ledger.Operations.Count));
        }
        WriteAtomic(destination, Extension(format), overwrite, (stream) =>
        {
            switch (format)
            {
                case ExportFormat.Csv: WriteCsv(stream, ledger, options, culture, Report, token); break;
                case ExportFormat.Excel: ExcelExport.Write(stream, ledger, options, culture, Report, token); break;
                case ExportFormat.Qif: BankExchangeExport.WriteQif(stream, ledger, options, Report, token); break;
                case ExportFormat.Ofx: BankExchangeExport.WriteOfx(stream, ledger, Report, token); break;
                case ExportFormat.Pdf:
                    var content = PrintableContent.Ledger(ledger, culture);
                    DocumentExport.WritePdf(stream, DocumentExport.Paginate(content, options.Layout, token), token);
                    break;
                default: throw new ArgumentOutOfRangeException(nameof(format));
            }
        }, token);
        Report(ledger.Operations.Count);
    }

    public static void WritePdf(string path, bool overwrite, PrintedDocument document, CancellationToken token = default) =>
        WriteAtomic(path, ".pdf", overwrite, stream => DocumentExport.WritePdf(stream, document, token), token);

    public static void WriteTable(string path, bool overwrite, PrintableContent content, ExportFormat format,
        ExportOptions options, CancellationToken token = default)
    {
        WriteAtomic(path, Extension(format), overwrite, stream =>
        {
            switch (format)
            {
                case ExportFormat.Pdf:
                    DocumentExport.WritePdf(stream, DocumentExport.Paginate(content, options.Layout, token), token);
                    break;
                case ExportFormat.Csv:
                    using (var writer = CsvWriter(stream, options))
                        foreach (var section in content.Sections)
                        {
                            CsvRecord(writer, [section.Title], options.Separator);
                            CsvRecord(writer, section.Headings, options.Separator);
                            foreach (var row in section.TypedRows ?? section.Rows.Select(row => row.Select(text => new ExportCell(text)).ToArray()))
                            {
                                token.ThrowIfCancellationRequested();
                                CsvCells(writer, row, options);
                            }
                            writer.WriteLine();
                        }
                    break;
                case ExportFormat.Excel:
                    ExcelExport.WriteTables(stream, content, token);
                    break;
                default: throw new ArgumentOutOfRangeException(nameof(format));
            }
        }, token);
    }

    private static void WriteAtomic(string destination, string extension, bool overwrite, Action<Stream> write, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var target = Path.GetFullPath(destination);
        var filename = Path.GetFileName(target);
        if (!Path.GetExtension(filename).Equals(extension, StringComparison.OrdinalIgnoreCase) ||
            filename.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || filename.EndsWith(' ') || filename.EndsWith('.'))
            throw new ArgumentException(L.Get("Export.InvalidDestination"));
        var folder = Path.GetDirectoryName(target)!;
        var existing = new FileInfo(target);
        if (existing.Exists && !overwrite) throw new IOException(L.Get("Export.DestinationExists"));
        var expectedLength = existing.Exists ? existing.Length : -1;
        var expectedWriteTime = existing.LastWriteTimeUtc;
        var temporary = Path.Combine(folder, $".moneta-export-{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 65536))
            {
                write(stream);
                token.ThrowIfCancellationRequested();
                stream.Flush(flushToDisk: true);
            }
            token.ThrowIfCancellationRequested();
            if (expectedLength >= 0)
            {
                existing.Refresh();
                if (!existing.Exists || existing.Length != expectedLength || existing.LastWriteTimeUtc != expectedWriteTime)
                    throw new IOException(L.Get("Export.DestinationChanged"));
                // Same-directory atomic rename avoids ReplaceFileW metadata-merge sharing failures on Windows.
                File.Move(temporary, target, overwrite: true);
            }
            else File.Move(temporary, target, overwrite: false);
        }
        finally { File.Delete(temporary); }
    }

    private static void ValidateColumns(ExportOptions options)
    {
        if (options.Columns.Count == 0 || options.Columns.Distinct().Count() != options.Columns.Count ||
            options.Columns.Any(column => !Enum.IsDefined(column)) ||
            options.IncludeAllocations && !options.Columns.Contains(ExportColumn.RowType))
            throw new ArgumentException(L.Get("Export.InvalidColumns"));
    }

    private static void WriteCsv(Stream stream, ExportLedger ledger, ExportOptions options, CultureInfo culture,
        Action<int> progress, CancellationToken token)
    {
        var columns = options.Columns;
        using var writer = CsvWriter(stream, options);
        if (options.Headers) CsvRecord(writer, columns.Select(column => LedgerTable.Heading(column, culture)), options.Separator);
        var table = new LedgerTable(ledger);
        var completed = 0;
        foreach (var (row, allocation) in table.Rows(options.IncludeAllocations))
        {
            token.ThrowIfCancellationRequested();
            CsvCells(writer, columns.Select(column => table.Cell(row, allocation, column)), options);
            if (allocation is null) progress(++completed);
        }
    }

    private static void CsvCells(TextWriter writer, IEnumerable<ExportCell> cells, ExportOptions options)
    {
        var first = true;
        var numberFormat = options.NumberFormat;
        foreach (var cell in cells)
        {
            if (!first) writer.Write(options.Separator);
            first = false;
            switch (cell.Value)
            {
                case string text: CsvField(writer, text, options.Separator, safeText: true); break;
                case decimal amount:
                    CsvField(writer, amount.ToString("F" + cell.DecimalPlaces, numberFormat), options.Separator, safeText: false);
                    break;
                case DateOnly date:
                    CsvField(writer, date.ToString(options.DateFormat, CultureInfo.InvariantCulture), options.Separator, safeText: false);
                    break;
            }
        }
        writer.WriteLine();
    }

    private static StreamWriter CsvWriter(Stream stream, ExportOptions options)
    {
        if (options.Separator is not (';' or ',' or '\t') || options.DecimalSeparator is not ('.' or ','))
            throw new ArgumentException(L.Get("Export.InvalidCsv"));
        Encoding encoding = options.Encoding switch
        {
            CsvEncoding.Utf8 => new UTF8Encoding(false, true),
            CsvEncoding.Utf8Bom => new UTF8Encoding(true, true),
            CsvEncoding.Windows1252 => CodePagesEncodingProvider.Instance.GetEncoding(1252, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback)!,
            CsvEncoding.Windows1251 => CodePagesEncodingProvider.Instance.GetEncoding(1251, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback)!,
            _ => throw new ArgumentOutOfRangeException(nameof(options))
        };
        return new StreamWriter(stream, encoding, 65536, leaveOpen: true) { NewLine = "\r\n" };
    }

    private static void CsvRecord(TextWriter writer, IEnumerable<string> values, char separator)
    {
        var first = true;
        foreach (var value in values)
        {
            if (!first) writer.Write(separator);
            first = false;
            CsvField(writer, value, separator, safeText: true);
        }
        writer.WriteLine();
    }

    private static void CsvField(TextWriter writer, string field, char separator, bool safeText)
    {
        var trimmed = field.AsSpan().TrimStart();
        if (safeText && ((trimmed.Length > 0 && trimmed[0] is '=' or '+' or '-' or '@') ||
                         (field.Length > 0 && field[0] is '\t' or '\r' or '\n')))
            field = "'" + field;
        if (field.AsSpan().IndexOfAny(separator, '"', '\r') >= 0 || field.Contains('\n'))
        {
            writer.Write('"');
            writer.Write(field.Replace("\"", "\"\"", StringComparison.Ordinal));
            writer.Write('"');
        }
        else writer.Write(field);
    }
}
