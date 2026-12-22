using NoiseTrace.Audio;
using NoiseTrace.Core;
using NoiseTrace.Core.Audio;

namespace NoiseTrace.Probe;

/// <summary>What the audio sources need to know about the phone.</summary>
internal enum ProbeLinkState
{
    /// <summary>No confirmed phone session.</summary>
    NoPhone,
    /// <summary>A confirmed phone is connected but sends no audio (stopped or paused on the phone).</summary>
    Idle,
    /// <summary>Audio is arriving.</summary>
    Streaming,
    /// <summary>The connection dropped; the phone may resume.</summary>
    Lost,
}

/// <param name="State">Current link state.</param>
/// <param name="Client">The confirmed phone, or null.</param>
/// <param name="EndedByLoss">With <see cref="ProbeLinkState.NoPhone"/>: the last session ended because the connection was lost.</param>
internal sealed record ProbeLink(ProbeLinkState State, ProbeClientInfo? Client, bool EndedByLoss);

/// <summary>
/// Connects the current phone session to the audio sources handed out by the server. Audio is delivered by one
/// thread at a time (the stream processor serialises it); link changes may come from any thread.
/// </summary>
internal sealed class ProbeSourceHub
{
    private readonly Lock _gate = new();
    private ProbeAudioSource[] _sources = [];
    private ProbeLink _link = new(ProbeLinkState.NoPhone, null, false);

    public ProbeLink Link => Volatile.Read(ref _link);

    public void Add(ProbeAudioSource source)
    {
        lock (_gate)
        {
            if (Array.IndexOf(_sources, source) < 0) Volatile.Write(ref _sources, [.. _sources, source]);
        }
    }

    public void Remove(ProbeAudioSource source)
    {
        lock (_gate) Volatile.Write(ref _sources, [.. _sources.Where(s => !ReferenceEquals(s, source))]);
    }

    /// <summary>
    /// Applies the link state returned by <paramref name="read"/>. It is read under the hub's lock, so concurrent
    /// callers cannot leave an outdated state behind.
    /// </summary>
    public void Sync(Func<ProbeLink> read)
    {
        lock (_gate)
        {
            var link = read();
            if (link == _link) return;
            Volatile.Write(ref _link, link);
            foreach (var source in _sources) source.ApplyLink(link);
        }
    }

    public void Deliver(ReadOnlyMemory<float> samples, int sampleRate, ProbeSampleFormat format, double timestamp,
        bool discontinuity, double latencyMs)
    {
        foreach (var source in Volatile.Read(ref _sources))
            source.Deliver(samples, sampleRate, format, timestamp, discontinuity, latencyMs);
    }
}

/// <summary>
/// The phone's audio as an <see cref="IAudioSource"/>: mono float blocks at the phone's own sample rate
/// (never resampled), each stamped on the PC clock from the phone's sample-index timeline.
/// <para>
/// Every block carries <see cref="AudioBlockFlags.TimestampEstimated"/>: the time comes from a clock-offset
/// estimate over the network, not from a device clock, and the phone's input latency is only known as far as the
/// browser reports it. Missing audio is reported as <see cref="AudioBlockFlags.Discontinuity"/> on the next block;
/// nothing is zero-filled.
/// </para>
/// <para>States (audio problems never throw, as with the other sources):</para>
/// <list type="bullet">
/// <item>Recovering / DeviceNotFound: started, but no phone has sent audio yet. Continues by itself.</item>
/// <item>Running: audio is arriving.</item>
/// <item>Recovering / None: the phone is connected but capture is stopped or paused there.</item>
/// <item>Recovering / ConnectionLost: the connection dropped and may resume within the grace period.</item>
/// <item>Stopped / ConnectionLost (or None): the phone session ended. Start again to wait for the next phone.</item>
/// </list>
/// <para>After a recovery the sample rate may differ; use <see cref="AudioBlock.SampleRate"/> of each block.</para>
/// <para>Threading as documented on <see cref="PushAudioSource"/>; <see cref="IAudioSource.BlockAvailable"/> runs on
/// the thread-pool thread that reads the phone's WebSocket.</para>
/// </summary>
public sealed class ProbeAudioSource : PushAudioSource
{
    /// <summary><see cref="AudioDeviceInfo.Id"/> of the phone probe.</summary>
    public const string DeviceId = "phone-probe";

