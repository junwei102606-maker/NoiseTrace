using System.Globalization;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using NoiseTrace.App.Controls;
using NoiseTrace.App.Localization;
using NoiseTrace.App.ViewModels;
using NoiseTrace.Core.Sessions;
using NoiseTrace.Core.Settings;
using NoiseTrace.Engine;

namespace NoiseTrace.App.Services;

/// <summary>An event the user can mark while recording.</summary>
public sealed class MarkerChoice : ObservableObject
{
    public MarkerChoice(EventKind kind, Action<EventKind> mark)
    {
        Kind = kind;
        Command = new RelayCommand(() => mark(kind));
        Loc.Current.LanguageChanged += () => OnPropertyChanged(nameof(Text));
    }

    public EventKind Kind { get; }
    public IRelayCommand Command { get; }
    public string Text => Loc.Term(Kind);
}

/// <summary>Recording controls shared by the top bar and the pages. UI thread only.</summary>
public sealed partial class RecordingService : ObservableObject, IAsyncDisposable
{
    private readonly SessionRecording _recording;
    private readonly MonitorService _monitor;
    private readonly ISettingsStore _settings;
    private readonly IDialogService _dialogs;
    private readonly INavigationService _navigation;
    private readonly ILogger _log;
    private Task<SessionManifest?>? _stop;

