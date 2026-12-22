using System.Collections.Concurrent;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using NoiseTrace.Analysis.Detection;
using NoiseTrace.App.Controls;
using NoiseTrace.App.Localization;
using NoiseTrace.App.ViewModels;
using NoiseTrace.Audio;
using NoiseTrace.Charts;
using NoiseTrace.Core;
using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Settings;
using NoiseTrace.Core.Signal;
using NoiseTrace.Dsp;
using NoiseTrace.Engine;
using NoiseTrace.Hardware;

namespace NoiseTrace.App.Services;

/// <summary>
/// Connects capture and hardware monitoring to the user interface: owns the chart data, the start/stop logic and the
/// values shown on several pages. All observable properties change on the UI thread only.
/// <para>The microphone is opened only by <see cref="StartAsync()"/>, which only runs on a user action.</para>
/// </summary>
public sealed partial class MonitorService : ObservableObject, IAudioConsumer, IAsyncDisposable
{
    /// <summary>History kept for the live charts. Recordings are separate and not limited by this.</summary>
    public const int LiveHistorySeconds = 600;
    private const int SpectrumHistoryColumns = 120 * 20;

    private readonly AudioMonitor _audio;
    private readonly IAudioDeviceService _devices;
    private readonly IHardwareMonitor _realHardware;
    private IHardwareMonitor _hardware;
    private Func<IAudioSource>? _simulatedAudio;
    private readonly ISettingsStore _settings;
    private readonly IDialogService _dialogs;
    private readonly FileDialogs _files;
    private readonly ILogger _log;
    private readonly DispatcherTimer _timer;
    private readonly SemaphoreSlim _switching = new(1, 1);
    private bool _isStarting;
    private readonly ConcurrentDictionary<string, TimeSeriesBuffer> _sensorHistory = new();
    private readonly InputHealthMonitor _health = new(30);
    private volatile ToneTracker? _toneTracker;
    private FeatureExtractor? _extractor;
    private volatile bool _restartTones;
    private double _seenHealth = double.NaN;
    private double _nextLevelTime;
    private int _refreshQueued;
    private bool _hardwareStarted;

