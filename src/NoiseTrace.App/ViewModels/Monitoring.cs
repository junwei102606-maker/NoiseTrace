using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NoiseTrace.Analysis.Detection;
using NoiseTrace.Analysis.Diagnosis;
using NoiseTrace.App.Controls;
using NoiseTrace.App.Localization;
using NoiseTrace.App.Services;
using NoiseTrace.App.Views;
using NoiseTrace.Charts;
using NoiseTrace.Core;
using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Settings;
using NoiseTrace.Core.Signal;
using NoiseTrace.Dsp;
using NoiseTrace.Hardware;

namespace NoiseTrace.App.ViewModels;

/// <summary>Formats readings the same way everywhere. Returns null for "no reading".</summary>
public static class Readings
{
    public static string? Format(SensorKind kind, float value)
    {
        if (!float.IsFinite(value)) return null;
        var c = CultureInfo.CurrentCulture;
        return kind switch
        {
            SensorKind.Voltage => value.ToString("0.000", c),
            SensorKind.Power => value.ToString("0.0", c),
            SensorKind.Throughput => value.ToString(value < 10 ? "0.0" : "0", c),
            SensorKind.State => Loc.T(value >= 0.5f ? "common.yes" : "common.no"),
            _ => value.ToString("0", c),
        };
    }

    public static string? Db(double value) => double.IsFinite(value) && value > -150 ? value.ToString("0.0", CultureInfo.CurrentCulture) : null;
}

/// <summary>Which sensors the live page shows: the ones the user chose, otherwise the most useful ones of this PC.</summary>
public static class LiveSensors
{
    /// <summary>Readings most useful next to a noise, in order of interest.</summary>
    private static readonly SensorRole[] Preferred =
    [
        SensorRole.GpuPower, SensorRole.GpuLoad, SensorRole.GpuFanRpm, SensorRole.GpuFanPercent, SensorRole.GpuTemperature, SensorRole.CpuLoad,
        SensorRole.CpuPower, SensorRole.CpuTemperature, SensorRole.CpuFanRpm, SensorRole.CaseFanRpm, SensorRole.PumpRpm, SensorRole.FrameRate,
        SensorRole.DiskActivity, SensorRole.AcOnline, SensorRole.BatteryRate, SensorRole.CpuClock, SensorRole.GpuCoreClock, SensorRole.MemoryLoad,
    ];

    public static IReadOnlyList<SensorDescriptor> Choose(IReadOnlyList<SensorDescriptor> sensors, AppSettings settings)
    {
        var chosen = sensors.Where(s => settings.TimelineSensorIds.Contains(s.Id)).ToList();
        return chosen.Count > 0 ? chosen : [.. Preferred.Select(role => sensors.FirstOrDefault(s => s.Role == role)).OfType<SensorDescriptor>().Take(8)];
    }

    /// <summary>The first change turns the automatic choice into the user's own list.</summary>
    public static void Show(IReadOnlyList<SensorDescriptor> sensors, ISettingsStore settings, string id, bool show)
    {
        var ids = Choose(sensors, settings.Current).Select(s => s.Id).Where(i => i != id).ToList();
        if (show) ids.Add(id);
        // Sensors of hardware that is not connected right now stay chosen.
        ids.AddRange(settings.Current.TimelineSensorIds.Where(i => sensors.All(s => s.Id != i)));
        settings.Current.TimelineSensorIds = ids;
        settings.Save();
    }
}

/// <summary>One sensor as shown in lists and tiles.</summary>
public sealed partial class SensorItem : ObservableObject
{
    /// <summary>Items for a list of sensors; several of the same kind are numbered.</summary>
    public static IReadOnlyList<SensorItem> List(MonitorService monitor, IEnumerable<SensorDescriptor> sensors)
    {
        var all = sensors.ToList();
        return
        [
            .. all.Select((s, i) => new SensorItem(monitor, s,
                all.Count(o => o.Role == s.Role) > 1 ? all.Take(i + 1).Count(o => o.Role == s.Role) : 0)),
        ];
    }

    /// <summary>Whether the live page shows this sensor. Setting it calls <see cref="ShownLiveChanged"/>.</summary>
    [ObservableProperty] public partial bool IsShownLive { get; set; }
    public Action<SensorItem>? ShownLiveChanged { get; set; }
    partial void OnIsShownLiveChanged(bool value) => ShownLiveChanged?.Invoke(this);

