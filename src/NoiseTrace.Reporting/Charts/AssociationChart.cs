using NoiseTrace.Reporting.Fonts;
using SkiaSharp;

namespace NoiseTrace.Reporting.Charts;

/// <summary>Scatter plot of a sound feature against a sensor, with a trend line and the key statistics beside it.</summary>
internal static class AssociationChart
{
    private const int MaxPoints = 4000;

    public static void Draw(ChartSurface s, AssociationChartSpec spec)
    {
        var top = s.DrawHeader(spec);
        var area = new SKRect(0, top, s.Width, s.Height);
        var n = Math.Min(spec.X.Length, spec.Y.Length);

        double minX = double.PositiveInfinity, maxX = double.NegativeInfinity, minY = double.PositiveInfinity, maxY = double.NegativeInfinity;
        var valid = 0;
        for (var i = 0; i < n; i++)
        {
            if (!double.IsFinite(spec.X[i]) || !double.IsFinite(spec.Y[i])) continue;
            valid++;
            minX = Math.Min(minX, spec.X[i]);
            maxX = Math.Max(maxX, spec.X[i]);
            minY = Math.Min(minY, spec.Y[i]);
            maxY = Math.Max(maxY, spec.Y[i]);
        }
        if (valid == 0)
        {
            s.DrawMessage(spec.XAxisTitle, area);
            return;
        }

        var (lowX, highX) = Ticks.DataRange(minX, maxX, 0.04, 6);
        var (lowY, highY) = Ticks.DataRange(minY, maxY, 0.06, 5);

        // Notes go in a column on the right when there is room, otherwise they are left out (the report table has them).
        var notesWidth = spec.Notes.Count > 0 && s.Width >= 520 ? Math.Min(210f, s.Width * 0.32f) : 0f;
        var ticksY = Ticks.Linear(lowY, highY, Math.Max(2, (int)((s.Height - top - 50) / 30)), out var formatY);
        var left = 12 + 14 + 6 + s.MaxLabelWidth(ticksY, formatY) + 8;
        var plot = new SKRect(left, top + 6, s.Width - 16 - notesWidth, s.Height - 42);
        if (plot.Width < 60 || plot.Height < 40)
        {
            s.DrawMessage(spec.XAxisTitle, area);
            return;
        }

        s.FillRect(plot, s.Palette.Plot);
        s.DrawValueAxis(plot, lowY, highY, ticksY, formatY, s.Painter.Ellipsize(spec.YAxisTitle, plot.Height + 30, ChartSurface.LabelFont), 12 + 7);

        var ticksX = Ticks.Linear(lowX, highX, Math.Max(2, (int)(plot.Width / 64)), out var formatX);
        var lastRight = float.NegativeInfinity;
        foreach (var tick in ticksX)
        {
            var x = s.Snap(plot.Left + (float)((tick - lowX) / (highX - lowX)) * plot.Width);
            s.Line(x, plot.Top, x, plot.Bottom, s.Palette.Grid);
            s.Line(x, plot.Bottom, x, plot.Bottom + 4, s.Palette.Frame);
            var text = tick.ToString(formatX, System.Globalization.CultureInfo.InvariantCulture);
            var width = s.Measure(text, ChartSurface.TickFont);
            if (x - width / 2 < lastRight + 6) continue;
            s.Label(text, x, plot.Bottom + 16, ChartSurface.TickFont, s.Palette.TextMuted, HAlign.Center);
            lastRight = x + width / 2;
        }
        s.Label(s.Painter.Ellipsize(spec.XAxisTitle, plot.Width + 40, ChartSurface.LabelFont), plot.MidX, plot.Bottom + 32, ChartSurface.LabelFont,
            s.Palette.TextSecondary, HAlign.Center);

        float X(double v) => plot.Left + (float)((v - lowX) / (highX - lowX)) * plot.Width;
        float Y(double v) => plot.Bottom - (float)((v - lowY) / (highY - lowY)) * plot.Height;

        s.StrokeRect(plot, s.Palette.Frame);
        s.Canvas.Save();
        s.Canvas.ClipRect(SKRect.Inflate(plot, 3, 3)); // points on the edge (a fan at 0 RPM) stay whole
        var stride = Math.Max(1, valid / MaxPoints);
        var pointColor = s.Palette.Accent.WithAlpha(valid > 600 ? (byte)110 : (byte)170);
        var radius = valid > 600 ? 1.9f : 2.5f;
        var seen = 0;
        for (var i = 0; i < n; i++)
        {
            if (!double.IsFinite(spec.X[i]) || !double.IsFinite(spec.Y[i])) continue;
            if (seen++ % stride != 0) continue;
            s.FillCircle(X(spec.X[i]), Y(spec.Y[i]), radius, pointColor);
        }
        var hasTrend = double.IsFinite(spec.TrendSlope) && double.IsFinite(spec.TrendIntercept);
        if (hasTrend)
            s.Line(X(minX), Y(spec.TrendSlope * minX + spec.TrendIntercept), X(maxX), Y(spec.TrendSlope * maxX + spec.TrendIntercept),
                s.Palette.Attention, 2f);
        s.Canvas.Restore();

        if (notesWidth <= 0) return;
        var noteX = plot.Right + 18;
        var noteWidth = notesWidth - 22;
        var y = plot.Top + 10;
        if (!string.IsNullOrEmpty(spec.PointsLabel))
        {
            s.FillCircle(noteX + 5, y - 3.5f, 3f, s.Palette.Accent);
            y = DrawWrapped(s, spec.PointsLabel, noteX + 16, y, noteWidth - 16, s.Palette.TextSecondary);
        }
        if (hasTrend && !string.IsNullOrEmpty(spec.TrendLabel))
        {
            s.Line(noteX, y - 3.5f, noteX + 11, y - 3.5f, s.Palette.Attention, 2f);
            y = DrawWrapped(s, spec.TrendLabel, noteX + 16, y, noteWidth - 16, s.Palette.TextSecondary);
        }
        y += 6;
        foreach (var note in spec.Notes)
        {
            if (y > plot.Bottom) break;
            y = DrawWrapped(s, note, noteX, y, noteWidth, s.Palette.Text);
            y += 2;
        }
    }

    private static float DrawWrapped(ChartSurface s, string text, float x, float baseline, float width, SKColor color)
    {
        foreach (var line in s.Wrap(text, width, ChartSurface.LabelFont))
        {
            s.Label(line, x, baseline, ChartSurface.LabelFont, color);
            baseline += 15;
        }
        return baseline;
    }
}
