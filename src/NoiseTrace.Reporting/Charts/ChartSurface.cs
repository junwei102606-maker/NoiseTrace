using System.Globalization;
using NoiseTrace.Reporting.Fonts;
using NoiseTrace.Reporting.Text;
using SkiaSharp;

namespace NoiseTrace.Reporting.Charts;

/// <summary>
/// Drawing context of one chart: a canvas in logical pixels (already scaled to the device), the palette, text
/// helpers and the axis furniture shared by all chart types. Single-threaded, lives for one render call.
/// </summary>
internal sealed class ChartSurface : IDisposable
{
    public const float TickFont = 11f;
    public const float LabelFont = 11f;
    public const float TitleFont = 13f;

    private readonly SKPaint _fill = new() { IsAntialias = true, Style = SKPaintStyle.Fill };
    private readonly SKPaint _stroke = new() { IsAntialias = true, Style = SKPaintStyle.Stroke };
    private readonly SKPaint _textPaint = new() { IsAntialias = true, Style = SKPaintStyle.Fill };

    public ChartSurface(SKCanvas canvas, float width, float height, float scale, ChartPalette palette)
    {
        Canvas = canvas;
        Width = width;
        Height = height;
        Scale = scale;
        Palette = palette;
        Painter = new TextPainter();
    }

    public SKCanvas Canvas { get; }
    public float Width { get; }
    public float Height { get; }
    /// <summary>Device pixels per logical pixel.</summary>
    public float Scale { get; }
    public ChartPalette Palette { get; }
    public TextPainter Painter { get; }

    /// <summary>Moves a coordinate onto the centre of a device pixel so 1 px lines stay crisp.</summary>
    public float Snap(float v) => (MathF.Floor(v * Scale) + 0.5f) / Scale;

    public float Measure(string text, float size, bool bold = false) => Painter.Measure(text, size, bold);

    public void FillRect(SKRect rect, SKColor color)
    {
        _fill.Color = color;
        Canvas.DrawRect(rect, _fill);
    }

    public void FillRoundRect(SKRect rect, float radius, SKColor color)
    {
        _fill.Color = color;
        Canvas.DrawRoundRect(rect, radius, radius, _fill);
    }

    public void StrokeRect(SKRect rect, SKColor color, float width = 1f)
    {
        _stroke.Color = color;
        _stroke.StrokeWidth = width;
        _stroke.PathEffect = null;
        Canvas.DrawRect(new SKRect(Snap(rect.Left), Snap(rect.Top), Snap(rect.Right), Snap(rect.Bottom)), _stroke);
    }

    public void StrokeRoundRect(SKRect rect, float radius, SKColor color, float width = 1f)
    {
        _stroke.Color = color;
        _stroke.StrokeWidth = width;
        _stroke.PathEffect = null;
        Canvas.DrawRoundRect(rect, radius, radius, _stroke);
    }

    public void Line(float x1, float y1, float x2, float y2, SKColor color, float width = 1f, float[]? dash = null)
    {
        _stroke.Color = color;
        _stroke.StrokeWidth = width;
        if (dash is null)
        {
            _stroke.PathEffect = null;
            Canvas.DrawLine(x1, y1, x2, y2, _stroke);
        }
        else
        {
            using var effect = SKPathEffect.CreateDash(dash, 0);
            _stroke.PathEffect = effect;
            Canvas.DrawLine(x1, y1, x2, y2, _stroke);
            _stroke.PathEffect = null;
        }
    }

    public void StrokePath(SKPath path, SKColor color, float width, bool round = true)
    {
        _stroke.Color = color;
        _stroke.StrokeWidth = width;
        _stroke.PathEffect = null;
        _stroke.StrokeJoin = round ? SKStrokeJoin.Round : SKStrokeJoin.Miter;
        _stroke.StrokeCap = round ? SKStrokeCap.Round : SKStrokeCap.Butt;
        Canvas.DrawPath(path, _stroke);
        _stroke.StrokeJoin = SKStrokeJoin.Miter;
        _stroke.StrokeCap = SKStrokeCap.Butt;
    }

    public void FillPath(SKPath path, SKColor color)
    {
        _fill.Color = color;
        Canvas.DrawPath(path, _fill);
    }

    public void FillCircle(float x, float y, float radius, SKColor color)
    {
        _fill.Color = color;
        Canvas.DrawCircle(x, y, radius, _fill);
    }

    public void StrokeCircle(float x, float y, float radius, SKColor color, float width = 1f)
    {
        _stroke.Color = color;
        _stroke.StrokeWidth = width;
        _stroke.PathEffect = null;
        Canvas.DrawCircle(x, y, radius, _stroke);
    }

