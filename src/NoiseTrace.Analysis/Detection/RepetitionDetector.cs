using NoiseTrace.Analysis.Common;
using NoiseTrace.Core;
using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Signal;

namespace NoiseTrace.Analysis.Detection;

/// <summary>Which envelope a repetition was found in.</summary>
public enum EnvelopeBand
{
    /// <summary>Above about 2 kHz: clicks, scraping, electronic noise.</summary>
    High,
    /// <summary>The whole spectrum.</summary>
    Broad,
}

/// <summary>What a repetition rate is compared with.</summary>
public enum RepetitionReference
{
    /// <summary>Revolutions per second of a fan or pump.</summary>
    ShaftRate,
    /// <summary>Blades x revolutions per second, for fans whose blade count is known or inferred.</summary>
    BladePassRate,
    /// <summary>50 or 60 Hz.</summary>
    Mains,
    /// <summary>100 or 120 Hz: transformer and rectifier ripple.</summary>
    TwiceMains,
    /// <summary>Frames per second of the running game.</summary>
    FrameRate,
}

/// <summary>Comparison of a repetition rate with a reference. Only matches and refuted fan speeds are listed.</summary>
public sealed record RepetitionMatch
{
    public required RepetitionReference Reference { get; init; }
    /// <summary>The sensor behind the reference; null for the mains.</summary>
    public string? SensorId { get; init; }
    /// <summary>Confirmed only when the rate followed the reference while it changed.</summary>
    public RelationOutcome Outcome { get; init; }
    /// <summary>Expected rate (median over the windows), Hz, after folding (see <see cref="RepetitionTrain.AliasRatesHz"/>).</summary>
    public double ExpectedHz { get; init; }
    /// <summary>Median deviation from the expected rate, percent.</summary>
    public double DeviationPercent { get; init; }
    /// <summary>The reference itself, Hz, before folding (for a frame rate of 144 fps: 144).</summary>
    public double ReferenceHz { get; init; }
    /// <summary>5th to 95th percentile range of the reference over all windows used, percent.</summary>
    public double ReferenceSpanPercent { get; init; }
    /// <summary>Analysis windows used; with <see cref="Outcome"/> Confirmed they may come from several trains.</summary>
    public int Windows { get; init; }
}

/// <summary>A regular repetition in the level envelope, followed over time.</summary>
public sealed record RepetitionTrain
{
    /// <summary>Extent of the windows in which the repetition was found (resolution: the window hop).</summary>
    public double StartTime { get; init; }
    public double EndTime { get; init; }
    public EnvelopeBand Band { get; init; }
    /// <summary>
    /// True for short pulses (ticks, clicks, knocks), false for a smooth or gated modulation such as coil whine switched
    /// at the frame rate.
    /// </summary>
    public bool Impulsive { get; init; }

    /// <summary>Median repetition rate, Hz.</summary>
    public double RateHz { get; init; }
    public double MinRateHz { get; init; }
    public double MaxRateHz { get; init; }
    /// <summary>
    /// The envelope is sampled 250 times per second, so a repetition above 125 Hz appears folded: a measured rate r may
    /// also stand for (rate - r) or (rate + r). These are the two alternatives. A match with the frame rate takes folding
    /// into account.
    /// </summary>
    public IReadOnlyList<double> AliasRatesHz { get; init; } = [];

    /// <summary>Share of the envelope variation that repeats at this rate, 0 to 1 (comb-averaged autocorrelation). Median over the windows.</summary>
    public double Strength { get; init; }
    /// <summary>How well the repetition keeps time over the following periods, 0 to 1. Median over the windows.</summary>
    public double Regularity { get; init; }
    /// <summary>Harmonics of the rate in the envelope spectrum, the fundamental included.</summary>
    public int Harmonics { get; init; }
    /// <summary>Share of the period above half height; NaN for rates above 50 Hz, where the envelope is too coarse.</summary>
    public double PulseDuty { get; init; } = double.NaN;
    /// <summary>Mean level difference between the loudest and the quietest part of the period, dB; NaN above 50 Hz.</summary>
    public double PeakToTroughDb { get; init; } = double.NaN;
    /// <summary>
    /// Modulation depth: amplitude of the fundamental relative to the mean level of the band, 1 = fully modulated sine, up
    /// to 2 for short pulses. Steady sound in the same band lowers it.
    /// </summary>
    public double ModulationDepth { get; init; }
    /// <summary>Median excess kurtosis of the feature frames in this stretch (0 = noise, large = clicks); NaN without frames.</summary>
    public double Kurtosis { get; init; } = double.NaN;

