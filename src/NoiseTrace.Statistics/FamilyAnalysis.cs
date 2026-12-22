namespace NoiseTrace.Statistics;

/// <summary>
/// Tests several sound features against several sensors of one recording and grades every pair. This is the entry point
/// for the diagnosis layer. Stateless and thread-safe; runs on the calling thread.
/// </summary>
/// <remarks>
/// The correction for multiple testing covers every assessable pair that is passed in, so pass only features that stand
/// out in the sound and sensors that are worth asking about (at most about 8 of each), and choose the features without
/// looking at the sensors.
/// </remarks>
public static class FamilyAnalysis
{
    /// <summary>
    /// Fewest cells with data in both series. The sound at repeated changes of a sensor can be judged from here on: what counts there is how often it changed, not how
    /// long the recording is.
    /// </summary>
    public const int MinSamples = 60;
    /// <summary>Fewest cells for a judgement from the course alone: slow drift is removed with a window of two minutes, and shifted copies need room.</summary>
    public const int MinCorrelationSamples = 120;
    /// <summary>Smallest share of the recording with data in both series.</summary>
    public const double MinCoverage = 0.7;

    /// <summary>Below this many cells the stretches compared at a change are shorter, so that enough shifted copies fit in.</summary>
    private const int ShortRecording = 160;
    /// <summary>Longer recordings have room for enough shifted copies.</summary>
    private const int PlainRepeatBelow = 300;
    private const int DriftWindow = 121;
    private const int MinDwell = 10;

    public static FamilyResult Run(IReadOnlyList<FeatureSeries> features, IReadOnlyList<SensorSeries> sensors, FamilyOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(features);
        ArgumentNullException.ThrowIfNull(sensors);
        options ??= new FamilyOptions();
        CheckUnique(features.Select(f => f.Id), nameof(features));
        CheckUnique(sensors.Select(s => s.Id), nameof(sensors));
        if (options.Guided is { } guided && sensors.All(s => s.Id != guided.SensorId))
            throw new ArgumentException("The guided test names a sensor that is not part of the analysis.", nameof(options));

        var grid = GridFor(features, options);
        var f = features.Select(x => new Feature(x, grid)).ToArray();
        var s = sensors.Select(x => new Sensor(x, grid)).ToArray();

        var pairs = new Pair[f.Length * s.Length];
        for (var i = 0; i < f.Length; i++)
            for (var j = 0; j < s.Length; j++)
                pairs[i * s.Length + j] = Test(f[i], s[j], grid, options);

        AdjustForFamily(pairs);
        foreach (var p in pairs) Grading.GradeAlone(p);

        var relations = SensorRelations.Between(s);
        var groups = new List<SensorGroup>();
        for (var i = 0; i < f.Length; i++)
            Confounding.Resolve(f[i], pairs.AsSpan(i * s.Length, s.Length), relations, groups);

        return new FamilyResult
        {
            Grid = grid,
            Pairs = [.. pairs.Select(p => p.Result)],
            Groups = groups,
            Comparisons = pairs.Count(p => p.Assessable),
        };
    }

    private static TimeGrid GridFor(IReadOnlyList<FeatureSeries> features, FamilyOptions options)
    {
        var withData = features.Where(x => x.Times.Length > 0).ToArray();
        var start = options.Start ?? (withData.Length == 0 ? 0 : withData.Min(x => x.Times[0]));
        var end = options.End ?? (withData.Length == 0 ? start : withData.Max(x => x.Times[^1]));
        if (!double.IsFinite(start) || !double.IsFinite(end)) throw new ArgumentException("The time range must be finite.", nameof(options));
        return TimeGrid.Covering(start, end);
    }

    private static void CheckUnique(IEnumerable<string> ids, string parameter)
    {
        if (!ids.All(new HashSet<string>().Add)) throw new ArgumentException("Ids must be unique.", parameter);
    }

