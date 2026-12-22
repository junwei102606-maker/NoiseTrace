using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Localization;

namespace NoiseTrace.Core.Analysis;

/// <summary>What kind of acoustic phenomenon a finding describes (an observation, not a diagnosis).</summary>
public enum FindingKind
{
    /// <summary>A sustained narrow-band tone at a stable frequency.</summary>
    SteadyTone,
    /// <summary>A narrow-band tone whose frequency moves over time.</summary>
    DriftingTone,
    /// <summary>A set of tones at integer multiples of a common fundamental.</summary>
    HarmonicSeries,
    /// <summary>A tone/harmonic series matching a fan's blade-pass or shaft frequency.</summary>
    FanOrder,
    /// <summary>Low-frequency tones at the mains frequency and its multiples.</summary>
    MainsHum,
    /// <summary>A rise or fall of wide-band (hiss / airflow-like) level.</summary>
    BroadbandChange,
    /// <summary>Short isolated high-energy events.</summary>
    Burst,
    /// <summary>Clicks, ticks or knocks repeating at a regular rate.</summary>
    PeriodicImpulse,
    /// <summary>A measurable difference between two recorded conditions (e.g. charger in / out).</summary>
    ConditionDifference,
    /// <summary>Nothing stood out from the background.</summary>
    NothingNotable,
    /// <summary>A problem with the recording itself (clipping, AGC pumping, too quiet, too short).</summary>
    DataQuality,
    /// <summary>What a recording without hardware readings sounds like. Says nothing about the origin.</summary>
    SoundCharacter,
}

/// <summary>Candidate origins. Always presented as possibilities with a qualitative support level.</summary>
public enum NoiseSource
{
    Unknown,
    GpuElectronics,
    CpuPowerDelivery,
    PowerSupplyElectronics,
    ChargerOrAdapter,
    GpuFan,
    CpuFan,
    CaseFan,
    PowerSupplyFan,
    UnspecifiedFan,
    Pump,
    HardDisk,
    MainsHum,
    Airflow,
    MechanicalContactOrResonance,
    EnvironmentOrExternal,
    CaptureArtifact,
}

/// <summary>
/// What the sound means for the user. Four other questions are answered elsewhere and must not be read into it: that something was
/// heard (<see cref="Finding"/>), what it sounds like (<see cref="SoundTraits"/>), where it may come from
/// (<see cref="SourceHypothesis"/>), and whether a part is defective, which a recording cannot show at all.
/// </summary>
public enum SoundState
{
    /// <summary>Reports of versions before 0.12.0.</summary>
    NotAssessed = 0,
    /// <summary>What a healthy PC sounds like: fans that rush more under load, the usual seeks of a disk, faint tones.</summary>
    Normal,
    /// <summary>A sound that can be described, but nothing speaks for or against its being unusual (always so without readings).</summary>
    SoundFound,
    /// <summary>It stands out a little, or only at times. Worth measuring again before drawing conclusions.</summary>
    WorthWatching,
    /// <summary>It stands out clearly from what a healthy PC sounds like. Not a proof of a defect.</summary>
    Unusual,
    /// <summary>The recording is too short, too poor or too one-sided for a judgement.</summary>
    NotEnoughEvidence,
}

/// <summary>What a recording sounds like, independent of where it comes from.</summary>
[Flags]
public enum SoundTraits
{
    None = 0,
    /// <summary>One or more steady narrow tones above about 1 kHz.</summary>
    HighTone = 1,
    /// <summary>One or more steady tones between about 100 Hz and 1 kHz.</summary>
    LowTone = 2,
    /// <summary>Hum on multiples of the mains frequency.</summary>
    Hum = 4,
    /// <summary>Hiss or rushing air without a dominant pitch.</summary>
    Airflow = 8,
    /// <summary>Clicks, ticks or rattles repeating regularly.</summary>
    RegularClicks = 16,
    /// <summary>Clicks, knocks or scratches without a rhythm.</summary>
    IrregularClicks = 32,
    /// <summary>Changing sound such as voices, music, traffic or handling.</summary>
    Varying = 64,
}

/// <summary>How well the recorded data support a statement. Deliberately qualitative: no fake percentages.</summary>
public enum SupportLevel { None = 0, Weak = 1, Moderate = 2, Strong = 3 }

/// <summary>Overall reliability of a finding given the amount and quality of data behind it.</summary>
public enum ConfidenceLevel { Insufficient = 0, Low = 1, Moderate = 2, High = 3 }

