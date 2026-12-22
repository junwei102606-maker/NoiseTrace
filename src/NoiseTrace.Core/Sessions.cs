using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Localization;
using NoiseTrace.Core.Signal;

namespace NoiseTrace.Core.Sessions;

public enum SessionKind { FreeRecording, GuidedTest, AcousticMap, ImportedAudio }

public enum SessionState
{
    /// <summary>Still being written (or the app died while writing).</summary>
    Recording,
    Complete,
    /// <summary>Was found unfinished at start-up and closed from what had been flushed to disk.</summary>
    Recovered,
}

public enum EventKind
{
    Custom,
    GameStarted,
    GameClosed,
    ChargerPlugged,
    ChargerUnplugged,
    NoiseStarted,
    NoiseStopped,
    FrameLimitOn,
    FrameLimitOff,
    EnteredIdle,
    LoadStarted,
    LoadStopped,
    /// <summary>Automatic: capture device changed / reconnected.</summary>
    DeviceChanged,
    /// <summary>Automatic: audio samples were lost here.</summary>
    DataGap,
    /// <summary>Automatic: the PC went to sleep / resumed.</summary>
    Suspended,
    Resumed,
    /// <summary>Guided test phase boundary.</summary>
    PhaseStarted,
    PhaseEnded,
}

public enum EventOrigin { User, Automatic, GuidedTest }

/// <summary>A marker on the session timeline.</summary>
public sealed record TimelineEvent
{
    public Guid Id { get; init; } = Guid.NewGuid();
    /// <summary>Session seconds.</summary>
    public required double Time { get; init; }
    public required EventKind Kind { get; init; }
    public EventOrigin Origin { get; init; } = EventOrigin.User;
    /// <summary>User text for <see cref="EventKind.Custom"/>; optional extra text otherwise.</summary>
    public string? Label { get; init; }
}

/// <summary>Conditions with a fixed meaning for the analysis. All others are free names.</summary>
public static class SessionConditions
{
    /// <summary>
    /// The room without the PC, as far as that is possible: the microphone a few metres away from it. What is heard here just as loud does
    /// not come from the PC. It is a background to subtract, never one of the situations that are compared.
    /// </summary>
    public const string Environment = "environment";
    /// <summary>The PC is on and does nothing.</summary>
    public const string Idle = "idle";
    /// <summary>The PC does what makes the noise appear.</summary>
    public const string Active = "active";
    /// <summary>Idle again after that; the noise should be gone.</summary>
    public const string Recovery = "recovery";
}

/// <summary>
/// A labelled stretch of a session recorded under one condition ("charger unplugged", "front of case").
/// Guided tests and acoustic maps are sequences of segments; comparisons are made between conditions.
/// </summary>
public sealed record SessionSegment
{
    public required string Id { get; init; }
    public required double Start { get; init; }
    public required double End { get; init; }
    /// <summary>Stable tag grouping repeats of the same condition, e.g. "ac-off", "ac-on", "idle", "load", "pos:front".</summary>
    public required string Condition { get; init; }
    public required LocalizedText Label { get; init; }
    /// <summary>1-based repeat number of this condition within the session.</summary>
    public int Repeat { get; init; } = 1;
    /// <summary>Probe position id for acoustic-map captures.</summary>
    public string? PositionId { get; init; }
    public double Duration => End - Start;
}

/// <summary>A probe position on a device layout (normalised coordinates on the 2-D schematic, 0..1).</summary>
public sealed record MapPosition
{
    public required string Id { get; init; }
    public required LocalizedText Label { get; init; }
    public double X { get; init; }
    public double Y { get; init; }
    public bool IsCustom { get; init; }
}

public sealed record AcousticMapInfo
{
    /// <summary>"tower", "sff", "laptop" or "custom".</summary>
    public required string LayoutId { get; init; }
    public IReadOnlyList<MapPosition> Positions { get; init; } = [];
    public string? DistanceNote { get; init; }
}

/// <summary>What was used to capture the audio. Device names are sensitive and can be redacted.</summary>
public sealed record AudioCaptureSummary
{
    public string DeviceName { get; init; } = "";
    public AudioSourceKind Kind { get; init; }
    public int SampleRate { get; init; }
    public string Format { get; init; } = "";
    public Tristate RawMode { get; init; }
    public Tristate SystemEffects { get; init; }
    public float? EndpointVolume { get; init; }
}

