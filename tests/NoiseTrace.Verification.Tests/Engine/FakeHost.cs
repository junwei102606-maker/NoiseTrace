using System.Diagnostics;
using NoiseTrace.Audio;
using NoiseTrace.Core;
using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Sessions;
using NoiseTrace.Core.Signal;
using NoiseTrace.Dsp.Synthesis;
using NoiseTrace.Storage;

namespace NoiseTrace.Verification.Tests.Engine;

/// <summary>Real time, only faster: everything that waits on it is over sooner, and all time stamps still fit together.</summary>
public sealed class FastClock(double speed) : IClock
{
    private readonly long _start = Stopwatch.GetTimestamp();

    /// <summary>
    /// A PC that is busy with something else is a very slow PC in here, and lost sound would be measured that nobody has lost. So these tests go before
    /// other programs of normal priority, such as the tests of other projects that run at the same time.
    /// </summary>
    static FastClock()
    {
        using var process = Process.GetCurrentProcess();
        process.PriorityClass = ProcessPriorityClass.AboveNormal;
    }

    public double Speed => speed;
    public double Now => 1000 + speed * (Stopwatch.GetTimestamp() - _start) / Stopwatch.Frequency;
    public DateTimeOffset UtcNow => new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero).AddSeconds(Now);
}

/// <summary>A pretended microphone and everything that can be wrong with it. Can be changed while it is running.</summary>
public sealed class FakeMicrophone(string id)
{
    public string Id { get; } = id;
    public string Name { get; init; } = "Microphone of somebody";
    public int SampleRate { get; init; } = 32000;
    public IReadOnlyList<int> SupportedRates { get; init; } = [32000, 48000];
    /// <summary>Rates the driver promises and then refuses.</summary>
    public IReadOnlyList<int> BrokenRates { get; init; } = [];
    public bool IsDefault { get; init; } = true;
    public volatile bool Plugged = true;
    /// <summary>What opening it answers; None = it opens.</summary>
    public AudioIssue Refuses { get; set; }
    /// <summary>Opens, but no sound arrives.</summary>
    public bool Silent { get; set; }
    /// <summary>Opening never returns, whatever happens.</summary>
    public bool HangsOpening { get; set; }
    /// <summary>After being plugged in again it stays dead.</summary>
    public bool StaysDead { get; set; }
    public double DriftPpm { get; init; }
    /// <summary>Scatter of the time stamps, seconds.</summary>
    public double Jitter { get; init; }
    /// <summary>Loses this much sound every <see cref="LossEvery"/> seconds; announced by Windows, or not.</summary>
    public double LossSeconds { get; init; }
    public double LossEvery { get; init; } = 2;
    public bool LossAnnounced { get; init; } = true;
    public Tristate RawActive { get; init; } = Tristate.Yes;
    public Tristate Effects { get; init; } = Tristate.No;
    public bool Muted { get; init; }
    /// <summary>One second of sound that is repeated. Null = quiet noise with a hum.</summary>
    public Func<int, float[]>? Sound { get; init; }

    internal float[] Samples(int rate) => Sound?.Invoke(rate) ?? Signals.Mix(Signals.WhiteNoise(rate, 1, -50, 5), Signals.Sine(rate, 1, 200, -45));

    internal AudioDeviceInfo Info => new()
    {
        Id = Id, Name = Name, Kind = AudioSourceKind.Simulator, Origin = DataOrigin.Simulated, IsDefault = IsDefault, IsActive = Plugged, MixFormat = new AudioFormat(SampleRate, 2, 32, true),
        SupportedSampleRates = SupportedRates, SupportsRawMode = Tristate.Yes, FormFactor = "Microphone",
    };
}

public sealed class FakeAudioDevices(IClock clock) : IAudioDeviceService
{
    private readonly double _speed = clock is FastClock f ? f.Speed : 1;
    private readonly List<FakeMicrophone> _microphones = [];
    private int _open, _opened;

    /// <summary>Microphones that are open right now. Has to be zero after every run.</summary>
    public int Open_ => Volatile.Read(ref _open);
    public int Opened => Volatile.Read(ref _opened);
    public List<AudioCaptureOptions> Options { get; } = [];
    public Tristate MicrophoneAccessAllowed { get; set; } = Tristate.Yes;