    public MonitorService(AudioMonitor audio, IAudioDeviceService devices, IHardwareMonitor hardware, ISettingsStore settings,
        IDialogService dialogs, FileDialogs files, ILogger<MonitorService> log)
    {
        _audio = audio;
        _devices = devices;
        _hardware = _realHardware = hardware;
        _settings = settings;
        _dialogs = dialogs;
        _files = files;
        _log = log;

        _audio.AddConsumer(this);
        _audio.StatusChanged += _ => Dispatcher.UIThread.Post(RefreshStatus);
        _audio.Spectrum.SpectrumReady += (live, _) => Spectrum.Publish(live);
        _devices.DevicesChanged += () => Dispatcher.UIThread.Post(RefreshDevices);
        _hardware.SampleAvailable += OnTelemetry;
        _settings.Changed += ApplySettings;
        Loc.Current.LanguageChanged += () => OnPropertyChanged(string.Empty);

        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(66), DispatcherPriority.Background, (_, _) => Tick());
        ApplySettings();
        RefreshDevices();
    }

    // ------------------------------------------------------------------ chart data

    public SpectrumStore Spectrum { get; } = new(SpectrumHistoryColumns);
    public SampleRingBuffer Samples { get; } = new(48000, 48000 * 12);
    /// <summary>Third-octave levels with peak hold.</summary>
    public BandLevelStore BandLevels { get; } = new();
    [ObservableProperty] public partial IReadOnlyList<FrequencyBand> Bands { get; private set; } = AnalysisConfig.ForSampleRate(48000).Bands;
    /// <summary>Fast RMS level, ten values per second.</summary>
    public TimeSeriesBuffer LevelHistory { get; } = new(LiveHistorySeconds * 10);

    public TimeSeriesBuffer SensorHistory(string sensorId) =>
        _sensorHistory.GetOrAdd(sensorId, static _ => new TimeSeriesBuffer(LiveHistorySeconds * 4));

    // ------------------------------------------------------------------ audio state

    public ChoiceList DeviceChoices { get; } = [];
    [ObservableProperty] public partial bool IsBusy { get; private set; }
    [ObservableProperty] public partial bool IsListening { get; private set; }
    /// <summary>Freezes the charts; capture continues.</summary>
    [ObservableProperty] public partial bool IsPaused { get; set; }
    [ObservableProperty] public partial AudioSourceStatus Status { get; private set; } = new();
    [ObservableProperty] public partial LevelSnapshot Level { get; private set; } = LevelSnapshot.Empty;
    [ObservableProperty] public partial double NyquistHz { get; private set; } = 24000;
    /// <summary>Tones that can be heard right now, loudest first.</summary>
    public IReadOnlyList<ActiveTone> ActiveTones => _toneTracker?.Active ?? [];

    /// <summary>What is wrong with the incoming sound: clipping, processing, limited frequency range and so on.</summary>
    [ObservableProperty] public partial InputHealthReport? Health { get; private set; }

    public IReadOnlyList<AudioDeviceInfo> Devices { get; private set; } = [];

    public Choice? SelectedDevice
    {
        get => DeviceChoices.Count == 0 ? null : Choice.Of(DeviceChoices, _settings.Current.AudioDeviceId);
        set
        {
            // The list is rebuilt when devices change; a null selection during that moment is not a user choice.
            if (value is null || Equals(value.Value, _settings.Current.AudioDeviceId)) return;
            _settings.Current.AudioDeviceId = value.Value as string;
            _settings.Save();
            OnPropertyChanged();
            if (IsListening || _isStarting) _ = StartAsync();
        }
    }

    /// <summary>The list of microphones says what is heard only while none of the other sources is used.</summary>
    public bool CanChooseMicrophone => !IsSimulated && (!IsListening || SourceKind is null or AudioSourceKind.Microphone);

    // The simulated microphone keeps the name it was created with; this one follows the language.
    public string DeviceName => IsSimulated && SourceKind is not (AudioSourceKind.File or AudioSourceKind.PhoneProbe) ? Loc.T("simulation.hardware.microphone") : _audio.Source is { } s && s.Device.Name.Length > 0 ? s.Device.Name : SelectedDevice?.Text ?? "";
    public bool IsRunning => Status.State == AudioSourceState.Running;
    public AudioSourceKind? SourceKind => _audio.Source?.Device.Kind;
    public bool IsMicrophone => SourceKind is AudioSourceKind.Microphone;
    public bool HasSignal => IsListening && Spectrum.Version > 0;
    /// <summary>What is heard is artificial: the simulated PC, or a phone that sends a test signal.</summary>
    public bool IsSimulatedSound => IsSimulated || _audio.Source?.Device.Origin == DataOrigin.Simulated;

    /// <summary>Why nothing can be measured at the moment; the explanation of buttons that need sound.</summary>
    public string NoSoundReason => !IsListening ? Loc.T("live.needsListening") : HasIssue ? $"{IssueTitle}. {IssueHint}" : StateText;

    public string StateText => Loc.T(AudioText.StateKey(Status.State));
    public bool HasIssue => IsListening && Status.Issue != AudioIssue.None && Status.State != AudioSourceState.Running;
    public bool IsPhone => SourceKind == AudioSourceKind.PhoneProbe;
    // The general hints talk about Windows microphones, which would mislead while a phone is the source.
    public string IssueTitle => Loc.T(IsPhone ? "live.phone.waiting" : AudioText.IssueKey(Status.Issue));
    public string IssueHint => IsPhone ? Loc.T("live.phone.waiting.hint")
        // For an unknown problem the message of Windows is all there is to go by.
        : Status is { Issue: AudioIssue.Unknown, Detail: { Length: > 0 } detail } ? $"{Loc.T(AudioText.IssueHintKey(Status.Issue))}\n{detail}" : Loc.T(AudioText.IssueHintKey(Status.Issue));
    public StatusKind IssueKind => IsPhone ? StatusKind.Attention : StatusKind.Critical;
    public bool IsMicrophoneIssue => !IsPhone && !IsPermissionIssue;
    public bool IsPermissionIssue => Status.Issue == AudioIssue.PermissionDenied;

    /// <summary>Raised about 15 times per second on the UI thread while something is being monitored.</summary>
    public event Action? Ticked;

    [RelayCommand]
    private Task ToggleListening() => IsListening ? StopAsync() : StartAsync();

    [RelayCommand] private void OpenPrivacySettings() => _devices.OpenPrivacySettings();
    [RelayCommand] private void OpenSoundSettings() => _devices.OpenSoundSettings();

    /// <summary>Supplies the audio of the paired phone, or null while the phone probe is off. Set by the probe.</summary>
    public Func<IAudioSource?>? PhoneSource { get; set; }

    /// <summary>Ends Demo Mode. A real sound next to the readings of a simulated PC would be neither one nor the other. Set by the demo.</summary>
    public Func<Task>? LeaveSimulation { get; set; }

    private int _borrowers;
    private Func<Task>? _comeBack;

    /// <summary>
    /// The validation centre works with the microphone. No other source is opened meanwhile, and the demo is neither entered nor left: a
    /// run is made on one PC, the real one or the simulated one.
    /// </summary>
    public bool IsLent => _borrowers > 0;

    /// <summary>
    /// Lets go of the microphone or the phone until the result is disposed of, then listens to it again if it did so before. A file that is
    /// being played goes on, it needs no device. UI thread only.
    /// </summary>
    public async Task<IAsyncDisposable> LendAsync()
    {
        if (_borrowers++ > 0) return new Loan(this);
        OnPropertyChanged(nameof(IsLent));
        if ((IsListening || _isStarting) && SourceKind != AudioSourceKind.File)
        {
            _comeBack = IsPhone ? StartPhoneAsync : StartAsync;
            await StopAsync();
        }
        return new Loan(this);
    }

    private async Task GiveBackAsync()
    {
        if (--_borrowers > 0) return;
        OnPropertyChanged(nameof(IsLent));
        var comeBack = _comeBack;
        _comeBack = null;
        if (comeBack is not null && !IsListening) await comeBack();
    }

    private sealed class Loan(MonitorService monitor) : IAsyncDisposable
    {
        private MonitorService? _monitor = monitor;
        public ValueTask DisposeAsync() => Interlocked.Exchange(ref _monitor, null) is { } m ? new ValueTask(m.GiveBackAsync()) : ValueTask.CompletedTask;
    }

    /// <summary>Says why something is not possible at the moment, if that is so.</summary>
    internal bool RefusesWhileLent()
    {
        if (IsLent) _dialogs.Toast(Loc.T("verifyview.busy"), StatusKind.Info);
        return IsLent;
    }

    /// <summary>Listens to the phone. Waits for it when it is not streaming yet.</summary>
    public async Task StartPhoneAsync()
    {
        if (RefusesWhileLent()) return;
        if (IsSimulated && LeaveSimulation is { } leave) await leave();
        if (PhoneSource?.Invoke() is { } source) await StartAsync(() => source);
    }

    /// <summary>Opens the selected microphone.</summary>
    public Task StartAsync()
    {
        if (_simulatedAudio is { } simulated) return StartAsync(simulated);
        var s = _settings.Current;
        var options = new AudioCaptureOptions { PreferRaw = s.PreferRawCapture, SampleRate = s.SampleRate, ExclusiveMode = s.SampleRate is not null };
        var id = s.AudioDeviceId;
        if (id is not null && Devices.All(d => d.Id != id)) id = null; // remembered device is gone: use the default
        return StartAsync(() => _devices.Open(id, options));
    }

    /// <summary>Asks for a WAV file and plays it through the same analysis as a microphone, at normal speed and silently.</summary>
    [RelayCommand]
    private async Task OpenFile()
    {
        if (await _files.OpenAsync("live.openFile", "filetype.wav", "*.wav") is not { } path) return;
        await PlayFileAsync(path);
    }

    public async Task PlayFileAsync(string path)
    {
        if (RefusesWhileLent()) return;
        try
        {
            if (IsSimulated && LeaveSimulation is { } leave) await leave();
            await StartAsync(() => new WavFileAudioSource(path));
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            await _dialogs.ShowErrorAsync(Loc.T("live.openFile.failed"), Loc.T("live.openFile.failed.hint"), e.Message);
        }
    }

    private async Task StartAsync(Func<IAudioSource> createSource)
    {
        if (RefusesWhileLent()) return;
        await _switching.WaitAsync();
        (IsBusy, _isStarting) = (true, true);
        try
        {
            // One recording is the sound of one source. Stopping passes on what was heard until now; then whoever records it finishes.
            await _audio.StopAsync();
            IsListening = false;
            Forget();
            IsListening = true;
            await _audio.StartAsync(createSource);
        }
        catch (Exception e)
        {
            _log.LogError(e, "Listening could not be started");
            IsListening = false;
            throw;
        }
        finally
        {
            (IsBusy, _isStarting) = (false, false);
            _switching.Release();
            RefreshStatus();
        }
    }

    /// <summary>Nothing of what was heard before may be taken for the sound of the next source.</summary>
    private void Forget()
    {
        IsPaused = false;
        Spectrum.Clear();
        LevelHistory.Clear();
        BandLevels.Clear();
        Samples.Reset(Samples.SampleRate);
        _nextLevelTime = 0;
        _health.Reset();
        _restartTones = true;
        _toneTracker = null;
        Health = null;
        Level = LevelSnapshot.Empty;
    }

    public async Task StopAsync()
    {
        await _switching.WaitAsync();
        IsBusy = true;
        try
        {
            await _audio.StopAsync();
        }
        finally
        {
            IsListening = false;
            IsBusy = false;
            Forget();
            _switching.Release();
            RefreshStatus();
        }
    }

    // ------------------------------------------------------------------ hardware state

    public IHardwareMonitor Hardware => _hardware;
    [ObservableProperty] public partial bool IsHardwareReady { get; private set; }
    [ObservableProperty] public partial TelemetrySample? Telemetry { get; private set; }

    public bool IsSimulated => _simulatedAudio is not null;

    /// <summary>Switches between the real and a simulated PC (null). Listening must have been stopped.</summary>
    public void UseSimulation(IHardwareMonitor? hardware, Func<IAudioSource>? audio)
    {
        _hardware.SampleAvailable -= OnTelemetry;
        _hardware = hardware ?? _realHardware;
        _simulatedAudio = audio;
        _hardware.SampleAvailable += OnTelemetry;
        Forget();
        SensorsReplaced();
        OnPropertyChanged(nameof(IsSimulated));
    }

    /// <summary>The sensor list is a different one now: every view rebuilds its tiles and charts.</summary>
    public void SensorsReplaced()
    {
        Telemetry = null;
        _sensorHistory.Clear();
        if (!IsHardwareReady) return;
        IsHardwareReady = false;
        IsHardwareReady = true;
    }

    /// <summary>Completes when no search for sensors is running, whatever it has found. Bounded by the time limit of the search.</summary>
    public Task SensorsSettled { get; private set; } = Task.CompletedTask;

    /// <summary>Discovers the sensors and starts reading them. Called once at start-up.</summary>
    public Task StartHardwareAsync() => SensorsSettled = SearchSensorsAsync();

    private async Task SearchSensorsAsync()
    {
        if (_hardwareStarted) return;
        _hardwareStarted = true;
        try
        {
            await Task.Run(() => _hardware.InitializeAsync());
            IsHardwareReady = true;
            await _hardware.StartAsync(TimeSpan.FromMilliseconds(_settings.Current.TelemetryIntervalMs));
            _log.LogInformation("Hardware monitoring: {Sensors} sensors, {Missing} unavailable", _hardware.Sensors.Count, _hardware.Unavailable.Count);
        }
        catch (Exception e)
        {
            _log.LogError(e, "Hardware monitoring could not be started");
        }
    }

    /// <summary>Looks for sensors again, for example after another program has started that supplies some.</summary>
    public Task RescanHardwareAsync() => SensorsSettled = SearchSensorsAgainAsync();

    private async Task SearchSensorsAgainAsync()
    {
        if (IsSimulated || !IsHardwareReady || _realHardware is not HardwareMonitor monitor) return;
        IsHardwareReady = false;
        try
        {
            await monitor.StopAsync();
            await monitor.RediscoverAsync();
        }
        catch (Exception e)
        {
            _log.LogWarning(e, "Sensors could not be searched again");
        }
        finally
        {
            Telemetry = null;
            IsHardwareReady = true;
            await monitor.StartAsync(TimeSpan.FromMilliseconds(_settings.Current.TelemetryIntervalMs));
        }
    }

    /// <summary>Latest value of a sensor, or NaN.</summary>
    public float Reading(string sensorId)
    {
        if (Telemetry is not { } sample) return float.NaN;
        var sensors = _hardware.Sensors;
        for (var i = 0; i < sensors.Count && i < sample.Values.Length; i++)
            if (sensors[i].Id == sensorId) return sample.Values[i];
        return float.NaN;
    }

    private void OnTelemetry(TelemetrySample sample)
    {
        var sensors = _hardware.Sensors;
        for (var i = 0; i < sensors.Count && i < sample.Values.Length; i++)
            SensorHistory(sensors[i].Id).Append(sample.Time, sample.Values[i]);
        Dispatcher.UIThread.Post(() =>
        {
            Telemetry = sample;
            if (!_timer.IsEnabled) Ticked?.Invoke();
        });
    }

    // ------------------------------------------------------------------ analysis thread

    void IAudioConsumer.Process(in AudioBlock block)
    {
        _health.Process(block);
        if (_restartTones || _extractor?.Config.SampleRate != block.SampleRate)
        {
            _restartTones = false;
            var config = AnalysisConfig.ForSampleRate(block.SampleRate);
            _toneTracker = new ToneTracker(config);
            Dispatcher.UIThread.Post(() => Bands = config.Bands);
            _extractor = new FeatureExtractor(config, new ToneSink(_toneTracker, BandLevels));
        }
        _extractor.Process(block);
        if (Samples.SampleRate != block.SampleRate) Samples.Reset(block.SampleRate);
        Samples.Write(block.Samples.Span);
        var time = block.Timestamp + block.Duration;
        if (time < _nextLevelTime) return;
        _nextLevelTime = time + 0.1;
        var level = _audio.Meter.Latest;
        LevelHistory.Append(time, level.FastRmsDb);
    }

    private sealed class ToneSink(ToneTracker tracker, BandLevelStore bands) : IFeatureSink
    {
        public void OnFrame(FeatureFrame frame, ReadOnlySpan<float> spectrogramDb)
        {
            tracker.Push(frame);
            bands.Publish(frame.BandDb, frame.Time);
        }

        public void OnEnvelope(double time, float broadband, float highBand) { }
    }

    // ------------------------------------------------------------------ UI thread

    /// <summary>The level right now, also while the display is frozen.</summary>
    public LevelSnapshot CurrentLevel => _audio.Meter.Latest;

    private void Tick()
    {
        if (!IsPaused) Level = CurrentLevel;
        var health = _health.Latest;
        if (!health.Time.Equals(_seenHealth))
        {
            _seenHealth = health.Time;
            Health = health;
        }
        Ticked?.Invoke();
    }

    private void RefreshStatus()
    {
        Status = _audio.Status;
        if (_audio.Source is { SampleRate: > 0 } source) NyquistHz = source.SampleRate / 2.0;
        _timer.IsEnabled = IsListening;
        // A file that has been played to its end, or a phone that has said goodbye, stops by itself.
        if (IsListening && !IsBusy && Status.State == AudioSourceState.Stopped && SourceKind is AudioSourceKind.File or AudioSourceKind.PhoneProbe) _ = StopAsync();
        foreach (var name in new[] { nameof(DeviceName), nameof(IsRunning), nameof(SourceKind), nameof(IsMicrophone), nameof(HasSignal), nameof(StateText), nameof(HasIssue), nameof(IssueTitle), nameof(IssueHint), nameof(IsPermissionIssue), nameof(IssueKind), nameof(IsMicrophoneIssue), nameof(IsPhone), nameof(CanChooseMicrophone), nameof(IsSimulatedSound), nameof(NoSoundReason) })
            OnPropertyChanged(name);
    }

    private void RefreshDevices()
    {
        if (Interlocked.Exchange(ref _refreshQueued, 1) == 1) return;
        // Enumeration talks to the audio service and can take a while; never on the UI thread.
        _ = Task.Run(() =>
        {
            Interlocked.Exchange(ref _refreshQueued, 0);
            try
            {
                var devices = _devices.GetDevices();
                Dispatcher.UIThread.Post(() =>
                {
                    Devices = devices;
                    DeviceChoices.Update(
                    [
                        Choice.Key(null, AudioText.SystemDefaultDeviceKey),
                        .. devices.Where(d => d.IsActive).Select(d => new Choice(d.Id, () => Loc.Current.Resolve(AudioText.DeviceDisplayName(d)))),
                    ]);
                    OnPropertyChanged(nameof(Devices));
                    OnPropertyChanged(nameof(SelectedDevice));
                    OnPropertyChanged(nameof(DeviceName));
                });
            }
            catch (Exception e)
            {
                _log.LogWarning(e, "Audio devices could not be listed");
            }
        });
    }

    private void ApplySettings()
    {
        var s = _settings.Current;
        var low = s.PerformanceMode == PerformanceMode.LowResource;
        ChartClock.Shared.MaxFrameRate = low ? 15 : 60;
        _audio.Spectrum.Options = new SpectrumAnalyzerOptions
        {
            FftSize = Math.Clamp(s.FftSize, SpectrumAnalyzer.MinFftSize, SpectrumAnalyzer.MaxFftSize),
            Window = s.Window,
            AveragingSeconds = Math.Clamp(s.SpectrumSmoothingSeconds, 0, 10),
            PeakHoldSeconds = Math.Max(0, s.PeakHoldSeconds),
            UpdatesPerSecond = low ? 10 : 20,
        };
        var interval = TimeSpan.FromMilliseconds(Math.Clamp(s.TelemetryIntervalMs, 250, 5000));
        if (_hardware.IsRunning && _hardware.Interval != interval) _ = _hardware.StartAsync(interval);
    }

    public async ValueTask DisposeAsync()
    {
        _settings.Changed -= ApplySettings;
        await _audio.DisposeAsync();
        await _realHardware.DisposeAsync();
    }
}
