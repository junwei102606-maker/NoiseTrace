using NoiseTrace.Reporting.Fonts;
using SkiaSharp;

namespace NoiseTrace.Reporting.Charts;

/// <summary>Tone tracks as frequency (log axis) against time, each labelled at its right end.</summary>
internal static class ToneTracksChart
{
    private const float LabelColumn = 74f;

    public static void Draw(ChartSurface s, ToneTracksChartSpec spec)
    {
        var top = s.DrawHeader(spec);
        var tracks = spec.Tracks.Where(t => Math.Min(t.Times.Length, t.Hz.Length) > 0).ToList();
        var area = new SKRect(0, top, s.Width, s.Height);
        if (tracks.Count == 0)
        {
            s.DrawMessage(spec.FrequencyAxisTitle, area);
            return;
        }

        var start = spec.StartTime;
        var end = spec.EndTime;
        var minHz = double.PositiveInfinity;
        var maxHz = double.NegativeInfinity;
        var minTime = double.PositiveInfinity;
        var maxTime = double.NegativeInfinity;
        foreach (var track in tracks)
        {
            var n = Math.Min(track.Times.Length, track.Hz.Length);
            for (var i = 0; i < n; i++)
            {
                var hz = track.Hz[i];
                if (!(hz > 0) || !float.IsFinite(hz)) continue;
                minHz = Math.Min(minHz, hz);
                maxHz = Math.Max(maxHz, hz);
                minTime = Math.Min(minTime, track.Times[i]);
                maxTime = Math.Max(maxTime, track.Times[i]);
            }
        }
        if (!double.IsFinite(minHz))
        {
            s.DrawMessage(spec.FrequencyAxisTitle, area);
            return;
        }
        if (!double.IsFinite(start)) start = minTime;
        if (!double.IsFinite(end)) end = maxTime;
        if (!(end > start)) end = start + 1;

        // Frequency range: the data plus a margin, at least one octave, never below 10 Hz.
        var low = Math.Max(10, minHz / 1.25);
        var high = maxHz * 1.25;
        if (high / low < 2)
        {
            var centre = Math.Sqrt(low * high);
            low = centre / Math.Sqrt(2);
            high = centre * Math.Sqrt(2);
        }
        var logLow = Math.Log(low);
        var logSpan = Math.Log(high) - logLow;

        var flagBand = spec.Markers.Count > 0 ? 18f : 6f;
        var ticks = Ticks.LogFrequency(low, high);
        var labelWidth = 0f;
        foreach (var tick in ticks) labelWidth = Math.Max(labelWidth, s.Measure(Ticks.FrequencyLabel(tick), ChartSurface.TickFont));
        var left = 12 + 14 + 6 + labelWidth + 8;
        var plot = new SKRect(left, top + flagBand, s.Width - LabelColumn, s.Height - 42);
        if (plot.Width < 60 || plot.Height < 40)
        {
            s.DrawMessage(spec.FrequencyAxisTitle, area);
            return;
        }

        float X(double t) => plot.Left + (float)((t - start) / (end - start)) * plot.Width;
        float Y(double hz) => plot.Bottom - (float)((Math.Log(hz) - logLow) / logSpan) * plot.Height;

        s.FillRect(plot, s.Palette.Plot);
        s.DrawTimeAxis(plot, start, end, null, grid: true, labels: false);
        s.DrawLogFrequencyAxis(plot, low, high, spec.FrequencyAxisTitle, 12 + 7, grid: true);

        var labels = new List<(float Y, float AnchorX, float AnchorY, string Text, SKColor Color)>();
        s.Canvas.Save();
        s.Canvas.ClipRect(plot);
        foreach (var track in tracks)
        {
            var n = Math.Min(track.Times.Length, track.Hz.Length);
            var color = s.Palette.SeriesColor(track.ColorIndex);
            using var path = new SKPath();
            var pen = false;
            var lastX = 0f;
            var lastY = 0f;
            var points = 0;
            for (var i = 0; i < n; i++)
            {
                var hz = track.Hz[i];
                if (!(hz > 0) || !float.IsFinite(hz) || !double.IsFinite(track.Times[i]))
                {
                    pen = false;
                    continue;
                }
                lastX = X(track.Times[i]);
                lastY = Y(hz);
                if (pen) path.LineTo(lastX, lastY);
                else path.MoveTo(lastX, lastY);
                pen = true;
                points++;
            }
            if (points == 0) continue;
            if (points == 1) s.FillCircle(lastX, lastY, 2.2f, color);
            else s.StrokePath(path, color, 2f);
            labels.Add((lastY, Math.Min(lastX, plot.Right), lastY, track.Label, color));
        }
        s.Canvas.Restore();

        s.DrawMarkers(spec.Markers, plot, start, end, flags: true, onData: false);
        s.StrokeRect(plot, s.Palette.Frame);
        s.DrawTimeAxis(plot, start, end, spec.TimeAxisTitle, grid: false);
        DrawEndLabels(s, plot, labels);
    }

    /// <summary>Labels in the right-hand column, pushed apart so they never overlap, with a leader to the track end.</summary>
    private static void DrawEndLabels(ChartSurface s, SKRect plot, List<(float Y, float AnchorX, float AnchorY, string Text, SKColor Color)> labels)
    {
        const float spacing = 13f;
        labels.Sort((a, b) => a.Y.CompareTo(b.Y));
        var capacity = Math.Max(1, (int)(plot.Height / spacing));
        if (labels.Count > capacity)
        {
            // More tracks than label rows: keep an even selection, the lines themselves are all drawn.
            var kept = new List<(float, float, float, string, SKColor)>(capacity);
            for (var i = 0; i < capacity; i++) kept.Add(labels[(int)((long)i * labels.Count / capacity)]);
            labels = kept;
        }

        var positions = new float[labels.Count];
        for (var i = 0; i < labels.Count; i++)
            positions[i] = Math.Clamp(labels[i].Y, plot.Top + 5, plot.Bottom - 5);
        // Downward pass, then upward pass from the bottom edge.
        for (var i = 1; i < positions.Length; i++)
            positions[i] = Math.Max(positions[i], positions[i - 1] + spacing);
        if (positions.Length > 0 && positions[^1] > plot.Bottom - 5)
        {
            positions[^1] = plot.Bottom - 5;
            for (var i = positions.Length - 2; i >= 0; i--)
                positions[i] = Math.Min(positions[i], positions[i + 1] - spacing);
        }

        for (var i = 0; i < labels.Count; i++)
        {
            var label = labels[i];
            var x = plot.Right + 10;
            s.Line(Math.Max(label.AnchorX, plot.Right - 1), label.AnchorY, x - 2, positions[i], label.Color.WithAlpha(150), 1f);
            s.LabelMiddle(s.Painter.Ellipsize(label.Text, LabelColumn - 14, ChartSurface.TickFont), x, positions[i], ChartSurface.TickFont,
                s.Palette.TextSecondary);
        }
    }
}
