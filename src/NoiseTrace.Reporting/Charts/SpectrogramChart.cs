using System.Globalization;
using NoiseTrace.Core.Signal;
using NoiseTrace.Reporting.Fonts;
using SkiaSharp;

namespace NoiseTrace.Reporting.Charts;

/// <summary>Draws the recorded spectrogram: log-frequency rows against time, with a colour scale in dBFS.</summary>
internal static class SpectrogramChart
{
    private const float LegendWidth = 76f;

    public static void Draw(ChartSurface s, SpectrogramChartSpec spec)
    {
        var top = s.DrawHeader(spec);
        var data = spec.Data;
        var columns = Math.Min(data.Columns, data.Bins > 0 ? data.Data.Length / data.Bins : 0);
        var area = new SKRect(0, top, s.Width, s.Height);
        if (columns <= 0 || data.Bins <= 0 || !(data.MinHz > 0) || !(data.MaxHz > data.MinHz))
        {
            s.DrawMessage(spec.NoDataLabel, area);
            return;
        }

        var columnStep = MedianStep(data.Time, columns);
        var start = double.IsFinite(spec.StartTime) ? spec.StartTime : data.Time[0] - columnStep / 2;
        var end = double.IsFinite(spec.EndTime) ? spec.EndTime : data.Time[columns - 1] + columnStep / 2;
        if (!(end > start)) end = start + Math.Max(columnStep, 1e-3);

        var (floorDb, ceilingDb) = DisplayRange(data, columns, spec.FloorDb, spec.CeilingDb);

        const float flagBand = 18f; // event flags, and the unit above the colour scale
        var freqTicks = Ticks.LogFrequency(data.MinHz, data.MaxHz);
        var labelWidth = 0f;
        foreach (var tick in freqTicks) labelWidth = Math.Max(labelWidth, s.Measure(Ticks.FrequencyLabel(tick), ChartSurface.TickFont));
        var left = 12 + 14 + 6 + labelWidth + 8;
        var plot = new SKRect(left, top + flagBand, s.Width - LegendWidth, s.Height - 42);
        if (plot.Width < 40 || plot.Height < 30)
        {
            s.DrawMessage(spec.NoDataLabel, area);
            return;
        }

        var hasGaps = DrawImage(s, data, columns, columnStep, plot, start, end, floorDb, ceilingDb);
        s.StrokeRect(plot, s.Palette.Frame);
        s.DrawLogFrequencyAxis(plot, data.MinHz, data.MaxHz, spec.FrequencyAxisTitle, 12 + 7, grid: false);
        s.DrawTimeAxis(plot, start, end, spec.TimeAxisTitle, grid: false);
        s.DrawMarkers(spec.Markers, plot, start, end, flags: true, onData: true);
        DrawColorScale(s, spec, plot, floorDb, ceilingDb, hasGaps);
    }

    private static double MedianStep(double[] time, int columns)
    {
        if (columns < 2) return 0.05;
        var count = Math.Min(columns - 1, 2000);
        var stride = Math.Max(1, (columns - 1) / count);
        var steps = new List<double>(count);
        for (var i = stride; i < columns; i += stride)
        {
            var d = (time[i] - time[i - stride]) / stride;
            if (d > 0 && double.IsFinite(d)) steps.Add(d);
        }
        if (steps.Count == 0) return 0.05;
        steps.Sort();
        return steps[steps.Count / 2];
    }

    /// <summary>
    /// Chooses the level range of the colour scale. The stored 8-bit range (-130..-10 dBFS by default) is much wider
    /// than a typical recording, so the scale is fitted to the data: from just under the 5th percentile to just
    /// above the 99.9th, rounded to 10 dB.
    /// </summary>
    private static (float Floor, float Ceiling) DisplayRange(SpectrogramSeries data, int columns, float? floor, float? ceiling)
    {
        if (floor is { } f && ceiling is { } c && c > f) return (f, c);

        var histogram = new long[256];
        var total = (long)columns * data.Bins;
        var stride = (int)Math.Max(1, total / 2_000_000);
        long counted = 0;
        for (long i = 0; i < total; i += stride)
        {
            histogram[data.Data[i]]++;
            counted++;
        }

        byte Percentile(double fraction)
        {
            var target = (long)(counted * fraction);
            long sum = 0;
            for (var v = 0; v < 256; v++)
            {
                sum += histogram[v];
                if (sum > target) return (byte)v;
            }
            return 255;
        }

        var low = data.ByteToDb(Percentile(0.05));
        var high = data.ByteToDb(Percentile(0.999));
        var autoFloor = MathF.Floor((low - 6) / 10f) * 10f;
        var autoCeiling = MathF.Ceiling((high + 3) / 10f) * 10f;
        if (autoCeiling - autoFloor < 40) autoFloor = autoCeiling - 40;
        var resultFloor = floor ?? autoFloor;
        var resultCeiling = ceiling ?? autoCeiling;
        if (!(resultCeiling > resultFloor)) resultCeiling = resultFloor + 40;
        return (resultFloor, resultCeiling);
    }

