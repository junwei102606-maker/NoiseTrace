using NoiseTrace.Analysis.Common;
using NoiseTrace.Core;
using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Signal;

namespace NoiseTrace.Analysis.Detection;

/// <summary>A lasting change of level in many frequency bands at once, such as a fan speeding up.</summary>
public sealed record BroadbandChange
{
    /// <summary>When half of the change had happened, seconds.</summary>
    public required double Time { get; init; }
    /// <summary>A quarter and three quarters of the change had happened at these times (resolution 0.5 s).</summary>
    public double TransitionStart { get; init; }
    public double TransitionEnd { get; init; }
    /// <summary>True when the change took several seconds (found only with the long comparison window).</summary>
    public bool Gradual { get; init; }
    /// <summary>Median change of the affected bands, dB; negative when it became quieter.</summary>
    public double DeltaDb { get; init; }
    /// <summary>Change of the total level of all usable bands, dB.</summary>
    public double OverallDeltaDb { get; init; }
    /// <summary>Share of the usable bands that changed in this direction, 0 to 1.</summary>
    public double AffectedShare { get; init; }
    /// <summary>Edges of the lowest and the highest affected band, Hz.</summary>
    public double LowHz { get; init; }
    public double HighHz { get; init; }
    /// <summary>How long the new level lasted: until half of the change was undone or the recording ended.</summary>
    public double SustainedSeconds { get; init; }
    /// <summary>Median band levels before and after, dBFS, aligned with <see cref="AnalysisConfig.Bands"/>. NaN = no data.</summary>
    public float[] BeforeDb { get; init; } = [];
    public float[] AfterDb { get; init; } = [];
    /// <summary>Which bands count as changed, aligned with <see cref="AnalysisConfig.Bands"/>.</summary>
    public bool[] Affected { get; init; } = [];
    /// <summary>Tone tracks that began or ended within 1.5 s of the transition. When there are any, part of the change may be tonal.</summary>
    public IReadOnlyList<int> ToneTracksStarted { get; init; } = [];
    public IReadOnlyList<int> ToneTracksEnded { get; init; } = [];
}

/// <summary>Parameters of the broadband change detector.</summary>
public sealed record BroadbandChangeOptions
{
    /// <summary>Smallest change per band, dB. Origin: research sections 3.9 and 6.</summary>
    public double MinDeltaDb { get; init; } = 3;
    /// <summary>Smallest share of bands that must change together. Origin: research sections 3.9 and 6.</summary>
    public double MinBandShare { get; init; } = 1 / 3.0;
    /// <summary>Shortest duration of the new level, seconds. Origin: research sections 3.9 and 6.</summary>
    public double MinSustainedSeconds { get; init; } = 2;
    /// <summary>Length of the stretches compared before and after a moment, seconds.</summary>
    public double CompareSeconds { get; init; } = 2;
    /// <summary>The same for gradual changes: finds slopes from about 0.4 dB/s.</summary>
    public double GradualCompareSeconds { get; init; } = 8;
    /// <summary>A band must also change by this many standard deviations of its own fluctuation (narrow low bands fluctuate by several dB).</summary>
    public double MinSigmas { get; init; } = 3.5;
}

/// <summary>
/// Finds sustained level changes across many third-octave bands by comparing the medians of the time before and after
/// every half second. Medians make it insensitive to clicks and short events.
/// </summary>
public static class BroadbandChangeDetector
{
    private const double BlockSeconds = 0.5;
    private const double MinUsableDb = -140;

