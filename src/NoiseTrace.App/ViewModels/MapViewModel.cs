using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NoiseTrace.Analysis.Diagnosis;
using NoiseTrace.App.Controls;
using NoiseTrace.App.Localization;
using NoiseTrace.App.Services;
using NoiseTrace.Charts;
using NoiseTrace.Core;
using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Localization;
using NoiseTrace.Core.Sessions;
using NoiseTrace.Core.Signal;
using NoiseTrace.Engine;
using NoiseTrace.Probe;

namespace NoiseTrace.App.ViewModels;

/// <summary>A measuring position in the list.</summary>
public sealed partial class PositionItem(MapPosition position) : ObservableObject
{
    public MapPosition Position { get; } = position;
    public string Name => Loc.Current.Resolve(Position.Label);
    [ObservableProperty] public partial string Value { get; set; } = "—";
    [ObservableProperty] public partial string RankText { get; set; } = "";
    [ObservableProperty] public partial bool IsMeasured { get; set; }
    [ObservableProperty] public partial bool IsMeasuring { get; set; }
    [ObservableProperty] public partial string? Note { get; set; }
    public void RefreshTexts() => OnPropertyChanged(nameof(Name));
}

/// <summary>Measures the same noise at several positions around the device and ranks them.</summary>
public sealed partial class MapViewModel : PageViewModel
{
    public const double SettleSeconds = 1.5, MeasureSeconds = 8;

    private readonly RecordingService _recording;
    private readonly AnalysisService _analysis;
    private readonly IDialogService _dialogs;
    private readonly INavigationService _navigation;
    private readonly DemoViewModel _demo;
    private readonly IProbeServer _probe;
    private readonly List<MapMeasurement> _measurements = [];
    private readonly List<double> _loads = [];
    private AnalysisConfig? _config;
    private PositionItem? _active;
    private double _activeStart;
    private int _customCount;

