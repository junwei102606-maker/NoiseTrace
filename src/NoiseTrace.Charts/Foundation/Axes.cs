using NoiseTrace.Core.Signal;

namespace NoiseTrace.Charts;

/// <summary>
/// Maps frequencies to a position along an axis, logarithmically or linearly, for a visible range.
/// Immutable value type: zooming and panning return a new axis.
/// </summary>
public readonly record struct FrequencyAxis
{
    /// <summary>Lowest frequency a logarithmic axis can start at.</summary>
    public const double MinimumLogHz = 1.0;

    /// <summary>Smallest ratio max/min a logarithmic axis can be zoomed to (about a third of a semitone).</summary>
    public const double MinimumLogRatio = 1.02;

    /// <summary>Smallest span in hertz a linear axis can be zoomed to.</summary>
    public const double MinimumLinearSpanHz = 1.0;

    /// <summary>Creates an axis. The range is sanitised: ordered, finite, positive for a log axis, never empty.</summary>
    public FrequencyAxis(FrequencyScale scale, double minHz, double maxHz)
    {
        if (!double.IsFinite(minHz)) minHz = 20;
        if (!double.IsFinite(maxHz)) maxHz = 20000;
        if (maxHz < minHz) (minHz, maxHz) = (maxHz, minHz);
        if (scale == FrequencyScale.Logarithmic)
        {
            minHz = Math.Max(minHz, MinimumLogHz);
            maxHz = Math.Max(maxHz, minHz * MinimumLogRatio);
        }
        else
        {
            minHz = Math.Max(minHz, 0);
            maxHz = Math.Max(maxHz, minHz + MinimumLinearSpanHz);
        }

        Scale = scale;
        MinHz = minHz;
        MaxHz = maxHz;
    }

    /// <summary>Logarithmic or linear mapping.</summary>
    public FrequencyScale Scale { get; }

    /// <summary>Frequency at position 0.</summary>
    public double MinHz { get; }

    /// <summary>Frequency at position 1.</summary>
    public double MaxHz { get; }

    /// <summary>The audio band on a logarithmic axis: 20 Hz to 20 kHz.</summary>
    public static FrequencyAxis Audio { get; } = new(FrequencyScale.Logarithmic, 20, 20000);

    /// <summary>Position of a frequency along the axis: 0 at <see cref="MinHz"/>, 1 at <see cref="MaxHz"/> (not clamped).</summary>
    public double ToUnit(double hz)
    {
        if (Scale == FrequencyScale.Logarithmic)
            return hz <= 0 ? double.NegativeInfinity : Math.Log(hz / MinHz) / Math.Log(MaxHz / MinHz);
        return (hz - MinHz) / (MaxHz - MinHz);
    }

    /// <summary>Frequency at a position along the axis (inverse of <see cref="ToUnit"/>).</summary>
    public double FromUnit(double unit) =>
        Scale == FrequencyScale.Logarithmic
            ? MinHz * Math.Pow(MaxHz / MinHz, unit)
            : MinHz + unit * (MaxHz - MinHz);

    /// <summary>The same range with another mapping.</summary>
    public FrequencyAxis WithScale(FrequencyScale scale) => new(scale, MinHz, MaxHz);

    /// <summary>
    /// Zooms around a fixed point. <paramref name="factor"/> &gt; 1 zooms in (the visible span shrinks by that
    /// factor), &lt; 1 zooms out. The result stays inside <paramref name="limits"/>.
    /// </summary>
    /// <param name="anchorUnit">Position (0..1) that keeps its frequency, typically under the pointer.</param>
    /// <param name="factor">Zoom factor.</param>
    /// <param name="limits">The full range the axis may show.</param>
    public FrequencyAxis ZoomAt(double anchorUnit, double factor, FrequencyAxis limits)
    {
        if (!(factor > 0) || !double.IsFinite(factor) || !double.IsFinite(anchorUnit)) return this;
        if (Scale == FrequencyScale.Logarithmic)
        {
            var lo = Math.Log(MinHz);
            var hi = Math.Log(MaxHz);
            var limitLo = Math.Log(Math.Max(limits.MinHz, MinimumLogHz));
            var limitHi = Math.Log(Math.Max(limits.MaxHz, MinimumLogHz * MinimumLogRatio));
            ViewportMath.Zoom(ref lo, ref hi, anchorUnit, factor, limitLo, limitHi, Math.Log(MinimumLogRatio));
            return new FrequencyAxis(Scale, Math.Exp(lo), Math.Exp(hi));
        }
        else
        {
            var lo = MinHz;
            var hi = MaxHz;
            ViewportMath.Zoom(ref lo, ref hi, anchorUnit, factor, limits.MinHz, limits.MaxHz, MinimumLinearSpanHz);
            return new FrequencyAxis(Scale, lo, hi);
        }
    }

    /// <summary>Shifts the visible range by a fraction of its length (positive moves towards higher frequencies), staying inside <paramref name="limits"/>.</summary>
    public FrequencyAxis PanBy(double deltaUnit, FrequencyAxis limits)
    {
        if (!double.IsFinite(deltaUnit)) return this;
        if (Scale == FrequencyScale.Logarithmic)
        {
            var lo = Math.Log(MinHz);
            var hi = Math.Log(MaxHz);
            ViewportMath.Pan(ref lo, ref hi, deltaUnit * (hi - lo), Math.Log(Math.Max(limits.MinHz, MinimumLogHz)),
                Math.Log(Math.Max(limits.MaxHz, MinimumLogHz * MinimumLogRatio)));
            return new FrequencyAxis(Scale, Math.Exp(lo), Math.Exp(hi));
        }
        else
        {
            var lo = MinHz;
            var hi = MaxHz;
            ViewportMath.Pan(ref lo, ref hi, deltaUnit * (hi - lo), limits.MinHz, limits.MaxHz);
            return new FrequencyAxis(Scale, lo, hi);
        }
    }

    /// <summary>
    /// Generates ticks with compact labels ("20", "500", "1k", "12.5k"). A logarithmic axis spanning several octaves
    /// uses the 1-2-5 series per decade (20, 50, 100, 200, 500, 1k, 2k, 5k, 10k, 20k) with the other integer
    /// multiples as minor ticks; a zoomed-in or linear axis uses evenly spaced tidy steps.
    /// </summary>
    /// <param name="ticks">Receives the ticks (cleared first).</param>
    /// <param name="lengthPixels">Length of the axis on screen.</param>
    /// <param name="labelSpacingPixels">Approximate minimum distance between labelled ticks.</param>
    public void GetTicks(TickList ticks, double lengthPixels, double labelSpacingPixels = 52)
    {
        ArgumentNullException.ThrowIfNull(ticks);
        ticks.Clear();
        if (!(lengthPixels > 0)) return;
        Span<char> label = stackalloc char[24];
        var maxLabels = Math.Max(2, (int)(lengthPixels / Math.Max(8, labelSpacingPixels)));

        if (Scale == FrequencyScale.Logarithmic && MaxHz / MinHz >= 3)
        {
            var decades = Math.Log10(MaxHz / MinHz);
            var pixelsPerDecade = lengthPixels / decades;
            var firstDecade = (int)Math.Floor(Math.Log10(MinHz) + 1e-9);
            var lastDecade = (int)Math.Ceiling(Math.Log10(MaxHz) - 1e-9);
            for (var d = firstDecade; d <= lastDecade; d++)
            {
                var magnitude = Math.Pow(10, d);
                for (var m = 1; m <= 9; m++)
                {
                    var hz = m * magnitude;
                    if (hz < MinHz * (1 - 1e-9) || hz > MaxHz * (1 + 1e-9)) continue;
                    var major = m is 1 or 2 or 5;
                    if (!major && pixelsPerDecade < 110) continue;
                    byte priority = m == 1 ? (byte)3 : major ? (byte)2 : pixelsPerDecade >= 520 ? (byte)1 : (byte)0;
                    var index = ticks.Add(hz, ToUnit(hz), major, priority);
                    if (priority > 0 && ChartFormat.TryHertzTick(hz, label, out var n)) ticks.SetLabel(index, label[..n]);
                }
            }

            return;
        }

        var step = NiceScale.Step(MaxHz - MinHz, maxLabels);
        var first = (long)Math.Ceiling(MinHz / step - 1e-9);
        var last = (long)Math.Floor(MaxHz / step + 1e-9);
        for (var k = first; k <= last; k++)
        {
            var hz = k * step;
            if (Scale == FrequencyScale.Logarithmic && hz <= 0) continue;
            var index = ticks.Add(hz, ToUnit(hz), true, 1);
            if (ChartFormat.TryHertzTick(hz, label, out var n)) ticks.SetLabel(index, label[..n]);
        }
    }
}