    private static Pair Test(Feature feature, Sensor sensor, TimeGrid grid, FamilyOptions options)
    {
        var samples = 0;
        for (var i = 0; i < grid.Count; i++)
            if (!double.IsNaN(feature.Raw[i]) && !double.IsNaN(sensor.Raw[i])) samples++;
        var coverage = grid.Count == 0 ? 0 : samples / (double)grid.Count;
        var pair = new Pair(feature, sensor)
        {
            Result = new PairResult
            {
                FeatureId = feature.Id,
                SensorId = sensor.Id,
                SampleCount = samples,
                Coverage = coverage,
                SensorRange = sensor.Range,
                RequiredSensorRange = sensor.RequiredRange,
                FeatureRange = feature.Range,
                RequiredFeatureRange = feature.Scale.Unit,
                EventThreshold = sensor.States.Threshold,
            },
        };
        var reason = sensor.ValidCount == 0 ? EvidenceReason.SensorUnavailable
            : grid.Count < MinSamples ? EvidenceReason.TooFewSamples
            : coverage < MinCoverage ? EvidenceReason.TooMuchMissingData
            : samples < MinSamples ? EvidenceReason.TooFewSamples
            : !sensor.Varied ? EvidenceReason.SensorDidNotVary
            : EvidenceReason.None;
        if (reason != EvidenceReason.None)
        {
            pair.Result = pair.Result with { Reason = reason };
            return pair;
        }

        // With fewer than three changes, timing is the only thing that speaks against coincidence: look closer.
        var events = new EventOptions { Guard = sensor.Profile.Guard };
        var usable = EventTest.UsableTransitions(grid.Count, sensor.States.Transitions, events, sensor.Prepared);
        // Short recordings leave room for hardly any shifted copies with the long window.
        if (usable.Count < 3 || grid.Count < ShortRecording)
        {
            events = events with { MaxWindow = 10 };
            usable = EventTest.UsableTransitions(grid.Count, sensor.States.Transitions, events, sensor.Prepared);
        }
        var eventResult = EventTest.Run(feature.Prepared, sensor.States.Transitions.Count, usable, events);

        pair.Result = pair.Result with { Events = eventResult };
        if (!(feature.Range >= feature.Scale.Unit))
        {
            // A sound that stayed the same through many clear changes of the sensor is an answer, not a lack of data.
            pair.Assessable = Grading.ShowsNoEffect(eventResult, feature.Scale);
            pair.Result = pair.Result with { Reason = pair.Assessable ? EvidenceReason.None : EvidenceReason.FeatureDidNotVary };
            return pair;
        }

        pair.Assessable = true;
        var correlation = AssociationTest.Run(sensor.Prepared, feature.Prepared, new AssociationOptions
        {
            MaxLag = sensor.Profile.MaxLag,
            DriftWindow = DriftWindow,
            Seed = SeededRandom.DeriveSeed(options.Seed, feature.Id + "\n" + sensor.Id),
        });
        pair.Result = pair.Result with
        {
            Correlation = correlation,
            SectionCorrelations = correlation.Computed ? AssociationTest.Sections(sensor.Prepared, feature.Prepared, correlation.Lag, 5) : [],
            Profile = sensor.Profile.MayResonate ? ProfileTest.Run(sensor.Raw, feature.Prepared) : null,
        };
        if (options.Guided is { } guided && guided.SensorId == sensor.Id)
        {
            pair.Result = pair.Result with
            {
                Guided = RandomisationTest.Run(feature.Raw, grid, guided.Blocks, guided.SettleSeconds),
            };
        }
        return pair;
    }

    /// <summary>
    /// Idle, busy, idle, busy: when a few changes are evenly spaced, a copy that is moved by one round fits again, and the shift test can never succeed, however clear
    /// the sound is. Then it is enough that the sound changed at every single one of at least four changes, in the same direction, and by much more than it varies.
    /// </summary>
    private static bool IsPlainRepeat(Pair pair) =>
        pair.Feature.Raw.Length < PlainRepeatBelow && pair.Result.Events is { Count: >= 4, Inconsistent: 0 } e && e.Count == e.TransitionsSeen
        && Math.Abs(e.NetDelta) >= pair.Feature.Scale.Moderate && e.ScatterPValue <= 0.01;

    /// <summary>
    /// Corrects for the number of tests. Both tests of every pair form one family, so that a pair cannot pass by having
    /// two tries.
    /// </summary>
    /// <remarks>
    /// The correction is applied to the p-values whose resolution is not limited (effective sample size, scatter between
    /// transitions); the shift tests must pass in addition. A shift test alone cannot carry a correction: 10 minutes
    /// offer about 500 shifts, so after 64 comparisons its smallest p-value would be 0.12. Pooling the shifts of all pairs
    /// (max-statistic) does not help either, because the true pattern widens its own null distribution: in simulation it
    /// confirmed a 6 dB change among 64 pairs at p = 0.01 in 75 % of recordings, against 100 % for the rule used here, and
    /// let more coincidences through (15 % against 8 % of recordings with 64 unrelated on/off pairs).
    /// </remarks>
    private static void AdjustForFamily(Pair[] pairs)
    {
        var p = new double[2 * pairs.Length];
        for (var i = 0; i < pairs.Length; i++)
        {
            p[2 * i] = pairs[i].Result.Correlation?.EffectiveSamplePValue ?? double.NaN;
            p[2 * i + 1] = pairs[i].Result.Events?.ScatterPValue ?? double.NaN;
        }
        var holm = MultipleTesting.Holm(p);
        var fdr = MultipleTesting.BenjaminiHochberg(p);
        var withEvents = pairs.Count(x => x.Result.Events is { Count: > 0 });
        for (var i = 0; i < pairs.Length; i++)
        {
            var events = pairs[i].Result.Events;
            // Fewer than three changes have no scatter to judge; the plain Bonferroni correction remains.
            var plain = events is { Count: > 0 } ? Math.Min(1, withEvents * events.PValue) : double.NaN;
            var shifted = events?.PValue ?? double.NaN;
            if (IsPlainRepeat(pairs[i])) shifted = 0;
            pairs[i].Result = pairs[i].Result with
            {
                CorrelationHolmP = holm[2 * i],
                CorrelationFdrP = fdr[2 * i],
                EventHolmP = double.IsNaN(holm[2 * i + 1]) ? plain : Math.Max(shifted, holm[2 * i + 1]),
                EventFamilyP = double.IsNaN(fdr[2 * i + 1]) ? plain : Math.Max(shifted, fdr[2 * i + 1]),
            };
        }

        // The guided test is a planned experiment of its own: it is corrected over the sound features it was run for.
        var guided = pairs.Where(x => x.Result.Guided is not null).ToArray();
        var guidedHolm = MultipleTesting.Holm(guided.Select(x => x.Result.Guided!.ScatterPValue).ToArray());
        for (var i = 0; i < guided.Length; i++)
            guided[i].Result = guided[i].Result with { GuidedFamilyP = Math.Max(guided[i].Result.Guided!.PValue, guidedHolm[i]) };
    }
}
/// <summary>Working state of one pair while the family is analysed.</summary>
internal sealed class Pair(Feature feature, Sensor sensor)
{
    public Feature Feature { get; } = feature;
    public Sensor Sensor { get; } = sensor;
    public required PairResult Result { get; set; }
    public bool Assessable { get; set; }
}

