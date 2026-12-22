using System.Globalization;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NoiseTrace.App.Localization;
using NoiseTrace.App.Services;
using NoiseTrace.App.Views;
using NoiseTrace.Audio;
using NoiseTrace.Charts;
using NoiseTrace.Core;
using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Sessions;
using NoiseTrace.Core.Signal;
using NoiseTrace.Hardware;

namespace NoiseTrace.App.ViewModels;

/// <summary>One recorded session opened for viewing: synchronised charts, cursor, selection and playback.</summary>
public sealed partial class SessionViewModel : ObservableObject, IAsyncDisposable, IChartOrigin
{
    private readonly DispatcherTimer _playbackTimer;
    private readonly Func<string, ISoundPlayer> _openSound;
    private readonly IDialogService _dialogs;
    private ISoundPlayer? _player;

    /// <param name="data">The recording.</param>
    /// <param name="scale">Frequency axis of the charts.</param>
    /// <param name="colors">Colours of the spectrogram.</param>
    /// <param name="analysis">Keeps comparisons of two parts with the recording.</param>
    /// <param name="dialogs">For problems while doing so.</param>
    /// <param name="openSound">Opens the saved sound for playback.</param>
    /// <param name="showCharts">Brings the charts to the front, after something in them was highlighted.</param>
    public SessionViewModel(SessionData data, FrequencyScale scale, ColormapKind colors, AnalysisService analysis, IDialogService dialogs, Func<string, ISoundPlayer> openSound, Action showCharts)
    {
        _openSound = openSound;
        _dialogs = dialogs;
        Data = data;
        Analysis = data.Analysis;
        FrequencyScale = scale;
        ColorMapKind = colors;
        FullRange = new TimeRange(0, Math.Max(1, data.Manifest.DurationSeconds));
        _playbackTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(33), DispatcherPriority.Render, (_, _) =>
        {
            if (_player is { IsPlaying: true } p) PlaybackPosition = p.Position;
        });
        _playbackTimer.Stop();
        BuildCharts();
        Frequencies = new FrequenciesViewModel(this, row =>
        {
            HighlightedTrackIds = row.TrackIds;
            showCharts();
        });
        Parts = new PartsViewModel(this, analysis, dialogs);
    }

    public FrequenciesViewModel Frequencies { get; }
    public PartsViewModel Parts { get; }

    /// <summary>True for sound from a file: there is nothing to compare it with, so its source stays open.</summary>
    public bool IsSoundOnly => Manifest.IsSoundOnly;

    public SessionData Data { get; }
    public SessionManifest Manifest => Data.Manifest;
    public SpectrogramSeries? Spectrogram => Data.Spectrogram;
    /// <summary>The stored or freshly made analysis; its tone tracks are drawn into the spectrogram.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ToneTracks))] public partial AnalysisReport? Analysis { get; set; }
    public IReadOnlyList<ToneTrack>? ToneTracks => Analysis?.ToneTracks;
    [ObservableProperty] public partial IReadOnlyList<int>? HighlightedTrackIds { get; set; }
    public bool HasSpectrogram => Data.Spectrogram is { Columns: > 0 };
    public FrequencyScale FrequencyScale { get; }
    public ColormapKind ColorMapKind { get; }
    public double NyquistHz => Data.Features?.Config.NyquistHz ?? 24000;
    public TimeRange FullRange { get; }
    public TimeRange? FullRangeOrNull => FullRange;

    [ObservableProperty] public partial IReadOnlyList<TimelineTrack> Tracks { get; private set; } = [];
    [ObservableProperty] public partial IReadOnlyList<ChartMarker> Markers { get; private set; } = [];
    [ObservableProperty] public partial IReadOnlyList<ChartSegment> Segments { get; private set; } = [];

    [ObservableProperty] public partial double ViewStart { get; set; } = double.NaN;
    [ObservableProperty] public partial double ViewEnd { get; set; } = double.NaN;
    [ObservableProperty] public partial double CursorTime { get; set; } = double.NaN;
    [ObservableProperty] public partial double PlaybackPosition { get; private set; } = double.NaN;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(SelectionText), nameof(SelectionFigures))] public partial TimeRange? Selection { get; set; }

    public string? SelectionText => Selection is { Duration: > 0 } s
        ? Loc.T("session.selection", RecordingService.Format(s.Start), RecordingService.Format(s.End), s.Duration.ToString("0.0", CultureInfo.CurrentCulture))
        : null;

    public bool? ShowsSimulatedData => Manifest.Origin == DataOrigin.Simulated;

    private static readonly SensorRole[] FigureRoles =
        [SensorRole.GpuPower, SensorRole.CpuPower, SensorRole.GpuLoad, SensorRole.CpuLoad, SensorRole.GpuFanRpm, SensorRole.CpuFanRpm, SensorRole.CaseFanRpm, SensorRole.GpuTemperature];

    /// <summary>Averages of sound and hardware within the selected time.</summary>
    public IReadOnlyList<DetailLine> SelectionFigures
    {
        get
        {
            if (Selection is not { Duration: > 0 } range) return [];
            var lines = new List<DetailLine>();
            if (Data.Features is { Count: > 0 } f)
            {
                // Levels are averaged as energy, the way an ear would judge a longer stretch.
                var energies = f.RmsDb.Where((v, i) => float.IsFinite(v) && f.Time[i] >= range.Start && f.Time[i] <= range.End).Select(v => Math.Pow(10, v / 10)).ToList();
                if (energies.Count > 0) lines.Add(new DetailLine(Loc.T("live.level"), $"{10 * Math.Log10(energies.Average()):0.0} dBFS"));
            }
            var t = Data.Telemetry;
            foreach (var role in FigureRoles)
            {
                var sensor = t.Sensors.ToList().FindIndex(s => s.Role == role);
                if (sensor < 0 || lines.Count >= 6) continue;
                var values = t.Values[sensor].Where((v, i) => float.IsFinite(v) && t.Time[i] >= range.Start && t.Time[i] <= range.End).ToList();
                if (values.Count > 0) lines.Add(new DetailLine(Loc.Current.Resolve(HardwareText.Role(role)), $"{Readings.Format(t.Sensors[sensor].Kind, values.Average())} {t.Sensors[sensor].Unit}"));
            }
            return lines;
        }
    }

    public bool HasAudio => Data.AudioPath is not null;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(PlayText))] public partial bool IsPlaying { get; private set; }
    public string PlayText => Loc.T(IsPlaying ? "session.pause" : "session.play");

    /// <summary>Plays the selection if there is one, otherwise from the last position. Pauses when playing.</summary>
    [RelayCommand(CanExecute = nameof(HasAudio))]
    private async Task TogglePlayAsync()
    {
        if (_player is { IsPlaying: true } playing)
        {
            playing.Pause();
            IsPlaying = false;
            _playbackTimer.Stop();
            return;
        }
        try
        {
            _player ??= await Task.Run(() =>
            {
                var p = _openSound(Data.AudioPath!);
                p.Ended += () => Dispatcher.UIThread.Post(OnEnded);
                return p;
            });
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            await _dialogs.ShowErrorAsync(Loc.T("session.playFailed"), Loc.T("session.playFailed.hint"), e.Message);
            return;
        }
        if (Selection is { Duration: > 0 } range)
        {
            var inside = PlaybackPosition > range.Start && PlaybackPosition < range.End - 0.1;
            _player.Play(inside ? PlaybackPosition : range.Start, range.End);
        }
        else
        {
            // A click on a chart chooses the place, also before anything was played.
            _player.Play(PlaybackPosition < FullRange.End - 0.1 ? PlaybackPosition : null);
        }
        IsPlaying = true;
        _playbackTimer.Start();
    }

    /// <summary>Zooms to a finding and emphasises its tones.</summary>
    public void Show(Finding finding)
    {
        HighlightedTrackIds = finding.ToneTrackIds;
        if (finding is not { StartTime: { } start, DurationSeconds: { } length } || length >= 0.8 * FullRange.Duration) { (ViewStart, ViewEnd) = (double.NaN, double.NaN); return; }
        var margin = Math.Max(2, 0.15 * length);
        ViewStart = Math.Max(0, start - margin);
        ViewEnd = Math.Min(FullRange.End, start + length + margin);
    }

    public void SeekTo(double time)
    {
        PlaybackPosition = Math.Clamp(time, 0, FullRange.End);
        _player?.Seek(PlaybackPosition);
    }

    public void RefreshTexts()
    {
        BuildCharts();
        OnPropertyChanged(string.Empty);
        Frequencies.Refresh();
        Parts.RefreshTexts();
    }

    public async ValueTask DisposeAsync()
    {
        _playbackTimer.Stop();
        if (_player is { } p) await Task.Run(async () => await p.DisposeAsync());
        _player = null;
    }

    private void OnEnded()
    {
        IsPlaying = false;
        _playbackTimer.Stop();
        if (_player is { } p) PlaybackPosition = p.Position;
    }

    /// <summary>Smaller differences are hard to hear; the level curve should not blow them up.</summary>
    internal const double LevelSpanDb = 10;

    private void BuildCharts()
    {
        var tracks = new List<TimelineTrack>();
        if (Data.Features is { Count: > 0 } f)
            tracks.Add(new TimelineTrack(Loc.T("live.level"), "dBFS", [new TimelineSeries("", new ArrayTimeSeries(f.Time, f.RmsDb)) { Fill = true }]) { Weight = 1.3, MinimumSpan = LevelSpanDb });
        tracks.AddRange(SensorTracks(Data.Telemetry.Sensors, i => new ArrayTimeSeries(Data.Telemetry.Time, Data.Telemetry.Values[i])));
        Tracks = tracks;
        Markers = [.. Data.Events.Select(e => ChartMarker.FromEvent(e, string.IsNullOrWhiteSpace(e.Label) ? Loc.Term(e.Kind) : e.Label))];
        // Repeats of a situation share a colour.
        var conditions = Data.Segments.Select(s => s.Condition).Distinct().ToList();
        Segments = [.. Data.Segments.Select(s => new ChartSegment(s.Start, s.End, Loc.Current.Resolve(s.Label), conditions.IndexOf(s.Condition) % 4))];
    }

    /// <summary>
    /// Groups telemetry into a few tracks that share a unit: power, load, temperature, fan speed and so on. Sensors without
    /// any reading are left out.
    /// </summary>
    public static IEnumerable<TimelineTrack> SensorTracks(IReadOnlyList<SensorDescriptor> sensors, Func<int, ITimeSeriesSource> source)
    {
        (string Key, string Unit, double? Min, double? Max, SensorRole[] Roles)[] groups =
        [
            ("timeline.power", "W", 0, null, [SensorRole.GpuPower, SensorRole.CpuPower, SensorRole.SystemPower, SensorRole.BatteryRate]),
            ("timeline.load", "%", 0, 100, [SensorRole.GpuLoad, SensorRole.CpuLoad, SensorRole.DiskActivity, SensorRole.MemoryLoad]),
            ("timeline.fans", "RPM", 0, null, [SensorRole.GpuFanRpm, SensorRole.CpuFanRpm, SensorRole.CaseFanRpm, SensorRole.PumpRpm]),
            ("timeline.temperature", "°C", null, null, [SensorRole.GpuTemperature, SensorRole.CpuTemperature, SensorRole.GpuHotSpotTemperature]),
            ("timeline.clocks", "MHz", 0, null, [SensorRole.GpuCoreClock, SensorRole.GpuMemoryClock, SensorRole.CpuClock]),
            ("timeline.frameRate", "fps", 0, null, [SensorRole.FrameRate]),
            ("timeline.charger", "", 0, 1, [SensorRole.AcOnline]),
            ("timeline.playback", "%", 0, null, [SensorRole.PlaybackLevel]),
        ];
        foreach (var (key, unit, min, max, roles) in groups)
        {
            var series = new List<TimelineSeries>();
            for (var i = 0; i < sensors.Count && series.Count < 4; i++)
            {
                if (!roles.Contains(sensors[i].Role)) continue;
                if (sensors[i].Role == SensorRole.AcOnline && !sensors.Any(s => s.Role == SensorRole.BatteryLevel)) continue;
                series.Add(new TimelineSeries(Loc.Current.Resolve(HardwareText.Role(sensors[i].Role)), source(i)) { Decimals = unit == "W" ? 1 : 0, ColorIndex = series.Count + 1 });
            }
            if (series.Count > 0) yield return new TimelineTrack(Loc.T(key), unit, series) { Minimum = min, Maximum = max, MinimumSpan = unit == "°C" ? 10 : 0 };
        }
    }
}

