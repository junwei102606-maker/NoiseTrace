using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using NoiseTrace.App.Localization;
using NoiseTrace.App.Services;
using NoiseTrace.Core;
using NoiseTrace.Verification;

namespace NoiseTrace.App.ViewModels;

/// <summary>
/// Shows what a package will contain before it is written, and writes exactly that: the file is made from the same options as the preview.
/// Nothing is sent; what happens to the file is up to the user.
/// </summary>
public sealed partial class VerificationExportViewModel(IVerificationPackages packages, FileDialogs files, IDialogService dialogs, ILogger<VerificationExportViewModel> log) : ObservableObject
{
    public const string Extension = "ntverify";

    private VerificationRun? _run;
    private PackagePreview? _preview;
    private PackageOptions? _shown;
    private int _version;
    private bool _opening;
    private string? _savedPath;

    [ObservableProperty] public partial bool HardwareNames { get; set; } = true;
    [ObservableProperty] public partial bool DeviceNames { get; set; }
    [ObservableProperty] public partial bool Notes { get; set; } = true;
    [ObservableProperty] public partial bool Audio { get; set; }
    /// <summary>There is a recording with sound. Without one there is nothing to choose.</summary>
    [ObservableProperty] public partial bool HasAudio { get; private set; }
    partial void OnHardwareNamesChanged(bool value) => Refresh();
    partial void OnDeviceNamesChanged(bool value) => Refresh();
    partial void OnNotesChanged(bool value) => Refresh();
    partial void OnAudioChanged(bool value)
    {
        if (value && !_opening) _ = AskForAudioAsync();
        else Refresh();
    }

    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(SaveCommand)), NotifyPropertyChangedFor(nameof(SaveReason))] public partial bool IsLoading { get; private set; }
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(SaveCommand)), NotifyPropertyChangedFor(nameof(SaveReason))] public partial bool IsSaving { get; private set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasProblem))] public partial string? Problem { get; private set; }
    public bool HasProblem => Problem is not null;
    public IReadOnlyList<DetailLine> Included => Lines(included: true);
    public IReadOnlyList<DetailLine> LeftOut => Lines(included: false);
    public string SizeText => _preview is not { } p ? "" : Loc.T("verifyview.export.size", p.ApproximateBytes < 1048576
        ? $"{Math.Max(1, Math.Round(p.ApproximateBytes / 1024.0))} KB" : $"{(p.ApproximateBytes / 1048576.0).ToString("0.0", CultureInfo.CurrentCulture)} MB");

    [ObservableProperty, NotifyPropertyChangedFor(nameof(FullText), nameof(FullTextLabel))] public partial bool ShowsFullText { get; private set; }
    /// <summary>The file as it will be written, for those who want to read all of it. Only on demand: it is long.</summary>
    public string FullText => ShowsFullText ? _preview?.Json ?? "" : "";
    public string FullTextLabel => Loc.T(ShowsFullText ? "verifyview.export.full.hide" : "verifyview.export.full");

    [ObservableProperty] public partial bool IsSaved { get; private set; }
    public string SavedText => _savedPath is null ? "" : Loc.T("export.done", Path.GetFileName(_savedPath));

    private IReadOnlyList<DetailLine> Lines(bool included) =>
        [.. (_preview?.Lines ?? []).Where(l => l.Included == included).Select(l => new DetailLine(Loc.Current.Resolve(l.Name), Loc.Current.Resolve(l.Value)))];

    private PackageOptions Wanted => new() { HardwareNames = HardwareNames, DeviceNames = DeviceNames, Notes = Notes, Audio = Audio && HasAudio };

    /// <summary>Every export starts with the careful choice again.</summary>
    public void Open(VerificationRun run, bool hasAudio)
    {
        _opening = true;
        (_run, _preview, _shown, _savedPath) = (run, null, null, null);
        (HardwareNames, DeviceNames, Notes, Audio, HasAudio, ShowsFullText) = (true, false, true, false, hasAudio, false);
        _opening = false;
        Refresh();
    }

    /// <summary>Sound can contain voices and cannot be cleaned, so ticking the box is not enough.</summary>
    private async Task AskForAudioAsync()
    {
        if (await dialogs.ConfirmAsync(Loc.T("verifyview.export.audio.title"), Loc.T("verifyview.export.audio.text"), Loc.T("verifyview.export.audio.confirm"), danger: true)) Refresh();
        else Audio = false;
    }

    private async void Refresh()
    {
        if (_opening || _run is not { } run) return;
        var (version, options) = (++_version, Wanted);
        (IsLoading, IsSaved, Problem) = (true, false, null);
        try
        {
            var preview = await Task.Run(() => packages.Preview(run, options));
            if (version != _version) return; // another box was ticked meanwhile
            (_preview, _shown) = (preview, options);
        }
        catch (Exception e)
        {
            log.LogError(e, "The preview of a package could not be made");
            if (version != _version) return;
            (_preview, _shown, Problem) = (null, null, Loc.T("verifyview.export.previewFailed"));
        }
        IsLoading = false;
        foreach (var name in new[] { nameof(Included), nameof(LeftOut), nameof(SizeText), nameof(FullText) }) OnPropertyChanged(name);
    }

    public void RefreshTexts() => OnPropertyChanged(string.Empty);

    [RelayCommand] private void ToggleFullText() => ShowsFullText = !ShowsFullText;

    // Nothing may be written that was not shown.
    private bool CanSave() => !IsLoading && !IsSaving && _shown is not null && _shown == Wanted;
    public string SaveReason => Loc.T(IsSaving ? "export.busy" : Problem is null ? "verifyview.export.loading" : "verifyview.export.previewFailed");

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task SaveAsync()
    {
        if (_run is not { } run || _shown is not { } options) return;
        // The name says what it is and when, never whose. Simulated data can be recognised without opening the file.
        var name = $"NoiseTrace {run.Mode.ToString().ToLowerInvariant()} {run.StartedUtc.LocalDateTime.ToString("yyyy-MM-dd HHmm", CultureInfo.InvariantCulture)}{(run.Origin == DataOrigin.Simulated ? " SIMULATED" : "")}.{Extension}";
        if (await files.SaveAsync("verifyview.export", name, "verifyview.export.filetype", Extension) is not { } path) return;
        IsSaving = true;
        try
        {
            await Task.Run(() => packages.ExportAsync(run, options, path));
            _savedPath = path;
            IsSaved = true;
            OnPropertyChanged(nameof(SavedText));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException)
        {
            log.LogWarning(e, "A package could not be written");
            await dialogs.ShowErrorAsync(Loc.T("verifyview.export.failed"), Loc.T("history.exportFailed.hint"), e.Message);
        }
        finally
        {
            IsSaving = false;
        }
    }

    [RelayCommand] private void ShowFolder() { if (Path.GetDirectoryName(_savedPath) is { Length: > 0 } folder) files.ShowFolder(folder); }
}