    private readonly MonitorService _monitor;
    private readonly int _ordinal;

    /// <param name="monitor">Supplies the values.</param>
    /// <param name="descriptor">The sensor.</param>
    /// <param name="ordinal">1, 2, ... when the same device has several sensors of this role; 0 when it is the only one.</param>
    public SensorItem(MonitorService monitor, SensorDescriptor descriptor, int ordinal = 0)
    {
        _monitor = monitor;
        _ordinal = ordinal;
        Descriptor = descriptor;
        Update();
    }

    public SensorDescriptor Descriptor { get; }
    public string Name => Loc.Current.Resolve(HardwareText.SensorName(Descriptor));
    /// <summary>The parts of the simulated PC keep the names they were created with; these follow the language.</summary>
    public static string HardwareName(SensorDescriptor sensor) => sensor.Origin != DataOrigin.Simulated || !sensor.Id.StartsWith("sim/", StringComparison.Ordinal) ? sensor.HardwareName
        : Loc.T("simulation.hardware." + sensor.Hardware switch
        {
            HardwareKind.Cpu => "cpu", HardwareKind.Gpu => "gpu", HardwareKind.Motherboard => "board", HardwareKind.Memory => "memory", HardwareKind.Storage => "disk", HardwareKind.Battery => "battery", _ => "system",
        });
    /// <summary>"GPU power" style name that is clear without the hardware heading.</summary>
    public string RoleName => Descriptor.Role == SensorRole.None ? Name : Loc.Current.Resolve(HardwareText.Role(Descriptor.Role));
    /// <summary>Name for lists under a hardware heading: the meaning where it is known, else the provider's name and kind.</summary>
    public string ListName => Descriptor.Role != SensorRole.None
        ? _ordinal > 0 ? $"{RoleName} {_ordinal}" : RoleName
        : Name.Contains(KindName, StringComparison.OrdinalIgnoreCase) ? Name : $"{Name} ({KindName})";
    /// <summary>Just the quantity ("Power"), for use under a heading that already names the component.</summary>
    public string KindName => Descriptor.Role == SensorRole.AcOnline ? RoleName : Loc.Current.Resolve(HardwareText.Kind(Descriptor.Kind));
    public string Unit => Descriptor.Unit;
    public string Hint => $"{HardwareName(Descriptor)} · {Name} · {Descriptor.Provider}";
    public TimeSeriesBuffer History => _monitor.SensorHistory(Descriptor.Id);

    [ObservableProperty] public partial string? Value { get; private set; }

    public void Update() => Value = Readings.Format(Descriptor.Kind, _monitor.Reading(Descriptor.Id));
    public void RefreshTexts()
    {
        OnPropertyChanged(string.Empty);
        Update();
    }
}

/// <summary>Right-hand side of the top bar: source, level, start/stop.</summary>
public sealed class StatusBarViewModel : ObservableObject
{
    public StatusBarViewModel(MonitorService monitor, RecordingService recording, VerificationService verification, ShellViewModel shell)
    {
        Monitor = monitor;
        Recording = recording;
        Verification = verification;
        OpenVerification = new RelayCommand(() => shell.Navigate(PageId.Verification));
        shell.Navigated += _ => OnPropertyChanged(nameof(ShowsVerification));
        _shell = shell;
        verification.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(VerificationService.IsRunning)) OnPropertyChanged(nameof(ShowsVerification));
            if (e.PropertyName is nameof(VerificationService.NeedsUser)) OnPropertyChanged(nameof(VerificationKind));
            if (e.PropertyName is nameof(VerificationService.IsMicrophoneOpen) && verification.IsMicrophoneOpen != _checksListen)
            {
                _checksListen = verification.IsMicrophoneOpen;
                OnPropertyChanged(nameof(Kind));
                OnPropertyChanged(nameof(SourceText));
            }
        };
        monitor.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(MonitorService.Level)) OnPropertyChanged(nameof(LevelText));
            else OnPropertyChanged(string.Empty);
        };
    }

    public MonitorService Monitor { get; }
    public RecordingService Recording { get; }
    public string? LevelText => Readings.Db(Monitor.Level.FastRmsDb) is { } db ? $"{db} dBFS" : "";

    private readonly ShellViewModel _shell;
    private bool _checksListen;
    /// <summary>A run of the validation centre goes on while the user is elsewhere; a small sign leads back to it.</summary>
    public VerificationService Verification { get; }
    public bool ShowsVerification => Verification.IsRunning && _shell.Current != PageId.Verification;
    public StatusKind VerificationKind => Verification.NeedsUser ? StatusKind.Attention : StatusKind.Accent;
    public IRelayCommand OpenVerification { get; }

    public StatusKind Kind => _checksListen ? Monitor.IsSimulated ? StatusKind.Violet : StatusKind.Accent : !Monitor.IsListening ? StatusKind.Neutral : Monitor.Status.State switch
    {
        AudioSourceState.Running => Monitor.IsSimulatedSound ? StatusKind.Violet : StatusKind.Accent,
        AudioSourceState.Faulted => StatusKind.Critical,
        AudioSourceState.Recovering => StatusKind.Attention,
        _ => StatusKind.Neutral,
    };

    public string SourceText => _checksListen ? Loc.T("verifyview.sign.microphone") : !Monitor.IsListening ? Loc.T("status.off") : Monitor.IsRunning ? Monitor.DeviceName : Monitor.HasIssue ? Monitor.IssueTitle : Monitor.StateText;
}

