using NoiseTrace.Reporting.Fonts;
using SkiaSharp;

namespace NoiseTrace.Reporting.Charts;

/// <summary>Stacked time-series panels (sound levels on top, telemetry below) sharing one time axis.</summary>
internal static class TimelineChart
{
    private const float LegendRow = 18f;
    private const float PanelGap = 8f;

    public static void Draw(ChartSurface s, TimelineChartSpec spec)
    {
        var top = s.DrawHeader(spec);
        var panels = spec.Panels.Where(p => p.Series.Count > 0).ToList();
        if (panels.Count == 0)
        {
            s.DrawMessage(spec.TimeAxisTitle, new SKRect(0, top, s.Width, s.Height));
            return;
        }

        var (start, end) = TimeRange(spec, panels);

        // Value ranges and ticks first: the widest tick label decides the common left margin.
        var layouts = new List<PanelLayout>(panels.Count);
        var labelWidth = 0f;
        foreach (var panel in panels)
        {
            var layout = new PanelLayout(panel);
            (layout.Min, layout.Max) = ValueRange(panel, start, end);
            layouts.Add(layout);
        }

        var flagBand = spec.Markers.Count > 0 ? 16f : 0f;
        var totalWeight = layouts.Sum(l => Math.Max(0.2, l.Panel.Weight));
        var available = s.Height - top - 40 - flagBand - layouts.Count * LegendRow - (layouts.Count - 1) * PanelGap;
        if (available < layouts.Count * 24)
        {
            s.DrawMessage(spec.TimeAxisTitle, new SKRect(0, top, s.Width, s.Height));
            return;
        }

        var y = top;
        for (var i = 0; i < layouts.Count; i++)
        {
            var layout = layouts[i];
            var height = (float)(available * Math.Max(0.2, layout.Panel.Weight) / totalWeight);
            layout.LegendTop = y;
            y += LegendRow + (i == 0 ? flagBand : 0);
            layout.Top = y;
            layout.Bottom = y + height;
            y += height + PanelGap;

            layout.Ticks = Ticks.Linear(layout.Min, layout.Max, Math.Max(2, (int)(height / 18)), out var format);
            layout.Format = format;
            labelWidth = Math.Max(labelWidth, s.MaxLabelWidth(layout.Ticks, format));
        }

        var left = 12 + labelWidth + 8;
        var right = s.Width - 14;
        for (var i = 0; i < layouts.Count; i++)
        {
            var layout = layouts[i];
            var plot = new SKRect(left, layout.Top, right, layout.Bottom);
            s.FillRect(plot, s.Palette.Plot);
            s.DrawTimeAxis(plot, start, end, null, grid: true, labels: false);
            s.DrawValueAxis(plot, layout.Min, layout.Max, layout.Ticks, layout.Format, "", 0);
            s.StrokeRect(plot, s.Palette.Frame);

            s.Canvas.Save();
            s.Canvas.ClipRect(SKRect.Inflate(plot, 1, 1)); // a line at the very edge (a fan at 0 RPM) stays visible
            foreach (var series in layout.Panel.Series)
                DrawSeries(s, plot, series, start, end, layout.Min, layout.Max);
            s.Canvas.Restore();

            s.DrawMarkers(spec.Markers, plot, start, end, flags: i == 0, onData: false);
            DrawLegend(s, layout.Panel, new SKRect(left, layout.LegendTop, right, layout.LegendTop + LegendRow));

            if (i == layouts.Count - 1) s.DrawTimeAxis(plot, start, end, spec.TimeAxisTitle, grid: false);
        }
    }

    private sealed class PanelLayout(TimelinePanelSpec panel)
    {
        public TimelinePanelSpec Panel { get; } = panel;
        public double Min, Max;
        public float LegendTop, Top, Bottom;
        public double[] Ticks = [];
        public string Format = "0";
    }

