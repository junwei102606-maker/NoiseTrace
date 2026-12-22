namespace NoiseTrace.Core.Audio;

/// <summary>PCM format of a capture stream as delivered by the device (before NoiseTrace converts to mono float).</summary>
public sealed record AudioFormat(int SampleRate, int Channels, int BitsPerSample, bool IsFloat)
{
    public override string ToString() =>
        $"{SampleRate} Hz / {BitsPerSample}-bit{(IsFloat ? " float" : "")} / {Channels} ch";
}

public enum AudioSourceKind
{
    /// <summary>A local capture endpoint (WASAPI).</summary>
    Microphone,
    /// <summary>A phone streaming PCM over the local network.</summary>
    PhoneProbe,
    /// <summary>The built-in simulator. Always <see cref="DataOrigin.Simulated"/>.</summary>
    Simulator,
    /// <summary>Playback of a WAV file / recorded session.</summary>
    File,
}

/// <summary>Tri-state for facts the OS may not let us determine.</summary>
public enum Tristate { Unknown = 0, No = 1, Yes = 2 }

/// <summary>Static description of something that can deliver audio.</summary>
public sealed record AudioDeviceInfo
{
    /// <summary>Stable identifier (WASAPI endpoint id for microphones).</summary>
    public required string Id { get; init; }
    public required string Name { get; init; }
    public AudioSourceKind Kind { get; init; } = AudioSourceKind.Microphone;
    public DataOrigin Origin { get; init; } = DataOrigin.Real;
    public bool IsDefault { get; init; }
    public bool IsDefaultCommunications { get; init; }
    /// <summary>False when the endpoint exists but is unplugged/disabled.</summary>
    public bool IsActive { get; init; } = true;
    /// <summary>The shared-mode engine format of the endpoint, if known.</summary>
    public AudioFormat? MixFormat { get; init; }
    /// <summary>Sample rates the device accepted when probed. Empty when probing was not possible.</summary>
    public IReadOnlyList<int> SupportedSampleRates { get; init; } = [];
    /// <summary>Whether the endpoint advertises RAW (unprocessed) capture support.</summary>
    public Tristate SupportsRawMode { get; init; }
    /// <summary>Whether system effects (noise suppression, AGC, echo cancellation ...) appear to be enabled on the endpoint.</summary>
    public Tristate SystemEffectsEnabled { get; init; }
    /// <summary>Form factor hint from the OS (e.g. "Microphone", "Headset", "Webcam"), not localised.</summary>
    public string? FormFactor { get; init; }
    /// <summary>Bus/interface friendly name (e.g. "Realtek(R) Audio", "USB Audio Device").</summary>
    public string? InterfaceName { get; init; }
}

/// <summary>Options for opening a capture source.</summary>
public sealed record AudioCaptureOptions
{
    /// <summary>Requested sample rate, or null to use the device mix format.</summary>
    public int? SampleRate { get; init; }
    /// <summary>Ask the OS for the RAW (unprocessed) stream when the endpoint supports it.</summary>
    public bool PreferRaw { get; init; } = true;
    /// <summary>Which channel to analyse: -1 = average of all channels, otherwise a zero-based channel index.</summary>
    public int Channel { get; init; } = -1;
    /// <summary>Requested device buffer in milliseconds (shared mode).</summary>
    public int BufferMilliseconds { get; init; } = 40;
    /// <summary>Follow the system default device when it changes (only meaningful when opened as "default").</summary>
    public bool FollowDefaultDevice { get; init; }
    /// <summary>
    /// Open the endpoint in exclusive mode: bypasses the OS audio engine and its effects entirely and allows any
    /// device-supported <see cref="SampleRate"/>, but no other application can use the microphone meanwhile.
    /// Opt-in; shared mode is the default.
    /// </summary>
    public bool ExclusiveMode { get; init; }
}

[Flags]
public enum AudioBlockFlags
{
    None = 0,
    /// <summary>Samples were lost before this block (device glitch, overrun, reconnect). Timestamp is still valid.</summary>
    Discontinuity = 1,
    /// <summary>The device flagged the buffer as silent.</summary>
    Silent = 2,
    /// <summary>The timestamp was estimated from arrival time instead of the device clock.</summary>
    TimestampEstimated = 4,
}

/// <summary>
/// A block of mono float samples in [-1, 1]. The memory is only valid during the callback: receivers must copy.
/// </summary>
public readonly struct AudioBlock
{
    public AudioBlock(ReadOnlyMemory<float> samples, int sampleRate, double timestamp, long sampleIndex,
        AudioBlockFlags flags = AudioBlockFlags.None)
    {
        Samples = samples;
        SampleRate = sampleRate;
        Timestamp = timestamp;
        SampleIndex = sampleIndex;
        Flags = flags;
    }

    public ReadOnlyMemory<float> Samples { get; }
    public int SampleRate { get; }
    /// <summary>Time of the first sample on <see cref="MonotonicClock.Shared"/> (seconds).</summary>
    public double Timestamp { get; }
    /// <summary>Running index of the first sample since the source started (does not skip on discontinuities).</summary>
    public long SampleIndex { get; }
    public AudioBlockFlags Flags { get; }
    public int Count => Samples.Length;
    public double Duration => Samples.Length / (double)SampleRate;
}

public delegate void AudioBlockHandler(in AudioBlock block);

