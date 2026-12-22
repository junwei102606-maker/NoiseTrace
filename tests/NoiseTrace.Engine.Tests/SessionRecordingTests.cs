using NoiseTrace.Audio;
using NoiseTrace.Core;
using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Localization;
using NoiseTrace.Core.Sessions;
using NoiseTrace.Engine;
using NoiseTrace.Storage;

namespace NoiseTrace.Engine.Tests;

internal sealed class ScriptedHardware : IHardwareMonitor
{
    public DataOrigin Origin => DataOrigin.Simulated;
    public MachineInfo Machine { get; } = new() { CpuName = "Test CPU" };
    public bool IsElevated => false;
    public bool IsRunning => true;
    public TimeSpan Interval => TimeSpan.FromSeconds(1);
    public IReadOnlyList<SensorDescriptor> Sensors { get; } =
    [
        new() { Id = "t/gpu/power", Hardware = HardwareKind.Gpu, HardwareName = "GPU", Kind = SensorKind.Power, Role = SensorRole.GpuPower, Name = "Power", Unit = "W", Provider = "Test", Origin = DataOrigin.Simulated },
    ];
    public IReadOnlyList<UnavailableSensor> Unavailable => [];
    public IReadOnlyList<ProviderStatus> Providers => [];
    public TelemetrySample? Latest => null;
    public event Action<TelemetrySample>? SampleAvailable;
    public event Action<PowerEvent>? PowerEventOccurred;
    public void Push(double time, float value) => SampleAvailable?.Invoke(new TelemetrySample(time, [value]));
    public void Raise(double time, PowerEventKind kind) => PowerEventOccurred?.Invoke(new PowerEvent(time, kind));
    public Task InitializeAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task StartAsync(TimeSpan interval, CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task StopAsync() => Task.CompletedTask;
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

public sealed class SessionRecordingTests : IAsyncLifetime
{
    private const int Rate = 48000;
    private const double Start = 1000; // clock seconds at which the source starts

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "noisetrace-engine-" + Guid.NewGuid().ToString("N"));
    private readonly ManualClock _clock = new(Start);
    private readonly ScriptedHardware _hardware = new();
    private readonly AudioMonitor _monitor = new();
    private readonly Counter _counter = new();
    private SessionStore _store = null!;
    private ManualAudioSource _source = null!;
    private SessionRecording _recording = null!;
    private long _index;

    private sealed class Counter : IAudioConsumer
    {
        public long Samples;
        public void Process(in AudioBlock block) => Interlocked.Add(ref Samples, block.Count);
    }

    public async ValueTask InitializeAsync()
    {
        _store = new SessionStore(_dir);
        _source = new ManualAudioSource(new AudioDeviceInfo { Id = "t", Name = "Test", Kind = AudioSourceKind.Simulator, Origin = DataOrigin.Simulated }, Rate);
        _recording = new SessionRecording(_store, _monitor, () => _hardware, _clock);
        await _monitor.StartAsync(() => _source);
    }

    public async ValueTask DisposeAsync()
    {
        await _recording.DisposeAsync();
        await _monitor.DisposeAsync();
        _store.Dispose();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    /// <summary>Feeds a tone in real block sizes while the clock and 1 Hz telemetry advance with it.</summary>
    private void Feed(double seconds, double amplitude, double hz = 2000)
    {
        var block = new float[Rate / 100];
        for (var b = 0; b < (int)Math.Round(seconds * 100); b++)
        {
            for (var i = 0; i < block.Length; i++) block[i] = (float)(amplitude * Math.Sin(2 * Math.PI * hz * (_index + i) / Rate));
            Assert.True(_source.Write(block, Start + _index / (double)Rate));
            _index += block.Length;
            _clock.Set(Start + _index / (double)Rate);
            if (_index % Rate == 0)
            {
                Drain();
                _hardware.Push(_clock.Now, (float)(amplitude * 1000));
            }
        }
        Drain();
    }

    private void Drain() => Assert.True(SpinWait.SpinUntil(() => Interlocked.Read(ref _counter.Samples) >= _index - _base, 10_000));
    private long _base;

    private void BeginCounting()
    {
        // The counter is added after the recorder, so a counted block has already passed through it.
        _monitor.AddConsumer(_counter);
        _base = _index;
    }

    [Fact]
    public async Task Audio_telemetry_and_events_share_one_time_axis()
    {
        _recording.Start(new RecordingRequest { SaveAudio = true, Name = "Test" });
        BeginCounting();
        Feed(5, 0.01);
        Assert.True(_recording.AddEvent(EventKind.LoadStarted));
        _hardware.Raise(_clock.Now, PowerEventKind.AcConnected);
        Feed(5, 0.1);
        Assert.Equal(10, _recording.Elapsed, 6);
        var manifest = await _recording.StopAsync();

        Assert.NotNull(manifest);
        Assert.Equal(SessionState.Complete, manifest.State);
        Assert.Equal(DataOrigin.Simulated, manifest.Origin);
        var data = _store.Load(manifest.Id);

        // Level steps from -40 to -20 dBFS at 5 s; a frame whose window straddles the step lies in between.
        var f = data.Features!;
        Assert.All(Enumerable.Range(0, f.Count).Where(i => f.Time[i] < 4.7), i => Assert.Equal(-40, f.RmsDb[i], 0.5));
        Assert.All(Enumerable.Range(0, f.Count).Where(i => f.Time[i] > 5.3), i => Assert.Equal(-20, f.RmsDb[i], 0.5));
        Assert.InRange(f.Time[0], 0.1, 0.3); // centre of the first 0.34 s window
        Assert.Equal(f.Count, data.Spectrogram!.Columns);

        // Telemetry at 1..10 s of session time, with its step at the same place.
        Assert.Equal(10, data.Telemetry.Count);
        for (var i = 0; i < 10; i++)
        {
            Assert.Equal(i + 1, data.Telemetry.Time[i], 6);
            Assert.Equal(i < 5 ? 10f : 100f, data.Telemetry.Values[0][i], 1e-3f);
        }

        Assert.Contains(data.Events, e => e is { Kind: EventKind.LoadStarted, Origin: EventOrigin.User } && Math.Abs(e.Time - 5) < 1e-6);
        Assert.Contains(data.Events, e => e is { Kind: EventKind.ChargerPlugged, Origin: EventOrigin.Automatic } && Math.Abs(e.Time - 5) < 1e-6);

        // The tone is found and the WAV file has the same length and position.
        Assert.All(Enumerable.Range(0, f.Count).Where(i => f.Time[i] > 5.3), i => Assert.Equal(2000, f.Tones[i][0].FrequencyHz, 1f));
        using var wav = new WavReader(data.AudioPath!);
        Assert.Equal(10, wav.DurationSeconds, 3);
        // 250 envelope values per second, adjacent.
        Assert.InRange(data.Envelope!.Count, 2495, 2500);
    }

    /// <summary>Forty seconds are more than the recorder can buffer: a phone out of reach, a microphone plugged in again.</summary>
    [Theory]
    [InlineData(3)]
    [InlineData(40)]
    public async Task Lost_audio_is_marked_and_the_file_stays_aligned(int lost)
    {
        _recording.Start(new RecordingRequest { SaveAudio = true });
        BeginCounting();
        Feed(1.5, 0.1);
        _index += lost * Rate; // these seconds never arrive
        _base += lost * Rate;
        _source.NotifyDiscontinuity();
        Feed(1.5, 0.1);
        var manifest = await _recording.StopAsync();
        var data = _store.Load(manifest!.Id);
        var gap = Assert.Single(data.Events, e => e.Kind == EventKind.DataGap);
        Assert.Equal(1.5 + lost, gap.Time, 2);
        using var wav = new WavReader(data.AudioPath!);
        Assert.Equal(3 + lost, wav.DurationSeconds, 2);
        // The sound is there from the first moment after the interruption.
        var pcm = wav.ReadToEnd();
        var back = pcm.AsSpan((int)((1.5 + lost) * Rate));
        for (var i = 0; i + 480 <= back.Length; i += 480) Assert.True(back.Slice(i, 480).IndexOfAnyExceptInRange(-0.09f, 0.09f) >= 0, $"Silence {i / (double)Rate:0.00} s after the return");
        Assert.Contains(data.Features!.Discontinuity, d => d);
        Assert.DoesNotContain(data.Features.Time, t => t > 1.7 && t < 1.5 + lost);
    }

    [Fact]
    public async Task Segments_are_numbered_per_condition_and_cancelled_ones_leave_no_trace()
    {
        _recording.Start(new RecordingRequest { Kind = SessionKind.GuidedTest, GuidedTestId = "charger" });
        Assert.False(_recording.BeginSegment("on", new LocalizedText("x"))); // no sample yet, so no time axis
        BeginCounting();
        Feed(1, 0.1);
        Assert.True(_recording.BeginSegment("on", new LocalizedText("x")));
        Feed(1, 0.1);
        _recording.CancelSegment();
        Assert.True(_recording.BeginSegment("on", new LocalizedText("x")));
        Feed(2, 0.1);
        Assert.True(_recording.BeginSegment("off", new LocalizedText("y"))); // closes the previous one
        Feed(1, 0.1);
        Assert.True(_recording.BeginSegment("on", new LocalizedText("x")));
        Feed(1, 0.1);
        var manifest = await _recording.StopAsync();
        var segments = _store.Load(manifest!.Id).Segments;
        Assert.Equal(["on#1", "off#1", "on#2"], segments.Select(s => s.Id));
        Assert.Equal((2.0, 4.0), (Math.Round(segments[0].Start, 3), Math.Round(segments[0].End, 3)));
    }

    /// <summary>A store whose recorder reports a full disk when told to.</summary>
    private class FullDisk : System.Reflection.DispatchProxy
    {
        public ISessionStore Inner = null!;
        public FaultyRecorder? Recorder;
        protected override object? Invoke(System.Reflection.MethodInfo? method, object?[]? args)
        {
            var result = method!.Invoke(Inner, args);
            return result is ISessionRecorder recorder ? Recorder = new FaultyRecorder(recorder) : result;
        }
    }

    /// <summary>A file played through the live charts was recorded at another time. Readings of this moment would invent a connection.</summary>
    [Fact]
    public async Task Playing_a_file_is_recorded_without_the_readings_of_this_pc()
    {
        await using var monitor = new AudioMonitor();
        var file = new ManualAudioSource(new AudioDeviceInfo { Id = "f", Name = "noise.wav", Kind = AudioSourceKind.File, Origin = DataOrigin.Imported }, Rate);
        await monitor.StartAsync(() => file, TestContext.Current.CancellationToken);
        await using var recording = new SessionRecording(_store, monitor, () => _hardware, _clock);
        recording.Start(new RecordingRequest());
        var block = new float[Rate / 10];
        for (var b = 0; b < 20; b++)
        {
            Assert.True(file.Write(block, Start + b * 0.1));
            _hardware.Push(Start + b * 0.1, 100);
        }
        Assert.True(SpinWait.SpinUntil(() => recording.LatestFrame is { Time: > 1.5 }, 10_000));
        var manifest = await recording.StopAsync();
        Assert.True(manifest!.IsSoundOnly);
        Assert.Null(manifest.Machine);
        Assert.Equal(0, _store.Load(manifest.Id).Telemetry.Count);
    }

    private sealed class FaultyRecorder(ISessionRecorder inner) : ISessionRecorder
    {
        public Exception? Fault { get; set; }
        public Guid SessionId => inner.SessionId;
        public double DurationSeconds => inner.DurationSeconds;
        public void AppendAudio(ReadOnlySpan<float> samples) => inner.AppendAudio(samples);
        public void AppendFeature(Core.Signal.FeatureFrame frame) => inner.AppendFeature(frame);
        public void AppendSpectrogramColumn(double time, ReadOnlySpan<float> db) => inner.AppendSpectrogramColumn(time, db);
        public void AppendEnvelope(double startTime, ReadOnlySpan<float> broadband, ReadOnlySpan<float> highBand) => inner.AppendEnvelope(startTime, broadband, highBand);
        public void AppendTelemetry(TelemetrySample sample) => inner.AppendTelemetry(sample);
        public void AddEvent(TimelineEvent timelineEvent) => inner.AddEvent(timelineEvent);
        public void RemoveEvent(Guid eventId) => inner.RemoveEvent(eventId);
        public void AddSegment(SessionSegment segment) => inner.AddSegment(segment);
        public void SetMap(AcousticMapInfo map) => inner.SetMap(map);
        public Task<SessionManifest> CompleteAsync(string? name = null, string? notes = null) => inner.CompleteAsync(name, notes);
        public Task DiscardAsync() => inner.DiscardAsync();
        public ValueTask DisposeAsync() => inner.DisposeAsync();
    }

    [Fact]
    public async Task Full_disk_interrupts_the_recording_and_keeps_what_was_written()
    {
        var store = System.Reflection.DispatchProxy.Create<ISessionStore, FullDisk>();
        var disk = (FullDisk)store;
        disk.Inner = _store;
        await using var recording = new SessionRecording(store, _monitor, () => _hardware, _clock);
        var notified = 0;
        recording.Start(new RecordingRequest { SaveAudio = true });
        recording.StateChanged += () => notified++;
        BeginCounting();
        Feed(2, 0.1);
        Assert.Equal(RecordingInterruption.None, recording.Interruption);
        disk.Recorder!.Fault = new IOException("There is not enough space on the disk.");
        Feed(1, 0.1);
        Assert.Equal(RecordingInterruption.StorageFailed, recording.Interruption);
        Assert.Equal(1, notified);
        var manifest = await recording.StopAsync();
        Assert.Equal(2, _store.Load(manifest!.Id).Features!.Time[^1], 0.3);
    }

    [Fact]
    public async Task Discard_leaves_nothing_behind()
    {
        _recording.Start(new RecordingRequest { SaveAudio = true });
        BeginCounting();
        Feed(1, 0.1);
        await _recording.DiscardAsync();
        Assert.False(_recording.IsRecording);
        Assert.Empty(_store.List());
    }

    /// <summary>Runs the guided test against the recording, confirming every instruction.</summary>
    private void RunToStage(GuidedTestRunner runner, Func<bool> done, double limit = 600)
    {
        for (var t = 0.0; t < limit && !done(); t += 0.5)
        {
            runner.Tick();
            if (runner.Stage == GuidedStage.Instruction && runner.CueDetected is null) runner.Confirm();
            Feed(0.5, 0.1);
        }
        Assert.True(done());
    }

    [Fact]
    public async Task Guided_test_measures_every_phase_of_every_round()
    {
        _recording.Start(new RecordingRequest { Kind = SessionKind.GuidedTest, GuidedTestId = "custom" });
        BeginCounting();
        var runner = new GuidedTestRunner(GuidedTestDefinition.Custom("open", "closed", 10, 2), _recording, _ => float.NaN);
        runner.Begin();
        Assert.Equal(0, runner.Progress);
        RunToStage(runner, () => runner.Stage == GuidedStage.Finished);
        Assert.True(runner.IsComplete);
        Assert.Equal(1, runner.Progress);
        var manifest = await _recording.StopAsync();
        var segments = _store.Load(manifest!.Id).Segments;
        Assert.Equal(["custom-a#1", "custom-b#1", "custom-a#2", "custom-b#2"], segments.Select(s => s.Id));
        Assert.All(segments, s => Assert.InRange(s.Duration, 9.9, 10.6)); // the test polls every 0.5 s
        Assert.All(segments.Zip(segments.Skip(1)), p => Assert.True(p.Second.Start - p.First.End >= GuidedTestRunner.SettlingSeconds));
    }

    [Fact]
    public async Task Charger_phase_starts_by_itself_and_is_repeated_when_the_plug_is_pulled_too_early()
    {
        _recording.Start(new RecordingRequest { Kind = SessionKind.GuidedTest, GuidedTestId = "charger" });
        BeginCounting();
        Feed(0.5, 0.1);
        var ac = 1f;
        var runner = new GuidedTestRunner(GuidedTestDefinition.BuiltIn.Single(t => t.Id == "charger"), _recording,
            role => role == SensorRole.AcOnline ? ac : role == SensorRole.BatteryLevel ? 80 : float.NaN);
        runner.Begin();
        runner.Tick();
        Assert.Equal(GuidedStage.Instruction, runner.Stage); // asks to unplug, charger still connected
        Assert.Equal(false, runner.CueDetected);
        ac = 0;
        RunToStage(runner, () => runner.Stage == GuidedStage.Measuring, 10);
        Feed(5, 0.1);
        ac = 1; // plugged in during the "on battery" measurement
        runner.Tick();
        Assert.Equal(GuidedStage.Instruction, runner.Stage);
        Assert.Equal(0, runner.Step);
        ac = 0;
        RunToStage(runner, () => runner.Step == 1, 60);
        runner.Finish();
        var manifest = await _recording.StopAsync();
        var segment = Assert.Single(_store.Load(manifest!.Id).Segments);
        Assert.Equal("ac-off#1", segment.Id);
    }

    [Fact]
    public void Every_guided_test_has_all_its_texts_in_both_languages()
    {
        var localizer = new JsonLocalizer().RegisterAssembly(typeof(GuidedTestRunner).Assembly);
        Assert.Equal(6, GuidedTestDefinition.BuiltIn.Count);
        foreach (var test in GuidedTestDefinition.BuiltIn.Append(GuidedTestDefinition.Custom("a", "b", 20, 2)))
        foreach (var text in test.Phases.SelectMany(p => new[] { p.Label, p.Instruction }).Append(test.Title).Append(test.Description).Where(t => !t.IsLiteral))
        foreach (var language in new[] { "en", "zh-CN" })
            Assert.True(localizer.HasKey(text.Key, language), $"{language}: {text.Key}");
        Assert.Equal(localizer.Keys("en").Order(), localizer.Keys("zh-CN").Order());
    }

    [Theory]
    [InlineData(-50, 1, false, EnvironmentVerdict.Good)]
    [InlineData(-95, 1, false, EnvironmentVerdict.TooQuiet)]
    [InlineData(-50, 10, false, EnvironmentVerdict.Unsteady)]
    [InlineData(-10, 1, true, EnvironmentVerdict.Clipping)]
    public void Environment_check(double level, double spread, bool clipped, EnvironmentVerdict expected)
    {
        var levels = Enumerable.Range(0, 60).Select(i => (float)(level + spread * Math.Sin(i))).ToList();
        Assert.Equal(expected, EnvironmentCheck.Judge(levels, clipped));
    }
    [Fact]
    public async Task Recording_needs_a_running_source()
    {
        await _monitor.StopAsync();
        Assert.Throws<InvalidOperationException>(() => _recording.Start(new RecordingRequest()));
    }
}
