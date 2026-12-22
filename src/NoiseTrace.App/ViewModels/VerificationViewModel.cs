using System.Globalization;
using Avalonia.Media;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using NoiseTrace.App.Controls;
using NoiseTrace.App.Localization;
using NoiseTrace.App.Services;
using NoiseTrace.Core;
using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Settings;
using NoiseTrace.Verification;

namespace NoiseTrace.App.ViewModels;

public enum VerificationStage { Home, Options, Running, Result, Export }

/// <summary>What will be checked, one line per area.</summary>
public sealed record PlanGroup(Geometry? Icon, string Title, string Checks);

public sealed record PromptAnswer(string Id, string Text);

/// <summary>
/// The hardware validation centre: this PC at a glance, the options of a run, the run itself and its result. The run belongs to
/// <see cref="VerificationService"/>, so it goes on when the user opens another page.
/// </summary>
public sealed partial class VerificationViewModel : PageViewModel
{
    private readonly VerificationService _service;
    private readonly IVerificationStore _store;
    private readonly AppVerificationHost _host;
    private readonly RecordingService _recording;
    private readonly DemoViewModel _demo;
    private readonly ISettingsStore _settings;
    private readonly IDialogService _dialogs;
    private readonly INavigationService _navigation;
    private readonly ILogger _log;

