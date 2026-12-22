using System.Text.Json.Serialization;
using NoiseTrace.Core;
using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Localization;

namespace NoiseTrace.Verification;

/// <summary>What the user started.</summary>
public enum VerificationMode
{
    /// <summary>One to three minutes, no questions.</summary>
    Quick,
    /// <summary>Everything in <see cref="Quick"/>, a long recording, and steps in which the user helps.</summary>
    Full,
    /// <summary>A real noise is recorded in fixed steps, analysed, and only then compared with what the user knows.</summary>
    Noise,
    /// <summary>Loudspeaker, room and microphone checked with soft test sounds.</summary>
    SoundChain,
    /// <summary>The phone as a microphone.</summary>
    Phone,
    /// <summary>Checks chosen one by one.</summary>
    Custom,
}

/// <summary>
/// Result of one check. Only <see cref="Passed"/> counts as passed: what is not supported, not connected or not run says nothing about
/// whether NoiseTrace works.
/// </summary>
public enum CheckOutcome
{
    /// <summary>Not started, skipped by the user or cut off by a cancellation.</summary>
    NotRun = 0,
    Passed,
    /// <summary>Works, but something limits the results.</summary>
    Attention,
    Failed,
    /// <summary>This device cannot do it. No fault of anybody.</summary>
    NotSupported,
    /// <summary>Windows or Android refuses access.</summary>
    PermissionDenied,
    /// <summary>The hardware for it is not connected.</summary>
    NotConnected,
    /// <summary>Only a person can judge it, and nobody has yet.</summary>
    NeedsConfirmation,
}

public enum CheckGroup { System, Audio, Signal, Sensors, Performance, Storage, SoundChain, Phone, Noise }

/// <summary>What has to be there for a check to run at all.</summary>
[Flags]
public enum CheckNeeds { Nothing = 0, Microphone = 1, Speaker = 2, Phone = 4, User = 8 }

/// <summary>
/// Description of a check before it runs. Ids are stable and lower case with dots ("audio.continuous"); packages and statistics refer to
/// them. Texts: <c>verify.check.{id}.title</c> and <c>verify.check.{id}.description</c>.
/// </summary>
public sealed record CheckInfo
{
    public required string Id { get; init; }
    public required CheckGroup Group { get; init; }
    /// <summary>For the remaining time; the length the user may change is included.</summary>
    public required double ExpectedSeconds { get; init; }
    public CheckNeeds Needs { get; init; }
    /// <summary>Modes that contain it.</summary>
    public IReadOnlyList<VerificationMode> Modes { get; init; } = [];
    public LocalizedText Title => new($"verify.check.{Id}.title");
    public LocalizedText Description => new($"verify.check.{Id}.description");
}

/// <summary>A number a check has measured. Id in snake_case, text <c>verify.measure.{id}</c>, unit as shown ("ms", "%", "ppm", "dB", "").</summary>
public sealed record Measurement(string Id, double Value, string Unit = "")
{
    [JsonIgnore] public LocalizedText Label => new($"verify.measure.{Id}");
}

public sealed record CheckResult
{
    public required string Id { get; init; }
    public required CheckGroup Group { get; init; }
    public required CheckOutcome Outcome { get; init; }
    /// <summary>One sentence for somebody without any background.</summary>
    public required LocalizedText Summary { get; init; }
    /// <summary>Possible causes, most likely first. Empty when it passed.</summary>
    public IReadOnlyList<LocalizedText> Causes { get; init; } = [];
    /// <summary>What the user can do about it.</summary>
    public IReadOnlyList<LocalizedText> Advice { get; init; } = [];
    public IReadOnlyList<Measurement> Measurements { get; init; } = [];
    /// <summary>
    /// Technical facts that are not numbers, for example <c>format</c> = "48000 Hz / 32-bit float / 2 ch". Never names of people, PCs or
    /// networks, serial numbers, addresses or paths; names of devices only under the keys listed in <see cref="SensitiveFacts"/>.
    /// </summary>
    public IReadOnlyDictionary<string, string> Facts { get; init; } = new Dictionary<string, string>();
    /// <summary>Simulated as soon as anything it used was simulated. Shown and exported with every result.</summary>
    public DataOrigin Origin { get; init; }
    public double Seconds { get; init; }
    /// <summary>Type and code of an error ("IOException 0x80070070"), without its message, which may contain paths.</summary>
    public string? Error { get; init; }