/// <summary>
/// Graded outcome of testing whether a sound feature and a sensor move together.
/// <see cref="NotAssessable"/>: the data cannot answer (sensor never varied, too short, gaps).
/// <see cref="Inconclusive"/>: testable, but neither a relationship nor its absence could be established.
/// <see cref="None"/>: enough data and variation to say a relationship of moderate size would have been visible, and none was.
/// </summary>
public enum AssociationStrength { NotAssessable = -2, Inconclusive = -1, None = 0, Weak = 1, Moderate = 2, Strong = 3 }

public enum FindingSeverity
{
    /// <summary>Neutral information.</summary>
    Info,
    /// <summary>Worth knowing; typical of normal operation.</summary>
    Notice,
    /// <summary>Stands out clearly; worth following up.</summary>
    Attention,
    /// <summary>Reserved for unambiguous, severe conditions (e.g. heavy clipping making the data unusable).</summary>
    Severe,
}

public enum NotAssessableReason
{
    None,
    /// <summary>The sensor barely changed during the recording, so no relationship can be measured.</summary>
    SensorDidNotVary,
    /// <summary>The sound feature barely changed.</summary>
    FeatureDidNotVary,
    TooFewSamples,
    TooMuchMissingData,
    SensorUnavailable,
}

/// <summary>A labelled number backing up a finding ("Main frequency: 12.4 kHz").</summary>
public sealed record EvidenceItem
{
    public required LocalizedText Label { get; init; }
    public required LocalizedText Value { get; init; }
    /// <summary>Optional qualitative reading of the value, e.g. association strength.</summary>
    public SupportLevel? Support { get; init; }
}

/// <summary>A possible origin with how strongly the data point to it and why.</summary>
public sealed record SourceHypothesis
{
    public required NoiseSource Source { get; init; }
    public required SupportLevel Support { get; init; }
    public IReadOnlyList<LocalizedText> Reasons { get; init; } = [];
    public IReadOnlyList<LocalizedText> Against { get; init; } = [];
}

/// <summary>A continuous narrow-band component followed across frames.</summary>
public sealed class ToneTrack
{
    public int Id { get; init; }
    public double StartTime { get; init; }
    public double EndTime { get; init; }
    public double Duration => EndTime - StartTime;
    public double MedianHz { get; init; }
    public double MinHz { get; init; }
    public double MaxHz { get; init; }
    /// <summary>Robust spread of the frequency in cents (1200 * log2 ratio), a measure of stability.</summary>
    public double SpreadCents { get; init; }
    /// <summary>Linear trend of the frequency in Hz per second.</summary>
    public double DriftHzPerSecond { get; init; }
    public float MedianLevelDb { get; init; }
    public float MaxLevelDb { get; init; }
    public float MedianProminenceDb { get; init; }
    /// <summary>Fraction of frames between start and end in which the tone was actually detected.</summary>
    public double Coverage { get; init; }
    /// <summary>Id of the harmonic group this track belongs to, or -1.</summary>
    public int HarmonicGroup { get; init; } = -1;
    /// <summary>Harmonic number within its group (1 = fundamental); 0 when not part of a group.</summary>
    public int HarmonicNumber { get; init; }
    /// <summary>Decimated trajectory for plotting.</summary>
    public double[] Times { get; init; } = [];
    public float[] Hz { get; init; } = [];
    public float[] LevelDb { get; init; } = [];
}

/// <summary>Measured relationship between one sound feature and one hardware sensor.</summary>
public sealed record AssociationResult
{
    /// <summary>Machine id of the sound feature: "level", "band:8000-16000", "tone:12400", "tonefreq:12400".</summary>
    public required string FeatureId { get; init; }
    public required LocalizedText FeatureLabel { get; init; }
    public required string SensorId { get; init; }
    public SensorRole Role { get; init; }
    public required string SensorName { get; init; }
    public string SensorUnit { get; init; } = "";

    public AssociationStrength Strength { get; init; } = AssociationStrength.NotAssessable;
    public NotAssessableReason Reason { get; init; }

