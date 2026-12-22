namespace NoiseTrace.Statistics;

/// <summary>A lasting change of level.</summary>
/// <param name="Cell">First cell of the new level.</param>
/// <param name="Before">Median level of the stretch before it.</param>
/// <param name="After">Median level of the stretch after it.</param>
public readonly record struct LevelChange(int Cell, double Before, double After)
{
    public double Delta => After - Before;
}

/// <summary>
/// Finds lasting steps in a level series, for marking where something happened. A change point is a candidate event,
/// not evidence: what it is worth is decided by the tests in <see cref="EventTest"/>.
/// </summary>
public static class ChangePoints
{
    private const int MaxChanges = 20;

    /// <summary>
    /// Binary segmentation with squared-error cost after a 5-cell median filter. Missing cells are skipped.
    /// </summary>
    /// <param name="level">Level on a 1 s grid, NaN where missing.</param>
    /// <param name="minSegment">Shortest stretch between changes, in cells.</param>
    /// <param name="minDelta">Smallest change worth reporting, in units of the series (1 dB for levels).</param>
    public static IReadOnlyList<LevelChange> Detect(ReadOnlySpan<double> level, int minSegment = 10, double minDelta = 1)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(minSegment, 2);
        ArgumentOutOfRangeException.ThrowIfNegative(minDelta);
        var cells = new List<int>(level.Length);
        for (var i = 0; i < level.Length; i++)
            if (!double.IsNaN(level[i])) cells.Add(i);
        var n = cells.Count;
        if (n < 2 * minSegment) return [];
        var filtered = new double[n];
        for (var i = 0; i < n; i++) filtered[i] = level[cells[i]];
        var raw = (double[])filtered.Clone();
        filtered = Robust.MovingMedian(filtered, 5);

        // Steps still in the data make the noise look larger than it is, so estimate it again once they are known.
        var borders = Split(filtered, minSegment, Penalty(filtered, [0, n]));
        for (var round = 0; round < 5; round++)
        {
            var next = Split(filtered, minSegment, Penalty(filtered, borders));
            if (next.Count <= borders.Count) break;
            borders = next;
        }

        // Drop the least change until all are worth reporting; merging changes the medians next to it.
        while (true)
        {
            var changes = new List<LevelChange>();
            for (var s = 1; s + 1 < borders.Count; s++)
            {
                changes.Add(new LevelChange(cells[borders[s]],
                    Robust.Median(raw.AsSpan(borders[s - 1]..borders[s])), Robust.Median(raw.AsSpan(borders[s]..borders[s + 1]))));
            }
            var smallest = -1;
            for (var i = 0; i < changes.Count; i++)
                if (Math.Abs(changes[i].Delta) < minDelta && (smallest < 0 || Math.Abs(changes[i].Delta) < Math.Abs(changes[smallest].Delta))) smallest = i;
            if (smallest < 0) return changes;
            borders.RemoveAt(smallest + 1);
        }
    }

    /// <summary>Greedy splitting: always the split that lowers the squared error most, as long as that exceeds the penalty.</summary>
    private static List<int> Split(double[] values, int minSegment, double penalty)
    {
        var n = values.Length;
        var sum = new double[n + 1]; // gives the mean of any stretch in constant time
        for (var i = 0; i < n; i++) sum[i + 1] = sum[i] + values[i] - values[0];
        var borders = new List<int> { 0, n };
        while (borders.Count - 2 < MaxChanges)
        {
            var (bestGain, bestAt) = (penalty, -1);
            for (var s = 0; s + 1 < borders.Count; s++)
            {
                int from = borders[s], to = borders[s + 1];
                for (var at = from + minSegment; at <= to - minSegment; at++)
                {
                    double left = at - from, right = to - at;
                    var difference = (sum[at] - sum[from]) / left - (sum[to] - sum[at]) / right;
                    var gain = difference * difference * left * right / (left + right);
                    if (gain > bestGain) (bestGain, bestAt) = (gain, at);
                }
            }
            if (bestAt < 0) break;
            borders.Add(bestAt);
            borders.Sort();
        }
        return borders;
    }

    /// <summary>
    /// 3 ln(n) times the long-run variance of the noise around the current segments: sigma^2 (1 + r1) / (1 - r1), which is
    /// how much the mean of a stretch scatters when neighbouring cells are correlated.
    /// </summary>
    /// <remarks>
    /// Estimating sigma from first differences, the usual shortcut, fails here: differences of a correlated series are
    /// small, and the median filter makes them smaller still. In simulation it reported changes in 36 % of white and
    /// 100 % of AR(0.8) noise recordings without any; this estimate does so in 0 % and 1 %.
    /// </remarks>
    private static double Penalty(double[] values, List<int> borders)
    {
        var residual = (double[])values.Clone();
        for (var s = 0; s + 1 < borders.Count; s++)
        {
            var segment = residual.AsSpan(borders[s]..borders[s + 1]);
            var median = Robust.Median(segment);
            foreach (ref var v in segment) v -= median;
        }
        var slow = Robust.MovingMedian(residual, 31); // steps not found yet and slow wandering are not noise
        for (var i = 0; i < residual.Length; i++) residual[i] -= slow[i];
        var sigma = Robust.MadSigma(residual);
        var r1 = Math.Clamp(Autocorrelation.Compute(residual, 1)[1], 0, 0.95);
        return Math.Max(1e-12, 3 * Math.Log(values.Length) * sigma * sigma * (1 + r1) / (1 - r1));
    }
}
