using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NoiseTrace.Core;
using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Localization;
using NoiseTrace.Core.Sessions;
using NoiseTrace.Core.Signal;
using NoiseTrace.Dsp;

namespace NoiseTrace.Engine;

/// <summary>What to record.</summary>
public sealed record RecordingRequest
{
    public SessionKind Kind { get; init; } = SessionKind.FreeRecording;
    public string Name { get; init; } = "";
    public string? GuidedTestId { get; init; }
    public bool SaveAudio { get; init; }
    public AcousticMapInfo? Map { get; init; }
    /// <summary>Keep the feature frames in memory so that they can be evaluated while recording (short sessions only).</summary>
    public bool KeepFrames { get; init; }
}

/// <summary>Why a recording needs the user's attention or should be ended.</summary>
public enum RecordingInterruption
{
    None,
    /// <summary>The device came back with another sample rate. One session has one analysis configuration, so the
    /// data after that point is not recorded; the session is complete up to there.</summary>
    SampleRateChanged,
    /// <summary>The disk is full or gone. What had been written before remains a complete session.</summary>
    StorageFailed,
}

/// <summary>
/// Records the running audio source together with the hardware telemetry on one time axis.
/// <para>Session time zero is the timestamp of the first audio sample. Audio, telemetry and events all carry times of the
/// same monotonic clock and are shifted by that one constant, so nothing has to be aligned afterwards.</para>
/// <para>Threads: audio arrives on the analysis thread, telemetry on the poll thread, control calls from the UI. A short
/// lock protects the shared state; writing to disk happens inside the <see cref="ISessionRecorder"/>.</para>
/// </summary>
public sealed class SessionRecording : IAudioConsumer, IFeatureSink, IAsyncDisposable
{
    private const int MaxKeptFrames = 24000; // about half an hour

    private readonly ISessionStore _store;
    private readonly AudioMonitor _audio;
    private readonly Func<IHardwareMonitor> _hardware;
    private readonly IClock _clock;
    private readonly ILogger _log;
    private readonly Lock _gate = new();

    private ISessionRecorder? _recorder;
    private IHardwareMonitor? _source;
    private FeatureExtractor? _extractor;
    private RecordingRequest _request = new();
    private double _zero = double.NaN;
    private double _end;          // clock time at which the recorded sound ends
    private long _overlap;        // samples still to skip because their time has been recorded already
    private bool _broken;         // the next recorded sample does not continue the one before
    private long _samplesWritten;
    private int _sampleRate;
    private string _deviceId = "";
    private SessionSegment? _openSegment;
    private readonly Dictionary<string, int> _repeats = [];
    private readonly List<(FeatureFrame Frame, float[] SpectrogramDb)> _frames = [];
    private readonly float[] _envelopeBroadband = new float[1];
    private readonly float[] _envelopeHigh = new float[1];

    /// <param name="store">Where sessions are kept.</param>
    /// <param name="audio">The running audio source.</param>
    /// <param name="hardware">The hardware monitor to record; asked at every start, because Demo Mode uses another one.</param>
    /// <param name="clock">Must be the clock that stamps audio and telemetry.</param>
    /// <param name="log">Optional logging.</param>
    public SessionRecording(ISessionStore store, AudioMonitor audio, Func<IHardwareMonitor> hardware, IClock? clock = null, ILogger<SessionRecording>? log = null)
    {
        _store = store;
        _audio = audio;
        _hardware = hardware;
        _clock = clock ?? MonotonicClock.Shared;
        _log = log ?? NullLogger<SessionRecording>.Instance;
    }

    public bool IsRecording { get { lock (_gate) return _recorder is not null; } }

    /// <summary>Seconds since the first recorded sample; 0 before it.</summary>
    public double Elapsed { get { lock (_gate) return double.IsNaN(_zero) ? 0 : Math.Max(0, _clock.Now - _zero); } }

    public RecordingInterruption Interruption { get; private set; }

