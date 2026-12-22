using NoiseTrace.Analysis.Common;
using NoiseTrace.Core;
using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Signal;

namespace NoiseTrace.Analysis.Detection;

/// <summary>Outcome of relating a tone or a repetition rate to a reference such as a fan speed.</summary>
public enum RelationOutcome
{
    /// <summary>The data cannot answer; see <see cref="RelationLimitation"/>.</summary>
    NotAssessable = 0,
    /// <summary>The reference changed and the sound did not follow, or the sound changed (or was there) without the reference.</summary>
    NotRelated,
    /// <summary>The reference changed enough, but the sound neither followed clearly nor stayed put.</summary>
    Inconclusive,
    /// <summary>
    /// The numbers fit at a constant reference, which may be chance: see
    /// <see cref="OrderRelation.CoincidenceProbability"/>. Never present this as a finding of cause.
    /// </summary>
    ConsistentUnconfirmed,
    /// <summary>
    /// The frequency is proportional to the speed, but not at a whole-number order: typically another fan that runs in
    /// step with this one, or a bearing.
    /// </summary>
    FollowsSpeed,
    /// <summary>The sound followed the reference while it changed, at a whole-number order.</summary>
    Confirmed,
}

/// <summary>Why a relation could not be assessed, or not be confirmed.</summary>
public enum RelationLimitation
{
    None = 0,
    /// <summary>No valid readings (or only one) while the sound was present.</summary>
    NoReadings,
    /// <summary>The reference changed by less than the required span.</summary>
    ReferenceDidNotVary,
    /// <summary>Too few simultaneous readings.</summary>
    TooFewPoints,
}

/// <summary>What a whole-number order stands for.</summary>
public enum OrderKind
{
    None = 0,
    /// <summary>Once per revolution, or a low multiple of it: imbalance.</summary>
    Shaft,
    /// <summary>Number of blades (or a multiple of it) per revolution.</summary>
    BladePass,
    /// <summary>Order 4, 8 or 12: usually the torque ripple of the motor, not blades.</summary>
    Commutation,
    /// <summary>Another whole-number order.</summary>
    Other,
}

/// <summary>Relation of one tone track to one speed sensor.</summary>
public sealed record OrderRelation
{
    public required int TrackId { get; init; }
    public required string SensorId { get; init; }
    public RelationOutcome Outcome { get; init; }
    public RelationLimitation Limitation { get; init; }

    /// <summary>
    /// Tone frequency divided by the shaft rate: the regression slope x 60 when the speed varied, otherwise the median
    /// ratio. NaN without readings.
    /// </summary>
    public double Order { get; init; } = double.NaN;
    /// <summary>The whole-number order the outcome refers to; 0 when none fits.</summary>
    public int NearestOrder { get; init; }
    /// <summary>Meaning of <see cref="NearestOrder"/>.</summary>
    public OrderKind Kind { get; init; }
    /// <summary>For blade-pass orders: 1 = blade-pass frequency, 2 = its second harmonic ...</summary>
    public int BladeHarmonic { get; init; }

    /// <summary>Simultaneous readings used (at most about one per second, as tachometers refresh no faster).</summary>
    public int Points { get; init; }
    /// <summary>Median speed while the tone was present, RPM.</summary>
    public double MedianRpm { get; init; } = double.NaN;
    /// <summary>5th to 95th percentile range of the speed while the tone was present, percent of the median.</summary>
    public double SpeedSpanPercent { get; init; } = double.NaN;
    /// <summary>
    /// Share of the variation of the frequency explained by "frequency = order x speed" (centred R²; negative when a
    /// constant frequency fits better). NaN when the speed did not vary.
    /// </summary>
    public double RSquared { get; init; } = double.NaN;
    /// <summary>Exponent b of frequency ~ speed^b: 1 = proportional, 0 = independent. NaN when the speed did not vary.</summary>
    public double Exponent { get; init; } = double.NaN;
    /// <summary>
    /// How constant frequency / speed is: median and 90th percentile of its distance from the order, percent. A fan keeps
    /// the ratio within the error of its tachometer at every speed; a coincidence of two trends does not.
    /// </summary>
    public double RatioSpreadPercent { get; init; } = double.NaN;
    public double RatioP90Percent { get; init; } = double.NaN;
    /// <summary>Delay of the speed reading behind the sound that gave the best fit, seconds.</summary>
    public double LagSeconds { get; init; }
    /// <summary>The evidence combines several tracks heard at different constant speeds.</summary>
    public bool PooledAcrossTracks { get; init; }

    /// <summary>Frequency expected from <see cref="NearestOrder"/> and the speed reading, Hz (median).</summary>
    public double ExpectedHz { get; init; } = double.NaN;
    /// <summary>Median difference between the tone and the expectation, Hz.</summary>
    public double DeviationHz { get; init; } = double.NaN;
    /// <summary>Tolerance of the constant-speed comparison, Hz.</summary>
    public double ToleranceHz { get; init; } = double.NaN;
    /// <summary>
    /// Chance that an unrelated tone between 50 and 2000 Hz fits one of the orders tried for this sensor
    /// (research section 4). Only meaningful for <see cref="RelationOutcome.ConsistentUnconfirmed"/>.
    /// </summary>
    public double CoincidenceProbability { get; init; } = double.NaN;
    /// <summary>The tone was also there while the sensor read zero.</summary>
    public bool PresentWhileStopped { get; init; }
    /// <summary>Other speed sensors for which this tone is confirmed too: the fans ran in step and cannot be told apart.</summary>
    public IReadOnlyList<string> AlsoConfirmedFor { get; init; } = [];
}

