namespace NoiseTrace.Statistics;

/// <summary>Settings of <see cref="AssociationTest"/>. The defaults are the calibrated procedure.</summary>
public sealed record AssociationOptions
{
    /// <summary>
    /// Largest lag scanned in either direction, in cells. Choose it by physics (5 for electrical quantities, 15 for fans,
    /// 30 for temperatures). Short recordings reduce it further so that enough surrogates remain.
    /// </summary>
    public int MaxLag { get; init; } = 5;

    /// <summary>Window of the drift removal, in cells. Relationships slower than this cannot be tested in one recording.</summary>
    public int DriftWindow { get; init; } = 121;

    public int BootstrapResamples { get; init; } = 1000;

    public ulong Seed { get; init; } = 1;
}

/// <summary>Every number of the continuous (correlation) test for one sensor and one sound feature.</summary>
public sealed record AssociationTestResult
{
    /// <summary>
    /// False when no correlation exists: a side does not change at all once slow drift is removed. All statistics are then
    /// NaN, and only the event test can say something about the pair.
    /// </summary>
    public bool Computed { get; init; }

    /// <summary>Cells in which both series hold data.</summary>
    public int SampleCount { get; init; }

    /// <summary>Correlations at lag 0 with slow drift still in the data. Description only: they are not evidence.</summary>
    public double RawPearson { get; init; } = double.NaN;
    /// <inheritdoc cref="RawPearson"/>
    public double RawSpearman { get; init; } = double.NaN;

    /// <summary>Rank correlation at lag 0 after removing slow drift.</summary>
    public double Spearman { get; init; } = double.NaN;

    /// <summary>Rank correlation at the lag where it is strongest; the test statistic is its absolute value.</summary>
    public double PeakSpearman { get; init; } = double.NaN;
    /// <summary>That lag in cells; positive = the sound follows the sensor.</summary>
    public int Lag { get; init; }
    /// <summary>The lags scanned were -MaxLag..+MaxLag.</summary>
    public int MaxLag { get; init; }
    /// <summary>95 % block-bootstrap interval of <see cref="PeakSpearman"/> at the observed lag.</summary>
    public double IntervalLow { get; init; } = double.NaN;
    /// <inheritdoc cref="IntervalLow"/>
    public double IntervalHigh { get; init; } = double.NaN;
    /// <summary>Block length used for the interval, in cells.</summary>
    public int BlockLength { get; init; }

    /// <summary>95 % block-bootstrap interval of the lag; only computed when the correlation reaches 0.3.</summary>
    public double LagLow { get; init; } = double.NaN;
    /// <inheritdoc cref="LagLow"/>
    public double LagHigh { get; init; } = double.NaN;
    /// <summary>The lag interval is narrower than 5 cells and the peak lies inside the scanned range. If false, say "timing unresolved".</summary>
    public bool LagResolved { get; init; }

    /// <summary>
    /// p-value from circular shifts (null A): how often the sensor series, moved to a different time, matches the sound at
    /// least as well. Never below 1 / (SurrogateCount + 1). Not a fault probability.
    /// </summary>
    public double CircularPValue { get; init; } = double.NaN;
    /// <summary>Number of non-overlapping lag windows used as surrogates.</summary>
    public int SurrogateCount { get; init; }
    /// <summary>Shifts closer than this to the true alignment were not used as surrogates, in cells.</summary>
    public int MinShift { get; init; }
    /// <summary>Largest statistic among the surrogates.</summary>
    public double SurrogateMax { get; init; } = double.NaN;
    /// <summary>Distance of the observed statistic from the surrogate mean in surrogate standard deviations.</summary>
    public double SurrogateMargin { get; init; } = double.NaN;

    /// <summary>Number of independent pairs the autocorrelated series are worth.</summary>
    public double EffectiveSampleCount { get; init; } = double.NaN;
    /// <summary>How many independent looks the scan over the lags amounts to, between 1 and 2 * MaxLag + 1.</summary>
    public double IndependentLooks { get; init; } = double.NaN;
    /// <summary>p-value from the effective sample size (null B, t-test), already multiplied by <see cref="IndependentLooks"/>.</summary>
    public double EffectiveSamplePValue { get; init; } = double.NaN;

    /// <summary>Robust slope after drift removal at the observed lag: feature units per sensor unit. Description only.</summary>
    public double Slope { get; init; } = double.NaN;
}

