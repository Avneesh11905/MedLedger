using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using MedLedger.Desktop.Helpers;

namespace MedLedger.Desktop.Controls;

public sealed record ChartPoint(string Label, decimal Value, string? ColorHex = null);

public sealed class LineAreaChartControl : Control
{
    public static readonly StyledProperty<IReadOnlyList<ChartPoint>?> ItemsProperty =
        AvaloniaProperty.Register<LineAreaChartControl, IReadOnlyList<ChartPoint>?>(nameof(Items));

    public static readonly StyledProperty<string> CurrencySymbolProperty =
        AvaloniaProperty.Register<LineAreaChartControl, string>(nameof(CurrencySymbol), "₹");

    public static readonly StyledProperty<string?> LineColorHexProperty =
        AvaloniaProperty.Register<LineAreaChartControl, string?>(nameof(LineColorHex), null);

    public static readonly StyledProperty<string> EmptyTextProperty =
        AvaloniaProperty.Register<LineAreaChartControl, string>(nameof(EmptyText), "No earnings recorded in this period.");

    static LineAreaChartControl()
    {
        AffectsRender<LineAreaChartControl>(ItemsProperty, CurrencySymbolProperty, LineColorHexProperty, EmptyTextProperty);
    }

    public IReadOnlyList<ChartPoint>? Items
    {
        get => GetValue(ItemsProperty);
        set => SetValue(ItemsProperty, value);
    }

    public string CurrencySymbol
    {
        get => GetValue(CurrencySymbolProperty);
        set => SetValue(CurrencySymbolProperty, value);
    }

    public string? LineColorHex
    {
        get => GetValue(LineColorHexProperty);
        set => SetValue(LineColorHexProperty, value);
    }

    public string EmptyText
    {
        get => GetValue(EmptyTextProperty);
        set => SetValue(EmptyTextProperty, value);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        ThemeManager.ThemeChanged += OnThemeChanged;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        ThemeManager.ThemeChanged -= OnThemeChanged;
        base.OnDetachedFromVisualTree(e);
    }

    private void OnThemeChanged(object? sender, EventArgs e) => InvalidateVisual();

    public override void Render(DrawingContext ctx)
    {
        base.Render(ctx);
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w < 40 || h < 40) return;

        var items = Items;
        if (items is null || items.Count == 0)
        {
            DrawEmptyState(ctx, this, w, h, EmptyText);
            return;
        }

        const double padLeft = 58;
        const double padRight = 18;
        const double padTop = 18;
        const double padBottom = 30;
        var plotW = Math.Max(10, w - padLeft - padRight);
        var plotH = Math.Max(10, h - padTop - padBottom);

        var maxVal = items.Max(p => p.Value);
        if (maxVal <= 0m) maxVal = 100m;
        var yMax = (double)maxVal * 1.15;