    private static (double Start, double End) TimeRange(TimelineChartSpec spec, List<TimelinePanelSpec> panels)
    {
        var start = spec.StartTime;
        var end = spec.EndTime;
        if (!double.IsFinite(start) || !double.IsFinite(end))
        {
            var min = double.PositiveInfinity;
            var max = double.NegativeInfinity;
            foreach (var series in panels.SelectMany(p => p.Series))
            {
                var n = Math.Min(series.Time.Length, series.Values.Length);
                if (n == 0) continue;
                min = Math.Min(min, series.Time[0]);
                max = Math.Max(max, series.Time[n - 1]);
            }
            if (!double.IsFinite(start)) start = double.IsFinite(min) ? min : 0;
            if (!double.IsFinite(end)) end = double.IsFinite(max) ? max : start + 1;
        }
        if (!(end > start)) end = start + 1;
        return (start, end);
    }

    private static (double Min, double Max) ValueRange(TimelinePanelSpec panel, double start, double end)
    {
        var min = double.PositiveInfinity;
        var max = double.NegativeInfinity;
        foreach (var series in panel.Series)
        {
            var n = Math.Min(series.Time.Length, series.Values.Length);
            for (var i = 0; i < n; i++)
            {
                var v = series.Values[i];
                if (!float.IsFinite(v) || series.Time[i] < start || series.Time[i] > end) continue;
                // Digital silence (the -160 dBFS clamp) would flatten everything else; keep it off the scale.
                if (panel.FloorValue is { } floor && v <= floor) continue;
                if (v < min) min = v;
                if (v > max) max = v;
            }
        }
        if (!double.IsFinite(min)) return (0, 1);
        return Ticks.DataRange(min, max, 0.06, 4);
    }

    /// <summary>The panel title with its unit, then the series. Horizontal, because low panels have no room for a rotated title.</summary>
    private static void DrawLegend(ChartSurface s, TimelinePanelSpec panel, SKRect row)
    {
        const float swatch = 14f, gap = 5f, spacing = 16f;
        var count = panel.Series.Count;
        var centre = row.Top + LegendRow / 2 - 1;
        var x = row.Left;
        x += s.LabelMiddle(s.Painter.Ellipsize(panel.AxisTitle, row.Width * 0.3f, ChartSurface.LabelFont, true), x, centre, ChartSurface.LabelFont,
            s.Palette.Text, bold: true) + spacing;
        var maxLabel = Math.Max(30, (row.Right - x - count * (swatch + gap + spacing)) / count);
        foreach (var series in panel.Series)
        {
            var color = s.Palette.SeriesColor(series.ColorIndex);
            s.Line(x, centre, x + swatch, centre, color, 2.2f);
            var label = s.Painter.Ellipsize(series.Label, maxLabel, ChartSurface.LabelFont);
            var width = s.LabelMiddle(label, x + swatch + gap, centre, ChartSurface.LabelFont, s.Palette.TextSecondary);
            x += swatch + gap + width + spacing;
        }
    }

