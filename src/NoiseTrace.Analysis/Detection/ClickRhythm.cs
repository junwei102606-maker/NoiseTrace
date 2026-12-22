namespace NoiseTrace.Analysis.Detection;

/// <summary>A rhythm in single clicks.</summary>
/// <param name="PeriodSeconds">Time from one click to its next one.</param>
/// <param name="Share">Share of the clicks that have a partner exactly one period before or after them.</param>
/// <param name="ByChance">The share that clicks as frequent and as clustered as these reach without a rhythm.</param>
/// <param name="Count">Clicks looked at.</param>
public readonly record struct ClickRhythm(double PeriodSeconds, double Share, double ByChance, int Count)
{
    /// <summary>
    /// Slower than this nobody hears a rhythm but single events; faster ones run together and are found in the envelope
    /// (<see cref="RepetitionDetector"/>).
    /// </summary>
    private const double Shortest = 0.08, Longest = 2.5;
    private const int FewestClicks = 8;
    /// <summary>Distances that a rhythm does not favour: far from its multiples and simple fractions.</summary>
    private static readonly double[] Controls = [0.72, 0.81, 1.23, 1.38];
    private const double LeastShare = 0.6, LeastShareFast = 0.75, LeastSurplus = 0.35, LargestChance = 1e-4;

    public double RateHz => 1 / PeriodSeconds;

    /// <summary>
    /// Looks for a period at which clicks have partners. The envelope spectrum needs a steady clock over half a minute; a disk that knocks five times, pauses
    /// and starts again, a drip that slowly gets faster or a cable that misses a blade now and then has none, and still everybody hears the rhythm. Here every
    /// click only has to have a neighbour at the right distance. Null when random clicks would do as well.
    /// </summary>
    public static ClickRhythm? Find(IReadOnlyList<double> times)
    {
        ArgumentNullException.ThrowIfNull(times);
        if (times.Count < FewestClicks) return null;
        var t = times.Order().ToArray();
        var span = t[^1] - t[0];
        // Density where there are clicks, pauses left out: chance has to be judged at the pace of the clicks themselves.
        var active = 0.0;
        for (var i = 1; i < t.Length; i++) active += Math.Min(t[i] - t[i - 1], Longest);
        var density = (t.Length - 1) / Math.Max(active, 1e-3);

        ClickRhythm? best = null;
        var bestSurplus = 0.0;
        var tried = new List<double>();
        for (var step = 1; step <= 3; step++)
            for (var i = 0; i + step < t.Length; i++)
            {
                var period = t[i + step] - t[i];
                if (period is < Shortest or > Longest || span < 5 * period || tried.Exists(p => Math.Abs(p / period - 1) < 0.01)) continue;
                tried.Add(period);
                if (tried.Count > 400) return best;
                var (share, refined) = Partners(t, period);
                if (share < LeastShare) continue;
                // Clicks at random times would reach the first number. Clicks that come in clusters, like the seeks of a disk, find partners at any distance;
                // how often shows at distances that have nothing to do with this one.
                double[] elsewhere = [.. Controls.Select(f => Partners(t, f * period).Share).Order()];
                var chance = Math.Max(1 - Math.Exp(-4 * Tolerance(period) * density), (elsewhere[1] + elsewhere[2]) / 2);
                var surplus = share - chance;
                // The heads of a busy disk click so fast that any short distance occurs often.
                if (share < (period < 0.15 ? LeastShareFast : LeastShare) || surplus < LeastSurplus || surplus <= bestSurplus + 0.02) continue;
                // Neighbouring clicks share their partners, so only half of them count as evidence of their own.
                if (Tail(t.Length / 2, (int)Math.Round(share * t.Length / 2), chance) * tried.Count > LargestChance) continue;
                (best, bestSurplus) = (new ClickRhythm(refined, share, chance, t.Length), surplus);
            }
        return best;
    }

    /// <summary>Whether another click lies one period before or after this one. Times in ascending order.</summary>
    internal static bool HasPartner(double[] times, double time, double period) => Near(times, time + period, Tolerance(period)) >= 0 || Near(times, time - period, Tolerance(period)) >= 0;

    /// <summary>What still counts as "at the right time": a fingertip on a table is about this steady.</summary>
    private static double Tolerance(double period) => Math.Max(0.012, 0.06 * period);

    private static (double Share, double Period) Partners(double[] t, double period)
    {
        var tolerance = Tolerance(period);
        var with = 0;
        double sum = 0;
        var pairs = 0;
        for (var i = 0; i < t.Length; i++)
        {
            var (after, before) = (Near(t, t[i] + period, tolerance), Near(t, t[i] - period, tolerance));
            if (after >= 0) { sum += t[after] - t[i]; pairs++; }
            if (after >= 0 || before >= 0) with++;
        }
        return ((double)with / t.Length, pairs > 0 ? sum / pairs : period);
    }

    private static int Near(double[] t, double time, double tolerance)
    {
        var at = Array.BinarySearch(t, time);
        if (at < 0) at = ~at;
        var best = -1;
        for (var i = Math.Max(0, at - 1); i <= Math.Min(t.Length - 1, at + 1); i++)
            if (Math.Abs(t[i] - time) <= tolerance && (best < 0 || Math.Abs(t[i] - time) < Math.Abs(t[best] - time))) best = i;
        return best;
    }

    /// <summary>Probability of at least <paramref name="hits"/> successes (binomial).</summary>
    private static double Tail(int n, int hits, double p)
    {
        if (hits <= 0) return 1;
        if (p <= 0) return 0;
        double log = 0, sum = 0;
        for (var k = 0; k <= n; k++)
        {
            if (k > 0) log += Math.Log((n - k + 1.0) / k);
            if (k >= hits) sum += Math.Exp(log + k * Math.Log(p) + (n - k) * Math.Log(1 - p));
        }
        return Math.Min(1, sum);
    }
}
