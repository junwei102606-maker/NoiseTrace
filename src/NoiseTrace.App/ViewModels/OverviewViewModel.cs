using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NoiseTrace.Analysis.Diagnosis;
using NoiseTrace.App.Localization;
using NoiseTrace.App.Services;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Signal;

namespace NoiseTrace.App.ViewModels;

/// <summary>A few readings of one component on the overview page.</summary>
public sealed record ComponentSummary(string Title, string Model, IReadOnlyList<SensorItem> Sensors)
{
    /// <summary>"Power" is enough under "Graphics card"; three fan speeds need to say which fan.</summary>
    public IReadOnlyList<OverviewReading> Readings { get; } =
        [.. Sensors.Select(s => new OverviewReading(s, Sensors.Count(o => o.KindName == s.KindName) > 1 ? s.RoleName : s.KindName))];
}

public sealed record OverviewReading(SensorItem Sensor, string Label);

public sealed partial class OverviewViewModel : PageViewModel
{
    private static readonly (string Key, HardwareKind Kind, SensorRole[] Roles)[] Layout =
    [
        ("overview.gpu", HardwareKind.Gpu, [SensorRole.GpuPower, SensorRole.GpuLoad, SensorRole.GpuTemperature, SensorRole.GpuFanRpm]),
        ("overview.cpu", HardwareKind.Cpu, [SensorRole.CpuPower, SensorRole.CpuLoad, SensorRole.CpuTemperature, SensorRole.CpuClock]),
        ("overview.battery", HardwareKind.Battery, [SensorRole.AcOnline, SensorRole.BatteryLevel, SensorRole.BatteryRate]),
        ("overview.cooling", HardwareKind.Motherboard, [SensorRole.CpuFanRpm, SensorRole.CaseFanRpm, SensorRole.PumpRpm]),
    ];

    private readonly INavigationService _navigation;

    public OverviewViewModel(MonitorService monitor, INavigationService navigation, DemoViewModel demo)
    {
        Demo = demo;
        Monitor = monitor;
        _navigation = navigation;
        monitor.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(MonitorService.IsHardwareReady)) Build();
            if (e.PropertyName is nameof(MonitorService.Telemetry) && IsActive) UpdateValues();
            if (e.PropertyName is nameof(MonitorService.Level) && IsActive)
            {
                OnPropertyChanged(nameof(LevelValue));
                // Once per second: text that changes faster cannot be read.
                if (++_tick % 15 == 0) DescribeSound();
            }
            if (e.PropertyName is nameof(MonitorService.IsListening) or nameof(MonitorService.Status)) OnPropertyChanged(string.Empty);
        };
        Build();
    }

    public MonitorService Monitor { get; }
    public DemoViewModel Demo { get; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasNoReadings))] public partial IReadOnlyList<ComponentSummary> Components { get; private set; } = [];
    public bool HasNoReadings => Monitor.IsHardwareReady && Components.Count == 0;

    private int _tick;

    /// <summary>What can be heard at the moment, in words.</summary>
    [ObservableProperty] public partial string HeardText { get; private set; } = "";
    public bool HasHeard => Monitor.IsRunning;

    private void DescribeSound()
    {
        var tones = LiveTone.Distinct(Monitor.ActiveTones, 3, 2)
            .Select(t => Loc.T("overview.heard.tone", Loc.T($"live.pitch.{Pitch.NameOf(t.FrequencyHz)}"), FrequencyBand.FormatHz(t.FrequencyHz))).ToList();
        HeardText = tones.Count == 0 ? Loc.T("overview.heard.nothing") : Loc.T("overview.heard", string.Join(Loc.T("common.listSeparator"), tones));
    }

    public string? LevelValue => Readings.Db(Monitor.Level.FastRmsDb);
    public string SoundTitle => !Monitor.IsListening ? Loc.T("live.empty.title") : Monitor.IsRunning ? Monitor.DeviceName : Monitor.IssueTitle;
    public string SoundText => !Monitor.IsListening ? Loc.T("live.empty.text") : Monitor.HasIssue ? Monitor.IssueHint : Loc.T("overview.listening");

    [RelayCommand] private void OpenLive() => _navigation.Navigate(PageId.Live);
    [RelayCommand] private void StartGuided() => _navigation.Navigate(PageId.Diagnostics);
    [RelayCommand] private void AnalyseFile() => _navigation.Navigate(PageId.Files);
    [RelayCommand] private void UsePhone() => _navigation.Navigate(PageId.Devices, 1);
    [RelayCommand] private void CheckPc() => _navigation.Navigate(PageId.Verification, VerificationStage.Home);

    protected override void OnActivated(object? parameter)
    {
        UpdateValues();
        DescribeSound();
    }

    protected override void OnLanguageChanged()
    {
        Build();
        DescribeSound();
        base.OnLanguageChanged();
    }

    private void UpdateValues()
    {
        foreach (var component in Components)
        foreach (var sensor in component.Sensors)
            sensor.Update();
    }

    private void Build()
    {
        var sensors = Monitor.Hardware.Sensors;
        var list = new List<ComponentSummary>();
        foreach (var (key, kind, roles) in Layout)
        {
            var found = roles.Select(r => sensors.FirstOrDefault(s => s.Role == r)).OfType<SensorDescriptor>().ToList();
            // "On mains power" alone says nothing on a desktop PC.
            if (found.Count > 0 && (kind != HardwareKind.Battery || found.Exists(s => s.Role == SensorRole.BatteryLevel)))
                list.Add(new ComponentSummary(Loc.T(key), SensorItem.HardwareName(found[0]), [.. found.Select(s => new SensorItem(Monitor, s))]));
        }
        Components = list;
    }
}