    private static void DrawSeries(ChartSurface s, SKRect plot, TimeSeriesSpec series, double start, double end, double min, double max)
    {
        var n = Math.Min(series.Time.Length, series.Values.Length);
        if (n == 0) return;
        var time = series.Time;
        var values = series.Values;
        var color = s.Palette.SeriesColor(series.ColorIndex);

        float X(double t) => plot.Left + (float)((t - start) / (end - start)) * plot.Width;
        float Y(double v) => plot.Bottom - (float)((v - min) / (max - min)) * plot.Height;

        // A pause between samples much longer than usual is a gap in the data, not a straight line.
        var gap = GapThreshold(time, n);
        var deviceColumns = Math.Max(1, (int)(plot.Width * s.Scale));
        var visible = 0;
        for (var i = 0; i < n; i++)
            if (time[i] >= start && time[i] <= end) visible++;

        using var line = new SKPath();
        if (visible <= deviceColumns * 2)
        {
            var pen = false;
            var previousTime = double.NaN;
            var single = (X: 0f, Y: 0f, Count: 0);
            for (var i = 0; i < n; i++)
            {
                var v = values[i];
                if (!float.IsFinite(v))
                {
                    pen = false;
                    continue;
                }
                if (pen && time[i] - previousTime > gap) pen = false;
                var x = X(time[i]);
                var y = Y(v);
                if (pen)
                {
                    line.LineTo(x, y);
                    single.Count++;
                }
                else
                {
                    FlushDot(s, single, color);
                    line.MoveTo(x, y);
                    single = (x, y, 1);
                }
                pen = true;
                previousTime = time[i];
            }
            FlushDot(s, single, color);
            s.StrokePath(line, color, 1.6f);
            return;
        }

        // Dense data: one bucket per device column, mean for the line and min..max for the optional band.
        var sum = new double[deviceColumns];
        var count = new int[deviceColumns];
        var low = new float[deviceColumns];
        var high = new float[deviceColumns];
        Array.Fill(low, float.PositiveInfinity);
        Array.Fill(high, float.NegativeInfinity);
        var broken = new bool[deviceColumns]; // a data gap begins inside or right after this bucket
        var lastTime = double.NaN;
        var lastBucket = -1;
        for (var i = 0; i < n; i++)
        {
            var t = time[i];
            if (t < start || t > end) continue;
            var v = values[i];
            var bucket = Math.Clamp((int)((t - start) / (end - start) * deviceColumns), 0, deviceColumns - 1);
            if (!float.IsFinite(v))
            {
                if (lastBucket >= 0) broken[lastBucket] = true;
                continue;
            }
            if (lastBucket >= 0 && t - lastTime > gap) broken[lastBucket] = true;
            sum[bucket] += v;
            count[bucket]++;
            if (v < low[bucket]) low[bucket] = v;
            if (v > high[bucket]) high[bucket] = v;
            lastTime = t;
            lastBucket = bucket;
        }

        using var band = new SKPath();
        var runStart = -1;
        var runEnd = -1;
        for (var b = 0; b < deviceColumns; b++)
        {
            if (count[b] > 0)
            {
                var x = plot.Left + (b + 0.5f) / deviceColumns * plot.Width;
                var y = Y(sum[b] / count[b]);
                if (runStart >= 0) line.LineTo(x, y);
                else
                {
                    line.MoveTo(x, y);
                    runStart = b;
                }
                runEnd = b;
            }
            if (!broken[b] || runStart < 0) continue;
            // The data stop here: lift the pen and close the min..max band of the run.
            if (series.ShowRange) AddBand(band, plot, deviceColumns, low, high, count, runStart, runEnd, Y);
            if (runStart == runEnd) s.FillCircle(plot.Left + (runStart + 0.5f) / deviceColumns * plot.Width, Y(sum[runStart] / count[runStart]), 1.4f, color);
            runStart = -1;
        }
        if (runStart >= 0 && series.ShowRange) AddBand(band, plot, deviceColumns, low, high, count, runStart, runEnd, Y);

        if (series.ShowRange) s.FillPath(band, color.WithAlpha(56));
        s.StrokePath(line, color, 1.4f);
    }

    private static void FlushDot(ChartSurface s, (float X, float Y, int Count) single, SKColor color)
    {
        // An isolated sample between two gaps would be an invisible zero-length line.
        if (single.Count == 1) s.FillCircle(single.X, single.Y, 1.6f, color);
    }

    private static void AddBand(SKPath band, SKRect plot, int columns, float[] low, float[] high, int[] count, int first, int last,
        Func<double, float> y)
    {
        var started = false;
        for (var b = first; b <= last; b++)
        {
            if (count[b] == 0) continue;
            var x = plot.Left + (b + 0.5f) / columns * plot.Width;
            if (started) band.LineTo(x, y(high[b]));
            else band.MoveTo(x, y(high[b]));
            started = true;
        }
        if (!started) return;
        for (var b = last; b >= first; b--)
        {
            if (count[b] == 0) continue;
            band.LineTo(plot.Left + (b + 0.5f) / columns * plot.Width, y(low[b]));
        }
        band.Close();
    }

    private static double GapThreshold(double[] time, int n)
    {
        if (n < 3) return double.PositiveInfinity;
        var count = Math.Min(n - 1, 1000);
        var stride = Math.Max(1, (n - 1) / count);
        var steps = new List<double>(count);
        for (var i = stride; i < n; i += stride)
        {
            var d = time[i] - time[i - 1];
            if (d > 0 && double.IsFinite(d)) steps.Add(d);
        }
        if (steps.Count == 0) return double.PositiveInfinity;
        steps.Sort();
        return steps[steps.Count / 2] * 3.5;
    }
}