    public RecordingService(SessionRecording recording, MonitorService monitor, ISettingsStore settings, IDialogService dialogs, INavigationService navigation, ILogger<RecordingService> log)
    {
        _recording = recording;
        _monitor = monitor;
        _settings = settings;
        _dialogs = dialogs;
        _navigation = navigation;
        _log = log;
        Markers = [.. MarkerKinds.Select(k => new MarkerChoice(k, Mark))];
        recording.StateChanged += () => Dispatcher.UIThread.Post(OnStateChanged);
        monitor.Ticked += () =>
        {
            if (IsRecording) ElapsedText = Format(_recording.Elapsed);
        };
        monitor.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(MonitorService.IsRunning) or nameof(MonitorService.IsListening)) ToggleCommand.NotifyCanExecuteChanged();
            // The source was stopped or has ended: keep what was recorded.
            if (e.PropertyName == nameof(MonitorService.IsListening) && !monitor.IsListening && IsRecording) _ = StopAsync();
        };
        Loc.Current.LanguageChanged += () => OnPropertyChanged(string.Empty);
    }

    private static readonly EventKind[] MarkerKinds =
    [
        EventKind.NoiseStarted, EventKind.NoiseStopped, EventKind.GameStarted, EventKind.GameClosed, EventKind.LoadStarted,
        EventKind.LoadStopped, EventKind.EnteredIdle, EventKind.ChargerPlugged, EventKind.ChargerUnplugged, EventKind.FrameLimitOn,
        EventKind.FrameLimitOff,
    ];

    public IReadOnlyList<MarkerChoice> Markers { get; }

    public SessionRecording Engine => _recording;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ToggleText))] public partial bool IsRecording { get; private set; }
    public string ToggleText => Loc.T(IsRecording ? "recording.stop" : "recording.start");
    [ObservableProperty] public partial string ElapsedText { get; private set; } = "00:00";
    /// <summary>The most recently finished recording.</summary>
    public event Action<SessionManifest>? Finished;
    /// <summary>A recording has ended but could not be completed. The user has been told; the next start recovers it.</summary>
    public event Action? Lost;

    private bool CanToggle() => IsRecording || _monitor.IsRunning;

    private readonly SemaphoreSlim _turn = new(1);

    /// <summary>Closing a recording can take a moment on a busy PC. Whoever presses the key again in this moment is not ignored but comes next.</summary>
    [RelayCommand(CanExecute = nameof(CanToggle), AllowConcurrentExecutions = true)]
    private async Task ToggleAsync()
    {
        await _turn.WaitAsync();
        try
        {
            if (_recording.IsRecording)
            {
                await StopAsync(offerResult: true);
                return;
            }
            // The list of sensors is fixed when a recording starts. Right after the start of the app it would still be empty.
            await _monitor.SensorsSettled.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ContinueOnCapturedContext);
            if (_monitor.IsRunning && !_recording.IsRecording) Start(new RecordingRequest { SaveAudio = _settings.Current.SaveAudioByDefault, Name = DefaultName() });
        }
        finally
        {
            _turn.Release();
        }
    }

    public void Mark(EventKind kind)
    {
        if (_recording.AddEvent(kind)) _dialogs.Toast(Loc.T("recording.marked", Loc.Term(kind), Format(_recording.Elapsed)));
    }

    /// <summary>Text of an event of the user's own.</summary>
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(MarkCustomCommand))] public partial string CustomMark { get; set; } = "";
    private bool CanMarkCustom() => CustomMark.Trim().Length > 0;

    [RelayCommand(CanExecute = nameof(CanMarkCustom))]
    private void MarkCustom()
    {
        var text = CustomMark.Trim();
        if (text.Length == 0 || !_recording.AddEvent(EventKind.Custom, text)) return;
        _dialogs.Toast(Loc.T("recording.marked", text, Format(_recording.Elapsed)));
        CustomMark = "";
    }

    public bool Start(RecordingRequest request)
    {
        try
        {
            ElapsedText = "00:00";
            _recording.Start(request);
            _stop = null;
            return true;
        }
        catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            _log.LogError(e, "Recording could not be started");
            _ = _dialogs.ShowErrorAsync(Loc.T("recording.failed"), Loc.T("recording.failed.hint"), e.Message);
            return false;
        }
    }

    /// <summary>Finishes the recording. Everybody who asks gets the same result, also when somebody else was faster.</summary>
    /// <param name="offerResult">Offers to analyse the recording and show the result; guided tests do that themselves.</param>
    public Task<SessionManifest?> StopAsync(bool offerResult = false)
    {
        if (_stop is null || _stop.IsCompleted && _recording.IsRecording) _stop = FinishAsync(offerResult);
        return _stop;
    }

    private async Task<SessionManifest?> FinishAsync(bool offerResult)
    {
        try
        {
            var manifest = await _recording.StopAsync();
            if (manifest is null) return null;
            var saved = Loc.T("recording.saved", Format(manifest.DurationSeconds));
            if (offerResult) _dialogs.Toast(saved, StatusKind.Accent, Loc.T("recording.showResult"), () => _navigation.Navigate(PageId.History, new OpenRecording(manifest.Id, HistoryTab.Analysis)));
            else _dialogs.Toast(saved, StatusKind.Accent);
            Finished?.Invoke(manifest);
            return manifest;
        }
        catch (Exception e)
        {
            _log.LogError(e, "Recording could not be finished");
            Lost?.Invoke();
            _ = _dialogs.ShowErrorAsync(Loc.T("recording.stopFailed"), Loc.T("recording.stopFailed.hint"), e.Message);
            return null;
        }
    }

    private async Task StopAfterStorageFailureAsync()
    {
        if (_stop is { IsCompleted: false }) return;
        await StopAsync();
        await _dialogs.ShowErrorAsync(Loc.T("recording.storage"), Loc.T("recording.storage.hint"));
    }

    public static string DefaultName() => Loc.T("recording.defaultName", DateTime.Now.ToString("MM-dd HH:mm", CultureInfo.InvariantCulture));

    public static string Format(double seconds)
    {
        var t = TimeSpan.FromSeconds(double.IsFinite(seconds) ? Math.Max(0, seconds) : 0);
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes:00}:{t.Seconds:00}";
    }

    public async ValueTask DisposeAsync()
    {
        // Closing the window ends a running recording properly instead of leaving it to crash recovery.
        await _recording.DisposeAsync();
    }

    private void OnStateChanged()
    {
        IsRecording = _recording.IsRecording;
        ToggleCommand.NotifyCanExecuteChanged();
        if (_recording.Interruption == RecordingInterruption.SampleRateChanged && IsRecording)
        {
            _dialogs.Toast(Loc.T("recording.interrupted"), StatusKind.Attention);
            _ = StopAsync();
        }
        if (_recording.Interruption == RecordingInterruption.StorageFailed && IsRecording) _ = StopAfterStorageFailureAsync();
    }
}
