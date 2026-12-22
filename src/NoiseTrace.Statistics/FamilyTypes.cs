namespace NoiseTrace.Statistics;

/// <summary>What a sound feature measures; decides the size a change must have to matter.</summary>
public enum FeatureKind
{
    /// <summary>A level in dB. Changes of 1, 3 and 6 dB are the floors for weak, moderate and strong evidence.</summary>
    LevelDb,
    /// <summary>A tone frequency in Hz. The floors are 1.5 %, 4.5 % and 9 % of its median.</summary>
    FrequencyHz,
}

/// <summary>What a sensor measures; decides lag range, settling time, interpolation and how much it must vary.</summary>
public enum SensorQuantity
{
    /// <summary>Load in percent.</summary>
    Load,
    /// <summary>Power in watts.</summary>
    Power,
    /// <summary>Clock frequency in MHz.</summary>
    Clock,
    /// <summary>Fan speed in RPM.</summary>
    FanSpeed,
    /// <summary>Fan control value in percent.</summary>
    FanDuty,
    /// <summary>Temperature in degrees Celsius.</summary>
    Temperature,
    /// <summary>On/off or otherwise discrete: charger connected, power plan.</summary>
    State,
    /// <summary>Anything else (voltage, throughput, frame rate).</summary>
    Other,
}

/// <summary>How well the recording supports "this sound changes together with this sensor". Numeric values are stable.</summary>
public enum EvidenceLevel
{
    /// <summary>The data cannot answer the question; says nothing about the relationship.</summary>
    NotAssessable = -2,
    /// <summary>Testable, but neither a relationship nor its absence could be shown.</summary>
    Inconclusive = -1,
    /// <summary>A relationship of moderate size would have been visible and was not.</summary>
    None = 0,
    Weak = 1,
    Moderate = 2,
    Strong = 3,
}

/// <summary>Why a pair was not assessable, stayed inconclusive or was held at "weak".</summary>
public enum EvidenceReason
{
    /// <summary>Nothing to explain.</summary>
    None,

    // Not assessable
    SensorUnavailable,
    TooFewSamples,
    TooMuchMissingData,
    SensorDidNotVary,
    FeatureDidNotVary,

    // Inconclusive
    /// <summary>The tests found no clear pattern, but the data are not good enough to exclude one either.</summary>
    NoClearPattern,
    /// <summary>The similarity exists only in changes slower than about two minutes, which one recording cannot confirm.</summary>
    SlowDriftOnly,
    /// <summary>The sound follows this sensor and others that moved together with it; see the group.</summary>
    CannotSeparate,
    /// <summary>Once another sensor is taken into account, this one adds nothing.</summary>
    ExplainedByOtherSensor,

    // Weak
    /// <summary>The pattern was seen at fewer than three changes of the sensor. Repeating it is the way to find out.</summary>
    SeenTooFewTimes,
}

/// <summary>Which analysis carries the level.</summary>
public enum EvidenceBasis
{
    None,
    /// <summary>Sound and sensor vary together continuously (<see cref="PairResult.Correlation"/>).</summary>
    Correlation,
    /// <summary>The sound changes when the sensor switches (<see cref="PairResult.Events"/>).</summary>
    Events,
    /// <summary>Randomised on/off test run by the app (<see cref="PairResult.Guided"/>).</summary>
    GuidedTest,
    /// <summary>The sound peaks at one sensor value (<see cref="PairResult.Profile"/>); never above weak.</summary>
    Profile,
}

/// <summary>A sound feature over time.</summary>
/// <param name="Id">Unique name, returned in the results.</param>
/// <param name="Times">Ascending times in seconds on the session clock.</param>
/// <param name="Values">One value per time; NaN where the feature was not measurable (tone absent).</param>
/// <param name="Kind">Level or frequency.</param>
public sealed record FeatureSeries(string Id, double[] Times, double[] Values, FeatureKind Kind = FeatureKind.LevelDb);

/// <summary>A hardware sensor over time.</summary>
/// <param name="Id">Unique name, returned in the results.</param>
/// <param name="Times">Ascending times in seconds on the same clock as the features.</param>
/// <param name="Values">One reading per time; NaN where the sensor did not answer.</param>
/// <param name="Quantity">What it measures.</param>
public sealed record SensorSeries(string Id, double[] Times, double[] Values, SensorQuantity Quantity)
{
    /// <summary>Length of the window the sensor averages over before reporting, if known.</summary>
    public double AveragingSeconds { get; init; }

