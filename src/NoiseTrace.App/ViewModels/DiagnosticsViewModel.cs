using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using NoiseTrace.App.Controls;
using NoiseTrace.App.Localization;
using NoiseTrace.App.Services;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Sessions;
using NoiseTrace.Core.Settings;
using NoiseTrace.Engine;
using NoiseTrace.Hardware;

namespace NoiseTrace.App.ViewModels;

public enum WizardStage { Catalog, Prepare, Running, Analysing, Result }

/// <summary>A test in the catalogue.</summary>
public sealed class TestItem(GuidedTestDefinition definition, string iconKey, bool isAvailable)
{
    public GuidedTestDefinition Definition { get; } = definition;
    public bool IsCustom => Definition.Id == "custom";
    public string Title => Loc.Current.Resolve(Definition.Title);
    public string Description => Loc.Current.Resolve(Definition.Description);
    public string Duration => Loc.T("diagnostics.duration", Math.Max(1, Math.Round(Definition.TotalSeconds / 60)));
    public bool IsAvailable { get; } = isAvailable;
    public string? Note => IsAvailable ? null : Loc.T("diagnostics.needsBattery");
    public bool HasNote => !IsAvailable;
    public Geometry? Icon => Application.Current?.FindResource(iconKey) as Geometry;
}

/// <summary>The guided test wizard: choose, prepare, measure, read the result.</summary>
public sealed partial class DiagnosticsViewModel : PageViewModel
{
    private static readonly Dictionary<string, string> Icons = new()
    {
        ["electrical"] = "Icon.zap", ["gpu"] = "Icon.circuit-board", ["charger"] = "Icon.plug", ["fan"] = "Icon.fan",
        ["periodic"] = "Icon.activity", ["game"] = "Icon.monitor", ["custom"] = "Icon.sliders",
    };

    private readonly RecordingService _recording;
    private readonly AnalysisService _analysis;
    private readonly IDialogService _dialogs;
    private readonly INavigationService _navigation;
    private readonly ISettingsStore _settings;
    private readonly ILogger _log;
    private readonly List<float> _roomLevels = [];
    private bool _roomClipped;
    private double _roomEnd;
    private GuidedTestRunner? _runner;
    private Guid _sessionId;
    private int _version;
    private string _defaultA = "", _defaultB = "";
    private IReadOnlyList<SensorRole> _missing = [];