    public FakeMicrophone Add(FakeMicrophone microphone)
    {
        lock (_microphones) _microphones.Add(microphone);
        DevicesChanged?.Invoke();
        return microphone;
    }

    public IReadOnlyList<AudioDeviceInfo> GetDevices()
    {
        lock (_microphones) return [.. _microphones.Select(m => m.Info).OrderByDescending(d => d.IsActive)];
    }

    public AudioDeviceInfo? GetDefaultDevice() => GetDevices().FirstOrDefault(d => d is { IsDefault: true, IsActive: true });
    public event Action? DevicesChanged;

    public IAudioSource Open(string? deviceId, AudioCaptureOptions options)
    {
        lock (Options) Options.Add(options);
        lock (_microphones) return new Source(this, _microphones.FirstOrDefault(m => m.Id == deviceId) ?? _microphones.First(m => m.IsDefault), options, clock, _speed);
    }

    public bool OpenPrivacySettings() => false;
    public bool OpenSoundSettings() => false;
    public void Dispose() { }

    /// <summary>Delivers blocks of 10 ms with exact time stamps, however unevenly the thread of the test PC runs.</summary>
    private sealed class Source(FakeAudioDevices owner, FakeMicrophone m, AudioCaptureOptions options, IClock clock, double speed) : PushAudioSource(m.Info, options.SampleRate ?? m.SampleRate, clock)
    {
        private readonly ManualResetEventSlim _stop = new();
        private Thread? _thread;

        protected override async Task OnStartAsync(CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref owner._open);
            Interlocked.Increment(ref owner._opened);
            if (m.HangsOpening) await Task.Delay(Timeout.Infinite, CancellationToken.None);
            var refused = !m.Plugged ? AudioIssue.DeviceUnplugged : m.Refuses != AudioIssue.None ? m.Refuses : options.ExclusiveMode && m.BrokenRates.Contains(SampleRate) ? AudioIssue.FormatNotSupported : AudioIssue.None;
            if (refused != AudioIssue.None)
            {
                Fault(refused, "The device 'Microphone of somebody' at C:\\Users\\Somebody said no.");
                return;
            }
            Announce(0);
            _thread = new Thread(Deliver) { IsBackground = true, Name = "fake microphone" };
            _thread.Start();
        }

        private void Announce(int reconnects) => UpdateStatus(s => s with
        {
            State = AudioSourceState.Running, Issue = AudioIssue.None, Format = new AudioFormat(SampleRate, 2, 32, true), RawModeActive = m.RawActive, SystemEffectsEnabled = m.Effects, EndpointMuted = m.Muted,
            EndpointVolume = 0.8f, LatencyMs = 12, Reconnects = reconnects,
        });

        protected override Task OnStopAsync()
        {
            _stop.Set();
            _thread?.Join();
            Interlocked.Decrement(ref owner._open);
            return Task.CompletedTask;
        }

        private void Deliver()
        {
            var rate = SampleRate;
            var sound = m.Samples(rate);
            var block = rate / 100;
            var random = new Random(1);
            var origin = Clock.Now;
            var step = 0.01 / (1 + m.DriftPpm * 1e-6);
            var time = origin;
            var nextLoss = origin + m.LossEvery;
            var reconnects = 0;
            for (long n = 0; ; n++)
            {
                // Behind the clock by the length of a block, as a real device is.
                while (Clock.Now < time + step)
                    if (_stop.Wait(Math.Max(1, (int)(1000 * (time + step - Clock.Now) / speed)))) return;
                if (_stop.IsSet) return;
                if (!m.Plugged || reconnects > 0 && m.StaysDead)
                {
                    UpdateStatus(s => s with { State = AudioSourceState.Recovering, Issue = AudioIssue.DeviceUnplugged });
                    while (!m.Plugged || m.StaysDead)
                        if (_stop.Wait(5)) return;
                    Announce(++reconnects);
                    MarkDiscontinuity(countAsGlitch: false);
                    time = Clock.Now;
                }
                if (m.Silent)
                {
                    time = Clock.Now;
                    continue;
                }
                if (m.LossSeconds > 0 && time >= nextLoss)
                {
                    time += m.LossSeconds;
                    nextLoss += m.LossEvery;
                    if (m.LossAnnounced) MarkDiscontinuity();
                }
                var at = (int)(n * block % (sound.Length - block + 1));
                at -= at % block;
                Emit(sound.AsMemory(at, block), time + m.Jitter * (random.NextDouble() - 0.5) * 2);
                time += step;
            }
        }
    }
}