/// <summary>A linear level axis in decibels (dBFS for absolute levels, dB for differences).</summary>
public readonly record struct DbAxis
{
    /// <summary>Smallest span in dB the axis can be zoomed to.</summary>
    public const double MinimumSpanDb = 3.0;

    /// <summary>Creates an axis; the range is ordered and never narrower than <see cref="MinimumSpanDb"/>.</summary>
    public DbAxis(double minDb, double maxDb)
    {
        if (!double.IsFinite(minDb)) minDb = -120;
        if (!double.IsFinite(maxDb)) maxDb = 0;
        if (maxDb < minDb) (minDb, maxDb) = (maxDb, minDb);
        if (maxDb - minDb < MinimumSpanDb)
        {
            var mid = (maxDb + minDb) / 2;
            minDb = mid - MinimumSpanDb / 2;
            maxDb = mid + MinimumSpanDb / 2;
        }

        MinDb = minDb;
        MaxDb = maxDb;
    }

    /// <summary>Level at position 0.</summary>
    public double MinDb { get; }

    /// <summary>Level at position 1.</summary>
    public double MaxDb { get; }

    /// <summary>Position of a level along the axis: 0 at <see cref="MinDb"/>, 1 at <see cref="MaxDb"/> (not clamped).</summary>
    public double ToUnit(double db) => (db - MinDb) / (MaxDb - MinDb);

    /// <summary>Level at a position along the axis.</summary>
    public double FromUnit(double unit) => MinDb + unit * (MaxDb - MinDb);

    /// <summary>Zooms around a fixed point; <paramref name="factor"/> &gt; 1 zooms in. Stays inside <paramref name="limits"/>.</summary>
    public DbAxis ZoomAt(double anchorUnit, double factor, DbAxis limits)
    {
        if (!(factor > 0) || !double.IsFinite(factor) || !double.IsFinite(anchorUnit)) return this;
        var lo = MinDb;
        var hi = MaxDb;
        ViewportMath.Zoom(ref lo, ref hi, anchorUnit, factor, limits.MinDb, limits.MaxDb, MinimumSpanDb);
        return new DbAxis(lo, hi);
    }

    /// <summary>Shifts the range by a fraction of its length, staying inside <paramref name="limits"/>.</summary>
    public DbAxis PanBy(double deltaUnit, DbAxis limits)
    {
        if (!double.IsFinite(deltaUnit)) return this;
        var lo = MinDb;
        var hi = MaxDb;
        ViewportMath.Pan(ref lo, ref hi, deltaUnit * (hi - lo), limits.MinDb, limits.MaxDb);
        return new DbAxis(lo, hi);
    }

    /// <summary>Generates ticks at tidy dB steps with numeric labels such as "−60" (no unit; the unit belongs in the axis caption).</summary>
    /// <param name="ticks">Receives the ticks (cleared first).</param>
    /// <param name="lengthPixels">Length of the axis on screen.</param>
    /// <param name="labelSpacingPixels">Approximate minimum distance between ticks.</param>
    /// <param name="forceSign">Print '+' on positive values (difference scales).</param>
    public void GetTicks(TickList ticks, double lengthPixels, double labelSpacingPixels = 30, bool forceSign = false)
    {
        ArgumentNullException.ThrowIfNull(ticks);
        ticks.Clear();
        if (!(lengthPixels > 0)) return;
        var maxTicks = Math.Max(2, (int)(lengthPixels / Math.Max(8, labelSpacingPixels)));
        var step = NiceScale.Step(MaxDb - MinDb, maxTicks);
        var decimals = ChartFormat.DecimalsForStep(step);
        Span<char> label = stackalloc char[24];
        var first = (long)Math.Ceiling(MinDb / step - 1e-9);
        var last = (long)Math.Floor(MaxDb / step + 1e-9);
        for (var k = first; k <= last; k++)
        {
            var db = k * step;
            // Multiples of 20 dB (or of twice the step) survive label thinning longest.
            byte priority = Math.Abs(db / (step * 2) - Math.Round(db / (step * 2))) < 1e-9 ? (byte)2 : (byte)1;
            var index = ticks.Add(db, ToUnit(db), true, priority);
            if (ChartFormat.TryNumber(db, decimals, label, out var n, forceSign: forceSign)) ticks.SetLabel(index, label[..n]);
        }
    }
}

