using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using NoiseTrace.App.Localization;

namespace NoiseTrace.App.Services;

/// <summary>Open and save dialogs, detached from any view.</summary>
public class FileDialogs
{
    /// <summary>Set by the main window.</summary>
    public TopLevel? Owner { get; set; }

    /// <summary>Returns the chosen path, or null when cancelled.</summary>
    public virtual async Task<string?> OpenAsync(string titleKey, string typeKey, params string[] patterns)
    {
        if (Owner is null) return null;
        var files = await Owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Loc.T(titleKey),
            FileTypeFilter = [new FilePickerFileType(Loc.T(typeKey)) { Patterns = patterns }],
        });
        return files.Count > 0 ? files[0].TryGetLocalPath() : null;
    }

    /// <summary>Returns the chosen paths; none when cancelled.</summary>
    public virtual async Task<IReadOnlyList<string>> OpenManyAsync(string titleKey, string typeKey, params string[] patterns)
    {
        if (Owner is null) return [];
        var files = await Owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Loc.T(titleKey), AllowMultiple = true,
            FileTypeFilter = [new FilePickerFileType(Loc.T(typeKey)) { Patterns = patterns }, new FilePickerFileType(Loc.T("filetype.any")) { Patterns = ["*"] }],
        });
        return [.. files.Select(f => f.TryGetLocalPath()).OfType<string>()];
    }

    /// <summary>Opens a folder in Explorer.</summary>
    public virtual void ShowFolder(string path)
    {
        Directory.CreateDirectory(path);
        Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
    }

    public virtual async Task<string?> SaveAsync(string titleKey, string suggestedName, string typeKey, string extension)
    {
        if (Owner is null) return null;
        var file = await Owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = Loc.T(titleKey),
            SuggestedFileName = suggestedName,
            DefaultExtension = extension,
            FileTypeChoices = [new FilePickerFileType(Loc.T(typeKey)) { Patterns = ["*." + extension] }],
        });
        return file?.TryGetLocalPath();
    }
}