    /// <summary>
    /// A two-state series from switching events (charger plugged in or out, a load started by a guided test), for sources
    /// that report changes instead of readings.
    /// </summary>
    /// <param name="id">Unique name.</param>
    /// <param name="events">Time and new state of each change, in time order.</param>
    /// <param name="start">Start of the recording.</param>
    /// <param name="end">End of the recording.</param>
    public static SensorSeries FromEvents(string id, IReadOnlyList<(double Time, bool On)> events, double start, double end)
    {
        ArgumentNullException.ThrowIfNull(events);
        var times = new List<double>();
        var values = new List<double>();
        var next = 0;
        var on = events.Count > 0 && !events[0].On; // before the first change the opposite state was active
        for (var t = start; t <= end; t += 0.5)
        {
            while (next < events.Count && events[next].Time <= t) on = events[next++].On;
            times.Add(t);
            values.Add(on ? 1 : 0);
        }
        return new SensorSeries(id, [.. times], [.. values], SensorQuantity.State);
    }
}

/// <summary>A guided on/off test that ran during the recording.</summary>
/// <param name="SensorId">The sensor whose load was switched.</param>
/// <param name="Blocks">The blocks in the order drawn by <see cref="RandomisationTest.ProposeOrder"/>.</param>
/// <param name="SettleSeconds">Ignored time at the start of each block.</param>
public sealed record GuidedSchedule(string SensorId, IReadOnlyList<GuidedBlock> Blocks, double SettleSeconds = 5);

/// <summary>Settings of <see cref="FamilyAnalysis"/>.</summary>
public sealed record FamilyOptions
{
    /// <summary>Analysed time range; by default from the first to the last feature frame.</summary>
    public double? Start { get; init; }
    /// <inheritdoc cref="Start"/>
    public double? End { get; init; }
    public GuidedSchedule? Guided { get; init; }
    /// <summary>Same data and same seed give the same result on every machine.</summary>
    public ulong Seed { get; init; } = 1;
}

/// <summary>The graded relationship between one sound feature and one sensor, with every number behind the grade.</summary>
public sealed record PairResult
{
    public required string FeatureId { get; init; }
    public required string SensorId { get; init; }

    /// <summary>
    /// What may be said about this sensor on its own. A sensor that could not be told apart from others is
    /// <see cref="EvidenceLevel.Inconclusive"/> here; the level then belongs to its <see cref="SensorGroup"/>.
    /// </summary>
    public EvidenceLevel Level { get; init; } = EvidenceLevel.NotAssessable;
    public EvidenceReason Reason { get; init; }
    public EvidenceBasis Basis { get; init; }

    /// <summary>The level the pair reached before other sensors were considered.</summary>
    public EvidenceLevel OwnLevel { get; init; } = EvidenceLevel.NotAssessable;
    /// <summary>The other sensors that cannot be told apart from this one; empty when it stands alone.</summary>
    public IReadOnlyList<string> GroupSensorIds { get; init; } = [];
    /// <summary>The sensor that explains this relationship, with <see cref="EvidenceReason.ExplainedByOtherSensor"/>.</summary>
    public string? ExplainedBySensorId { get; init; }

    /// <summary>
    /// +1 when the sound rises with the sensor, -1 when it falls, by the analysis that carries the level; 0 without one and
    /// for a <see cref="EvidenceBasis.Profile"/>, which has no direction.
    /// </summary>
    public int Direction => Basis switch
    {
        EvidenceBasis.Correlation => Math.Sign(Correlation!.PeakSpearman),
        EvidenceBasis.Events => Math.Sign(Events!.NetDelta),
        EvidenceBasis.GuidedTest => Math.Sign(Guided!.Delta),
        _ => 0,
    };

    /// <summary>Cells in which both series hold data, and their share of the recording.</summary>
    public int SampleCount { get; init; }
    /// <inheritdoc cref="SampleCount"/>
    public double Coverage { get; init; }
    /// <summary>Robust range (P95 - P5; full range for states) of the sensor and what it had to reach to be assessed.</summary>
    public double SensorRange { get; init; } = double.NaN;
    /// <inheritdoc cref="SensorRange"/>
    public double RequiredSensorRange { get; init; } = double.NaN;
    /// <summary>Robust range (P95 - P5) of the feature and what it had to reach to be assessed.</summary>
    public double FeatureRange { get; init; } = double.NaN;
    /// <inheritdoc cref="FeatureRange"/>
    public double RequiredFeatureRange { get; init; } = double.NaN;
    /// <summary>Sensor value that separates the low from the high state in the event test.</summary>
    public double EventThreshold { get; init; } = double.NaN;

