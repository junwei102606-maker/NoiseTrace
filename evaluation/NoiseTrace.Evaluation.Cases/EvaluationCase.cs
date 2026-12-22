using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Sessions;

namespace NoiseTrace.Evaluation;

/// <summary>What a case is made of. Results of different kinds are never added up.</summary>
public enum EvidenceKind
{
    /// <summary>Synthetic sound and invented sensor values.</summary>
    Simulated,
    /// <summary>A real recording combined with invented sensor values. Counts as simulated for any claim about hardware.</summary>
    Hybrid,
    /// <summary>A real recording and nothing else. Says nothing about how well a sound is connected with hardware.</summary>
    RealAudio,
    /// <summary>
    /// A real recording made harder on purpose: sent through a codec, moved away, mixed with other real sounds. Reported apart,
    /// because these cases depend on the recordings they were made from.
    /// </summary>
    ProcessedAudio,
}

public enum DataSplit
{
    /// <summary>May be looked at, listened to and tuned on.</summary>
    Development,
    /// <summary>Locked. Only run to measure a finished version; never a reason to change a threshold.</summary>
    Test,
}

/// <summary>What a careful expert could conclude from exactly this recording and these sensor values, and no more.</summary>
public enum ExpectedAnswer
{
    /// <summary>The data are sufficient to name the source.</summary>
    Source,
    /// <summary>There is a clear noise, but the data cannot show where it comes from. Naming a source is wrong.</summary>
    Undetermined,
    /// <summary>The noise demonstrably does not depend on the PC. "Not from the PC" and "undetermined" are both right.</summary>
    External,
    /// <summary>An ordinary PC without a noise worth reporting.</summary>
    Nothing,
}

public enum CaseGroup
{
    SingleSource,
    Normal,
    Environment,
    MixedSources,
    UnknownSound,
    PoorQuality,
    SeveralChanges,
}

/// <summary>What a recording sounds like, independent of its origin. Used for recordings without sensor values.</summary>
[Flags]
public enum SoundCharacter
{
    None = 0,
    /// <summary>One or more steady narrow tones above about 1 kHz (whine, squeal, buzz with a clear pitch).</summary>
    HighTone = 1,
    /// <summary>One or more steady tones between about 100 Hz and 1 kHz (fan or motor pitch).</summary>
    LowTone = 2,
    /// <summary>Hum on the mains frequency or its multiples.</summary>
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

public sealed record EvaluationCase
{
    public required string Id { get; init; }
    public required CaseGroup Group { get; init; }
    public required EvidenceKind Kind { get; init; }
    public required DataSplit Split { get; init; }

    /// <summary>One sentence for the report: what happens in this case.</summary>
    public required string Description { get; init; }

    /// <summary>For cases with sensor values.</summary>
    public ExpectedAnswer Expected { get; init; }

    /// <summary>Hardware sources that can really be heard, loudest first. Empty for external sounds and quiet PCs.</summary>
    public IReadOnlyList<NoiseSource> TrueSources { get; init; } = [];

    /// <summary>
    /// Sources that may be named without being wrong (includes the more general correct ones, e.g. UnspecifiedFan). When
    /// <see cref="Expected"/> is not <see cref="ExpectedAnswer.Source"/> this only covers kinds of sources that the sound itself
    /// shows, such as a fan or mains hum. Naming one particular part is unsupported there, even if it happens to be the right one.
    /// </summary>
    public IReadOnlyList<NoiseSource> AcceptableSources { get; init; } = [];

    /// <summary>
    /// For cases whose source cannot be determined: the particular parts an expert could not rule out with these readings. A
    /// report that offers two or more of them, and nothing else, has narrowed the question down correctly. Empty when unknown.
    /// </summary>
    public IReadOnlyList<NoiseSource> PlausibleParts { get; init; } = [];

    /// <summary>
    /// Whether an attentive listener would call what can be heard unusual for a healthy PC. Independent of whether its source can be named: the rush of a
    /// fan under load has a source that can be named and is normal. Null = not labelled (cases older than 0.12.0).
    /// </summary>
    public bool? Unusual { get; init; }

    /// <summary>
    /// Catalogue ids of the real recordings the sound was made of. Cases that share one are not independent of each other and count together
    /// in statistics.
    /// </summary>
    public IReadOnlyList<string> Recordings { get; init; } = [];

    /// <summary>What can be heard. Several flags are possible. None = not labelled (older simulated cases).</summary>
    public SoundCharacter Character { get; init; }

    /// <summary>
    /// Circumstances that make a case harder, for separate counting: "mic:laptop", "distance:far", "codec:opus", "noise:voices",
    /// "sources:2" and the like.
    /// </summary>
    public IReadOnlyList<string> Conditions { get; init; } = [];

    /// <summary>Characters that may be reported without being wrong although they are not the main impression.</summary>
    public SoundCharacter AlsoAcceptable { get; init; }

    /// <summary>For real recordings: how trustworthy the label is ("high", "medium", "low") and why, from the catalogue.</summary>
    public string LabelReliability { get; init; } = "";

    /// <summary>There are no sensor values, only the sound.</summary>
    public bool IsSoundOnly => Kind is EvidenceKind.RealAudio or EvidenceKind.ProcessedAudio;

    public required Func<CaseRecording> Render { get; init; }
}

/// <summary>One rendered or loaded recording. Times are seconds from its start.</summary>
public sealed record CaseRecording
{
    /// <summary>Mono samples, -1..1.</summary>
    public required float[] Audio { get; init; }
    public required int SampleRate { get; init; }
    public TelemetrySeries Telemetry { get; init; } = new();
    /// <summary>Guided tests only.</summary>
    public IReadOnlyList<SessionSegment> Segments { get; init; } = [];
    public string? GuidedTestId { get; init; }
}