/// <summary>A row of the session list.</summary>
public sealed class SessionItem(SessionManifest manifest)
{
    public SessionManifest Manifest { get; } = manifest;
    public Guid Id => Manifest.Id;
    public string Name => string.IsNullOrWhiteSpace(Manifest.Name) ? Loc.T("session.unnamed") : Manifest.Name;
    public string Detail => $"{Manifest.CreatedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)}  ·  {RecordingService.Format(Manifest.DurationSeconds)}";
    public string? Headline => Manifest.Headline is { IsEmpty: false } h ? Loc.Current.Resolve(h) : null;
    public bool HasHeadline => Headline is not null;
    public bool IsSimulated => Manifest.Origin == DataOrigin.Simulated;
    public bool IsImported => Manifest.Origin == DataOrigin.Imported;
    public bool IsRecovered => Manifest.State == SessionState.Recovered;
    public bool HasAudio => Manifest.HasAudio;
    /// <summary>What a screen reader says for the row.</summary>
    public override string ToString() => string.Join(", ", new[] { Name, Detail, Headline, IsSimulated ? Loc.T("session.simulated") : null }.OfType<string>());
}

public sealed record DetailLine(string Label, string Value);

/// <summary>Sound formats in words. They are kept as "48000 Hz / 32-bit float / 1 ch" or "WAV, 16-bit, 48000 Hz, 1 ch".</summary>
public static partial class FormatText
{
    public static string Of(string format) => Channels().Replace(Bits().Replace(format, m => Loc.T(m.Groups[2].Success ? "format.bitsFloat" : "format.bits", m.Groups[1].Value)),
        m => m.Groups[1].Value switch { "1" => Loc.T("format.mono"), "2" => Loc.T("format.stereo"), var n => Loc.T("format.channels", n) });

