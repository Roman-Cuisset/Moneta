using System.Globalization;
using System.Text;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf;

namespace Moneta.Infrastructure.Exports;

public enum ExportPaper { A4, Letter }
public sealed record PrintLayout(ExportPaper Paper = ExportPaper.A4, bool Landscape = false, double MarginPoints = 38);
public sealed record PrintedText(string Text, double X, double Y, double Size, bool Bold);
public sealed record PrintedRule(double X, double Y, double Width);
public sealed record PrintedPage(IReadOnlyList<PrintedText> Text, IReadOnlyList<PrintedRule> Rules);
public sealed record PrintedDocument(string Title, double Width, double Height, IReadOnlyList<PrintedPage> Pages);

public static class DocumentExport
{
    private const double Small = 9;
    private const double Line = 12.5;
    private static readonly Lazy<bool> FontProvider = new(() =>
    {
        GlobalFontSettings.UseWindowsFontsUnderWindows = true;
        return true;
    });

    internal static XFont Font(double size, bool bold)
    {
        _ = FontProvider.Value;
        return new XFont("Arial", size, bold ? XFontStyleEx.Bold : XFontStyleEx.Regular);
    }

    public static PrintedDocument Paginate(PrintableContent content, PrintLayout layout, CancellationToken token = default)
    {
        if (!Enum.IsDefined(layout.Paper) || !double.IsFinite(layout.MarginPoints) || layout.MarginPoints is < 18 or > 90)
            throw new ArgumentOutOfRangeException(nameof(layout));
        var (width, height) = layout.Paper == ExportPaper.Letter ? (612d, 792d) : (595.28, 841.89);
        if (layout.Landscape) (width, height) = (height, width);
        using var graphics = XGraphics.CreateMeasureContext(new XSize(width, height), XGraphicsUnit.Point, XPageDirection.Downwards);
        var regular = Font(Small, false);
        var bold = Font(Small, true);
        var margin = layout.MarginPoints;
        var captions = width - 2 * margin;
        var bottom = height - margin - 24;
        var pages = new List<PrintedPage>();
        List<PrintedText> text = [];
        List<PrintedRule> rules = [];
        var cursor = 0d;
        var now = DateTime.Now.ToString("g", content.Culture);
        void StartPage()
        {
            token.ThrowIfCancellationRequested();
            if (pages.Count == 10_000) throw new ArgumentException(L.Get("Export.TooManyPages", content.Culture));
            text = [];
            rules = [];
            pages.Add(new(text, rules));
            cursor = margin;
            foreach (var line in Wrap(content.Title, Font(17, true), captions, graphics))
            {
                text.Add(new(line, margin, cursor, 17, true));
                cursor += 21;
            }
            foreach (var line in Wrap(content.Context, regular, captions, graphics))
            {
                text.Add(new(line, margin, cursor, Small, false));
                cursor += Line;
            }
            cursor += 10;
        }
        StartPage();
        foreach (var section in content.Sections)
        {
            token.ThrowIfCancellationRequested();
            var sum = section.Widths.Sum();
            var widths = section.Widths.Select(column => column * captions / sum).ToArray();
            if (widths.Length != section.Headings.Length || widths.Any(column => !double.IsFinite(column) || column < 12))
                throw new ArgumentException(L.Get("Export.InvalidColumns", content.Culture));
            var heads = section.Headings.Select((heading, index) => Wrap(heading, bold, widths[index] - 8, graphics)).ToArray();
            var headingLines = Wrap(section.Title, Font(11, true), captions, graphics);
            void BeginSection()
            {
                foreach (var line in headingLines)
                {
                    text.Add(new(line, margin, cursor, 11, true));
                    cursor += 15;
                }
                Place(heads, widths, heads.Max(column => column.Count), 0, true);
                rules.Add(new(margin, cursor, captions));
                cursor += 4;
            }
            void Place(IReadOnlyList<string>[] columns, double[] sizes, int lines, int offset, bool emphasis)
            {
                var x = margin;
                for (var index = 0; index < columns.Length; index++)
                {
                    var cell = columns[index];
                    for (var line = 0; line < lines && offset + line < cell.Count; line++)
                        text.Add(new(cell[offset + line], x + 3, cursor + line * Line, Small, emphasis));
                    x += sizes[index];
                }
                cursor += lines * Line;
            }
            var headerSize = 10 + headingLines.Count * 15 + heads.Max(column => column.Count) * Line;
            if (cursor + headerSize + Line > bottom) StartPage();
            BeginSection();
            foreach (var row in section.Rows)
            {
                token.ThrowIfCancellationRequested();
                if (row.Length != widths.Length) throw new ArgumentException(L.Get("Export.InvalidColumns", content.Culture));
                var cells = row.Select((value, index) => Wrap(value, regular, widths[index] - 8, graphics)).ToArray();
                var total = cells.Max(column => column.Count);
                var offset = 0;
                while (offset < total)
                {
                    var available = (int)Math.Floor((bottom - cursor - 4) / Line);
                    if (available < 1 || offset == 0 && total > available && total * Line < bottom - margin - headerSize - 75)
                    {
                        StartPage();
                        BeginSection();
                        available = (int)Math.Floor((bottom - cursor - 4) / Line);
                        if (available < 1) throw new ArgumentException(L.Get("Export.TooManyPages", content.Culture));
                    }
                    var take = Math.Min(available, total - offset);
                    Place(cells, widths, take, offset, false);
                    offset += take;
                }
                cursor += 2;
                rules.Add(new(margin, cursor, captions));
                cursor += 3;
            }
            cursor += 13;
        }
        for (var index = 0; index < pages.Count; index++)
            ((List<PrintedText>)pages[index].Text).Add(new($"{now}   ·   {index + 1} / {pages.Count}", margin, height - margin, Small, false));
        return new(content.Title, width, height, pages.AsReadOnly());
    }