    /// <summary>Continuous test; null when the pair was not assessable.</summary>
    public AssociationTestResult? Correlation { get; init; }
    /// <summary>Before/after test; null when the pair was not assessable.</summary>
    public EventTestResult? Events { get; init; }
    /// <summary>Guided test; null unless this sensor was the one switched.</summary>
    public RandomisationTestResult? Guided { get; init; }
    /// <summary>Binned profile; only computed for fans.</summary>
    public ProfileTestResult? Profile { get; init; }

    /// <summary>Rank correlation at the observed lag within each fifth of the recording (repeat check for sensors that vary all the time).</summary>
    public IReadOnlyList<double> SectionCorrelations { get; init; } = [];

    /// <summary>Family-wise (Holm) adjusted effective-sample p-value; needed for "strong".</summary>
    public double CorrelationHolmP { get; init; } = double.NaN;
    /// <summary>False-discovery-rate (Benjamini-Hochberg) adjusted effective-sample p-value; needed for "moderate".</summary>
    public double CorrelationFdrP { get; init; } = double.NaN;
    /// <summary>
    /// Event p-value after correction over all tests: the larger of the shift-test p-value and the false-discovery-rate
    /// adjusted p-value of the scatter between transitions; needed for "moderate".
    /// </summary>
    public double EventFamilyP { get; init; } = double.NaN;
    /// <summary>The same with the family-wise (Holm) adjustment; needed for "strong".</summary>
    public double EventHolmP { get; init; } = double.NaN;
    /// <summary>
    /// Guided-test p-value after correction over all features: the larger of the exact p-value and the Holm-adjusted p-value
    /// of the scatter between blocks.
    /// </summary>
    public double GuidedFamilyP { get; init; } = double.NaN;

    /// <summary>Share of the sound's variance that only this sensor explains, when others moved along with it; else NaN.</summary>
    public double UniqueR2 { get; init; } = double.NaN;
    /// <summary>Circular-shift p-value of the unique share.</summary>
    public double UniquePValue { get; init; } = double.NaN;
    /// <summary>Variance inflation factor against the sensors that moved along; above 5 they cannot be told apart.</summary>
    public double VarianceInflation { get; init; } = double.NaN;
    /// <summary>Rank correlation after removing what the sensors that moved along explain.</summary>
    public double PartialSpearman { get; init; } = double.NaN;
}

/// <summary>Sensors that moved together so closely that the sound can only be attributed to all of them as a group.</summary>
public sealed record SensorGroup(string FeatureId, IReadOnlyList<string> SensorIds, EvidenceLevel Level, EvidenceBasis Basis);

/// <summary>Result of testing all features against all sensors.</summary>
public sealed record FamilyResult
{
    public required TimeGrid Grid { get; init; }
    /// <summary>One entry per feature and sensor, ordered by feature, then sensor, as passed in.</summary>
    public required IReadOnlyList<PairResult> Pairs { get; init; }
    /// <summary>Groups of sensors that cannot be separated, with the level that applies to the group.</summary>
    public required IReadOnlyList<SensorGroup> Groups { get; init; }
    /// <summary>Number of pairs that were tested and corrected for. State it next to the findings.</summary>
    public int Comparisons { get; init; }

    public PairResult this[string featureId, string sensorId] =>
        Pairs.First(p => p.FeatureId == featureId && p.SensorId == sensorId);
}

/// <summary>The same pair judged over several recordings.</summary>
/// <param name="Level">Best level of any recording; <see cref="EvidenceLevel.Inconclusive"/> when recordings contradict each other.</param>
/// <param name="Recordings">Recordings with at least weak evidence. Say it in the text; agreement does not raise the level.</param>
/// <param name="Conflicting">The sound rose with the sensor in one recording and fell in another.</param>
public readonly record struct CombinedEvidence(EvidenceLevel Level, int Recordings, bool Conflicting)
{
    /// <summary>Combines the results of one feature and sensor from several recordings.</summary>
    public static CombinedEvidence Of(IReadOnlyCollection<PairResult> recordings)
    {
        ArgumentNullException.ThrowIfNull(recordings);
        var supporting = recordings.Where(r => r.Level >= EvidenceLevel.Weak).ToArray();
        var conflicting = supporting.Any(r => r.Direction > 0) && supporting.Any(r => r.Direction < 0);
        var best = recordings.Select(r => r.Level).DefaultIfEmpty(EvidenceLevel.NotAssessable).Max();
        return new CombinedEvidence(conflicting ? EvidenceLevel.Inconclusive : best, supporting.Length, conflicting);
    }
}