    /// <summary>Centre times of the analysis windows.</summary>
    public double[] Times { get; init; } = [];
    /// <summary>Rate in each window, Hz.</summary>
    public float[] RatesHz { get; init; } = [];
    /// <summary>Comparison with fan speeds, the mains and the frame rate.</summary>
    public IReadOnlyList<RepetitionMatch> Matches { get; init; } = [];
    /// <summary>
    /// Tones that explain this modulation: the envelope is fine enough to show the beat between two tones and the wave
    /// form of tones below about 200 Hz. When this is not empty, the modulation is another view of those tones and not a
    /// separate phenomenon. Only filled for the broad band.
    /// </summary>
    public IReadOnlyList<int> ExplainedByTrackIds { get; init; } = [];
}

/// <summary>
/// Test for a modulation of the band above 2 kHz at the frame rate. It looks only at the reported frame rate in short
/// windows and so works when the frame rate changes too quickly for <see cref="RepetitionTrain"/>.
/// </summary>
public sealed record FrameRateModulation
{
    public required string SensorId { get; init; }
    /// <summary>
    /// Confirmed: present in at least half of the windows while the frame rate changed, and much more often than at
    /// neighbouring rates. Consistent: the same at a constant frame rate. NotRelated: (almost) never present. Inconclusive:
    /// present part of the time, for example only while a frame cap leaves pauses between frames.
    /// </summary>
    public RelationOutcome Outcome { get; init; }
    public double MedianFps { get; init; } = double.NaN;
    public double FpsSpanPercent { get; init; } = double.NaN;
    /// <summary>Windows of two seconds in which the test was possible.</summary>
    public int Windows { get; init; }
    /// <summary>Windows with a line at the frame rate.</summary>
    public int WindowsWithModulation { get; init; }
    /// <summary>Median modulation depth in those windows, scaled like <see cref="RepetitionTrain.ModulationDepth"/>; too low when the frame rate changes quickly, NaN when there are none.</summary>
    public double ModulationDepth { get; init; } = double.NaN;
}

/// <summary>
/// Test for something that touches once per turn: a repetition at the speed a fan reports, in short windows. The ordinary search needs a steady rate for half a
/// minute, and a fan in a game never has one.
/// </summary>
public sealed record ShaftTicking
{
    public required string SensorId { get; init; }
    /// <summary>Graded like <see cref="FrameRateModulation.Outcome"/>.</summary>
    public RelationOutcome Outcome { get; init; }
    public double MedianHz { get; init; } = double.NaN;
    public double SpanPercent { get; init; } = double.NaN;
    public int Windows { get; init; }
    public int WindowsWithTicking { get; init; }
    /// <summary>
    /// Median modulation depth in those windows. The unevenness of a healthy rotor stays far below that of a part that touches.
    /// </summary>
    public double Depth { get; init; } = double.NaN;

    /// <summary>The sound swells with every turn while the speed changes: whatever is heard, this fan makes it.</summary>
    public bool Follows => Outcome == RelationOutcome.Confirmed;
    /// <summary>So deep that single ticks can be heard instead of a rough drone.</summary>
    public bool Ticks => Follows && Depth >= 0.13;
}

/// <summary>Parameters of the repetition analysis.</summary>
public sealed record RepetitionOptions
{
    /// <summary>Window for rates from <see cref="MinFastHz"/>, seconds. Origin: research section 3.8 and 6 (8 s).</summary>
    public double FastWindowSeconds { get; init; } = 8;
    /// <summary>Window for slow repetitions, seconds: 16 periods at 0.5 Hz.</summary>
    public double SlowWindowSeconds { get; init; } = 32;
    /// <summary>Distance between windows as a share of their length.</summary>
    public double HopShare { get; init; } = 0.25;
    /// <summary>Lowest rate, Hz. Origin: research section 3.8 ("0.5-200 Hz", limited here by the 250 Hz envelope).</summary>
    public double MinHz { get; init; } = 0.5;
    /// <summary>Boundary between the slow and the fast window, Hz.</summary>
    public double MinFastHz { get; init; } = 1.8;
    /// <summary>Highest rate as a share of the envelope rate (112 Hz at 250 per second, just below folding and with room for 100 Hz).</summary>
    public double MaxRateShare { get; init; } = 0.485;
    /// <summary>Lowest <see cref="RepetitionTrain.Strength"/>. Research section 6 gives 0.4 for a 1 kHz envelope; tuned on synthetic ticks and noise for this one.</summary>
    public double MinStrength { get; init; } = 0.15;
    /// <summary>Lowest <see cref="RepetitionTrain.Regularity"/>. Tuned against Poisson clicks.</summary>
    public double MinRegularity { get; init; } = 0.6;
    /// <summary>Consecutive windows needed (fewer only when the recording has fewer).</summary>
    public int MinWindows { get; init; } = 3;
    /// <summary>Smallest <see cref="RepetitionTrain.ModulationDepth"/> of a repetition that is not impulsive.</summary>
    public double MinModulationDepth { get; init; } = 0.05;
    /// <summary>Largest rate change between neighbouring windows, percent.</summary>
    public double LinkPercent { get; init; } = 5;
    /// <summary>Pulses narrower than this share of the period count as impulsive.</summary>
    public double MaxImpulseDuty { get; init; } = 0.3;
    /// <summary>Excess kurtosis that marks impulses where the pulse shape is not resolved. Origin: research section 3.8 (kurtosis above 5, i.e. excess 2).</summary>
    public double MinImpulseKurtosis { get; init; } = 2;
    /// <summary>Tolerance for matching a reference, percent.</summary>
    public double MatchPercent { get; init; } = 3;
    /// <summary>Change of the reference needed to confirm a match, percent.</summary>
    public double MinReferenceSpanPercent { get; init; } = 5;
}

