using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Xml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using Moneta.Core;
using Moneta.Infrastructure.Exports;
using Moneta.Infrastructure.Storage;

internal static class Mission36Benchmarks
{
    internal static void Run(string destination, bool onlyLargestPdf)
    {
        Directory.CreateDirectory(destination);
        var folder = Directory.CreateTempSubdirectory("Moneta36-volume-");
        var path = Path.Combine(folder.FullName, "volume.moneta");
        var culture = CultureInfo.GetCultureInfo("en-US");
        var firstDay = new DateOnly(2026, 12, 12);
        var currency = new CurrencyRegistry().Get("EUR");
        var account = new Account(Guid.NewGuid(), "Synthetic benchmark account", currency, 0)
        { Coordinates = new(NationalAccount: "0000123", BankCode: "00101") };
        var definition = FinancialDocument.New("Synthetic benchmark") with { Accounts = [account], SelectedAccountId = account.Id };
        var operations = Enumerable.Range(0, 100_000).Select(index => new TransactionChange(new(
            Guid.NewGuid(), account.Id, firstDay.AddDays(index / 50_000), "Synthetic operation " + index,
            new(""), new(""), 1.25m + index % 20, currency, TransactionDirection.Debit, ReconciliationStatus.Unmarked, ""), 0)).ToArray();
        var measurementsPath = Path.Combine(destination, "mesures-exports.tsv");
        var append = onlyLargestPdf && File.Exists(measurementsPath);
        using var measurements = new StreamWriter(measurementsPath, append);
        if (!append) measurements.WriteLine("operations\tstep\tmilliseconds\tmanaged_allocated_bytes\toutput_bytes");
        using var resources = new StreamWriter(Path.Combine(destination, "ressources-exports.tsv"), append);
        if (!append) resources.WriteLine("operations\tstep\tcpu_ms\tpeak_working_set_sampled_bytes\tpeak_private_sampled_bytes\tsamples");
        using var process = Process.GetCurrentProcess();
        try
        {
            using var file = MonetaFile.Create(path, definition, operations);
            foreach (var count in onlyLargestPdf ? new[] { 100_000 } : new[] { 50_000, 100_000 })
            {
                var elapsed = Stopwatch.StartNew();
                var startAllocations = GC.GetTotalAllocatedBytes(precise: true);
                using var readSample = new ResourceSample(process.Id);
                var data = MonetaFile.ReadExport(path, file.Snapshot, new(new LedgerSearchCriteria
                {
                    AccountIds = [account.Id], Through = firstDay.AddDays(count / 50_000 - 1)
                }, Statement: true));
                Require(data.Operations.Count == count, "size after reading");
                readSample.Record(resources, count, "SQLite");
                if (!append) Record(count, "SQLite", elapsed, startAllocations, 0);
                foreach (var format in onlyLargestPdf ? new[] { ExportFormat.Pdf } : Enum.GetValues<ExportFormat>())
                {
                    var target = Path.Combine(folder.FullName, format + ExportFiles.Extension(format));
                    var options = new ExportOptions { IncludeAllocations = false,
                        Columns = [ExportColumn.Date, ExportColumn.Label, ExportColumn.Amount, ExportColumn.Currency] };
                    startAllocations = GC.GetTotalAllocatedBytes(precise: true);
                    elapsed.Restart();
                    using var sample = new ResourceSample(process.Id);
                    PrintedDocument? printout = null;
                    if (format == ExportFormat.Pdf)
                    {
                        printout = DocumentExport.Paginate(PrintableContent.Ledger(data, culture), new());
                        ExportFiles.WritePdf(target, false, printout);
                    }
                    else ExportFiles.WriteLedger(target, false, data, format, options, culture);
                    Record(count, format.ToString(), elapsed, startAllocations, new FileInfo(target).Length);
                    sample.Record(resources, count, format.ToString());
                    var verified = format switch
                    {
                        ExportFormat.Csv => File.ReadLines(target).Count() - 1,
                        ExportFormat.Qif => File.ReadLines(target).Count(line => line == "^") - 1,
                        ExportFormat.Ofx => CountXml(target, "STMTTRN"),
                        ExportFormat.Excel => CountSheetRows(target),
                        _ => printout!.Pages.SelectMany(page => page.Text)
                            .Count(line => line.Text.StartsWith("Synthetic operation ", StringComparison.Ordinal))
                    };
                    Require(verified == count, $"size after writing {format}");
                    File.Delete(target);
                }
            }
        }
        finally
        {
            foreach (var file in folder.EnumerateFiles()) file.Delete();
            folder.Delete();
        }

        void Record(int amount, string step, Stopwatch elapsed, long allocations, long bytes)
        {
            var line = FormattableString.Invariant($"{amount}\t{step}\t{elapsed.ElapsedMilliseconds}\t{GC.GetTotalAllocatedBytes(true) - allocations}\t{bytes}");
            measurements.WriteLine(line);
            measurements.Flush();
            Console.WriteLine(line);
        }
    }

    private sealed class ResourceSample : IDisposable
    {
        private readonly Process process;
        private readonly System.Threading.Timer timer;
        private readonly TimeSpan startCpu;
        private long resident;
        private long privateBytes;
        private int samples;

        public ResourceSample(int processId)
        {
            process = Process.GetProcessById(processId);
            startCpu = process.TotalProcessorTime;
            Sample();
            timer = new(_ => Sample(), null, 25, 25);
        }

        private void Sample()
        {
            lock (process)
            {
                process.Refresh();
                resident = Math.Max(resident, process.WorkingSet64);
                privateBytes = Math.Max(privateBytes, process.PrivateMemorySize64);
                samples++;
            }
        }

        public void Record(StreamWriter writer, int operations, string stage)
        {
            timer.Change(Timeout.Infinite, Timeout.Infinite);
            lock (process)
            {
                Sample();
                var cpu = process.TotalProcessorTime - startCpu;
                writer.WriteLine(FormattableString.Invariant(
                    $"{operations}\t{stage}\t{cpu.TotalMilliseconds:F1}\t{resident}\t{privateBytes}\t{samples}"));
                writer.Flush();
            }
        }

        public void Dispose()
        {
            // Wait for a queued sample before disposing its process handle.
            timer.DisposeAsync().AsTask().GetAwaiter().GetResult();
            process.Dispose();
        }
    }

    private static int CountXml(string path, string element)
    {
        using var reader = XmlReader.Create(path);
        return Count(reader, element);
    }

    private static int CountSheetRows(string path)
    {
        using var document = SpreadsheetDocument.Open(path, false);
        var workbook = document.WorkbookPart!;
        var sheet = workbook.Workbook!.Sheets!.Elements<Sheet>().First();
        using var stream = workbook.GetPartById(sheet.Id!).GetStream(FileMode.Open, FileAccess.Read);
        using var reader = XmlReader.Create(stream);
        return Count(reader, "row") - 1;
    }

    private static int Count(XmlReader reader, string element)
    {
        var result = 0;
        while (reader.Read()) if (reader.NodeType == XmlNodeType.Element && reader.LocalName == element) result++;
        return result;
    }

    private static void Require(bool good, string action)
    {
        if (!good) throw new InvalidOperationException(action);
    }
}
