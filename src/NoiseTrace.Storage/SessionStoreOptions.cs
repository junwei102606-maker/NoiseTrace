using NoiseTrace.Core.Sessions;

namespace NoiseTrace.Storage;

/// <summary>Tuning of a <see cref="SessionStore"/>. The defaults suit live recording on a desktop PC.</summary>
public sealed record SessionStoreOptions
{
    /// <summary>
    /// How often a recorder forces everything it has received onto the disk (stream files, WAV header, events).
    /// Values are clamped to 50 ms .. 2 s, so a crash never costs more than about two seconds.
    /// </summary>
    public TimeSpan FlushInterval { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>
    /// When true (default) a flush asks the OS to commit to the physical disk (survives power loss).
    /// When false the data only reaches the OS cache (survives an application crash, not a power cut).
    /// </summary>
    public bool DurableFlush { get; init; } = true;

    /// <summary>Capacity of the feature-frame queue, and of the spectrogram-column queue, in records (~23 per second live).</summary>
    public int FeatureQueueFrames { get; init; } = 1024;

    /// <summary>Capacity of the envelope queue in value pairs (250 per second live).</summary>
    public int EnvelopeQueueValues { get; init; } = 32768;

    /// <summary>Capacity of the telemetry queue in samples (1-4 per second live).</summary>
    public int TelemetryQueueSamples { get; init; } = 256;

    /// <summary>Capacity of the audio queue in seconds of audio.</summary>
    public double AudioQueueSeconds { get; init; } = 4;

    /// <summary>Capacity of the queue for events, segments and map updates.</summary>
    public int TimelineQueueItems { get; init; } = 4096;

    /// <summary>Limits enforced on .ntsession files before anything is extracted.</summary>
    public SessionImportLimits ImportLimits { get; init; } = new();

    /// <summary>
    /// Names to scrub and the language of the generic labels when <see cref="ISessionStore.ExportAsync"/> redacts.
    /// Null = <see cref="RedactionContext.FromEnvironment"/> (current Windows user, profile folder and computer name,
    /// English labels).
    /// </summary>
    public RedactionContext? RedactionContext { get; init; }
}

/// <summary>Upper bounds for an imported .ntsession. Anything beyond them is rejected without being unpacked.</summary>
public sealed record SessionImportLimits
{
    /// <summary>Maximum number of entries in the archive (a session has at most 11).</summary>
    public int MaxEntries { get; init; } = 64;

    /// <summary>Maximum uncompressed size of one JSON entry.</summary>
    public long MaxJsonEntryBytes { get; init; } = 64L << 20;

    /// <summary>Maximum uncompressed size of one binary stream entry (2 GiB is also what can be loaded into memory).</summary>
    public long MaxStreamEntryBytes { get; init; } = 2L << 30;

    /// <summary>Maximum uncompressed size of audio.wav (plain RIFF cannot exceed 4 GiB).</summary>
    public long MaxAudioEntryBytes { get; init; } = 4L << 30;

    /// <summary>Maximum uncompressed size of all extracted entries together.</summary>
    public long MaxTotalBytes { get; init; } = 12L << 30;
}

/// <summary>
/// Data a recorder had to refuse because a bounded queue was full (the disk could not keep up) or because the
/// writer had already failed. Counts are cumulative for the recorder's lifetime.
/// </summary>
/// <param name="FeatureFrames">Feature frames not stored.</param>
/// <param name="SpectrogramColumns">Spectrogram columns not stored (including columns with the wrong number of rows).</param>
/// <param name="EnvelopeValues">Envelope value pairs not stored.</param>
/// <param name="TelemetrySamples">Telemetry samples not stored.</param>
/// <param name="AudioSamples">
/// Audio samples not stored. To keep audio.wav aligned with the session clock they are replaced by digital silence
/// and an automatic <see cref="EventKind.DataGap"/> marker is added at that position.
/// </param>
/// <param name="TimelineEdits">Event, segment or map updates not stored.</param>
public readonly record struct RecorderLoss(
    long FeatureFrames,
    long SpectrogramColumns,
    long EnvelopeValues,
    long TelemetrySamples,
    long AudioSamples,
    long TimelineEdits)
{
    /// <summary>True when anything at all was lost.</summary>
    public bool Any =>
        FeatureFrames != 0 || SpectrogramColumns != 0 || EnvelopeValues != 0 || TelemetrySamples != 0 ||
        AudioSamples != 0 || TimelineEdits != 0;
}

/// <summary>
/// Extra surface of the recorders returned by <see cref="SessionStore.BeginSession"/>
/// (<c>recorder as ISessionRecorderDiagnostics</c>): loss counters, writer health and back-pressure for producers
/// that run faster than real time.
/// </summary>
public interface ISessionRecorderDiagnostics
{
    /// <summary>Cumulative loss so far. Cheap; safe from any thread.</summary>
    RecorderLoss Loss { get; }

    /// <summary>
    /// The I/O error that stopped the writer thread (disk full, device removed), or null while healthy. After a
    /// fault everything appended is counted in <see cref="Loss"/>; completing the recorder still finalises what
    /// reached the disk.
    /// </summary>
    Exception? Fault { get; }

    /// <summary>Fill level of the fullest queue, 0..1.</summary>
    double QueueFill { get; }

    /// <summary>
    /// Raised on the writer thread (never on an appending thread) whenever <see cref="Loss"/> has grown, and once
    /// when the writer faults.
    /// </summary>
    event Action<RecorderLoss>? LossChanged;

    /// <summary>
    /// Blocks until everything appended before the call has been handed to the operating system, the recorder has
    /// stopped, or the timeout expires. For offline producers (file import, tests) that push data faster than real
    /// time: call it whenever <see cref="QueueFill"/> passes about 0.5. Never call it from a real-time thread.
    /// </summary>
    /// <returns>False when the timeout expired first.</returns>
    bool WaitForDrain(TimeSpan timeout);

    /// <summary>Completes when everything appended before the call is flushed to disk (as on the periodic flush).</summary>
    Task FlushAsync();
}