/// <summary>Shared by the pages that show the live spectrum: display settings bound to the stored preferences.</summary>
public abstract partial class SpectrumPageViewModel : PageViewModel
{
    private readonly INavigationService _navigation;

    protected SpectrumPageViewModel(MonitorService monitor, ISettingsStore settings, INavigationService navigation, DemoViewModel demo, ChartPictures pictures)
    {
        Pictures = pictures;
        Demo = demo;
        _navigation = navigation;
        Monitor = monitor;
        Settings = settings;
        settings.Changed += () => OnPropertyChanged(string.Empty);
    }

    protected ISettingsStore Settings { get; }
    private AppSettings S => Settings.Current;
    public MonitorService Monitor { get; }
    public DemoViewModel Demo { get; }
    public ChartPictures Pictures { get; }

    /// <summary>Time shown by the waterfall; limited by the history kept for live charts.</summary>
    public static IReadOnlyList<Choice> WaterfallSpans { get; } = [.. new[] { 15.0, 30.0, 60.0, 120.0 }.Select(s => Choice.Plain(s, $"{s:0} s"))];
    [ObservableProperty, NotifyPropertyChangedFor(nameof(WaterfallSeconds))] public partial Choice WaterfallSpan { get; set; } = WaterfallSpans[2];
    public double WaterfallSeconds => WaterfallSpan?.Value is double s ? s : 60;

    public IReadOnlyList<Choice> FftSizes => SettingsViewModel.FftSizes;
    public IReadOnlyList<Choice> Windows => SettingsViewModel.Windows;
    public IReadOnlyList<Choice> Smoothings => SettingsViewModel.Smoothings;
    public IReadOnlyList<Choice> Colormaps => SettingsViewModel.Colormaps;
    public IReadOnlyList<Choice> Scales => SettingsViewModel.Scales;

    public Choice FftSize { get => Choice.Of(FftSizes, S.FftSize); set { if (value?.Value is int v && v != S.FftSize) { S.FftSize = v; Settings.Save(); } } }
    public Choice Window { get => Choice.Of(Windows, S.Window); set { if (value?.Value is WindowKind v && v != S.Window) { S.Window = v; Settings.Save(); } } }
    public Choice Smoothing { get => Choice.Of(Smoothings, S.SpectrumSmoothingSeconds); set { if (value?.Value is double v && v != S.SpectrumSmoothingSeconds) { S.SpectrumSmoothingSeconds = v; Settings.Save(); } } }
    public Choice Colormap { get => Choice.Of(Colormaps, S.Colormap); set { if (value?.Value is string v && v != S.Colormap) { S.Colormap = v; Settings.Save(); } } }
    public Choice Scale { get => Choice.Of(Scales, S.FrequencyScale); set { if (value?.Value is FrequencyScale v && v != S.FrequencyScale) { S.FrequencyScale = v; Settings.Save(); } } }
    public bool PeakHold { get => S.PeakHold; set { if (value != S.PeakHold) { S.PeakHold = value; Settings.Save(); } } }

    public FrequencyScale FrequencyScale => S.FrequencyScale;
    public ColormapKind ColorMapKind => Enum.TryParse<ColormapKind>(S.Colormap, ignoreCase: true, out var kind) ? kind : ColormapKind.Magma;
    public double FloorDb => S.DisplayFloorDb;
    public double CeilingDb => S.DisplayCeilingDb;

