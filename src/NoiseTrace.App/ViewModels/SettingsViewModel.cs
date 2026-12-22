using System.Collections.ObjectModel;
using System.Globalization;
using System.Reflection;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NoiseTrace.App.Localization;
using NoiseTrace.App.Services;
using NoiseTrace.Core;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Settings;
using NoiseTrace.Core.Signal;

namespace NoiseTrace.App.ViewModels;

/// <summary>An entry of a drop-down: a value and its localized name.</summary>
public sealed class Choice : ObservableObject
{
    // Lists of recordings and microphones are made anew again and again; the language must not keep the old entries alive.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Choice, object?> All = [];
    private Func<string> _text;

    static Choice() => Loc.Current.LanguageChanged += () =>
    {
        foreach (var (choice, _) in All) choice.OnPropertyChanged(nameof(Text));
    };

    public Choice(object? value, Func<string> text)
    {
        Value = value;
        _text = text;
        All.Add(this, null);
    }

    /// <summary>The same entry under a new name, for example a recording that was renamed.</summary>
    internal void Rename(Choice other)
    {
        _text = other._text;
        OnPropertyChanged(nameof(Text));
    }

    public object? Value { get; }
    public string Text => _text();
    public override string ToString() => Text;

    public static Choice Key(object? value, string key) => new(value, () => Loc.T(key));
    public static Choice Plain(object? value, string text) => new(value, () => text);

    public static Choice Of(IReadOnlyList<Choice> choices, object? value) =>
        choices.FirstOrDefault(c => Equals(c.Value, value)) ?? choices[0];
}

/// <summary>
/// Choices that can change while a drop-down shows them. Entries are added, removed and moved in place: replacing the whole
/// list would make the drop-down lose its selection.
/// </summary>
public sealed class ChoiceList : ObservableCollection<Choice>
{
    public void Update(IReadOnlyList<Choice> wanted)
    {
        for (var i = Count - 1; i >= 0; i--)
            if (!wanted.Any(w => Equals(w.Value, this[i].Value))) RemoveAt(i);
        for (var i = 0; i < wanted.Count; i++)
        {
            var at = -1;
            for (var k = i; k < Count && at < 0; k++)
                if (Equals(this[k].Value, wanted[i].Value)) at = k;
            if (at < 0) Insert(i, wanted[i]);
            else
            {
                if (at != i) Move(at, i);
                if (this[i].Text != wanted[i].Text) this[i].Rename(wanted[i]);
            }
        }
    }
}

/// <summary>A fan and the number of its blades, if the user knows it.</summary>
public sealed class FanItem(string name, string id, ISettingsStore settings) : ObservableObject
{
    public string Name => name;
    public decimal? Blades
    {
        get => settings.Current.FanBladeCounts.TryGetValue(id, out var count) ? count : null;
        set
        {
            if (value is { } count) settings.Current.FanBladeCounts[id] = (int)Math.Clamp(count, 2, 99);
            else settings.Current.FanBladeCounts.Remove(id);
            settings.Save();
            OnPropertyChanged();
        }
    }
}

public sealed partial class SettingsViewModel : PageViewModel
{
    private readonly ISettingsStore _store;
    private readonly IDialogService _dialogs;
    private readonly FileDialogs _files;
    private readonly AppearanceService _appearance;
    private readonly MonitorService _monitor;

