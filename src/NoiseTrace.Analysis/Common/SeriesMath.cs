namespace NoiseTrace.Analysis.Common;

/// <summary>Index and interpolation helpers for time-stamped series (times ascending, seconds).</summary>
internal static class SeriesMath
{
    /// <summary>Index of the first element that is not less than <paramref name="value"/> (Length when none).</summary>
    public static int LowerBound(ReadOnlySpan<double> sorted, double value)
    {
        int lo = 0, hi = sorted.Length;
        while (lo < hi)
        {
            var mid = lo + ((hi - lo) >> 1);
            if (sorted[mid] < value) lo = mid + 1;
            else hi = mid;
        }
        return lo;
    }

    /// <summary>Half-open index range [Start, End) of the samples whose time lies in [start, end].</summary>
    public static (int Start, int End) IndexRange(ReadOnlySpan<double> times, double? start, double? end)
    {
        var first = start is { } s && double.IsFinite(s) ? LowerBound(times, s) : 0;
        var last = times.Length;
        if (end is { } e && double.IsFinite(e))
        {
            last = LowerBound(times, e);
            while (last < times.Length && times[last] <= e) last++;
        }
        return last < first ? (first, first) : (first, last);
    }

    /// <summary>
    /// Value of a sampled trajectory at time <paramref name="t"/>: linear interpolation between the two neighbouring
    /// samples when they are at most <paramref name="maxGapSeconds"/> apart, the nearest sample when it lies within
    /// <paramref name="edgeSlackSeconds"/>, NaN otherwise. Nothing is extrapolated and long gaps are not bridged.
    /// </summary>
    public static double Interpolate(ReadOnlySpan<double> times, ReadOnlySpan<float> values, double t,
        double maxGapSeconds, double edgeSlackSeconds)
    {
        var n = Math.Min(times.Length, values.Length);
        if (n == 0 || !double.IsFinite(t)) return double.NaN;
        var i = LowerBound(times[..n], t);
        if (i < n && times[i] == t) return values[i];
        if (i == 0) return times[0] - t <= edgeSlackSeconds ? values[0] : double.NaN;
        if (i == n) return t - times[n - 1] <= edgeSlackSeconds ? values[n - 1] : double.NaN;
        var t0 = times[i - 1];
        var t1 = times[i];
        if (t1 - t0 <= maxGapSeconds)
        {
            var w = (t - t0) / (t1 - t0);
            return values[i - 1] + (values[i] - values[i - 1]) * w;
        }
        if (t - t0 <= edgeSlackSeconds) return values[i - 1];
        if (t1 - t <= edgeSlackSeconds) return values[i];
        return double.NaN;
    }

    /// <summary>Median spacing of consecutive time stamps; NaN with fewer than two samples.</summary>
    public static double MedianInterval(ReadOnlySpan<double> times)
    {
        if (times.Length < 2) return double.NaN;
        var deltas = new double[times.Length - 1];
        for (var i = 1; i < times.Length; i++) deltas[i - 1] = times[i] - times[i - 1];
        return RobustStats.MedianInPlace(deltas);
    }
}
