using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NoiseTrace.App.Localization;
using NoiseTrace.App.Services;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Settings;
using NoiseTrace.Simulation;

namespace NoiseTrace.App.ViewModels;

/// <summary>
/// Demo Mode: replaces microphone and sensors by the simulated PC. While it is on, a bar under the top bar says so on every
/// page, and recordings are permanently marked as simulated.
/// </summary>
public sealed partial class DemoViewModel : ObservableObject, IAsyncDisposable
{
    private readonly MonitorService _monitor;
    private readonly RecordingService _recording;
    private readonly ISettingsStore _settings;
    private IHardwareMonitor? _real;
    private SimulatedPc? _pc;
    private SimulatedHardwareMonitor? _simulated;
    private readonly SemaphoreSlim _switching = new(1, 1);

    public DemoViewModel(MonitorService monitor, RecordingService recording, ISettingsStore settings)
    {
        _monitor = monitor;
        _recording = recording;
        _settings = settings;
        Scenarios = [.. ScenarioCatalog.All.Select(s => new Choice(s.Id, () => Loc.Current.Resolve(s.Name)))];
        recording.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(RecordingService.IsRecording)) OnPropertyChanged(nameof(CanChangeScenario));
        };
        monitor.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(MonitorService.IsLent)) return;
            OnPropertyChanged(nameof(CanChangeScenario));
            OnPropertyChanged(nameof(ScenarioReason));
        };
        monitor.Ticked += () =>
        {
            if (_pc is null) return;
            HasCharger = _pc.GetStatus().HasCharger;
            if (_pc.Controls.ChargerConnected is null) OnPropertyChanged(nameof(ChargerConnected));
        };
        Loc.Current.LanguageChanged += () => OnPropertyChanged(string.Empty);
        monitor.LeaveSimulation = () => ExitCommand.ExecuteAsync(null);
    }

    [ObservableProperty] public partial bool IsOn { get; private set; }
    [ObservableProperty] public partial bool HasCharger { get; private set; }
    /// <summary>Another scenario may be another PC with other sensors, which neither a recording nor a running check can cope with.</summary>
    public bool CanChangeScenario => !_recording.IsRecording && !_monitor.IsLent;
    public string ScenarioReason => Loc.T(_monitor.IsLent ? "verifyview.busy" : "diagnostics.alreadyRecording");
    public IReadOnlyList<Choice> Scenarios { get; }
    public IReadOnlyList<Choice> Workloads { get; } =
    [
        Choice.Key(null, "demo.workload.script"),
        .. Enum.GetValues<Workload>().Select(w => Choice.Key(w, $"simulation.workload.{w}")),
    ];

    public Choice Scenario
    {
        get => Choice.Of(Scenarios, _pc?.Scenario.Id);
        set
        {
            if (_pc is null || value?.Value is not string id || id == _pc.Scenario.Id) return;
            _pc.SelectScenario(id);
            OnPropertyChanged(string.Empty);
        }
    }

    public string ScenarioText => _pc is null ? "" : Loc.Current.Resolve(_pc.Scenario.Description);

    public Choice Load
    {
        get => Choice.Of(Workloads, _pc?.Controls.Workload);
        set
        {
            if (_pc is null || value is null) return;
            _pc.Controls = _pc.Controls with { Workload = value.Value as Workload? };
            OnPropertyChanged();
        }
    }

    public bool ChargerConnected
    {
        get => _pc?.GetStatus().ChargerConnected ?? true;
        set
        {
            if (_pc is null) return;
            _pc.Controls = _pc.Controls with { ChargerConnected = value };
            OnPropertyChanged();
        }
    }

    /// <summary>Moves the simulated microphone on the acoustic map; null puts it back on the desk.</summary>
    public void MoveProbe(double? x, double? y)
    {
        if (_pc is { } pc) pc.Controls = pc.Controls with { Probe = x is { } px && y is { } py ? new Simulation.ProbePosition(px, py) : null };
    }

    /// <summary>Microphone and loudspeakers of the simulated PC, for the validation centre; null while the demo is off.</summary>
    internal SimulatedAudioDevices? Devices { get; private set; }

    [RelayCommand]
    private async Task EnterAsync()
    {
        await _switching.WaitAsync(); // whoever leaves right after entering means it
        try
        {
            if (IsOn || _monitor.RefusesWhileLent()) return;
            if (_recording.IsRecording) await _recording.StopAsync();
            await _monitor.StopAsync();
            _pc = new SimulatedPc("gpu-coil-whine", Loc.Current);
            Devices = new SimulatedAudioDevices(_pc);
            _simulated = _pc.CreateHardwareMonitor();
            _simulated.SensorsChanged += OnSensorsChanged;
            _real = _monitor.Hardware;
            await _real.StopAsync();
            await _simulated.InitializeAsync();
            await _simulated.StartAsync(TimeSpan.FromMilliseconds(_settings.Current.TelemetryIntervalMs));
            _monitor.UseSimulation(_simulated, () => _pc.CreateAudioSource());
            IsOn = true;
            OnPropertyChanged(string.Empty);
            await _monitor.StartAsync();
        }
        finally
        {
            _switching.Release();
        }
    }

    [RelayCommand]
    private async Task ExitAsync()
    {
        await _switching.WaitAsync();
        try
        {
            if (!IsOn || _monitor.RefusesWhileLent()) return;
            if (_recording.IsRecording) await _recording.StopAsync();
            await _monitor.StopAsync();
            _monitor.UseSimulation(null, null);
            if (_simulated is { } s)
            {
                s.SensorsChanged -= OnSensorsChanged;
                await s.DisposeAsync();
            }
            _simulated = null;
            _pc = null;
            Devices = null;
            IsOn = false;
            OnPropertyChanged(string.Empty);
            if (_real is { } real) await real.StartAsync(TimeSpan.FromMilliseconds(_settings.Current.TelemetryIntervalMs));
        }
        finally
        {
            _switching.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_simulated is { } s) await s.DisposeAsync();
    }

    private void OnSensorsChanged() => Dispatcher.UIThread.Post(_monitor.SensorsReplaced);
}
