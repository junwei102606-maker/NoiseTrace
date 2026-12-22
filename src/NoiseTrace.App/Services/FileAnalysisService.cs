using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using NoiseTrace.App.Localization;
using NoiseTrace.Audio;
using NoiseTrace.Core.Sessions;
using NoiseTrace.Core.Settings;
using NoiseTrace.Engine;

namespace NoiseTrace.App.Services;

public enum FileJobState { Waiting, Reading, Analysing, Done, Failed }

/// <summary>One sound file on its way through the queue.</summary>
public sealed partial class FileJob : ObservableObject
{
    private readonly CancellationTokenSource _cancel = new();
    private string _problemKey = "";

    internal FileJob(string path, FileImportDetails? details = null, bool isReceived = false)
    {
        Path = path;
        Details = details;
        IsReceived = isReceived;
        Loc.Current.LanguageChanged += OnLanguageChanged;
    }

    public string Path { get; }
    public string Name => Details?.Name is { Length: > 0 } name ? name : System.IO.Path.GetFileName(Path);
    internal FileImportDetails? Details { get; }
    /// <summary>
    /// Sent from the phone app. The file is only a stopover: whoever wants to keep the sound says so in the settings, so it is
    /// deleted when the job is done or given up. The phone still has the original.
    /// </summary>
    public bool IsReceived { get; }
    internal CancellationToken Token => _cancel.Token;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StateText), nameof(IsActive), nameof(IsReading), nameof(IsWorking), nameof(IsDone), nameof(IsFailed))]
    public partial FileJobState State { get; internal set; }
    /// <summary>0 to 100 while the file is read.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(StateText))] public partial int Progress { get; internal set; }
    [ObservableProperty] public partial Guid SessionId { get; internal set; }
    /// <summary>Technical text of a failure.</summary>
    public string? FailureDetails { get; private set; }

    public bool IsActive => State is FileJobState.Waiting or FileJobState.Reading or FileJobState.Analysing;
    public bool IsReading => State == FileJobState.Reading;
    public bool IsWorking => State is FileJobState.Reading or FileJobState.Analysing;
    public bool IsDone => State == FileJobState.Done;
    public bool IsFailed => State == FileJobState.Failed;

    public string StateText => State switch
    {
        FileJobState.Reading => Loc.T("files.state.Reading", Progress),
        FileJobState.Failed => Loc.T(_problemKey),
        _ => Loc.T($"files.state.{State}"),
    };

    [RelayCommand] private void Cancel() => _cancel.Cancel();

    internal void Fail(Exception e)
    {
        _problemKey = e switch
        {
            MediaFileException m => AudioText.MediaProblemKey(m.Problem),
            IOException or UnauthorizedAccessException => "files.failed.storage",
            _ => "files.failed.other",
        };
        FailureDetails = e.Message;
        State = FileJobState.Failed;
    }

    internal void Forget()
    {
        Loc.Current.LanguageChanged -= OnLanguageChanged;
        _cancel.Dispose();
        if (!IsReceived) return;
        try { File.Delete(Path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* analysed or removed at the next start */ }
    }

    private void OnLanguageChanged() => OnPropertyChanged(nameof(StateText));
}

/// <summary>Reads and analyses sound files one after the other. UI thread only; the work itself runs in the background.</summary>
public sealed class FileAnalysisService(FileImport import, AnalysisService analysis, ISessionStore store, ISettingsStore settings, ILogger<FileAnalysisService> log) : IAsyncDisposable
{
    private Task _worker = Task.CompletedTask;
    private Task _import = Task.CompletedTask;
    private bool _closing;

    /// <summary>Files that are waiting, being read or could not be read. Finished ones leave the list.</summary>
    public ObservableCollection<FileJob> Jobs { get; } = [];

    /// <summary>A file was analysed. The flag says that no other file is waiting.</summary>
    public event Action<FileJob, bool>? Finished;

    public void Add(IEnumerable<string> paths) => Add(paths.Select(p => new FileJob(p)));

    /// <summary>A recording sent from the phone.</summary>
    public void AddReceived(string path, FileImportDetails? details) => Add([new FileJob(path, details, isReceived: true)]);

    private void Add(IEnumerable<FileJob> jobs)
    {
        // What went wrong last time has been read by now.
        if (_worker.IsCompleted) foreach (var old in Jobs.ToList()) Remove(old);
        foreach (var job in jobs)
            if (!Jobs.Any(j => j.IsActive && j.Path == job.Path)) Jobs.Add(job);
        if (_worker.IsCompleted) _worker = WorkAsync();
    }

    public void Remove(FileJob job)
    {
        job.CancelCommand.Execute(null);
        if (job.IsWorking) return; // leaves the list once it has stopped
        Jobs.Remove(job);
        job.Forget();
    }

    private async Task WorkAsync()
    {
        while (!_closing && Jobs.FirstOrDefault(j => j.State == FileJobState.Waiting) is { } job)
        {
            try
            {
                job.State = FileJobState.Reading;
                var progress = new Steps(p => Dispatcher.UIThread.Post(() => job.Progress = p));
                var reading = import.ImportAsync(job.Path, settings.Current.KeepImportedAudio, progress, job.Details, job.Token);
                _import = reading;
                var manifest = await reading;
                job.SessionId = manifest.Id;
                job.State = FileJobState.Analysing;
                await analysis.AnalyseAsync(manifest.Id, cancellationToken: job.Token);
            }
            catch (OperationCanceledException)
            {
                try { if (job.SessionId != default) store.Delete(job.SessionId); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { log.LogWarning(e, "A cancelled analysis could not be removed"); }
                job.State = FileJobState.Waiting; // no longer working, so it can go
                Remove(job);
                continue;
            }
            catch (Exception e)
            {
                // Whatever a strange file provokes must not end the queue. The name stays out of the log: it can be personal.
                log.LogWarning("A sound file could not be analysed: {Problem}", e is MediaFileException m ? $"{m.Problem}, {m.Message}" : e);
                job.Fail(e);
                continue;
            }
            job.State = FileJobState.Done;
            Remove(job);
            if (!_closing) Finished?.Invoke(job, Jobs.All(j => !j.IsActive));
        }
    }

    public async ValueTask DisposeAsync()
    {
        _closing = true;
        foreach (var job in Jobs.ToList()) job.CancelCommand.Execute(null);
        // The import removes what it has written so far before it ends. The queue itself needs the UI thread, which is gone.
        await Task.WhenAny(_import, Task.Delay(3000)).ConfigureAwait(false);
    }

    /// <summary>Whole percent only, so that a fast import does not flood the user interface.</summary>
    private sealed class Steps(Action<int> report) : IProgress<double>
    {
        private int _last = -1;
        public void Report(double value)
        {
            var percent = (int)(value * 100);
            if (percent == _last) return;
            _last = percent;
            report(percent);
        }
    }
}
