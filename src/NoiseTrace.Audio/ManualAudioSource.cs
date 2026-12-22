using NoiseTrace.Core;
using NoiseTrace.Core.Audio;

namespace NoiseTrace.Audio;

/// <summary>
/// A <see cref="PushAudioSource"/> whose feeding members are public, for callers that prefer composition over
/// inheritance: create one, start it, and call <see cref="Write(ReadOnlySpan{float}, double?, AudioBlockFlags)"/>
/// from the thread that produces audio (a decoder loop, a network receive loop, a test).
/// <para>
/// One producer thread at a time. Blocks written while the source is not started are rejected (the write methods
/// return false). The caller is responsible for the honesty of what it describes: pass the right
/// <see cref="AudioDeviceInfo.Origin"/> (simulated data must say <see cref="DataOrigin.Simulated"/>).
/// </para>
/// </summary>
public sealed class ManualAudioSource : PushAudioSource
{
    private float[] _copyBuffer = [];

    /// <param name="device">Description of the source (kind, origin, name).</param>
    /// <param name="sampleRate">Sample rate of the samples that will be written.</param>
    /// <param name="clock">Clock for arrival-time timestamps; defaults to <see cref="MonotonicClock.Shared"/>.</param>
    public ManualAudioSource(AudioDeviceInfo device, int sampleRate, IClock? clock = null)
        : base(device, sampleRate, clock)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sampleRate);
    }

    /// <summary>
    /// Emits one block, copying <paramref name="samples"/> into an internal buffer first (the buffer only grows,
    /// so steady-state writes do not allocate).
    /// </summary>
    /// <param name="samples">Mono samples in [-1, 1].</param>
    /// <param name="timestamp">
    /// Time of the first sample on the application clock. When null the time is estimated from the arrival time and
    /// the block is flagged <see cref="AudioBlockFlags.TimestampEstimated"/>.
    /// </param>
    /// <param name="flags">Additional flags for this block.</param>
    /// <returns>False when the source is not started and the block was discarded.</returns>
    public bool Write(ReadOnlySpan<float> samples, double? timestamp = null, AudioBlockFlags flags = AudioBlockFlags.None)
    {
        if (samples.IsEmpty) return Write(ReadOnlyMemory<float>.Empty, timestamp, flags);
        if (_copyBuffer.Length < samples.Length) _copyBuffer = new float[Math.Max(samples.Length, _copyBuffer.Length * 2)];
        samples.CopyTo(_copyBuffer);
        return Write(new ReadOnlyMemory<float>(_copyBuffer, 0, samples.Length), timestamp, flags);
    }

    /// <summary>
    /// Emits one block without copying. The memory must stay unchanged until the call returns.
    /// See <see cref="Write(ReadOnlySpan{float}, double?, AudioBlockFlags)"/> for the parameters.
    /// </summary>
    public bool Write(ReadOnlyMemory<float> samples, double? timestamp = null, AudioBlockFlags flags = AudioBlockFlags.None)
    {
        if (timestamp is { } exact) return Emit(samples, exact, flags);
        return Emit(samples, EstimateTimestampFromArrival(samples.Length), flags | AudioBlockFlags.TimestampEstimated);
    }

    /// <summary>
    /// Flags the next written block as <see cref="AudioBlockFlags.Discontinuity"/> (samples were lost before it).
    /// </summary>
    /// <param name="countAsGlitch">Whether the break counts towards <see cref="AudioSourceStatus.Glitches"/>.</param>
    public void NotifyDiscontinuity(bool countAsGlitch = true) => MarkDiscontinuity(countAsGlitch);

    /// <summary>
    /// Changes the status fields this source knows about (format, issue, detail, latency ...). The lifecycle state
    /// can be moved between Running, Recovering and Faulted; Starting and Stopped are owned by the lifecycle.
    /// </summary>
    public bool SetStatus(Func<AudioSourceStatus, AudioSourceStatus> change) => UpdateStatus(change);

    /// <summary>Replaces the device description (for example when a phone reconnects with a different model name).</summary>
    public void SetDeviceInfo(AudioDeviceInfo device) => SetDevice(device);

    /// <summary>Changes the sample rate of subsequently written blocks.</summary>
    public void SetOutputSampleRate(int sampleRate) => SetSampleRate(sampleRate);

    /// <summary>Signals a natural end of the stream: the state becomes Stopped and further writes are rejected.</summary>
    public void CompleteStream() => Complete();

    /// <summary>Signals an unrecoverable problem: the state becomes Faulted and further writes are rejected until restarted.</summary>
    public void FailStream(AudioIssue issue, string? detail = null) => Fault(issue, detail);
}