    public DiagnosticsViewModel(MonitorService monitor, RecordingService recording, AnalysisService analysis, IDialogService dialogs,
        INavigationService navigation, ISettingsStore settings, ILogger<DiagnosticsViewModel> log)
    {
        Monitor = monitor;
        _recording = recording;
        _analysis = analysis;
        _dialogs = dialogs;
        _navigation = navigation;
        _settings = settings;
        _log = log;
        monitor.Ticked += OnTick;
        monitor.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MonitorService.IsHardwareReady)) BuildCatalog();
            // What was measured on the simulated PC says nothing about the real one, and the other way round. It is in the history.
            if (e.PropertyName == nameof(MonitorService.IsSimulated)) StartOver();
            if (e.PropertyName is nameof(MonitorService.NoSoundReason)) OnPropertyChanged(nameof(CheckRoomReason));
            if (e.PropertyName is nameof(MonitorService.IsRunning) or nameof(MonitorService.IsListening))
            {
                StartCommand.NotifyCanExecuteChanged();
                CheckRoomCommand.NotifyCanExecuteChanged();
                if (!monitor.IsListening) (IsCheckingRoom, Room) = (false, null);
            }
        };
        // The recording can also be ended in the top bar, by a shortcut, or because the source has stopped. What was measured until
        // then is evaluated.
        recording.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(RecordingService.IsRecording) && !recording.IsRecording && Stage == WizardStage.Running) _ = FinishAsync();
        };
        recording.Lost += () =>
        {
            if (_runner is not null) StartOver();
        };
        BuildCatalog();
    }

    public MonitorService Monitor { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCatalog), nameof(IsPrepare), nameof(IsRunningStage), nameof(IsAnalysing), nameof(IsResult), nameof(ShowHeader))]
    public partial WizardStage Stage { get; private set; }
    public bool IsCatalog => Stage == WizardStage.Catalog;
    public bool IsPrepare => Stage == WizardStage.Prepare;
    public bool IsRunningStage => Stage == WizardStage.Running;
    public bool IsAnalysing => Stage == WizardStage.Analysing;
    public bool IsResult => Stage == WizardStage.Result;
    public bool ShowHeader => Stage != WizardStage.Catalog;

    [ObservableProperty] public partial IReadOnlyList<TestItem> Tests { get; private set; } = [];
    [ObservableProperty, NotifyPropertyChangedFor(nameof(SelectedTitle), nameof(IsCustomSelected))] public partial TestItem? Selected { get; private set; }
    public string SelectedTitle => Selected?.Title ?? "";
    public bool IsCustomSelected => Selected?.IsCustom == true;

    // ------------------------------------------------------------------ prepare

    [ObservableProperty] public partial int Rounds { get; set; } = 2;
    [ObservableProperty] public partial string CustomA { get; set; } = "";
    [ObservableProperty] public partial string CustomB { get; set; } = "";
    [ObservableProperty] public partial int CustomSeconds { get; set; } = 30;
    [ObservableProperty] public partial bool SaveAudio { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CheckRoomReason))] public partial bool IsCheckingRoom { get; private set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(RoomKind), nameof(RoomTitle), nameof(RoomText), nameof(HasRoomResult))]
    public partial EnvironmentVerdict? Room { get; private set; }
    public bool HasRoomResult => Room is not null;
    public StatusKind RoomKind => Room == EnvironmentVerdict.Good ? StatusKind.Accent : StatusKind.Attention;
    public string RoomTitle => Room is { } r ? Loc.T($"diagnostics.room.{r}") : "";
    public string RoomText => Room is { } r ? Loc.T($"diagnostics.room.{r}.hint") : "";
    public string? MissingSensors => _missing.Count == 0 ? null
        : Loc.T("diagnostics.missing", string.Join(Loc.T("common.listSeparator"), _missing.Select(r => Loc.Current.Resolve(HardwareText.Role(r)))));
    public bool HasMissingSensors => _missing.Count > 0;

    [RelayCommand]
    private void Choose(TestItem item)
    {
        if (!item.IsAvailable) return;
        Selected = item;
        Rounds = item.Definition.Rounds;
        SaveAudio = _settings.Current.SaveAudioByDefault;
        Room = null;
        SuggestNames();
        var available = Monitor.Hardware.Sensors.Select(s => s.Role).ToHashSet();
        _missing = [.. item.Definition.UsefulSensors.Where(r => !available.Contains(r))];
        OnPropertyChanged(nameof(MissingSensors));
        OnPropertyChanged(nameof(HasMissingSensors));
        Stage = WizardStage.Prepare;
    }

    /// <summary>Names for the two situations, as long as the user has not entered any.</summary>
    private void SuggestNames()
    {
        var (oldA, oldB) = (_defaultA, _defaultB);
        (_defaultA, _defaultB) = (Loc.T("diagnostics.custom.defaultA"), Loc.T("diagnostics.custom.defaultB"));
        if (CustomA.Length == 0 || CustomA == oldA) CustomA = _defaultA;
        if (CustomB.Length == 0 || CustomB == oldB) CustomB = _defaultB;
    }

    /// <summary>Back to the list of tests. What is being evaluated is finished in the background and stays in the history.</summary>
    private void StartOver()
    {
        _version++;
        _runner = null;
        (IsCheckingRoom, Room, Report) = (false, null, null);
        Stage = WizardStage.Catalog;
    }

    [RelayCommand]
    private async Task BackAsync()
    {
        if (Stage == WizardStage.Running)
        {
            if (!await _dialogs.ConfirmAsync(Loc.T("diagnostics.abort.title"), Loc.T("diagnostics.abort.message"), Loc.T("diagnostics.abort.confirm"), danger: true)) return;
            // The test can have ended while the question was on screen.
            if (Stage != WizardStage.Running) return;
            _runner = null;
            await _recording.Engine.DiscardAsync();
        }
        StartOver();
    }

    private bool CanMeasure() => Monitor.IsRunning;

    public string CheckRoomReason => IsCheckingRoom ? Loc.T("diagnostics.room.listening") : Monitor.NoSoundReason;

    /// <summary>Listens to the room for a few seconds before the test.</summary>
    [RelayCommand(CanExecute = nameof(CanMeasure))]
    private void CheckRoom()
    {
        Room = null;
        _roomLevels.Clear();
        _roomClipped = false;
        _roomEnd = Core.MonotonicClock.Shared.Now + EnvironmentCheck.Seconds;
        IsCheckingRoom = true;
    }

    [RelayCommand(CanExecute = nameof(CanMeasure))]
    private void Start()
    {
        if (Selected is not { } item) return;
        if (_recording.IsRecording) { _dialogs.Toast(Loc.T("diagnostics.alreadyRecording"), StatusKind.Attention); return; }
        var definition = item.IsCustom
            ? GuidedTestDefinition.Custom(Name(CustomA, "diagnostics.custom.defaultA"), Name(CustomB, "diagnostics.custom.defaultB"), CustomSeconds, Rounds)
            : item.Definition with { Rounds = Math.Clamp(Rounds, 1, GuidedTestDefinition.MaxRounds) };
        if (!_recording.Start(new RecordingRequest { Kind = SessionKind.GuidedTest, GuidedTestId = definition.Id, SaveAudio = SaveAudio, Name = item.Title })) return;
        _runner = new GuidedTestRunner(definition, _recording.Engine, ReadRole);
        _runner.Begin();
        Stage = WizardStage.Running;
        RaiseRunning();

        static string Name(string text, string fallback) => string.IsNullOrWhiteSpace(text) ? Loc.T(fallback) : text.Trim();
    }

    // ------------------------------------------------------------------ running

    public bool IsInstruction => _runner?.Stage == GuidedStage.Instruction;
    public bool IsMeasuring => _runner?.Stage is GuidedStage.Measuring or GuidedStage.Settling;
    public bool NeedsConfirm => IsInstruction && _runner?.CueDetected is null;
    public bool WaitsForCharger => IsInstruction && _runner?.CueDetected is not null;
    public string StepText => _runner is { } r ? Loc.T("diagnostics.step", r.Step + 1, r.StepCount) : "";
    public string PhaseTitle => _runner is { } r ? Loc.Current.Resolve(r.Phase.Label) : "";
    public string PhaseText => _runner is not { } r ? "" : r.Stage switch
    {
        GuidedStage.Settling => Loc.T("diagnostics.settling"),
        GuidedStage.Measuring => Loc.T("diagnostics.measuring"),
        _ => Loc.Current.Resolve(r.Phase.Instruction),
    };
    public string Countdown => _runner is { } r && IsMeasuring ? Math.Max(0, Math.Ceiling(r.Remaining)).ToString("0", System.Globalization.CultureInfo.CurrentCulture) : "";
    public double Progress => (_runner?.Progress ?? 0) * 100;

    [RelayCommand]
    private void Confirm()
    {
        _runner?.Confirm();
        RaiseRunning();
    }

    [RelayCommand]
    private void Redo()
    {
        _runner?.Redo();
        RaiseRunning();
    }

    /// <summary>Ends the measurement early and evaluates what there is.</summary>
    [RelayCommand]
    private async Task FinishEarlyAsync()
    {
        if (_runner is not { } runner) return;
        if (runner.Step == 0)
        {
            await BackAsync();
            return;
        }
        runner.Finish();
        await FinishAsync();
    }

    private async Task FinishAsync()
    {
        if (_runner is null) return;
        _runner = null;
        var version = ++_version;
        Stage = WizardStage.Analysing;
        try
        {
            var manifest = await _recording.StopAsync();
            if (manifest is null) { if (version == _version) StartOver(); return; }
            var report = await _analysis.AnalyseAsync(manifest.Id);
            if (version != _version) return; // the user has gone back to the list
            _sessionId = manifest.Id;
            Report = new ReportViewModel(report);
            Stage = WizardStage.Result;
        }
        catch (Exception e)
        {
            _log.LogError(e, "Guided test could not be evaluated");
            if (version == _version) StartOver();
            await _dialogs.ShowErrorAsync(Loc.T("diagnostics.failed"), Loc.T("diagnostics.failed.hint"), e.Message);
        }
    }

    // ------------------------------------------------------------------ result

    [ObservableProperty] public partial ReportViewModel? Report { get; private set; }

    [RelayCommand] private void OpenRecording() => _navigation.Navigate(PageId.History, _sessionId);

    [RelayCommand]
    private void Repeat()
    {
        Report = null;
        Stage = WizardStage.Prepare;
    }

    protected override void OnLanguageChanged()
    {
        BuildCatalog();
        SuggestNames();
        if (Report is { } r) Report = new ReportViewModel(r.Report);
        base.OnLanguageChanged();
    }

    private void BuildCatalog()
    {
        var battery = Monitor.Hardware.Machine.HasBattery || Monitor.Hardware.Sensors.Any(s => s.Role == SensorRole.BatteryLevel);
        var custom = GuidedTestDefinition.Custom("A", "B", 30, 2);
        Tests = [.. GuidedTestDefinition.BuiltIn.Append(custom).Select(t => new TestItem(t, Icons[t.Id], !t.NeedsBattery || battery))];
        if (Selected is { } old) Selected = Tests.FirstOrDefault(t => t.Definition.Id == old.Definition.Id);
    }

    private float ReadRole(SensorRole role) =>
        Monitor.Hardware.Sensors.FirstOrDefault(s => s.Role == role) is { } sensor ? Monitor.Reading(sensor.Id) : float.NaN;

    private void OnTick()
    {
        if (IsCheckingRoom)
        {
            _roomLevels.Add(Monitor.CurrentLevel.FastRmsDb);
            _roomClipped |= Monitor.CurrentLevel.Clipped;
            if (Core.MonotonicClock.Shared.Now >= _roomEnd)
            {
                IsCheckingRoom = false;
                Room = EnvironmentCheck.Judge(_roomLevels, _roomClipped);
            }
        }
        if (_runner is not { } runner) return;
        runner.Tick();
        RaiseRunning();
        if (runner.Stage == GuidedStage.Finished) _ = FinishAsync();
    }

    private void RaiseRunning()
    {
        foreach (var name in new[] { nameof(IsInstruction), nameof(IsMeasuring), nameof(NeedsConfirm), nameof(WaitsForCharger), nameof(StepText), nameof(PhaseTitle), nameof(PhaseText), nameof(Countdown), nameof(Progress) })
            OnPropertyChanged(name);
    }
}