    /// <summary>Draws one line of text; <paramref name="y"/> is the baseline.</summary>
    public float Label(string text, float x, float y, float size, SKColor color, HAlign align = HAlign.Left, bool bold = false)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        _textPaint.Color = color;
        return Painter.Draw(Canvas, text, x, y, size, _textPaint, bold, align);
    }

    /// <summary>Draws text vertically centred on <paramref name="centerY"/>.</summary>
    public float LabelMiddle(string text, float x, float centerY, float size, SKColor color, HAlign align = HAlign.Left, bool bold = false)
    {
        var cap = Painter.Metrics(size, bold).CapHeight;
        return Label(text, x, centerY + cap / 2, size, color, align, bold);
    }

    /// <summary>Text rotated 90 degrees counter-clockwise, centred on the given point (value-axis titles).</summary>
    public void RotatedLabel(string text, float centerX, float centerY, float size, SKColor color)
    {
        if (string.IsNullOrEmpty(text)) return;
        Canvas.Save();
        Canvas.Translate(centerX, centerY);
        Canvas.RotateDegrees(-90);
        var cap = Painter.Metrics(size).CapHeight;
        Label(text, 0, cap / 2, size, color, HAlign.Center);
        Canvas.Restore();
    }

    /// <summary>Background, optional title and origin tag. Returns the y coordinate where content may start.</summary>
    public float DrawHeader(ChartSpec spec)
    {
        FillRect(new SKRect(0, 0, Width, Height), Palette.Background);
        var hasTitle = !string.IsNullOrWhiteSpace(spec.Title);
        var hasTag = !string.IsNullOrWhiteSpace(spec.OriginTag?.Text);
        if (!hasTitle && !hasTag) return 8;

        var tagWidth = 0f;
        if (hasTag)
        {
            const float size = 10f;
            var (text, simulated) = spec.OriginTag!;
            var (fill, ink) = simulated ? (Palette.VioletSubtle, Palette.Violet) : (Palette.InfoSubtle, Palette.Info);
            tagWidth = Measure(text, size, true) + 14;
            var rect = new SKRect(Width - 10 - tagWidth, 6, Width - 10, 24);
            FillRoundRect(rect, 3, fill);
            StrokeRoundRect(rect, 3, ink, 1);
            LabelMiddle(text, rect.MidX, rect.MidY, size, ink, HAlign.Center, true);
        }
        if (hasTitle)
        {
            var available = Width - 24 - (hasTag ? tagWidth + 12 : 0);
            Label(Painter.Ellipsize(spec.Title!, available, TitleFont, true), 12, 20, TitleFont, Palette.Text, HAlign.Left, true);
        }
        return 32;
    }

    /// <summary>A centred message for charts that have nothing to draw.</summary>
    public void DrawMessage(string text, SKRect area)
    {
        var lines = Wrap(text, area.Width - 24, LabelFont);
        var y = area.MidY - lines.Count * 8f + 4;
        foreach (var line in lines)
        {
            Label(line, area.MidX, y, LabelFont, Palette.TextMuted, HAlign.Center);
            y += 16;
        }
    }

    /// <summary>Simple word wrap for annotations inside charts.</summary>
    public List<string> Wrap(string text, float maxWidth, float size, bool bold = false)
    {
        var layout = TextLayout.Create(text, new TextStyle(size, bold, SKColors.Black), maxWidth, Painter);
        var lines = new List<string>(layout.Lines.Count);
        for (var i = 0; i < layout.Lines.Count; i++) lines.Add(layout.LineText(i).TrimEnd());
        return lines;
    }

    // ---- axes ----------------------------------------------------------------------------------------------

    /// <summary>Widest tick label of a value axis, to size the left margin.</summary>
    public float MaxLabelWidth(double[] ticks, string format)
    {
        var width = 0f;
        foreach (var tick in ticks)
            width = Math.Max(width, Measure(tick.ToString(format, CultureInfo.InvariantCulture), TickFont));
        return width;
    }

    /// <summary>Horizontal grid lines, tick labels left of the plot and the rotated axis title.</summary>
    public void DrawValueAxis(SKRect plot, double min, double max, double[] ticks, string format, string title, float titleX,
        bool grid = true)
    {
        foreach (var tick in ticks)
        {
            var y = Snap(plot.Bottom - (float)((tick - min) / (max - min)) * plot.Height);
            if (y < plot.Top - 0.6f || y > plot.Bottom + 0.6f) continue;
            if (grid) Line(plot.Left, y, plot.Right, y, Palette.Grid);
            Line(plot.Left - 4, y, plot.Left, y, Palette.Frame);
            LabelMiddle(tick.ToString(format, CultureInfo.InvariantCulture), plot.Left - 7, y, TickFont, Palette.TextMuted, HAlign.Right);
        }
        RotatedLabel(title, titleX, plot.MidY, LabelFont, Palette.TextSecondary);
    }

    /// <summary>Time ticks under the plot; labels that would touch their neighbour are skipped.</summary>
    public void DrawTimeAxis(SKRect plot, double start, double end, string? title, bool grid, bool labels = true)
    {
        var maxTicks = Math.Max(2, (int)(plot.Width / 70));
        var ticks = Ticks.Time(start, end, maxTicks, out var tenths);
        var lastRight = float.NegativeInfinity;
        foreach (var tick in ticks)
        {
            var x = Snap(plot.Left + (float)((tick - start) / (end - start)) * plot.Width);
            if (x < plot.Left - 0.6f || x > plot.Right + 0.6f) continue;
            if (grid) Line(x, plot.Top, x, plot.Bottom, Palette.Grid);
            if (!labels) continue;
            Line(x, plot.Bottom, x, plot.Bottom + 4, Palette.Frame);
            var text = Ticks.TimeLabel(tick, tenths);
            var width = Measure(text, TickFont);
            var left = x - width / 2;
            if (left < lastRight + 6) continue;
            Label(text, x, plot.Bottom + 16, TickFont, Palette.TextMuted, HAlign.Center);
            lastRight = left + width;
        }
        if (labels && !string.IsNullOrEmpty(title))
            Label(title, plot.MidX, plot.Bottom + 32, LabelFont, Palette.TextSecondary, HAlign.Center);
    }

    /// <summary>Logarithmic frequency axis on the left of the plot.</summary>
    public void DrawLogFrequencyAxis(SKRect plot, double minHz, double maxHz, string title, float titleX, bool grid)
    {
        var logMin = Math.Log(minHz);
        var logSpan = Math.Log(maxHz) - logMin;
        float Y(double hz) => plot.Bottom - (float)((Math.Log(hz) - logMin) / logSpan) * plot.Height;

        if (grid)
        {
            foreach (var minor in Ticks.LogMinor(minHz, maxHz))
            {
                var y = Snap(Y(minor));
                Line(plot.Left, y, plot.Right, y, Palette.Grid.WithAlpha(120));
            }
        }

        var lastTop = float.PositiveInfinity;
        foreach (var tick in Ticks.LogFrequency(minHz, maxHz))
        {
            var y = Snap(Y(tick));
            if (y < plot.Top - 0.6f || y > plot.Bottom + 0.6f) continue;
            if (grid) Line(plot.Left, y, plot.Right, y, Palette.Grid);
            Line(plot.Left - 4, y, plot.Left, y, Palette.Frame);
            if (y > lastTop - 12) continue; // labels would collide (ticks run bottom to top)
            LabelMiddle(Ticks.FrequencyLabel(tick), plot.Left - 7, y, TickFont, Palette.TextMuted, HAlign.Right);
            lastTop = y;
        }
        RotatedLabel(title, titleX, plot.MidY, LabelFont, Palette.TextSecondary);
    }

    /// <summary>
    /// Event markers: a dashed vertical line through the plot and a numbered flag in the band above it. Flags that
    /// would overlap the previous one are left out (the line stays).
    /// </summary>
    public void DrawMarkers(IReadOnlyList<ChartMarker> markers, SKRect plot, double start, double end, bool flags, bool onData)
    {
        if (markers.Count == 0 || !(end > start)) return;
        var lastRight = float.NegativeInfinity;
        var limit = Math.Min(markers.Count, 120);
        for (var i = 0; i < limit; i++)
        {
            var marker = markers[i];
            if (!(marker.Time >= start && marker.Time <= end)) continue;
            var x = Snap(plot.Left + (float)((marker.Time - start) / (end - start)) * plot.Width);
            if (onData) Line(x, plot.Top, x, plot.Bottom, Palette.Plot.WithAlpha(170), 3f);
            Line(x, plot.Top, x, plot.Bottom, Palette.Marker.WithAlpha(onData ? (byte)230 : (byte)150), 1f, [3f, 3f]);
            if (!flags || string.IsNullOrEmpty(marker.Label)) continue;

            const float size = 9.5f;
            var width = Math.Max(Measure(marker.Label, size, true) + 8, 14);
            var left = Math.Clamp(x - width / 2, plot.Left, plot.Right - width);
            if (left < lastRight + 2) continue;
            var rect = new SKRect(left, plot.Top - 15, left + width, plot.Top - 2);
            FillRoundRect(rect, 2.5f, Palette.Marker);
            LabelMiddle(marker.Label, rect.MidX, rect.MidY, size, Palette.Background, HAlign.Center, true);
            lastRight = rect.Right;
        }
    }

    public void Dispose()
    {
        _fill.Dispose();
        _stroke.Dispose();
        _textPaint.Dispose();
        Painter.Dispose();
    }
}