    /// <param name="features">Recorded feature frames.</param>
    /// <param name="tracks">Tone tracks, to name those that start or end with a change; optional.</param>
    /// <param name="options">Thresholds.</param>
    public static IReadOnlyList<BroadbandChange> Detect(FeatureSeries features, IReadOnlyList<ToneTrack>? tracks = null, BroadbandChangeOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(features);
        options ??= new BroadbandChangeOptions();
        var bandCount = Math.Min(features.Config.Bands.Count, features.BandDb.Length);
        if (features.Count < 2 || bandCount == 0) return [];
        var start = features.Time[0];
        var blocks = (int)((features.Time[^1] - start) / BlockSeconds);
        var shortWindow = Math.Max(2, (int)Math.Round(options.CompareSeconds / BlockSeconds));
        if (blocks < 2 * shortWindow) return [];

        var levels = Blocks(features, bandCount, start, blocks);
        var threshold = new double[bandCount];
        var usable = 0;
        for (var b = 0; b < bandCount; b++)
        {
            threshold[b] = Threshold(levels[b], options);
            if (!double.IsNaN(threshold[b])) usable++;
        }

        if (usable < 3) return [];
        var context = new Context(levels, threshold, usable, start, options);
        var changes = Scan(context, shortWindow, gradual: false);
        var longWindow = (int)Math.Round(options.GradualCompareSeconds / BlockSeconds);
        if (blocks >= 2 * longWindow)
        {
            foreach (var slow in Scan(context, longWindow, gradual: true))
                if (!changes.Exists(c => c.Time > slow.TransitionStart - options.GradualCompareSeconds && c.Time < slow.TransitionEnd + options.GradualCompareSeconds))
                    changes.Add(slow);
        }

        return [.. changes.OrderBy(c => c.Time).Select(c => Complete(c, features.Config, tracks))];
    }

    private sealed record Context(double[][] Levels, double[] Threshold, int Usable, double Start, BroadbandChangeOptions Options)
    {
        public int Blocks => Levels[0].Length;
    }

    /// <summary>Mean band power per half second, in dB; NaN where frames are missing.</summary>
    private static double[][] Blocks(FeatureSeries features, int bandCount, double start, int blocks)
    {
        var sum = new double[blocks];
        var count = new int[blocks];
        var levels = new double[bandCount][];
        for (var b = 0; b < bandCount; b++)
        {
            Array.Clear(sum);
            Array.Clear(count);
            var values = features.BandDb[b];
            for (var i = 0; i < Math.Min(features.Count, values.Length); i++)
            {
                var block = (int)((features.Time[i] - start) / BlockSeconds);
                if (block < 0 || block >= blocks || !float.IsFinite(values[i])) continue;
                sum[block] += Db.ToPower(values[i]);
                count[block]++;
            }

            levels[b] = new double[blocks];
            for (var k = 0; k < blocks; k++) levels[b][k] = count[k] > 0 ? Db.FromPower(sum[k] / count[k]) : double.NaN;
        }

        return levels;
    }

    /// <summary>Required change of one band; NaN when the band carries no signal.</summary>
    private static double Threshold(double[] levels, BroadbandChangeOptions options)
    {
        var valid = Array.FindAll(levels, double.IsFinite);
        if (valid.Length < 4 || RobustStats.Median(valid) < MinUsableDb) return double.NaN;
        var steps = new double[valid.Length - 1];
        for (var i = 0; i < steps.Length; i++) steps[i] = valid[i + 1] - valid[i];
        // Scatter of one block from the steps between neighbours; the difference of two medians of four has 0.85 of it.
        var sigma = RobustStats.MadToSigma * RobustStats.Mad(steps, 0) / Math.Sqrt(2);
        return Math.Max(options.MinDeltaDb, options.MinSigmas * 0.85 * sigma);
    }

    private static List<BroadbandChange> Scan(Context c, int window, bool gradual)
    {
        var sign = new int[c.Blocks + 1];
        for (var k = window; k <= c.Blocks - window; k++)
        {
            int up = 0, down = 0;
            for (var b = 0; b < c.Levels.Length; b++)
            {
                if (double.IsNaN(c.Threshold[b])) continue;
                var delta = Median(c.Levels[b], k, k + window) - Median(c.Levels[b], k - window, k);
                if (delta >= c.Threshold[b]) up++;
                else if (delta <= -c.Threshold[b]) down++;
            }

            var needed = c.Options.MinBandShare * c.Usable;
            sign[k] = up >= needed && up >= down ? 1 : down >= needed ? -1 : 0;
        }

        var result = new List<BroadbandChange>();
        for (var k = window; k <= c.Blocks - window;)
        {
            if (sign[k] == 0)
            {
                k++;
                continue;
            }

            var end = k;
            while (end + 1 <= c.Blocks - window && sign[end + 1] == sign[k]) end++;
            if (Measure(c, k, end, window, sign[k], gradual) is { } change) result.Add(change);
            k = end + 1;
        }

        return result;
    }

