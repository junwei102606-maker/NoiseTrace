using System.Numerics;
using System.Runtime.InteropServices;
using NoiseTrace.Core;
using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Localization;
using NoiseTrace.Core.Sessions;
using NoiseTrace.Core.Signal;
using NoiseTrace.Dsp;
using NoiseTrace.Dsp.Synthesis;

namespace NoiseTrace.Verification.Engine;

/// <summary>
/// The library of the user, as far as the checks may touch it: every recording made through it is written down first and deleted at the end of
/// the run, or at the next start when NoiseTrace was cut off. Recordings of the user are only passed through.
/// </summary>
internal sealed class TemporaryLibrary(ISessionStore inner, string folder) : ISessionStore, IAsyncDisposable
{
    public const string Key = "storage.library";

    private readonly Lock _gate = new();
    private readonly List<Guid> _mine = [];

    public static TemporaryLibrary For(CheckContext context)
    {
        if (context.Get<TemporaryLibrary>(Key) is { } known) return known;
        var library = new TemporaryLibrary(context.Host.Sessions, context.Host.TemporaryDirectory);
        context.Set(Key, library);
        return library;
    }

    public string RootPath => inner.RootPath;
    public event Action? LibraryChanged { add => inner.LibraryChanged += value; remove => inner.LibraryChanged -= value; }

    /// <summary>What the recorder of a session was given, to be compared with what the library returns.</summary>
    public RecorderTap? LastTap { get; private set; }

    public ISessionRecorder BeginSession(SessionManifest manifest, AnalysisConfig analysis, IReadOnlyList<SensorDescriptor> sensors, RecordingOptions options)
    {
        Remember(manifest.Id);
        return LastTap = new RecorderTap(inner.BeginSession(manifest, analysis, sensors, options), options.SaveAudio);
    }

    public async Task<Guid> ImportAsync(string sourcePath, CancellationToken cancellationToken = default)
    {
        var id = await inner.ImportAsync(sourcePath, cancellationToken).ConfigureAwait(false);
        Remember(id);
        return id;
    }

    private void Remember(Guid id)
    {
        SessionLedger.Remember(folder, id);
        lock (_gate) _mine.Add(id);
    }

    /// <summary>Deletes one of the recordings made here, never one of the user.</summary>
    public void Delete(Guid id)
    {
        lock (_gate)
            if (!_mine.Contains(id)) throw new InvalidOperationException("This recording was not made by the validation.");
        inner.Delete(id);
        SessionLedger.Forget(folder, id);
        lock (_gate) _mine.Remove(id);
    }

    public async ValueTask DisposeAsync()
    {
        Guid[] left;
        lock (_gate) left = [.. _mine];
        foreach (var id in left)
        {
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    Delete(id);
                    break;
                }
                catch (Exception) when (attempt < 8)
                {
                    await Task.Delay(25 << Math.Min(attempt, 4)).ConfigureAwait(false); // a recorder or an export is still closing its files
                }
            }
        }
    }

    public IReadOnlyList<SessionManifest> List() => inner.List();
    public SessionManifest? GetManifest(Guid id) => inner.GetManifest(id);
    public SessionData Load(Guid id) => inner.Load(id);
    public void SaveAnalysis(Guid id, AnalysisReport report) => inner.SaveAnalysis(id, report);
    public void UpdateDetails(Guid id, string name, string notes, IReadOnlyList<string>? tags = null) => inner.UpdateDetails(id, name, notes, tags);
    public void SaveEvents(Guid id, IReadOnlyList<TimelineEvent> events) => inner.SaveEvents(id, events);
    public Task ExportAsync(Guid id, string destinationPath, SessionExportOptions options, CancellationToken cancellationToken = default) => inner.ExportAsync(id, destinationPath, options, cancellationToken);
    public IReadOnlyList<Guid> RecoverInterrupted() => []; // the user's own unfinished recordings are not the business of a check
    public long GetTotalSizeBytes() => inner.GetTotalSizeBytes();
    public void Dispose() { } // the library belongs to the app
}

/// <summary>
/// Notes what a recorder is given: how much of everything, and a check sum of every stretch of 4096 samples. The recording can be compared with
/// it sample by sample without keeping the sound a second time.
/// </summary>
internal sealed class RecorderTap(ISessionRecorder inner, bool withAudio) : ISessionRecorder
{
    private long _frames, _telemetry, _envelope;
    private readonly HashSet<Guid> _events = [];
    private int _segments;