/// <summary>Everything that repeats.</summary>
public sealed record RepetitionAnalysis
{
    /// <summary>Nothing analysed.</summary>
    public static RepetitionAnalysis NotAssessed { get; } = new();

    /// <summary>False without an envelope or when it is too short (4 s).</summary>
    public bool Assessed { get; init; }
    /// <summary>Slowest rate that this recording can reveal, Hz.</summary>
    public double LowestRateHz { get; init; } = double.NaN;
    /// <summary>Repeating ticks, clicks and knocks.</summary>
    public IReadOnlyList<RepetitionTrain> PeriodicImpulses { get; init; } = [];
    /// <summary>Regular changes of level that are not impulses.</summary>
    public IReadOnlyList<RepetitionTrain> Modulations { get; init; } = [];
    /// <summary>One entry per frame-rate sensor with readings.</summary>
    public IReadOnlyList<FrameRateModulation> FrameRates { get; init; } = [];
    /// <summary>One entry per fan or pump whose speed was read.</summary>
    public IReadOnlyList<ShaftTicking> Shafts { get; init; } = [];
}

/// <summary>
/// Finds regular repetitions between 0.5 and about 120 Hz in the recorded envelope (research section 3.8): ticking,
/// rubbing, bearing knocks, and high-frequency noise that is switched at the frame rate or at twice the mains frequency.
/// </summary>
public static class RepetitionDetector
{
    private const double ShortestSeconds = 4;

    /// <param name="envelope">Recorded envelope.</param>
    /// <param name="features">Feature frames of the same session, for the kurtosis; optional.</param>
    /// <param name="telemetry">Sensors, for fan speeds and frame rate; optional.</param>
    /// <param name="bladeCounts">Known or inferred blade counts by sensor id.</param>
    /// <param name="mainsHz">50 or 60 when known; null tries both.</param>
    /// <param name="tones">Tone tracks, to recognise beats and low tones in the envelope; optional, needs <paramref name="features"/>.</param>
    /// <param name="options">Thresholds.</param>
    /// <param name="cancellationToken">Cancels the analysis.</param>
    public static RepetitionAnalysis Analyze(EnvelopeSeries envelope, FeatureSeries? features = null, TelemetrySeries? telemetry = null,
        IReadOnlyDictionary<string, int>? bladeCounts = null, int? mainsHz = null, IReadOnlyList<ToneTrack>? tones = null,
        RepetitionOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        options ??= new RepetitionOptions();
        var rate = envelope.Rate;
        var length = Math.Min(envelope.Broadband.Length, envelope.HighBand.Length);
        if (!(rate > 0) || length < ShortestSeconds * rate) return RepetitionAnalysis.NotAssessed;

        var found = new List<Train>();
        foreach (var band in (EnvelopeBand[])[EnvelopeBand.High, EnvelopeBand.Broad])
        {
            var values = (band == EnvelopeBand.High ? envelope.HighBand : envelope.Broadband).AsSpan(0, length);
            var windowSeconds = Math.Min(options.FastWindowSeconds, length / rate);
            var fast = EnvelopeLevel.Compute(values, (int)(2 * rate));
            found.AddRange(Scan(Prepare(fast.RelativeDb, 1), rate, envelope.StartTime, windowSeconds, options.MinFastHz,
                options.MaxRateShare * rate, band, isSlow: false, options, cancellationToken));
            if (length / rate < 2 * options.FastWindowSeconds) continue;

            // Slow repetitions: longer windows; four values are reduced to their maximum, which keeps short clicks.
            const int reduction = 4;
            var slow = EnvelopeLevel.Compute(values, (int)(8 * rate));
            found.AddRange(Scan(Prepare(slow.RelativeDb, reduction), rate / reduction, envelope.StartTime,
                Math.Min(options.SlowWindowSeconds, length / rate), options.MinHz, options.MinFastHz * 1.1, band, isSlow: true, options, cancellationToken));
        }

        var trains = RemoveDuplicates(found);
        var matches = trains.Select(_ => new List<RepetitionMatch>()).ToArray();
        if (telemetry is not null)
        {
            MatchSpeeds(trains, matches, telemetry, bladeCounts, options);
            MatchFrameRates(trains, matches, telemetry, rate, options);
        }

        MatchMains(trains, matches, mainsHz);
        var described = trains.Select((t, i) => Describe(t, features, rate, matches[i], options))
            .Where(t => t.Impulsive || t.ModulationDepth >= options.MinModulationDepth)
            .Select(t => t.Impulsive || t.Band == EnvelopeBand.High ? t : t with { ExplainedByTrackIds = Explain(t, tones, features, rate) })
            .OrderBy(t => t.StartTime).ToArray();
        var longest = Math.Min(options.SlowWindowSeconds, length / rate);
        return new RepetitionAnalysis
        {
            Assessed = true,
            LowestRateHz = length / rate < 2 * options.FastWindowSeconds
                ? Math.Max(options.MinFastHz, 8 / (length / rate))
                : Math.Max(options.MinHz, 8 / longest),
            PeriodicImpulses = [.. described.Where(t => t.Impulsive)],
            Modulations = [.. described.Where(t => !t.Impulsive)],
            FrameRates = telemetry is null ? [] : TestFrameRates(envelope, length, telemetry, options, cancellationToken),
            Shafts = telemetry is null ? [] : TestShafts(envelope, length, telemetry, cancellationToken),
        };
    }