    /// <summary>Number of aligned (feature, sensor) pairs used.</summary>
    public int SampleCount { get; init; }
    /// <summary>Sample count after correcting for autocorrelation of both series.</summary>
    public double EffectiveSampleCount { get; init; }
    public double Pearson { get; init; } = double.NaN;
    public double Spearman { get; init; } = double.NaN;
    /// <summary>Lag (seconds, positive = sound follows sensor) at which |Spearman| peaks.</summary>
    public double LagSeconds { get; init; }
    public double LagSpearman { get; init; } = double.NaN;
    /// <summary>Surrogate-test p-value of the lag-optimised statistic (not a fault probability).</summary>
    public double PValue { get; init; } = double.NaN;
    /// <summary>p-value after multiple-comparison correction across everything tested in the report.</summary>
    public double AdjustedPValue { get; init; } = double.NaN;
    public bool Significant { get; init; }
    /// <summary>Observed range of the sensor (max - min of robust percentiles), in sensor units.</summary>
    public double SensorRange { get; init; }
    /// <summary>Observed range of the feature in dB (or Hz for frequency features).</summary>
    public double FeatureRange { get; init; }
    /// <summary>Robust slope: feature units per sensor unit.</summary>
    public double Slope { get; init; } = double.NaN;
    /// <summary>Another sensor that moved together with this one so strongly that their effects cannot be separated.</summary>
    public string? ConfoundedWithSensorId { get; init; }
    /// <summary>Spearman correlation after removing the influence of the other assessed sensors, when computed.</summary>
    public double PartialSpearman { get; init; } = double.NaN;
    /// <summary>95 % bootstrap interval of the lag-optimised Spearman correlation.</summary>
    public double SpearmanLow { get; init; } = double.NaN;
    public double SpearmanHigh { get; init; } = double.NaN;
    /// <summary>
    /// Sensors that moved together with this one so closely that the sound can only be attributed to the group as a
    /// whole ("cannot separate"). Empty when this sensor could be separated.
    /// </summary>
    public IReadOnlyList<string> GroupSensorIds { get; init; } = [];
    /// <summary>True when the relationship is only visible in slow drift (minutes), which a single recording cannot confirm.</summary>
    public bool SlowDriftOnly { get; init; }

    // --- Event (before/after) analysis: the sensor crossing between a low and a high state ---
    /// <summary>Number of usable state transitions of the sensor (rises and falls).</summary>
    public int Transitions { get; init; }
    /// <summary>How many transitions showed a sound change in the majority direction.</summary>
    public int ConsistentTransitions { get; init; }
    /// <summary>Mean change of the feature across transitions, high state minus low state (dB, or Hz for frequency features).</summary>
    public double EventDelta { get; init; } = double.NaN;
    public double EventDeltaLow { get; init; } = double.NaN;
    public double EventDeltaHigh { get; init; } = double.NaN;
    /// <summary>Permutation p-value of the event-locked test (not a fault probability).</summary>
    public double EventPValue { get; init; } = double.NaN;
    /// <summary>Sensor value separating the low and the high state in the event analysis.</summary>
    public double EventThreshold { get; init; } = double.NaN;
}

/// <summary>Level of one band in two conditions.</summary>
public readonly record struct BandDifference(double CenterHz, float LevelADb, float LevelBDb, float DeltaDb, bool Notable);

public sealed record ToneDifference
{
    public required double FrequencyHz { get; init; }
    /// <summary>NaN when the tone is absent in that condition.</summary>
    public float LevelADb { get; init; } = float.NaN;
    public float LevelBDb { get; init; } = float.NaN;
    public float DeltaDb { get; init; } = float.NaN;
    public bool OnlyInA { get; init; }
    public bool OnlyInB { get; init; }
}

/// <summary>Comparison of the sound between two recorded conditions (A = reference, B = changed).</summary>
public sealed record ConditionComparison
{
    public required string ConditionA { get; init; }
    public required string ConditionB { get; init; }
    public required LocalizedText LabelA { get; init; }
    public required LocalizedText LabelB { get; init; }
    public int RepeatsA { get; init; }
    public int RepeatsB { get; init; }
    public double SecondsA { get; init; }
    public double SecondsB { get; init; }
    /// <summary>Change of overall level, B minus A, in dB.</summary>
    public double BroadbandDeltaDb { get; init; }
    /// <summary>Bootstrap interval of the broadband change.</summary>
    public double BroadbandDeltaLowDb { get; init; }
    public double BroadbandDeltaHighDb { get; init; }
    public IReadOnlyList<BandDifference> Bands { get; init; } = [];
    public IReadOnlyList<ToneDifference> Tones { get; init; } = [];
    /// <summary>Whether repeated trials agreed in direction. Null when there was only one trial per condition.</summary>
    public bool? ConsistentAcrossRepeats { get; init; }
    public ConfidenceLevel Confidence { get; init; }
    public IReadOnlyList<LocalizedText> Notes { get; init; } = [];
}