/// <summary>
/// Tests whether a sensor and a sound feature move together, allowing for autocorrelation, slow drift and an unknown lag.
/// </summary>
/// <remarks>
/// Both series lie on the same grid with NaN where data is missing. Drift slower than the window is removed, then the
/// largest |Spearman correlation| over the lag range is compared with two independent null models that must both agree:
/// circular shifts of one series against the other, and a t-test with an effective sample size.
/// </remarks>
public static class AssociationTest
{
    /// <summary>Fewest surrogates with which p = 0.05 can be reached.</summary>
    internal const int MinSurrogates = 19;
    private const int MaxSurrogates = 400;
    private const int LagResamples = 400;

    public static AssociationTestResult Run(ReadOnlySpan<double> sensor, ReadOnlySpan<double> feature, AssociationOptions? options = null)
    {
        if (sensor.Length != feature.Length) throw new ArgumentException("Series must have the same length.", nameof(feature));
        options ??= new AssociationOptions();
        return Run(new PreparedSeries(sensor.ToArray(), options.DriftWindow), new PreparedSeries(feature.ToArray(), options.DriftWindow), options);
    }

    internal static AssociationTestResult Run(PreparedSeries sensor, PreparedSeries feature, AssociationOptions options)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(options.MaxLag);
        ArgumentOutOfRangeException.ThrowIfLessThan(options.BootstrapResamples, 100);
        var n = sensor.Raw.Length;
        var pairs = 0;
        for (var i = 0; i < n; i++)
            if (!double.IsNaN(sensor.Detrended[i]) && !double.IsNaN(feature.Detrended[i])) pairs++;
        var result = new AssociationTestResult
        {
            SampleCount = pairs,
            RawPearson = Correlation.Pearson(sensor.Raw, feature.Raw),
            RawSpearman = Correlation.Spearman(sensor.Raw, feature.Raw),
        };
        if (pairs < 20 || sensor.Ranked.Constant || feature.Ranked.Constant) return result;

        var tau = Math.Max(sensor.IntegratedTime, feature.IntegratedTime);
        var (maxLag, minShift, surrogates, spacing) = PlanSurrogates(n, options.MaxLag, tau);
        var minPairs = (int)Math.Ceiling(0.7 * pairs);

        var (observed, peak, lag) = Peak(sensor.Ranked, feature.Ranked, 0, maxLag, minPairs);
        if (double.IsNaN(observed)) return result;

        int reached = 0, used = 0;
        double sum = 0, sumSquares = 0, largest = double.NaN;
        for (var j = 0; j < surrogates; j++)
        {
            var (statistic, _, _) = Peak(sensor.Ranked, feature.Ranked, minShift + j * spacing, maxLag, minPairs);
            if (double.IsNaN(statistic)) continue;
            used++;
            if (statistic >= observed) reached++;
            if (!(statistic <= largest)) largest = statistic;
            sum += statistic;
            sumSquares += statistic * statistic;
        }
        var mean = sum / used;
        var deviation = used > 1 ? Math.Sqrt(Math.Max(0, sumSquares - used * mean * mean) / (used - 1)) : double.NaN;

        var effective = Autocorrelation.EffectiveSampleSize(sensor.Autocorrelation, feature.Autocorrelation, pairs);
        // Neighbouring lags of slow series say the same thing twice: count how many independent looks the scan really was.
        var looks = Math.Min(2 * maxLag + 1, 1 + maxLag / Math.Min(sensor.IntegratedTime, feature.IntegratedTime));
        var strength = effective > 3 ? observed * Math.Sqrt((effective - 2) / Math.Max(1e-12, 1 - observed * observed)) : 0;

        var block = (int)Math.Clamp(Math.Round(2 * tau), 5, Math.Max(5, n / 10));
        var random = new SeededRandom(options.Seed);
        var (low, high) = CorrelationInterval(sensor.Ranked, feature.Ranked, lag, block, options.BootstrapResamples, random);
        double lagLow = double.NaN, lagHigh = double.NaN;
        if (observed >= 0.3 && maxLag > 0)
            (lagLow, lagHigh) = LagInterval(sensor.Ranked, feature.Ranked, maxLag, block, random);