    private readonly record struct Window(double Time, double HalfLength, PeriodicityReading Reading);

    private sealed record Train(EnvelopeBand Band, bool IsSlow, List<Window> Windows)
    {
        public double Start => Windows[0].Time - Windows[0].HalfLength;
        public double End => Windows[^1].Time + Windows[^1].HalfLength;
        public double Rate => RobustStats.Median(Windows.Select(w => w.Reading.RateHz).ToArray());
        public double Strength => RobustStats.Median(Windows.Select(w => w.Reading.Strength).ToArray());
    }

    /// <summary>Limits the excursions, so that a few very loud or silent moments do not dominate, and reduces the rate.</summary>
    private static float[] Prepare(float[] relativeDb, int reduction)
    {
        var result = new float[relativeDb.Length / reduction];
        for (var i = 0; i < result.Length; i++)
        {
            var max = float.NaN;
            for (var k = i * reduction; k < (i + 1) * reduction; k++)
                if (!(relativeDb[k] <= max) && !float.IsNaN(relativeDb[k])) max = relativeDb[k];
            result[i] = Math.Clamp(max, -15, 25); // NaN stays NaN
        }

        return result;
    }

    private static List<Train> Scan(float[] relativeDb, double rate, double startTime, double windowSeconds, double minHz, double maxHz,
        EnvelopeBand band, bool isSlow, RepetitionOptions options, CancellationToken cancellationToken)
    {
        var size = Math.Min(relativeDb.Length, (int)Math.Round(windowSeconds * rate));
        var hop = Math.Max(1, (int)(size * options.HopShare));
        var analyser = new EnvelopePeriodicity(size, rate);
        var db = new float[size];
        var linear = new float[size];
        var trains = new List<Train>();
        Train? open = null;
        var positions = (relativeDb.Length - size) / hop + 1;
        for (var p = 0; p < positions; p++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var start = p * hop;
            if (!Fill(relativeDb.AsSpan(start, size), db, linear)) continue;
            if (analyser.Analyse(db, linear, minHz, maxHz) is not { } reading) continue;
            if (reading.Strength < options.MinStrength || reading.Regularity < options.MinRegularity) continue;

            var time = startTime + (start + (size - 1) / 2.0) / rate;
            var window = new Window(time, size / rate / 2, reading);
            if (open is not null)
            {
                var last = open.Windows[^1];
                var sameRate = Math.Abs(last.Reading.RateHz - reading.RateHz) <= Math.Max(0.5 * rate / size, options.LinkPercent / 100 * last.Reading.RateHz);
                // Two windows without a result do not end a train.
                if (sameRate && time - last.Time <= 3.1 * hop / rate)
                {
                    open.Windows.Add(window);
                    continue;
                }
            }

            open = new Train(band, isSlow, [window]);
            trains.Add(open);
        }

        trains.RemoveAll(t => t.Windows.Count < Math.Min(options.MinWindows, positions));
        return trains;
    }

