using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NoiseTrace.App.Controls;
using NoiseTrace.App.Localization;
using NoiseTrace.App.Services;
using NoiseTrace.Audio.Wasapi;
using NoiseTrace.Core;
using NoiseTrace.Core.Sessions;
using NoiseTrace.Core.Settings;
using NoiseTrace.Engine;
using NoiseTrace.Probe;

namespace NoiseTrace.App.ViewModels;

/// <summary>Page for sound and video files: drop them here, watch them being read, open the results.</summary>
public sealed partial class FilesViewModel : PageViewModel
{
    private readonly FileAnalysisService _service;
    private readonly FileDialogs _files;
    private readonly ISessionStore _store;
    private readonly ISettingsStore _settings;
    private readonly INavigationService _navigation;
    private readonly IDialogService _dialogs;

    public FilesViewModel(FileAnalysisService service, FileDialogs files, ISessionStore store, ISettingsStore settings, INavigationService navigation, IDialogService dialogs)
    {
        _service = service;
        _files = files;
        _store = store;
        _settings = settings;
        _navigation = navigation;
        _dialogs = dialogs;
        service.Finished += OnFinished;
        service.Jobs.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasJobs));
        store.LibraryChanged += () => Dispatcher.UIThread.Post(() => { if (IsActive) _ = RefreshAsync(); });
    }

    public ObservableCollection<FileJob> Jobs => _service.Jobs;
    public bool HasJobs => Jobs.Count > 0;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasResults))] public partial IReadOnlyList<SessionItem> Results { get; private set; } = [];
    public bool HasResults => Results.Count > 0;

    public bool KeepAudio
    {
        get => _settings.Current.KeepImportedAudio;
        set
        {
            if (value == KeepAudio) return;
            _settings.Current.KeepImportedAudio = value;
            _settings.Save();
            OnPropertyChanged();
        }
    }

    [RelayCommand]
    private async Task ChooseAsync() =>
        await AddAsync(await _files.OpenManyAsync("files.choose", "filetype.media", [.. WindowsMediaDecoder.Extensions.Select(e => "*" + e)]));

    /// <summary>
    /// Takes files from the dialog, from drag and drop or from the command line. Sound files go into the queue; recordings of
    /// NoiseTrace itself are added to the history as they are.
    /// </summary>
    public async Task AddAsync(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0) return;
        var recordings = paths.Where(p => p.EndsWith(AppInfo.SessionFileExtension, StringComparison.OrdinalIgnoreCase)).ToList();
        var sounds = paths.Except(recordings).ToList();
        if (sounds.Count > 0)
        {
            _navigation.Navigate(PageId.Files);
            _service.Add(sounds);
        }
        foreach (var path in recordings)
        {
            try
            {
                var id = await Task.Run(() => _store.ImportAsync(path));
                if (sounds.Count == 0) _navigation.Navigate(PageId.History, id);
            }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                await _dialogs.ShowErrorAsync(Loc.T("history.importFailed"), Loc.T("history.importFailed.hint"), e.Message);
            }
        }
    }

    /// <summary>Analyses a recording that the phone app sent, in the background: the user may be in the middle of something.</summary>
    public void AddReceived(ProbeRecording r)
    {
        var position = r.PositionLabel ?? (r.LayoutId is null || r.PositionId is null ? null
            : MapLayout.BuiltIn.FirstOrDefault(l => l.Id == r.LayoutId)?.Positions.FirstOrDefault(p => p.Id == r.PositionId) is { } known ? Loc.Current.Resolve(known.Label) : null);
        _service.AddReceived(r.Path, new FileImportDetails
        {
            Name = r.Name, DeviceName = r.DeviceName, RecordedAt = r.StartedAt, Gaps = [.. r.Gaps.Select(g => (g.Start, g.Duration))], IsSimulated = r.CaptureSource == ProbeCaptureSource.TestSignal,
            Notes = position is null ? "" : Loc.T("files.received.position", position),
        });
        _dialogs.Toast(Loc.T("files.received", r.Name.Length > 0 ? r.Name : r.DeviceName), StatusKind.Accent);
    }

    /// <summary>Recordings from the phone that arrived just before the app was closed. Their description is lost, the sound is not.</summary>
    public void ResumeReceived(string folder)
    {
        if (!Directory.Exists(folder)) return;
        foreach (var path in Directory.EnumerateFiles(folder, "*.wav")) _service.AddReceived(path, null);
        // Half of a recording, cut off by a crash. It is of no use, the phone sends it again, and nobody knows that it lies here.
        foreach (var path in Directory.EnumerateFiles(folder, "*.part"))
        {
            try { File.Delete(path); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* being received by another NoiseTrace */ }
        }
    }

    [RelayCommand] private void Remove(FileJob job) => _service.Remove(job);

    [RelayCommand] private void Open(SessionItem item) => _navigation.Navigate(PageId.History, new OpenRecording(item.Id, HistoryTab.Analysis));

    protected override void OnActivated(object? parameter) => _ = RefreshAsync();

    protected override void OnLanguageChanged()
    {
        base.OnLanguageChanged();
        if (IsActive) _ = RefreshAsync();
    }

    private async Task RefreshAsync()
    {
        var all = await Task.Run(_store.List);
        Results = [.. all.Where(m => m is { Kind: SessionKind.ImportedAudio, State: not SessionState.Recording }).Select(m => new SessionItem(m))];
    }

    private void OnFinished(FileJob job, bool isLast)
    {
        // The result of a single file opens by itself, unless the user has gone elsewhere meanwhile.
        _alone &= isLast;
        if (isLast && _alone && !HasJobs && IsActive) _navigation.Navigate(PageId.History, new OpenRecording(job.SessionId, HistoryTab.Analysis));
        else _dialogs.Toast(Loc.T("files.finished", job.Name), StatusKind.Accent, Loc.T("recording.showResult"), () => _navigation.Navigate(PageId.History, new OpenRecording(job.SessionId, HistoryTab.Analysis)));
        if (isLast) _alone = true;
    }

    private bool _alone = true;
}
