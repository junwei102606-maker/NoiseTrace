namespace NoiseTrace.Statistics;

/// <summary>Difference in sound level between two conditions, with its uncertainty and grade.</summary>
public sealed record ConditionTestResult
{
    /// <summary>Level in B minus level in A, in dB. NaN when either condition has no usable segment.</summary>
    public double Delta { get; init; } = double.NaN;
    /// <summary>
    /// 95 % interval of <see cref="Delta"/>. Whether it also covers differences between repeats is told by
    /// <see cref="IntervalCoversRepeats"/>; if not, it only describes the noise within these very segments.
    /// </summary>
    public double IntervalLow { get; init; } = double.NaN;
    /// <inheritdoc cref="IntervalLow"/>
    public double IntervalHigh { get; init; } = double.NaN;
    /// <summary>The interval takes the scatter between repeats into account (at least two repeats of both conditions).</summary>
    public bool IntervalCoversRepeats { get; init; }

    /// <summary>Usable segments of A and B (at least 10 s of data each).</summary>
    public int RepeatsA { get; init; }
    /// <inheritdoc cref="RepeatsA"/>
    public int RepeatsB { get; init; }

    /// <summary>
    /// Whether B differed from A in the same direction at every change between the conditions, A to B and back. Null
    /// unless both conditions were repeated.
    /// </summary>
    public bool? ConsistentAcrossRepeats { get; init; }

    /// <summary>
    /// Cliff's delta on the seconds of neighbouring segments: +1 when every second of B is louder than every second of A,
    /// 0 when they mix evenly. Describes separation, not significance.
    /// </summary>
    public double EffectSize { get; init; } = double.NaN;

    /// <summary>
    /// Evidence that the conditions differ. One segment per condition is never above weak, however clear the difference:
    /// anything else that changed at that moment is an equally good explanation.
    /// </summary>
    public EvidenceLevel Level { get; init; } = EvidenceLevel.NotAssessable;
}

/// <summary>Compares the sound level recorded under two conditions (charger in or out, fan fixed or free).</summary>
public static class ConditionTest
{
    /// <summary>Fewest seconds of data that make a segment usable.</summary>
    public const int MinSegmentSeconds = 10;
    private const int Resamples = 1000;

    /// <summary>
    /// Floor for the degrees of freedom of the interval. Two repeats leave one, for which a strict t interval would be six
    /// times wider than any plausible scatter and hide changes everybody can hear. With the floor, the interval of a test
    /// with two repeats is somewhat optimistic when the level differs a lot between repeats (see README).
    /// </summary>
    private const int MinDegrees = 3;

    /// <summary>
    /// Compares segments recorded in the order A, B, A, B, ... The segment, not the second, is the unit of analysis.
    /// </summary>
    /// <remarks>
    /// Drift between repeats (the room getting louder, the PC warming up): with at least three usable segments a linear
    /// trend over the run order is estimated together with the difference, so a steady drift does not bias it. Irregular
    /// changes between repeats are not removed; they widen the interval. With one segment per condition, drift and
    /// difference cannot be told apart, which is why the level stays at weak or below. The same holds for two segments
    /// from different recordings, where the microphone position may have changed as well.
    /// </remarks>
    /// <param name="a">Reference segments in recorded order: 1 s medians in dB, NaN where missing.</param>
    /// <param name="b">Changed-condition segments in recorded order; b[i] was recorded after a[i].</param>
    /// <param name="seed">Same data and seed give the same result.</param>
    public static ConditionTestResult Compare(IReadOnlyList<double[]> a, IReadOnlyList<double[]> b, ulong seed = 1)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        var random = new SeededRandom(seed);
        var run = new List<Segment>();
        for (var i = 0; i < Math.Max(a.Count, b.Count); i++)
        {
            if (i < a.Count) Add(a[i], 2 * i, false);
            if (i < b.Count) Add(b[i], 2 * i + 1, true);
        }

        void Add(double[] seconds, int position, bool changed)
        {
            var valid = seconds.Where(v => !double.IsNaN(v)).ToArray();
            if (valid.Length >= MinSegmentSeconds) run.Add(Segment.From(valid, position, changed, random));
        }

        var repeatsB = run.Count(s => s.Changed);
        var result = new ConditionTestResult { RepeatsA = run.Count - repeatsB, RepeatsB = repeatsB };
        if (result.RepeatsA == 0 || result.RepeatsB == 0) return result;

        // Least squares with the terms condition, constant and (from three segments on) linear drift over the run order.
        // Each segment enters the estimated difference with one weight.
        var weights = ContrastWeights(run, withDrift: run.Count >= 3);
        double delta = 0, within = 0, withinSquared = 0, sumWeights = 0;
        for (var i = 0; i < run.Count; i++)
        {
            delta += weights[i] * run[i].Median;
            sumWeights += weights[i] * weights[i];
            var part = weights[i] * weights[i] * run[i].Error * run[i].Error;
            within += part;
            withinSquared += part * part / run[i].Degrees;
        }

        // The larger of two variances: noise within the segments, and scatter of the segments around the fitted model.
        var variance = within;
        var degrees = withinSquared > 0 ? within * within / withinSquared : 1;
        var freedom = run.Count - 3;
        var repeated = Math.Min(result.RepeatsA, result.RepeatsB) >= 2;
        if (repeated)
        {
            var between = ResidualVariance(run) * sumWeights;
            if (between > variance) (variance, degrees) = (between, Math.Max(MinDegrees, freedom));
        }
        var error = Math.Sqrt(variance);
        var half = Distributions.StudentTCritical(0.05, degrees) * error;
        var p = error > 0 ? Distributions.StudentTTwoSidedP(delta / error, degrees) : delta == 0 ? 1 : 0;