    /// <summary>Copies one window; short gaps become neutral, windows with more than 5 % missing are refused.</summary>
    private static bool Fill(ReadOnlySpan<float> source, float[] db, float[] linear)
    {
        var missing = 0;
        for (var i = 0; i < source.Length; i++)
        {
            var value = source[i];
            if (float.IsNaN(value))
            {
                missing++;
                value = 0;
            }

            db[i] = value;
            linear[i] = MathF.Pow(10, value / 20);
        }

        return missing <= source.Length / 20;
    }

    /// <summary>The same repetition shows up in both bands and at the boundary of the two window lengths: keep the clearer one.</summary>
    private static List<Train> RemoveDuplicates(List<Train> trains)
    {
        var kept = new List<Train>();
        // Trains from the short windows come first: in the slow analysis with its reduced envelope rate, fast ticks fold
        // into false slow rates. The high band has a small advantage, as it does not contain the wave form of low tones.
        foreach (var train in trains.OrderBy(t => t.IsSlow).ThenByDescending(t => (t.Band == EnvelopeBand.High ? 1 : 0.8) * t.Strength * Math.Sqrt(t.End - t.Start)))
        {
            // A long train may be covered by several shorter ones of the other band.
            var highest = train.IsSlow ? 60 : 8;
            var covered = train.Windows.Count(w => kept.Exists(other => other.Start <= w.Time && w.Time <= other.End && SameOrMultiple(w.Reading.RateHz, other.Rate, highest)));
            if (covered < 0.5 * train.Windows.Count) kept.Add(train);
        }

        return kept;

        static bool SameOrMultiple(double a, double b, int highest)
        {
            var ratio = a > b ? a / b : b / a;
            return Math.Abs(ratio - Math.Round(ratio)) < 0.06 && ratio < highest + 0.5;
        }
    }

    /// <summary>
    /// Tones whose sum gives this modulation. Two tones of levels Li and Lj modulate an envelope of level L by about
    /// 10^((Li + Lj) / 20 - L / 10) at their difference and sum; one tone modulates it at twice its frequency by half of
    /// its share of the power. Both are damped by the averaging over one envelope value.
    /// </summary>
    private static IReadOnlyList<int> Explain(RepetitionTrain train, IReadOnlyList<ToneTrack>? tones, FeatureSeries? features, double rate)
    {
        if (tones is null || features is null) return [];
        var (from, to) = SeriesMath.IndexRange(features.Time, train.StartTime, train.EndTime);
        var level = RobustStats.MedianOfFinite(features.RmsDb.AsSpan(from, to - from));
        if (!double.IsFinite(level)) return [];
        var present = tones.Where(t => Math.Min(t.EndTime, train.EndTime) - Math.Max(t.StartTime, train.StartTime) >= 0.5 * (train.EndTime - train.StartTime)).ToArray();
        var needed = 0.3 * train.ModulationDepth;
        for (var i = 0; i < present.Length; i++)
        {
            if (Fits(2 * present[i].MedianHz, 0.5 * Db.ToPower(present[i].MedianLevelDb - level))) return [present[i].Id];
            for (var j = i + 1; j < present.Length; j++)
            {
                var depth = Math.Pow(10, (present[i].MedianLevelDb + present[j].MedianLevelDb) / 20 - level / 10);
                if (Fits(Math.Abs(present[i].MedianHz - present[j].MedianHz), depth) || Fits(present[i].MedianHz + present[j].MedianHz, depth))
                    return [present[i].Id, present[j].Id];
            }
        }

        return [];

        bool Fits(double hz, double depth)
        {
            var x = Math.PI * hz / rate;
            return Math.Abs(Folded(hz, rate) - train.RateHz) <= 0.3 + 0.003 * hz && depth * Math.Abs(Math.Sin(x) / x) >= needed;
        }
    }
    private static RepetitionTrain Describe(Train train, FeatureSeries? features, double envelopeRate, List<RepetitionMatch> matches, RepetitionOptions options)
    {
        double Median(Func<PeriodicityReading, double> value)
        {
            var values = train.Windows.Select(w => value(w.Reading)).Where(double.IsFinite).ToArray();
            return RobustStats.Median(values);
        }

        var kurtosis = double.NaN;
        if (features is not null)
        {
            var (from, to) = SeriesMath.IndexRange(features.Time, train.Start, train.End);
            kurtosis = RobustStats.MedianOfFinite(features.Kurtosis.AsSpan(from, to - from));
        }

        var rate = train.Rate;
        var duty = Median(r => r.PulseDuty);
        return new RepetitionTrain
        {
            StartTime = train.Start,
            EndTime = train.End,
            Band = train.Band,
            // Beats of low tones can look like narrow pulses in the broad band, but their kurtosis is low.
            Impulsive = duty <= options.MaxImpulseDuty && train.Band == EnvelopeBand.High ||
                kurtosis >= options.MinImpulseKurtosis && !(duty > options.MaxImpulseDuty),
            RateHz = rate,
            MinRateHz = train.Windows.Min(w => w.Reading.RateHz),
            MaxRateHz = train.Windows.Max(w => w.Reading.RateHz),
            AliasRatesHz = [envelopeRate - rate, envelopeRate + rate],
            Strength = train.Strength,
            Regularity = Median(r => r.Regularity),
            Harmonics = (int)Math.Round(Median(r => r.Harmonics)),
            PulseDuty = duty,
            PeakToTroughDb = Median(r => r.PeakToTroughDb),
            ModulationDepth = Median(r => r.ModulationIndex),
            Kurtosis = kurtosis,
            Times = [.. train.Windows.Select(w => w.Time)],
            RatesHz = [.. train.Windows.Select(w => (float)w.Reading.RateHz)],
            Matches = matches,
        };
    }