        return result with
        {
            Computed = true,
            Spearman = RankedSeries.AtShift(sensor.Ranked, feature.Ranked, 0, minPairs),
            PeakSpearman = peak,
            Lag = lag,
            MaxLag = maxLag,
            IntervalLow = low,
            IntervalHigh = high,
            BlockLength = block,
            LagLow = lagLow,
            LagHigh = lagHigh,
            LagResolved = lagHigh - lagLow < 5 && Math.Abs(lag) < maxLag,
            CircularPValue = used > 0 ? (1.0 + reached) / (1 + used) : double.NaN,
            SurrogateCount = used,
            MinShift = minShift,
            SurrogateMax = largest,
            SurrogateMargin = deviation > 0 ? (observed - mean) / deviation : double.NaN,
            EffectiveSampleCount = effective,
            IndependentLooks = looks,
            EffectiveSamplePValue = effective > 3 ? Math.Min(1, looks * Distributions.StudentTTwoSidedP(strength, effective - 2)) : 1,
            Slope = SlopeAtLag(sensor.Detrended, feature.Detrended, lag),
        };
    }

    /// <summary>
    /// Lag range and surrogate shifts. A surrogate is the same scan over 2 L + 1 lags at another place, so centres must be
    /// at least 2 L + 1 apart: overlapping scans share their maximum, which would make the test reject far too often.
    /// The lag range shrinks until at least 19 surrogates fit.
    /// </summary>
    internal static (int MaxLag, int MinShift, int Count, int Spacing) PlanSurrogates(int cells, int wantedLag, double tau)
    {
        var plan = (MaxLag: 0, MinShift: 0, Count: 0, Spacing: 1);
        for (var lag = Math.Min(wantedLag, cells / 10); lag >= 0; lag--)
        {
            // Stay clear of the true alignment: 3 lag ranges, 3 correlation times, and 60 s where the length permits.
            var minShift = (int)Math.Max(Math.Max(3 * lag, Math.Min(60, cells / 8)), Math.Min(Math.Ceiling(3 * tau), cells / 4));
            var span = cells - 2 * minShift;
            if (span < 0) continue;
            var spacing = 2 * lag + 1;
            var count = span / spacing + 1;
            if (count > MaxSurrogates)
            {
                spacing = span / (MaxSurrogates - 1);
                count = MaxSurrogates;
            }
            plan = (lag, minShift, count, spacing);
            if (count >= MinSurrogates) break;
        }
        return plan;
    }

    private static (double Statistic, double Signed, int Lag) Peak(RankedSeries sensor, RankedSeries feature, int centre, int maxLag, int minPairs)
    {
        double best = double.NaN, signed = double.NaN;
        var at = 0;
        // From the centre outwards, so that equal values resolve to the smallest lag.
        for (var i = 0; i <= 2 * maxLag; i++)
        {
            var lag = i % 2 == 0 ? i / 2 : -(i + 1) / 2;
            var r = RankedSeries.AtShift(sensor, feature, centre + lag, minPairs);
            if (double.IsNaN(r) || Math.Abs(r) <= best) continue;
            best = Math.Abs(r);
            signed = r;
            at = lag;
        }
        return (best, signed, at);
    }

    /// <summary>
    /// Percentile interval from a paired circular block bootstrap. Ranks are kept from the full series; every resample
    /// recomputes their means and variances, which avoids re-ranking and costs a few additions per block.
    /// </summary>
    private static (double Low, double High) CorrelationInterval(RankedSeries sensor, RankedSeries feature, int lag, int block, int resamples, SeededRandom random)
    {
        var n = sensor.Length;
        var prefix = RankedSeries.PrefixSums(sensor, feature, lag);
        var blocks = (n + block - 1) / block;
        var draws = new double[resamples];
        for (var r = 0; r < resamples; r++)
        {
            var sums = default(RankedSeries.PairSums);
            for (var b = 0; b < blocks; b++)
            {
                var start = random.NextInt(n);
                sums = sums.Plus(prefix[start + block].Minus(prefix[start]));
            }
            draws[r] = sums.Correlation;
        }
        var sorted = Robust.SortedValid(draws);
        return (Robust.PercentileOfSorted(sorted, 2.5), Robust.PercentileOfSorted(sorted, 97.5));
    }

    private static (double Low, double High) LagInterval(RankedSeries sensor, RankedSeries feature, int maxLag, int block, SeededRandom random)
    {
        var n = sensor.Length;
        var blocks = (n + block - 1) / block;
        var starts = new int[LagResamples * blocks];
        for (var i = 0; i < starts.Length; i++) starts[i] = random.NextInt(n);
        var best = new double[LagResamples];
        var lags = new double[LagResamples];
        for (var i = 0; i <= 2 * maxLag; i++)
        {
            var lag = i % 2 == 0 ? i / 2 : -(i + 1) / 2;
            var prefix = RankedSeries.PrefixSums(sensor, feature, lag);
            for (var r = 0; r < LagResamples; r++)
            {
                var sums = default(RankedSeries.PairSums);
                for (var b = 0; b < blocks; b++)
                {
                    var start = starts[r * blocks + b];
                    sums = sums.Plus(prefix[start + block].Minus(prefix[start]));
                }
                var c = Math.Abs(sums.Correlation);
                if (!(c > best[r])) continue;
                best[r] = c;
                lags[r] = lag;
            }
        }
        return (Robust.Percentile(lags, 2.5), Robust.Percentile(lags, 97.5));
    }

    /// <summary>Rank correlation at one lag within each of several equal sections of the recording; NaN where it is undefined.</summary>
    internal static double[] Sections(PreparedSeries sensor, PreparedSeries feature, int lag, int sections)
    {
        var n = sensor.Raw.Length;
        var prefix = RankedSeries.PrefixSums(sensor.Ranked, feature.Ranked, lag);
        var result = new double[sections];
        for (var s = 0; s < sections; s++)
            result[s] = prefix[(s + 1) * n / sections].Minus(prefix[s * n / sections]).Correlation;
        return result;
    }

    private static double SlopeAtLag(double[] sensor, double[] feature, int lag)
    {
        var from = Math.Max(0, -lag);
        var length = sensor.Length - Math.Abs(lag);
        return length < 10 ? double.NaN : TheilSen.Slope(sensor.AsSpan(from, length), feature.AsSpan(from + lag, length));
    }
}

