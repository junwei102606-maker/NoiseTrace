namespace NoiseTrace.Charts;

/// <summary>
/// The visible part of a time series reduced to at most two points per pixel column: x in scene pixels, y in data
/// units, NaN where the line is broken. Lines are broken at NaN values and where samples are missing, i.e. where two
/// neighbours are much further apart than the series' usual interval, so a chart never draws a line through time that
/// was not measured.
/// </summary>
internal sealed class SeriesTrace
{
    private float[] _x = [];
    private float[] _y = [];
    public int Count { get; private set; }

    public ReadOnlySpan<float> X => _x.AsSpan(0, Count);

    public ReadOnlySpan<float> Y => _y.AsSpan(0, Count);

    /// <summary>The same line as vertical extents per pixel column, for drawing.</summary>
    public ColumnBars Bars { get; } = new();

    /// <summary>Lowest finite value of the visible part; NaN when there is none.</summary>
    public float Min { get; private set; } = float.NaN;

    /// <summary>Highest finite value of the visible part; NaN when there is none.</summary>
    public float Max { get; private set; } = float.NaN;

    /// <summary>Reduces the samples of <paramref name="data"/> inside <paramref name="axis"/> to the columns between two pixel positions.</summary>
    public void Build(TimeSeriesData data, TimeAxis axis, float left, float right)
    {
        Count = 0;
        Bars.Reset(left, right);
        Min = Max = float.NaN;
        var width = right - left;
        if (data.Count == 0 || !(width > 0)) return;
        var capacity = MinMaxDecimator.RequiredCapacity((int)MathF.Ceiling(width) + 2);
        if (_x.Length < capacity)
        {
            _x = new float[capacity];
            _y = new float[capacity];
        }

        var times = data.Times;
        // One sample beyond each edge, so the line runs to the edge of the plot.
        var from = Math.Max(0, LowerBound(times, axis.Start) - 1);
        var to = Math.Min(times.Length, LowerBound(times, axis.End) + 1);
        if (to <= from) return;
        var pixelsPerSecond = width / axis.Duration;
        var origin = axis.Start - left / pixelsPerSecond;
        var gap = GapThreshold(times[from..to]);
        var start = from;
        while (start < to)
        {
            var end = start + 1;
            while (end < to && times[end] - times[end - 1] <= gap) end++;
            if (Count > 0 && Count < _x.Length && !float.IsNaN(_y[Count - 1]))
            {
                _x[Count] = float.NaN;
                _y[Count++] = float.NaN;
            }

            Count += MinMaxDecimator.Reduce(times[start..end], data.Values[start..end], origin, pixelsPerSecond,
                _x.AsSpan(Count), _y.AsSpan(Count));
            start = end;
        }

        for (var i = 0; i < Count; i++)
        {
            var v = _y[i];
            if (!float.IsFinite(v) || _x[i] < left - 0.5f || _x[i] > right + 0.5f) continue;
            if (!(v >= Min)) Min = v;
            if (!(v <= Max)) Max = v;
        }

        Bars.AddPolyline(X, Y);
    }

    /// <summary>
    /// The visible range of a scrolling chart, ending at the first pixel boundary at or after <paramref name="end"/>.
    /// Pixel columns then always cover the same stretches of absolute time, so the shape of a reduced trace does not
    /// shimmer while it scrolls, and nothing has to be recomputed until it moves by a whole pixel.
    /// </summary>
    public static TimeAxis ScrollingAxis(double end, double window, float width)
    {
        var secondsPerPixel = window / Math.Max(1, width);
        var snapped = Math.Ceiling(end / secondsPerPixel - 1e-6) * secondsPerPixel;
        return new TimeAxis(snapped - window, snapped);
    }

    /// <summary>Index of the first time not earlier than <paramref name="time"/>.</summary>
    public static int LowerBound(ReadOnlySpan<double> times, double time)
    {
        int lo = 0, hi = times.Length;
        while (lo < hi)
        {
            var mid = (int)(((uint)lo + (uint)hi) >> 1);
            if (times[mid] < time) lo = mid + 1;
            else hi = mid;
        }

        return lo;
    }

    /// <summary>The sample closest to a time, or -1 when the closest one is so far away that the series has a gap there.</summary>
    public static int NearestIndex(TimeSeriesData data, double time)
    {
        var times = data.Times;
        if (times.Length == 0 || !double.IsFinite(time)) return -1;
        var after = LowerBound(times, time);
        var best = after == times.Length || (after > 0 && time - times[after - 1] <= times[after] - time) ? after - 1 : after;
        var near = times[Math.Max(0, best - 16)..Math.Min(times.Length, best + 17)];
        return Math.Abs(times[best] - time) <= GapThreshold(near) ? best : -1;
    }

    /// <summary>Four times the median interval (sampled), at least a quarter of a second.</summary>
    internal static double GapThreshold(ReadOnlySpan<double> times)
    {
        const int probes = 33;
        var intervals = times.Length - 1;
        if (intervals < 1) return 0.25;
        var count = Math.Min(intervals, probes);
        Span<double> sample = stackalloc double[probes];
        sample = sample[..count];
        for (var i = 0; i < count; i++)
        {
            var k = (int)((long)i * intervals / count);
            sample[i] = times[k + 1] - times[k];
        }

        sample.Sort();
        // With very few samples the median itself may be a gap; the lower half is the safer guess.
        return Math.Max(0.25, 4 * sample[(count - 1) / 2]);
    }
}

/// <summary>Maps values to vertical pixels, clamped a little outside the plot so strokes are clipped cleanly.</summary>
internal readonly struct VerticalScale(double min, double max, float top, float bottom)
{
    public float ToPixel(double value)
    {
        var unit = (value - min) / (max - min);
        return (float)Math.Clamp(bottom - unit * (bottom - top), top - 4, bottom + 4);
    }
}

/// <summary>
/// An automatic level range that does not jump around: it widens at once when data leaves it and narrows only after a
/// smaller range would have been enough for a while.
/// </summary>
internal sealed class SteadyRange
{
    private readonly double _holdSeconds;
    private double _smallerSince = double.NaN;

    public SteadyRange(double holdSeconds = 3) => _holdSeconds = holdSeconds;

    public double Min { get; private set; } = double.NaN;

    public double Max { get; private set; } = double.NaN;

    public bool HasValue => !double.IsNaN(Min);

    public void Reset() => Min = Max = _smallerSince = double.NaN;

    /// <summary>Offers the range that would fit the current data; <paramref name="time"/> is the data time.</summary>
    public void Offer(double min, double max, double time)
    {
        if (!double.IsFinite(min) || !double.IsFinite(max)) return;
        if (!HasValue)
        {
            (Min, Max) = (min, max);
            return;
        }

        var larger = min < Min || max > Max;
        if (larger)
        {
            Min = Math.Min(Min, min);
            Max = Math.Max(Max, max);
        }

        if (min == Min && max == Max)
        {
            _smallerSince = double.NaN;
        }
        else if (double.IsNaN(_smallerSince) || larger || time < _smallerSince)
        {
            _smallerSince = time;
        }
        else if (time - _smallerSince >= _holdSeconds)
        {
            (Min, Max) = (min, max);
            _smallerSince = double.NaN;
        }
    }
}