/// <summary>Small, always-loaded description of a session (the library lists these).</summary>
public sealed record SessionManifest
{
    public int FormatVersion { get; init; } = AppInfo.SessionFormatVersion;
    public required Guid Id { get; init; }
    public string Name { get; init; } = "";
    public string Notes { get; init; } = "";
    public DateTimeOffset CreatedUtc { get; init; }
    public double DurationSeconds { get; init; }
    public SessionKind Kind { get; init; }
    /// <summary>Id of the guided test definition that produced the session, if any (e.g. "charger").</summary>
    public string? GuidedTestId { get; init; }
    public SessionState State { get; init; }
    /// <summary>Simulated sessions are permanently marked and labelled as such everywhere.</summary>
    public DataOrigin Origin { get; init; }
    public string AppVersion { get; init; } = "";
    public AudioCaptureSummary Audio { get; init; } = new();
    /// <summary>Whether raw audio was kept (the user must opt in).</summary>
    public bool HasAudio { get; init; }
    public MachineInfo? Machine { get; init; }
    public double TelemetryIntervalSeconds { get; init; }
    public int SensorCount { get; init; }
    public int EventCount { get; init; }
    public int FindingCount { get; init; }
    /// <summary>Headline of the last analysis, for the library list.</summary>
    public LocalizedText? Headline { get; init; }
    public float? AverageLevelDb { get; init; }
    public float? PeakLevelDb { get; init; }
    public long SizeBytes { get; init; }
    public IReadOnlyList<string> Tags { get; init; } = [];
    /// <summary>What a reader should know about where the data come from, such as the limits of a compressed file. Written by NoiseTrace, unlike <see cref="Notes"/>.</summary>
    public IReadOnlyList<LocalizedText> Remarks { get; init; } = [];
    /// <summary>Sound without any hardware readings, taken from a file: it can be described, but not attributed to a part of the PC.</summary>
    public bool IsSoundOnly => Origin == DataOrigin.Imported && SensorCount == 0;
}

/// <summary>Everything stored for a session, loaded into memory.</summary>
public sealed class SessionData
{
    public required SessionManifest Manifest { get; init; }
    public FeatureSeries? Features { get; init; }
    public SpectrogramSeries? Spectrogram { get; init; }
    public EnvelopeSeries? Envelope { get; init; }
    public TelemetrySeries Telemetry { get; init; } = new();
    public IReadOnlyList<TimelineEvent> Events { get; init; } = [];
    public IReadOnlyList<SessionSegment> Segments { get; init; } = [];
    public AcousticMapInfo? Map { get; init; }
    public AnalysisReport? Analysis { get; init; }
    /// <summary>Absolute path of the WAV file when <see cref="SessionManifest.HasAudio"/>, else null.</summary>
    public string? AudioPath { get; init; }
}

public sealed record RecordingOptions
{
    /// <summary>Keep the raw audio as a WAV file. Off by default: features are enough for analysis.</summary>
    public bool SaveAudio { get; init; }
    /// <summary>16, 24 or 32 (32 = IEEE float).</summary>
    public int AudioBitsPerSample { get; init; } = 16;
}

/// <summary>What to blank out when data leaves the machine.</summary>
public sealed record RedactionOptions
{
    /// <summary>Replace CPU/GPU/board model names with generic labels ("GPU 1").</summary>
    public bool HideHardwareNames { get; init; }
    /// <summary>Replace microphone / phone names.</summary>
    public bool HideDeviceNames { get; init; }
    /// <summary>Remove system manufacturer/model, OS build and machine identity.</summary>
    public bool HideSystemIdentity { get; init; } = true;
    /// <summary>Strip user names and profile paths from any text.</summary>
    public bool HideUserNames { get; init; } = true;
    public bool HideNotes { get; init; }

    public static RedactionOptions None { get; } = new() { HideSystemIdentity = false, HideUserNames = false };
    public static RedactionOptions Everything { get; } = new()
    {
        HideHardwareNames = true, HideDeviceNames = true, HideSystemIdentity = true, HideUserNames = true, HideNotes = true,
    };
}

public sealed record SessionExportOptions
{
    public bool IncludeAudio { get; init; } = true;
    public RedactionOptions Redaction { get; init; } = RedactionOptions.None;
}

