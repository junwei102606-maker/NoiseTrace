using System.Runtime.InteropServices;
using Microsoft.Win32;
using NoiseTrace.Core.Hardware;
using static NoiseTrace.Hardware.Windows.Interop.NativeMethods;

namespace NoiseTrace.Hardware.Windows;

/// <summary>Whether this process has administrator rights. NoiseTrace never asks for them by itself.</summary>
public static class ElevationInfo
{
    /// <summary>True when the process runs elevated.</summary>
    public static bool IsElevated { get; } = Environment.IsPrivilegedProcess;
}

/// <summary>What is known about the PawnIO driver.</summary>
public enum PawnIoState
{
    /// <summary>Not installed.</summary>
    NotInstalled,
    /// <summary>Installed; whether it can be opened is unknown because the process is not elevated.</summary>
    InstalledNotElevated,
    /// <summary>Installed and the device can be opened.</summary>
    Ready,
    /// <summary>Installed, but Windows refuses to open the device.</summary>
    Blocked,
}

/// <summary>Result of <see cref="PawnIoDetector.Detect()"/>.</summary>
/// <param name="State">Driver state.</param>
/// <param name="Version">Installed version, null when not installed.</param>
/// <param name="Win32Error">Windows error code when <paramref name="State"/> is <see cref="PawnIoState.Blocked"/>.</param>
public sealed record PawnIoStatus(PawnIoState State, string? Version = null, int Win32Error = 0);

/// <summary>
/// Finds out whether the separately installed PawnIO driver can be used. It looks at the installation record and,
/// when elevated, opens and closes the device without sending anything to it. It never installs or starts a driver.
/// </summary>
public static class PawnIoDetector
{
    private const string UninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO";
    private const uint GenericRead = 0x80000000;

    /// <summary>Detects the driver now (not cached, so a later installation is noticed).</summary>
    public static PawnIoStatus Detect() => Detect(ElevationInfo.IsElevated);

    private static PawnIoStatus Detect(bool elevated)
    {
        var version = ReadVersion(RegistryView.Registry64) ?? ReadVersion(RegistryView.Registry32);
        if (version is null) return new PawnIoStatus(PawnIoState.NotInstalled);
        if (!elevated) return new PawnIoStatus(PawnIoState.InstalledNotElevated, version);

        var handle = CreateFile(@"\\?\GLOBALROOT\Device\PawnIO", GenericRead, FILE_SHARE_READ | FILE_SHARE_WRITE, 0, OPEN_EXISTING, 0, 0);
        if (handle == INVALID_HANDLE_VALUE) return new PawnIoStatus(PawnIoState.Blocked, version, Marshal.GetLastPInvokeError());
        CloseHandle(handle);
        return new PawnIoStatus(PawnIoState.Ready, version);
    }

    private static string? ReadVersion(RegistryView view)
    {
        try
        {
            using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
            using var key = root.OpenSubKey(UninstallKey);
            return key?.GetValue("DisplayVersion") as string;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return null;
        }
    }
}

/// <summary>
/// Decides whether the sensors behind the kernel driver (CPU temperature, motherboard chip) may be switched on and,
/// if not, which reason the user is given.
/// </summary>
internal readonly record struct DriverGate(bool IsOpen, UnavailableReason Reason, string? Detail)
{
    /// <summary>The readings that only the driver can deliver.</summary>
    public static readonly SensorRole[] Roles =
    [
        SensorRole.CpuTemperature, SensorRole.CpuPower, SensorRole.CpuFanRpm,
        SensorRole.CaseFanRpm, SensorRole.PumpRpm, SensorRole.MotherboardTemperature,
    ];

    public static DriverGate Evaluate(bool isElevated, PawnIoStatus driver, bool isVirtualMachine)
    {
        if (isVirtualMachine) return new DriverGate(false, UnavailableReason.VirtualMachine, null);
        return driver.State switch
        {
            PawnIoState.NotInstalled => new DriverGate(false, UnavailableReason.NeedsDriver, WindowsText.NeedsDriver),
            PawnIoState.Blocked => new DriverGate(false, UnavailableReason.DriverBlocked,
                DetailCode.Create(WindowsText.DriverBlocked, driver.Version, driver.Win32Error)),
            PawnIoState.Ready when isElevated => new DriverGate(true, default, null),
            _ => new DriverGate(false, UnavailableReason.NeedsElevation, DetailCode.Create(WindowsText.NeedsElevation, driver.Version)),
        };
    }
}
