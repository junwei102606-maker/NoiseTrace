using System.Text.Json;
using NoiseTrace.Core;
using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Localization;
using NoiseTrace.Core.Sessions;
using NoiseTrace.Engine;
using NoiseTrace.Probe;
using NoiseTrace.Verification;
using NoiseTrace.Verification.Engine;

/// <summary>
/// The phone part of the validation centre as the desktop application runs it: the same runner and the same checks, without a window. Whoever sits in
/// front of the phone (a test or a person) does what the phone says; at the PC, everything goes on by itself.
/// </summary>
internal sealed class BenchValidation(IProbeServer server, ProbeServerOptions options, string folder) : IVerificationHost, IVerificationUser
{
    private readonly JsonLocalizer _texts = new JsonLocalizer().RegisterAssembly(typeof(MapLayout).Assembly).RegisterAssembly(typeof(VerificationRun).Assembly).RegisterAssembly(typeof(VerificationEngine).Assembly);
    private Task<VerificationRun>? _run;
    private CancellationTokenSource? _cancel;
    private VerificationProgress? _progress;
    private string? _prompt;

    /// <param name="shorter">For tests: every step runs, but only for seconds.</param>
    public string Start(bool shorter)
    {
        if (_run is { IsCompleted: false }) return "running";
        var lengths = shorter
            ? new PhoneCheckOptions { MicrophoneSeconds = 6, NetworkSeconds = 6, ContinuitySeconds = 30, ScreenOffSeconds = 12, HiddenSeconds = 8, RecordingSeconds = 5, PositionSeconds = 3 }
            : new PhoneCheckOptions();
        _cancel = new CancellationTokenSource();
        _progress = null;
        var store = new VerificationStore(Path.Combine(folder, "validation"));
        TemporaryDirectory = store.TemporaryRoot;
        var runner = new VerificationRunner(PhoneChecks.Create(server, () => options, _texts, lengths), () => this, store);
        _run = runner.RunAsync(new VerificationRequest { Mode = VerificationMode.Phone, WithPhone = true }, this, new Latest(this), _cancel.Token);
        return "ok";
    }

    public string Cancel()
    {
        _cancel?.Cancel();
        return "ok";
    }

    public string Describe()
    {
        var run = _run is { IsCompletedSuccessfully: true } done ? done.Result : null;
        return JsonSerializer.Serialize(new
        {
            running = _run is { IsCompleted: false }, current = _progress?.Current?.Id, activity = _progress?.Activity is { } a ? _texts.Resolve(a) : null, prompt = _prompt, error = _run?.Exception?.InnerException?.Message,
            origin = run?.Origin.ToString(), overall = run?.Overall.ToString(), cancelled = run?.Cancelled, seconds = run?.Seconds,
            checks = (run?.Checks ?? _progress?.Finished ?? []).Select(c => new
            {
                id = c.Id, outcome = c.Outcome.ToString(), text = _texts.Resolve(c.Summary), origin = c.Origin.ToString(), seconds = c.Seconds, error = c.Error, facts = c.Facts,
                numbers = c.Measurements.ToDictionary(m => m.Id, m => m.Value), advice = c.Advice.Select(_texts.Resolve),
            }),
        });
    }

    private sealed class Latest(BenchValidation owner) : IProgress<VerificationProgress>
    {
        public void Report(VerificationProgress value) => owner._progress = value;
    }

    async Task<PromptReply> IVerificationUser.AskAsync(VerificationPrompt prompt, CancellationToken cancellationToken)
    {
        _prompt = prompt.Id;
        try
        {
            if (prompt.Kind == PromptKind.Choice) return new PromptReply { OptionId = prompt.Options[0].Id };
            // What the checks cannot notice by themselves (an app before 0.12 does not say when its screen goes off), the user says.
            if (!prompt.DetectsItself)
            {
                await Task.Delay(4000, cancellationToken);
                return PromptReply.Continue;
            }
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return PromptReply.Skip;
        }
        finally
        {
            _prompt = null;
        }
    }

    // The bench has no microphone, no sensors and no library, and the checks of the phone need none.
    DataOrigin IVerificationHost.Origin => DataOrigin.Real;
    IAudioDeviceService IVerificationHost.AudioDevices { get; } = new NoDevices();
    IHardwareMonitor IVerificationHost.Hardware { get; } = new NoHardware();
    ISessionStore IVerificationHost.Sessions => throw new NotSupportedException();
    ISpeakerOutput? IVerificationHost.Speaker => null;
    IClock IVerificationHost.Clock => MonotonicClock.Shared;
    public string TemporaryDirectory { get; private set; } = "";
    Task<IAsyncDisposable?> IVerificationHost.BorrowAudioAsync(CancellationToken cancellationToken) => Task.FromResult<IAsyncDisposable?>(new Nothing());

    private sealed class Nothing : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class NoDevices : IAudioDeviceService
    {
        public IReadOnlyList<AudioDeviceInfo> GetDevices() => [];
        public AudioDeviceInfo? GetDefaultDevice() => null;
        public event Action? DevicesChanged { add { } remove { } }
        public IAudioSource Open(string? deviceId, AudioCaptureOptions options) => throw new NotSupportedException();
        public Tristate MicrophoneAccessAllowed => Tristate.Unknown;
        public bool OpenPrivacySettings() => false;
        public bool OpenSoundSettings() => false;
        public void Dispose() { }
    }

    private sealed class NoHardware : IHardwareMonitor
    {
        public DataOrigin Origin => DataOrigin.Real;
        public MachineInfo Machine { get; } = new();
        public bool IsElevated => false;
        public bool IsRunning => false;
        public TimeSpan Interval => TimeSpan.FromSeconds(1);
        public IReadOnlyList<SensorDescriptor> Sensors => [];
        public IReadOnlyList<UnavailableSensor> Unavailable => [];
        public IReadOnlyList<ProviderStatus> Providers => [];
        public TelemetrySample? Latest => null;
        public event Action<TelemetrySample>? SampleAvailable { add { } remove { } }
        public event Action<PowerEvent>? PowerEventOccurred { add { } remove { } }
        public Task InitializeAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task StartAsync(TimeSpan interval, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task StopAsync() => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