/// <summary>Where a blade count comes from.</summary>
public enum BladeCountSource
{
    Unknown = 0,
    /// <summary>Supplied by the user.</summary>
    Given,
    /// <summary>Derived from confirmed orders.</summary>
    Inferred,
}

/// <summary>Fit of the broadband level against the speed of one fan.</summary>
public sealed record FanLawFit
{
    /// <summary>Slope of the level against log10(speed), dB per decade. Fan noise alone gives about 50 (research section 2.2).</summary>
    public double SlopeDbPerDecade { get; init; }
    /// <summary>R² of that straight line.</summary>
    public double RSquared { get; init; }
    /// <summary>R² of the model "constant background + noise growing with 50 log10(speed)", in dB.</summary>
    public double BackgroundModelRSquared { get; init; }
    /// <summary>Share of the fan in the level at the highest speed according to that model, 0 to 1.</summary>
    public double FanShareAtTopSpeed { get; init; }
    /// <summary>Frequency range summed, Hz; bands that contain a tracked tone are left out.</summary>
    public double LowHz { get; init; }
    public double HighHz { get; init; }
    public int Points { get; init; }
    /// <summary>The model describes the level and the fan dominates it at the highest speed.</summary>
    public bool FollowsFanLaw { get; init; }
}

/// <summary>What was learnt about one fan or pump.</summary>
public sealed record FanSummary
{
    public required string SensorId { get; init; }
    public SensorRole Role { get; init; }
    /// <summary>Readings above zero.</summary>
    public int Readings { get; init; }
    public double MedianRpm { get; init; } = double.NaN;
    public double MinRpm { get; init; } = double.NaN;
    public double MaxRpm { get; init; } = double.NaN;
    /// <summary>The speed changed enough to test co-variation.</summary>
    public bool SpeedVaried { get; init; }
    /// <summary>Blade count, or null when unknown.</summary>
    public int? BladeCount { get; init; }
    public BladeCountSource BladeCountSource { get; init; }
    /// <summary>Blade counts compatible with the confirmed orders when they do not settle it (for example 7 and 14).</summary>
    public IReadOnlyList<int> BladeCountCandidates { get; init; } = [];
    /// <summary>Tones confirmed for this sensor.</summary>
    public IReadOnlyList<int> ConfirmedTrackIds { get; init; } = [];
    /// <summary>Level against speed; null when the speed did not vary enough.</summary>
    public FanLawFit? FanLaw { get; init; }
    /// <summary>Other speed sensors that rose and fell together with this one.</summary>
    public IReadOnlyList<string> InStepWith { get; init; } = [];
}

/// <summary>Result of the order analysis.</summary>
public sealed record OrderAnalysis
{
    /// <summary>No speed sensors or no tones.</summary>
    public static OrderAnalysis Empty { get; } = new();

    /// <summary>One entry per speed sensor.</summary>
    public IReadOnlyList<FanSummary> Fans { get; init; } = [];
    /// <summary>One entry per tone track and speed sensor, including the negative outcomes.</summary>
    public IReadOnlyList<OrderRelation> Relations { get; init; } = [];
    /// <summary>Chance that an unrelated tone between 50 and 2000 Hz fits some order of some fan at its median speed.</summary>
    public double CoincidenceProbability { get; init; } = double.NaN;

    /// <summary>The strongest positive relation of a tone (confirmed, then following, then consistent), or null.</summary>
    public OrderRelation? BestFor(int trackId) => Relations
        .Where(r => r.TrackId == trackId && r.Outcome >= RelationOutcome.ConsistentUnconfirmed)
        .OrderByDescending(r => r.Outcome)
        .ThenByDescending(r => double.IsNaN(r.RSquared) ? double.NegativeInfinity : r.RSquared)
        .ThenBy(r => Math.Abs(r.DeviationHz / r.ExpectedHz))
        .FirstOrDefault();
}

