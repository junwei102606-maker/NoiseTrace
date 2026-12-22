using NoiseTrace.Analysis.Common;
using NoiseTrace.Core.Signal;

namespace NoiseTrace.Analysis.Detection;

/// <summary>A short, loud event: click, tick, knock.</summary>
/// <param name="Time">Time of the loudest moment, seconds (resolution 4 ms).</param>
/// <param name="ExcessDb">Height of the loudest 4 ms above the local level of the band, dB.</param>
/// <param name="DurationSeconds">Time above the local noise, at most 0.2 s.</param>
/// <param name="Band">Envelope in which it stood out more.</param>
/// <param name="Kurtosis">Largest excess kurtosis of the neighbouring feature frames; NaN without frames.</param>
/// <param name="FluxDb">Largest spectral flux of the neighbouring feature frames, dB; NaN without frames.</param>
/// <param name="Periodic">
/// Belongs to a regular train found by <see cref="RepetitionDetector"/>, or to a run of at least six events with nearly
/// equal (or slowly changing) intervals.
/// </param>
public readonly record struct BurstEvent(double Time, double ExcessDb, double DurationSeconds, EnvelopeBand Band,
    double Kurtosis, double FluxDb, bool Periodic);

/// <summary>Short events of a session.</summary>
public sealed record BurstAnalysis
{
    /// <summary>Nothing analysed.</summary>
    public static BurstAnalysis NotAssessed { get; } = new();

    /// <summary>False without an envelope or when it is shorter than a second.</summary>
    public bool Assessed { get; init; }
    /// <summary>All events in time order, at most <see cref="BurstOptions.MaxEvents"/> (the strongest are kept).</summary>
    public IReadOnlyList<BurstEvent> Events { get; init; } = [];
    /// <summary>Number found, including those dropped from <see cref="Events"/>.</summary>
    public int TotalCount { get; init; }
    /// <summary>Events in <see cref="Events"/> that are not part of a regular train.</summary>
    public int IsolatedCount { get; init; }
    /// <summary>Isolated events per minute of analysed time.</summary>
    public double IsolatedPerMinute { get; init; }
    /// <summary>A rhythm that most of the events share, or null. They are marked as periodic then.</summary>
    public ClickRhythm? Rhythm { get; init; }
    /// <summary>Median height of the events that belong to <see cref="Rhythm"/>, dB.</summary>
    public double RhythmExcessDb { get; init; } = double.NaN;
    /// <summary>Median height of the isolated events, dB; NaN when there are none.</summary>
    public double MedianExcessDb { get; init; } = double.NaN;
}

/// <summary>Parameters of the burst detector.</summary>
public sealed record BurstOptions
{
    /// <summary>Smallest height above the local median level, dB.</summary>
    public double MinExcessDb { get; init; } = 6;
    /// <summary>Smallest height in standard deviations of the local fluctuation (4 ms levels of pure noise stay below 4.5). Tuned on noise.</summary>
    public double MinSigmas { get; init; } = 7;
    /// <summary>Events at least this high need no further evidence, dB.</summary>
    public double ClearExcessDb { get; init; } = 12;
    /// <summary>Weaker events need a feature frame with at least this excess kurtosis ...</summary>
    public double MinKurtosis { get; init; } = 0.5;
    /// <summary>... or this spectral flux, dB (steady noise has about 0.4).</summary>
    public double MinFluxDb { get; init; } = 1;
    /// <summary>Longest burst, seconds. Origin: research section 3.9 ("duration &lt; 200 ms").</summary>
    public double MaxDurationSeconds { get; init; } = 0.2;
    /// <summary>Two peaks closer than this are one event, seconds.</summary>
    public double MergeSeconds { get; init; } = 0.02;
    /// <summary>Window of the running median and scatter, seconds.</summary>
    public double BaselineSeconds { get; init; } = 1.5;
    /// <summary>Upper limit of the stored events.</summary>
    public int MaxEvents { get; init; } = 20_000;
}