/// <summary>How a <see cref="TimeAxis"/> words its tick labels.</summary>
public enum TimeLabelMode
{
    /// <summary>Position since the start of the data: "0:05", "1:30", "1:02:03"; fractions of a second when zoomed in.</summary>
    Elapsed,

    /// <summary>Distance back from the right edge, for live scrolling views: "−30 s", "−10 s", "0" (minutes and milliseconds where they fit better).</summary>
    RelativeToEnd,

    /// <summary>Wall-clock time of day, "14:03:20", computed from a clock origin supplied with the ticks request.</summary>
    Clock,
}

/// <summary>A linear time axis in seconds.</summary>
public readonly record struct TimeAxis
{
    /// <summary>Smallest span in seconds the axis can be zoomed to.</summary>
    public const double MinimumSpanSeconds = 0.01;

    /// <summary>Creates an axis; the range is ordered and never shorter than <see cref="MinimumSpanSeconds"/>.</summary>
    public TimeAxis(double start, double end)
    {
        if (!double.IsFinite(start)) start = 0;
        if (!double.IsFinite(end)) end = start + 1;
        if (end < start) (start, end) = (end, start);
        if (end - start < MinimumSpanSeconds) end = start + MinimumSpanSeconds;
        Start = start;
        End = end;
    }

    /// <summary>Time at the left edge, seconds.</summary>
    public double Start { get; }

    /// <summary>Time at the right edge, seconds.</summary>
    public double End { get; }

    /// <summary>Visible duration in seconds.</summary>
    public double Duration => End - Start;

    /// <summary>Position of a time along the axis: 0 at <see cref="Start"/>, 1 at <see cref="End"/> (not clamped).</summary>
    public double ToUnit(double time) => (time - Start) / (End - Start);

    /// <summary>Time at a position along the axis.</summary>
    public double FromUnit(double unit) => Start + unit * (End - Start);

    /// <summary>Zooms around a fixed point; <paramref name="factor"/> &gt; 1 zooms in. Stays inside <paramref name="limits"/>.</summary>
    public TimeAxis ZoomAt(double anchorUnit, double factor, TimeAxis limits)
    {
        if (!(factor > 0) || !double.IsFinite(factor) || !double.IsFinite(anchorUnit)) return this;
        var lo = Start;
        var hi = End;
        ViewportMath.Zoom(ref lo, ref hi, anchorUnit, factor, limits.Start, limits.End, MinimumSpanSeconds);
        return new TimeAxis(lo, hi);
    }

    /// <summary>Shifts the range by a number of seconds (positive moves later), staying inside <paramref name="limits"/>.</summary>
    public TimeAxis PanBySeconds(double seconds, TimeAxis limits)
    {
        if (!double.IsFinite(seconds)) return this;
        var lo = Start;
        var hi = End;
        ViewportMath.Pan(ref lo, ref hi, seconds, limits.Start, limits.End);
        return new TimeAxis(lo, hi);
    }

    /// <summary>Generates ticks on clock-friendly steps (1, 2, 5, 10, 15, 30 s, 1 min ...).</summary>
    /// <param name="ticks">Receives the ticks (cleared first).</param>
    /// <param name="lengthPixels">Length of the axis on screen.</param>
    /// <param name="mode">Label wording.</param>
    /// <param name="labelSpacingPixels">Approximate minimum distance between ticks.</param>
    /// <param name="clockOriginSecondsOfDay">For <see cref="TimeLabelMode.Clock"/>: the time of day (seconds since midnight) at axis time 0.</param>
    /// <remarks>
    /// In <see cref="TimeLabelMode.RelativeToEnd"/> the ticks are anchored at <see cref="End"/>, so while a live view
    /// scrolls the labels stay where they are instead of drifting across the plot.
    /// </remarks>
    public void GetTicks(TickList ticks, double lengthPixels, TimeLabelMode mode = TimeLabelMode.Elapsed,
        double labelSpacingPixels = 76, double clockOriginSecondsOfDay = 0)
    {
        ArgumentNullException.ThrowIfNull(ticks);
        ticks.Clear();
        if (!(lengthPixels > 0)) return;
        var maxTicks = Math.Max(2, (int)(lengthPixels / Math.Max(8, labelSpacingPixels)));
        var step = NiceScale.TimeStep(Duration, maxTicks);
        var decimals = step >= 1 ? 0 : ChartFormat.DecimalsForStep(step);
        Span<char> label = stackalloc char[32];

        if (mode == TimeLabelMode.RelativeToEnd)
        {
            var count = (long)Math.Floor(Duration / step + 1e-9);
            for (var k = count; k >= 0; k--)
            {
                var back = k * step;
                var index = ticks.Add(End - back, 1 - back / Duration, true, k == 0 ? (byte)3 : (byte)1);
                var n = 0;
                var ok = k == 0
                    ? ChartFormat.TryCopy("0", label, out n)
                    : step < 0.1
                    ? ChartFormat.TryNumber(-back * 1000, 0, label, out n) && ChartFormat.TryAppend(" ms", label, ref n)
                    : step >= 60
                        ? ChartFormat.TryDuration(-back, label, out n)
                        : ChartFormat.TrySeconds(-back, label, out n, decimals);
                if (ok) ticks.SetLabel(index, label[..n]);
            }

            return;
        }

        var first = (long)Math.Ceiling(Start / step - 1e-9);
        var last = (long)Math.Floor(End / step + 1e-9);
        for (var k = first; k <= last; k++)
        {
            var time = k * step;
            var index = ticks.Add(time, ToUnit(time), true, 1);
            var ok = mode == TimeLabelMode.Clock
                ? ChartFormat.TryClock(clockOriginSecondsOfDay + time, label, out var n, decimals)
                : ChartFormat.TryDuration(time, label, out n, decimals);
            if (ok) ticks.SetLabel(index, label[..n]);
        }
    }
}