    /// <summary>FFT size, window and the like: only for those who look for them.</summary>
    [ObservableProperty] public partial bool ShowsOptions { get; set; }

    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(ResetZoomCommand))] public partial double ViewMinHz { get; set; } = double.NaN;
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(ResetZoomCommand))] public partial double ViewMaxHz { get; set; } = double.NaN;
    private bool IsZoomed() => double.IsFinite(ViewMinHz) || double.IsFinite(ViewMaxHz);

    [RelayCommand] private void UsePhone() => _navigation.Navigate(PageId.Devices, 1);

    [RelayCommand(CanExecute = nameof(IsZoomed))]
    private void ResetZoom()
    {
        ViewMinHz = double.NaN;
        ViewMaxHz = double.NaN;
    }
}

/// <summary>A tone that can be heard at the moment.</summary>
public sealed record LiveTone(string Frequency, string Level, string Pitch, string Behaviour)
{
    /// <summary>The tones that stand out at the moment, loudest first. A tone that wavers is followed in several pieces; people hear one.</summary>
    public static IReadOnlyList<ActiveTone> Distinct(IEnumerable<ActiveTone> tones, double minProminenceDb, int count)
    {
        var distinct = new List<ActiveTone>();
        foreach (var tone in tones.Where(t => t.ProminenceDb >= minProminenceDb).OrderByDescending(t => t.LevelDb))
            if (!distinct.Exists(d => Math.Abs(d.FrequencyHz / tone.FrequencyHz - 1) < 0.02)) distinct.Add(tone);
        return [.. distinct.Take(count)];
    }
}

/// <summary>A problem with the incoming sound, in words.</summary>
public sealed record HealthNote(string Title, string Message, StatusKind Kind);