    public SampleDigest Sound { get; } = new();
    public long Frames => Interlocked.Read(ref _frames);
    public long Telemetry => Interlocked.Read(ref _telemetry);
    public long EnvelopeValues => Interlocked.Read(ref _envelope);
    public int Events { get { lock (_events) return _events.Count; } }
    public int Segments => Volatile.Read(ref _segments);

    public Guid SessionId => inner.SessionId;
    public double DurationSeconds => inner.DurationSeconds;
    public Exception? Fault => inner.Fault;
    public double QueueFill => inner.QueueFill;
    public bool WaitForDrain(TimeSpan timeout) => inner.WaitForDrain(timeout);

    public void AppendAudio(ReadOnlySpan<float> samples)
    {
        if (withAudio) Sound.Add(samples);
        inner.AppendAudio(samples);
    }

    public void AppendSilence(long samples)
    {
        if (withAudio) Sound.AddSilence(samples);
        inner.AppendSilence(samples);
    }

    public void AppendFeature(FeatureFrame frame)
    {
        Interlocked.Increment(ref _frames);
        inner.AppendFeature(frame);
    }

    public void AppendSpectrogramColumn(double time, ReadOnlySpan<float> db) => inner.AppendSpectrogramColumn(time, db);

    public void AppendEnvelope(double startTime, ReadOnlySpan<float> broadband, ReadOnlySpan<float> highBand)
    {
        Interlocked.Add(ref _envelope, broadband.Length);
        inner.AppendEnvelope(startTime, broadband, highBand);
    }

    public void AppendTelemetry(TelemetrySample sample)
    {
        Interlocked.Increment(ref _telemetry);
        inner.AppendTelemetry(sample);
    }

    public void AddEvent(TimelineEvent timelineEvent)
    {
        lock (_events) _events.Add(timelineEvent.Id);
        inner.AddEvent(timelineEvent);
    }

    public void RemoveEvent(Guid eventId)
    {
        lock (_events) _events.Remove(eventId);
        inner.RemoveEvent(eventId);
    }

    public void AddSegment(SessionSegment segment)
    {
        Interlocked.Increment(ref _segments);
        inner.AddSegment(segment);
    }

    public void SetMap(AcousticMapInfo map) => inner.SetMap(map);
    public Task<SessionManifest> CompleteAsync(string? name = null, string? notes = null) => inner.CompleteAsync(name, notes);
    public Task DiscardAsync() => inner.DiscardAsync();
    public ValueTask DisposeAsync() => inner.DisposeAsync();
}

/// <summary>Check sums of sound in the form in which it is stored: 16 bits, as <see cref="WavWriter"/> rounds them.</summary>
internal sealed class SampleDigest
{
    private const int Stretch = 4096;
    private readonly short[] _buffer = new short[Stretch];
    private readonly List<uint> _sums = [];
    private int _filled;

    public long Samples { get; private set; }

    /// <summary>Samples on their way to a file.</summary>
    public void Add(ReadOnlySpan<float> samples)
    {
        foreach (var x in samples) Append((short)(int)MathF.Round(Math.Clamp(x, -1f, 1f) * 32767f));
    }

    /// <summary>Samples that come out of a file, which <see cref="WavReader"/> has divided by 32768.</summary>
    public void AddStored(ReadOnlySpan<float> samples)
    {
        foreach (var x in samples) Append((short)MathF.Round(x * 32768f));
    }

    public void AddSilence(long samples)
    {
        for (; samples > 0; samples--) Append(0);
    }

    private void Append(short value)
    {
        _buffer[_filled++] = value;
        Samples++;
        if (_filled == Stretch) Close();
    }

    private void Close()
    {
        var sum = uint.MaxValue;
        foreach (var part in MemoryMarshal.Cast<short, ulong>(_buffer.AsSpan(0, _filled / 4 * 4))) sum = BitOperations.Crc32C(sum, part);
        for (var i = _filled / 4 * 4; i < _filled; i++) sum = BitOperations.Crc32C(sum, (ushort)_buffer[i]);
        _sums.Add(sum);
        _filled = 0;
    }

    /// <summary>Stretches that differ, including those that exist on one side only. Closes both.</summary>
    public int Differences(SampleDigest other)
    {
        if (_filled > 0) Close();
        if (other._filled > 0) other.Close();
        var same = 0;
        for (var i = 0; i < Math.Min(_sums.Count, other._sums.Count); i++)
            if (_sums[i] == other._sums[i]) same++;
        return Math.Max(_sums.Count, other._sums.Count) - same;
    }
}