    /// <summary>Latest feature frame of the recording (session time), for live feedback in guided tests.</summary>
    public FeatureFrame? LatestFrame { get; private set; }

    /// <summary>Raised on any thread when recording starts, stops or is interrupted.</summary>
    public event Action? StateChanged;

    /// <exception cref="InvalidOperationException">No audio source is running, or a recording is already in progress.</exception>
    public void Start(RecordingRequest request)
    {
        lock (_gate)
        {
            if (_recorder is not null) throw new InvalidOperationException("A recording is already in progress.");
            if (_audio.Source is not { } source || _audio.Status.State != AudioSourceState.Running)
                throw new InvalidOperationException("Recording needs a running audio source.");
            var hardware = _hardware();
            var status = _audio.Status;
            var device = source.Device;
            // A file was recorded at another time, usually on another PC: the readings of this moment say nothing about it.
            var withHardware = device.Kind != AudioSourceKind.File;
            var config = AnalysisConfig.ForSampleRate(source.SampleRate);
            var manifest = new SessionManifest
            {
                Id = Guid.NewGuid(),
                Name = request.Name,
                CreatedUtc = _clock.UtcNow,
                Kind = request.Kind,
                GuidedTestId = request.GuidedTestId,
                State = SessionState.Recording,
                // Anything simulated marks the whole session as simulated.
                Origin = device.Origin == DataOrigin.Simulated || withHardware && hardware.Origin == DataOrigin.Simulated ? DataOrigin.Simulated : device.Origin,
                AppVersion = AppInfo.Version,
                HasAudio = request.SaveAudio,
                Machine = withHardware ? hardware.Machine : null,
                TelemetryIntervalSeconds = withHardware ? hardware.Interval.TotalSeconds : 0,
                SensorCount = withHardware ? hardware.Sensors.Count : 0,
                Audio = new AudioCaptureSummary
                {
                    DeviceName = device.Name,
                    Kind = device.Kind,
                    SampleRate = source.SampleRate,
                    Format = status.Format?.ToString() ?? "",
                    RawMode = status.RawModeActive,
                    SystemEffects = status.SystemEffectsEnabled,
                    EndpointVolume = status.EndpointVolume,
                },
            };
            _recorder = _store.BeginSession(manifest, config, withHardware ? hardware.Sensors : [], new RecordingOptions { SaveAudio = request.SaveAudio });
            if (request.Map is not null) _recorder.SetMap(request.Map);
            _request = request;
            _source = withHardware ? hardware : null;
            _sampleRate = source.SampleRate;
            _extractor = new FeatureExtractor(config, this);
            _zero = double.NaN;
            _samplesWritten = 0;
            _overlap = 0;
            _broken = false;
            _deviceId = device.Id;
            _openSegment = null;
            _repeats.Clear();
            _frames.Clear();
            Interruption = RecordingInterruption.None;
            LatestFrame = null;
            if (_source is not null)
            {
                _source.SampleAvailable += OnTelemetry;
                _source.PowerEventOccurred += OnPowerEvent;
            }
        }
        _audio.AddConsumer(this);
        _log.LogInformation("Recording started ({Kind}, audio saved: {SaveAudio})", request.Kind, request.SaveAudio);
        StateChanged?.Invoke();
    }

    /// <summary>Adds a marker at the current time. Returns false before the first sample has arrived.</summary>
    public bool AddEvent(EventKind kind, string? label = null, EventOrigin origin = EventOrigin.User)
    {
        lock (_gate) return AddEventCore(_clock.Now, kind, label, origin);
    }

    /// <summary>Starts a labelled stretch; an open one is closed first. Repeats of a condition are numbered.</summary>
    public bool BeginSegment(string condition, LocalizedText label, string? positionId = null)
    {
        lock (_gate)
        {
            if (_recorder is null || double.IsNaN(_zero)) return false;
            EndSegmentCore();
            var repeat = _repeats[condition] = _repeats.GetValueOrDefault(condition) + 1;
            var now = Math.Max(0, _clock.Now - _zero);
            _openSegment = new SessionSegment
            {
                Id = $"{condition}#{repeat}", Start = now, End = now, Condition = condition, Label = label, Repeat = repeat, PositionId = positionId,
            };
            return true;
        }
    }

