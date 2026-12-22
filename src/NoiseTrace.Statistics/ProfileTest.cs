namespace NoiseTrace.Statistics;

/// <summary>Typical sound level while the sensor was in one part of its range.</summary>
public readonly record struct ProfileBin(double SensorValue, double FeatureLevel, int Cells);

/// <summary>Every number of the binned profile test.</summary>
public sealed record ProfileTestResult
{
    /// <summary>Bins with equal numbers of cells, in order of the sensor value (medians of both series).</summary>
    public IReadOnlyList<ProfileBin> Bins { get; init; } = [];
    /// <summary>Share of the rank variance of the sound that the bins explain (correlation ratio), 0..1.</summary>
    public double EtaSquared { get; init; } = double.NaN;
    /// <summary>p-value from circular shifts of the sound against the sensor. Not a fault probability.</summary>
    public double PValue { get; init; } = double.NaN;
    public int Shifts { get; init; }
    /// <summary>Sensor value of the loudest bin.</summary>
    public double PeakSensorValue { get; init; } = double.NaN;
    /// <summary>How far the loudest bin rises above the louder end of the range; 0 when the loudest bin is an end.</summary>
    public double PeakRise { get; init; }
}

/// <summary>
/// Finds relationships that a correlation cannot see because the sound does not rise steadily with the sensor, typically
/// a case resonance that only speaks at one fan speed.
/// </summary>
public static class ProfileTest
{
    private const int MaxShifts = 400;

    public static ProfileTestResult Run(ReadOnlySpan<double> sensor, ReadOnlySpan<double> feature)
    {
        if (sensor.Length != feature.Length) throw new ArgumentException("Series must have the same length.", nameof(feature));
        return Run(sensor.ToArray(), new PreparedSeries(feature.ToArray(), 121));
    }

    internal static ProfileTestResult Run(double[] sensor, PreparedSeries feature)
    {
        var n = sensor.Length;
        var sorted = Robust.SortedValid(sensor);
        var wanted = Math.Clamp(sorted.Length / 20, 6, 10);
        // Upper bin edges at quantiles; equal edges (a sensor with few distinct values) merge.
        var edges = new List<double>();
        for (var b = 1; b < wanted; b++)
        {
            var edge = Robust.PercentileOfSorted(sorted, 100.0 * b / wanted);
            if (sorted.Length > 0 && edge < sorted[^1] && (edges.Count == 0 || edge > edges[^1])) edges.Add(edge);
        }
        if (edges.Count < 3) return new ProfileTestResult();
        var bin = new int[n];
        for (var i = 0; i < n; i++)
        {
            bin[i] = -1;
            if (double.IsNaN(sensor[i])) continue;
            bin[i] = 0;
            while (bin[i] < edges.Count && sensor[i] > edges[bin[i]]) bin[i]++;
        }

        var ranks = Correlation.MidRanks(feature.Detrended);
        var observed = EtaSquared(bin, ranks, 0, edges.Count + 1);
        if (double.IsNaN(observed)) return new ProfileTestResult();
        var minShift = Math.Min(60, n / 8);
        var step = Math.Max(1, (n - 2 * minShift) / MaxShifts);
        int reached = 0, shifts = 0;
        for (var s = minShift; s <= n - minShift; s += step)
        {
            var eta = EtaSquared(bin, ranks, s, edges.Count + 1);
            if (double.IsNaN(eta)) continue;
            shifts++;
            if (eta >= observed) reached++;
        }

        var bins = new List<ProfileBin>();
        for (var b = 0; b <= edges.Count; b++)
        {
            var inBin = Enumerable.Range(0, n).Where(i => bin[i] == b && !double.IsNaN(feature.Raw[i])).ToArray();
            if (inBin.Length == 0) continue;
            bins.Add(new ProfileBin(Robust.Median(inBin.Select(i => sensor[i]).ToArray()),
                Robust.Median(inBin.Select(i => feature.Raw[i]).ToArray()), inBin.Length));
        }
        var peak = bins.MaxBy(b => b.FeatureLevel);
        return new ProfileTestResult
        {
            Bins = bins,
            EtaSquared = observed,
            PValue = (1.0 + reached) / (1 + shifts),
            Shifts = shifts,
            PeakSensorValue = peak.SensorValue,
            PeakRise = peak.FeatureLevel - Math.Max(bins[0].FeatureLevel, bins[^1].FeatureLevel),
        };
    }

    /// <summary>Between-bin share of the sum of squares, with the feature moved by <paramref name="shift"/> cells.</summary>
    private static double EtaSquared(int[] bin, double[] values, int shift, int bins)
    {
        Span<double> sum = stackalloc double[bins];
        Span<int> count = stackalloc int[bins];
        sum.Clear();
        count.Clear();
        double total = 0, squares = 0;
        var n = 0;
        for (var i = 0; i < bin.Length; i++)
        {
            var j = i + shift;
            if (j >= bin.Length) j -= bin.Length;
            if (bin[i] < 0 || double.IsNaN(values[j])) continue;
            sum[bin[i]] += values[j];
            count[bin[i]]++;
            total += values[j];
            squares += values[j] * values[j];
            n++;
        }
        if (n < 20) return double.NaN;
        var all = squares - total * total / n;
        if (!(all > 0)) return double.NaN;
        double between = -total * total / n;
        for (var b = 0; b < bins; b++)
            if (count[b] > 0) between += sum[b] * sum[b] / count[b];
        return Math.Clamp(between / all, 0, 1);
    }
}