public sealed partial class LiveViewModel : SpectrumPageViewModel
{
    public LiveViewModel(MonitorService monitor, ISettingsStore settings, INavigationService navigation, DemoViewModel demo, ChartPictures pictures)
        : base(monitor, settings, navigation, demo, pictures)
    {
        monitor.PropertyChanged += (_, e) =>
        {
            switch (e.PropertyName)
            {
                case nameof(MonitorService.Level) when IsActive:
                    RefreshLevel();
                    RefreshTones();
                    break;
                case nameof(MonitorService.Health):
                    RefreshHealth();
                    break;
                case nameof(MonitorService.IsHardwareReady):
                    BuildTiles();
                    break;
                case nameof(MonitorService.Telemetry) when IsActive:
                    foreach (var tile in Tiles) tile.Update();
                    break;
                case nameof(MonitorService.Status) or nameof(MonitorService.IsListening):
                    if (!monitor.IsListening) Tones = [];
                    OnPropertyChanged(string.Empty);
                    break;
            }
        };
        BuildTiles();
    }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasNoReadings))] public partial IReadOnlyList<SensorItem> Tiles { get; private set; } = [];
    public bool HasNoReadings => Monitor.IsHardwareReady && Tiles.Count == 0;
    /// <summary>Level and the main hardware readings on the clock shared with the waterfall.</summary>
    [ObservableProperty] public partial IReadOnlyList<TimelineTrack> Tracks { get; private set; } = [];

    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasHealthNotes))] public partial IReadOnlyList<HealthNote> HealthNotes { get; private set; } = [];
    public bool HasHealthNotes => HealthNotes.Count > 0;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasTones))] public partial IReadOnlyList<LiveTone> Tones { get; private set; } = [];
    public bool HasTones => Tones.Count > 0;
    private int _toneTick;

    /// <summary>Twice per second is enough to read; the order by level would flicker otherwise.</summary>
    private void RefreshTones(bool now = false)
    {
        if (!now && (++_toneTick % 8 != 0 || Monitor.IsPaused)) return;
        var tones = LiveTone.Distinct(Monitor.ActiveTones, 0, 5).OrderBy(t => t.FrequencyHz)
            .Select(t => new LiveTone(FrequencyBand.FormatHz(t.FrequencyHz), $"{t.LevelDb:0} dBFS", Loc.T($"live.pitch.{Pitch.NameOf(t.FrequencyHz)}"), t.Stability == ToneStability.Unknown ? "" : Loc.T($"live.tone.{t.Stability}"))).ToList();
        if (!tones.SequenceEqual(Tones)) Tones = tones;
    }

    private void RefreshHealth()
    {
        var notes = (Monitor.Health?.Problems ?? [])
            .Select(p => new HealthNote(Loc.Current.Resolve(p.Title), Loc.Current.Resolve(p.Message), p.State == InputHealthState.Detected ? StatusKind.Attention : StatusKind.Info))
            .ToList();
        if (!notes.SequenceEqual(HealthNotes)) HealthNotes = notes;
    }

    public string? LevelValue => Readings.Db(Monitor.Level.FastRmsDb);
    public string? PeakValue => Readings.Db(Monitor.Level.PeakHoldDb);
    public bool IsClipping => Monitor.Level.Clipped;
    public string? FormatText => Monitor.IsRunning && Monitor.Status.Format is { } f ? ViewModels.FormatText.Of(f.ToString()) : null;
    public bool IsRawKnown => Monitor.IsRunning && Monitor.IsMicrophone;
    public string RawText => Loc.T(Monitor.Status.RawModeActive == Tristate.Yes ? "live.raw.on" : "live.raw.off");
    public StatusKind RawKind => Monitor.Status.RawModeActive == Tristate.Yes ? StatusKind.Neutral : StatusKind.Attention;
    public string RawHint => Loc.T(Monitor.Status.RawModeActive == Tristate.Yes ? "live.raw.on.hint" : "live.raw.off.hint");
    public string LevelNote => IsClipping ? Loc.T("live.level.clipping")
        : Monitor.IsRunning && Monitor.Level.SlowRmsDb is > -150 and < -85 ? Loc.T("live.level.low")
        : Loc.T("live.level.relative");

    /// <summary>Input volume set in Windows, which decides how loud everything appears here.</summary>
    public string? VolumeText => !Monitor.IsRunning || !Monitor.IsMicrophone ? null : Monitor.Status.EndpointMuted == true ? Loc.T("live.volume.muted")
        : Monitor.Status.EndpointVolume is { } v ? Loc.T("live.volume", (100 * v).ToString("0", CultureInfo.CurrentCulture)) : null;

    protected override void OnActivated(object? parameter)
    {
        // The choice of sensors can have changed on the devices page.
        if (!Tiles.Select(t => t.Descriptor.Id).SequenceEqual(LiveSensors.Choose(Monitor.Hardware.Sensors, Settings.Current).Select(s => s.Id))) BuildTiles();
        foreach (var tile in Tiles) tile.Update();
        RefreshLevel();
        RefreshTones(now: true);
    }

    protected override void OnLanguageChanged()
    {
        base.OnLanguageChanged();
        foreach (var tile in Tiles) tile.RefreshTexts();
        BuildTiles();
        RefreshHealth();
        RefreshTones(now: true);
    }

    private void RefreshLevel()
    {
        OnPropertyChanged(nameof(LevelValue));
        OnPropertyChanged(nameof(PeakValue));
        OnPropertyChanged(nameof(IsClipping));
        OnPropertyChanged(nameof(LevelNote));
    }

    private void BuildTiles()
    {
        var sensors = Monitor.Hardware.Sensors;
        var chosen = LiveSensors.Choose(sensors, Settings.Current);
        Tiles = SensorItem.List(Monitor, chosen);
        // With the automatic choice the timeline keeps to the curves that explain most; an own choice is shown completely.
        var roles = new[] { SensorRole.GpuPower, SensorRole.CpuPower, SensorRole.GpuFanRpm, SensorRole.CpuFanRpm, SensorRole.AcOnline, SensorRole.BatteryLevel };
        var isOwn = sensors.Any(s => Settings.Current.TimelineSensorIds.Contains(s.Id));
        var shown = isOwn ? chosen : sensors.Where(s => roles.Contains(s.Role)).DistinctBy(s => s.Role).ToList();
        Tracks =
        [
            new TimelineTrack(Loc.T("live.level"), "dBFS", [new TimelineSeries("", Monitor.LevelHistory) { Fill = true }]) { MinimumSpan = SessionViewModel.LevelSpanDb },
            .. SessionViewModel.SensorTracks(shown, i => Monitor.SensorHistory(shown[i].Id)),
        ];
    }
}