/// <summary>Parameters of the order analysis.</summary>
public sealed record OrderOptions
{
    /// <summary>Speed change needed to test co-variation, percent (5th to 95th percentile). Origin: research section 4.</summary>
    public double MinSpeedSpanPercent { get; init; } = 5;
    /// <summary>Simultaneous readings needed. Origin: research section 4.</summary>
    public int MinPoints { get; init; } = 10;
    /// <summary>R² needed for "follows". Origin: research section 4.</summary>
    public double MinRSquared { get; init; } = 0.9;
    /// <summary>Largest distance from a whole-number order. Origin: research section 4.</summary>
    public double MaxOrderDeviation { get; init; } = 0.15;
    /// <summary>
    /// Allowance for a tachometer error of this many percent, which shifts high orders by more than
    /// <see cref="MaxOrderDeviation"/> (1 % of order 27 is 0.27). The sum never exceeds 0.3.
    /// </summary>
    public double TachometerErrorPercent { get; init; } = 1;
    /// <summary>
    /// Largest median and 90th percentile distance of frequency / speed from the order for a confirmed relation, percent.
    /// Half the step of a coarse tachometer is added. Origin: 230 true and 60 false relations of simulated PCs, the false
    /// ones made by pairing the sound of one recording with the readings of another; true ones stay below 0.9 and 2.2 in 95 %.
    /// </summary>
    public double MaxRatioSpreadPercent { get; init; } = 1;
    public double MaxRatioP90Percent { get; init; } = 2.5;
    /// <summary>Largest distance of the exponent from 1 for a confirmed relation.</summary>
    public double MaxExponentDeviation { get; init; } = 0.12;
    /// <summary>Readings needed to confirm. One change of speed gives a dozen readings, but only one coincidence is needed for it.</summary>
    public int MinConfirmPoints { get; init; } = 20;
    /// <summary>Beyond these limits (times the ones above) the tone does not follow the speed closely enough to say so.</summary>
    public double LooseFactor { get; init; } = 2;
    /// <summary>Below this exponent a tone did not follow the speed. Tuned on synthetic data.</summary>
    public double MaxUnrelatedExponent { get; init; } = 0.3;
    /// <summary>Tolerance of the constant-speed comparison, FFT bins. Origin: research section 6 ("max(2 bins, 2 %)").</summary>
    public double SnapshotBins { get; init; } = 2;
    /// <summary>Tolerance of the constant-speed comparison, percent.</summary>
    public double SnapshotPercent { get; init; } = 2;
    /// <summary>Speed difference between tracks needed to confirm an order from several constant speeds, percent.</summary>
    public double MinPooledSpanPercent { get; init; } = 10;
    /// <summary>Shortest and longest delay of the speed reading behind the sound, seconds.</summary>
    public double MinLagSeconds { get; init; } = -1;
    public double MaxLagSeconds { get; init; } = 5;
    public double LagStepSeconds { get; init; } = 0.25;
    /// <summary>Blade counts tried when none is known. Origin: research section 2.1.</summary>
    public IReadOnlyList<int> BladeCounts { get; init; } = [5, 7, 9, 11, 13];
    /// <summary>Blade-pass harmonics tried at constant speed.</summary>
    public int MaxBladeHarmonic { get; init; } = 3;
    /// <summary>Speed change needed for the fan-law fit, percent (15 % is 3 dB).</summary>
    public double MinFanLawSpanPercent { get; init; } = 15;
    /// <summary>Readings below this are treated as "stopped", RPM.</summary>
    public double StoppedRpm { get; init; } = 60;
}

/// <summary>
/// Relates tones to fan and pump speeds (research section 4). Only co-variation confirms a relation: the frequency must
/// stay proportional to the speed while the speed changes. At constant speed a match of the numbers is reported as
/// consistent but unconfirmed, with the probability that it is a coincidence.
/// </summary>
public static class OrderAnalyzer
{
    /// <param name="tones">Tone tracks and details.</param>
    /// <param name="features">The series the tones come from; its band levels are used for the fan law.</param>
    /// <param name="telemetry">Recorded sensors.</param>
    /// <param name="bladeCounts">Blade counts by sensor id, as supplied by the user.</param>
    /// <param name="defaultBladeCount">Blade count for fans without an entry; null = unknown.</param>
    /// <param name="options">Thresholds.</param>
    /// <param name="cancellationToken">Cancels the analysis.</param>
    public static OrderAnalysis Analyze(ToneTrackingResult tones, FeatureSeries features, TelemetrySeries telemetry,
        IReadOnlyDictionary<string, int>? bladeCounts = null, int? defaultBladeCount = null, OrderOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tones);
        ArgumentNullException.ThrowIfNull(features);
        ArgumentNullException.ThrowIfNull(telemetry);
        options ??= new OrderOptions();
        var sensors = SensorTrace.Speeds(telemetry);
        if (sensors.Count == 0) return OrderAnalysis.Empty;

        var smooth = tones.Details.Select(d => new SmoothTone(d)).ToArray();
        var relations = new List<OrderRelation>();
        var fans = new List<FanSummary>();
        var intervals = new List<(double, double)>();
        foreach (var sensor in sensors)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var isPump = sensor.Descriptor.Role == SensorRole.PumpRpm;
            int? given = bladeCounts is not null && bladeCounts.TryGetValue(sensor.Descriptor.Id, out var count) && count > 0 ? count
                : defaultBladeCount is > 0 && !isPump ? defaultBladeCount : null;
            var hypotheses = Hypotheses(given, isPump, options);
            var ofSensor = new OrderRelation[tones.Tracks.Count];
            for (var t = 0; t < ofSensor.Length; t++)
                ofSensor[t] = Relate(tones.Tracks[t], smooth[t], sensor, hypotheses, features.Config.BinHz, options);
            Pool(ofSensor, tones.Tracks, smooth, sensor, hypotheses, options);
            // The same order in several short stretches is as good as in one long one.
            foreach (var same in Enumerable.Range(0, ofSensor.Length).Where(t => ofSensor[t].NearestOrder > 0 && ofSensor[t].Outcome is RelationOutcome.Confirmed or RelationOutcome.FollowsSpeed).GroupBy(t => ofSensor[t].NearestOrder).ToList())
                if (same.Sum(t => ofSensor[t].Points) >= options.MinConfirmPoints)
                    foreach (var t in same) ofSensor[t] = ofSensor[t] with { Outcome = RelationOutcome.Confirmed, Limitation = RelationLimitation.None };