    /// <summary>Renders the heat map at device resolution. Returns true when part of the time span has no data.</summary>
    private static bool DrawImage(ChartSurface s, SpectrogramSeries data, int columns, double columnStep, SKRect plot,
        double start, double end, float floorDb, float ceilingDb)
    {
        var pixelWidth = Math.Max(1, (int)MathF.Round(plot.Width * s.Scale));
        var pixelHeight = Math.Max(1, (int)MathF.Round(plot.Height * s.Scale));
        var bins = data.Bins;

        // Colour per stored byte value.
        Span<uint> lut = stackalloc uint[256];
        var map = s.Palette.Spectrogram;
        for (var v = 0; v < 256; v++)
        {
            var db = data.ByteToDb((byte)v);
            var color = map.At((db - floorDb) / (ceilingDb - floorDb));
            lut[v] = Pack(color);
        }
        var gapA = Pack(s.Palette.Plot);
        var gapB = Pack(s.Palette.Grid);
        var hatch = Math.Max(2, (int)MathF.Round(3 * s.Scale));

        using var bitmap = new SKBitmap(new SKImageInfo(pixelWidth, pixelHeight, SKColorType.Rgba8888, SKAlphaType.Opaque));
        var pixels = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(bitmap.GetPixelSpan());
        var stride = bitmap.RowBytes / 4;

        var pooled = new byte[bins];
        var rowLow = new int[pixelHeight];
        var rowHigh = new int[pixelHeight];
        var rowBlend = new float[pixelHeight];
        var interpolate = pixelHeight > bins; // more pixels than rows: blend neighbours instead of showing blocks
        for (var y = 0; y < pixelHeight; y++)
        {
            if (interpolate)
            {
                var position = (1 - (y + 0.5) / pixelHeight) * bins - 0.5;
                var low = (int)Math.Floor(position);
                rowBlend[y] = (float)(position - low);
                rowLow[y] = Math.Clamp(low, 0, bins - 1);
                rowHigh[y] = Math.Clamp(low + 1, 0, bins - 1);
            }
            else
            {
                // Fewer pixels than rows: keep the maximum so narrow tones do not vanish.
                var first = (int)Math.Floor((1 - (y + 1.0) / pixelHeight) * bins);
                var last = (int)Math.Ceiling((1 - (double)y / pixelHeight) * bins) - 1;
                rowLow[y] = Math.Clamp(first, 0, bins - 1);
                rowHigh[y] = Math.Clamp(Math.Max(first, last), 0, bins - 1);
            }
        }

        var hasGaps = false;
        var secondsPerPixel = (end - start) / pixelWidth;
        // A column covers its time +/- three quarters of the usual column spacing: the overlap absorbs timing jitter,
        // while a real interruption (more than 1.5 spacings without a column) shows up as a hatched gap.
        var half = columnStep * 0.75;
        var time = data.Time;
        for (var x = 0; x < pixelWidth; x++)
        {
            var t0 = start + x * secondsPerPixel;
            var t1 = t0 + secondsPerPixel;
            var first = LowerBound(time, columns, t0 - half);
            var last = LowerBound(time, columns, t1 + half) - 1;

            if (last < first)
            {
                hasGaps = true;
                for (var y = 0; y < pixelHeight; y++)
                    pixels[y * stride + x] = ((x + y) / hatch) % 2 == 0 ? gapA : gapB;
                continue;
            }

            if (first == last)
            {
                data.Data.AsSpan(first * bins, bins).CopyTo(pooled);
            }
            else
            {
                Array.Clear(pooled);
                for (var c = first; c <= last; c++)
                {
                    var column = data.Data.AsSpan(c * bins, bins);
                    for (var r = 0; r < bins; r++)
                        if (column[r] > pooled[r]) pooled[r] = column[r];
                }
            }

            for (var y = 0; y < pixelHeight; y++)
            {
                int value;
                if (interpolate)
                {
                    value = (int)(pooled[rowLow[y]] + (pooled[rowHigh[y]] - pooled[rowLow[y]]) * rowBlend[y] + 0.5f);
                }
                else
                {
                    value = 0;
                    for (var r = rowLow[y]; r <= rowHigh[y]; r++)
                        if (pooled[r] > value) value = pooled[r];
                }
                pixels[y * stride + x] = lut[Math.Clamp(value, 0, 255)];
            }
        }

        using var paint = new SKPaint { IsAntialias = false };
        s.Canvas.DrawBitmap(bitmap, plot, paint);
        return hasGaps;
    }