        var gridBrush = ThemeManager.ResolveBrush(this, "MlChartGrid", "#E2E8F0");
        var gridPen = new Pen(gridBrush, 1);
        var axisLabelBrush = ThemeManager.ResolveBrush(this, "MlChartLabel", "#64748B");
        var typeface = new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.Normal);

        const int gridSteps = 4;
        for (var i = 0; i <= gridSteps; i++)
        {
            var frac = i / (double)gridSteps;
            var y = padTop + plotH * (1.0 - frac);
            ctx.DrawLine(gridPen, new Point(padLeft, y), new Point(padLeft + plotW, y));

            var tickVal = yMax * frac;
            var ft = CreateText($"{CurrencySymbol}{FormatCompact(tickVal)}", 10, axisLabelBrush, typeface);
            ctx.DrawText(ft, new Point(Math.Max(2, padLeft - ft.Width - 6), y - ft.Height / 2));
        }

        var lineColor = string.IsNullOrWhiteSpace(LineColorHex)
            ? ThemeManager.ResolveColor(this, "MlChartPrimaryLine", "#0F766E")
            : Color.Parse(LineColorHex);
        var pts = new Point[items.Count];
        for (var i = 0; i < items.Count; i++)
        {
            var x = items.Count == 1
                ? padLeft + plotW / 2.0
                : padLeft + plotW * i / (items.Count - 1);
            var y = padTop + plotH * (1.0 - ((double)Math.Max(0m, items[i].Value) / yMax));
            pts[i] = new Point(x, y);
        }

        // Area fill under curve
        if (pts.Length >= 2)
        {
            var areaGeo = new StreamGeometry();
            using (var g = areaGeo.Open())
            {
                g.BeginFigure(new Point(pts[0].X, padTop + plotH), isFilled: true);
                for (var i = 0; i < pts.Length; i++)
                    g.LineTo(pts[i]);
                g.LineTo(new Point(pts[^1].X, padTop + plotH));
                g.EndFigure(isClosed: true);
            }
            var fillBrush = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
                GradientStops =
                {
                    new GradientStop(Color.FromArgb(75, lineColor.R, lineColor.G, lineColor.B), 0),
                    new GradientStop(Color.FromArgb(6, lineColor.R, lineColor.G, lineColor.B), 1)
                }
            };
            ctx.DrawGeometry(fillBrush, null, areaGeo);

            var lineGeo = new StreamGeometry();
            using (var g = lineGeo.Open())
            {
                g.BeginFigure(pts[0], isFilled: false);
                for (var i = 1; i < pts.Length; i++)
                    g.LineTo(pts[i]);
                g.EndFigure(isClosed: false);
            }
            ctx.DrawGeometry(null, new Pen(new SolidColorBrush(lineColor), 2.2), lineGeo);
        }

        // Dots & sparse X-axis labels
        var labelStep = Math.Max(1, (int)Math.Ceiling(items.Count / 7.0));
        var lineBrush = new SolidColorBrush(lineColor);
        var dotFillBrush = ThemeManager.ResolveBrush(this, "MlChartDotFill", "#FFFFFF");
        for (var i = 0; i < pts.Length; i++)
        {
            ctx.DrawEllipse(dotFillBrush, new Pen(lineBrush, 2), pts[i], 3.8, 3.8);

            if (i % labelStep == 0 || i == pts.Length - 1)
            {
                var lbl = CreateText(items[i].Label, 10, axisLabelBrush, typeface);
                var lx = Math.Clamp(pts[i].X - lbl.Width / 2, padLeft, padLeft + plotW - lbl.Width);
                ctx.DrawText(lbl, new Point(lx, padTop + plotH + 8));
            }
        }
    }

    internal static void DrawEmptyState(DrawingContext ctx, Control control, double w, double h, string text)
    {
        var brush = ThemeManager.ResolveBrush(control, "MlMuted", "#94A3B8");
        var ft = CreateText(text, 12, brush, new Typeface(FontFamily.Default));
        ctx.DrawText(ft, new Point((w - ft.Width) / 2, (h - ft.Height) / 2));
    }

    internal static FormattedText CreateText(string text, double size, IBrush brush, Typeface typeface)
        => new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, size, brush);

    internal static string FormatCompact(double value)
    {
        if (value >= 100000) return $"{value / 100000:0.#}L";
        if (value >= 1000) return $"{value / 1000:0.#}k";
        return $"{value:0}";
    }
}

public sealed class VerticalBarChartControl : Control
{
    public static readonly StyledProperty<IReadOnlyList<ChartPoint>?> ItemsProperty =
        AvaloniaProperty.Register<VerticalBarChartControl, IReadOnlyList<ChartPoint>?>(nameof(Items));

    public static readonly StyledProperty<string> CurrencySymbolProperty =
        AvaloniaProperty.Register<VerticalBarChartControl, string>(nameof(CurrencySymbol), "₹");

    public static readonly StyledProperty<string> DefaultBarColorHexProperty =
        AvaloniaProperty.Register<VerticalBarChartControl, string>(nameof(DefaultBarColorHex), "#0284C7");

    public static readonly StyledProperty<string> EmptyTextProperty =
        AvaloniaProperty.Register<VerticalBarChartControl, string>(nameof(EmptyText), "No data for this period.");

    static VerticalBarChartControl()
    {
        AffectsRender<VerticalBarChartControl>(ItemsProperty, CurrencySymbolProperty, DefaultBarColorHexProperty, EmptyTextProperty);
    }

