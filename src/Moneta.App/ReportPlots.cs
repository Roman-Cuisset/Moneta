using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Moneta.Core;
using Moneta.Infrastructure.Exports;

namespace Moneta.App;

public sealed class ReportPlots : FrameworkElement
{
    public const int ModeDonut = 0;
    public const int ModeExpenseBars = 1;
    public const int ModeIncomeExpenseBars = 2;
    public const int ModeNetWorthLine = 3;
    public const int ModeCumulativeFlow = 4;
    public const int ModeAssetsLiabilities = 5;

    private static CultureInfo DisplayCulture => L.FormatCulture;
    internal static string GroupLabel(ReportGroup group) => GroupLabel(group.Key, group.Label);

    internal static string GroupLabel(string key, string label)
    {
        if (key == "others") return L.Get("Reports.OtherCategories");
        if (key == "uncategorized") return L.Get("ReportsWindow.WithoutCategory");
        if (key == "no-payee") return L.Get("Reports.NoPayee");
        if (key == "no-method") return L.Get("Reports.NoPaymentMethod");
        return DateOnly.TryParseExact(key + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture,
            DateTimeStyles.None, out var month) ? month.ToString("MMM yyyy", L.Culture) : label;
    }

    private static readonly string[] SliceBrushKeys =
    [
        "ChartIncomeBrush", "ChartExpenseBrush", "ChartBlueBrush",
        "ChartGoldBrush", "ChartGreenBrush", "ChartRoseBrush"
    ];

    private IReadOnlyList<ReportGroup> _groups = [];
    private IReadOnlyList<NetWorthPoint> _netWorth = [];
    private IReadOnlyList<NetWorthPoint> _comparisonNetWorth = [];
    private IReadOnlyList<CumulativeFlowPoint> _cumulative = [];
    private IReadOnlyList<NetWorthAccountPoint> _accountBalances = [];
    private readonly List<(Rect Bounds, string Tip)> _hitRegions = [];
    private Currency? _currency;
    private int _mode;
    private string? _lineLabel;
    private string? _comparisonLabel;
    private readonly ToolTip _hoverTip = new();