/// <summary>A generic linear value axis (telemetry values, amplitudes, scatter axes).</summary>
public readonly record struct ValueAxis
{
    /// <summary>Creates an axis; the range is ordered and never empty.</summary>
    public ValueAxis(double min, double max)
    {
        if (!double.IsFinite(min)) min = 0;
        if (!double.IsFinite(max)) max = min + 1;
        if (max < min) (min, max) = (max, min);
        if (max - min < 1e-12 * Math.Max(1, Math.Abs(max))) max = min + Math.Max(1e-9, Math.Abs(min) * 1e-6);
        Min = min;
        Max = max;
    }

    /// <summary>Value at position 0.</summary>
    public double Min { get; }

    /// <summary>Value at position 1.</summary>
    public double Max { get; }

    /// <summary>Position of a value along the axis (not clamped).</summary>
    public double ToUnit(double value) => (value - Min) / (Max - Min);

    /// <summary>Value at a position along the axis.</summary>
    public double FromUnit(double unit) => Min + unit * (Max - Min);

    /// <summary>Generates ticks at tidy 1-2-5 steps with plain numeric labels.</summary>
    /// <param name="ticks">Receives the ticks (cleared first).</param>
    /// <param name="lengthPixels">Length of the axis on screen.</param>
    /// <param name="labelSpacingPixels">Approximate minimum distance between ticks.</param>
    public void GetTicks(TickList ticks, double lengthPixels, double labelSpacingPixels = 40)
    {
        ArgumentNullException.ThrowIfNull(ticks);
        ticks.Clear();
        if (!(lengthPixels > 0)) return;
        var maxTicks = Math.Max(2, (int)(lengthPixels / Math.Max(8, labelSpacingPixels)));
        var step = NiceScale.Step(Max - Min, maxTicks);
        var decimals = ChartFormat.DecimalsForStep(step);
        Span<char> label = stackalloc char[32];
        var first = (long)Math.Ceiling(Min / step - 1e-9);
        var last = (long)Math.Floor(Max / step + 1e-9);
        for (var k = first; k <= last; k++)
        {
            var value = k * step;
            var index = ticks.Add(value, ToUnit(value), true, 1);
            if (TryCompact(value, decimals, label, out var n)) ticks.SetLabel(index, label[..n]);
        }
    }

    /// <summary>Formats large values compactly ("12k", "1.5M") so axis gutters stay narrow.</summary>
    internal static bool TryCompact(double value, int decimals, Span<char> destination, out int written)
    {
        var abs = Math.Abs(value);
        if (abs >= 1e6)
        {
            if (!ChartFormat.TryNumber(value / 1e6, 2, destination, out written, trimZeros: true)) return false;
            return ChartFormat.TryAppend("M", destination, ref written);
        }

        if (abs >= 1e4)
        {
            if (!ChartFormat.TryNumber(value / 1e3, 2, destination, out written, trimZeros: true)) return false;
            return ChartFormat.TryAppend("k", destination, ref written);
        }

        return ChartFormat.TryNumber(value, decimals, destination, out written);
    }
}