    [System.Text.RegularExpressions.GeneratedRegex(@"(\d+)-bit( float)?")] private static partial System.Text.RegularExpressions.Regex Bits();
    [System.Text.RegularExpressions.GeneratedRegex(@"(\d+) ch\b")] private static partial System.Text.RegularExpressions.Regex Channels();
}

/// <summary>Tabs of a recording. The order is that of the tab control.</summary>
public enum HistoryTab { Charts, Analysis, Frequencies, Parts }

/// <summary>Navigation parameter: opens a recording on a certain tab.</summary>
public sealed record OpenRecording(Guid Id, HistoryTab Tab);

public sealed partial class HistoryViewModel : PageViewModel
{
    private readonly ISessionStore _store;
    private readonly IDialogService _dialogs;
    private readonly FileDialogs _files;
    private readonly Core.Settings.ISettingsStore _settings;
    private IReadOnlyList<SessionManifest> _all = [];
    private int _loadVersion;

    private readonly AnalysisService _analysis;
    private readonly Func<string, ISoundPlayer> _openSound;
    public ExportViewModel Export { get; }

    public HistoryViewModel(ISessionStore store, IDialogService dialogs, FileDialogs files, Core.Settings.ISettingsStore settings, RecordingService recording,
        AnalysisService analysis, ExportViewModel export, Func<string, ISoundPlayer> openSound)
    {
        _analysis = analysis;
        _openSound = openSound;
        Export = export;
        // The panel exports what is on screen, including an analysis made a moment ago.
        export.Attach(() => Session is not { } s ? null : s.Analysis == s.Data.Analysis && EditedName == s.Manifest.Name && EditedNotes == s.Manifest.Notes ? s.Data : store.Load(s.Manifest.Id));

        _store = store;
        _dialogs = dialogs;
        _files = files;
        _settings = settings;
        store.LibraryChanged += () => Dispatcher.UIThread.Post(() => { if (IsActive) _ = RefreshAsync(); });
        recording.Finished += m => _pendingSelection = m.Id;
    }