public sealed class SpectrumViewModel(MonitorService monitor, ISettingsStore settings, INavigationService navigation, DemoViewModel demo, ChartPictures pictures)
    : SpectrumPageViewModel(monitor, settings, navigation, demo, pictures)
{
    public double BandLowHz
    {
        get => Settings.Current.DetectionBandLowHz ?? double.NaN;
        set { if (!Equals(value, BandLowHz)) { Settings.Current.DetectionBandLowHz = double.IsNaN(value) ? null : value; Settings.Save(); } }
    }

    public double BandHighHz
    {
        get => Settings.Current.DetectionBandHighHz ?? double.NaN;
        set { if (!Equals(value, BandHighHz)) { Settings.Current.DetectionBandHighHz = double.IsNaN(value) ? null : value; Settings.Save(); } }
    }

    public bool HasBand
    {
        get => Settings.Current.DetectionBandLowHz is not null;
        set
        {
            if (value == HasBand) return;
            // A new band starts where coil whine usually is; the user drags the edges from there.
            Settings.Current.DetectionBandLowHz = value ? 2000 : null;
            Settings.Current.DetectionBandHighHz = value ? 12000 : null;
            Settings.Save();
        }
    }
}

/// <summary>One microphone on the devices page.</summary>
public sealed class MicrophoneItem(AudioDeviceInfo device)
{
    public string Name => device.Name;
    public string Detail => string.Join("  ·  ", new[]
    {
        device.InterfaceName is { Length: > 0 } i && !device.Name.Contains(i, StringComparison.OrdinalIgnoreCase) ? i : null,
        device.MixFormat is { } f ? FormatText.Of(f.ToString()) : null,
        device.SupportsRawMode switch
        {
            Tristate.Yes => Loc.T("devices.raw.yes"),
            Tristate.No => Loc.T("devices.raw.no"),
            _ => null,
        },
    }.Where(t => t is not null));
    public bool IsDefault => device.IsDefault;
    public bool IsMissing => !device.IsActive;
    public bool HasEffects => device.SystemEffectsEnabled == Tristate.Yes;
    public double Opacity => device.IsActive ? 1 : 0.55;
}

public sealed record SensorGroup(string Title, Geometry? Icon, IReadOnlyList<SensorItem> Sensors);

public sealed record MissingSensor(string Name, string Reason, string Hint);

public sealed partial class DevicesViewModel : PageViewModel
{
    private static readonly Dictionary<HardwareKind, string> Icons = new()
    {
        [HardwareKind.Cpu] = "Icon.cpu", [HardwareKind.Gpu] = "Icon.circuit-board", [HardwareKind.Motherboard] = "Icon.circuit-board",
        [HardwareKind.Memory] = "Icon.cpu", [HardwareKind.Storage] = "Icon.hard-drive", [HardwareKind.Battery] = "Icon.battery",
        [HardwareKind.PowerSupply] = "Icon.plug", [HardwareKind.Cooling] = "Icon.fan", [HardwareKind.System] = "Icon.monitor",
    };

    private readonly ISettingsStore _settings;
    private readonly RecordingService _recording;
    private readonly IDialogService _dialogs;
    private readonly INavigationService _navigation;