    /// <summary>Keys of <see cref="Facts"/> that carry a device name and are left out of packages unless the user agrees.</summary>
    public static IReadOnlySet<string> SensitiveFacts { get; } = new HashSet<string> { "microphone_name", "speaker_name", "phone_model" };

    [JsonIgnore] public LocalizedText Title => new($"verify.check.{Id}.title");
}

/// <summary>A microphone without anything that identifies it, except its name.</summary>
public sealed record MicrophoneFacts
{
    /// <summary>Name in Windows. Left out of packages unless the user agrees.</summary>
    public string? Name { get; init; }
    public string? FormFactor { get; init; }
    public bool IsDefault { get; init; }
    public bool IsActive { get; init; }
    public string? MixFormat { get; init; }
    public IReadOnlyList<int> SampleRates { get; init; } = [];
    public Tristate Raw { get; init; }
    public Tristate Effects { get; init; }
    public DataOrigin Origin { get; init; }
}

/// <summary>One kind of reading: whether it is there, and why not.</summary>
public sealed record SensorFacts(SensorRole Role, HardwareKind Hardware, int Count, string? Provider, UnavailableReason? Missing);

/// <summary>The PC as far as it matters for compatibility. Contains no names of people or PCs, serial numbers, addresses or paths.</summary>
public sealed record SystemFacts
{
    /// <summary>"Windows 11 26300", without edition keys or ids.</summary>
    public string OsVersion { get; init; } = "";
    /// <summary>"x64", "Arm64".</summary>
    public string Architecture { get; init; } = "";
    public string Runtime { get; init; } = "";
    /// <summary>Model names. Left out of packages when the user says so.</summary>
    public string? CpuName { get; init; }
    public IReadOnlyList<string> GpuNames { get; init; } = [];
    public int LogicalProcessors { get; init; }
    public long? MemoryMegabytes { get; init; }
    public bool HasBattery { get; init; }
    public bool IsVirtualMachine { get; init; }
    public bool IsElevated { get; init; }
    public bool IsPortable { get; init; }
    public IReadOnlyList<MicrophoneFacts> Microphones { get; init; } = [];
    public IReadOnlyList<SensorFacts> Sensors { get; init; } = [];
}

/// <summary>Resource use of NoiseTrace at one moment.</summary>
/// <param name="Time">Seconds since the start of the run.</param>
/// <param name="CpuPercent">Of one processor core.</param>
/// <param name="MemoryMegabytes">Private memory.</param>
/// <param name="DroppedBlocks">Sound blocks lost so far because the analysis could not keep up.</param>
/// <param name="Glitches">Interruptions of the sound device so far.</param>
public readonly record struct PerformancePoint(double Time, double CpuPercent, double MemoryMegabytes, long DroppedBlocks, long Glitches);

/// <summary>What the user expects before a noise test. Stored apart and never given to the analysis.</summary>
public enum NoiseSuspicion { Unknown, GpuWhine, PowerSupply, Fan, Pump, HardDisk, Charger, NormalPc, Custom }

public enum FeedbackVerdict
{
    Correct,
    Wrong,
    PartlyCorrect,
    /// <summary>There was no clear noise in the recording.</summary>
    NothingHeard,
    /// <summary>There was one, but the user does not know where it comes from.</summary>
    SourceUnknown,
    CannotTell,
}

/// <summary>How the user knows where the noise comes from.</summary>
public enum SourceEvidence
{
    /// <summary>Not confirmed at all.</summary>
    None,
    /// <summary>An opinion. Never used as a right answer.</summary>
    Guess,
    /// <summary>The user stopped, removed or swapped the part and the noise went with it.</summary>
    ComparisonTest,
    /// <summary>A repair shop found it.</summary>
    Technician,
    /// <summary>The source was known beforehand, for example a separate device that was switched on on purpose.</summary>
    KnownSource,
}

/// <summary>What the user said after the analysis had been finished.</summary>
public sealed record UserFeedback
{
    public required FeedbackVerdict Verdict { get; init; }
    /// <summary>The real source, as far as the user knows it.</summary>
    public NoiseSource? ActualSource { get; init; }
    public string ActualText { get; init; } = "";
    public SourceEvidence Evidence { get; init; }
    /// <summary>In the user's words: how it was confirmed.</summary>
    public string EvidenceText { get; init; } = "";
    public DateTimeOffset GivenUtc { get; init; }