/// <summary>
/// Finds isolated transients in the 250 Hz envelope with a threshold that follows the local level and its scatter.
/// Borderline events must be supported by the kurtosis or the spectral flux of the feature frames.
/// </summary>
public static class BurstDetector
{
    /// <param name="envelope">Recorded envelope.</param>
    /// <param name="features">Feature frames for the supporting evidence; optional (then only clear events are reported).</param>
    /// <param name="periodic">Regular trains; their ticks are marked as periodic.</param>
    /// <param name="options">Thresholds.</param>
    public static BurstAnalysis Detect(EnvelopeSeries envelope, FeatureSeries? features = null,
        IReadOnlyList<RepetitionTrain>? periodic = null, BurstOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        options ??= new BurstOptions();
        var length = Math.Min(envelope.Broadband.Length, envelope.HighBand.Length);
        if (!(envelope.Rate > 0) || length < envelope.Rate) return BurstAnalysis.NotAssessed;

        var high = Scan(envelope.HighBand.AsSpan(0, length), envelope, EnvelopeBand.High, options);
        var broad = Scan(envelope.Broadband.AsSpan(0, length), envelope, EnvelopeBand.Broad, options);
        var events = Merge(high, broad, options.MergeSeconds)
            .Select(e => AddEvidence(e.Event, features))
            .Where(e => e.ExcessDb >= options.ClearExcessDb || e.Kurtosis >= options.MinKurtosis || e.FluxDb >= options.MinFluxDb)
            .ToList();
        var total = events.Count;
        if (events.Count > options.MaxEvents)
            events = [.. events.OrderByDescending(e => e.ExcessDb).Take(options.MaxEvents).OrderBy(e => e.Time)];
        if (periodic is { Count: > 0 }) MarkPeriodic(events, periodic, envelope.Rate);
        MarkRuns(events, envelope.Rate);
        var rhythm = ClickRhythm.Find([.. events.Select(e => e.Time)]);
        if (rhythm is { } r) MarkRhythm(events, r.PeriodSeconds);

        var isolated = events.Where(e => !e.Periodic).Select(e => e.ExcessDb).ToArray();
        return new BurstAnalysis
        {
            Assessed = true,
            Events = events,
            TotalCount = total,
            Rhythm = rhythm, RhythmExcessDb = rhythm is null ? double.NaN : RobustStats.Median([.. events.Where(e => e.Periodic).Select(e => e.ExcessDb)]),
            IsolatedCount = isolated.Length,
            IsolatedPerMinute = isolated.Length / (length / envelope.Rate / 60),
            MedianExcessDb = RobustStats.Median(isolated),
        };
    }

    private static List<(BurstEvent Event, double Sigmas)> Scan(ReadOnlySpan<float> values, EnvelopeSeries envelope, EnvelopeBand band, BurstOptions options)
    {
        var level = EnvelopeLevel.Compute(values, (int)(options.BaselineSeconds * envelope.Rate));
        var relative = level.RelativeDb;
        var merge = Math.Max(1, (int)Math.Round(options.MergeSeconds * envelope.Rate));
        var longest = (int)Math.Round(options.MaxDurationSeconds * envelope.Rate);
        var result = new List<(BurstEvent, double)>();
        for (var i = 0; i < relative.Length;)
        {
            var sigma = Math.Max(0.3, level.SigmaDb[i]);
            var floor = Math.Max(options.MinExcessDb / 2, options.MinSigmas / 2 * sigma);
            if (!(relative[i] >= floor))
            {
                i++;
                continue;
            }

            // Everything above half of the threshold, with gaps shorter than the merge time, is one event.
            int last = i, peak = i;
            for (var k = i + 1; k < relative.Length && k - last <= merge; k++)
            {
                if (!(relative[k] >= floor)) continue;
                last = k;
                if (relative[k] > relative[peak]) peak = k;
            }

            var beside = (i > 0 && float.IsNaN(relative[i - 1])) || (last + 1 < relative.Length && float.IsNaN(relative[last + 1]));
            if (relative[peak] >= Math.Max(options.MinExcessDb, options.MinSigmas * sigma) && last - i + 1 <= longest && !beside)
                result.Add((new BurstEvent(envelope.StartTime + peak / envelope.Rate, relative[peak], (last - i + 1) / envelope.Rate, band,
                    double.NaN, double.NaN, false), relative[peak] / sigma));
            i = last + 1;
        }

        return result;
    }