/// <summary>One observation with everything a reader needs to judge it.</summary>
public sealed record Finding
{
    public required string Id { get; init; }
    public required FindingKind Kind { get; init; }
    public FindingSeverity Severity { get; init; } = FindingSeverity.Info;
    public required LocalizedText Title { get; init; }
    /// <summary>What was observed, in plain language.</summary>
    public required LocalizedText Summary { get; init; }
    /// <summary>Plain-language interpretation ("has some characteristics consistent with ...").</summary>
    public LocalizedText? Interpretation { get; init; }
    /// <summary>How unusual this is, whatever its source and however sure that is.</summary>
    public SoundState State { get; init; }
    public double? FrequencyHz { get; init; }
    public double? StartTime { get; init; }
    public double? DurationSeconds { get; init; }
    public IReadOnlyList<EvidenceItem> Evidence { get; init; } = [];
    public IReadOnlyList<SourceHypothesis> PossibleSources { get; init; } = [];
    public ConfidenceLevel Confidence { get; init; }
    public IReadOnlyList<LocalizedText> NotExcluded { get; init; } = [];
    public IReadOnlyList<LocalizedText> NextSteps { get; init; } = [];
    public IReadOnlyList<LocalizedText> Limitations { get; init; } = [];
    /// <summary>Ids of tone tracks this finding is based on.</summary>
    public IReadOnlyList<int> ToneTrackIds { get; init; } = [];
    /// <summary>Raw numbers for JSON export and tests (keys are stable snake_case names).</summary>
    public IReadOnlyDictionary<string, double> Metrics { get; init; } = new Dictionary<string, double>();
}

public sealed record MapPointResult
{
    public required string PositionId { get; init; }
    public required LocalizedText Label { get; init; }
    public double X { get; init; }
    public double Y { get; init; }
    /// <summary>Level of the target tone/band at this position, dBFS.</summary>
    public float TargetLevelDb { get; init; }
    public float BroadbandDb { get; init; }
    /// <summary>Target level relative to the quietest position, dB.</summary>
    public float RelativeDb { get; init; }
    /// <summary>1 = loudest for the target.</summary>
    public int Rank { get; init; }
    public double Seconds { get; init; }
    /// <summary>Per-band averages for the per-position spectrum view, aligned with the session's bands.</summary>
    public float[] BandDb { get; init; } = [];
    public IReadOnlyList<LocalizedText> Notes { get; init; } = [];
}

/// <summary>Comparison of the same sound at several probe positions. An estimate from sample points, not 3-D localisation.</summary>
public sealed record MapResult
{
    public required string LayoutId { get; init; }
    /// <summary>Target frequency the ranking is based on; null when the ranking uses a band or the overall level.</summary>
    public double? TargetHz { get; init; }
    public double? TargetLowHz { get; init; }
    public double? TargetHighHz { get; init; }
    public IReadOnlyList<MapPointResult> Points { get; init; } = [];
    /// <summary>Spread between loudest and quietest position, dB. Small spreads mean the ranking is not meaningful.</summary>
    public double SpreadDb { get; init; }
    public ConfidenceLevel Confidence { get; init; }
    public IReadOnlyList<LocalizedText> Warnings { get; init; } = [];
}

/// <summary>User-supplied facts and choices that steer an analysis run.</summary>
public sealed record AnalysisOptions
{
    /// <summary>Analyse only this part of the session (session seconds). Null = everything.</summary>
    public double? StartTime { get; init; }
    public double? EndTime { get; init; }
    /// <summary>Blade count per fan sensor id, when the user knows it.</summary>
    public IReadOnlyDictionary<string, int> FanBladeCounts { get; init; } = new Dictionary<string, int>();
    /// <summary>Blade count to assume for fans without an explicit entry; null = unknown (try common counts, lower confidence).</summary>
    public int? DefaultFanBladeCount { get; init; }
    /// <summary>50 or 60 when known; null = detect.</summary>
    public int? MainsFrequencyHz { get; init; }
    /// <summary>Focus frequency chosen by the user (Hz) for map / comparison ranking.</summary>
    public double? TargetHz { get; init; }
    /// <summary>Custom detection band (Hz).</summary>
    public double? BandLowHz { get; init; }
    public double? BandHighHz { get; init; }
    /// <summary>Seed for surrogate tests so results are reproducible.</summary>
    public int Seed { get; init; } = 12345;
}

