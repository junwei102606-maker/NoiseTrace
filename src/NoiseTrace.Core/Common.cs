using System.Diagnostics;

namespace NoiseTrace.Core;

/// <summary>
/// Where a piece of data came from. NoiseTrace must never let simulated data pass as a real measurement:
/// every source, sample stream, session and report carries this flag and the UI must surface it.
/// </summary>
public enum DataOrigin
{
    /// <summary>Captured from real hardware (a microphone, a real sensor).</summary>
    Real = 0,
    /// <summary>Produced by the built-in simulator (Demo Mode or automated tests).</summary>
    Simulated = 1,
    /// <summary>Loaded from a file supplied by the user (e.g. an imported WAV).</summary>
    Imported = 2,
}

/// <summary>
/// The single time base of the application: seconds on a monotonic clock (QueryPerformanceCounter on Windows).
/// Audio blocks, telemetry samples and user markers are all stamped on this clock, then converted to
/// session-relative seconds by the recording engine. Wall-clock time is only used for display.
/// </summary>
public interface IClock
{
    /// <summary>Monotonic seconds since this clock's origin.</summary>
    double Now { get; }

    /// <summary>Wall-clock time, for display and file metadata only.</summary>
    DateTimeOffset UtcNow { get; }
}

/// <inheritdoc />
public sealed class MonotonicClock : IClock
{
    /// <summary>Process-wide clock. Everything that produces timestamps should use this instance.</summary>
    public static MonotonicClock Shared { get; } = new();

    private readonly long _originTicks = Stopwatch.GetTimestamp();

    public double Now => (Stopwatch.GetTimestamp() - _originTicks) / (double)Stopwatch.Frequency;

    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;

    /// <summary>Converts a raw <see cref="Stopwatch.GetTimestamp"/> value to clock seconds.</summary>
    public double FromStopwatchTicks(long stopwatchTicks) =>
        (stopwatchTicks - _originTicks) / (double)Stopwatch.Frequency;

    /// <summary>
    /// Converts a WASAPI "QPC position" (performance-counter time expressed in 100 ns units, as returned by
    /// IAudioCaptureClient::GetBuffer) to clock seconds.
    /// </summary>
    public double FromQpcHundredNanoseconds(long qpc100Ns) =>
        qpc100Ns / 1e7 - _originTicks / (double)Stopwatch.Frequency;
}

/// <summary>A clock that only advances when told to. For deterministic tests and offline re-analysis.</summary>
public sealed class ManualClock : IClock
{
    private double _now;
    private DateTimeOffset _utc;

    public ManualClock(double start = 0, DateTimeOffset? utcStart = null)
    {
        _now = start;
        _utc = utcStart ?? new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    }

    public double Now => _now;
    public DateTimeOffset UtcNow => _utc;

    public void Advance(double seconds)
    {
        _now += seconds;
        _utc = _utc.AddSeconds(seconds);
    }

    public void Set(double seconds)
    {
        _utc = _utc.AddSeconds(seconds - _now);
        _now = seconds;
    }
}

/// <summary>Conversions between linear amplitude/power and decibels, with a floor instead of -infinity.</summary>
public static class Db
{
    /// <summary>Lowest level NoiseTrace reports. Anything quieter is clamped here (digital silence).</summary>
    public const float Floor = -160f;

    public static float FromAmplitude(double amplitude) =>
        amplitude <= 1e-8 ? Floor : (float)(20.0 * Math.Log10(amplitude));

    public static float FromPower(double power) =>
        power <= 1e-16 ? Floor : (float)(10.0 * Math.Log10(power));

    public static double ToAmplitude(double db) => Math.Pow(10.0, db / 20.0);

    public static double ToPower(double db) => Math.Pow(10.0, db / 10.0);
}

/// <summary>Product-wide constants.</summary>
public static class AppInfo
{
    public const string Name = "NoiseTrace";
    public const string TaglineEn = "Hear the noise. Trace the source.";
    public const string TaglineZh = "听见异响，追踪来源。";
    public const string SessionFileExtension = ".ntsession";
    public const int SessionFormatVersion = 1;

    /// <summary>Informational version of the running build (from the assembly), e.g. "0.9.0".</summary>
    public static string Version { get; } = ReadVersion();

    private static string ReadVersion()
    {
        var asm = System.Reflection.Assembly.GetEntryAssembly() ?? typeof(AppInfo).Assembly;
        var info = (System.Reflection.AssemblyInformationalVersionAttribute?)Attribute.GetCustomAttribute(
            asm, typeof(System.Reflection.AssemblyInformationalVersionAttribute));
        var v = info?.InformationalVersion ?? asm.GetName().Version?.ToString(3) ?? "0.0.0";
        var plus = v.IndexOf('+');
        return plus > 0 ? v[..plus] : v;
    }
}