    public VerificationViewModel(VerificationService service, IVerificationStore store, AppVerificationHost host, MonitorService monitor, RecordingService recording, DemoViewModel demo,
        ProbeViewModel probe, ISettingsStore settings, IDialogService dialogs, INavigationService navigation, VerificationExportViewModel export, ILogger<VerificationViewModel> log)
    {
        _service = service;
        _store = store;
        _host = host;
        _recording = recording;
        _demo = demo;
        _settings = settings;
        _dialogs = dialogs;
        _navigation = navigation;
        _log = log;
        Monitor = monitor;
        Probe = probe;
        Export = export;
        Suspicions = new([NoiseSuspicion.GpuWhine, NoiseSuspicion.PowerSupply, NoiseSuspicion.Fan, NoiseSuspicion.Pump, NoiseSuspicion.HardDisk, NoiseSuspicion.Charger, NoiseSuspicion.NormalPc, NoiseSuspicion.Unknown, NoiseSuspicion.Custom],
            s => Loc.T($"verify.suspicion.{s}"), VerificationLook.Icon, () => OnPropertyChanged(nameof(IsCustomSuspicion)));
        _countdown = new DispatcherTimer(TimeSpan.FromMilliseconds(200), DispatcherPriority.Background, (_, _) => OnPropertyChanged(nameof(Countdown)));
        _countdown.Stop();

        service.PropertyChanged += (_, e) => OnServiceChanged(e.PropertyName);
        service.Finished += OnFinished;
        store.Changed += () => Dispatcher.UIThread.Post(() => { if (!_service.IsRunning) _ = LoadAsync(); });
        recording.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(RecordingService.IsRecording)) RefreshStart(); };
        probe.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(ProbeViewModel.Status)) return;
            Describe();
            OnPropertyChanged(nameof(ShowsPhone));
        };
        monitor.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(MonitorService.Devices) or nameof(MonitorService.IsHardwareReady) or nameof(MonitorService.IsSimulated)) Describe();
            if (e.PropertyName is nameof(MonitorService.Devices)) OnPropertyChanged(nameof(Microphone));
        };
        demo.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(DemoViewModel.IsOn)) OnDemoChanged(); };
        Describe();
    }

    public MonitorService Monitor { get; }
    public ProbeViewModel Probe { get; }
    public VerificationExportViewModel Export { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsHome), nameof(IsOptions), nameof(IsRunningStage), nameof(IsResult), nameof(IsExport), nameof(HasHeader), nameof(HeaderText), nameof(BackText), nameof(ShowsPhone))]
    public partial VerificationStage Stage { get; private set; }
    public bool IsHome => Stage == VerificationStage.Home;
    public bool IsOptions => Stage == VerificationStage.Options;
    public bool IsRunningStage => Stage == VerificationStage.Running;
    public bool IsResult => Stage == VerificationStage.Result;
    public bool IsExport => Stage == VerificationStage.Export;
    /// <summary>Where am I, and the way back.</summary>
    public bool HasHeader => Stage is VerificationStage.Options or VerificationStage.Result or VerificationStage.Export;
    public string HeaderText => Stage switch
    {
        VerificationStage.Options => VerificationLook.Text(Mode),
        VerificationStage.Export => Loc.T("verifyview.export"),
        _ => Result is { } r ? $"{VerificationLook.Text(r.Run.Mode)}  ·  {RunItem.Time(r.Run)}" : "",
    };
    public string BackText => Loc.T(Stage == VerificationStage.Export ? "verifyview.back.result" : "verifyview.back");
    public bool IsSimulated => _demo.IsOn;

    protected override void OnActivated(object? parameter)
    {
        if (_service.IsRunning) Stage = VerificationStage.Running;
        else if (parameter is VerificationStage.Home) Stage = VerificationStage.Home;
        else if (parameter is VerificationMode mode) Open(mode);
        Describe();
        _ = LoadAsync();
    }

    protected override void OnDeactivated() => Result?.CommitNotes();

    protected override void OnLanguageChanged()
    {
        Suspicions.RefreshTexts();
        foreach (var check in Choices.SelectMany(g => g.Checks)) check.Refresh();
        Choices = [.. Choices]; // the headings are read again
        Feedback?.RefreshTexts();
        PromptDiagnosis = Asked?.Diagnosis is { } d ? new DiagnosisItem(d) : null;
        Result?.RefreshTexts();
        Export.RefreshTexts();
        if (_speaker is not null) _ = LookForSpeakersAsync(); // the simulated ones have a translated name
        (_shownRows, Done) = (-1, []);
        RefreshRows();
        RefreshPlan();
        Describe();
        ShowRuns();
        base.OnLanguageChanged();
    }

    [RelayCommand]
    private void Back()
    {
        Result?.CommitNotes();
        Stage = Stage == VerificationStage.Export ? VerificationStage.Result : VerificationStage.Home;
    }

    // ------------------------------------------------------------------ start page

    [ObservableProperty] public partial IReadOnlyList<DetailLine> Facts { get; private set; } = [];
    [ObservableProperty] public partial IReadOnlyList<SetupItem> Setup { get; private set; } = [];
    [ObservableProperty] public partial IReadOnlyList<ModeItem> Modes { get; private set; } = [];
    public string QuickDuration => VerificationLook.Duration(Seconds(new VerificationRequest { Mode = VerificationMode.Quick }));

    /// <summary>Why nothing can be started at the moment.</summary>
    public string? StartObstacle => _recording.IsRecording ? Loc.T("verifyview.recording") : _service.Runner.Checks.Count == 0 ? Loc.T("verifyview.nothing") : null;
    public bool HasStartObstacle => StartObstacle is not null;

    private IReadOnlyList<CheckInfo> Plan(VerificationRequest request) => _service.Runner.Checks.Count == 0 ? [] : _service.Runner.Plan(request);
    private double Seconds(VerificationRequest request) => Plan(request).Sum(c => c.ExpectedSeconds);

    /// <summary>What this PC has, in the words of the start page.</summary>
    private void Describe()
    {
        var machine = Monitor.Hardware.Machine;
        string Known(string? value) => !Monitor.IsHardwareReady ? Loc.T("verifyview.pc.searching") : string.IsNullOrWhiteSpace(value) ? Loc.T("verifyview.pc.unknown") : value;
        // The parts of the simulated PC keep the names they were created with; these follow the language.
        var (cpu, gpu, memory, windows) = IsSimulated
            ? (Loc.T("simulation.hardware.cpu"), Loc.T("simulation.hardware.gpu"), Loc.T("simulation.hardware.memory"), Loc.T("simulation.hardware.system"))
            : (Known(machine.CpuName), Known(string.Join(Loc.T("common.listSeparator"), machine.GpuNames)), Known(machine.TotalMemoryMegabytes is { } mb and > 0 ? $"{Math.Round(mb / 1024.0)} GB" : null), Known(machine.OsDescription));
        Facts = [new(Loc.T("overview.cpu"), cpu), new(Loc.T("overview.gpu"), gpu), new(Loc.T("verifyview.pc.memory"), memory), new("Windows", windows)];
        Setup = [DescribeMicrophone(), DescribePhone(), DescribeSensors()];
        Modes =
        [
            .. new[] { VerificationMode.Full, VerificationMode.Noise, VerificationMode.SoundChain, VerificationMode.Phone, VerificationMode.Custom }.Select(m =>
            {
                var seconds = m == VerificationMode.Custom ? 0 : Seconds(new VerificationRequest { Mode = m, WithPhone = m == VerificationMode.Phone, WithTestSounds = m == VerificationMode.SoundChain });
                return new ModeItem(m, VerificationLook.Text(m), Loc.T($"verifyview.mode.{m}"), seconds > 0 ? VerificationLook.Duration(seconds) : "", VerificationLook.Icon(m),
                    m == VerificationMode.Phone && IsSimulated ? Loc.T("verifyview.phone.demo") : null);
            }),
        ];
        OnPropertyChanged(nameof(QuickDuration));
    }

    private SetupItem DescribeMicrophone()
    {
        SetupItem Item(string state, string hint, StatusKind kind, string mark, string? action = null, System.Windows.Input.ICommand? command = null) =>
            new(Loc.T("live.microphone"), state, hint, VerificationLook.Icon("Icon.mic"), kind, VerificationLook.Icon(mark), action, command);
        if (IsSimulated) return Item(Loc.T("verifyview.setup.simulated"), Loc.T("simulation.hardware.microphone"), StatusKind.Violet, "Icon.circle-check");
        if (_host.AudioDevices.MicrophoneAccessAllowed == Tristate.No)
            return Item(Loc.T("verifyview.mic.denied"), Loc.T("verifyview.mic.denied.hint"), StatusKind.Attention, "Icon.lock", Loc.T("live.openPrivacy"), Monitor.OpenPrivacySettingsCommand);
        var active = Monitor.Devices.Where(d => d.IsActive).ToList();
        if (active.Count == 0) return Item(Loc.T("verifyview.mic.none"), Loc.T("verifyview.mic.none.hint"), StatusKind.Attention, "Icon.unplug", Loc.T("live.openSound"), Monitor.OpenSoundSettingsCommand);
        var used = active.FirstOrDefault(d => d.Id == _settings.Current.AudioDeviceId) ?? active.FirstOrDefault(d => d.IsDefault) ?? active[0];
        return Item(Loc.T("verifyview.mic.connected"), used.Name, StatusKind.Accent, "Icon.circle-check");
    }

    private SetupItem DescribePhone()
    {
        var connected = Probe.IsPhoneConnected && !IsSimulated;
        return new(Loc.T("verify.group.Phone"), Loc.T(connected ? "verifyview.phone.connected" : "verifyview.phone.none"),
            IsSimulated ? Loc.T("verifyview.phone.demo") : connected ? Probe.StateText : Loc.T("verifyview.phone.none.hint"), VerificationLook.Icon("Icon.smartphone"),
            connected ? StatusKind.Accent : StatusKind.Neutral, VerificationLook.Icon(connected ? "Icon.circle-check" : "Icon.circle-dashed"),
            connected || IsSimulated ? null : Loc.T("verifyview.phone.connect"), OpenPhoneCommand);
    }

    private SetupItem DescribeSensors()
    {
        var (found, missing) = (Monitor.Hardware.Sensors.Count, Monitor.Hardware.Unavailable.Select(u => u.Role).Distinct().Count());
        var (state, kind, mark) = !Monitor.IsHardwareReady ? (Loc.T("verifyview.pc.searching"), StatusKind.Neutral, "Icon.circle-dashed")
            : found == 0 ? (Loc.T("verifyview.sensors.none"), StatusKind.Attention, "Icon.circle-slash")
            : (Loc.T("verifyview.sensors.found", found), IsSimulated ? StatusKind.Violet : StatusKind.Accent, "Icon.circle-check");
        var hint = found == 0 && Monitor.IsHardwareReady ? Loc.T("verifyview.sensors.none.hint") : missing > 0 ? Loc.T("verifyview.sensors.missing", missing) : Loc.T("verifyview.sensors.hint");
        return new(Loc.T("verify.group.Sensors"), state, hint, VerificationLook.Icon("Icon.thermometer"), kind, VerificationLook.Icon(mark), Loc.T("verifyview.sensors.show"), OpenSensorsCommand);
    }

    [RelayCommand] private void OpenPhone() => _navigation.Navigate(PageId.Devices, 1);
    [RelayCommand] private void OpenSensors() => _navigation.Navigate(PageId.Devices, 0);

    private bool CanStart() => !HasStartObstacle && !_service.IsRunning;

    [RelayCommand(CanExecute = nameof(CanStart))]
    private Task QuickAsync() => RunAsync(new VerificationRequest { Mode = VerificationMode.Quick, MicrophoneId = Available(_settings.Current.AudioDeviceId) });

    /// <summary>A remembered microphone that is not connected now is replaced by the default one, as when listening.</summary>
    private string? Available(string? id) => !IsSimulated && Monitor.Devices.Any(d => d.IsActive && d.Id == id) ? id : null;

    private void RefreshStart()
    {
        foreach (var command in new IRelayCommand[] { QuickCommand, StartCommand, AgainCommand }) command.NotifyCanExecuteChanged();
        foreach (var name in new[] { nameof(StartObstacle), nameof(HasStartObstacle), nameof(StartReason) }) OnPropertyChanged(name);
    }

    private void OnDemoChanged()
    {
        // Prepared for the other PC. A finished result stays open: it says itself where it comes from.
        if (IsOptions) Stage = VerificationStage.Home;
        OnPropertyChanged(nameof(IsSimulated));
        foreach (var check in Choices.SelectMany(g => g.Checks)) check.Refresh();
        Describe();
    }

    // ------------------------------------------------------------------ runs so far

    private const int EarlierShown = 5;
    private IReadOnlyList<VerificationRun> _runs = [];
    private int _damaged;
    private int _loading;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasLatest))] public partial RunItem? Latest { get; private set; }
    public bool HasLatest => Latest is not null;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasEarlier))] public partial IReadOnlyList<RunItem> Earlier { get; private set; } = [];
    public bool HasEarlier => Earlier.Count > 0;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanShowAll))] public partial bool ShowsAll { get; private set; }
    public bool CanShowAll => !ShowsAll && _runs.Count > EarlierShown + 1;
    public string DamagedText => Loc.T("verifyview.history.damaged", _damaged);
    public bool HasDamaged => _damaged > 0;

    private async Task LoadAsync()
    {
        var version = ++_loading;
        try
        {
            var (runs, damaged) = await Task.Run(() => (_store.List(), _store.Damaged));
            if (version != _loading || _service.IsRunning) return; // a running one is stored after every check, but it is no result yet
            (_runs, _damaged) = (runs, damaged);
            ShowRuns();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            _log.LogWarning(e, "The runs of the validation centre could not be read");
        }
    }

    private void ShowRuns()
    {
        Latest = _runs.Count > 0 ? new RunItem(_runs[0]) : null;
        Earlier = [.. _runs.Skip(1).Take(ShowsAll ? int.MaxValue : EarlierShown).Select(r => new RunItem(r))];
        foreach (var name in new[] { nameof(CanShowAll), nameof(DamagedText), nameof(HasDamaged) }) OnPropertyChanged(name);
    }

    [RelayCommand]
    private void ShowAll()
    {
        ShowsAll = true;
        ShowRuns();
    }

    [RelayCommand] private void OpenRun(RunItem item) => Show(item.Run);

    // ------------------------------------------------------------------ options

    [ObservableProperty, NotifyPropertyChangedFor(nameof(HeaderText), nameof(IsFull), nameof(IsNoise), nameof(IsSoundChain), nameof(IsPhoneMode), nameof(IsCustom), nameof(Introduction))]
    public partial VerificationMode Mode { get; private set; } = VerificationMode.Full;
    public bool IsFull => Mode == VerificationMode.Full;
    public bool IsNoise => Mode == VerificationMode.Noise;
    public bool IsSoundChain => Mode == VerificationMode.SoundChain;
    public bool IsPhoneMode => Mode == VerificationMode.Phone;
    public bool IsCustom => Mode == VerificationMode.Custom;
    public string Introduction => Loc.T($"verifyview.intro.{Mode}");

    public IReadOnlyList<Choice> Lengths { get; } = [.. new[] { 2, 5, 10, 15 }.Select(m => new Choice(60.0 * m, () => Loc.T("verifyview.minutes", m)))];
    [ObservableProperty] public partial Choice? Length { get; set; }
    partial void OnLengthChanged(Choice? value) => RefreshPlan();
    /// <summary>Whether the length plays a part in what is going to be checked.</summary>
    [ObservableProperty] public partial bool HasLength { get; private set; }

    private string? _microphoneId;
    public Choice? Microphone
    {
        get => Monitor.DeviceChoices.Count == 0 ? null : Choice.Of(Monitor.DeviceChoices, _microphoneId);
        set
        {
            // The list is rebuilt when devices change; a null selection during that moment is not a user choice.
            if (value is null || Equals(value.Value, _microphoneId)) return;
            _microphoneId = value.Value as string;
            OnPropertyChanged();
        }
    }

    [ObservableProperty] public partial bool WithPhone { get; set; }
    partial void OnWithPhoneChanged(bool value) => RefreshPlan();
    [ObservableProperty] public partial bool WithTestSounds { get; set; }
    partial void OnWithTestSoundsChanged(bool value) => RefreshPlan();
    public PickList<NoiseSuspicion> Suspicions { get; }
    public bool IsCustomSuspicion => Suspicions.Value == NoiseSuspicion.Custom;
    [ObservableProperty] public partial string CustomSuspicion { get; set; } = "";
    [ObservableProperty] public partial int Rounds { get; set; } = 2;
    partial void OnRoundsChanged(int value) => RefreshPlan();
    /// <summary>Off every time: nobody keeps sound because of a choice made last week.</summary>
    [ObservableProperty] public partial bool KeepAudio { get; set; }

    [ObservableProperty] public partial IReadOnlyList<CheckChoiceGroup> Choices { get; private set; } = [];
    [ObservableProperty] public partial IReadOnlyList<PlanGroup> PlanGroups { get; private set; } = [];
    private (int Count, double Seconds) _plan;
    private string NoPlan => Loc.T(IsCustom ? "verifyview.plan.none" : "verifyview.nothing");
    public string PlanText => _plan.Count == 0 ? NoPlan : Loc.T("verifyview.plan", _plan.Count, VerificationLook.Duration(_plan.Seconds));
    public bool HasPlan => _plan.Count > 0;

    [RelayCommand] private void OpenMode(ModeItem item) { if (item.IsAvailable) Open(item.Mode); }

    /// <param name="mode">What is to be prepared.</param>
    /// <param name="again">A run whose choices are taken over.</param>
    private void Open(VerificationMode mode, VerificationRun? again = null)
    {
        Mode = mode;
        Length ??= Lengths.First(l => Equals(l.Value, new VerificationRequest { Mode = mode }.ContinuousSeconds));
        _microphoneId = _settings.Current.AudioDeviceId;
        KeepAudio = false;
        if (mode == VerificationMode.Noise)
        {
            Suspicions.Value = again?.Noise?.Suspicion ?? Suspicions.Value ?? NoiseSuspicion.Unknown;
            if (again?.Noise is { CustomText.Length: > 0 } noise) CustomSuspicion = noise.CustomText;
        }
        if (mode == VerificationMode.Custom)
        {
            var before = (again?.Checks.Select(c => c.Id) ?? Choices.SelectMany(g => g.Checks).Where(c => c.IsChosen).Select(c => c.Info.Id)).ToHashSet();
            // A noise test is a sequence of its own and only makes sense as a whole.
            Choices = [.. _service.Runner.Checks.Where(c => c.Group != CheckGroup.Noise).GroupBy(c => c.Group).Select(g => new CheckChoiceGroup(g.Key, VerificationLook.Icon(g.Key),
                [.. g.Select(c => new CheckChoice(c, Obstacle, RefreshPlan) { IsChosen = before.Contains(c.Id) && Obstacle(c) is null })]))];
        }
        Stage = VerificationStage.Options;
        OnPropertyChanged(nameof(Microphone));
        RefreshPlan();
        _ = LookForSpeakersAsync();
    }

    private string? Obstacle(CheckInfo check) => IsSimulated && check.Needs.HasFlag(CheckNeeds.Phone) ? Loc.T("verifyview.phone.demo") : null;

    [RelayCommand] private void ChooseAll() { foreach (var check in Choices.SelectMany(g => g.Checks)) check.IsChosen = check.IsAvailable; }
    [RelayCommand] private void ChooseNone() { foreach (var check in Choices.SelectMany(g => g.Checks)) check.IsChosen = false; }

    private VerificationRequest BuildRequest()
    {
        var chosen = Choices.SelectMany(g => g.Checks).Where(c => c.IsChosen).Select(c => c.Info).ToList();
        return new VerificationRequest
        {
            Mode = Mode,
            CheckIds = IsCustom ? [.. chosen.Select(c => c.Id)] : [],
            ContinuousSeconds = Length?.Value is double seconds ? seconds : new VerificationRequest { Mode = Mode }.ContinuousSeconds,
            MicrophoneId = Available(_microphoneId),
            // Choosing such a check, or this kind of validation, is the agreement.
            WithPhone = !IsSimulated && (IsPhoneMode || IsFull && WithPhone || IsCustom && chosen.Exists(c => c.Needs.HasFlag(CheckNeeds.Phone))),
            WithTestSounds = IsSoundChain || IsFull && WithTestSounds || IsCustom && chosen.Exists(c => c.Needs.HasFlag(CheckNeeds.Speaker)),
            Suspicion = IsNoise ? Suspicions.Value ?? NoiseSuspicion.Unknown : NoiseSuspicion.Unknown,
            CustomSuspicion = IsNoise && IsCustomSuspicion ? CustomSuspicion.Trim() : "",
            Rounds = Rounds,
            KeepAudio = IsNoise && KeepAudio,
        };
    }

    private void RefreshPlan()
    {
        if (!IsOptions) return;
        var request = BuildRequest();
        // What the user has not agreed to stays in the plan without taking any time, and is reported as not run.
        var plan = IsCustom && request.CheckIds.Count == 0 ? [] : Plan(request).Where(c => c.ExpectedSeconds > 0).ToList();
        _plan = (plan.Count, plan.Sum(c => c.ExpectedSeconds));
        HasLength = plan.Count > 0 && Seconds(request with { ContinuousSeconds = request.ContinuousSeconds + 60 }) > _plan.Seconds;
        PlanGroups = [.. plan.GroupBy(c => c.Group).Select(g => new PlanGroup(VerificationLook.Icon(g.Key), Loc.T($"verify.group.{g.Key}"), string.Join(Loc.T("common.listSeparator"), g.Select(c => Loc.Current.Resolve(c.Title)))))];
        OnPropertyChanged(nameof(PlanText));
        OnPropertyChanged(nameof(HasPlan));
        RefreshStart();
    }

    /// <summary>Why this selection cannot be started.</summary>
    public string? StartReason => StartObstacle ?? (_plan.Count == 0 ? NoPlan : IsSoundChain && IsSpeakerMissing ? Loc.T("verifyview.speaker.none") : null);
    private bool CanStartOptions() => !_service.IsRunning && StartReason is null;

    [RelayCommand(CanExecute = nameof(CanStartOptions))]
    private Task StartAsync() => RunAsync(BuildRequest());

    // ------------------------------------------------------------------ loudspeakers

    private SpeakerInfo? _speaker;
    [ObservableProperty] public partial bool IsSpeakerMissing { get; private set; }
    public string SpeakerName => _speaker?.Name ?? "";
    public bool HasSpeaker => _speaker is not null;
    public bool IsHeadphones => _speaker?.IsHeadphones == Tristate.Yes;
    public bool IsMuted => _speaker is { Muted: true } or { Volume: 0 };

    private async Task LookForSpeakersAsync()
    {
        try { _speaker = _host.Speaker is { } output ? await Task.Run(output.GetDefault) : null; }
        catch (Exception e)
        {
            _log.LogWarning(e, "The loudspeakers could not be determined");
            _speaker = null;
        }
        IsSpeakerMissing = _speaker is null;
        foreach (var name in new[] { nameof(SpeakerName), nameof(HasSpeaker), nameof(IsHeadphones), nameof(IsMuted) }) OnPropertyChanged(name);
        RefreshStart();
    }

    // ------------------------------------------------------------------ running

    private long _startedAt;
    private int _shownRows = -1;
    private readonly DispatcherTimer _countdown;

    private async Task RunAsync(VerificationRequest request)
    {
        var before = Stage;
        (_startedAt, _shownRows, Done, Upcoming) = (Environment.TickCount64, -1, [], []);
        Stage = VerificationStage.Running;
        await _service.StartAsync(request);
        if (Stage == VerificationStage.Running) Stage = before; // refused or broken; the user knows why
    }

    private VerificationProgress? Progress => _service.Progress;
    public string RunTitle => _service.Request is { } r ? VerificationLook.Text(r.Mode) : "";
    public double Percent => 100 * Math.Clamp(Progress?.Fraction ?? 0, 0, 1);
    public string StepText => Progress is not { } p ? "" : Loc.T("verifyview.run.step", Math.Min(p.Finished.Count + 1, p.Plan.Count), p.Plan.Count);
    public string LeftText => Progress is not { } p || _service.WantsPause || _service.IsStopping ? "" : VerificationLook.TimeLeft(p.SecondsLeft);
    public Geometry? CurrentIcon => _service.IsStopping ? VerificationLook.Icon("Icon.stop") : _service.IsPaused ? VerificationLook.Icon("Icon.pause") : VerificationLook.Icon(Progress?.Current?.Group ?? CheckGroup.System);
    public string CurrentTitle => _service.IsStopping ? Loc.T("verifyview.run.stopping") : _service.IsPaused ? Loc.T("verifyview.run.paused")
        : Progress?.Current is { } c ? Loc.Current.Resolve(c.Title) : Loc.T("verifyview.run.starting");
    public string CurrentText => _service.IsStopping ? Loc.T("verifyview.run.stopping.text") : _service.IsPaused ? Loc.T("verifyview.run.paused.text")
        : Progress?.Activity is { IsEmpty: false } a ? Loc.Current.Resolve(a) : Progress?.Current is { } c ? Loc.Current.Resolve(c.Description) : "";
    /// <summary>What has been found out so far, the latest first.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasDone))] public partial IReadOnlyList<CheckRow> Done { get; private set; } = [];
    public bool HasDone => Done.Count > 0;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasUpcoming), nameof(UpcomingText))] public partial IReadOnlyList<string> Upcoming { get; private set; } = [];
    public bool HasUpcoming => Upcoming.Count > 0;
    public string UpcomingText => Loc.T("verifyview.run.upcoming", Upcoming.Count);

    /// <summary>The microphone is open, with the level it hears.</summary>
    public bool IsMicrophoneOpen => _service.IsMicrophoneOpen;
    public bool IsMicrophoneClosed => !IsMicrophoneOpen;
    public double Level => Progress?.LevelDb ?? double.NaN;
    public string LevelText => IsMicrophoneOpen ? $"{Math.Max(Level, Db.Floor).ToString("0", CultureInfo.CurrentCulture)} dBFS" : "";
    /// <summary>Of the whole processor, as other programs show it. The measurement is per core and could say 160 %, which only looks alarming.</summary>
    public string CpuText => Progress?.Performance is { } p && double.IsFinite(p.CpuPercent) ? $"{(p.CpuPercent / Environment.ProcessorCount).ToString("0", CultureInfo.CurrentCulture)} %" : "—";
    public string MemoryText => Progress?.Performance is { } p && double.IsFinite(p.MemoryMegabytes) ? $"{p.MemoryMegabytes.ToString("0", CultureInfo.CurrentCulture)} MB" : "—";

    public bool WantsPause => _service.WantsPause;
    public bool CanStop => !_service.IsStopping;
    public string PauseText => Loc.T(WantsPause ? "verifyview.run.continue" : "verifyview.run.pause");
    /// <summary>Between the click and the moment in which the measurement is finished.</summary>
    public bool IsPausing => WantsPause && !_service.IsPaused && !_service.IsStopping;
    /// <summary>The loudspeakers may be playing: whoever wants silence wants it now.</summary>
    private bool IsPlaying => Progress?.Current?.Needs.HasFlag(CheckNeeds.Speaker) == true;
    public string CancelText => Loc.T(IsPlaying ? "verifyview.run.silence" : "verifyview.run.cancel");
    /// <summary>The QR code and the four digits, while a check waits for a phone.</summary>
    public bool ShowsPhone => IsRunningStage && !IsSimulated && Progress?.Current?.Needs.HasFlag(CheckNeeds.Phone) == true && !Probe.IsPhoneConnected;

    private bool _phoneIsOurs;

    /// <summary>
    /// A check asks for the phone: the user has agreed to that, so the code appears without another click, and the connection is switched off
    /// again after the run. One that was on before stays as it is.
    /// </summary>
    private void PreparePhone()
    {
        if (!ShowsPhone || !HasPrompt || !Probe.IsOff || Probe.IsStarting || _phoneIsOurs) return;
        _phoneIsOurs = true;
        Probe.SwitchOnCommand.Execute(null);
    }

    private void ReleasePhone()
    {
        if (!_phoneIsOurs) return;
        _phoneIsOurs = false;
        if (Probe.IsOn || Probe.IsStarting) Probe.SwitchOffCommand.Execute(null);
    }

    [RelayCommand] private void TogglePause() => (WantsPause ? _service.ResumeCommand : _service.PauseCommand).Execute(null);

    [RelayCommand]
    private async Task CancelAsync()
    {
        if (LosesWork() && !await _dialogs.ConfirmAsync(Loc.T("verifyview.cancel.title"), Loc.T(_service.Request?.Mode == VerificationMode.Noise ? "verifyview.cancel.noise" : "verifyview.cancel.text"),
                Loc.T("verifyview.cancel.confirm"), danger: true)) return;
        _service.Cancel();
    }

    /// <summary>A question only where something would have to be done again.</summary>
    private bool LosesWork() => !IsPlaying && !IsFeedback && _service.Request?.Mode switch
    {
        VerificationMode.Noise => Progress is { Fraction: > 0.02 },
        VerificationMode.Quick or VerificationMode.SoundChain => false,
        _ => Progress is { Finished.Count: > 0 } && Environment.TickCount64 - _startedAt > 60_000,
    };

    private static readonly string[] RunProperties =
    [
        nameof(RunTitle), nameof(Percent), nameof(StepText), nameof(LeftText), nameof(CurrentIcon), nameof(CurrentTitle), nameof(CurrentText), nameof(IsMicrophoneOpen), nameof(IsMicrophoneClosed), nameof(Level),
        nameof(LevelText), nameof(CpuText), nameof(MemoryText), nameof(WantsPause), nameof(CanStop), nameof(PauseText), nameof(IsPausing), nameof(CancelText), nameof(ShowsPhone),
    ];

    private void OnServiceChanged(string? name)
    {
        switch (name)
        {
            case nameof(VerificationService.Prompt):
                ShowPrompt();
                PreparePhone();
                break;
            case nameof(VerificationService.IsRunning):
                RefreshStart();
                if (!_service.IsRunning) ReleasePhone();
                break;
            case nameof(VerificationService.Progress):
                RefreshRows();
                PreparePhone(); // the question may have come before the news of the check that asks it
                break;
            case nameof(VerificationService.SignText) or nameof(VerificationService.NeedsUser) or nameof(VerificationService.IsPaused) or nameof(VerificationService.IsMicrophoneOpen):
                return; // follows from one of the others
        }
        foreach (var property in RunProperties) OnPropertyChanged(property);
    }

    /// <summary>The lists change only when a check begins or ends; the rest changes several times per second.</summary>
    private void RefreshRows()
    {
        if (Progress is not { } p) return;
        var state = 2 * p.Finished.Count + (p.Current is null ? 0 : 1);
        if (state == _shownRows) return;
        _shownRows = state;
        if (Done.Count != p.Finished.Count) Done = [.. p.Finished.Reverse().Select(r => new CheckRow(r))];
        var known = p.Finished.Select(r => r.Id).Append(p.Current?.Id).ToHashSet();
        Upcoming = [.. p.Plan.Where(c => !known.Contains(c.Id)).Select(c => Loc.Current.Resolve(c.Title))];
    }

    // ------------------------------------------------------------------ what the user has to do

    private VerificationPrompt? Asked => _service.Prompt?.Prompt;
    public bool HasPrompt => Asked is not null;
    public bool HasNoPrompt => !HasPrompt;
    public string PromptTitle => Asked is { } p ? Loc.Current.Resolve(p.Title) : "";
    public string PromptText => Asked is { } p ? Loc.Current.Resolve(p.Text) : "";
    public bool IsInstruction => Asked?.Kind == PromptKind.Instruction;
    public bool IsCountdown => Asked?.Kind == PromptKind.Countdown;
    public bool IsFeedback => Asked?.Kind == PromptKind.Feedback;
    public bool DetectsItself => Asked is { DetectsItself: true };
    public bool CanSkip => Asked is { CanSkip: true };
    public string SkipText => Loc.T(IsCountdown ? "verifyview.prompt.now" : IsFeedback ? "verifyview.prompt.later" : "verifyview.prompt.skip");
    public IReadOnlyList<PromptAnswer> Answers => Asked is { Kind: PromptKind.Choice } p ? [.. p.Options.Select(o => new PromptAnswer(o.Id, Loc.Current.Resolve(o.Text)))] : [];
    public string Countdown => _service.Prompt is { Prompt.Kind: PromptKind.Countdown } p
        ? Math.Max(0, Math.Ceiling(p.Prompt.Seconds - (DateTime.UtcNow - p.ShownUtc).TotalSeconds)).ToString("0", CultureInfo.CurrentCulture) : "";
    [ObservableProperty] public partial FeedbackViewModel? Feedback { get; private set; }
    [ObservableProperty] public partial DiagnosisItem? PromptDiagnosis { get; private set; }

    private static readonly string[] PromptProperties =
    [
        nameof(HasPrompt), nameof(HasNoPrompt), nameof(PromptTitle), nameof(PromptText), nameof(IsInstruction), nameof(IsCountdown), nameof(IsFeedback), nameof(DetectsItself), nameof(CanSkip), nameof(SkipText),
        nameof(Answers), nameof(Countdown),
    ];

    private void ShowPrompt()
    {
        Feedback = IsFeedback ? new FeedbackViewModel(Asked!.Diagnosis, null, f => Reply(new PromptReply { Feedback = f })) : null;
        PromptDiagnosis = IsFeedback && Asked!.Diagnosis is { } d ? new DiagnosisItem(d) : null;
        _countdown.IsEnabled = IsCountdown;
        foreach (var property in PromptProperties) OnPropertyChanged(property);
    }

    private void Reply(PromptReply reply) => _service.Prompt?.Reply(reply);
    [RelayCommand] private void Continue() => Reply(PromptReply.Continue);
    /// <summary>A countdown that is not needed ends early; every other step is left out.</summary>
    [RelayCommand] private void Skip() => Reply(IsCountdown ? PromptReply.Continue : PromptReply.Skip);
    [RelayCommand] private void Answer(PromptAnswer answer) => Reply(new PromptReply { OptionId = answer.Id });

    // ------------------------------------------------------------------ result

    [ObservableProperty, NotifyPropertyChangedFor(nameof(HeaderText))] public partial VerificationResultViewModel? Result { get; private set; }

    private void OnFinished(VerificationRun run)
    {
        _ = LoadAsync();
        // Ended before anything was found out: there is nothing to look at.
        if (run.Cancelled && run.Checks.All(c => c.Outcome == CheckOutcome.NotRun))
        {
            Stage = VerificationStage.Home;
            return;
        }
        Show(run);
        // Whoever has cancelled it knows.
        if (!IsActive && !run.Cancelled) _dialogs.Toast(Loc.T("verifyview.finished"), StatusKind.Accent, Loc.T("recording.showResult"), () => _navigation.Navigate(PageId.Verification));
    }

    private void Show(VerificationRun run)
    {
        Result = new VerificationResultViewModel(run, _host.Sessions, Save);
        Stage = VerificationStage.Result;
    }

    private bool Save(VerificationRun run)
    {
        try
        {
            _store.Save(run);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            _log.LogWarning(e, "A run of the validation centre could not be stored");
            _dialogs.Toast(Loc.T("verifyview.notSaved"), StatusKind.Critical);
            return false;
        }
    }

    [RelayCommand] private void OpenRecording() { if (Result?.SessionId is { } id) _navigation.Navigate(PageId.History, new OpenRecording(id, HistoryTab.Analysis)); }

    [RelayCommand(CanExecute = nameof(CanStart))]
    private Task AgainAsync()
    {
        if (Result is not { } result) return Task.CompletedTask;
        result.CommitNotes();
        if (result.Run.Mode == VerificationMode.Quick) return QuickAsync();
        if (result.Run.Mode == VerificationMode.Phone && IsSimulated) Stage = VerificationStage.Home; // the demo has no phone
        else Open(result.Run.Mode, result.Run);
        return Task.CompletedTask;
    }

    [RelayCommand]
    private async Task DeleteAsync()
    {
        if (Result is not { } result) return;
        if (!await _dialogs.ConfirmAsync(Loc.T("verifyview.delete.title"), Loc.T(result.CanOpenRecording ? "verifyview.delete.recording" : "verifyview.delete.text"), Loc.T("history.delete"), danger: true)) return;
        try
        {
            _store.Delete(result.Run.Id);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            await _dialogs.ShowErrorAsync(Loc.T("verifyview.delete.failed"), Loc.T("history.deleteFailed.hint"), e.Message);
            return;
        }
        Result = null;
        Stage = VerificationStage.Home;
        await LoadAsync();
    }

    [RelayCommand]
    private void OpenExport()
    {
        if (Result is not { } result) return;
        result.CommitNotes(); // what was typed last belongs into the package
        Export.Open(result.Run, result.HasAudio);
        Stage = VerificationStage.Export;
    }
}
