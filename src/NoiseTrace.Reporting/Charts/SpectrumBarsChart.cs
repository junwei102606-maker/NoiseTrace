using NoiseTrace.Reporting.Fonts;
using SkiaSharp;

namespace NoiseTrace.Reporting.Charts;

/// <summary>Third-octave bars of an average spectrum; two conditions side by side with a difference panel.</summary>
internal static class SpectrumBarsChart
{
    public static void Draw(ChartSurface s, SpectrumBarsChartSpec spec)
    {
        var top = s.DrawHeader(spec);
        var bands = Math.Min(spec.CenterHz.Length, spec.LevelsA.Length);
        var compare = spec.LevelsB is not null;
        if (compare) bands = Math.Min(bands, spec.LevelsB!.Length);
        if (bands == 0)
        {
            s.DrawMessage(spec.FrequencyAxisTitle, new SKRect(0, top, s.Width, s.Height));
            return;
        }

        // Level range over both conditions.
        var min = double.PositiveInfinity;
        var max = double.NegativeInfinity;
        for (var i = 0; i < bands; i++)
        {
            Accumulate(spec.LevelsA[i], ref min, ref max);
            if (compare) Accumulate(spec.LevelsB![i], ref min, ref max);
        }
        if (!double.IsFinite(min))
        {
            s.DrawMessage(spec.FrequencyAxisTitle, new SKRect(0, top, s.Width, s.Height));
            return;
        }
        var (low, high) = Ticks.NiceRange(min - Math.Max(3, (max - min) * 0.12), max + Math.Max(2, (max - min) * 0.06), 5);

        // Difference range, symmetric around zero.
        var deltas = new double[bands];
        var deltaMax = 0.0;
        if (compare)
        {
            for (var i = 0; i < bands; i++)
            {
                deltas[i] = spec.LevelsB![i] - spec.LevelsA[i];
                if (double.IsFinite(deltas[i])) deltaMax = Math.Max(deltaMax, Math.Abs(deltas[i]));
            }
            deltaMax = Ticks.NiceRange(0, Math.Max(deltaMax * 1.1, 3), 3).Max;
        }

        const float legendRow = 20f;
        var bottomAxis = 40f;
        var contentTop = top + legendRow;
        var contentBottom = s.Height - bottomAxis;
        var differenceHeight = compare ? Math.Max(60, (contentBottom - contentTop) * 0.3f) : 0;
        var gap = compare ? 12f : 0f;
        var mainBottom = contentBottom - differenceHeight - gap;

        var levelTicks = Ticks.Linear(low, high, Math.Max(2, (int)((mainBottom - contentTop) / 28)), out var levelFormat);
        var labelWidth = s.MaxLabelWidth(levelTicks, levelFormat);
        double[] deltaTicks = [];
        var deltaFormat = "0";
        if (compare)
        {
            deltaTicks = Ticks.Linear(-deltaMax, deltaMax, Math.Max(2, (int)(differenceHeight / 18)), out deltaFormat);
            labelWidth = Math.Max(labelWidth, s.MaxLabelWidth(deltaTicks, deltaFormat) + s.Measure("+", ChartSurface.TickFont));
        }

        var left = 12 + 14 + 6 + labelWidth + 8;
        var right = s.Width - 14;
        var main = new SKRect(left, contentTop, right, mainBottom);
        if (main.Width < 60 || main.Height < 40)
        {
            s.DrawMessage(spec.FrequencyAxisTitle, new SKRect(0, top, s.Width, s.Height));
            return;
        }

        // Main panel.
        s.FillRect(main, s.Palette.Plot);
        s.DrawValueAxis(main, low, high, levelTicks, levelFormat, spec.LevelAxisTitle, 12 + 7);
        var slot = main.Width / bands;
        var colorA = s.Palette.SeriesColor(0);
        var colorB = s.Palette.SeriesColor(1);
        float Y(double v) => main.Bottom - (float)((Math.Clamp(v, low, high) - low) / (high - low)) * main.Height;

        for (var i = 0; i < bands; i++)
        {
            var x0 = main.Left + i * slot;
            if (compare)
            {
                var barWidth = Math.Max(1f, slot * 0.38f);
                var pad = (slot - 2 * barWidth) / 2;
                if (float.IsFinite(spec.LevelsA[i]))
                    s.FillRect(new SKRect(x0 + pad, Y(spec.LevelsA[i]), x0 + pad + barWidth, main.Bottom), colorA);
                if (float.IsFinite(spec.LevelsB![i]))
                    s.FillRect(new SKRect(x0 + pad + barWidth, Y(spec.LevelsB[i]), x0 + pad + 2 * barWidth, main.Bottom), colorB);
            }
            else if (float.IsFinite(spec.LevelsA[i]))
            {
                var barWidth = Math.Max(1f, slot * 0.72f);
                var pad = (slot - barWidth) / 2;
                s.FillRect(new SKRect(x0 + pad, Y(spec.LevelsA[i]), x0 + pad + barWidth, main.Bottom), colorA);
            }
        }
        s.StrokeRect(main, s.Palette.Frame);

        // Legend above the main panel.
        var legendY = top + legendRow / 2 - 1;
        var legendX = main.Left;
        if (!string.IsNullOrEmpty(spec.LabelA)) legendX = LegendItem(s, legendX, legendY, colorA, spec.LabelA, compare ? (right - left) / 3 : right - left - 20);
        if (compare)
        {
            legendX = LegendItem(s, legendX, legendY, colorB, spec.LabelB, (right - left) / 3);
            if (spec.Notable is not null && spec.Notable.Any(n => n))
                LegendItem(s, legendX, legendY, s.Palette.Attention, spec.NotableLabel, (right - left) / 3);
        }

        var lowest = main;
        if (compare)
        {
            var diff = new SKRect(left, mainBottom + gap, right, contentBottom);
            lowest = diff;
            s.FillRect(diff, s.Palette.Plot);
            var signedTicks = deltaTicks;
            // Signed labels ("+6", "-6") make the direction of the difference explicit.
            foreach (var tick in signedTicks)
            {
                var y = s.Snap(diff.Bottom - (float)((tick + deltaMax) / (2 * deltaMax)) * diff.Height);
                s.Line(diff.Left, y, diff.Right, y, tick == 0 ? s.Palette.Frame : s.Palette.Grid);
                s.Line(diff.Left - 4, y, diff.Left, y, s.Palette.Frame);
                var text = tick == 0 ? "0" : tick.ToString("+" + deltaFormat + ";-" + deltaFormat, System.Globalization.CultureInfo.InvariantCulture);
                s.LabelMiddle(text, diff.Left - 7, y, ChartSurface.TickFont, s.Palette.TextMuted, HAlign.Right);
            }
            s.RotatedLabel(s.Painter.Ellipsize(spec.DifferenceAxisTitle, diff.Height + 30, ChartSurface.LabelFont), 12 + 7, diff.MidY,
                ChartSurface.LabelFont, s.Palette.TextSecondary);

            var zero = diff.MidY;
            for (var i = 0; i < bands; i++)
            {
                if (!double.IsFinite(deltas[i])) continue;
                var barWidth = Math.Max(1f, slot * 0.6f);
                var x0 = diff.Left + i * slot + (slot - barWidth) / 2;
                var y = zero - (float)(Math.Clamp(deltas[i], -deltaMax, deltaMax) / deltaMax) * diff.Height / 2;
                var notable = spec.Notable is not null && i < spec.Notable.Length && spec.Notable[i];
                s.FillRect(new SKRect(x0, Math.Min(y, zero), x0 + barWidth, Math.Max(y, zero)), notable ? s.Palette.Attention : s.Palette.Neutral);
            }
            s.StrokeRect(diff, s.Palette.Frame);
        }

        // Band labels: one per octave, anchored on 1 kHz, skipping any that would touch its neighbour.
        var lastRight = float.NegativeInfinity;
        for (var i = 0; i < bands; i++)
        {
            var hz = spec.CenterHz[i];
            if (!(hz > 0)) continue;
            var thirdsFromReference = Math.Log10(hz / 1000.0) * 10;
            var nearest = Math.Round(thirdsFromReference);
            var isOctave = Math.Abs(thirdsFromReference - nearest) < 0.2 && ((int)nearest % 3 + 3) % 3 == 0;
            var x = s.Snap(lowest.Left + (i + 0.5f) * slot);
            s.Line(x, lowest.Bottom, x, lowest.Bottom + (isOctave ? 4 : 2), s.Palette.Frame);
            if (!isOctave) continue;
            var text = Ticks.FrequencyLabel(NominalCentre(hz));
            var width = s.Measure(text, ChartSurface.TickFont);
            if (x - width / 2 < lastRight + 5) continue;
            s.Label(text, x, lowest.Bottom + 16, ChartSurface.TickFont, s.Palette.TextMuted, HAlign.Center);
            lastRight = x + width / 2;
        }
        s.Label(spec.FrequencyAxisTitle, lowest.MidX, lowest.Bottom + 32, ChartSurface.LabelFont, s.Palette.TextSecondary, HAlign.Center);
    }