/// <summary>A grid series with everything the tests derive from it, so that a family of pairs computes it only once.</summary>
internal sealed class PreparedSeries
{
    private readonly Dictionary<int, double[]> _windowMedians = [];
    private readonly Dictionary<(int Guard, int Window), double> _usualChanges = [];

    public PreparedSeries(double[] raw, int driftWindow)
    {
        Raw = raw;
        // A short recording cannot spare two minutes; a quarter of it keeps some slow variation testable.
        DriftWindow = Math.Max(5, Math.Min(driftWindow, raw.Length / 4) | 1);
        Detrended = Robust.RemoveDrift(raw, DriftWindow);
        Ranked = new RankedSeries(Detrended);
        Autocorrelation = Ranked.Autocorrelation(Math.Min(driftWindow, raw.Length / 5));
        IntegratedTime = Statistics.Autocorrelation.IntegratedTime(Autocorrelation, Ranked.ValidCount);
    }

    public double[] Raw { get; }
    public int DriftWindow { get; }
    /// <summary>The series without drift slower than the window.</summary>
    public double[] Detrended { get; }
    public RankedSeries Ranked { get; }
    public double[] Autocorrelation { get; }
    public double IntegratedTime { get; }

    /// <summary>
    /// Median of the raw values in cells [i, i + window), for every i; NaN where the window leaves the recording or where
    /// fewer than half of its cells hold data.
    /// </summary>
    public double[] WindowMedians(int window)
    {
        if (_windowMedians.TryGetValue(window, out var medians)) return medians;
        medians = new double[Raw.Length];
        Array.Fill(medians, double.NaN);
        var sorted = new Robust.SortedWindow(window);
        for (var i = 0; i < Raw.Length; i++)
        {
            sorted.Add(Raw[i]);
            if (i >= window) sorted.Remove(Raw[i - window]);
            if (i >= window - 1 && sorted.Count >= 3 && 2 * sorted.Count >= window) medians[i - window + 1] = sorted.Median;
        }        return _windowMedians[window] = medians;
    }

    /// <summary>
    /// Change between two neighbouring stretches (see <see cref="EventTest.ChangeAt"/>) at a typical moment of the
    /// recording: what steady drift contributes to every comparison. Steps up and down leave the median untouched.
    /// </summary>
    public double UsualChange(int guard, int window)
    {
        if (_usualChanges.TryGetValue((guard, window), out var usual)) return usual;
        var medians = WindowMedians(window);
        var changes = new double[Raw.Length];
        for (var i = 0; i < changes.Length; i++) changes[i] = EventTest.ChangeAt(medians, i, guard, window);
        return _usualChanges[(guard, window)] = Robust.Median(changes);
    }
}