    private static BroadbandChange? Measure(Context c, int first, int last, int window, int sign, bool gradual)
    {
        var bands = c.Levels.Length;
        var before = new float[bands];
        var after = new float[bands];
        var affected = new bool[bands];
        var deltas = new List<double>();
        double powerBefore = 0, powerAfter = 0;
        for (var b = 0; b < bands; b++)
        {
            var low = Median(c.Levels[b], first - window, first);
            var high = Median(c.Levels[b], last, last + window);
            (before[b], after[b]) = ((float)low, (float)high);
            if (double.IsNaN(c.Threshold[b]) || double.IsNaN(low) || double.IsNaN(high)) continue;
            powerBefore += Db.ToPower(low);
            powerAfter += Db.ToPower(high);
            if (sign * (high - low) < c.Threshold[b]) continue;
            affected[b] = true;
            deltas.Add(high - low);
        }

        if (deltas.Count < c.Options.MinBandShare * c.Usable || !(powerBefore > 0)) return null;

        // Progress of the change (0 before, 1 after) in the affected bands, block by block.
        var progress = new double[c.Blocks];
        for (var k = 0; k < progress.Length; k++)
        {
            var values = new List<double>();
            for (var b = 0; b < bands; b++)
                if (affected[b] && !double.IsNaN(c.Levels[b][k])) values.Add((c.Levels[b][k] - before[b]) / (after[b] - before[b]));
            progress[k] = values.Count > 0 ? RobustStats.Median([.. values]) : double.NaN;
        }

        var from = Math.Max(0, first - window);
        var quarter = Crossing(0.25, from);
        var half = Crossing(0.5, quarter);
        var threeQuarters = Crossing(0.75, half);
        var until = threeQuarters;
        // Two blocks in a row below half end the new state; a single one is a fluctuation.
        while (until < progress.Length && !(progress[until] < 0.5 && (until + 1 >= progress.Length || progress[until + 1] < 0.5))) until++;
        var sustained = (until - threeQuarters) * BlockSeconds;
        if (sustained < c.Options.MinSustainedSeconds) return null;

        return new BroadbandChange
        {
            Time = c.Start + half * BlockSeconds,
            TransitionStart = c.Start + quarter * BlockSeconds,
            TransitionEnd = c.Start + threeQuarters * BlockSeconds,
            Gradual = gradual,
            DeltaDb = RobustStats.Median([.. deltas]),
            OverallDeltaDb = 10 * Math.Log10(powerAfter / powerBefore),
            AffectedShare = deltas.Count / (double)c.Usable,
            SustainedSeconds = sustained,
            BeforeDb = before,
            AfterDb = after,
            Affected = affected,
        };

        int Crossing(double level, int start)
        {
            for (var k = start; k < progress.Length; k++)
                if (progress[k] >= level) return k;
            return Math.Min(last, progress.Length - 1);
        }
    }

    private static BroadbandChange Complete(BroadbandChange change, AnalysisConfig config, IReadOnlyList<ToneTrack>? tracks)
    {
        const double margin = 1.5;
        var from = change.TransitionStart - margin;
        var to = change.TransitionEnd + margin;
        return change with
        {
            LowHz = config.Bands[Array.IndexOf(change.Affected, true)].LowHz,
            HighHz = config.Bands[Array.LastIndexOf(change.Affected, true)].HighHz,
            ToneTracksStarted = tracks is null ? [] : [.. tracks.Where(t => t.StartTime >= from && t.StartTime <= to).Select(t => t.Id)],
            ToneTracksEnded = tracks is null ? [] : [.. tracks.Where(t => t.EndTime >= from && t.EndTime <= to).Select(t => t.Id)],
        };
    }

    /// <summary>Median of a range; NaN when more than half of it is missing.</summary>
    private static double Median(double[] values, int from, int to)
    {
        Span<double> scratch = stackalloc double[to - from];
        var count = 0;
        for (var i = from; i < to; i++)
            if (!double.IsNaN(values[i])) scratch[count++] = values[i];
        return 2 * count < to - from ? double.NaN : RobustStats.MedianInPlace(scratch[..count]);
    }
}