    private static uint Pack(SKColor c) =>
        BitConverter.IsLittleEndian
            ? (uint)(c.Red | (c.Green << 8) | (c.Blue << 16) | (0xFF << 24))
            : (uint)((c.Red << 24) | (c.Green << 16) | (c.Blue << 8) | 0xFF);

    /// <summary>Index of the first element that is &gt;= value.</summary>
    private static int LowerBound(double[] sorted, int count, double value)
    {
        var low = 0;
        var high = count;
        while (low < high)
        {
            var mid = (low + high) >>> 1;
            if (sorted[mid] < value) low = mid + 1;
            else high = mid;
        }
        return low;
    }

    private static void DrawColorScale(ChartSurface s, SpectrogramChartSpec spec, SKRect plot, float floorDb, float ceilingDb, bool hasGaps)
    {
        var bar = new SKRect(plot.Right + 14, plot.Top, plot.Right + 26, plot.Bottom - (hasGaps ? 26 : 0));
        var steps = Math.Max(2, (int)(bar.Height * s.Scale));
        var map = s.Palette.Spectrogram;
        for (var i = 0; i < steps; i++)
        {
            var t = 1 - (i + 0.5f) / steps;
            var y0 = bar.Top + bar.Height * i / steps;
            var y1 = bar.Top + bar.Height * (i + 1) / steps + 0.5f / s.Scale;
            s.FillRect(new SKRect(bar.Left, y0, bar.Right, Math.Min(y1, bar.Bottom)), map.At(t));
        }
        s.StrokeRect(bar, s.Palette.Frame);

        var ticks = Ticks.Linear(floorDb, ceilingDb, Math.Max(2, (int)(bar.Height / 28)), out var format);
        foreach (var tick in ticks)
        {
            var y = s.Snap(bar.Bottom - (float)((tick - floorDb) / (ceilingDb - floorDb)) * bar.Height);
            s.Line(bar.Right, y, bar.Right + 3, y, s.Palette.Frame);
            s.LabelMiddle(tick.ToString(format, CultureInfo.InvariantCulture), bar.Right + 6, y, ChartSurface.TickFont, s.Palette.TextMuted);
        }
        s.Label(spec.LevelUnit, bar.Left, plot.Top - 6, ChartSurface.LabelFont, s.Palette.TextSecondary);

        if (!hasGaps) return;
        var swatch = new SKRect(bar.Left, plot.Bottom - 12, bar.Left + 12, plot.Bottom);
        s.FillRect(swatch, s.Palette.Plot);
        s.Canvas.Save();
        s.Canvas.ClipRect(swatch);
        for (var d = -12f; d < 12f; d += 4f)
            s.Line(swatch.Left + d, swatch.Bottom, swatch.Left + d + 12, swatch.Top, s.Palette.Grid, 1.5f);
        s.Canvas.Restore();
        s.StrokeRect(swatch, s.Palette.Frame);
        s.LabelMiddle(s.Painter.Ellipsize(spec.NoDataLabel, LegendWidth - 34, ChartSurface.TickFont), swatch.Right + 5, swatch.MidY,
            ChartSurface.TickFont, s.Palette.TextMuted);
    }
}
