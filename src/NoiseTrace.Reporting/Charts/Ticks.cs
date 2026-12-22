using System.Globalization;

namespace NoiseTrace.Reporting.Charts;

/// <summary>Tick positions and labels for linear, logarithmic-frequency and time axes.</summary>
internal static class Ticks
{
    private static readonly double[] TimeSteps =
        [0.1, 0.2, 0.5, 1, 2, 5, 10, 15, 30, 60, 120, 300, 600, 900, 1800, 3600, 7200, 14400, 21600, 43200, 86400];

    /// <summary>A "nice" step (1, 2 or 5 times a power of ten) giving at most <paramref name="maxCount"/> ticks.</summary>
    public static double NiceStep(double span, int maxCount)
    {
        if (!(span > 0) || double.IsInfinity(span)) return 1;
        var raw = span / Math.Max(1, maxCount);
        var magnitude = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        var normalised = raw / magnitude;
        var step = normalised <= 1 ? 1 : normalised <= 2 ? 2 : normalised <= 5 ? 5 : 10;
        return step * magnitude;
    }

    /// <summary>Tick values inside [min, max] and a number format with just enough decimals.</summary>
    public static double[] Linear(double min, double max, int maxCount, out string format)
    {
        var step = NiceStep(max - min, maxCount);
        var decimals = Math.Clamp((int)Math.Ceiling(-Math.Log10(step) - 1e-9), 0, 6);
        format = decimals == 0 ? "0" : "0." + new string('0', decimals);
        var first = Math.Ceiling(min / step - 1e-9) * step;
        var ticks = new List<double>();
        for (var v = first; v <= max + step * 1e-9 && ticks.Count < 200; v += step)
            ticks.Add(Math.Abs(v) < step * 1e-9 ? 0 : v);
        return [.. ticks];
    }

    /// <summary>Widens a range to whole steps so the first and last tick sit on the plot edges.</summary>
    public static (double Min, double Max) NiceRange(double min, double max, int maxCount)
    {
        if (!double.IsFinite(min) || !double.IsFinite(max)) return (0, 1);
        if (max - min < 1e-9)
        {
            var pad = Math.Max(Math.Abs(min) * 0.05, 0.5);
            min -= pad;
            max += pad;
        }
        var step = NiceStep(max - min, maxCount);
        var low = Math.Floor(min / step + 1e-9) * step;
        var high = Math.Ceiling(max / step - 1e-9) * step;
        if (high - low < step) high = low + step;
        return (low, high);
    }

    /// <summary>
    /// Axis range for measured data: padded on both sides and widened to whole steps, but never below zero for
    /// quantities that are not negative (an axis that starts at -500 RPM would be nonsense).
    /// </summary>
    public static (double Min, double Max) DataRange(double min, double max, double padding, int maxCount)
    {
        var pad = Math.Max((max - min) * padding, 1e-6);
        var (low, high) = NiceRange(min - pad, max + pad, maxCount);
        return (min >= 0 && low < 0 ? 0 : low, high);
    }

    /// <summary>
    /// Major ticks of a logarithmic frequency axis: 1-2-5 per decade. When the range is too narrow for at least
    /// three of those, evenly spaced "nice" frequencies are used instead.
    /// </summary>
    public static double[] LogFrequency(double minHz, double maxHz)
    {
        var ticks = new List<double>();
        if (!(minHz > 0) || !(maxHz > minHz)) return [];
        for (var decade = Math.Pow(10, Math.Floor(Math.Log10(minHz))); decade <= maxHz; decade *= 10)
        {
            foreach (var m in (ReadOnlySpan<double>)[1, 2, 5])
            {
                var v = decade * m;
                if (v >= minHz * 0.999 && v <= maxHz * 1.001) ticks.Add(v);
            }
        }
        if (ticks.Count >= 3) return [.. ticks];
        return Linear(minHz, maxHz, 5, out _);
    }

    /// <summary>Minor ticks (2..9 per decade) for a logarithmic axis.</summary>
    public static double[] LogMinor(double minHz, double maxHz)
    {
        var ticks = new List<double>();
        if (!(minHz > 0) || !(maxHz > minHz)) return [];
        for (var decade = Math.Pow(10, Math.Floor(Math.Log10(minHz))); decade <= maxHz; decade *= 10)
        {
            for (var m = 1; m <= 9; m++)
            {
                var v = decade * m;
                if (v >= minHz && v <= maxHz) ticks.Add(v);
            }
        }
        return [.. ticks];
    }

    /// <summary>"20", "500", "1k", "12.5k".</summary>
    public static string FrequencyLabel(double hz) =>
        hz >= 1000
            ? (hz / 1000).ToString("0.##", CultureInfo.InvariantCulture) + "k"
            : hz.ToString(hz < 100 ? "0.#" : "0", CultureInfo.InvariantCulture);

    /// <summary>Tick times on a session time axis. <paramref name="tenths"/> tells whether labels need a decimal.</summary>
    public static double[] Time(double start, double end, int maxCount, out bool tenths)
    {
        var span = end - start;
        var step = TimeSteps[^1];
        foreach (var candidate in TimeSteps)
        {
            if (span / candidate <= Math.Max(1, maxCount))
            {
                step = candidate;
                break;
            }
        }
        tenths = step < 1;
        var ticks = new List<double>();
        var first = Math.Ceiling(start / step - 1e-9) * step;
        for (var t = first; t <= end + step * 1e-9 && ticks.Count < 200; t += step) ticks.Add(Math.Abs(t) < 1e-9 ? 0 : t);
        return [.. ticks];
    }

    /// <summary>"0:30", "12:00", "1:05:00"; with tenths "0:00.5".</summary>
    public static string TimeLabel(double seconds, bool tenths) => Text.ReportText.Clock(seconds, tenths);
}
