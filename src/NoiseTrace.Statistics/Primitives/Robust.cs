namespace NoiseTrace.Statistics;

/// <summary>
/// Order statistics and drift removal. Every method ignores NaN (missing) values and returns NaN when nothing is left.
/// </summary>
public static class Robust
{
    public static double Median(ReadOnlySpan<double> values) => Percentile(values, 50);

    /// <summary>Percentile (0..100) with linear interpolation between order statistics (R type 7, NumPy default).</summary>
    public static double Percentile(ReadOnlySpan<double> values, double percent)
    {
        var sorted = SortedValid(values);
        return PercentileOfSorted(sorted, percent);
    }

    /// <summary>Distance between two percentiles; the default is the robust range P95 - P5 used by the variation gates.</summary>
    public static double Range(ReadOnlySpan<double> values, double lowPercent = 5, double highPercent = 95)
    {
        var sorted = SortedValid(values);
        return PercentileOfSorted(sorted, highPercent) - PercentileOfSorted(sorted, lowPercent);
    }

    /// <summary>Median absolute deviation from the median, scaled by 1.4826 to estimate a normal standard deviation.</summary>
    public static double MadSigma(ReadOnlySpan<double> values)
    {
        var deviations = SortedValid(values);
        var median = PercentileOfSorted(deviations, 50);
        for (var i = 0; i < deviations.Length; i++) deviations[i] = Math.Abs(deviations[i] - median);
        Array.Sort(deviations);
        return 1.4826 * PercentileOfSorted(deviations, 50);
    }

    /// <summary>
    /// Centred moving median over <paramref name="window"/> cells (made odd), shortened at the ends of the series.
    /// NaN only where the window holds no valid value.
    /// </summary>
    public static double[] MovingMedian(ReadOnlySpan<double> values, int window)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(window, 1);
        var half = window / 2;
        var result = new double[values.Length];
        var sorted = new SortedWindow(Math.Min(2 * half + 1, values.Length));
        for (var i = 0; i < Math.Min(half, values.Length); i++) sorted.Add(values[i]);
        for (var i = 0; i < values.Length; i++)
        {
            if (i + half < values.Length) sorted.Add(values[i + half]);
            if (i - half - 1 >= 0) sorted.Remove(values[i - half - 1]);
            result[i] = sorted.Median;
        }
        return result;
    }

    /// <summary>
    /// Subtracts slow drift: the centred moving mean over <paramref name="window"/> cells. Near the ends, where the window
    /// is one-sided, the baseline follows the local Theil-Sen slope, so a steady trend is removed completely instead of
    /// leaving a ramp that two unrelated trends would share. Missing cells stay NaN.
    /// </summary>
    /// <remarks>
    /// A moving median would resist clicks better, but it follows on/off patterns whose states last longer than half the
    /// window and so removes the very signal that is being looked for. In simulation, a 2 dB change following a load
    /// that switches every 25 to 95 s was found in 84 % of recordings with the median and in 99.9 % with the mean, at
    /// the same rate of false positives.
    /// </remarks>
    public static double[] RemoveDrift(ReadOnlySpan<double> values, int window)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(window, 1);
        var n = values.Length;
        var half = window / 2;
        var baseline = new double[n];
        double lowest = double.PositiveInfinity, highest = double.NegativeInfinity;
        foreach (var v in values)
        {
            if (double.IsNaN(v)) continue;
            lowest = Math.Min(lowest, v);
            highest = Math.Max(highest, v);
        }
        double sum = 0;
        var count = 0;
        for (var i = -half; i < n; i++)
        {
            if (i + half < n && !double.IsNaN(values[i + half])) { sum += values[i + half] - lowest; count++; }
            if (i - half - 1 >= 0 && !double.IsNaN(values[i - half - 1])) { sum -= values[i - half - 1] - lowest; count--; }
            if (i >= 0) baseline[i] = count > 0 ? lowest + sum / count : double.NaN;
        }
        FollowSlopeAtEnds(values, baseline, window);
        // Equal cells must stay exactly equal: rounding noise of the running sum would otherwise turn ties into a ranking.
        var quantum = 1e-9 * (highest - lowest);
        for (var i = 0; i < n; i++)
            baseline[i] = quantum > 0 ? Math.Round((values[i] - baseline[i]) / quantum) * quantum : values[i] - values[i];
        return baseline;
    }
    private static void FollowSlopeAtEnds(ReadOnlySpan<double> values, double[] baseline, int window)
    {
        var n = values.Length;
        var half = window / 2;
        var head = TheilSen.SlopeOverIndex(values[..Math.Min(window, n)]);
        var tail = TheilSen.SlopeOverIndex(values[Math.Max(0, n - window)..]);
        for (var i = 0; i < n; i++)
        {
            var low = Math.Max(0, i - half);
            var high = Math.Min(n - 1, i + half);
            var offset = i - 0.5 * (low + high); // distance of the cell from the centre of its shortened window
            if (offset < 0 && !double.IsNaN(head)) baseline[i] += head * offset;
            else if (offset > 0 && !double.IsNaN(tail)) baseline[i] += tail * offset;
        }
    }

    internal static double[] SortedValid(ReadOnlySpan<double> values)
    {
        var count = 0;
        foreach (var v in values)
            if (!double.IsNaN(v)) count++;
        var sorted = new double[count];
        count = 0;
        foreach (var v in values)
            if (!double.IsNaN(v)) sorted[count++] = v;
        Array.Sort(sorted);
        return sorted;
    }

    internal static double PercentileOfSorted(ReadOnlySpan<double> sorted, double percent)
    {
        if (sorted.Length == 0) return double.NaN;
        var position = Math.Clamp(percent, 0, 100) / 100 * (sorted.Length - 1);
        var index = (int)position;
        if (index >= sorted.Length - 1) return sorted[^1];
        var fraction = position - index;
        return fraction == 0 ? sorted[index] : sorted[index] + fraction * (sorted[index + 1] - sorted[index]);
    }

    /// <summary>Median without sorting everything (Hoare selection); reorders the values, which must not contain NaN.</summary>
    internal static double MedianInPlace(Span<double> values)
    {
        if (values.Length == 0) return double.NaN;
        var middle = values.Length / 2;
        Select(values, middle);
        if (values.Length % 2 == 1) return values[middle];
        var below = double.NegativeInfinity; // the lower of the two middle values is the largest left of the split
        foreach (var v in values[..middle]) below = Math.Max(below, v);
        return 0.5 * (below + values[middle]);
    }

    /// <summary>Moves the k-th smallest value to index k, smaller or equal ones before it, larger or equal ones after it.</summary>
    private static void Select(Span<double> values, int k)
    {
        int low = 0, high = values.Length - 1;
        while (low < high)
        {
            var pivot = values[low + (high - low) / 2];
            int i = low, j = high;
            while (i <= j)
            {
                while (values[i] < pivot) i++;
                while (values[j] > pivot) j--;
                if (i > j) break;
                (values[i], values[j]) = (values[j], values[i]);
                i++;
                j--;
            }
            if (k <= j) high = j;
            else if (k >= i) low = i;
            else return;
        }
    }

    /// <summary>Sorted contents of a sliding window; insertion by memmove is fastest at the window sizes used here.</summary>
    internal struct SortedWindow(int capacity)
    {
        private readonly double[] _items = new double[capacity + 1];
        private int _count;

        public readonly int Count => _count;

        public void Add(double value)
        {
            if (double.IsNaN(value)) return;
            var at = Array.BinarySearch(_items, 0, _count, value);
            if (at < 0) at = ~at;
            Array.Copy(_items, at, _items, at + 1, _count - at);
            _items[at] = value;
            _count++;
        }

        public void Remove(double value)
        {
            if (double.IsNaN(value)) return;
            var at = Array.BinarySearch(_items, 0, _count, value);
            Array.Copy(_items, at + 1, _items, at, _count - at - 1);
            _count--;
        }

        public readonly double Median => _count == 0
            ? double.NaN
            : _count % 2 == 1 ? _items[_count / 2] : 0.5 * (_items[_count / 2 - 1] + _items[_count / 2]);
    }
}