    private static readonly DependencyProperty PaletteTextProperty = DependencyProperty.Register(
        "PaletteText", typeof(Brush), typeof(ReportPlots), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public ReportPlots()
    {
        SetResourceReference(PaletteTextProperty, "TextBrush");
        ToolTip = _hoverTip;
        ToolTipService.SetInitialShowDelay(this, 80);
        ToolTipService.SetIsEnabled(this, false);
        MouseMove += OnHoverMove;
        MouseLeave += (_, _) =>
        {
            _hoverTip.IsOpen = false;
            ToolTipService.SetIsEnabled(this, false);
        };
    }

    public bool IsCompact { get; set; }
    public string EmptyDonutMessageKey { get; set; } = "ReportPlots.NoExpenditureValued";

    internal PrintableChart CaptureForPrint(string title, string caption)
    {
        var plot = new ReportPlots
        {
            _groups = _groups,
            _netWorth = _netWorth,
            _comparisonNetWorth = _comparisonNetWorth,
            _cumulative = _cumulative,
            _accountBalances = _accountBalances,
            _currency = _currency,
            _mode = _mode,
            _lineLabel = _lineLabel,
            _comparisonLabel = _comparisonLabel
        };
        plot.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("/Moneta.App;component/Themes/Light.xaml", UriKind.Relative)
        });
        var size = new Size(Math.Max(760, Math.Ceiling(MinWidth)), Math.Max(260, Math.Ceiling(double.IsFinite(Height) ? Height : 0)));
        var background = new Border { Background = Brushes.White, Child = plot };
        background.Measure(size);
        background.Arrange(new Rect(size));
        background.UpdateLayout();
        var scale = Math.Min(2, 4096 / Math.Max(size.Width, size.Height));
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(size.Width * scale), (int)Math.Ceiling(size.Height * scale),
            96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(background);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return new(title, caption, stream.ToArray(), size.Width / size.Height);
    }

    public void SetData(IReadOnlyList<ReportGroup> groups, Currency currency, int mode)
    {
        _groups = groups;
        _currency = currency;
        _mode = mode;
        var baseHeight = IsCompact ? 225 : 310;
        MinWidth = mode == ModeDonut ? (IsCompact ? 340 : 500) : Math.Max(IsCompact ? 320 : 500, 105 + Math.Max(1, groups.Count) * (IsCompact ? 42 : 70));
        Height = mode == ModeDonut ? Math.Max(IsCompact ? 220 : 285, 58 + groups.Count * 25) : baseHeight;
        InvalidateVisual();
    }

    public void SetNetWorthData(IReadOnlyList<NetWorthPoint> points, Currency currency, IReadOnlyList<NetWorthPoint>? comparison = null,
        string? lineLabel = null, string? comparisonLabel = null)
    {
        _netWorth = points;
        _comparisonNetWorth = comparison ?? [];
        _currency = currency;
        _mode = ModeNetWorthLine;
        _lineLabel = lineLabel;
        _comparisonLabel = comparisonLabel;
        MinWidth = IsCompact ? 320 : Math.Max(520, 120 + Math.Min(points.Count, 40) * 18);
        Height = IsCompact ? 225 : 310;
        InvalidateVisual();
    }

    public void SetCumulativeData(IReadOnlyList<CumulativeFlowPoint> points, Currency currency)
    {
        _cumulative = points;
        _currency = currency;
        _mode = ModeCumulativeFlow;
        MinWidth = IsCompact ? 320 : Math.Max(520, 120 + Math.Max(1, points.Count) * 44);
        Height = IsCompact ? 225 : 310;
        InvalidateVisual();
    }

    public void SetAssetsLiabilitiesData(IReadOnlyList<NetWorthAccountPoint> accounts, Currency currency)
    {
        _accountBalances = accounts;
        _currency = currency;
        _mode = ModeAssetsLiabilities;
        MinWidth = IsCompact ? 320 : 540;
        Height = Math.Max(IsCompact ? 210 : 260, 72 + accounts.Count * 30);
        InvalidateVisual();
    }

    private void OnHoverMove(object sender, MouseEventArgs e)
    {
        var pos = e.GetPosition(this);
        foreach (var (bounds, tip) in _hitRegions)
        {
            if (bounds.Contains(pos))
            {
                if (!Equals(_hoverTip.Content, tip))
                {
                    _hoverTip.IsOpen = false;
                    _hoverTip.Content = tip;
                }
                ToolTipService.SetIsEnabled(this, true);
                _hoverTip.IsOpen = true;
                return;
            }
        }
        _hoverTip.IsOpen = false;
        ToolTipService.SetIsEnabled(this, false);
    }

    private Typeface ActiveTypeface()
    {
        var family = System.Windows.Documents.TextElement.GetFontFamily(this) ?? new FontFamily("Segoe UI");
        return new Typeface(family, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    }

    protected override void OnRender(DrawingContext drawing)
    {
        base.OnRender(drawing);
        _hitRegions.Clear();
        if (_currency is null) return;
        var text = GetValue(PaletteTextProperty) as Brush ?? SystemColors.ControlTextBrush;
        var muted = TryFindResource("MutedBrush") as Brush ?? text;
        var divider = TryFindResource("DividerBrush") as Brush ?? muted;

        switch (_mode)
        {
            case ModeDonut:
                DrawDonut(drawing, text);
                break;
            case ModeExpenseBars:
            case ModeIncomeExpenseBars:
                DrawColumns(drawing, text, muted, divider);
                break;
            case ModeNetWorthLine:
                DrawNetWorthLine(drawing, text, muted, divider);
                break;
            case ModeCumulativeFlow:
                DrawCumulativeLine(drawing, text, muted, divider);
                break;
            case ModeAssetsLiabilities:
                DrawAssetsLiabilities(drawing, text, muted, divider);
                break;
        }
    }

    private void DrawDonut(DrawingContext drawing, Brush text)
    {
        if (_groups.Count == 0) { Write(drawing, L.Get(EmptyDonutMessageKey), 10, 20, text); return; }
        var total = _groups.Sum(row => row.Total.Expense);
        if (total == 0) { Write(drawing, L.Get(EmptyDonutMessageKey), 10, 20, text); return; }
        var radius = IsCompact ? 62.0 : 80.0;
        var thickness = IsCompact ? 24.0 : 32.0;
        var center = new Point(IsCompact ? 86 : 113, IsCompact ? 108 : 134);
        var legendX = IsCompact ? 176.0 : 240.0;
        var angle = -Math.PI / 2;
        var active = _groups.Where(item => item.Total.Expense > 0).ToArray();
        for (var index = 0; index < active.Length; index++)
        {
            var row = active[index];
            var share = row.Total.Expense / total;
            var next = angle + (double)share * (2 * Math.PI);
            var color = TryFindResource(SliceBrushKeys[index % SliceBrushKeys.Length]) as Brush ?? text;
            if (active.Length == 1) drawing.DrawEllipse(null, new Pen(color, thickness), center, radius, radius);
            else if (next > angle)
            {
                var arc = new StreamGeometry();
                using (var context = arc.Open())
                {
                    context.BeginFigure(PointAt(angle), false, false);
                    context.ArcTo(PointAt(next), new Size(radius, radius), 0, next - angle > Math.PI, SweepDirection.Clockwise, true, false);
                }
                drawing.DrawGeometry(null, new Pen(color, thickness), arc);
            }
            var rowY = (IsCompact ? 24 : 36) + index * (IsCompact ? 22 : 27);
            var labelText = $"{GroupLabel(row)} · {Number(row.Total.Expense)} {_currency!.Code} ({share.ToString("P1", DisplayCulture)})";
            drawing.DrawRoundedRectangle(color, null, new Rect(legendX, rowY + 4, 11, 11), 2, 2);
            var legendWidth = Math.Max(100, ActualWidth - legendX - 24);
            Write(drawing, labelText, legendX + 18, rowY, text, legendWidth);
            _hitRegions.Add((new Rect(legendX, rowY, legendWidth + 18, 22), labelText));
            angle = next;
        }
        Point PointAt(double value) => new(center.X + radius * Math.Cos(value), center.Y + radius * Math.Sin(value));
    }

    private void DrawColumns(DrawingContext drawing, Brush text, Brush muted, Brush divider)
    {
        if (_groups.Count == 0) return;
        const double origin = 100;
        var baseline = ActualHeight - 48;
        const double top = 60;
        var height = Math.Max(60, baseline - top);
        var spacing = Math.Clamp((ActualWidth - origin - 16) / _groups.Count, IsCompact ? 42 : 70, 180);
        var expenses = _groups.Max(row => row.Total.Expense);
        var maximum = _mode == ModeExpenseBars ? expenses : Math.Max(expenses, _groups.Max(row => row.Total.Income));
        var costs = TryFindResource("ChartExpenseBrush") as Brush ?? text;
        var accent = TryFindResource("ChartIncomeBrush") as Brush ?? SystemColors.HighlightBrush;
        var axis = new Pen(muted, 0.8);
        var gridPen = new Pen(divider, 0.6) { DashStyle = DashStyles.Dash };

        for (var g = 1; g <= 3; g++)
        {
            var gy = baseline - height * g / 3.0;
            drawing.DrawLine(gridPen, new Point(origin, gy), new Point(origin + spacing * _groups.Count, gy));
        }
        drawing.DrawLine(axis, new Point(origin, top), new Point(origin, baseline));
        drawing.DrawLine(axis, new Point(origin, baseline), new Point(origin + spacing * _groups.Count, baseline));
        Write(drawing, _currency!.Code, 10, 22, text, 86);
        Write(drawing, Number(maximum), 6, top - 8, text, 90);
        Write(drawing, "0", 6, baseline - 8, text, 90);
        var expensesLabel = L.Get("Common.Expenses");
        drawing.DrawRectangle(costs, null, new Rect(origin, 22, 12, 12));
        Write(drawing, expensesLabel, origin + 18, 19, text, 140);
        if (_mode == ModeIncomeExpenseBars)
        {
            var incomeX = origin + 18 + Math.Min(140, MeasureText(expensesLabel)) + 20;
            drawing.DrawRectangle(accent, null, new Rect(incomeX, 22, 12, 12));
            Write(drawing, L.Get("Common.Income"), incomeX + 18, 19, text, Math.Max(40, ActualWidth - incomeX - 24));
        }
        for (var index = 0; index < _groups.Count; index++)
        {
            var group = _groups[index];
            var x = origin + 12 + index * spacing;
            var barW = _mode == ModeIncomeExpenseBars ? Math.Min(16, Math.Max(8, (spacing - 12) / 2)) : Math.Min(24, Math.Max(10, spacing - 16));
            DrawBar(group.Total.Expense, x, barW, costs, $"{GroupLabel(group)} — {L.Get("Common.Expenses")}: {Number(group.Total.Expense)} {_currency.Code}");
            if (_mode == ModeIncomeExpenseBars)
                DrawBar(group.Total.Income, x + barW + 4, barW, accent, $"{GroupLabel(group)} — {L.Get("Common.Income")}: {Number(group.Total.Income)} {_currency.Code}");
            if (DateOnly.TryParseExact(group.Key + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var key))
                Write(drawing, key.ToString("MM/yy", DisplayCulture) + (group.Total.Missing > 0 ? " *" : ""), x - 4, baseline + 8, text, spacing);
        }
        if (maximum == 0) Write(drawing, L.Get("ReportPlots.NoAmountToBeRepresented"), origin + 25, top + height / 2, text);

        void DrawBar(decimal amount, double x, double width, Brush brush, string tip)
        {
            if (amount == 0 || maximum == 0) return;
            var size = (double)(amount / maximum) * height;
            var rect = new Rect(x, baseline - size, width, size);
            drawing.DrawRoundedRectangle(brush, null, rect, 2, 2);
            _hitRegions.Add((new Rect(x - 2, top, width + 4, height), tip));
        }
    }

    private void DrawNetWorthLine(DrawingContext drawing, Brush text, Brush muted, Brush divider)
    {
        if (_netWorth.Count == 0) { Write(drawing, L.Get("ReportPlots.NoAmountToBeRepresented"), 12, 24, text); return; }
        var valued = _netWorth.Where(p => p.NetWorth.HasValue).Select(p => p.NetWorth!.Value)
            .Concat(_comparisonNetWorth.Where(p => p.NetWorth.HasValue).Select(p => p.NetWorth!.Value)).ToList();
        if (valued.Count == 0) { Write(drawing, L.Get(_lineLabel is null ? "Reports.NetWorthUnavailable" : "Investments.Unavailable"), 12, 24, muted, Math.Max(200, ActualWidth - 24)); return; }

        var minVal = Math.Min(0m, valued.Min());
        var maxVal = Math.Max(0m, valued.Max());
        if (minVal == maxVal) { maxVal = minVal + 1m; }
        var range = maxVal - minVal;

        var origin = IsCompact ? 82.0 : 104.0;
        var rightPad = 22.0;
        var top = IsCompact ? 42.0 : 54.0;
        var bottom = ActualHeight - 40.0;
        var plotW = Math.Max(80, ActualWidth - origin - rightPad);
        var plotH = Math.Max(60, bottom - top);

        double MapX(int idx, int count) => count <= 1 ? origin + plotW / 2 : origin + plotW * idx / (count - 1);
        double MapY(decimal val) => bottom - (double)((val - minVal) / range) * plotH;

        var lineBrush = TryFindResource("ChartIncomeBrush") as Brush ?? text;
        var compBrush = TryFindResource("ChartBlueBrush") as Brush ?? muted;
        var warnBrush = TryFindResource("WarningBrush") as Brush ?? muted;
        var gridPen = new Pen(divider, 0.6) { DashStyle = DashStyles.Dash };
        var axisPen = new Pen(muted, 0.8);

        for (var g = 0; g <= 3; g++)
        {
            var gy = bottom - plotH * g / 3.0;
            drawing.DrawLine(gridPen, new Point(origin, gy), new Point(origin + plotW, gy));
        }
        var zeroY = MapY(0m);
        drawing.DrawLine(axisPen, new Point(origin, zeroY), new Point(origin + plotW, zeroY));
        drawing.DrawLine(axisPen, new Point(origin, top), new Point(origin, bottom));

        Write(drawing, _currency!.Code, 8, 16, text, origin - 12);
        Write(drawing, Number(maxVal), 6, top - 8, muted, origin - 10);
        Write(drawing, Number(minVal), 6, bottom - 8, muted, origin - 10);

        // Legend
        var primaryLegend = _lineLabel ?? L.Get("Reports.NetWorth");
        drawing.DrawLine(new Pen(lineBrush, 2.2), new Point(origin, 22), new Point(origin + 18, 22));
        Write(drawing, primaryLegend, origin + 24, 13, text, 220);
        if (_comparisonNetWorth.Count > 0)
        {
            var compX = origin + 24 + Math.Min(220, MeasureText(primaryLegend)) + 20;
            drawing.DrawLine(new Pen(compBrush, 1.8) { DashStyle = DashStyles.Dash }, new Point(compX, 22), new Point(compX + 18, 22));
            Write(drawing, _comparisonLabel ?? L.Get("Reports.ComparisonSeries"), compX + 24, 13, text, Math.Max(40, ActualWidth - compX - 25));
        }

        // Comparison dashed line
        if (_comparisonNetWorth.Count > 0)
            DrawPointSeries(_comparisonNetWorth, compBrush, 1.6, dashed: true, showMarkers: false);

        // Primary net worth line (breaks across missing points — never connects over 0!)
        DrawPointSeries(_netWorth, lineBrush, 2.4, dashed: false, showMarkers: true);

        // X-axis first/middle/last date labels
        var labelIndices = _netWorth.Count == 1 ? new[] { 0 } : _netWorth.Count == 2 ? new[] { 0, 1 } : new[] { 0, _netWorth.Count / 2, _netWorth.Count - 1 };
        foreach (var li in labelIndices)
        {
            var lx = MapX(li, _netWorth.Count);
            Write(drawing, _netWorth[li].Date.ToString("d", DisplayCulture), Math.Clamp(lx - 32, origin - 8, ActualWidth - 78), bottom + 8, muted, 82);
        }

        void DrawPointSeries(IReadOnlyList<NetWorthPoint> pts, Brush brush, double stroke, bool dashed, bool showMarkers)
        {
            var pen = new Pen(brush, stroke) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            if (dashed) pen.DashStyle = DashStyles.Dash;

            Point? prev = null;
            for (var i = 0; i < pts.Count; i++)
            {
                var p = pts[i];
                var x = MapX(i, pts.Count);
                if (p.NetWorth is { } val)
                {
                    var cur = new Point(x, MapY(val));
                    if (prev is { } last) drawing.DrawLine(pen, last, cur);
                    prev = cur;
                    if (showMarkers && (pts.Count <= 32 || i == 0 || i == pts.Count - 1))
                        drawing.DrawEllipse(brush, null, cur, 3.2, 3.2);
                    var tip = $"{p.Date.ToString("d", DisplayCulture)} · {Number(val)} {_currency!.Code}" +
                              (p.UsesPriorQuote ? " · " + L.Get("Fx.Old") : "") +
                              (p.UsesFallback ? " · " + L.Get("RateSources.Fallback") : "");
                    _hitRegions.Add((new Rect(x - 10, top, 20, plotH), tip));
                }
                else
                {
                    prev = null;
                    if (showMarkers)
                    {
                        var marker = new Point(x, zeroY);
                        drawing.DrawEllipse(null, new Pen(warnBrush, 1.8), marker, 4.5, 4.5);
                        var missing = string.Join(", ", p.MissingCurrencies);
                        _hitRegions.Add((new Rect(x - 10, top, 20, plotH),
                            $"{p.Date.ToString("d", DisplayCulture)} · {L.Get("ReportsWindow.NotAvailable")} ({missing})"));
                    }
                }
            }
        }
    }

    private void DrawCumulativeLine(DrawingContext drawing, Brush text, Brush muted, Brush divider)
    {
        if (_cumulative.Count == 0) { Write(drawing, L.Get("ReportPlots.NoAmountToBeRepresented"), 12, 24, text); return; }
        var minVal = Math.Min(0m, _cumulative.Min(p => p.CumulativeNet));
        var maxVal = Math.Max(0m, _cumulative.Max(p => p.CumulativeNet));
        if (minVal == maxVal) maxVal = minVal + 1m;
        var range = maxVal - minVal;

        const double origin = 104, rightPad = 22, top = 54;
        var bottom = ActualHeight - 40;
        var plotW = Math.Max(80, ActualWidth - origin - rightPad);
        var plotH = Math.Max(60, bottom - top);
        double MapX(int i) => _cumulative.Count <= 1 ? origin + plotW / 2 : origin + plotW * i / (_cumulative.Count - 1);
        double MapY(decimal val) => bottom - (double)((val - minVal) / range) * plotH;

        var accent = TryFindResource("ChartBlueBrush") as Brush ?? text;
        var gridPen = new Pen(divider, 0.6) { DashStyle = DashStyles.Dash };
        var axisPen = new Pen(muted, 0.8);
        for (var g = 0; g <= 3; g++)
        {
            var gy = bottom - plotH * g / 3.0;
            drawing.DrawLine(gridPen, new Point(origin, gy), new Point(origin + plotW, gy));
        }
        drawing.DrawLine(axisPen, new Point(origin, MapY(0m)), new Point(origin + plotW, MapY(0m)));
        drawing.DrawLine(axisPen, new Point(origin, top), new Point(origin, bottom));
        Write(drawing, _currency!.Code, 8, 16, text, 92);
        Write(drawing, Number(maxVal), 6, top - 8, muted, 94);
        Write(drawing, Number(minVal), 6, bottom - 8, muted, 94);
        drawing.DrawLine(new Pen(accent, 2.2), new Point(origin, 22), new Point(origin + 18, 22));
        Write(drawing, L.Get("Reports.CumulativeCashFlow"), origin + 24, 13, text, 260);

        var pen = new Pen(accent, 2.4);
        Point? prev = null;
        for (var i = 0; i < _cumulative.Count; i++)
        {
            var pt = _cumulative[i];
            var cur = new Point(MapX(i), MapY(pt.CumulativeNet));
            if (prev is { } last) drawing.DrawLine(pen, last, cur);
            prev = cur;
            drawing.DrawEllipse(accent, null, cur, 3.5, 3.5);
            Write(drawing, pt.Month.ToString("MM/yy", DisplayCulture), Math.Clamp(cur.X - 18, origin - 6, ActualWidth - 52), bottom + 8, muted, 48);
            _hitRegions.Add((new Rect(cur.X - 12, top, 24, plotH),
                $"{pt.Month.ToString("MMM yyyy", L.Culture)} · {Number(pt.CumulativeNet)} {_currency.Code}" +
                (pt.Complete ? "" : " *")));
        }
    }

    private void DrawAssetsLiabilities(DrawingContext drawing, Brush text, Brush muted, Brush divider)
    {
        if (_accountBalances.Count == 0) { Write(drawing, L.Get("ReportPlots.NoAmountToBeRepresented"), 12, 24, text); return; }
        var valued = _accountBalances.Where(a => a.ConvertedBalance.HasValue).Select(a => Math.Abs(a.ConvertedBalance!.Value)).ToList();
        var maxAbs = valued.Count > 0 ? Math.Max(1m, valued.Max()) : 1m;
        var labelW = IsCompact ? 130.0 : 185.0;
        var barAreaW = Math.Max(120, ActualWidth - labelW - 140);
        var zeroX = labelW + barAreaW / 2.0;

        var posBrush = TryFindResource("ChartIncomeBrush") as Brush ?? text;
        var negBrush = TryFindResource("ChartExpenseBrush") as Brush ?? text;
        var warnBrush = TryFindResource("WarningBrush") as Brush ?? muted;

        var assetsLabel = L.Get("Reports.Assets");
        drawing.DrawRectangle(posBrush, null, new Rect(labelW, 18, 12, 12));
        Write(drawing, assetsLabel, labelW + 18, 15, text, 140);
        var liabX = labelW + 18 + Math.Min(140, MeasureText(assetsLabel)) + 20;
        drawing.DrawRectangle(negBrush, null, new Rect(liabX, 18, 12, 12));
        Write(drawing, L.Get("Reports.Liabilities"), liabX + 18, 15, text, Math.Max(40, ActualWidth - liabX - 24));
        drawing.DrawLine(new Pen(muted, 0.9), new Point(zeroX, 42), new Point(zeroX, 48 + _accountBalances.Count * 30));

        for (var i = 0; i < _accountBalances.Count; i++)
        {
            var acc = _accountBalances[i];
            var y = 48 + i * 30;
            Write(drawing, acc.AccountName, 8, y + 3, text, labelW - 14);
            drawing.DrawLine(new Pen(divider, 0.4), new Point(8, y + 26), new Point(ActualWidth - 8, y + 26));
            if (acc.ConvertedBalance is { } val)
            {
                var w = (double)(Math.Abs(val) / maxAbs) * (barAreaW / 2.0);
                var rect = val >= 0
                    ? new Rect(zeroX, y + 4, Math.Max(2, w), 16)
                    : new Rect(zeroX - Math.Max(2, w), y + 4, Math.Max(2, w), 16);
                drawing.DrawRoundedRectangle(val >= 0 ? posBrush : negBrush, null, rect, 2, 2);
                var valueText = $"{Number(val)} {_currency!.Code}";
                Write(drawing, valueText, ActualWidth - 132, y + 3, text, 126);
                _hitRegions.Add((new Rect(labelW, y, ActualWidth - labelW, 26),
                    $"{acc.AccountName}: {valueText} ({acc.NativeBalance.ToString("G29", DisplayCulture)} {acc.CurrencyCode})"));
            }
            else
            {
                Write(drawing, L.Get("ReportsWindow.NotAvailable"), ActualWidth - 132, y + 3, warnBrush, 126);
                _hitRegions.Add((new Rect(labelW, y, ActualWidth - labelW, 26),
                    $"{acc.AccountName}: {L.Get("ReportsWindow.NotAvailable")} ({acc.NativeBalance.ToString("G29", DisplayCulture)} {acc.CurrencyCode})"));
            }
        }
    }

    private string Number(decimal amount) => amount.ToString($"N{_currency!.DecimalPlaces}", DisplayCulture);

    private double MeasureText(string value) =>
        new FormattedText(value, DisplayCulture, FlowDirection.LeftToRight, ActiveTypeface(), 12.5, Brushes.Black,
            VisualTreeHelper.GetDpi(this).PixelsPerDip).WidthIncludingTrailingWhitespace;

    private void Write(DrawingContext drawing, string value, double x, double y, Brush brush, double max = 240)
    {
        var label = new FormattedText(value, DisplayCulture, FlowDirection.LeftToRight, ActiveTypeface(), 12.5, brush,
            VisualTreeHelper.GetDpi(this).PixelsPerDip)
        {
            MaxTextWidth = Math.Max(10, max),
            MaxLineCount = 1,
            Trimming = TextTrimming.CharacterEllipsis
        };
        drawing.DrawText(label, new Point(x, y));
    }
}