/// <summary>Range arithmetic behind zooming, panning and range selection. Pure functions, shared by all charts.</summary>
public static class ViewportMath
{
    /// <summary>
    /// Zooms the range [<paramref name="min"/>, <paramref name="max"/>] around the point at
    /// <paramref name="anchorUnit"/> (0 = min, 1 = max), which keeps its value.
    /// </summary>
    /// <param name="min">Range start; updated.</param>
    /// <param name="max">Range end; updated.</param>
    /// <param name="anchorUnit">Relative position of the fixed point.</param>
    /// <param name="factor">&gt; 1 zooms in (span divided by the factor), &lt; 1 zooms out.</param>
    /// <param name="limitMin">Lowest allowed start.</param>
    /// <param name="limitMax">Highest allowed end.</param>
    /// <param name="minSpan">Smallest allowed span.</param>
    public static void Zoom(ref double min, ref double max, double anchorUnit, double factor, double limitMin,
        double limitMax, double minSpan)
    {
        if (!(factor > 0) || !double.IsFinite(factor)) return;
        var limitSpan = Math.Max(limitMax - limitMin, 0);
        var span = max - min;
        var newSpan = Math.Clamp(span / factor, Math.Min(minSpan, limitSpan), Math.Max(limitSpan, minSpan));
        var anchor = min + anchorUnit * span;
        var lo = anchor - anchorUnit * newSpan;
        var hi = lo + newSpan;
        Clamp(ref lo, ref hi, limitMin, limitMax);
        min = lo;
        max = hi;
    }