/// <summary>Pretended readings: load, power, temperature and fan of processor and graphics card, once per second.</summary>
public sealed class FakeHardware(IClock clock) : IHardwareMonitor
{
    private readonly double _speed = clock is FastClock f ? f.Speed : 1;
    private CancellationTokenSource? _stop;
    private Task _loop = Task.CompletedTask;
    private int _starts;

    public DataOrigin Origin { get; init; } = DataOrigin.Simulated;
    public MachineInfo Machine { get; set; } = new() { CpuName = "Test processor", GpuNames = ["Test graphics"], TotalMemoryMegabytes = 32768 };
    public bool IsElevated { get; init; }
    public bool IsRunning => _stop is not null;
    public TimeSpan Interval { get; private set; } = TimeSpan.FromSeconds(1);
    public IReadOnlyList<SensorDescriptor> Sensors { get; set; } = Standard;
    public IReadOnlyList<UnavailableSensor> Unavailable { get; set; } = [new(SensorRole.CpuTemperature, HardwareKind.Cpu, UnavailableReason.NeedsDriver)];
    public IReadOnlyList<ProviderStatus> Providers { get; set; } = [new("Fake", true, 4)];
    public TelemetrySample? Latest { get; private set; }
    public event Action<TelemetrySample>? SampleAvailable;
    public event Action<PowerEvent>? PowerEventOccurred { add { } remove { } }

    /// <summary>How busy the PC is, 0..1; the test plays the user who starts a game.</summary>
    public volatile float Load = 0.05f;
    /// <summary>No sample arrives any more.</summary>
    public volatile bool Hangs;
    /// <summary>The power reading is missing.</summary>
    public volatile bool PowerLost;
    /// <summary>Nothing ever changes.</summary>
    public bool Frozen { get; init; }
    /// <summary>Looking for sensors fails.</summary>
    public Exception? InitializeError { get; init; }
    public int Starts => _starts;

    public static IReadOnlyList<SensorDescriptor> Standard { get; } =
    [
        Sensor("load", HardwareKind.Cpu, SensorKind.Load, SensorRole.CpuLoad), Sensor("gpu load", HardwareKind.Gpu, SensorKind.Load, SensorRole.GpuLoad),
        Sensor("gpu power", HardwareKind.Gpu, SensorKind.Power, SensorRole.GpuPower), Sensor("gpu fan", HardwareKind.Gpu, SensorKind.FanRpm, SensorRole.GpuFanRpm),
    ];

    public static SensorDescriptor Sensor(string name, HardwareKind hardware, SensorKind kind, SensorRole role) => new()
    {
        Id = "fake/" + name, Name = name, Hardware = hardware, HardwareName = "Test", Kind = kind, Role = role, Unit = SensorDescriptor.UnitFor(kind), Provider = "Fake", Origin = DataOrigin.Simulated,
    };

    public Task InitializeAsync(CancellationToken cancellationToken = default) => InitializeError is { } e ? Task.FromException(e) : Task.CompletedTask;

    public Task StartAsync(TimeSpan interval, CancellationToken cancellationToken = default)
    {
        Interval = interval;
        if (_stop is not null) return Task.CompletedTask;
        Interlocked.Increment(ref _starts);
        _stop = new CancellationTokenSource();
        var token = _stop.Token;
        _loop = Task.Run(async () =>
        {
            var random = new Random(2);
            for (var due = clock.Now; ; due += Interval.TotalSeconds)
            {
                while (clock.Now < due) await Task.Delay(TimeSpan.FromSeconds(Math.Max(0.001, (due - clock.Now) / _speed)), token);
                if (Hangs) continue;
                float N() => Frozen ? 0 : (float)random.NextDouble();
                float[] all = [100 * Load + 3 * N(), 90 * Load + 2 * N(), PowerLost ? float.NaN : 30 + 200 * Load + 2 * N(), 900 + 1500 * Load + 10 * N()];
                var sample = new TelemetrySample(due, all[..Math.Min(all.Length, Sensors.Count)]);
                Latest = sample;
                SampleAvailable?.Invoke(sample);
            }
        }, token);
        return Task.CompletedTask;
    }