/// <summary>Theil-Sen regression: the median of the slopes between pairs of points, unaffected by a minority of outliers.</summary>
public static class TheilSen
{
    private const int MaxPoints = 200;

    /// <summary>
    /// Slope of y over x. Pairs with a missing value or with equal x are skipped; NaN when fewer than ten slopes remain.
    /// Long series are thinned evenly to 200 points, which keeps the cost bounded.
    /// </summary>
    public static double Slope(ReadOnlySpan<double> x, ReadOnlySpan<double> y)
    {
        if (x.Length != y.Length) throw new ArgumentException("Series must have the same length.", nameof(y));
        var valid = new List<(double X, double Y)>(x.Length);
        for (var i = 0; i < x.Length; i++)
            if (!double.IsNaN(x[i]) && !double.IsNaN(y[i])) valid.Add((x[i], y[i]));
        var step = Math.Max(1.0, valid.Count / (double)MaxPoints);
        var points = new List<(double X, double Y)>(MaxPoints);
        for (var i = 0.0; i < valid.Count; i += step) points.Add(valid[(int)i]);

        var slopes = new double[points.Count * (points.Count - 1) / 2];
        var count = 0;
        for (var i = 0; i < points.Count; i++)
        {
            for (var j = i + 1; j < points.Count; j++)
            {
                var dx = points[j].X - points[i].X;
                if (dx != 0) slopes[count++] = (points[j].Y - points[i].Y) / dx;
            }
        }
        if (count < 10) return double.NaN;
        return Robust.MedianInPlace(slopes.AsSpan(0, count));
    }

    /// <summary>Slope per cell of an evenly spaced series.</summary>
    public static double SlopeOverIndex(ReadOnlySpan<double> values)
    {
        var index = new double[values.Length];
        for (var i = 0; i < index.Length; i++) index[i] = i;
        return Slope(index, values);
    }
}