/// <summary>The complete, persistable result of analysing a session.</summary>
public sealed record AnalysisReport
{
    public int Version { get; init; } = 1;
    public DateTimeOffset GeneratedUtc { get; init; }
    public string AppVersion { get; init; } = "";
    public DataOrigin Origin { get; init; }
    public double AnalysedStart { get; init; }
    public double AnalysedEnd { get; init; }
    public AnalysisOptions Options { get; init; } = new();
    /// <summary>One-sentence overall outcome.</summary>
    public LocalizedText Headline { get; init; } = new();
    public ConfidenceLevel OverallConfidence { get; init; }
    /// <summary>What the recording as a whole means for the user. Independent of how sure a source is.</summary>
    public SoundState State { get; init; }
    /// <summary>One sentence that says why <see cref="State"/> was chosen; null in reports of older versions.</summary>
    public LocalizedText? StateReason { get; init; }
    /// <summary>Id of the finding the headline speaks for; null in reports of older versions and for maps.</summary>
    public string? MainFindingId { get; init; }
    /// <summary>What the recording sounds like. The only statement about the noise that needs no hardware readings.</summary>
    public SoundTraits Traits { get; init; }
    public IReadOnlyList<Finding> Findings { get; init; } = [];
    public IReadOnlyList<ToneTrack> ToneTracks { get; init; } = [];
    public IReadOnlyList<AssociationResult> Associations { get; init; } = [];
    public IReadOnlyList<ConditionComparison> Comparisons { get; init; } = [];
    public MapResult? Map { get; init; }
    /// <summary>Things about the recording that limit what can be concluded (clipping, AGC, short duration ...).</summary>
    public IReadOnlyList<LocalizedText> DataQualityNotes { get; init; } = [];
    /// <summary>Standing limitations that apply to every NoiseTrace analysis (uncalibrated mic, correlation is not causation ...).</summary>
    public IReadOnlyList<LocalizedText> Limitations { get; init; } = [];
}

/// <summary>
/// What somebody without any background needs next to the headline: why it says so, what speaks against it, and what to do now.
/// The app and the reports show the same points.
/// </summary>
public sealed record KeyPoints(IReadOnlyList<LocalizedText> Why, IReadOnlyList<LocalizedText> Caution, IReadOnlyList<LocalizedText> Next)
{
    public static KeyPoints Of(AnalysisReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        if (report.Map is not null) return new KeyPoints([], [], []);
        var noticed = report.Findings.Where(f => f.Severity >= FindingSeverity.Notice && f.Kind != FindingKind.DataQuality).ToList();
        var main = report.Findings.FirstOrDefault(f => report.MainFindingId is { } id && f.Id == id) ?? noticed.FirstOrDefault() ?? report.Findings.FirstOrDefault(f => f.Kind != FindingKind.DataQuality);
        if (main is null) return new KeyPoints([], [], []);
        var source = main.PossibleSources.Count > 0 ? main.PossibleSources[0] : null;
        IReadOnlyList<LocalizedText> why = source is { Support: >= SupportLevel.Weak, Reasons.Count: > 0 } ? [.. source.Reasons.Take(3)] : main.Summary is { IsEmpty: false } summary ? [summary] : [];
        var caution = new List<LocalizedText>(source?.Against.Take(2) ?? []);
        if (caution.Count < 2 && main.NotExcluded.Count > 0) caution.Add(new LocalizedText("summary.notExcluded", main.NotExcluded[0]));
        if (noticed.Find(f => f != main && f.Kind != FindingKind.ConditionDifference && !(f.PossibleSources.Count > 0 && f.PossibleSources[0].Support >= SupportLevel.Moderate)) is { } other)
            caution.Add(new LocalizedText("summary.also", other.Title));
        // Some findings only state a fact; the next one then says what to do about it.
        var next = main.NextSteps.Count > 0 ? main.NextSteps : noticed.Find(f => f.NextSteps.Count > 0)?.NextSteps ?? [];
        return new KeyPoints(why, caution, [.. next.Take(3)]);
    }

    /// <summary>What a confidence level means for the person who has to decide something.</summary>
    public static LocalizedText Meaning(ConfidenceLevel level) => new("summary.confidence." + level);
}
