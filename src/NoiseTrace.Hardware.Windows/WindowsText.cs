using System.Reflection;

namespace NoiseTrace.Hardware.Windows;

/// <summary>Localisation keys of the Windows providers (<c>Strings/hardware.windows.*.json</c>).</summary>
internal static class WindowsText
{
    private const string Prefix = "hardware.windows.detail.";

    public const string NeedsDriver = Prefix + "needs_driver";
    /// <summary>Argument 0: PawnIO version.</summary>
    public const string NeedsElevation = Prefix + "needs_elevation";
    /// <summary>Arguments: PawnIO version, Windows error code.</summary>
    public const string DriverBlocked = Prefix + "driver_blocked";
    public const string CpuNotSupported = Prefix + "cpu_not_supported";
    public const string BoardNotRecognised = Prefix + "board_not_recognised";
    /// <summary>Argument 0: GPU name.</summary>
    public const string GpuNotReported = Prefix + "gpu_not_reported";
    public const string GpuGroupFailed = Prefix + "gpu_group_failed";
    public const string NoGpu = Prefix + "no_gpu";
    public const string FanPercentNvidiaOnly = Prefix + "fan_percent_nvidia_only";
    public const string NvmlMissing = Prefix + "nvml_missing";
    /// <summary>Argument 0: NVML return code.</summary>
    public const string NvmlFailed = Prefix + "nvml_failed";
    public const string NoEnergyMeter = Prefix + "no_energy_meter";
    public const string NoPlatformMeter = Prefix + "no_platform_meter";
    /// <summary>Argument 0: PDH status in hex.</summary>
    public const string CounterMissing = Prefix + "counter_missing";
    public const string DiskTemperatureNotRead = Prefix + "disk_temperature_not_read";
    public const string RtssNotRunning = Prefix + "rtss_not_running";
    public const string RtssLayout = Prefix + "rtss_layout";
    public const string NoBattery = Prefix + "no_battery";
    /// <summary>Argument 0: Windows error code.</summary>
    public const string WindowsError = Prefix + "windows_error";
    public const string GpuOnly = Prefix + "gpu_only";

    /// <summary>Every key above (used by the string-table tests).</summary>
    public static IEnumerable<string> RequiredKeys() =>
        typeof(WindowsText).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f is { IsLiteral: true })
            .Select(f => (string)f.GetRawConstantValue()!);
}