    public async Task StopAsync()
    {
        if (_stop is not { } stop) return;
        _stop = null;
        await stop.CancelAsync();
        try { await _loop; }
        catch (OperationCanceledException) { }
    }

    public async ValueTask DisposeAsync() => await StopAsync();
}

/// <summary>The library on a disk that is full, or becomes full, or refuses to write reports. Everything else is passed on.</summary>
public sealed class FakeLibrary(ISessionStore inner) : ISessionStore
{
    /// <summary>Error of Windows for a full disk.</summary>
    public static IOException DiskFull => new("There is not enough space on C:\\Users\\Somebody.", unchecked((int)0x80070070));

    public bool Full { get; set; }
    /// <summary>The disk fills up after this many feature frames of a recording.</summary>
    public int? FullAfterFrames { get; set; }
    public bool ExportFails { get; set; }

    public string RootPath => inner.RootPath;
    public event Action? LibraryChanged { add => inner.LibraryChanged += value; remove => inner.LibraryChanged -= value; }
    public ISessionRecorder BeginSession(SessionManifest manifest, AnalysisConfig analysis, IReadOnlyList<SensorDescriptor> sensors, RecordingOptions options) =>
        Full ? throw DiskFull : FullAfterFrames is { } n ? new FillingRecorder(inner.BeginSession(manifest, analysis, sensors, options), n) : inner.BeginSession(manifest, analysis, sensors, options);
    public IReadOnlyList<SessionManifest> List() => inner.List();
    public SessionManifest? GetManifest(Guid id) => inner.GetManifest(id);
    public SessionData Load(Guid id) => inner.Load(id);
    public void SaveAnalysis(Guid id, AnalysisReport report) => inner.SaveAnalysis(id, report);
    public void UpdateDetails(Guid id, string name, string notes, IReadOnlyList<string>? tags = null) => inner.UpdateDetails(id, name, notes, tags);
    public void SaveEvents(Guid id, IReadOnlyList<TimelineEvent> events) => inner.SaveEvents(id, events);
    public void Delete(Guid id) => inner.Delete(id);
    public Task ExportAsync(Guid id, string destinationPath, SessionExportOptions options, CancellationToken cancellationToken = default) => ExportFails ? Task.FromException(DiskFull) : inner.ExportAsync(id, destinationPath, options, cancellationToken);
    public Task<Guid> ImportAsync(string sourcePath, CancellationToken cancellationToken = default) => inner.ImportAsync(sourcePath, cancellationToken);
    public IReadOnlyList<Guid> RecoverInterrupted() => inner.RecoverInterrupted();
    public long GetTotalSizeBytes() => inner.GetTotalSizeBytes();
    public void Dispose() => inner.Dispose();

    private sealed class FillingRecorder(ISessionRecorder inner, int frames) : ISessionRecorder
    {
        private int _frames;
        public Guid SessionId => inner.SessionId;
        public double DurationSeconds => inner.DurationSeconds;
        public Exception? Fault => Volatile.Read(ref _frames) > frames ? DiskFull : inner.Fault;
        public double QueueFill => inner.QueueFill;
        public bool WaitForDrain(TimeSpan timeout) => inner.WaitForDrain(timeout);
        public void AppendAudio(ReadOnlySpan<float> samples) => inner.AppendAudio(samples);
        public void AppendSilence(long samples) => inner.AppendSilence(samples);
        public void AppendFeature(FeatureFrame frame) { if (Interlocked.Increment(ref _frames) <= frames) inner.AppendFeature(frame); }
        public void AppendSpectrogramColumn(double time, ReadOnlySpan<float> db) { if (_frames <= frames) inner.AppendSpectrogramColumn(time, db); }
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
}

/// <summary>Somebody who does what the prompts say, or nothing at all.</summary>
public sealed class FakeUser : IVerificationUser
{
    private readonly Dictionary<string, Func<CancellationToken, Task<PromptReply>>> _answers = [];

    /// <summary>Ids of all prompts that were shown, in order.</summary>
    public List<string> Asked { get; } = [];
    /// <summary>For prompts without an answer of their own.</summary>
    public PromptReply Otherwise { get; init; } = PromptReply.Skip;

    public FakeUser On(string prompt, Func<CancellationToken, Task<PromptReply>> answer)
    {
        _answers[prompt] = answer;
        return this;
    }

    public FakeUser On(string prompt, PromptReply reply) => On(prompt, _ => Task.FromResult(reply));