public enum AudioSourceState
{
    Stopped,
    Starting,
    Running,
    /// <summary>The device went away or errored; the source is trying to come back on its own.</summary>
    Recovering,
    /// <summary>Capture cannot continue without user action. See <see cref="AudioSourceStatus.Issue"/>.</summary>
    Faulted,
}

public enum AudioIssue
{
    None,
    /// <summary>Windows privacy settings deny microphone access to desktop apps.</summary>
    PermissionDenied,
    DeviceNotFound,
    DeviceUnplugged,
    DeviceInUseExclusively,
    FormatNotSupported,
    /// <summary>The default device changed and capture was moved to the new one.</summary>
    DefaultDeviceChanged,
    /// <summary>The network link to a phone probe dropped.</summary>
    ConnectionLost,
    Unknown,
}

/// <summary>Snapshot of what a source knows about the quality/conditions of its own stream.</summary>
public sealed record AudioSourceStatus
{
    public AudioSourceState State { get; init; }
    public AudioIssue Issue { get; init; }
    /// <summary>Technical detail for logs / the "details" expander (exception message, HRESULT). Not localised.</summary>
    public string? Detail { get; init; }
    /// <summary>Format actually negotiated with the device.</summary>
    public AudioFormat? Format { get; init; }
    /// <summary>Whether the RAW (unprocessed) stream was actually obtained.</summary>
    public Tristate RawModeActive { get; init; }
    public Tristate SystemEffectsEnabled { get; init; }
    /// <summary>Endpoint (input gain) volume as a scalar 0..1, when readable.</summary>
    public float? EndpointVolume { get; init; }
    /// <summary>Endpoint volume in dB as reported by the driver, when readable.</summary>
    public float? EndpointVolumeDb { get; init; }
    public bool? EndpointMuted { get; init; }
    /// <summary>Estimated capture latency (device buffer + delivery) in milliseconds.</summary>
    public double? LatencyMs { get; init; }
    /// <summary>Count of discontinuities since start.</summary>
    public long Glitches { get; init; }
    /// <summary>Automatic recoveries since start.</summary>
    public int Reconnects { get; init; }
}

/// <summary>A running (or startable) stream of mono audio blocks.</summary>
public interface IAudioSource : IAsyncDisposable
{
    AudioDeviceInfo Device { get; }

    /// <summary>Sample rate of the mono blocks this source emits. Valid once <see cref="Status"/> is Running.</summary>
    int SampleRate { get; }

    AudioSourceStatus Status { get; }

    /// <summary>Raised on the capture thread. Handlers must be fast, must not block and must copy the samples.</summary>
    event AudioBlockHandler? BlockAvailable;

    /// <summary>Raised (on any thread) whenever <see cref="Status"/> changes materially.</summary>
    event Action<AudioSourceStatus>? StatusChanged;

    Task StartAsync(CancellationToken cancellationToken = default);

    Task StopAsync();
}

/// <summary>Enumerates capture devices and opens them.</summary>
public interface IAudioDeviceService : IDisposable
{
    /// <summary>Currently known capture endpoints (active ones first).</summary>
    IReadOnlyList<AudioDeviceInfo> GetDevices();

    /// <summary>The system default capture endpoint, or null when there is none.</summary>
    AudioDeviceInfo? GetDefaultDevice();

    /// <summary>Raised when endpoints are added/removed/changed or the default changes. May fire on any thread.</summary>
    event Action? DevicesChanged;

    /// <summary>Creates a source for the device. Pass null to follow the system default device.</summary>
    IAudioSource Open(string? deviceId, AudioCaptureOptions options);

    /// <summary>
    /// Whether the OS-level microphone privacy switch currently allows desktop apps to record.
    /// Unknown when it cannot be determined.
    /// </summary>
    Tristate MicrophoneAccessAllowed { get; }

    /// <summary>Opens the OS microphone privacy settings page. Returns false when that is not possible.</summary>
    bool OpenPrivacySettings();

    /// <summary>Opens the OS sound/recording settings page. Returns false when that is not possible.</summary>
    bool OpenSoundSettings();
}

/// <summary>What is known about the current loudspeakers.</summary>
public sealed record SpeakerInfo
{
    public required string Name { get; init; }
    /// <summary>Headphones or a headset according to Windows. Test sounds must not start without a warning then.</summary>
    public Tristate IsHeadphones { get; init; }
    /// <summary>System volume 0..1. Read only: NoiseTrace never changes it.</summary>
    public float? Volume { get; init; }
    public bool? Muted { get; init; }
    public int SampleRate { get; init; }
    public DataOrigin Origin { get; init; } = DataOrigin.Real;
}

/// <summary>
/// Plays test sounds. Implementations use the volume that is set in Windows and never change it, fade every sound in and out, and stop
/// within a tenth of a second when asked to.
/// </summary>
public interface ISpeakerOutput
{
    /// <summary>Highest level a test sound may have, dBFS. Anything louder is refused with an exception.</summary>
    const double MaxLevelDb = -20;

    /// <summary>The default loudspeakers, or null when there are none.</summary>
    SpeakerInfo? GetDefault();

    /// <summary>Plays mono samples once. Returns the time of the first sample on the shared clock when it has finished or was cancelled.</summary>
    Task<double> PlayAsync(ReadOnlyMemory<float> samples, int sampleRate, CancellationToken cancellationToken = default);
}