    private static void MatchSpeeds(List<Train> trains, List<RepetitionMatch>[] matches, TelemetrySeries telemetry,
        IReadOnlyDictionary<string, int>? bladeCounts, RepetitionOptions options)
    {
        foreach (var sensor in SensorTrace.Speeds(telemetry))
        {
            Match(trains, matches, sensor, RepetitionReference.ShaftRate, rpm => rpm / 60, hz => hz, options);
            if (bladeCounts is not null && bladeCounts.TryGetValue(sensor.Descriptor.Id, out var blades) && blades > 1)
                Match(trains, matches, sensor, RepetitionReference.BladePassRate, rpm => rpm / 60 * blades, hz => hz, options);
        }
    }

    private static void MatchFrameRates(List<Train> trains, List<RepetitionMatch>[] matches, TelemetrySeries telemetry, double envelopeRate, RepetitionOptions options)
    {
        foreach (var sensor in FrameRateSensors(telemetry))
            Match(trains, matches, sensor, RepetitionReference.FrameRate, fps => fps, hz => Folded(hz, envelopeRate), options);
    }

    private static List<SensorTrace> FrameRateSensors(TelemetrySeries telemetry) =>
        SensorTrace.Read(telemetry, d => d.Kind == SensorKind.FrameRate || d.Role == SensorRole.FrameRate);

    /// <summary>Where a modulation frequency appears in an envelope sampled at <paramref name="rate"/>.</summary>
    internal static double Folded(double hz, double rate) => Math.Abs(hz - Math.Round(hz / rate) * rate);

    /// <summary>
    /// Compares all trains with one reference. A fan that changes speed leaves one train per speed, so the windows of all
    /// trains that fit are judged together: when the reference changed and they still fit, the match is confirmed.
    /// </summary>
    private static void Match(List<Train> trains, List<RepetitionMatch>[] matches, SensorTrace sensor, RepetitionReference reference,
        Func<double, double> toHz, Func<double, double> fold, RepetitionOptions options)
    {
        var fitting = new List<(int Train, double[] Reference, double[] Deviation)>();
        for (var t = 0; t < trains.Count; t++)
        {
            var referenceHz = new List<double>();
            var deviation = new List<double>();
            foreach (var window in trains[t].Windows)
            {
                var (from, to) = SeriesMath.IndexRange(sensor.Time, window.Time - window.HalfLength, window.Time + window.HalfLength);
                var readings = RobustStats.FiniteValues(sensor.Values.AsSpan(from, to - from));
                if (readings.Length == 0) continue;
                var expected = toHz(RobustStats.MedianInPlace(readings));
                if (!(expected > 0)) continue;
                referenceHz.Add(expected);
                deviation.Add((window.Reading.RateHz - fold(expected)) / expected * 100);
            }

            if (referenceHz.Count == 0) continue;
            double[] hz = [.. referenceHz], off = [.. deviation];
            var median = RobustStats.Median(off);
            if (Math.Abs(median) <= options.MatchPercent && RobustStats.Median([.. off.Select(Math.Abs)]) <= options.MatchPercent)
            {
                fitting.Add((t, hz, off));
                continue;
            }

            // A refuted fan is worth knowing: the speed changed and the rate did not.
            var span = SpanPercent(hz);
            if (reference != RepetitionReference.ShaftRate || span < options.MinReferenceSpanPercent) continue;
            var own = trains[t].Windows.Select(w => w.Reading.RateHz).ToArray();
            if (SpanPercent(own) > 0.3 * span) continue;
            matches[t].Add(Create(hz, off, RelationOutcome.NotRelated, span, hz.Length));
        }

        if (fitting.Count == 0) return;
        // Only windows that fit count towards the change of the reference: a window in which the reference jumped while
        // the rate did not is no confirmation.
        double[] all = [.. fitting.SelectMany(f => f.Reference.Where((_, i) => Math.Abs(f.Deviation[i]) <= options.MatchPercent))];
        var pooledSpan = SpanPercent(all);
        var confirmed = pooledSpan >= Math.Max(options.MinReferenceSpanPercent, 2 * options.MatchPercent) && all.Length >= 4;
        foreach (var (t, hz, off) in fitting)
            matches[t].Add(Create(hz, off, confirmed ? RelationOutcome.Confirmed : RelationOutcome.ConsistentUnconfirmed, pooledSpan, all.Length));

        RepetitionMatch Create(double[] hz, double[] off, RelationOutcome outcome, double span, int windows) => new()
        {
            Reference = reference,
            SensorId = sensor.Descriptor.Id,
            Outcome = outcome,
            ReferenceHz = RobustStats.Median(hz),
            ExpectedHz = fold(RobustStats.Median(hz)),
            DeviationPercent = RobustStats.Median(off),
            ReferenceSpanPercent = span,
            Windows = windows,
        };
    }