    private static readonly TimeSpan FirstBlockWait = TimeSpan.FromSeconds(1.5);
    private const double LatencyPublishStepMs = 10;

    private readonly ProbeSourceHub _hub;
    private readonly Lock _gate = new();
    private TaskCompletionSource? _firstBlock;
    private bool _hadAudio;
    private bool _lost;
    private ProbeSampleFormat _format;
    private double _publishedLatencyMs = double.NaN;

    internal ProbeAudioSource(ProbeSourceHub hub, IClock clock)
        : base(BuildDevice(hub.Link.Client, 0, ProbeSampleFormat.None), clock: clock)
    {
        _hub = hub;
    }

    /// <inheritdoc />
    protected override async Task OnStartAsync(CancellationToken cancellationToken)
    {
        var first = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            _hadAudio = false;
            _lost = false;
            _publishedLatencyMs = double.NaN;
            _firstBlock = first;
        }

        _hub.Add(this);
        if (_hub.Link.State == ProbeLinkState.Streaming)
        {
            // The next chunk is only milliseconds away; wait so that the caller sees Running with a valid rate.
            try
            {
                await first.Task.WaitAsync(FirstBlockWait, cancellationToken).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
            }
        }

        lock (_gate)
        {
            _firstBlock = null;
            if (_hadAudio) return;
            UpdateStatus(static s => s with
            {
                State = AudioSourceState.Recovering,
                Issue = AudioIssue.DeviceNotFound,
                Detail = "Waiting for audio from the phone.",
            });
        }
    }

    /// <inheritdoc />
    protected override Task OnStopAsync()
    {
        _hub.Remove(this);
        return Task.CompletedTask;
    }

    /// <summary>Called by the hub for every accepted chunk. Allocation-free except on state changes.</summary>
    internal void Deliver(ReadOnlyMemory<float> samples, int sampleRate, ProbeSampleFormat format, double timestamp,
        bool discontinuity, double latencyMs)
    {
        var flags = AudioBlockFlags.TimestampEstimated;
        lock (_gate)
        {
            var state = Status.State;
            if (state is AudioSourceState.Stopped or AudioSourceState.Faulted) return;

            var rateChanged = sampleRate != SampleRate;
            if (rateChanged) SetSampleRate(sampleRate);
            if (_hadAudio && (discontinuity || rateChanged)) flags |= AudioBlockFlags.Discontinuity;

            var latencyMoved = double.IsFinite(latencyMs) &&
                               !(Math.Abs(latencyMs - _publishedLatencyMs) < LatencyPublishStepMs);
            if (!_hadAudio || rateChanged || format != _format || latencyMoved || state != AudioSourceState.Running)
                PublishRunning(sampleRate, format, latencyMs);
        }

        Emit(samples, timestamp, flags);
    }

    /// <summary>Called by the hub when the link to the phone changes.</summary>
    internal void ApplyLink(ProbeLink link)
    {
        lock (_gate)
        {
            SetDevice(BuildDevice(link.Client, SampleRate, _format));
            if (!_hadAudio) return; // still waiting for the first phone: nothing to report
            if (Status.State is not (AudioSourceState.Running or AudioSourceState.Recovering)) return;
            switch (link.State)
            {
                case ProbeLinkState.Idle:
                    UpdateStatus(static s => s with
                    {
                        State = AudioSourceState.Recovering,
                        Issue = AudioIssue.None,
                        Detail = "The phone is connected but is not sending audio.",
                    });
                    break;
                case ProbeLinkState.Lost:
                    _lost = true;
                    UpdateStatus(static s => s with
                    {
                        State = AudioSourceState.Recovering,
                        Issue = AudioIssue.ConnectionLost,
                        Detail = "The connection to the phone dropped; waiting for it to resume.",
                    });
                    break;
                case ProbeLinkState.NoPhone when link.EndedByLoss:
                    // In one step, so that whoever sees "stopped" also sees why. Deliver takes no more blocks in this state.
                    UpdateStatus(static s => s with
                    {
                        State = AudioSourceState.Stopped,
                        Issue = AudioIssue.ConnectionLost,
                        Detail = "The phone did not come back in time.",
                    });
                    break;
                case ProbeLinkState.NoPhone:
                    Complete();
                    break;
            }
        }
    }

    private void PublishRunning(int sampleRate, ProbeSampleFormat format, double latencyMs)
    {
        _format = format;
        _hadAudio = true;
        _publishedLatencyMs = latencyMs;
        var client = _hub.Link.Client;
        var effects = EffectsOf(client);
        var resumed = _lost ? 1 : 0;
        _lost = false;
        SetDevice(BuildDevice(client, sampleRate, format));
        UpdateStatus(s => s with
        {
            State = AudioSourceState.Running,
            Issue = AudioIssue.None,
            Detail = null,
            Format = FormatOf(sampleRate, format),
            // "No processing" as reported by a browser is not proof of raw audio. Android's unprocessed path is defined that way.
            RawModeActive = effects == Tristate.Yes ? Tristate.No
                : client?.CaptureSource == ProbeCaptureSource.Unprocessed ? Tristate.Yes : Tristate.Unknown,
            SystemEffectsEnabled = effects,
            LatencyMs = double.IsFinite(latencyMs) ? latencyMs : null,
            Reconnects = s.Reconnects + resumed,
        });
        _firstBlock?.TrySetResult();
        _firstBlock = null;
    }

    private static AudioDeviceInfo BuildDevice(ProbeClientInfo? client, int sampleRate, ProbeSampleFormat format)
    {
        // Not localised: the UI shows ProbeText.SourceNameKey and may append this technical name.
        var name = client is null || client.Browser == ProbeBrowserFamily.Unknown
            ? "Phone probe"
            : client.IsNativeApp ? $"Phone probe ({(client.DeviceName.Length > 0 ? client.DeviceName : client.Platform)})"
            : $"Phone probe ({client.Browser}, {client.Platform})";
        var known = sampleRate > 0 && format != ProbeSampleFormat.None;
        return new AudioDeviceInfo
        {
            Id = DeviceId,
            Name = name,
            Kind = AudioSourceKind.PhoneProbe,
            Origin = client?.CaptureSource == ProbeCaptureSource.TestSignal ? DataOrigin.Simulated : DataOrigin.Real,
            IsActive = client is not null,
            MixFormat = known ? FormatOf(sampleRate, format) : null,
            SupportedSampleRates = known ? [sampleRate] : [],
            SupportsRawMode = client?.CaptureSource == ProbeCaptureSource.Unprocessed ? Tristate.Yes : Tristate.Unknown,
            SystemEffectsEnabled = EffectsOf(client),
            FormFactor = "Phone",
            InterfaceName = client?.IsNativeApp == true ? "Wi-Fi (app)" : "Wi-Fi (browser)",
        };
    }

    private static AudioFormat FormatOf(int sampleRate, ProbeSampleFormat format) =>
        format == ProbeSampleFormat.Int16
            ? new AudioFormat(sampleRate, 1, 16, IsFloat: false)
            : new AudioFormat(sampleRate, 1, 32, IsFloat: true);

    /// <summary>Yes when the browser admits to any processing; otherwise unknown (OEM processing cannot be ruled out).</summary>
    private static Tristate EffectsOf(ProbeClientInfo? client) =>
        client is not null && (client.EchoCancellation == Tristate.Yes || client.NoiseSuppression == Tristate.Yes ||
                               client.AutoGainControl == Tristate.Yes)
            ? Tristate.Yes
            : Tristate.Unknown;
}