    private static IEnumerable<(BurstEvent Event, double Sigmas)> Merge(List<(BurstEvent Event, double Sigmas)> high,
        List<(BurstEvent Event, double Sigmas)> broad, double mergeSeconds)
    {
        (BurstEvent Event, double Sigmas)? open = null;
        foreach (var next in high.Concat(broad).OrderBy(e => e.Event.Time))
        {
            if (open is { } o)
            {
                if (next.Event.Time - o.Event.Time <= mergeSeconds && next.Event.Band != o.Event.Band)
                {
                    open = next.Sigmas > o.Sigmas ? next : o;
                    continue;
                }

                yield return o;
            }

            open = next;
        }

        if (open is { } rest) yield return rest;
    }

    private static BurstEvent AddEvidence(BurstEvent e, FeatureSeries? features)
    {
        if (features is null || features.Count == 0) return e;
        // Kurtosis covers one hop around the frame time; the flux rises in the first frame whose window reaches the event.
        var hop = 1 / features.Config.FrameRate;
        var half = features.Config.FftSize / (double)features.Config.SampleRate / 2;
        double kurtosis = double.NaN, flux = double.NaN;
        var (from, to) = SeriesMath.IndexRange(features.Time, e.Time - half, e.Time + half);
        for (var i = from; i < to; i++)
        {
            if (!(features.FluxDb[i] <= flux)) flux = features.FluxDb[i];
            if (Math.Abs(features.Time[i] - e.Time) <= hop && !(features.Kurtosis[i] <= kurtosis)) kurtosis = features.Kurtosis[i];
        }

        return e with { Kurtosis = kurtosis, FluxDb = flux };
    }

    /// <summary>
    /// Ticks whose rate changes too quickly for <see cref="RepetitionDetector"/> (a fan running up) still follow each other
    /// at almost equal intervals. Six random events do so with a probability of about 1e-4.
    /// </summary>
    private static void MarkRuns(List<BurstEvent> events, double rate)
    {
        const int shortest = 6;
        for (var first = 0; first < events.Count - 1;)
        {
            var last = first + 1;
            while (last + 1 < events.Count)
            {
                var interval = events[last].Time - events[last - 1].Time;
                var next = events[last + 1].Time - events[last].Time;
                if (Math.Abs(next - interval) > Math.Max(2 / rate, 0.12 * interval)) break;
                last++;
            }

            if (last - first + 1 >= shortest)
                for (var i = first; i <= last; i++) events[i] = events[i] with { Periodic = true };
            first = last;
        }
    }

    private static void MarkRhythm(List<BurstEvent> events, double period)
    {
        var times = events.Select(e => e.Time).ToArray();
        for (var i = 0; i < events.Count; i++)
            if (!events[i].Periodic && ClickRhythm.HasPartner(times, times[i], period)) events[i] = events[i] with { Periodic = true };
    }

    /// <summary>An event belongs to a train when another one lies one, two or three periods before or after it.</summary>
    private static void MarkPeriodic(List<BurstEvent> events, IReadOnlyList<RepetitionTrain> trains, double rate)
    {
        var times = events.Select(e => e.Time).ToArray();
        foreach (var train in trains)
        {
            var (from, to) = SeriesMath.IndexRange(times, train.StartTime, train.EndTime);
            var period = 1 / train.RateHz;
            var tolerance = Math.Max(1.5 / rate, 0.08 * period);
            for (var i = from; i < to; i++)
            {
                if (events[i].Periodic) continue;
                for (var k = 1; k <= 3; k++)
                {
                    if (!Exists(times[i] - k * period) && !Exists(times[i] + k * period)) continue;
                    events[i] = events[i] with { Periodic = true };
                    break;
                }
            }

            bool Exists(double time)
            {
                var j = SeriesMath.LowerBound(times, time - tolerance);
                return j < times.Length && times[j] <= time + tolerance;
            }
        }
    }
}
