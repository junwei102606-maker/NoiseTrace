using NoiseTrace.Core.Audio;

namespace NoiseTrace.Audio.Wasapi;

/// <summary>What a device notification was about. Bits, so that bursts of notifications coalesce.</summary>
[Flags]
internal enum DeviceSignals
{
    None = 0,
    /// <summary>An endpoint was added, removed, enabled, disabled, plugged or unplugged.</summary>
    EndpointsChanged = 1,
    /// <summary>The default capture endpoint (console role) changed.</summary>
    DefaultChanged = 2,
}

/// <summary>Input level of an endpoint as Windows reports it. Null where the driver gives no answer.</summary>
internal readonly record struct EndpointVolumeState(float? Scalar, float? Decibels, bool? Muted);

/// <summary>Receives converted packets on the capture thread. The memory is reused for the next packet.</summary>
internal delegate void CapturePacketHandler(ReadOnlyMemory<float> samples, double timestamp, AudioBlockFlags flags);

/// <summary>
/// The operations the capture supervisor needs from the audio system. Exists so that unplugging, default changes,
/// stalls and access denial can be tested without touching hardware.
/// </summary>
internal interface ICaptureBackend : IDisposable
{
    /// <summary>Raised on any thread. Handlers must only take note and return.</summary>
    event Action<DeviceSignals>? Signalled;

    /// <summary>Id of the default capture endpoint, or null when there is none.</summary>
    string? GetDefaultDeviceId();

    /// <summary>Whether the endpoint exists and is ready to be opened.</summary>
    bool IsActive(string deviceId);

    /// <summary>Opens an endpoint (null = default). The stream is running when this returns but delivers nothing yet.</summary>
    /// <exception cref="Exception">Any failure; see <see cref="CaptureFailure.FromException"/>.</exception>
    ICaptureStream Open(string? deviceId, AudioCaptureOptions options);

    /// <summary>Re-creates connections to the audio service that a service restart may have broken.</summary>
    void Renew();
}

/// <summary>One opened capture stream. Disposing it stops delivery and waits for the capture thread.</summary>
internal interface ICaptureStream : IDisposable
{
    AudioDeviceInfo Device { get; }
    AudioFormat Format { get; }
    Tristate RawModeActive { get; }
    Tristate SystemEffectsEnabled { get; }
    /// <summary>Technical remark about how the options were applied (e.g. an ignored sample rate), or null.</summary>
    string? Note { get; }
    /// <summary>Age of the first sample of a packet when it is delivered, in milliseconds.</summary>
    double LatencyMs { get; }
    /// <summary>Time since the last packet (or since <see cref="Begin"/>).</summary>
    double SecondsSinceLastPacket { get; }
    /// <summary>Completes when the capture thread ended: with the exception that ended it, or null after a regular stop.</summary>
    Task<Exception?> Ended { get; }

    /// <summary>Raised on any thread when the input level or mute state changed.</summary>
    event Action? VolumeChanged;

    EndpointVolumeState ReadVolume();

    /// <summary>Starts delivering packets. Called once.</summary>
    void Begin(CapturePacketHandler handler);
}

/// <summary>The requested endpoint exists but is unplugged or disabled, or there is no endpoint at all.</summary>
internal sealed class EndpointUnavailableException(AudioIssue issue, string message) : Exception(message)
{
    public AudioIssue Issue { get; } = issue;
}