    /// <summary>Rounds an exact base-10 band centre (1995.3 Hz) to the nominal value printed on instruments (2 kHz).</summary>
    internal static double NominalCentre(double hz)
    {
        if (!(hz > 0)) return hz;
        ReadOnlySpan<double> nominal = [1, 1.25, 1.6, 2, 2.5, 3.15, 4, 5, 6.3, 8];
        var decade = Math.Pow(10, Math.Floor(Math.Log10(hz)));
        var mantissa = hz / decade;
        var best = nominal[0];
        foreach (var candidate in nominal)
            if (Math.Abs(Math.Log(candidate / mantissa)) < Math.Abs(Math.Log(best / mantissa))) best = candidate;
        if (Math.Abs(Math.Log(10 / mantissa)) < Math.Abs(Math.Log(best / mantissa))) best = 10;
        // Only snap when the value really is a third-octave centre; anything else is shown as it is.
        return Math.Abs(Math.Log(best / mantissa)) < 0.03 ? best * decade : hz;
    }

    private static void Accumulate(float value, ref double min, ref double max)
    {
        if (!float.IsFinite(value)) return;
        if (value < min) min = value;
        if (value > max) max = value;
    }

    private static float LegendItem(ChartSurface s, float x, float centreY, SKColor color, string label, float maxWidth)
    {
        s.FillRect(new SKRect(x, centreY - 5, x + 10, centreY + 5), color);
        var text = s.Painter.Ellipsize(label, Math.Max(30, maxWidth - 32), ChartSurface.LabelFont);
        var width = s.LabelMiddle(text, x + 15, centreY, ChartSurface.LabelFont, s.Palette.TextSecondary);
        return x + 15 + width + 18;
    }
}