    private static IReadOnlyList<string> Wrap(string value, XFont font, double width, XGraphics graphics)
    {
        var output = new List<string>();
        var current = new StringBuilder();
        foreach (var paragraph in value.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n'))
        {
            current.Clear();
            foreach (var word in paragraph.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            {
                var candidate = current.Length == 0 ? word : current + " " + word;
                if (graphics.MeasureString(candidate, font).Width <= width)
                {
                    current.Clear().Append(candidate);
                    continue;
                }
                if (current.Length > 0) output.Add(current.ToString());
                current.Clear();
                if (graphics.MeasureString(word, font).Width <= width) current.Append(word);
                else
                    foreach (var character in StringInfo.GetTextElementEnumerator(word).AsEnumerable())
                    {
                        if (current.Length > 0 && graphics.MeasureString(current.ToString() + character, font).Width > width)
                        {
                            output.Add(current.ToString());
                            current.Clear();
                        }
                        current.Append(character);
                    }
            }
            output.Add(current.ToString());
        }
        return output;
    }

    private static IEnumerable<string> AsEnumerable(this TextElementEnumerator elements)
    {
        while (elements.MoveNext()) yield return elements.GetTextElement();
    }

    internal static void WritePdf(Stream destination, PrintedDocument content, CancellationToken token)
    {
        using var pdf = new PdfDocument();
        pdf.Info.Title = content.Title;
        pdf.Info.Creator = "Moneta";
        var fonts = new Dictionary<(double, bool), XFont>();
        var pen = new XPen(XColor.FromArgb(210, 216, 224), 0.4);
        foreach (var page in content.Pages)
        {
            token.ThrowIfCancellationRequested();
            var output = pdf.AddPage();
            output.Width = XUnit.FromPoint(content.Width);
            output.Height = XUnit.FromPoint(content.Height);
            using var graphics = XGraphics.FromPdfPage(output);
            foreach (var rule in page.Rules) graphics.DrawLine(pen, rule.X, rule.Y, rule.X + rule.Width, rule.Y);
            foreach (var item in page.Text)
            {
                var key = (item.Size, item.Bold);
                if (!fonts.TryGetValue(key, out var font)) fonts.Add(key, font = Font(item.Size, item.Bold));
                graphics.DrawString(item.Text, font, XBrushes.Black, new XPoint(item.X, item.Y), XStringFormats.TopLeft);
            }
        }
        token.ThrowIfCancellationRequested();
        pdf.Save(destination, closeStream: false);
    }
}