    /// <summary>Configuration of the running recording.</summary>
    public AnalysisConfig? Config { get { lock (_gate) return _extractor?.Config; } }

    /// <summary>Frames whose time lies in the range; needs <see cref="RecordingRequest.KeepFrames"/>.</summary>
    public IReadOnlyList<(FeatureFrame Frame, float[] SpectrogramDb)> FramesBetween(double start, double end)
    {
        lock (_gate) return [.. _frames.Where(f => f.Frame.Time >= start && f.Frame.Time <= end)];
    }

    /// <summary>Replaces the map description, for example after a custom position was added.</summary>
    public void SetMap(AcousticMapInfo map)
    {
        lock (_gate) _recorder?.SetMap(map);
    }

    /// <summary>Closes the open segment and returns it, or null when there was none.</summary>
    public SessionSegment? EndSegment()
    {
        lock (_gate) return EndSegmentCore();
    }

    /// <summary>Drops the open segment, for a phase the user wants to repeat.</summary>
    public void CancelSegment()
    {
        lock (_gate)
        {
            if (_openSegment is null) return;
            _repeats[_openSegment.Condition]--;
            _openSegment = null;
        }
    }

    /// <summary>Finishes the recording. Returns null when nothing was being recorded.</summary>
    public async Task<SessionManifest?> StopAsync(string? name = null)
    {
        if (Detach() is not { } recorder) return null;
        try
        {
            var manifest = await recorder.CompleteAsync(name ?? _request.Name).ConfigureAwait(false);
            _log.LogInformation("Recording finished after {Seconds:0.0} s", manifest.DurationSeconds);
            return manifest;
        }
        finally
        {
            // Also when it could not be closed (disk full): the recording is over, and the next start completes what was stored.
            await recorder.DisposeAsync().ConfigureAwait(false);
            StateChanged?.Invoke();
        }
    }

    /// <summary>Stops and deletes the recording.</summary>
    public async Task DiscardAsync()
    {
        if (Detach() is not { } recorder) return;
        await recorder.DiscardAsync().ConfigureAwait(false);
        await recorder.DisposeAsync().ConfigureAwait(false);
        StateChanged?.Invoke();
    }

    public async ValueTask DisposeAsync() => await StopAsync().ConfigureAwait(false);

    // ------------------------------------------------------------------ data

    void IAudioConsumer.Process(in AudioBlock block)
    {
        var interrupted = false;
        lock (_gate)
        {
            if (_recorder is null || _extractor is null || Interruption != RecordingInterruption.None) return;
            if (_recorder.Fault is { } fault)
            {
                _log.LogError(fault, "The recording can no longer be written");
                Interruption = RecordingInterruption.StorageFailed;
                interrupted = true;
            }
            else if (block.SampleRate != _sampleRate)
            {
                Interruption = RecordingInterruption.SampleRateChanged;
                AddEventCore(block.Timestamp, EventKind.DeviceChanged, null, EventOrigin.Automatic);
                interrupted = true;
            }
            else
            {
                if (double.IsNaN(_zero)) _zero = block.Timestamp;
                else if (block.Flags.HasFlag(AudioBlockFlags.Discontinuity)) OnGap(block.Timestamp);
                Append(block);
            }
        }
        if (interrupted) StateChanged?.Invoke();
    }

    void IFeatureSink.OnFrame(FeatureFrame frame, ReadOnlySpan<float> spectrogramDb)
    {
        frame.Time -= _zero;
        _recorder!.AppendFeature(frame);
        _recorder.AppendSpectrogramColumn(frame.Time, spectrogramDb);
        if (_request.KeepFrames && _frames.Count < MaxKeptFrames) _frames.Add((frame, spectrogramDb.ToArray()));
        LatestFrame = frame;
    }