    private static double SpanPercent(double[] values)
    {
        var sorted = values.ToArray();
        Array.Sort(sorted);
        return (RobustStats.PercentileSorted(sorted, 0.95) - RobustStats.PercentileSorted(sorted, 0.05)) / RobustStats.PercentileSorted(sorted, 0.5) * 100;
    }

    private static void MatchMains(List<Train> trains, List<RepetitionMatch>[] matches, int? mainsHz)
    {
        const double toleranceHz = 0.3; // 0.2 % of 120 Hz for the grid and the accuracy of the rate
        int[] grids = mainsHz is { } known ? [known] : [50, 60];
        for (var t = 0; t < trains.Count; t++)
        {
            var rate = trains[t].Rate;
            foreach (var grid in grids)
                foreach (var multiple in (int[])[1, 2])
                    if (Math.Abs(rate - grid * multiple) <= toleranceHz)
                    {
                        matches[t].Add(new RepetitionMatch
                        {
                            Reference = multiple == 1 ? RepetitionReference.Mains : RepetitionReference.TwiceMains,
                            Outcome = RelationOutcome.ConsistentUnconfirmed,
                            ReferenceHz = grid * multiple,
                            ExpectedHz = grid * multiple,
                            DeviationPercent = (rate / (grid * multiple) - 1) * 100,
                            Windows = trains[t].Windows.Count,
                        });
                    }
        }
    }

    private static List<ShaftTicking> TestShafts(EnvelopeSeries envelope, int length, TelemetrySeries telemetry, CancellationToken cancellationToken)
    {
        const double windowSeconds = 4, threshold = 12;
        double[] controls = [0.78, 0.88, 1.13, 1.27]; // away from the other fans of a PC as well as from simple ratios
        var rate = envelope.Rate;
        var result = new List<ShaftTicking>();
        var size = (int)(windowSeconds * rate);
        if (length < 5 * size) return result;
        var analyser = new EnvelopePeriodicity(size, rate);
        float[][] bands = [Prepare(EnvelopeLevel.Compute(envelope.HighBand.AsSpan(0, length), (int)(2 * rate)).RelativeDb, 1), Prepare(EnvelopeLevel.Compute(envelope.Broadband.AsSpan(0, length), (int)(2 * rate)).RelativeDb, 1)];
        var (db, linear) = (new float[size], new float[size]);
        foreach (var sensor in SensorTrace.Speeds(telemetry))
        {
            ShaftTicking? best = null;
            foreach (var band in bands)
            {
                var speeds = new List<double>();
                var depths = new List<double>();
                int controlHits = 0, controlTests = 0;
                for (var start = 0; start + size <= length; start += size / 2)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var centre = envelope.StartTime + (start + size / 2.0) / rate;
                    // The tachometer is averaged over about a second.
                    var hz = SeriesMath.Interpolate(sensor.Time, sensor.Values, centre + 0.5, 3, 1.5) / 60;
                    if (!(hz is > 3 and < 100) || !Fill(band.AsSpan(start, size), db, linear)) continue;
                    speeds.Add(hz);
                    var (ratio, found) = Line(hz);
                    if (ratio >= threshold) depths.Add(analyser.ModulationIndex(linear, found));
                    foreach (var factor in controls)
                    {
                        controlTests++;
                        if (Line(factor * hz).Ratio >= threshold) controlHits++;
                    }
                }
                if (speeds.Count == 0) continue;
                var share = depths.Count / (double)speeds.Count;
                var excess = share - controlHits / (double)Math.Max(1, controlTests);
                var span = SpanPercent([.. speeds]);
                var reading = new ShaftTicking
                {
                    SensorId = sensor.Descriptor.Id, MedianHz = RobustStats.Median([.. speeds]), SpanPercent = span, Windows = speeds.Count, WindowsWithTicking = depths.Count,
                    Depth = RobustStats.Median([.. depths]),
                    Outcome = speeds.Count < 5 ? RelationOutcome.NotAssessable
                        : share >= 0.5 && excess >= 0.35 ? span >= 10 ? RelationOutcome.Confirmed : RelationOutcome.ConsistentUnconfirmed
                        : share <= 0.1 ? RelationOutcome.NotRelated : RelationOutcome.Inconclusive,
                };
                if (best is null || reading.WindowsWithTicking > best.WindowsWithTicking) best = reading;
            }
            if (best is not null) result.Add(best);
        }
        return result;

