using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf;

namespace Moneta.Infrastructure.Exports;

public enum ExportPaper { A4, Letter }
public sealed record PrintLayout(ExportPaper Paper = ExportPaper.A4, bool Landscape = false, double MarginPoints = 38);
public sealed record PrintedText(string Text, double X, double Y, double Size, bool Bold, string? FontFamily = null);
public sealed record PrintedRule(double X, double Y, double Width);
public sealed record PrintableChart(string Title, string Caption, byte[] Png, double AspectRatio);
public sealed record PrintedChart(byte[] Png, double X, double Y, double Width, double Height);
public sealed record PrintedPage(IReadOnlyList<PrintedText> Text, IReadOnlyList<PrintedRule> Rules)
{
    public PrintedChart? Chart { get; init; }
}
public sealed record PrintedDocument(string Title, double Width, double Height, IReadOnlyList<PrintedPage> Pages,
    string FontFamily = DocumentExport.SegoeUi);

public static class DocumentExport
{
    public const string SegoeUi = "Segoe UI";
    public const string MicrosoftYaHei = "Microsoft YaHei";
    public const string YuGothic = "Yu Gothic";
    public const string Arial = "Arial";

    private const double Small = 9;
    private const double Line = 12.5;
    private static readonly Lazy<bool> FontProvider = new(() =>
    {
        if (GlobalFontSettings.FontResolver is null)
            GlobalFontSettings.FontResolver = new MonetaPdfFontResolver();
        return true;
    });

    internal static XFont Font(double size, bool bold, string family = SegoeUi)
    {
        _ = FontProvider.Value;
        return new XFont(family, size, bold ? XFontStyleEx.Bold : XFontStyleEx.Regular);
    }

    public static string PrimaryFontFamily(CultureInfo culture)
    {
        var name = culture.Name;
        if (name.StartsWith("zh", StringComparison.OrdinalIgnoreCase)) return MicrosoftYaHei;
        if (name.StartsWith("ja", StringComparison.OrdinalIgnoreCase)) return YuGothic;
        return SegoeUi;
    }

    public static string SelectFontFamily(string text, string primary)
    {
        var hasKana = false;
        var hasCjk = false;
        foreach (var ch in text)
        {
            if (ch is (>= '\u3040' and <= '\u30FF') or (>= '\u31F0' and <= '\u31FF') or (>= '\uFF65' and <= '\uFF9F'))
            {
                hasKana = true;
                break;
            }
            if (ch is (>= '\u3000' and <= '\u303F') or (>= '\u3400' and <= '\u4DBF') or (>= '\u4E00' and <= '\u9FFF')
                or (>= '\uF900' and <= '\uFAFF') or (>= '\uFF00' and <= '\uFF60'))
                hasCjk = true;
        }
        if (hasKana) return YuGothic;
        if (hasCjk) return primary == YuGothic ? YuGothic : MicrosoftYaHei;
        return primary;
    }