    void IFeatureSink.OnEnvelope(double time, float broadband, float highBand)
    {
        _envelopeBroadband[0] = broadband;
        _envelopeHigh[0] = highBand;
        _recorder!.AppendEnvelope(time - _zero, _envelopeBroadband, _envelopeHigh);
    }

    private void Append(in AudioBlock block)
    {
        var samples = block.Samples.Span;
        var time = block.Timestamp;
        _end = time + block.Duration;
        if (_overlap > 0)
        {
            var skip = (int)Math.Min(_overlap, samples.Length);
            _overlap -= skip;
            samples = samples[skip..];
            time += skip / (double)_sampleRate;
            if (samples.IsEmpty) return;
        }
        _recorder!.AppendAudio(samples);
        _samplesWritten += samples.Length;
        _extractor!.Process(samples, time, _broken ? block.Flags | AudioBlockFlags.Discontinuity : block.Flags);
        _broken = false;
    }

    /// <summary>
    /// Marks lost audio and pads the WAV file with silence so its position keeps matching session time. However long the
    /// interruption was (a night asleep): with less silence than time, everything after it would be heard at the wrong place.
    /// </summary>
    private void OnGap(double timestamp)
    {
        _broken = true;
        if (_audio.Source?.Device.Id is { } id && id != _deviceId)
        {
            _deviceId = id;
            AddEventCore(timestamp, EventKind.DeviceChanged, null, EventOrigin.Automatic);
        }
        AddEventCore(timestamp, EventKind.DataGap, null, EventOrigin.Automatic);
        // The clock of a phone can be corrected backwards. Time must not run twice.
        _overlap = Math.Max(0, (long)((_end - timestamp) * _sampleRate));
        var missing = (long)((timestamp - _zero) * _sampleRate) - _samplesWritten;
        if (missing <= 0 || _overlap > 0) return;
        _recorder!.AppendSilence(missing);
        _samplesWritten += missing;
    }

    private void OnTelemetry(TelemetrySample sample)
    {
        lock (_gate)
        {
            if (_recorder is null || double.IsNaN(_zero) || sample.Time < _zero) return;
            _recorder.AppendTelemetry(new TelemetrySample(sample.Time - _zero, sample.Values));
        }
    }

    private void OnPowerEvent(PowerEvent e)
    {
        EventKind? kind = e.Kind switch
        {
            PowerEventKind.AcConnected => EventKind.ChargerPlugged,
            PowerEventKind.AcDisconnected => EventKind.ChargerUnplugged,
            PowerEventKind.Suspending => EventKind.Suspended,
            PowerEventKind.Resumed => EventKind.Resumed,
            _ => null,
        };
        if (kind is null) return;
        lock (_gate) AddEventCore(e.Time, kind.Value, null, EventOrigin.Automatic);
    }

    private bool AddEventCore(double clockTime, EventKind kind, string? label, EventOrigin origin)
    {
        if (_recorder is null || double.IsNaN(_zero)) return false;
        _recorder.AddEvent(new TimelineEvent { Time = Math.Max(0, clockTime - _zero), Kind = kind, Label = label, Origin = origin });
        return true;
    }

    private SessionSegment? EndSegmentCore()
    {
        if (_openSegment is not { } open || _recorder is null) return null;
        _openSegment = null;
        var done = open with { End = Math.Max(open.Start, _clock.Now - _zero) };
        _recorder.AddSegment(done);
        return done;
    }

    private ISessionRecorder? Detach()
    {
        ISessionRecorder? recorder;
        lock (_gate)
        {
            if (_recorder is null) return null;
            EndSegmentCore();
            recorder = _recorder;
            _recorder = null;
            _extractor = null;
            if (_source is not null)
            {
                _source.SampleAvailable -= OnTelemetry;
                _source.PowerEventOccurred -= OnPowerEvent;
                _source = null;
            }
        }
        _audio.RemoveConsumer(this);
        return recorder;
    }
}