    /// <summary>Shifts a range by <paramref name="delta"/> without changing its span, stopping at the limits.</summary>
    public static void Pan(ref double min, ref double max, double delta, double limitMin, double limitMax)
    {
        var lo = min + delta;
        var hi = max + delta;
        Clamp(ref lo, ref hi, limitMin, limitMax);
        min = lo;
        max = hi;
    }

    /// <summary>Moves a range back inside the limits, keeping its span when it fits and shrinking it when it does not.</summary>
    public static void Clamp(ref double min, ref double max, double limitMin, double limitMax)
    {
        if (limitMax < limitMin) return;
        var span = max - min;
        if (span >= limitMax - limitMin)
        {
            min = limitMin;
            max = limitMax;
            return;
        }

        if (min < limitMin)
        {
            min = limitMin;
            max = min + span;
        }
        else if (max > limitMax)
        {
            max = limitMax;
            min = max - span;
        }
    }

    /// <summary>Converts a pixel position inside a plot to a value on a linear range.</summary>
    public static double PixelToValue(double pixel, double plotStart, double plotLength, double min, double max) =>
        plotLength <= 0 ? min : min + (pixel - plotStart) / plotLength * (max - min);

    /// <summary>Converts a value on a linear range to a pixel position inside a plot.</summary>
    public static double ValueToPixel(double value, double plotStart, double plotLength, double min, double max) =>
        max <= min ? plotStart : plotStart + (value - min) / (max - min) * plotLength;

    /// <summary>
    /// Turns the two ends of a drag into an ordered selection clamped to the data limits. Returns
    /// <see langword="false"/> when the selection is shorter than <paramref name="minSpan"/> (a click, not a drag).
    /// </summary>
    public static bool NormalizeSelection(double a, double b, double limitMin, double limitMax, double minSpan,
        out double start, out double end)
    {
        start = Math.Clamp(Math.Min(a, b), limitMin, Math.Max(limitMin, limitMax));
        end = Math.Clamp(Math.Max(a, b), limitMin, Math.Max(limitMin, limitMax));
        return double.IsFinite(start) && double.IsFinite(end) && end - start >= minSpan;
    }

    /// <summary>Zoom factor for a mouse-wheel movement: one notch up zooms in by 20 %.</summary>
    public static double WheelFactor(double wheelDelta) => Math.Pow(1.2, Math.Clamp(wheelDelta, -10, 10));
}