            var (blades, source, candidates) = InferBlades(ofSensor, given, options);
            for (var t = 0; t < ofSensor.Length; t++) ofSensor[t] = Classify(ofSensor[t], blades, hypotheses);
            relations.AddRange(ofSensor);

            var running = sensor.Values.Where(r => r >= options.StoppedRpm).Select(r => (double)r).Order().ToArray();
            var span = Span(running);
            var confirmed = ofSensor.Where(r => r.Outcome == RelationOutcome.Confirmed).ToArray();
            var summary = new FanSummary
            {
                SensorId = sensor.Descriptor.Id,
                Role = sensor.Descriptor.Role,
                Readings = running.Length,
                MedianRpm = RobustStats.PercentileSorted(running, 0.5),
                MinRpm = running.Length > 0 ? running[0] : double.NaN,
                MaxRpm = running.Length > 0 ? running[^1] : double.NaN,
                SpeedVaried = running.Length >= options.MinPoints && span >= options.MinSpeedSpanPercent,
                BladeCount = blades,
                BladeCountSource = source,
                BladeCountCandidates = candidates,
                ConfirmedTrackIds = [.. confirmed.Select(r => r.TrackId)],
                FanLaw = span >= options.MinFanLawSpanPercent
                    ? FitFanLaw(features, tones.Tracks, sensor, confirmed.Length > 0 ? RobustStats.Median([.. confirmed.Select(r => r.LagSeconds)]) : null, options)
                    : null,
                InStepWith = [.. sensors.Where(o => o != sensor && InStep(sensor, o, options)).Select(o => o.Descriptor.Id)],
            };
            fans.Add(summary);
            if (running.Length > 0) intervals.AddRange(Intervals(hypotheses, summary.MedianRpm / 60, features.Config.BinHz, options));
        }

        var shared = relations.Where(r => r.Outcome == RelationOutcome.Confirmed).GroupBy(r => r.TrackId)
            .Where(g => g.Count() > 1).ToDictionary(g => g.Key, g => g.Select(r => r.SensorId).ToArray());
        if (shared.Count > 0)
        {
            for (var i = 0; i < relations.Count; i++)
            {
                var r = relations[i];
                if (r.Outcome == RelationOutcome.Confirmed && shared.TryGetValue(r.TrackId, out var ids))
                    relations[i] = r with { AlsoConfirmedFor = [.. ids.Where(id => id != r.SensorId)] };
            }
        }

        return new OrderAnalysis { Fans = fans, Relations = relations, CoincidenceProbability = Coverage(intervals) };
    }

    private readonly record struct Hypothesis(int Order, OrderKind Kind, int BladeHarmonic);

    private static List<Hypothesis> Hypotheses(int? blades, bool isPump, OrderOptions options)
    {
        var list = new List<Hypothesis> { new(1, OrderKind.Shaft, 0) };
        // The number of vanes of a pump is rarely published; 5 to 7 are common (research section 2.3 gives only "a few hundred hertz").
        IEnumerable<int> counts = blades is { } known ? [known] : isPump ? [5, 6, 7] : options.BladeCounts;
        foreach (var b in counts)
            for (var h = 1; h <= options.MaxBladeHarmonic; h++)
                if (list.All(x => x.Order != b * h)) list.Add(new Hypothesis(b * h, OrderKind.BladePass, h));
        return list;
    }

    private static double Tolerance(double hz, double binHz, OrderOptions options) =>
        Math.Max(options.SnapshotBins * binHz, options.SnapshotPercent / 100 * hz);

    private static IEnumerable<(double, double)> Intervals(List<Hypothesis> hypotheses, double shaftHz, double binHz, OrderOptions options) =>
        hypotheses.Select(h => (h.Order * shaftHz - Tolerance(h.Order * shaftHz, binHz, options), h.Order * shaftHz + Tolerance(h.Order * shaftHz, binHz, options)));

    /// <summary>Share of 50 to 2000 Hz covered by the union of the intervals.</summary>
    private static double Coverage(IEnumerable<(double Low, double High)> intervals)
    {
        const double low = 50, high = 2000;
        double covered = 0, end = low;
        foreach (var (from, to) in intervals.OrderBy(i => i.Low))
        {
            var start = Math.Max(from, end);
            var stop = Math.Min(to, high);
            if (stop <= start) continue;
            covered += stop - start;
            end = stop;
        }

        return covered / (high - low);
    }

    private static double Span(ReadOnlySpan<double> sorted)
    {
        if (sorted.Length < 2) return 0;
        return (RobustStats.PercentileSorted(sorted, 0.95) - RobustStats.PercentileSorted(sorted, 0.05)) / RobustStats.PercentileSorted(sorted, 0.5) * 100;
    }

    private static OrderRelation Relate(ToneTrack track, SmoothTone tone, SensorTrace sensor, List<Hypothesis> hypotheses,
        double binHz, OrderOptions options)
    {
        var result = new OrderRelation { TrackId = track.Id, SensorId = sensor.Descriptor.Id };
        double[] shaft = [], hz = [];
        var fit = OriginFit.Empty;
        double lag = 0, span = 0;
        (double Span, double Lag)? steadiest = null;
        for (var candidate = options.MinLagSeconds; candidate <= options.MaxLagSeconds + 1e-9; candidate += options.LagStepSeconds)
        {
            var (x, y) = Points(tone, sensor, candidate, options.StoppedRpm);
            if (x.Length < Math.Max(2, shaft.Length * 3 / 4)) continue;
            var sorted = x.ToArray();
            Array.Sort(sorted);
            var spanHere = Span(sorted);
            var fitHere = RobustStats.FitThroughOrigin(x, y);
            // Without variation the fit cannot choose a delay; keep the one nearest to zero.
            var varied = spanHere >= options.MinSpeedSpanPercent;
            if (candidate is >= 0 and <= 3 && (steadiest is null || spanHere < steadiest.Value.Span)) steadiest = (spanHere, candidate);
            var variedBefore = span >= options.MinSpeedSpanPercent;
            var better = shaft.Length == 0 || (varied ? !variedBefore || !(fitHere.RSquared <= fit.RSquared) : !variedBefore && Math.Abs(candidate) < Math.Abs(lag));
            if (!better) continue;
            (shaft, hz, fit, lag, span) = (x, y, fitHere, candidate, spanHere);
        }

        // A speed change at the very beginning or end of a tone may lie outside it once the delay of the reading is
        // considered. A poor fit is then no evidence against the fan.
        if (!(fit.RSquared >= options.MinRSquared) && span >= options.MinSpeedSpanPercent && steadiest is { } calm && calm.Span < options.MinSpeedSpanPercent)
        {
            (shaft, hz) = Points(tone, sensor, calm.Lag, options.StoppedRpm);
            (lag, span) = (calm.Lag, calm.Span);
        }

        var stopped = StoppedPoints(tone, sensor, options.StoppedRpm);
        var silentFan = stopped >= 5;
        if (shaft.Length == 0)
        {
            return silentFan
                ? result with { Outcome = RelationOutcome.NotRelated, PresentWhileStopped = true, Points = stopped }
                : result with { Limitation = RelationLimitation.NoReadings };
        }

        var order = new double[shaft.Length];
        for (var i = 0; i < order.Length; i++) order[i] = hz[i] / shaft[i];
        result = result with
        {
            Points = shaft.Length,
            MedianRpm = 60 * RobustStats.Median(shaft),
            SpeedSpanPercent = span,
            Order = RobustStats.Median(order),
            LagSeconds = lag,
            PresentWhileStopped = silentFan,
        };
        if (silentFan) return result with { Outcome = RelationOutcome.NotRelated };

        if (span < options.MinSpeedSpanPercent || shaft.Length < options.MinPoints)
        {
            // Constant speed. A tone that moves by itself cannot belong to it.
            var sortedHz = hz.ToArray();
            Array.Sort(sortedHz);
            var toneSpan = Span(sortedHz);
            if (shaft.Length >= 5 && toneSpan >= options.MinSpeedSpanPercent && toneSpan > 2 * span)
                return result with { Outcome = RelationOutcome.NotRelated };
            return Snapshot(result with
            {
                LagSeconds = 0,
                Limitation = span < options.MinSpeedSpanPercent ? RelationLimitation.ReferenceDidNotVary : RelationLimitation.TooFewPoints,
            }, shaft, hz, hypotheses, binHz, options);
        }

        var exponent = LogSlope(shaft, hz);
        result = result with { Order = fit.Slope, RSquared = fit.RSquared, Exponent = exponent };
        if (!(fit.RSquared >= options.MinRSquared))
            return result with { Outcome = exponent <= options.MaxUnrelatedExponent ? RelationOutcome.NotRelated : RelationOutcome.Inconclusive };
        return Follow(result, shaft, hz, sensor.StepPercent, options);
    }

    private static OrderRelation Follow(OrderRelation result, double[] shaft, double[] hz, double stepPercent, OrderOptions options)
    {
        var error = new double[shaft.Length];
        for (var i = 0; i < error.Length; i++) error[i] = 100 * Math.Abs(hz[i] / (result.Order * shaft[i]) - 1);
        Array.Sort(error);
        result = result with { RatioSpreadPercent = RobustStats.PercentileSorted(error, 0.5), RatioP90Percent = RobustStats.PercentileSorted(error, 0.9) };
        bool Within(double factor) => result.RatioSpreadPercent <= factor * options.MaxRatioSpreadPercent + stepPercent / 2 && result.RatioP90Percent <= factor * options.MaxRatioP90Percent + stepPercent / 2
            && Math.Abs(result.Exponent - 1) <= factor * options.MaxExponentDeviation;
        if (!Within(options.LooseFactor)) return result with { Outcome = RelationOutcome.Inconclusive, Limitation = RelationLimitation.None };
        var nearest = (int)Math.Round(result.Order);
        var allowance = Math.Min(0.3, Math.Max(options.MaxOrderDeviation, options.TachometerErrorPercent / 100 * result.Order));
        if (nearest < 1 || Math.Abs(result.Order - nearest) > allowance || !Within(1))
            return result with { Outcome = RelationOutcome.FollowsSpeed, Limitation = RelationLimitation.None };
        return result with
        {
            Outcome = shaft.Length >= options.MinConfirmPoints ? RelationOutcome.Confirmed : RelationOutcome.FollowsSpeed,
            Limitation = shaft.Length >= options.MinConfirmPoints ? RelationLimitation.None : RelationLimitation.TooFewPoints,
            NearestOrder = nearest,
            ExpectedHz = nearest * RobustStats.Median(shaft),
            DeviationHz = MedianDeviation(shaft, hz, nearest),
        };
    }

    private static double LogSlope(double[] x, double[] y) =>
        RobustStats.FitLine(Array.ConvertAll(x, Math.Log), Array.ConvertAll(y, Math.Log)).Slope;

    private static double MedianDeviation(double[] shaft, double[] hz, int order)
    {
        var deviation = new double[shaft.Length];
        for (var i = 0; i < deviation.Length; i++) deviation[i] = hz[i] - order * shaft[i];
        return RobustStats.MedianInPlace(deviation);
    }

    /// <summary>Compares the numbers at constant speed with the hypotheses (shaft rate and blade-pass harmonics).</summary>
    private static OrderRelation Snapshot(OrderRelation result, double[] shaft, double[] hz, List<Hypothesis> hypotheses,
        double binHz, OrderOptions options)
    {
        var rate = RobustStats.Median(shaft);
        Hypothesis? best = null;
        var bestDeviation = double.PositiveInfinity;
        foreach (var h in hypotheses)
        {
            var deviation = MedianDeviation(shaft, hz, h.Order);
            if (Math.Abs(deviation) > Tolerance(h.Order * rate, binHz, options) || Math.Abs(deviation) >= Math.Abs(bestDeviation)) continue;
            (best, bestDeviation) = (h, deviation);
        }

        if (best is not { } match) return result; // not assessable: nothing fits, but other orders exist
        return result with
        {
            Outcome = RelationOutcome.ConsistentUnconfirmed,
            NearestOrder = match.Order,
            ExpectedHz = match.Order * rate,
            DeviationHz = bestDeviation,
            ToleranceHz = Tolerance(match.Order * rate, binHz, options),
            CoincidenceProbability = Coverage(Intervals(hypotheses, rate, binHz, options)),
        };
    }

    /// <summary>
    /// Confirms an order from several tones heard one after the other at different constant speeds. Fast ramps are not
    /// visible as tones, so a fan that jumps between speeds leaves exactly this picture.
    /// </summary>
    private static void Pool(OrderRelation[] relations, IReadOnlyList<ToneTrack> tracks, SmoothTone[] smooth, SensorTrace sensor,
        List<Hypothesis> hypotheses, OrderOptions options)
    {
        var open = Enumerable.Range(0, relations.Length).Where(t => relations[t].Outcome == RelationOutcome.ConsistentUnconfirmed).ToArray();
        if (open.Length < 2) return;
        (double RSquared, List<int> Members, OrderRelation Result)? best = null;
        foreach (var h in hypotheses)
        {
            var members = new List<int>();
            foreach (var t in open.OrderByDescending(t => relations[t].Points))
            {
                if (Math.Abs(relations[t].Order - h.Order) > options.SnapshotPercent / 100 * h.Order * 1.5) continue;
                if (members.Any(m => tracks[m].StartTime < tracks[t].EndTime && tracks[t].StartTime < tracks[m].EndTime)) continue;
                members.Add(t);
            }

            if (members.Count < 2) continue;
            var x = new List<double>();
            var y = new List<double>();
            foreach (var t in members)
            {
                var (sx, sy) = Points(smooth[t], sensor, 0, options.StoppedRpm);
                x.AddRange(sx);
                y.AddRange(sy);
            }

            double[] shaft = [.. x], hz = [.. y];
            var sorted = shaft.ToArray();
            Array.Sort(sorted);
            var span = Span(sorted);
            if (shaft.Length < options.MinPoints || span < options.MinPooledSpanPercent) continue;
            var fit = RobustStats.FitThroughOrigin(shaft, hz);
            if (!(fit.RSquared >= options.MinRSquared) || (best is { } b && b.RSquared >= fit.RSquared)) continue;
            var pooled = Follow(relations[members[0]] with
            {
                Order = fit.Slope,
                RSquared = fit.RSquared,
                Exponent = LogSlope(shaft, hz),
                SpeedSpanPercent = span,
                PooledAcrossTracks = true,
            }, shaft, hz, sensor.StepPercent, options);
            if (pooled.Outcome == RelationOutcome.Confirmed && pooled.NearestOrder == h.Order) best = (fit.RSquared, members, pooled);
        }

        if (best is not { } found) return;
        foreach (var t in found.Members)
        {
            var own = relations[t];
            relations[t] = found.Result with { TrackId = own.TrackId, Points = own.Points, MedianRpm = own.MedianRpm, ExpectedHz = found.Result.NearestOrder * own.MedianRpm / 60 };
        }

        Pool(relations, tracks, smooth, sensor, hypotheses, options); // other orders of the same fan
    }

    private static (int? Blades, BladeCountSource Source, IReadOnlyList<int> Candidates) InferBlades(OrderRelation[] relations, int? given, OrderOptions options)
    {
        if (given is not null) return (given, BladeCountSource.Given, []);
        // Orders 1 to 3 belong to the shaft, 4, 8 and 12 to the motor (research section 2.1).
        var orders = relations.Where(r => r.Outcome == RelationOutcome.Confirmed && r.NearestOrder > 4 && r.NearestOrder is not (8 or 12))
            .Select(r => r.NearestOrder).Distinct().Order().ToArray();
        if (orders.Length == 0) return (null, BladeCountSource.Unknown, []);

        var divisor = orders.Aggregate(RobustStats.Gcd);
        if (orders.Length > 1 && divisor > 4) return (divisor, BladeCountSource.Inferred, []);
        if (options.BladeCounts.Contains(orders[0])) return (orders[0], BladeCountSource.Inferred, []);
        // A single high order may be the blade count itself or a harmonic whose fundamental was too weak.
        var candidates = Enumerable.Range(1, options.MaxBladeHarmonic).Where(h => orders[0] % h == 0 && orders[0] / h > 4)
            .Select(h => orders[0] / h).Order().ToArray();
        return candidates.Length == 1 ? (candidates[0], BladeCountSource.Inferred, []) : (null, BladeCountSource.Unknown, candidates);
    }

    private static OrderRelation Classify(OrderRelation relation, int? blades, List<Hypothesis> hypotheses)
    {
        var order = relation.NearestOrder;
        if (order == 0) return relation;
        if (blades is { } b && order % b == 0) return relation with { Kind = OrderKind.BladePass, BladeHarmonic = order / b };
        if (order <= 3) return relation with { Kind = OrderKind.Shaft };
        if (relation.Outcome == RelationOutcome.ConsistentUnconfirmed)
        {
            var match = hypotheses.First(h => h.Order == order);
            // Once the blade count is known from confirmed tones, other blade numbers are no longer plausible.
            return blades is null
                ? relation with { Kind = match.Kind, BladeHarmonic = match.BladeHarmonic }
                : relation with { Outcome = RelationOutcome.NotAssessable, NearestOrder = 0, ExpectedHz = double.NaN, DeviationHz = double.NaN, CoincidenceProbability = double.NaN };
        }

        return relation with { Kind = order is 4 or 8 or 12 ? OrderKind.Commutation : OrderKind.Other };
    }

    /// <summary>Pairs of shaft rate (Hz) and tone frequency, with the reading delayed by <paramref name="lag"/>.</summary>
    private static (double[] Shaft, double[] Hz) Points(SmoothTone tone, SensorTrace sensor, double lag, double stoppedRpm)
    {
        var shaft = new List<double>();
        var hz = new List<double>();
        var first = SeriesMath.LowerBound(sensor.Time, tone.StartTime + lag);
        for (var i = first; i < sensor.Time.Length && sensor.Time[i] - lag <= tone.EndTime; i++)
        {
            var f = tone.At(sensor.Time[i] - lag);
            if (double.IsNaN(f) || sensor.Values[i] < stoppedRpm) continue;
            shaft.Add(sensor.Values[i] / 60.0);
            hz.Add(f);
        }

        return ([.. shaft], [.. hz]);
    }

    /// <summary>Readings with the tone present while the fan had been at rest for a while.</summary>
    private static int StoppedPoints(SmoothTone tone, SensorTrace sensor, double stoppedRpm)
    {
        const double margin = 4; // run-down, start-up and the delay of the reading
        var count = 0;
        for (var i = 0; i < sensor.Time.Length;)
        {
            var end = i;
            while (end < sensor.Time.Length && sensor.Values[end] < stoppedRpm) end++;
            for (var k = i; k < end; k++)
            {
                var afterStop = i == 0 || sensor.Time[k] - sensor.Time[i] > margin;
                var beforeStart = end == sensor.Time.Length || sensor.Time[end] - sensor.Time[k] > margin;
                if (afterStop && beforeStart && !double.IsNaN(tone.At(sensor.Time[k]))) count++;
            }

            i = end + 1;
        }

        return count;
    }
    private static bool InStep(SensorTrace a, SensorTrace b, OrderOptions options)
    {
        var x = new List<double>();
        var y = new List<double>();
        for (var i = 0; i < a.Time.Length; i++)
        {
            var other = SeriesMath.Interpolate(b.Time, b.Values, a.Time[i], 5, 1);
            if (double.IsNaN(other)) continue;
            x.Add(a.Values[i]);
            y.Add(other);
        }

        if (x.Count < options.MinPoints || Span([.. x.Order()]) < options.MinSpeedSpanPercent || Span([.. y.Order()]) < options.MinSpeedSpanPercent) return false;
        var fit = RobustStats.FitLine(x.ToArray(), y.ToArray());
        return fit.Slope > 0 && fit.RSquared >= options.MinRSquared;
    }

    private static FanLawFit? FitFanLaw(FeatureSeries features, IReadOnlyList<ToneTrack> tracks, SensorTrace sensor, double? lag, OrderOptions options)
    {
        const double lowHz = 200, highHz = 8000, halfWindow = 0.5;
        var bands = new List<int>();
        for (var b = 0; b < Math.Min(features.Config.Bands.Count, features.BandDb.Length); b++)
        {
            var band = features.Config.Bands[b];
            if (band.LowHz < lowHz * 0.99 || band.HighHz > highHz * 1.2) continue;
            // A blade tone passes through several bands during a ramp and would add its own level changes.
            if (tracks.Any(t => t.Duration >= 5 && t.MinHz < band.HighHz && t.MaxHz >= band.LowHz)) continue;
            bands.Add(b);
        }

        if (bands.Count < 3) return null;
        FanLawFit? best = null;
        double[] lags = lag is { } given ? [given] : [0, 1, 2, 3];
        foreach (var delay in lags)
        {
            var x = new List<double>();
            var y = new List<double>();
            for (var i = 0; i < sensor.Time.Length; i++)
            {
                if (sensor.Values[i] < options.StoppedRpm) continue;
                var (from, to) = SeriesMath.IndexRange(features.Time, sensor.Time[i] - delay - halfWindow, sensor.Time[i] - delay + halfWindow);
                if (to - from < 3) continue;
                double power = 0;
                var values = new double[to - from];
                foreach (var b in bands)
                {
                    // The median of the second ignores clicks; summing band medians keeps the total additive.
                    for (var k = from; k < to; k++) values[k - from] = features.BandDb[b][k];
                    var median = RobustStats.MedianInPlace(values);
                    if (double.IsFinite(median)) power += Db.ToPower(median);
                }

                if (power <= 1e-15) continue;
                x.Add(sensor.Values[i]);
                y.Add(10 * Math.Log10(power));
            }

            if (x.Count < options.MinPoints) continue;
            var fit = FitLevels([.. x], [.. y], features.Config.Bands[bands[0]].LowHz, features.Config.Bands[bands[^1]].HighHz);
            if (best is null || fit.BackgroundModelRSquared > best.BackgroundModelRSquared) best = fit;
        }

        return best;
    }

    private static FanLawFit FitLevels(double[] rpm, double[] levelDb, double lowHz, double highHz)
    {
        var line = RobustStats.FitLine(rpm.Select(Math.Log10).ToArray(), levelDb);

        // Background + fan: P = a + b (n / n_max)^5 with a, b >= 0. Weighting with 1 / P² fits relative errors, i.e. dB.
        var top = rpm.Max();
        double s11 = 0, s12 = 0, s22 = 0, t1 = 0, t2 = 0;
        for (var i = 0; i < rpm.Length; i++)
        {
            var p = Db.ToPower(levelDb[i]);
            var u = 1 / p;
            var v = Math.Pow(rpm[i] / top, 5) / p;
            s11 += u * u;
            s12 += u * v;
            s22 += v * v;
            t1 += u;
            t2 += v;
        }

        var determinant = s11 * s22 - s12 * s12;
        var background = determinant > 0 ? (t1 * s22 - t2 * s12) / determinant : 0;
        var fan = determinant > 0 ? (t2 * s11 - t1 * s12) / determinant : 0;
        if (background < 0) (background, fan) = (0, t2 / s22);
        if (fan < 0) (background, fan) = (t1 / s11, 0);

        var mean = RobustStats.Mean(levelDb);
        double residual = 0, variation = 0;
        for (var i = 0; i < rpm.Length; i++)
        {
            var model = 10 * Math.Log10(background + fan * Math.Pow(rpm[i] / top, 5));
            residual += (levelDb[i] - model) * (levelDb[i] - model);
            variation += (levelDb[i] - mean) * (levelDb[i] - mean);
        }

        var modelFit = variation > 0 ? 1 - residual / variation : 0;
        var share = background + fan > 0 ? fan / (background + fan) : 0;
        return new FanLawFit
        {
            SlopeDbPerDecade = line.Slope,
            RSquared = line.RSquared,
            BackgroundModelRSquared = modelFit,
            FanShareAtTopSpeed = share,
            LowHz = lowHz,
            HighHz = highHz,
            Points = rpm.Length,
            FollowsFanLaw = modelFit >= 0.7 && share >= 0.5,
        };
    }

    /// <summary>Tone frequency on a fine uniform grid, smoothed over one second, with gaps left open.</summary>
    private sealed class SmoothTone
    {
        private const double Step = 0.25;
        private const double HalfWindow = 0.5;
        private readonly float[] _hz;

        public SmoothTone(ToneTrackDetail detail)
        {
            StartTime = detail.Times.Length > 0 ? detail.Times[0] : 0;
            EndTime = detail.Times.Length > 0 ? detail.Times[^1] : -1;
            var count = detail.Times.Length > 0 ? (int)Math.Floor((EndTime - StartTime) / Step) + 1 : 0;
            _hz = new float[count];
            for (var i = 0; i < count; i++)
            {
                var t = StartTime + i * Step;
                var (from, to) = SeriesMath.IndexRange(detail.Times, t - HalfWindow, t + HalfWindow);
                _hz[i] = to - from >= 3 ? (float)RobustStats.MedianOfFinite(detail.Hz.AsSpan(from, to - from)) : float.NaN;
            }
        }

        public double StartTime { get; }
        public double EndTime { get; }

        public double At(double time)
        {
            var position = (time - StartTime) / Step;
            if (!(position >= 0)) return double.NaN;
            var i = (int)position;
            if (i >= _hz.Length) return double.NaN;
            if (i == _hz.Length - 1) return _hz[i];
            return _hz[i] + (_hz[i + 1] - _hz[i]) * (position - i);
        }
    }
}