/// <summary>
/// Append-only writer for a session in progress. All methods are thread-safe and non-blocking for the caller
/// (data is queued and flushed by the store) so they may be called from audio/telemetry threads.
/// Times are session seconds.
/// </summary>
public interface ISessionRecorder : IAsyncDisposable
{
    Guid SessionId { get; }
    double DurationSeconds { get; }

    /// <summary>The error that ended writing to disk (disk full, drive removed), or null while everything is stored.</summary>
    Exception? Fault { get; }

    /// <summary>Fill level of the fullest queue, 0..1. Data that finds a full queue is lost.</summary>
    double QueueFill => 0;

    /// <summary>
    /// Blocks until what has been appended is on its way to the disk. For producers faster than real time, such as a file
    /// import; never call it from an audio thread. Returns false when the timeout expired first.
    /// </summary>
    bool WaitForDrain(TimeSpan timeout) => true;

    /// <summary>Appends mono samples to the WAV file. Ignored when audio saving is off.</summary>
    void AppendAudio(ReadOnlySpan<float> samples);

    /// <summary>
    /// Appends silence for sound that never arrived, so that later samples keep their place in the WAV file. Any length is
    /// accepted at once and takes no room in the buffers: the sound after a long interruption must not be lost to its padding.
    /// </summary>
    void AppendSilence(long samples)
    {
        ReadOnlySpan<float> silence = stackalloc float[1024];
        for (; samples > 0; samples -= silence.Length) AppendAudio(silence[..(int)Math.Min(samples, silence.Length)]);
    }

    void AppendFeature(FeatureFrame frame);

    /// <summary>Appends one spectrogram column (already reduced to <see cref="AnalysisConfig.SpectrogramBins"/> dB values).</summary>
    void AppendSpectrogramColumn(double time, ReadOnlySpan<float> db);

    /// <summary>Appends envelope values at <see cref="AnalysisConfig.EnvelopeRate"/> (contiguous).</summary>
    void AppendEnvelope(double startTime, ReadOnlySpan<float> broadband, ReadOnlySpan<float> highBand);

    void AppendTelemetry(TelemetrySample sample);

    void AddEvent(TimelineEvent timelineEvent);

    void RemoveEvent(Guid eventId);

    void AddSegment(SessionSegment segment);

    void SetMap(AcousticMapInfo map);

    /// <summary>Flushes and closes the session, returning the final manifest.</summary>
    Task<SessionManifest> CompleteAsync(string? name = null, string? notes = null);

    /// <summary>Stops recording and deletes everything written so far.</summary>
    Task DiscardAsync();
}

/// <summary>The local session library.</summary>
public interface ISessionStore : IDisposable
{
    /// <summary>Root folder holding the library.</summary>
    string RootPath { get; }

    event Action? LibraryChanged;

    ISessionRecorder BeginSession(SessionManifest manifest, AnalysisConfig analysis,
        IReadOnlyList<SensorDescriptor> sensors, RecordingOptions options);

    /// <summary>Newest first.</summary>
    IReadOnlyList<SessionManifest> List();

    SessionManifest? GetManifest(Guid id);

    SessionData Load(Guid id);

    void SaveAnalysis(Guid id, AnalysisReport report);

    void UpdateDetails(Guid id, string name, string notes, IReadOnlyList<string>? tags = null);

    /// <summary>Replaces user events (used when markers are edited after recording).</summary>
    void SaveEvents(Guid id, IReadOnlyList<TimelineEvent> events);

    void Delete(Guid id);

    /// <summary>Writes a portable .ntsession file.</summary>
    Task ExportAsync(Guid id, string destinationPath, SessionExportOptions options, CancellationToken cancellationToken = default);

    /// <summary>Imports a .ntsession file and returns the new session id (a new id is assigned on collision).</summary>
    Task<Guid> ImportAsync(string sourcePath, CancellationToken cancellationToken = default);

    /// <summary>Finalises sessions left in the Recording state by a crash. Returns the recovered ids.</summary>
    IReadOnlyList<Guid> RecoverInterrupted();

    /// <summary>Total bytes used by the library.</summary>
    long GetTotalSizeBytes();
}

/// <summary>Runs the analysis engine over a loaded session.</summary>
public interface ISessionAnalyzer
{
    AnalysisReport Analyze(SessionData session, AnalysisOptions options, CancellationToken cancellationToken = default);
}
