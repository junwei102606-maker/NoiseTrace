using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using NoiseTrace.App.ViewModels;
using NoiseTrace.Core.Settings;

namespace NoiseTrace.App.Services;

/// <summary>
/// Settings in one JSON file. Writes are debounced and atomic (temporary file, then replace). An unreadable file is
/// set aside as <c>settings.json.bad</c> and defaults are used, so a damaged file never stops the app from starting.
/// Single values that make no sense are replaced by their defaults.
/// </summary>
public sealed class FileSettingsStore : ISettingsStore, IDisposable
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
    };

    private readonly string _path;
    private readonly ILogger _log;
    private readonly Lock _gate = new();
    private readonly Timer _timer;
    private string? _pending;
    private bool _unread;

    public FileSettingsStore(AppPaths paths, ILogger<FileSettingsStore> log)
    {
        _path = paths.SettingsFile;
        _log = log;
        _timer = new Timer(_ => Flush());
        Current = Load();
    }

    public AppSettings Current { get; private set; }

    public event Action? Changed;

    public void Save()
    {
        // Serialised here, on the caller's thread, so the timer never reads settings while they change.
        var json = JsonSerializer.Serialize(Current, Json);
        lock (_gate) _pending = json;
        _timer.Change(300, Timeout.Infinite);
        Changed?.Invoke();
    }

    public void Reset()
    {
        var old = Current;
        Current = new AppSettings
        {
            WindowWidth = old.WindowWidth,
            WindowHeight = old.WindowHeight,
            WindowMaximized = old.WindowMaximized,
        };
        Save();
    }

    /// <summary>Writes pending changes now.</summary>
    public void Flush()
    {
        lock (_gate)
        {
            if (_pending is not { } json) return;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
                // What could not be read at the start is still what the user had chosen.
                if (_unread && File.Exists(_path)) File.Copy(_path, _path + ".bad", overwrite: true);
                _unread = false;
                var temp = _path + ".tmp";
                using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    stream.Write(Encoding.UTF8.GetBytes(json));
                    stream.Flush(flushToDisk: true); // otherwise a power cut can leave an empty file under the final name
                }
                File.Move(temp, _path, overwrite: true);
                _pending = null;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                _log.LogWarning(e, "Settings could not be written");
            }
        }
    }

    public void Dispose()
    {
        _timer.Dispose();
        Flush();
    }

    private AppSettings Load()
    {
        try
        {
            if (File.Exists(_path)) return Repair(JsonSerializer.Deserialize<AppSettings>(Read(), Json) ?? new AppSettings());
        }
        catch (JsonException e)
        {
            _log.LogWarning(e, "Settings file is damaged; using defaults");
            try { File.Copy(_path, _path + ".bad", overwrite: true); }
            catch (Exception copy) when (copy is IOException or UnauthorizedAccessException) { /* keeping a copy is best effort */ }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _log.LogWarning(e, "Settings file could not be read; using defaults");
            _unread = true;
        }
        return new AppSettings();
    }

    /// <summary>A virus scanner or a backup may hold the file for a moment.</summary>
    private string Read()
    {
        for (var attempt = 0; ; attempt++)
        {
            try { return File.ReadAllText(_path); }
            catch (Exception e) when (attempt < 10 && e is IOException or UnauthorizedAccessException) { Thread.Sleep(100); }
        }
    }

    /// <summary>Values the rest of the app relies on. They can only be wrong when the file was damaged or edited by hand.</summary>
    private static AppSettings Repair(AppSettings s)
    {
        var usual = new AppSettings();
        T Valid<T>(T value, T fallback) where T : struct, Enum => Enum.IsDefined(value) ? value : fallback;
        s.Theme = Valid(s.Theme, usual.Theme);
        s.Window = Valid(s.Window, usual.Window);
        s.FrequencyScale = Valid(s.FrequencyScale, usual.FrequencyScale);
        s.PerformanceMode = Valid(s.PerformanceMode, usual.PerformanceMode);
        s.Colormap ??= usual.Colormap;
        s.TimelineSensorIds = [.. (s.TimelineSensorIds ?? []).Where(id => id is not null)];
        s.FanBladeCounts = (s.FanBladeCounts ?? []).Where(p => IsBladeCount(p.Value)).ToDictionary();
        if (s.DefaultFanBladeCount is { } blades && !IsBladeCount(blades)) s.DefaultFanBladeCount = null;
        if (s.MainsFrequencyHz is not (50 or 60)) s.MainsFrequencyHz = null;
        if (s.SampleRate is < 8000 or > 384000) s.SampleRate = null;
        if (s.FftSize is < 1024 or > 65536 || !System.Numerics.BitOperations.IsPow2(s.FftSize)) s.FftSize = usual.FftSize;
        s.SpectrumSmoothingSeconds = Math.Clamp(s.SpectrumSmoothingSeconds, 0, 10);
        s.PeakHoldSeconds = Math.Clamp(s.PeakHoldSeconds, 0, 3600);
        if (!(s.DisplayFloorDb >= -200 && s.DisplayCeilingDb <= 50 && s.DisplayCeilingDb - s.DisplayFloorDb >= 10))
            (s.DisplayFloorDb, s.DisplayCeilingDb) = (usual.DisplayFloorDb, usual.DisplayCeilingDb);
        if (s.DetectionBandLowHz is < 0 or > 200000 || s.DetectionBandHighHz is <= 0 or > 200000 || s.DetectionBandLowHz >= s.DetectionBandHighHz)
            (s.DetectionBandLowHz, s.DetectionBandHighHz) = (null, null);
        s.TelemetryIntervalMs = Math.Clamp(s.TelemetryIntervalMs, 250, 5000);
        if (s.ProbePort is < 0 or > 65535) s.ProbePort = 0;
        if (s.WindowWidth is not (>= 100 and <= 20000) || s.WindowHeight is not (>= 100 and <= 20000)) (s.WindowWidth, s.WindowHeight) = (null, null);
        if (!Enum.TryParse<PageId>(s.LastPage, out var page) || !Enum.IsDefined(page)) s.LastPage = null;
        return s;

        static bool IsBladeCount(int n) => n is >= 2 and <= 99;
    }
}
