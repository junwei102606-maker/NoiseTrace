using NoiseTrace.Core.Signal;

namespace NoiseTrace.Core.Settings;

public enum ThemePreference { Dark, Light, System }

/// <summary>How much work the app is allowed to do while monitoring.</summary>
public enum PerformanceMode
{
    /// <summary>Full-rate charts.</summary>
    Normal,
    /// <summary>Reduced chart refresh and analysis resolution for long background runs next to a game.</summary>
    LowResource,
}

/// <summary>User preferences. Persisted as JSON; unknown properties must be preserved/ignored gracefully.</summary>
public sealed class AppSettings
{
    public int SchemaVersion { get; set; } = 1;

    // --- Appearance ---
    /// <summary>"en", "zh-CN", or null to follow the OS language on first run.</summary>
    public string? Language { get; set; }
    public ThemePreference Theme { get; set; } = ThemePreference.Dark;

    // --- Audio ---
    /// <summary>Endpoint id of the chosen microphone; null = system default.</summary>
    public string? AudioDeviceId { get; set; }
    /// <summary>Fixed sample rate, which needs exclusive use of the microphone; null = the Windows format.</summary>
    public int? SampleRate { get; set; }
    public bool PreferRawCapture { get; set; } = true;
    /// <summary>Raw audio is only written to disk when the user turns this on.</summary>
    public bool SaveAudioByDefault { get; set; }
    /// <summary>Keep the sound of analysed files as a WAV copy, for playback.</summary>
    public bool KeepImportedAudio { get; set; }

    // --- Live display ---
    public int FftSize { get; set; } = 4096;
    public WindowKind Window { get; set; } = WindowKind.Hann;
    /// <summary>Exponential averaging time constant for the live spectrum, seconds (0 = off).</summary>
    public double SpectrumSmoothingSeconds { get; set; } = 0.15;
    public FrequencyScale FrequencyScale { get; set; } = FrequencyScale.Logarithmic;
    public bool PeakHold { get; set; } = true;
    public double PeakHoldSeconds { get; set; } = 5;
    public string Colormap { get; set; } = "magma";
    public float DisplayFloorDb { get; set; } = -120;
    public float DisplayCeilingDb { get; set; } = -10;
    /// <summary>Custom detection band; null = none.</summary>
    public double? DetectionBandLowHz { get; set; }
    public double? DetectionBandHighHz { get; set; }

    // --- Hardware monitoring ---
    public int TelemetryIntervalMs { get; set; } = 1000;
    /// <summary>Sensors the user chose for the live page; empty = chosen automatically.</summary>
    public List<string> TimelineSensorIds { get; set; } = [];
    /// <summary>Blade count per fan sensor id, entered by the user.</summary>
    public Dictionary<string, int> FanBladeCounts { get; set; } = [];
    public int? DefaultFanBladeCount { get; set; }
    /// <summary>50 / 60, or null to detect.</summary>
    public int? MainsFrequencyHz { get; set; }

    // --- Behaviour ---
    public PerformanceMode PerformanceMode { get; set; } = PerformanceMode.Normal;
    /// <summary>Custom library location; null = default under the data root.</summary>
    public string? SessionDirectory { get; set; }

    // --- Phone probe ---
    /// <summary>0 = a free port each time, so a browser does not keep the microphone permission for one fixed address.</summary>
    public int ProbePort { get; set; }

    // --- Export defaults ---
    public bool RedactHardwareNames { get; set; }
    public bool RedactDeviceNames { get; set; }
    public bool RedactSystemIdentity { get; set; } = true;
    public bool RedactUserNames { get; set; } = true;

    // --- Window ---
    public double? WindowWidth { get; set; }
    public double? WindowHeight { get; set; }
    public bool WindowMaximized { get; set; }
    public string? LastPage { get; set; }
}

public interface ISettingsStore
{
    AppSettings Current { get; }

    /// <summary>Raised after <see cref="Save"/>.</summary>
    event Action? Changed;

    /// <summary>Persists <see cref="Current"/> (debounced, atomic write).</summary>
    void Save();

    /// <summary>Restores factory defaults and saves.</summary>
    void Reset();
}

/// <summary>Resolves where NoiseTrace keeps its files.</summary>
public sealed class AppPaths
{
    public const string DataDirEnvironmentVariable = "NOISETRACE_DATA_DIR";
    public const string PortableMarkerFile = "portable.txt";

    public AppPaths(string dataRoot, bool isPortable)
    {
        DataRoot = dataRoot;
        IsPortable = isPortable;
    }

    /// <summary>Root of all app data.</summary>
    public string DataRoot { get; }
    /// <summary>True when data lives next to the executable (portable build).</summary>
    public bool IsPortable { get; }
    public string SettingsFile => Path.Combine(DataRoot, "settings.json");
    public string DefaultSessionDirectory => Path.Combine(DataRoot, "Sessions");
    public string LogDirectory => Path.Combine(DataRoot, "Logs");
    public string CacheDirectory => Path.Combine(DataRoot, "Cache");

    /// <summary>
    /// Order: NOISETRACE_DATA_DIR environment variable, then "&lt;exe dir&gt;\Data" when a portable.txt marker sits
    /// next to the executable, else %LOCALAPPDATA%\NoiseTrace.
    /// </summary>
    public static AppPaths Resolve()
    {
        var overrideDir = Environment.GetEnvironmentVariable(DataDirEnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(overrideDir))
            return new AppPaths(Path.GetFullPath(overrideDir), isPortable: false);

        var exeDir = AppContext.BaseDirectory;
        if (File.Exists(Path.Combine(exeDir, PortableMarkerFile)))
            return new AppPaths(Path.Combine(exeDir, "Data"), isPortable: true);

        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return new AppPaths(Path.Combine(local, AppInfo.Name), isPortable: false);
    }

    public void EnsureCreated()
    {
        Directory.CreateDirectory(DataRoot);
        Directory.CreateDirectory(LogDirectory);
    }
}