/// <summary>Sizes a change must have, in feature units: one unit is the smallest change that matters to a listener.</summary>
internal readonly record struct EffectScale(double Unit)
{
    public double Weak => Unit;
    public double Moderate => 3 * Unit;
    public double ModerateLow => Unit;
    public double Strong => 6 * Unit;
    public double StrongLow => 3 * Unit;
}

internal sealed class Feature
{
    public Feature(FeatureSeries series, TimeGrid grid)
    {
        Id = series.Id;
        Raw = GridAligner.AlignFeature(series.Times, series.Values, grid).Values;
        Prepared = new PreparedSeries(Raw, 121);
        Range = Robust.Range(Raw);
        Scale = new EffectScale(series.Kind == FeatureKind.FrequencyHz ? 0.015 * Robust.Median(Raw) : 1);
    }

    public string Id { get; }
    public double[] Raw { get; }
    public PreparedSeries Prepared { get; }
    public double Range { get; }
    public EffectScale Scale { get; }
}

/// <summary>Per-quantity settings; see the table in README.md.</summary>
internal readonly record struct SensorProfile(int MaxLag, int Guard, double AbsoluteRange, double RelativeRange, bool MayResonate = false)
{
    public static SensorProfile For(SensorQuantity quantity) => quantity switch
    {
        SensorQuantity.Load => new(5, 2, 20, 0),
        SensorQuantity.Power => new(5, 2, 10, 0.15),
        SensorQuantity.Clock => new(5, 2, 200, 0.1),
        SensorQuantity.FanSpeed => new(15, 8, 150, 0.1, true),
        SensorQuantity.FanDuty => new(15, 8, 10, 0, true),
        SensorQuantity.Temperature => new(30, 20, 5, 0),
        SensorQuantity.State => new(5, 2, 0, 0),
        _ => new(5, 2, 0, 0.1),
    };
}

internal sealed class Sensor
{
    public Sensor(SensorSeries series, TimeGrid grid)
    {
        Id = series.Id;
        Profile = SensorProfile.For(series.Quantity);
        var isState = series.Quantity == SensorQuantity.State;
        var aligned = GridAligner.AlignSensor(series.Times, series.Values, grid,
            isState ? SensorInterpolation.Hold : SensorInterpolation.Linear, series.AveragingSeconds);
        Raw = aligned.Values;
        ValidCount = aligned.ValidCount;
        Prepared = new PreparedSeries(Raw, 121);

        var sorted = Robust.SortedValid(Raw);
        var distinct = 0;
        for (var i = 0; i < sorted.Length && distinct < 8; i++)
            if (i == 0 || sorted[i] != sorted[i - 1]) distinct++;
        if (sorted.Length == 0)
        {
            States = new StateSegmentation();
            return;
        }
        Range = isState ? sorted[^1] - sorted[0] : Robust.PercentileOfSorted(sorted, 95) - Robust.PercentileOfSorted(sorted, 5);
        // Power is judged against its peak, fan speed against its typical value, anything else against its largest magnitude.
        var reference = series.Quantity == SensorQuantity.FanSpeed
            ? Robust.PercentileOfSorted(sorted, 50)
            : Math.Max(Math.Abs(Robust.PercentileOfSorted(sorted, 5)), Math.Abs(Robust.PercentileOfSorted(sorted, 95)));
        RequiredRange = Math.Max(Profile.AbsoluteRange, Profile.RelativeRange * reference);
        States = StateSegmentation.Split(Raw, 10, isState || distinct == 2);
        // A sensor that only shows a few values (a state, or a coarse reading) must have held two of them for a while;
        // otherwise it may just be flickering between neighbouring readings.
        Varied = Range > 0 && Range >= RequiredRange && (distinct >= 8 || States.Transitions.Count > 0);
    }

    public string Id { get; }
    public SensorProfile Profile { get; }
    public double[] Raw { get; }
    public int ValidCount { get; }
    public PreparedSeries Prepared { get; }
    public StateSegmentation States { get; }
    public double Range { get; } = double.NaN;
    public double RequiredRange { get; } = double.NaN;
    public bool Varied { get; }
}