    /// <summary>
    /// Whether the statement may serve as a known answer when the diagnosis is measured. An opinion may not, however sure somebody is.
    /// </summary>
    [JsonIgnore] public bool IsReference => ActualSource is not (null or NoiseSource.Unknown) && Evidence is SourceEvidence.ComparisonTest or SourceEvidence.Technician or SourceEvidence.KnownSource;
}

/// <summary>What NoiseTrace concluded, short enough for a package.</summary>
public sealed record DiagnosisFacts
{
    public required LocalizedText Headline { get; init; }
    public SoundState State { get; init; }
    public ConfidenceLevel Confidence { get; init; }
    public SoundTraits Traits { get; init; }
    /// <summary>Sources of the main finding with their support, best first.</summary>
    public IReadOnlyList<SourceFacts> Sources { get; init; } = [];
    public IReadOnlyList<ToneFacts> Tones { get; init; } = [];
    /// <summary>Median level per third-octave band in each step, dBFS; keys are the conditions of the steps.</summary>
    public IReadOnlyDictionary<string, float[]> BandLevels { get; init; } = new Dictionary<string, float[]>();
    public IReadOnlyList<double> BandCentersHz { get; init; } = [];
}

public sealed record SourceFacts(NoiseSource Source, SupportLevel Support);
public sealed record ToneFacts(double Hz, double LevelDb, double ProminenceDb, double ShareOfTime);

/// <summary>A noise test: what was expected, what NoiseTrace concluded without knowing that, and what the user said afterwards.</summary>
public sealed record NoiseObservation
{
    public NoiseSuspicion Suspicion { get; init; }
    public string CustomText { get; init; } = "";
    /// <summary>The recording in the library; null when it was deleted or never kept.</summary>
    public Guid? SessionId { get; init; }
    public DiagnosisFacts? Diagnosis { get; init; }
    /// <summary>When the analysis was finished. Feedback always comes later.</summary>
    public DateTimeOffset? DiagnosedUtc { get; init; }
    public UserFeedback? Feedback { get; init; }
}

/// <summary>One complete run of the validation centre, finished or not. This is what is kept, shown and exported.</summary>
public sealed record VerificationRun
{
    public const int CurrentFormat = 1;

    public int Format { get; init; } = CurrentFormat;
    public required Guid Id { get; init; }
    public required VerificationMode Mode { get; init; }
    public DateTimeOffset StartedUtc { get; init; }
    public double Seconds { get; init; }
    public string AppVersion { get; init; } = "";
    /// <summary>Simulated as soon as any check used simulated data.</summary>
    public DataOrigin Origin { get; init; }
    public bool Cancelled { get; init; }
    /// <summary>NoiseTrace ended during the run; everything that had been finished until then was kept.</summary>
    public bool Interrupted { get; init; }
    public SystemFacts System { get; init; } = new();
    /// <summary>One entry per planned check, in order; what was not reached is there as <see cref="CheckOutcome.NotRun"/>.</summary>
    public IReadOnlyList<CheckResult> Checks { get; init; } = [];
    public IReadOnlyList<PerformancePoint> Performance { get; init; } = [];
    public NoiseObservation? Noise { get; init; }
    /// <summary>Free text of the user about the whole run.</summary>
    public string Notes { get; init; } = "";

    public int Count(CheckOutcome outcome) => Checks.Count(c => c.Outcome == outcome);

    /// <summary>
    /// The worst thing that happened. Passed only when at least one check passed and nothing failed or limits the results; checks that could not
    /// run are counted apart and never improve it.
    /// </summary>
    [JsonIgnore] public CheckOutcome Overall =>
        Count(CheckOutcome.Failed) > 0 ? CheckOutcome.Failed
        : Count(CheckOutcome.PermissionDenied) > 0 ? CheckOutcome.PermissionDenied
        : Count(CheckOutcome.Attention) > 0 ? CheckOutcome.Attention
        : Count(CheckOutcome.NeedsConfirmation) > 0 ? CheckOutcome.NeedsConfirmation
        : Count(CheckOutcome.Passed) > 0 ? CheckOutcome.Passed
        : Count(CheckOutcome.NotConnected) > 0 ? CheckOutcome.NotConnected
        : Count(CheckOutcome.NotSupported) > 0 ? CheckOutcome.NotSupported : CheckOutcome.NotRun;
}
