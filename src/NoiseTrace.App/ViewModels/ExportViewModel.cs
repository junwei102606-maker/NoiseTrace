using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using NoiseTrace.App.Controls;
using NoiseTrace.App.Localization;
using NoiseTrace.App.Services;
using NoiseTrace.Core;
using NoiseTrace.Core.Sessions;
using NoiseTrace.Core.Settings;
using NoiseTrace.Reporting;
using NoiseTrace.Reporting.Charts;

namespace NoiseTrace.App.ViewModels;

public enum ExportKind { Html, Pdf, Charts, TelemetryCsv, FeaturesCsv, EventsCsv, Json, Wav, Session }

/// <summary>Export panel of a recording: what to write and what to hide.</summary>
public sealed partial class ExportViewModel : ObservableObject
{
    private readonly ISessionStore _store;
    private readonly ReportExporter _exporter;
    private readonly FileDialogs _files;
    private readonly IDialogService _dialogs;
    private readonly ILogger _log;
    private Func<SessionData?> _session = () => null;

    public ExportViewModel(ISessionStore store, ReportExporter exporter, FileDialogs files, IDialogService dialogs, ISettingsStore settings, ILogger<ExportViewModel> log)
    {
        _store = store;
        _exporter = exporter;
        _files = files;
        _dialogs = dialogs;
        _log = log;
        // What is ticked here follows the settings; a choice made here holds until the settings change.
        (bool, bool, bool, bool) Wanted() => (settings.Current.RedactUserNames, settings.Current.RedactSystemIdentity, settings.Current.RedactHardwareNames, settings.Current.RedactDeviceNames);
        var wanted = Wanted();
        (HideUsers, HideSystem, HideHardware, HideDevices) = wanted;
        settings.Changed += () =>
        {
            if (Wanted() == wanted) return;
            wanted = Wanted();
            (HideUsers, HideSystem, HideHardware, HideDevices) = wanted;
        };
        Kinds = [.. Enum.GetValues<ExportKind>().Select(k => Choice.Key(k, $"export.{k}"))];
        Kind = Kinds[0];
        Loc.Current.LanguageChanged += () => OnPropertyChanged(nameof(Hint));
    }

    public IReadOnlyList<Choice> Kinds { get; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Hint), nameof(CanHide))] public partial Choice Kind { get; set; }
    [ObservableProperty] public partial bool HideUsers { get; set; }
    [ObservableProperty] public partial bool HideSystem { get; set; }
    [ObservableProperty] public partial bool HideHardware { get; set; }
    [ObservableProperty] public partial bool HideDevices { get; set; }
    [ObservableProperty] public partial bool HideNotes { get; set; }
    [ObservableProperty] public partial bool IsBusy { get; private set; }

    private ExportKind Selected => Kind?.Value is ExportKind k ? k : ExportKind.Html;
    public string Hint => Loc.T($"export.{Selected}.hint");
    /// <summary>Sound cannot be redacted; the hint says so.</summary>
    public bool CanHide => Selected != ExportKind.Wav;

    /// <summary>Connects the panel to the recording that is open.</summary>
    public void Attach(Func<SessionData?> session) => _session = session;

    [RelayCommand]
    private async Task ExportAsync()
    {
        if (IsBusy || _session() is not { } session) return;
        if (Selected == ExportKind.Wav && session.AudioPath is null)
        {
            // Said before anybody has to choose a place for a file that cannot be written.
            await _dialogs.ShowErrorAsync(Loc.T("export.nothing"), Loc.T("session.noAudio"));
            return;
        }
        var redaction = new RedactionOptions { HideUserNames = HideUsers, HideSystemIdentity = HideSystem, HideHardwareNames = HideHardware, HideDeviceNames = HideDevices, HideNotes = HideNotes };
        if (await ChoosePathAsync(session, redaction) is not { } path) return;
        IsBusy = true;
        try
        {
            var problem = await WriteAsync(session, path, redaction);
            if (problem is null) _dialogs.Toast(Loc.T("export.done", Path.GetFileName(path)), StatusKind.Accent);
            else await _dialogs.ShowErrorAsync(Loc.T("export.nothing"), problem);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            _log.LogWarning(e, "Export failed");
            await _dialogs.ShowErrorAsync(Loc.T("history.exportFailed"), Loc.T("history.exportFailed.hint"), e.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private Task<string?> ChoosePathAsync(SessionData session, RedactionOptions redaction)
    {
        // Names never contain what is to be hidden, and always say when the data is simulated: a sound file has no other place for it.
        var extension = Selected switch { ExportKind.Charts => "png", ExportKind.Wav => "wav", ExportKind.Session => AppInfo.SessionFileExtension.TrimStart('.'), _ => Extension(Selected) };
        var name = Selected is ExportKind.Charts or ExportKind.Wav or ExportKind.Session
            ? Path.ChangeExtension(_exporter.SuggestFileName(ExportFormat.Html, session, redaction), extension) : _exporter.SuggestFileName(Format(Selected), session, redaction);
        return _files.SaveAsync("export.title", name, $"export.{Selected}", extension);
    }

    /// <returns>Null when something was written, otherwise why not.</returns>
    private async Task<string?> WriteAsync(SessionData session, string path, RedactionOptions redaction)
    {
        switch (Selected)
        {
            case ExportKind.Wav:
                if (session.AudioPath is not { } audio) return Loc.T("session.noAudio");
                await Task.Run(() => File.Copy(audio, path, overwrite: true));
                return null;
            case ExportKind.Session:
                await Task.Run(() => _store.ExportAsync(session.Manifest.Id, path, new SessionExportOptions { Redaction = redaction }));
                return null;
            case ExportKind.Charts:
                // One file per chart that has data, named after the chosen file.
                var folder = Path.GetDirectoryName(path)!;
                var stem = Path.GetFileNameWithoutExtension(path);
                string? reason = null;
                var written = 0;
                foreach (var kind in Enum.GetValues<SessionChartKind>())
                {
                    var result = await Task.Run(() => _exporter.ExportChartAsync(kind, session, Path.Combine(folder, $"{stem}-{kind.ToString().ToLowerInvariant()}.png"), redaction, new ChartRenderOptions { Width = 1920, Height = 1080 }));
                    if (result.IsWritten) written++;
                    else reason ??= result.Reason;
                }
                return written > 0 ? null : reason;
            default:
                var options = new ReportOptions { Language = Loc.Current.Language };
                return (await Task.Run(() => _exporter.ExportAsync(Format(Selected), session, path, redaction, options))).Reason;
        }
    }

    private static ExportFormat Format(ExportKind kind) => Enum.Parse<ExportFormat>(kind.ToString());

    private static string Extension(ExportKind kind) => kind switch
    {
        ExportKind.Html => "html",
        ExportKind.Pdf => "pdf",
        ExportKind.Json => "json",
        _ => "csv",
    };
}
