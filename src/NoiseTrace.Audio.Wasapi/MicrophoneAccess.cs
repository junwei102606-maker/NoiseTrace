using System.Security;
using Microsoft.Win32;
using NoiseTrace.Audio.Wasapi.Interop;
using NoiseTrace.Core.Audio;

namespace NoiseTrace.Audio.Wasapi;

/// <summary>
/// Reads the Windows microphone privacy state for desktop applications without opening a device. A "No" is reliable
/// enough to warn the user up front; the final word is always E_ACCESSDENIED when a stream is opened.
/// </summary>
internal static class MicrophoneAccess
{
    private const string ConsentStore = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\microphone";

    public static Tristate Query()
    {
        var status = WinRtInterop.TryGetMicrophoneAccessStatus(out var access) >= 0 ? access : WinRtInterop.DeviceAccessStatus.Unspecified;
        if (status is WinRtInterop.DeviceAccessStatus.DeniedByUser or WinRtInterop.DeviceAccessStatus.DeniedBySystem) return Tristate.No;

        // The documented API does not cover the separate "desktop apps" switch on every Windows build. The consent store
        // behind the Settings page is undocumented, so it is only consulted for an explicit denial. Read-only.
        if (IsDenied(Registry.LocalMachine, ConsentStore) || IsDenied(Registry.CurrentUser, ConsentStore) ||
            IsDenied(Registry.CurrentUser, ConsentStore + @"\NonPackaged"))
            return Tristate.No;
        return status == WinRtInterop.DeviceAccessStatus.Allowed ? Tristate.Yes : Tristate.Unknown;
    }

    private static bool IsDenied(RegistryKey root, string path)
    {
        try
        {
            using var key = root.OpenSubKey(path, writable: false);
            return key?.GetValue("Value") is string value && value.Equals("Deny", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }
}