    public DevicesViewModel(MonitorService monitor, ProbeViewModel probe, ISettingsStore settings, RecordingService recording, IDialogService dialogs, INavigationService navigation)
    {
        _dialogs = dialogs;
        _settings = settings;
        _recording = recording;
        _navigation = navigation;
        recording.PropertyChanged += (_, e) => { if (e.PropertyName is nameof(RecordingService.IsRecording)) RefreshRescan(); };
        Monitor = monitor;
        Probe = probe;
        monitor.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(MonitorService.IsHardwareReady) or nameof(MonitorService.Devices)) Build();
            if (e.PropertyName is nameof(MonitorService.IsHardwareReady) or nameof(MonitorService.IsSimulated) or nameof(MonitorService.IsLent)) RefreshRescan();
            if (e.PropertyName is nameof(MonitorService.Telemetry) && IsActive) UpdateValues();
        };
        Build();
    }

    public MonitorService Monitor { get; }
    [ObservableProperty] public partial IReadOnlyList<MicrophoneItem> Microphones { get; private set; } = [];
    [ObservableProperty] public partial IReadOnlyList<SensorGroup> Groups { get; private set; } = [];
    [ObservableProperty] public partial IReadOnlyList<MissingSensor> Missing { get; private set; } = [];
    public bool HasMissing => Missing.Count > 0;
    public bool HasNoMicrophone => Microphones.Count == 0;
    public bool IsLoading => !Monitor.IsHardwareReady;
    public bool HasSensors => Groups.Count > 0;
    public bool HasNoSensors => !IsLoading && !HasSensors;

    [RelayCommand] private void CheckPc() => _navigation.Navigate(PageId.Verification, VerificationStage.Home);

    public ProbeViewModel Probe { get; }
    /// <summary>0 = this PC, 1 = phone.</summary>
    [ObservableProperty] public partial int Tab { get; set; }

    protected override void OnActivated(object? parameter)
    {
        if (parameter is int tab) Tab = tab;
        UpdateValues();
    }

    protected override void OnLanguageChanged()
    {
        Build();
        base.OnLanguageChanged();
    }

    // A running recording has fixed its list of sensors.
    private bool CanRescan() => Monitor is { IsSimulated: false, IsHardwareReady: true, IsLent: false } && !_recording.IsRecording;
    public string RescanReason => Loc.T(Monitor.IsSimulated ? "devices.rescan.demo" : Monitor.IsLent ? "verifyview.busy" : _recording.IsRecording ? "diagnostics.alreadyRecording" : "live.hardware.loading");
    private void RefreshRescan()
    {
        RescanCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(RescanReason));
    }

    [RelayCommand(CanExecute = nameof(CanRescan))]
    private async Task RescanAsync()
    {
        await Monitor.RescanHardwareAsync();
        _dialogs.Toast(Loc.T("devices.rescan.done", Monitor.Hardware.Sensors.Count));
    }

    /// <summary>Whether the live page shows sensors the user picked instead of the automatic choice.</summary>
    public bool HasOwnChoice => Monitor.Hardware.Sensors.Any(s => _settings.Current.TimelineSensorIds.Contains(s.Id));

    [RelayCommand]
    private void ChooseAutomatically()
    {
        // In Demo Mode only the choice among the simulated sensors is dropped, not the one for this PC.
        var simulated = Monitor.IsSimulated ? Monitor.Hardware.Sensors.Select(s => s.Id).ToHashSet() : null;
        _settings.Current.TimelineSensorIds = simulated is null ? [] : [.. _settings.Current.TimelineSensorIds.Where(i => !simulated.Contains(i))];
        _settings.Save();
        MarkShown();
    }

    private void OnShownLiveChanged(SensorItem item)
    {
        LiveSensors.Show(Monitor.Hardware.Sensors, _settings, item.Descriptor.Id, item.IsShownLive);
        MarkShown();
    }

    private void MarkShown()
    {
        var chosen = LiveSensors.Choose(Monitor.Hardware.Sensors, _settings.Current).Select(s => s.Id).ToHashSet();
        foreach (var sensor in Groups.SelectMany(g => g.Sensors))
        {
            sensor.ShownLiveChanged = null;
            sensor.IsShownLive = chosen.Contains(sensor.Descriptor.Id);
            sensor.ShownLiveChanged = OnShownLiveChanged;
        }
        OnPropertyChanged(nameof(HasOwnChoice));
    }

    private void UpdateValues()
    {
        foreach (var group in Groups)
        foreach (var sensor in group.Sensors)
            sensor.Update();
    }

    private void Build()
    {
        Microphones = [.. Monitor.Devices.Select(d => new MicrophoneItem(d))];
        Groups =
        [
            .. Monitor.Hardware.Sensors.GroupBy(s => (s.Hardware, s.HardwareName, s.HardwareIndex)).Select(g => new SensorGroup(
                string.IsNullOrEmpty(g.Key.HardwareName) ? Loc.Current.Resolve(HardwareText.Hardware(g.Key.Hardware)) : SensorItem.HardwareName(g.First()),
                Application.Current?.FindResource(Icons.GetValueOrDefault(g.Key.Hardware, "Icon.cpu")) as Geometry,
                SensorItem.List(Monitor, g))),
        ];
        MarkShown();
        Missing =
        [
            .. Monitor.Hardware.Unavailable.Select(u => new MissingSensor(
                Loc.Current.Resolve(HardwareText.Role(u.Role)),
                Loc.Current.Resolve(HardwareText.Reason(u.Reason)),
                Loc.Current.Resolve(HardwareText.ReasonHint(u.Reason)))),
        ];
        OnPropertyChanged(nameof(HasMissing));
        OnPropertyChanged(nameof(HasNoMicrophone));
        OnPropertyChanged(nameof(IsLoading));
        OnPropertyChanged(nameof(HasSensors));
        OnPropertyChanged(nameof(HasNoSensors));
    }
}