        var contrasts = new List<(double Delta, double Cliff)>();
        for (var i = 0; i + 1 < run.Count; i++)
        {
            if (run[i].Changed == run[i + 1].Changed) continue;
            var (reference, changed) = run[i].Changed ? (run[i + 1], run[i]) : (run[i], run[i + 1]);
            contrasts.Add((changed.Median - reference.Median, Statistics.EffectSize.CliffsDelta(reference.Seconds, changed.Seconds)));
        }
        var consistent = contrasts.All(c => Math.Sign(c.Delta) == Math.Sign(delta)) && delta != 0;

        return result with
        {
            Delta = delta,
            IntervalLow = delta - half,
            IntervalHigh = delta + half,
            IntervalCoversRepeats = repeated,
            ConsistentAcrossRepeats = repeated ? consistent : null,
            EffectSize = contrasts.Average(c => c.Cliff),
            Level = Grade(delta, half, p, repeated ? contrasts.Count : 1, consistent),
        };
    }

    /// <summary>Same floors as the before/after test: 1, 3 and 6 dB, with at least 1, 3 and 5 changes of condition.</summary>
    private static EvidenceLevel Grade(double delta, double half, double p, int changes, bool consistent)
    {
        var size = Math.Abs(delta);
        var lower = size - half;
        if (size >= 6 && lower >= 3 && p <= 0.01 && changes >= 5 && consistent) return EvidenceLevel.Strong;
        if (size >= 3 && lower >= 1 && changes >= 3 && consistent) return EvidenceLevel.Moderate;
        if (size >= 1 && lower > 0) return EvidenceLevel.Weak;
        return changes >= 5 && size + half < 1 ? EvidenceLevel.None : EvidenceLevel.Inconclusive;
    }

    private static double[] ContrastWeights(List<Segment> run, bool withDrift)
    {
        var condition = Centred(run.Select(s => s.Changed ? 1.0 : 0.0));
        if (withDrift)
        {
            var position = Centred(run.Select(s => (double)s.Position));
            var slope = condition.Zip(position, (c, q) => c * q).Sum() / position.Sum(q => q * q);
            for (var i = 0; i < condition.Length; i++) condition[i] -= slope * position[i];
        }
        var norm = condition.Sum(c => c * c);
        return [.. condition.Select(c => c / norm)];
    }

    /// <summary>Variance of the segment medians around constant + condition + linear drift, with n - 3 degrees of freedom.</summary>
    private static double ResidualVariance(List<Segment> run)
    {
        double[] y = [.. run.Select(s => s.Median)];
        var left = Regression.Residuals(y, [.. run.Select(s => s.Changed ? 1.0 : 0.0)], [.. run.Select(s => (double)s.Position)]);
        return left.Sum(v => v * v) / (run.Count - 3);
    }

    private static double[] Centred(IEnumerable<double> values)
    {
        var array = values.ToArray();
        var mean = array.Average();
        return [.. array.Select(v => v - mean)];
    }

    /// <summary>One segment reduced to its median, with the standard error of that median.</summary>
    private sealed record Segment(double[] Seconds, int Position, bool Changed, double Median, double Error, double Degrees)
    {
        public static Segment From(double[] seconds, int position, bool changed, SeededRandom random)
        {
            var n = seconds.Length;
            var tau = Autocorrelation.IntegratedTime(Autocorrelation.Compute(seconds, n / 3), n);
            var block = (int)Math.Clamp(Math.Round(2 * tau), 5, Math.Max(5, n / 5));
            var blocks = (double)n / block;
            var draws = new double[Resamples];
            var resample = new double[(n + block - 1) / block * block];
            for (var r = 0; r < Resamples; r++)
            {
                for (var at = 0; at < resample.Length; at += block)
                {
                    var start = random.NextInt(n);
                    for (var i = 0; i < block; i++) resample[at + i] = seconds[(start + i) % n];
                }
                draws[r] = Robust.MedianInPlace(resample.AsSpan(0, n));
            }
            var mean = draws.Average();
            var variance = draws.Sum(d => (d - mean) * (d - mean)) / (Resamples - 1);
            // With few blocks a resample varies less than a new recording would.
            variance *= blocks / (blocks - 1);
            // Short segments hide how slowly the level wanders, and the blocks miss it too. Cross-check with the formula for
            // a first-order autoregressive series, using the lag-1 correlation corrected for its known small-sample bias.
            var lag1 = Autocorrelation.Compute(seconds, 1)[1];
            var phi = Math.Clamp(lag1 + (1 + 4 * lag1) / n, 0, 0.97);
            var independent = Math.Max(2, n * (1 - phi) / (1 + phi));
            var sigma = Robust.MadSigma(seconds);
            var modelled = 1.2 * sigma * sigma / (independent - 1); // 1.2: a median scatters a little more than a mean
            return modelled > variance
                ? new Segment(seconds, position, changed, Robust.Median(seconds), Math.Sqrt(modelled), Math.Max(MinDegrees, independent - 1))
                : new Segment(seconds, position, changed, Robust.Median(seconds), Math.Sqrt(variance), Math.Max(MinDegrees, blocks - 1));
        }
    }
}