    public SettingsViewModel(ISettingsStore store, IDialogService dialogs, FileDialogs files, AppearanceService appearance, AppPaths paths, ShortcutRegistry shortcuts, MonitorService monitor)
    {
        _monitor = monitor;
        monitor.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(MonitorService.IsHardwareReady)) BuildFans(); };
        BuildFans();
        _store = store;
        _dialogs = dialogs;
        _files = files;
        _appearance = appearance;
        DataDirectory = paths.DataRoot;
        IsPortable = paths.IsPortable;
        Shortcuts = shortcuts.Items;
    }

    private AppSettings S => _store.Current;

    public IReadOnlyList<Choice> Languages { get; } =
        [.. Loc.Current.AvailableLanguages.Select(l => Choice.Plain(l.Code, l.NativeName))];
    public IReadOnlyList<Choice> Themes { get; } =
    [
        Choice.Key(ThemePreference.Dark, "settings.theme.dark"),
        Choice.Key(ThemePreference.Light, "settings.theme.light"),
        Choice.Key(ThemePreference.System, "settings.theme.system"),
    ];
    public static IReadOnlyList<Choice> FftSizes { get; } =
        [.. new[] { 1024, 2048, 4096, 8192, 16384, 32768 }.Select(n => Choice.Plain(n, n.ToString(CultureInfo.InvariantCulture)))];
    public static IReadOnlyList<Choice> Windows { get; } =
        [.. Enum.GetValues<WindowKind>().Select(w => Choice.Key(w, $"window.{w}"))];
    public static IReadOnlyList<Choice> Smoothings { get; } =
        [.. new[] { 0.0, 0.05, 0.15, 0.3, 0.6, 1.2 }.Select(s => new Choice(s, () => s == 0 ? Loc.T("common.off") : $"{s:0.##} s"))];
    public static IReadOnlyList<Choice> Colormaps { get; } =
        [.. new[] { "magma", "viridis", "inferno", "turbo", "ice", "grayscale" }.Select(m => Choice.Key(m, $"colormap.{m}"))];
    public static IReadOnlyList<Choice> Scales { get; } =
    [
        Choice.Key(FrequencyScale.Logarithmic, "scale.log"),
        Choice.Key(FrequencyScale.Linear, "scale.linear"),
    ];
    public static IReadOnlyList<Choice> MainsChoices { get; } =
        [Choice.Key(null, "settings.mains.auto"), Choice.Plain(50, "50 Hz"), Choice.Plain(60, "60 Hz")];
    public static IReadOnlyList<Choice> Intervals { get; } =
        [.. new[] { 500, 1000, 2000, 5000 }.Select(ms => Choice.Plain(ms, $"{ms / 1000.0:0.#} s"))];

    public static IReadOnlyList<Choice> SampleRates { get; } =
        [Choice.Key(null, "settings.rate.windows"), .. new[] { 44100, 48000, 96000, 192000 }.Select(r => Choice.Plain(r, $"{(r / 1000.0).ToString("0.#", CultureInfo.InvariantCulture)} kHz"))];

    public Choice SampleRate { get => Choice.Of(SampleRates, S.SampleRate); set { if (value is not null) { S.SampleRate = value.Value as int?; Commit(); } } }

    /// <summary>Fans whose speed is known; their number of blades can be entered.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasFans))] public partial IReadOnlyList<FanItem> Fans { get; private set; } = [];
    public bool HasFans => Fans.Count > 0;
    private void BuildFans() => Fans =
        [.. SensorItem.List(_monitor, _monitor.Hardware.Sensors.Where(s => s.Kind == SensorKind.FanRpm)).Select(s => new FanItem(s.ListName, s.Descriptor.Id, _store))];

    protected override void OnLanguageChanged()
    {
        base.OnLanguageChanged();
        BuildFans();
    }

    public Choice Language
    {
        get => Choice.Of(Languages, Loc.Current.Language);
        set { if (value?.Value is string code) { S.Language = code; _appearance.SetLanguage(code); Commit(); } }
    }

    public Choice Theme
    {
        get => Choice.Of(Themes, S.Theme);
        set { if (value?.Value is ThemePreference t) { S.Theme = t; _appearance.SetTheme(t); Commit(); } }
    }

    public bool LowResource
    {
        get => S.PerformanceMode == PerformanceMode.LowResource;
        set { S.PerformanceMode = value ? PerformanceMode.LowResource : PerformanceMode.Normal; Commit(); }
    }

    public Choice FftSize { get => Choice.Of(FftSizes, S.FftSize); set { if (value?.Value is int v) { S.FftSize = v; Commit(); } } }
    public Choice Window { get => Choice.Of(Windows, S.Window); set { if (value?.Value is WindowKind v) { S.Window = v; Commit(); } } }
    public Choice Smoothing { get => Choice.Of(Smoothings, S.SpectrumSmoothingSeconds); set { if (value?.Value is double v) { S.SpectrumSmoothingSeconds = v; Commit(); } } }
    public Choice Colormap { get => Choice.Of(Colormaps, S.Colormap); set { if (value?.Value is string v) { S.Colormap = v; Commit(); } } }
    public Choice Scale { get => Choice.Of(Scales, S.FrequencyScale); set { if (value?.Value is FrequencyScale v) { S.FrequencyScale = v; Commit(); } } }
    public Choice Mains { get => Choice.Of(MainsChoices, S.MainsFrequencyHz); set { if (value is not null) { S.MainsFrequencyHz = value.Value as int?; Commit(); } } }
    public Choice Interval { get => Choice.Of(Intervals, S.TelemetryIntervalMs); set { if (value?.Value is int v) { S.TelemetryIntervalMs = v; Commit(); } } }

    public bool PreferRaw { get => S.PreferRawCapture; set { S.PreferRawCapture = value; Commit(); } }
    public bool SaveAudio { get => S.SaveAudioByDefault; set { S.SaveAudioByDefault = value; Commit(); } }
    public bool RedactSystem { get => S.RedactSystemIdentity; set { S.RedactSystemIdentity = value; Commit(); } }
    public bool RedactUsers { get => S.RedactUserNames; set { S.RedactUserNames = value; Commit(); } }
    public bool RedactHardware { get => S.RedactHardwareNames; set { S.RedactHardwareNames = value; Commit(); } }
    public bool RedactDevices { get => S.RedactDeviceNames; set { S.RedactDeviceNames = value; Commit(); } }

    public string DataDirectory { get; }
    public bool IsPortable { get; }
    public string Version => $"NoiseTrace {AppInfo.Version}";
    public string Tagline => Loc.T("app.tagline");
    public IReadOnlyCollection<ShortcutInfo> Shortcuts { get; }

    [ObservableProperty] public partial string? Notices { get; set; }

    [RelayCommand] private void OpenDataDirectory() => _files.ShowFolder(DataDirectory);

    [RelayCommand]
    private void ToggleNotices()
    {
        if (Notices is not null) { Notices = null; return; }
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("NoiseTrace.Notices.md");
        Notices = stream is null ? Loc.T("settings.notices.missing") : new StreamReader(stream).ReadToEnd();
    }

    [RelayCommand]
    private async Task ResetAsync()
    {
        if (!await _dialogs.ConfirmAsync(Loc.T("settings.reset.title"), Loc.T("settings.reset.message"), Loc.T("settings.reset.confirm"), danger: true)) return;
        _store.Reset();
        _appearance.SetTheme(S.Theme);
        _appearance.SetLanguage(S.Language ?? Loc.SystemDefault());
        OnPropertyChanged(string.Empty);
        _dialogs.Toast(Loc.T("settings.reset.done"));
    }

    protected override void OnActivated(object? parameter) => OnPropertyChanged(string.Empty);

    private void Commit() => _store.Save();
}