        (double Ratio, double Hz) Line(double hz) => analyser.StrongestLine(db, hz - Math.Max(0.4, 0.03 * hz), hz + Math.Max(0.4, 0.03 * hz));
    }

    private static List<FrameRateModulation> TestFrameRates(EnvelopeSeries envelope, int length, TelemetrySeries telemetry,
        RepetitionOptions options, CancellationToken cancellationToken)
    {
        const double windowSeconds = 2, threshold = 10; // ratio to the noise density; about 1e-3 false hits per window
        // Rates next to the frame rate. Unrelated lines are met there as often as at the frame rate itself.
        double[] controls = [0.8, 0.9, 1.1, 1.2];
        var rate = envelope.Rate;
        var sensors = FrameRateSensors(telemetry);
        var result = new List<FrameRateModulation>();
        if (sensors.Count == 0) return result;
        var relative = Prepare(EnvelopeLevel.Compute(envelope.HighBand.AsSpan(0, length), (int)(2 * rate)).RelativeDb, 1);
        var size = (int)(windowSeconds * rate);
        var analyser = new EnvelopePeriodicity(size, rate);
        var db = new float[size];
        var linear = new float[size];
        foreach (var sensor in sensors)
        {
            var fpsUsed = new List<double>();
            var depths = new List<double>();
            int controlHits = 0, controlTests = 0;
            for (var start = 0; start + size <= length; start += size / 2)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var centre = envelope.StartTime + (start + size / 2.0) / rate;
                // Frame counters report the mean of the last second: the reading belongs to half a second earlier.
                var fps = SeriesMath.Interpolate(sensor.Time, sensor.Values, centre + 0.5, 3, 1.5);
                if (!(fps > 5) || !IsTestable(fps) || !Fill(relative.AsSpan(start, size), db, linear)) continue;
                fpsUsed.Add(fps);
                var (ratio, hz) = Line(fps);
                if (ratio >= threshold) depths.Add(analyser.ModulationIndex(linear, hz) * Damping(hz) / Damping(fps));
                foreach (var factor in controls)
                {
                    if (!IsTestable(factor * fps)) continue;
                    controlTests++;
                    if (Line(factor * fps).Ratio >= threshold) controlHits++;
                }
            }

            var windows = fpsUsed.Count;
            var span = windows > 0 ? SpanPercent([.. fpsUsed]) : double.NaN;
            var share = windows > 0 ? depths.Count / (double)windows : 0;
            var excess = share - (controlTests > 0 ? controlHits / (double)controlTests : 0);
            result.Add(new FrameRateModulation
            {
                SensorId = sensor.Descriptor.Id,
                MedianFps = RobustStats.Median([.. fpsUsed]),
                FpsSpanPercent = span,
                Windows = windows,
                WindowsWithModulation = depths.Count,
                ModulationDepth = RobustStats.Median([.. depths]),
                Outcome = windows < 5 ? RelationOutcome.NotAssessable
                    : share >= 0.5 && excess >= 0.3 ? span >= 10 ? RelationOutcome.Confirmed : RelationOutcome.ConsistentUnconfirmed
                    : share <= 0.1 ? RelationOutcome.NotRelated : RelationOutcome.Inconclusive,
            });
        }

        return result;

        double Damping(double hz) => Math.Abs(Math.Sin(Math.PI * hz / rate) / (Math.PI * hz / rate));

        double Tolerance(double hz) => Math.Max(1, 0.04 * hz);

        // Close to a multiple of the envelope rate the modulation looks like a slow level change, or is averaged out.
        bool IsTestable(double hz) => Folded(hz, rate) - Tolerance(hz) >= 3 && Damping(hz) >= 0.15;

        (double Ratio, double Hz) Line(double hz) =>
            analyser.StrongestLine(db, Folded(hz, rate) - Tolerance(hz), Math.Min(Folded(hz, rate) + Tolerance(hz), rate / 2));
    }
}