    public static PrintedDocument Paginate(PrintableContent content, PrintLayout layout, CancellationToken token = default)
    {
        if (!Enum.IsDefined(layout.Paper) || !double.IsFinite(layout.MarginPoints) || layout.MarginPoints is < 18 or > 90)
            throw new ArgumentOutOfRangeException(nameof(layout));
        var (width, height) = layout.Paper == ExportPaper.Letter ? (612d, 792d) : (595.28, 841.89);
        if (layout.Landscape) (width, height) = (height, width);
        var primary = PrimaryFontFamily(content.Culture);
        using var graphics = XGraphics.CreateMeasureContext(new XSize(width, height), XGraphicsUnit.Point, XPageDirection.Downwards);
        var fontCache = new Dictionary<(string, double, bool), XFont>();
        XFont GetFont(string family, double size, bool bold)
        {
            var key = (family, size, bold);
            if (!fontCache.TryGetValue(key, out var cached)) fontCache.Add(key, cached = Font(size, bold, family));
            return cached;
        }
        var margin = layout.MarginPoints;
        var captions = width - 2 * margin;
        var bottom = height - margin - 24;
        var pages = new List<PrintedPage>();
        List<PrintedText> text = [];
        List<PrintedRule> rules = [];
        var cursor = 0d;
        var fmt = content.EffectiveFormatCulture;
        var now = DateTime.Now.ToString(L.DatePatternFor(fmt) + " HH:mm", fmt);
        IReadOnlyList<string> WrapFor(string value, double size, bool bold, double maxWidth, out string chosenFamily)
        {
            chosenFamily = SelectFontFamily(value, primary);
            return Wrap(value, GetFont(chosenFamily, size, bold), maxWidth, graphics);
        }
        void StartPage()
        {
            token.ThrowIfCancellationRequested();
            if (pages.Count == 10_000) throw new ArgumentException(L.Get("Export.TooManyPages", content.Culture));
            text = [];
            rules = [];
            pages.Add(new(text, rules));
            cursor = margin;
            foreach (var line in WrapFor(content.Title, 17, true, captions, out var titleFamily))
            {
                text.Add(new(line, margin, cursor, 17, true, titleFamily));
                cursor += 21;
            }
            foreach (var line in WrapFor(content.Context, Small, false, captions, out var contextFamily))
            {
                text.Add(new(line, margin, cursor, Small, false, contextFamily));
                cursor += Line;
            }
            cursor += 10;
        }
        StartPage();
        for (var index = 0; index < content.Charts.Count; index++)
        {
            if (index != 0) StartPage();
            var chart = content.Charts[index];
            foreach (var line in WrapFor(chart.Title, 12, true, captions, out var chartFamily))
            {
                text.Add(new(line, margin, cursor, 12, true, chartFamily));
                cursor += 16;
            }
            foreach (var line in WrapFor(chart.Caption, Small, false, captions, out var captionFamily))
            {
                text.Add(new(line, margin, cursor, Small, false, captionFamily));
                cursor += Line;
            }
            cursor += 8;
            if (!double.IsFinite(chart.AspectRatio) || chart.AspectRatio <= 0 || cursor >= bottom)
                throw new ArgumentException(L.Get("Export.InvalidColumns", content.Culture));
            var chartWidth = Math.Min(captions, (bottom - cursor) * chart.AspectRatio);
            pages[^1] = pages[^1] with { Chart = new(chart.Png, margin, cursor, chartWidth, chartWidth / chart.AspectRatio) };
        }
        if (content.Charts.Count > 0 && content.Sections.Count > 0) StartPage();
        foreach (var section in content.Sections)
        {
            token.ThrowIfCancellationRequested();
            var sum = section.Widths.Sum();
            var widths = section.Widths.Select(column => column * captions / sum).ToArray();
            if (widths.Length != section.Headings.Length || widths.Any(column => !double.IsFinite(column) || column < 12))
                throw new ArgumentException(L.Get("Export.InvalidColumns", content.Culture));
            var heads = section.Headings.Select((heading, index) =>
            {
                var lines = WrapFor(heading, Small, true, widths[index] - 8, out var fam);
                return (Lines: lines, Family: fam);
            }).ToArray();
            var headingLines = WrapFor(section.Title, 11, true, captions, out var sectionFamily);
            void BeginSection()
            {
                foreach (var line in headingLines)
                {
                    text.Add(new(line, margin, cursor, 11, true, sectionFamily));
                    cursor += 15;
                }
                Place(heads, widths, heads.Max(column => column.Lines.Count), 0, true);
                rules.Add(new(margin, cursor, captions));
                cursor += 4;
            }
            void Place((IReadOnlyList<string> Lines, string Family)[] columns, double[] sizes, int lines, int offset, bool emphasis)
            {
                var x = margin;
                for (var index = 0; index < columns.Length; index++)
                {
                    var (cell, fam) = columns[index];
                    for (var line = 0; line < lines && offset + line < cell.Count; line++)
                        text.Add(new(cell[offset + line], x + 3, cursor + line * Line, Small, emphasis, fam));
                    x += sizes[index];
                }
                cursor += lines * Line;
            }
            var headerSize = 10 + headingLines.Count * 15 + heads.Max(column => column.Lines.Count) * Line;
            if (cursor + headerSize + Line > bottom) StartPage();
            BeginSection();
            foreach (var row in section.Rows)
            {
                token.ThrowIfCancellationRequested();
                if (row.Length != widths.Length) throw new ArgumentException(L.Get("Export.InvalidColumns", content.Culture));
                var cells = row.Select((value, index) =>
                {
                    var lines = WrapFor(value, Small, false, widths[index] - 8, out var fam);
                    return (Lines: lines, Family: fam);
                }).ToArray();
                var total = cells.Max(column => column.Lines.Count);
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
            ((List<PrintedText>)pages[index].Text).Add(new($"{now}   ·   {index + 1} / {pages.Count}", margin, height - margin, Small, false, primary));
        return new(content.Title, width, height, pages.AsReadOnly(), primary);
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
        var fonts = new Dictionary<(string, double, bool), XFont>();
        var pen = new XPen(XColor.FromArgb(210, 216, 224), 0.4);
        foreach (var page in content.Pages)
        {
            token.ThrowIfCancellationRequested();
            var output = pdf.AddPage();
            output.Width = XUnit.FromPoint(content.Width);
            output.Height = XUnit.FromPoint(content.Height);
            using var graphics = XGraphics.FromPdfPage(output);
            if (page.Chart is { } chart)
            {
                using var stream = new System.IO.MemoryStream(chart.Png, writable: false);
                using var image = XImage.FromStream(stream);
                graphics.DrawImage(image, chart.X, chart.Y, chart.Width, chart.Height);
            }
            foreach (var rule in page.Rules) graphics.DrawLine(pen, rule.X, rule.Y, rule.X + rule.Width, rule.Y);
            foreach (var item in page.Text)
            {
                var family = item.FontFamily ?? content.FontFamily;
                var key = (family, item.Size, item.Bold);
                if (!fonts.TryGetValue(key, out var font)) fonts.Add(key, font = Font(item.Size, item.Bold, family));
                graphics.DrawString(item.Text, font, XBrushes.Black, new XPoint(item.X, item.Y), XStringFormats.TopLeft);
            }
        }
        token.ThrowIfCancellationRequested();
        pdf.Save(destination, closeStream: false);
    }

    private sealed class MonetaPdfFontResolver : IFontResolver
    {
        private static readonly string FontsDir = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
        private readonly ConcurrentDictionary<string, byte[]> _cache = new(StringComparer.OrdinalIgnoreCase);

        public FontResolverInfo? ResolveTypeface(string familyName, bool bold, bool italic)
        {
            var normalized = familyName.Trim();
            var face = (normalized.ToLowerInvariant(), bold) switch
            {
                ("microsoft yahei" or "microsoft yahei ui", true) => "msyh-bold",
                ("microsoft yahei" or "microsoft yahei ui", false) => "msyh-regular",
                ("yu gothic" or "yu gothic ui", true) => "yugoth-bold",
                ("yu gothic" or "yu gothic ui", false) => "yugoth-regular",
                ("arial", true) => "arial-bold",
                ("arial", false) => "arial-regular",
                (_, true) => "segoe-bold",
                _ => "segoe-regular"
            };
            return new FontResolverInfo(face);
        }

        public byte[]? GetFont(string faceName) => _cache.GetOrAdd(faceName, LoadFace);

        private static byte[] LoadFace(string faceName)
        {
            string[] candidates = faceName switch
            {
                "msyh-bold" => ["msyhbd.ttc", "msyh.ttc", "simsun.ttc", "segoeuib.ttf", "arialbd.ttf"],
                "msyh-regular" => ["msyh.ttc", "simsun.ttc", "segoeui.ttf", "arial.ttf"],
                "yugoth-bold" => ["YuGothB.ttc", "YuGothM.ttc", "YuGothR.ttc", "msgothic.ttc", "msyhbd.ttc", "segoeuib.ttf", "arialbd.ttf"],
                "yugoth-regular" => ["YuGothR.ttc", "YuGothM.ttc", "msgothic.ttc", "msyh.ttc", "segoeui.ttf", "arial.ttf"],
                "arial-bold" => ["arialbd.ttf", "segoeuib.ttf"],
                "arial-regular" => ["arial.ttf", "segoeui.ttf"],
                "segoe-bold" => ["segoeuib.ttf", "arialbd.ttf"],
                _ => ["segoeui.ttf", "arial.ttf"]
            };
            foreach (var file in candidates)
            {
                var path = Path.Combine(FontsDir, file);
                if (!File.Exists(path)) continue;
                var raw = File.ReadAllBytes(path);
                if (raw.Length >= 12 && raw[0] == (byte)'t' && raw[1] == (byte)'t' && raw[2] == (byte)'c' && raw[3] == (byte)'f')
                    return ExtractFirstTtcFace(raw);
                return raw;
            }
            throw new InvalidOperationException($"Required Windows system font not found for face '{faceName}'.");
        }

        private static byte[] ExtractFirstTtcFace(byte[] ttc)
        {
            var faceCount = BinaryPrimitives.ReadUInt32BigEndian(ttc.AsSpan(8, 4));
            if (faceCount == 0) throw new InvalidDataException("Empty TrueType Collection.");
            var faceOffset = checked((int)BinaryPrimitives.ReadUInt32BigEndian(ttc.AsSpan(12, 4)));
            var numTables = BinaryPrimitives.ReadUInt16BigEndian(ttc.AsSpan(faceOffset + 4, 2));
            var headerSize = 12 + numTables * 16;
            var totalSize = headerSize;
            var tables = new (int OldOffset, int Length, int PaddedLength)[numTables];
            for (var i = 0; i < numTables; i++)
            {
                var entry = faceOffset + 12 + i * 16;
                var oldOffset = checked((int)BinaryPrimitives.ReadUInt32BigEndian(ttc.AsSpan(entry + 8, 4)));
                var length = checked((int)BinaryPrimitives.ReadUInt32BigEndian(ttc.AsSpan(entry + 12, 4)));
                var padded = (length + 3) & ~3;
                tables[i] = (oldOffset, length, padded);
                totalSize = checked(totalSize + padded);
            }
            var ttf = new byte[totalSize];
            Buffer.BlockCopy(ttc, faceOffset, ttf, 0, headerSize);
            var cursor = headerSize;
            for (var i = 0; i < numTables; i++)
            {
                var (oldOffset, length, padded) = tables[i];
                BinaryPrimitives.WriteUInt32BigEndian(ttf.AsSpan(12 + i * 16 + 8, 4), (uint)cursor);
                Buffer.BlockCopy(ttc, oldOffset, ttf, cursor, length);
                cursor += padded;
            }
            return ttf;
        }
    }
}