    public IReadOnlyList<ChartPoint>? Items
    {
        get => GetValue(ItemsProperty);
        set => SetValue(ItemsProperty, value);
    }

    public string CurrencySymbol
    {
        get => GetValue(CurrencySymbolProperty);
        set => SetValue(CurrencySymbolProperty, value);
    }

    public string DefaultBarColorHex
    {
        get => GetValue(DefaultBarColorHexProperty);
        set => SetValue(DefaultBarColorHexProperty, value);
    }

    public string EmptyText
    {
        get => GetValue(EmptyTextProperty);
        set => SetValue(EmptyTextProperty, value);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        ThemeManager.ThemeChanged += OnThemeChanged;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        ThemeManager.ThemeChanged -= OnThemeChanged;
        base.OnDetachedFromVisualTree(e);
    }

    private void OnThemeChanged(object? sender, EventArgs e) => InvalidateVisual();

    public override void Render(DrawingContext ctx)
    {
        base.Render(ctx);
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w < 40 || h < 40) return;

        var items = Items;
        if (items is null || items.Count == 0)
        {
            LineAreaChartControl.DrawEmptyState(ctx, this, w, h, EmptyText);
            return;
        }

        const double padLeft = 58;
        const double padRight = 14;
        const double padTop = 24;
        const double padBottom = 34;
        var plotW = Math.Max(10, w - padLeft - padRight);
        var plotH = Math.Max(10, h - padTop - padBottom);

        var maxAbs = items.Max(p => Math.Abs(p.Value));
        if (maxAbs <= 0m) maxAbs = 100m;
        var yMax = (double)maxAbs * 1.15;

        var gridBrush = ThemeManager.ResolveBrush(this, "MlChartGrid", "#E2E8F0");
        var gridPen = new Pen(gridBrush, 1);
        var axisLabelBrush = ThemeManager.ResolveBrush(this, "MlChartLabel", "#64748B");
        var valueBrush = ThemeManager.ResolveBrush(this, "MlChartValue", "#0F172A");
        var typeface = new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.Normal);
        var boldTypeface = new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.SemiBold);

        const int gridSteps = 4;
        for (var i = 0; i <= gridSteps; i++)
        {
            var frac = i / (double)gridSteps;
            var y = padTop + plotH * (1.0 - frac);
            ctx.DrawLine(gridPen, new Point(padLeft, y), new Point(padLeft + plotW, y));

            var ft = LineAreaChartControl.CreateText($"{CurrencySymbol}{LineAreaChartControl.FormatCompact(yMax * frac)}", 10, axisLabelBrush, typeface);
            ctx.DrawText(ft, new Point(Math.Max(2, padLeft - ft.Width - 6), y - ft.Height / 2));
        }

        var slotW = plotW / items.Count;
        var barW = Math.Clamp(slotW * 0.56, 12, 54);
        var baseline = padTop + plotH;

        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            var barColorHex = string.IsNullOrWhiteSpace(item.ColorHex) ? DefaultBarColorHex : item.ColorHex;
            var barBrush = SolidColorBrush.Parse(barColorHex);

            var mag = (double)Math.Abs(item.Value);
            var barH = mag > 0 ? Math.Max(4, plotH * (mag / yMax)) : 0;
            var bx = padLeft + i * slotW + (slotW - barW) / 2.0;
            var by = baseline - barH;

            if (barH > 0)
            {
                var rect = new Rect(bx, by, barW, barH);
                ctx.DrawRectangle(barBrush, null, rect, 4, 4);
            }

            // Value label above bar
            var prefix = item.Value < 0m ? $"-{CurrencySymbol}" : CurrencySymbol;
            var valText = LineAreaChartControl.CreateText($"{prefix}{LineAreaChartControl.FormatCompact(mag)}", 9.5, valueBrush, boldTypeface);
            ctx.DrawText(valText, new Point(bx + (barW - valText.Width) / 2.0, Math.Max(2, by - valText.Height - 3)));

            // X-axis label
            var lbl = LineAreaChartControl.CreateText(item.Label, 10, axisLabelBrush, typeface);
            ctx.DrawText(lbl, new Point(bx + (barW - lbl.Width) / 2.0, baseline + 8));
        }
    }
}