    public MapViewModel(MonitorService monitor, RecordingService recording, AnalysisService analysis, IDialogService dialogs, INavigationService navigation,
        DemoViewModel demo, IProbeServer probe)
    {
        Monitor = monitor;
        _recording = recording;
        _analysis = analysis;
        _dialogs = dialogs;
        _navigation = navigation;
        _demo = demo;
        _probe = probe;
        Layouts = [.. MapLayout.BuiltIn.Select(l => new Choice(l.Id, () => Loc.Current.Resolve(l.Name)))];
        _layout = MapLayout.BuiltIn[0];
        LoadPositions();
        BuildTargets();
        monitor.Ticked += OnTick;
        monitor.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(MonitorService.IsRunning) or nameof(MonitorService.IsListening)) { MeasureCommand.NotifyCanExecuteChanged(); ShareMap(); }
            if (e.PropertyName is nameof(MonitorService.NoSoundReason) or nameof(MonitorService.IsRunning) or nameof(MonitorService.IsListening)) OnPropertyChanged(nameof(MeasureReason));
            // A map of the simulated PC must not be taken for one of the real PC, and the other way round.
            if (e.PropertyName == nameof(MonitorService.IsSimulated)) { Clear(); UpdatePoints(); }
        };
        recording.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(RecordingService.IsRecording) && !recording.IsRecording && IsSession) OnRecordingEnded();
        };
        probe.PositionAnnounced += p => Dispatcher.UIThread.Post(() => OnPhonePosition(p));
        probe.MeasurementRequested += r => Dispatcher.UIThread.Post(() => OnPhoneMeasurement(r));
    }

    public MonitorService Monitor { get; }
    public IReadOnlyList<Choice> Layouts { get; }
    public ObservableCollection<PositionItem> Positions { get; } = [];

    private MapLayout _layout;
    public Choice Layout
    {
        get => Choice.Of(Layouts, _layout.Id);
        set
        {
            if (value?.Value is not string id || id == _layout.Id || IsSession) return;
            _layout = MapLayout.Get(id);
            Clear();
            LoadPositions();
            OnPropertyChanged(string.Empty);
        }
    }

    public HeatMapLayout Drawing => new(_layout.Width, _layout.Height, _layout.Outline, _layout.Details);
    public bool IsCustomLayout => _layout.Id == "custom";
    public bool HasNoPositions => Positions.Count == 0;

    [ObservableProperty] public partial IReadOnlyList<HeatMapPoint> Points { get; private set; } = [];
    [ObservableProperty] public partial string? SelectedId { get; set; }
    /// <summary>A recording for this map is running.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanChangeLayout))] public partial bool IsSession { get; private set; }
    public bool CanChangeLayout => !IsSession;
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(MeasureCommand)), NotifyPropertyChangedFor(nameof(CanFinish))] public partial bool IsSaving { get; private set; }
    public bool CanFinish => !IsMeasuring && !IsSaving;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanFinish))] public partial bool IsMeasuring { get; private set; }
    [ObservableProperty] public partial string MeasureText { get; private set; } = "";
    [ObservableProperty] public partial double MeasureProgress { get; private set; }
    [ObservableProperty] public partial MapResult? Result { get; private set; }
    [ObservableProperty] public partial IReadOnlyList<string> Warnings { get; private set; } = [];
    public bool HasWarnings => Warnings.Count > 0;
    public bool HasResult => Result is { Points.Count: > 1 };
    public string ResultText => Result is not { Points.Count: > 1 } r ? ""
        : r.Confidence == ConfidenceLevel.Insufficient ? Loc.T("map.result.none")
        : Loc.T("map.result.loudest", Loc.Current.Resolve(r.Points[0].Label), r.SpreadDb.ToString("0.0", CultureInfo.CurrentCulture));
    public int ConfidenceLevelValue => (int)(Result?.Confidence ?? 0);
    public string ConfidenceText => Loc.Term(Result?.Confidence ?? Core.Analysis.ConfidenceLevel.Insufficient);
    public string Caption => Result is { Points.Count: > 0 } r ? Loc.T("map.caption", r.Points.Count) : Loc.T("map.caption.none");

    // ------------------------------------------------------------------ what to compare

    public ChoiceList Targets { get; } = [];
    private MapTarget _target = MapTarget.Overall;
    public Choice Target
    {
        get => Choice.Of(Targets, _target);
        set
        {
            if (value?.Value is not MapTarget t || t == _target) return;
            _target = t;
            _userChoseTarget = true;
            OnPropertyChanged();
            Evaluate();
        }
    }
    private bool _userChoseTarget;

    private void BuildTargets()
    {
        var list = new List<Choice>
        {
            Choice.Key(MapTarget.Overall, "map.target.overall"),
            Choice.Key(new MapTarget(LowHz: 4000, HighHz: 20000), "map.target.high"),
            Choice.Key(new MapTarget(LowHz: 25, HighHz: 500), "map.target.low"),
        };
        foreach (var hz in MapAnalyzer.SuggestTargets(_measurements))
            list.Add(new Choice(new MapTarget(Math.Round(hz)), () => Loc.T("map.target.tone", FrequencyBand.FormatHz(Math.Round(hz)))));
        if (_target.Hz is not null && list.All(c => !Equals(c.Value, _target)))
        {
            // The same tone measured again a fraction of a hertz away keeps the choice.
            var same = list.FirstOrDefault(c => c.Value is MapTarget { Hz: { } hz } && Math.Abs(hz / _target.Hz.Value - 1) < 0.015);
            _target = same?.Value as MapTarget ?? MapTarget.Overall;
        }
        Targets.Update(list);
        OnPropertyChanged(nameof(Target));
    }

    // ------------------------------------------------------------------ measuring

    private bool CanMeasure() => Monitor.IsRunning && !IsMeasuring && !IsSaving;
    public string MeasureReason => Monitor.IsRunning ? Loc.T("map.busy") : Monitor.NoSoundReason;

    [RelayCommand(CanExecute = nameof(CanMeasure))]
    private void Measure(PositionItem item)
    {
        if (!IsSession)
        {
            if (_recording.IsRecording) { _dialogs.Toast(Loc.T("diagnostics.alreadyRecording"), StatusKind.Attention); return; }
            Clear();
            if (!_recording.Start(new RecordingRequest { Kind = SessionKind.AcousticMap, Name = Loc.T("map.sessionName", RecordingService.DefaultName()), Map = Describe(), KeepFrames = true })) return;
            _config = _recording.Engine.Config;
            IsSession = true;
        }
        _active = item;
        item.IsMeasuring = true;
        SelectedId = item.Position.Id;
        IsMeasuring = true;
        MeasureCommand.NotifyCanExecuteChanged();
        _activeStart = double.NaN;
        MeasureProgress = 0;
        MeasureText = Loc.T("map.settling", item.Name);
        if (_demo.IsOn) _demo.MoveProbe(item.Position.X, item.Position.Y);
        _settleUntil = _recording.Engine.Elapsed + SettleSeconds;
        ShareMap();
    }
    private double _settleUntil;

    [RelayCommand]
    private void CancelMeasure()
    {
        if (!IsMeasuring) return;
        _recording.Engine.CancelSegment();
        EndMeasure();
    }

    private void EndMeasure()
    {
        if (_active is { } a) a.IsMeasuring = false;
        _active = null;
        IsMeasuring = false;
        MeasureCommand.NotifyCanExecuteChanged();
        ShareMap();
    }

    private void OnTick()
    {
        if (!IsMeasuring || _active is not { } item) return;
        var now = _recording.Engine.Elapsed;
        if (double.IsNaN(_activeStart))
        {
            if (now < _settleUntil || !_recording.Engine.BeginSegment("pos:" + item.Position.Id, item.Position.Label, item.Position.Id)) return;
            _activeStart = now;
            MeasureText = Loc.T("map.measuring", item.Name);
            ShareMap();
            return;
        }
        MeasureProgress = Math.Clamp((now - _activeStart) / MeasureSeconds * 100, 0, 100);
        if (now - _activeStart < MeasureSeconds) return;
        var segment = _recording.Engine.EndSegment();
        EndMeasure();
        // Frames describe a window of a third of a second; leave out those that reach beyond the segment.
        if (segment is null || _config is null
            || MapAnalyzer.Measure(item.Position.Id, _config, _recording.Engine.FramesBetween(segment.Start + 0.2, segment.End - 0.2)) is not { } measurement) return;
        _measurements.Add(measurement);
        _loads.Add(CurrentLoad());
        BuildTargets();
        // Until the user decides, follow the most conspicuous tone: that is usually the noise being looked for.
        if (!_userChoseTarget && Targets.FirstOrDefault(t => t.Value is MapTarget { Hz: not null }) is { } tone) _target = (MapTarget)tone.Value!;
        OnPropertyChanged(nameof(Target));
        Evaluate();
    }

    private double CurrentLoad()
    {
        var sum = 0.0;
        foreach (var role in new[] { SensorRole.GpuPower, SensorRole.CpuPower })
            if (Monitor.Hardware.Sensors.FirstOrDefault(s => s.Role == role) is { } sensor && float.IsFinite(Monitor.Reading(sensor.Id))) sum += Monitor.Reading(sensor.Id);
        return sum > 0 ? sum : double.NaN;
    }

    private void Evaluate()
    {
        if (_config is null || _measurements.Count == 0) { UpdatePoints(); return; }
        Result = MapAnalyzer.Analyze(_layout.Id, [.. Positions.Select(p => p.Position)], _measurements, _config, _target, _loads);
        Warnings = [.. Result.Warnings.Select(Loc.Current.Resolve)];
        UpdatePoints();
    }

    private void UpdatePoints()
    {
        var byId = Result?.Points.ToDictionary(p => p.PositionId) ?? [];
        foreach (var item in Positions)
        {
            var found = byId.GetValueOrDefault(item.Position.Id);
            item.IsMeasured = found is not null;
            item.Value = found is not null && float.IsFinite(found.TargetLevelDb) ? $"{found.TargetLevelDb:0.0} dBFS" : "—";
            item.RankText = found is { Rank: > 0 } && Result!.Confidence != ConfidenceLevel.Insufficient ? Loc.T("map.rank", found.Rank, found.RelativeDb.ToString("0.0", CultureInfo.CurrentCulture)) : "";
            item.Note = found is { Notes.Count: > 0 } ? Loc.Current.Resolve(found.Notes[0]) : null;
        }
        Points = [.. Positions.Select(p => new HeatMapPoint(p.Position.Id, p.Name, p.Position.X, p.Position.Y, byId.GetValueOrDefault(p.Position.Id)?.TargetLevelDb ?? double.NaN))];
        foreach (var name in new[] { nameof(HasResult), nameof(ResultText), nameof(ConfidenceLevelValue), nameof(ConfidenceText), nameof(Caption), nameof(HasWarnings), nameof(HasNoPositions) })
            OnPropertyChanged(name);
        ShareMap();
    }

    // ------------------------------------------------------------------ session

    /// <summary>Saves the map as a session and opens it.</summary>
    [RelayCommand]
    private async Task FinishAsync()
    {
        if (!IsSession) return;
        CancelMeasure();
        IsSession = false;
        if (_demo.IsOn) _demo.MoveProbe(null, null);
        if (_measurements.Count == 0)
        {
            await _recording.Engine.DiscardAsync();
            return;
        }
        IsSaving = true;
        try
        {
            var manifest = await _recording.StopAsync();
            if (manifest is null) return;
            var options = _analysis.DefaultOptions with { TargetHz = _target.Hz, BandLowHz = _target.LowHz, BandHighHz = _target.HighHz };
            await _analysis.AnalyseAsync(manifest.Id, options);
            if (IsActive) _navigation.Navigate(PageId.History, manifest.Id);
            else _dialogs.Toast(Loc.T("files.finished", manifest.Name), StatusKind.Accent, Loc.T("recording.showResult"), () => _navigation.Navigate(PageId.History, manifest.Id));
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or KeyNotFoundException)
        {
            await _dialogs.ShowErrorAsync(Loc.T("diagnostics.failed"), Loc.T("diagnostics.failed.hint"), e.Message);
        }
        finally
        {
            IsSaving = false;
        }
    }

    [RelayCommand]
    private void StartOver()
    {
        if (IsSession) _ = _recording.Engine.DiscardAsync();
        IsSession = false;
        EndMeasure();
        Clear();
        UpdatePoints();
    }

    private void OnRecordingEnded()
    {
        // Ended from the outside: the source was stopped or the microphone changed. What was measured stays visible.
        IsSession = false;
        EndMeasure();
    }

    private void Clear()
    {
        _measurements.Clear();
        _loads.Clear();
        _target = MapTarget.Overall;
        _userChoseTarget = false;
        Result = null;
        Warnings = [];
        BuildTargets();
    }

    private AcousticMapInfo Describe() => new() { LayoutId = _layout.Id, Positions = [.. Positions.Select(p => p.Position)] };

    private void LoadPositions()
    {
        Positions.Clear();
        foreach (var p in _layout.Positions) Positions.Add(new PositionItem(p));
        _customCount = 0;
        UpdatePoints();
    }

    /// <summary>Adds a position where the user clicked on the drawing.</summary>
    public void AddPosition(double x, double y)
    {
        _customCount++;
        var position = new MapPosition { Id = $"custom-{_customCount}", Label = LocalizedText.Literal(Loc.T("map.customPosition", _customCount)), X = x, Y = y, IsCustom = true };
        Positions.Add(new PositionItem(position));
        if (IsSession) _recording.Engine.SetMap(Describe());
        SelectedId = position.Id;
        UpdatePoints();
    }

    /// <summary>Everything the phone shows of the map. Called whenever a part of it changed; the phone counts down by itself.</summary>
    private void ShareMap()
    {
        var settling = double.IsNaN(_activeStart);
        _probe.SetMap(new ProbeMap
        {
            LayoutId = _layout.Id,
            Positions = [.. Positions.Select(p => new ProbePosition(p.Position.Id, p.Name.Length <= 80 ? p.Name : p.Name[..80]) { X = p.Position.X, Y = p.Position.Y, IsMeasured = p.IsMeasured })],
            WantedPositionId = Positions.FirstOrDefault(p => !p.IsMeasured && p != _active)?.Position.Id,
            Measurement = _active is not null ? settling ? ProbeMeasurementState.Settling : ProbeMeasurementState.Measuring
                : IsActive && CanMeasure() ? ProbeMeasurementState.Ready : ProbeMeasurementState.Unavailable,
            MeasuredPositionId = _active?.Position.Id,
            PhaseSeconds = _active is null ? 0 : settling ? SettleSeconds : MeasureSeconds,
        });
    }

    /// <summary>"Measure here" or "Cancel" in the NoiseTrace app on the phone.</summary>
    private void OnPhoneMeasurement(ProbeMeasurementRequest request)
    {
        if (!request.Start) CancelMeasure();
        else if (IsActive && CanMeasure() && Positions.FirstOrDefault(p => p.Position.Id == request.PositionId) is { } item) Measure(item);
        ShareMap(); // also when nothing came of it, so that the phone shows the truth
    }

    protected override void OnActivated(object? parameter) => ShareMap();
    protected override void OnDeactivated() => ShareMap();

    /// <summary>On the browser page the user tapped "I am at ...": measure there right away. The app has a button of its own for that.</summary>
    private void OnPhonePosition(ProbePositionAnnouncement announcement)
    {
        if (!announcement.StartsMeasurement || !IsActive || IsMeasuring || Positions.FirstOrDefault(p => p.Position.Id == announcement.PositionId) is not { } item) return;
        if (CanMeasure()) Measure(item);
    }

    protected override void OnLanguageChanged()
    {
        foreach (var p in Positions) p.RefreshTexts();
        BuildTargets();
        Evaluate();
        ShareMap();
        base.OnLanguageChanged();
    }
}