    private Guid? _pendingSelection;
    private bool _replacingItems;
    private (string Name, string Notes) _savedEdits;

    [ObservableProperty] public partial IReadOnlyList<SessionItem> Items { get; private set; } = [];
    [ObservableProperty] public partial SessionItem? Selected { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsSoundOnly), nameof(IsSimulated), nameof(Frequencies), nameof(Parts))] public partial SessionViewModel? Session { get; private set; }
    public bool IsSoundOnly => Session?.IsSoundOnly == true;
    public bool IsSimulated => Session?.ShowsSimulatedData == true;
    public FrequenciesViewModel? Frequencies => Session?.Frequencies;
    public PartsViewModel? Parts => Session?.Parts;
    [ObservableProperty] public partial bool IsLoading { get; private set; }
    [ObservableProperty] public partial string Search { get; set; } = "";
    [ObservableProperty] public partial string EditedName { get; set; } = "";
    [ObservableProperty] public partial string EditedNotes { get; set; } = "";
    /// <summary>The recording came with notes, for example where the phone was. They are part of every report, so they are shown.</summary>
    [ObservableProperty] public partial bool HasNotes { get; private set; }
    [ObservableProperty] public partial IReadOnlyList<DetailLine> Details { get; private set; } = [];
    /// <summary>One of <see cref="HistoryTab"/>.</summary>
    [ObservableProperty] public partial int Tab { get; set; }
    /// <summary>Whoever opens the analysis wants to see one. Without this, a page would only offer a button to make it.</summary>
    partial void OnTabChanged(int value) => AnalyseIfWanted();

    private void AnalyseIfWanted()
    {
        if (Tab == (int)HistoryTab.Analysis && Session is { Analysis: null }) AnalyseCommand.Execute(null);
    }

    [ObservableProperty] public partial ReportViewModel? Report { get; private set; }
    [ObservableProperty] public partial bool IsAnalysing { get; private set; }
    public bool HasReport => Report is not null;
    public bool HasNoReport => Report is null && !IsAnalysing;
    partial void OnReportChanged(ReportViewModel? value) => RaiseReport();
    partial void OnIsAnalysingChanged(bool value) => RaiseReport();
    private void RaiseReport()
    {
        OnPropertyChanged(nameof(HasReport));
        OnPropertyChanged(nameof(HasNoReport));
    }

    [RelayCommand]
    private async Task AnalyseAsync()
    {
        if (Session is not { } session || IsAnalysing) return;
        IsAnalysing = true;
        try
        {
            var report = await _analysis.AnalyseAsync(session.Manifest.Id);
            if (Session == session) session.Analysis = report;
        }
        // Another recording was opened, or this one was deleted meanwhile: nobody waits for the result any more.
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or KeyNotFoundException && Session != session)
        {
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or KeyNotFoundException)
        {
            await _dialogs.ShowErrorAsync(Loc.T("diagnostics.failed"), Loc.T("history.loadFailed.hint"), e.Message);
        }
        finally
        {
            IsAnalysing = false;
        }
        if (Session != session) _ = Dispatcher.UIThread.InvokeAsync(AnalyseIfWanted); // the one on screen had to wait
    }

    private void BuildReport() => Report = Session?.Analysis is { } report ? new ReportViewModel(report, finding =>
    {
        Session?.Show(finding);
        Tab = (int)HistoryTab.Charts;
    }, Session.Manifest.Remarks) : null;

    public bool IsEmpty => _all.Count == 0;
    /// <summary>There are recordings, but the search finds none of them.</summary>
    public bool HasNoMatch => !IsEmpty && Items.Count == 0;
    public bool IsNotEmpty => !IsEmpty;
    public bool HasSession => Session is not null;

    protected override void OnActivated(object? parameter)
    {
        if (parameter is Guid id) _pendingSelection = id;
        if (parameter is OpenRecording open) (_pendingSelection, Tab) = (open.Id, (int)open.Tab);
        _ = RefreshAsync();
    }

    protected override void OnDeactivated()
    {
        if (Session is { IsPlaying: true } s) s.TogglePlayCommand.Execute(null);
        SaveEdits();
    }

    protected override void OnLanguageChanged()
    {
        base.OnLanguageChanged();
        ApplyFilter();
        Session?.RefreshTexts();
        BuildDetails();
        BuildReport();
    }

    public async Task RefreshAsync()
    {
        // A recording that is still being written belongs to the top bar; it appears here when it is finished.
        _all = [.. (await Task.Run(_store.List)).Where(m => m.State != SessionState.Recording)];
        ApplyFilter();
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(IsNotEmpty));
    }

    partial void OnSearchChanged(string value) => ApplyFilter();

    private void ApplyFilter()
    {
        var wanted = _pendingSelection ?? Selected?.Id;
        _pendingSelection = null;
        var query = Search.Trim();
        // The list box drops its selection when it gets new rows. That is not the user closing the recording.
        _replacingItems = true;
        Items =
        [
            .. _all.Where(m => query.Length == 0 || m.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase)
                    || m.Notes.Contains(query, StringComparison.CurrentCultureIgnoreCase))
                .Select(m => new SessionItem(m)),
        ];
        _replacingItems = false;
        OnPropertyChanged(nameof(HasNoMatch));
        Selected = Items.FirstOrDefault(i => i.Id == wanted) ?? Items.FirstOrDefault();
    }

    partial void OnSelectedChanged(SessionItem? oldValue, SessionItem? newValue)
    {
        if (_replacingItems && newValue is null) return;
        if (Session is { } open && open.Manifest.Id == newValue?.Id) return;
        SaveEdits(oldValue);
        _ = LoadAsync(newValue);
    }

    private async Task LoadAsync(SessionItem? item)
    {
        var version = ++_loadVersion;
        var old = Session;
        Session = null;
        Report = null;
        OnPropertyChanged(nameof(HasSession));
        if (old is not null) await old.DisposeAsync();
        if (item is null || version != _loadVersion) return;
        IsLoading = true;
        try
        {
            var data = await Task.Run(() => _store.Load(item.Id));
            if (version != _loadVersion) return;
            var s = _settings.Current;
            EditedName = data.Manifest.Name;
            EditedNotes = data.Manifest.Notes;
            _savedEdits = (EditedName, EditedNotes);
            HasNotes = EditedNotes.Length > 0;
            var session = new SessionViewModel(data, s.FrequencyScale, Enum.TryParse<ColormapKind>(s.Colormap, true, out var c) ? c : ColormapKind.Magma, _analysis, _dialogs, _openSound, () => Tab = (int)HistoryTab.Charts);
            // Analysed again, or two parts compared: the report shown is always the stored one.
            session.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(SessionViewModel.Analysis) && Session == session) BuildReport(); };
            Session = session;
            BuildDetails();
            BuildReport();
            OnPropertyChanged(nameof(HasSession));
            AnalyseIfWanted();
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or KeyNotFoundException)
        {
            if (version == _loadVersion) await _dialogs.ShowErrorAsync(Loc.T("history.loadFailed"), Loc.T("history.loadFailed.hint"), e.Message);
        }
        finally
        {
            if (version == _loadVersion) IsLoading = false;
        }
    }

    private void SaveEdits(SessionItem? item = null)
    {
        if (Session is not { } session || (item is not null && item.Id != session.Manifest.Id)) return;
        if (_savedEdits == (EditedName, EditedNotes)) return;
        _savedEdits = (EditedName, EditedNotes);
        _store.UpdateDetails(session.Manifest.Id, EditedName.Trim(), EditedNotes.Trim());
    }

    [RelayCommand] private void CommitEdits() => SaveEdits();

    [RelayCommand]
    private async Task DeleteAsync()
    {
        if (Selected is not { } item) return;
        if (!await _dialogs.ConfirmAsync(Loc.T("history.delete.title", item.Name), Loc.T("history.delete.message"), Loc.T("history.delete"), danger: true)) return;
        await LoadAsync(null); // closes files that are open for playback
        try
        {
            await Task.Run(() => _store.Delete(item.Id));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            await _dialogs.ShowErrorAsync(Loc.T("history.deleteFailed"), Loc.T("history.deleteFailed.hint"), e.Message);
        }
        await RefreshAsync();
    }

    [RelayCommand]
    private async Task ImportAsync()
    {
        if (await _files.OpenAsync("history.import", "filetype.session", "*" + AppInfo.SessionFileExtension) is not { } path) return;
        try
        {
            _pendingSelection = await Task.Run(() => _store.ImportAsync(path));
            await RefreshAsync();
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            await _dialogs.ShowErrorAsync(Loc.T("history.importFailed"), Loc.T("history.importFailed.hint"), e.Message);
        }
    }

    private void BuildDetails()
    {
        if (Session is not { } session) { Details = []; return; }
        var m = session.Manifest;
        var lines = new List<DetailLine>
        {
            new(Loc.T("history.detail.source"), m.Origin == DataOrigin.Simulated && m.Audio.Kind is not (Core.Audio.AudioSourceKind.File or Core.Audio.AudioSourceKind.PhoneProbe) ? Loc.T("simulation.hardware.microphone") : m.Audio.DeviceName.Length > 0 ? m.Audio.DeviceName : Loc.T(AudioText.KindKey(m.Audio.Kind))),
            new(Loc.T("history.detail.format"), FormatText.Of(m.Audio.Format)),
            new(Loc.T("history.detail.sensors"), m.IsSoundOnly ? "" : m.SensorCount.ToString(CultureInfo.CurrentCulture)),
            new(Loc.T("history.detail.level"), m.AverageLevelDb is { } a ? $"{a:0.0} dBFS" : "—"),
            new(Loc.T("history.detail.size"), m.SizeBytes < 1 << 20 ? $"{m.SizeBytes / 1024.0:0} KB" : $"{m.SizeBytes / 1048576.0:0.0} MB"),
        };
        Details = [.. lines.Where(l => l.Value.Length > 0)];
    }
}