    /// <summary>Does something and never presses a button: the check has to notice it.</summary>
    public FakeUser Does(string prompt, Action action) => On(prompt, async token =>
    {
        action();
        await Task.Delay(Timeout.Infinite, token);
        return PromptReply.Continue;
    });

    public Task<PromptReply> AskAsync(VerificationPrompt prompt, CancellationToken cancellationToken)
    {
        lock (Asked) Asked.Add(prompt.Id);
        return _answers.TryGetValue(prompt.Id, out var answer) ? answer(cancellationToken) : Task.FromResult(Otherwise);
    }
}

/// <summary>
/// A complete pretended PC with a real library in a folder of its own. By default everything is there and works: one microphone, four
/// readings. Dispose it at the end; <see cref="Left"/> says what a run has left behind.
/// </summary>
public sealed class FakeHost : IVerificationHost, IAsyncDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("noisetrace-verify-").FullName;
    private readonly SessionStore _store;
    private int _loans, _borrowed;

    /// <param name="speed">How much faster than real time everything runs.</param>
    /// <param name="microphone">False for a PC without one.</param>
    public FakeHost(double speed = 15, bool microphone = true)
    {
        Clock = new FastClock(speed);
        Devices = new FakeAudioDevices(Clock);
        if (microphone) Devices.Add(new FakeMicrophone("mic-1"));
        Hardware_ = new FakeHardware(Clock);
        // The queue holds seconds of sound; at fifteen times the speed they are over fifteen times sooner.
        _store = new SessionStore(Path.Combine(_root, "library"), new SessionStoreOptions { AudioQueueSeconds = 60, DurableFlush = false });
        Library = new FakeLibrary(_store);
    }

    public FakeAudioDevices Devices { get; set; }
    public FakeHardware Hardware_ { get; set; }
    public FakeLibrary Library { get; }
    /// <summary>A recording of the user is running; nobody may touch the microphone.</summary>
    public bool UserIsRecording { get; set; }
    /// <summary>Folder for runs, with the temporary files of the runs below it.</summary>
    public string RunFolder => Path.Combine(_root, "runs");
    /// <summary>How often the microphone was lent, and how many loans are open.</summary>
    public int Loans => _loans;
    public int OpenLoans => _borrowed;

    public DataOrigin Origin { get; init; } = DataOrigin.Simulated;
    public IAudioDeviceService AudioDevices => Devices;
    public IHardwareMonitor Hardware => Hardware_;
    public ISessionStore Sessions => Library;
    public ISpeakerOutput? Speaker { get; set; }
    public IClock Clock { get; }
    public string TemporaryDirectory => Path.Combine(RunFolder, "Temp");

    public Task<IAsyncDisposable?> BorrowAudioAsync(CancellationToken cancellationToken)
    {
        if (UserIsRecording) return Task.FromResult<IAsyncDisposable?>(null);
        Interlocked.Increment(ref _loans);
        Interlocked.Increment(ref _borrowed);
        return Task.FromResult<IAsyncDisposable?>(new Loan(this));
    }

    /// <summary>Everything that has to be gone after a run: open microphones, loans, temporary files, recordings, a monitor that was started.</summary>
    public IReadOnlyList<string> Left =>
    [
        .. Enumerable.Repeat("open microphone", Devices.Open_), .. Enumerable.Repeat("loan", OpenLoans), .. Hardware_.IsRunning ? ["running monitor"] : Array.Empty<string>(),
        .. Directory.Exists(TemporaryDirectory) ? Directory.EnumerateFileSystemEntries(TemporaryDirectory, "*", SearchOption.AllDirectories) : [],
        .. _store.List().Select(m => "recording " + m.Name), .. Directory.EnumerateDirectories(_store.RootPath),
    ];

    public async ValueTask DisposeAsync()
    {
        await Hardware_.DisposeAsync();
        _store.Dispose();
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                Directory.Delete(_root, true);
                return;
            }
            catch (Exception e) when (attempt < 10 && e is IOException or UnauthorizedAccessException)
            {
                await Task.Delay(50);
            }
        }
    }

    private sealed class Loan(FakeHost host) : IAsyncDisposable
    {
        private int _returned;
        public ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _returned, 1) == 0) Interlocked.Decrement(ref host._borrowed);
            return ValueTask.CompletedTask;
        }
    }
}