/// <summary>
/// A short recording that was computed, not heard: a tone in noise with invented readings, one of which is missing for a while. Marked as
/// simulated like everything invented. Lets storing be tested exactly, and without a microphone.
/// </summary>
internal static class ComputedSession
{
    public const int SampleRate = 48000;
    public const double ToneHz = 1000.7;
    private const double ToneDb = -30;

    public static readonly SensorDescriptor[] Sensors =
    [
        Sensor("load", HardwareKind.Cpu, SensorKind.Load, SensorRole.CpuLoad),
        Sensor("power", HardwareKind.Gpu, SensorKind.Power, SensorRole.GpuPower),
    ];

    private static SensorDescriptor Sensor(string name, HardwareKind hardware, SensorKind kind, SensorRole role) => new()
    {
        Id = "computed/" + name, Name = name, Hardware = hardware, HardwareName = "computed", Kind = kind, Role = role, Unit = SensorDescriptor.UnitFor(kind), Provider = "computed",
        Origin = DataOrigin.Simulated,
    };

    /// <summary>Reading of one second. The power is missing in the third one: it has to come back as missing, not as zero.</summary>
    public static float[] Values(int second) => [20 + second, second == 2 ? float.NaN : 100 + 5 * second];

    public static async Task<(SessionManifest Manifest, RecorderTap Tap)> WriteAsync(TemporaryLibrary library, IClock clock, string name, int seconds, bool audio, CancellationToken cancellationToken)
    {
        var config = AnalysisConfig.ForSampleRate(SampleRate);
        await using var recorder = library.BeginSession(new SessionManifest
        {
            Id = Guid.NewGuid(), Name = name, CreatedUtc = clock.UtcNow, State = SessionState.Recording, Origin = DataOrigin.Simulated, AppVersion = AppInfo.Version, HasAudio = audio,
            TelemetryIntervalSeconds = 1, SensorCount = Sensors.Length, Audio = new AudioCaptureSummary { Kind = AudioSourceKind.Simulator, SampleRate = SampleRate, DeviceName = "computed" },
        }, config, Sensors, new RecordingOptions { SaveAudio = audio });
        var tap = library.LastTap!;
        var extractor = new FeatureExtractor(config, new Sink(recorder));
        var sound = Signals.Mix(Signals.Sine(SampleRate, seconds, ToneHz, ToneDb), Signals.WhiteNoise(SampleRate, seconds, -60, 3));
        for (var second = 0; second < seconds; second++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var part = sound.AsSpan(second * SampleRate, SampleRate).ToArray();
            recorder.AppendAudio(part);
            extractor.Process(part, second);
            recorder.AppendTelemetry(new TelemetrySample(second, Values(second)));
            // Far faster than real time, so the disk needs the chance to follow.
            if (!recorder.WaitForDrain(TimeSpan.FromSeconds(10)) && recorder.Fault is null) throw new TimeoutException();
            if (recorder.Fault is { } fault) throw new IOException("storage", fault);
        }
        recorder.AddEvent(new TimelineEvent { Time = 1, Kind = EventKind.LoadStarted });
        recorder.AddSegment(new SessionSegment { Id = "a", Start = 0, End = seconds / 2.0, Condition = SessionConditions.Idle, Label = LocalizedText.Literal("A") });
        recorder.AddSegment(new SessionSegment { Id = "b", Start = seconds / 2.0, End = seconds, Condition = SessionConditions.Active, Label = LocalizedText.Literal("B") });
        var manifest = await recorder.CompleteAsync(name).ConfigureAwait(false);
        if (recorder.Fault is { } late) throw new IOException("storage", late);
        return (manifest, tap);
    }

    private sealed class Sink(ISessionRecorder recorder) : IFeatureSink
    {
        private readonly float[] _broad = new float[1], _high = new float[1];

        public void OnFrame(FeatureFrame frame, ReadOnlySpan<float> spectrogramDb)
        {
            recorder.AppendFeature(frame);
            recorder.AppendSpectrogramColumn(frame.Time, spectrogramDb);
        }

        public void OnEnvelope(double time, float broadband, float highBand)
        {
            (_broad[0], _high[0]) = (broadband, highBand);
            recorder.AppendEnvelope(time, _broad, _high);
        }
    }
}
