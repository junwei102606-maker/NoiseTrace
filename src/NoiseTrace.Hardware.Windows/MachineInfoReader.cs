using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using NoiseTrace.Core.Hardware;
using static NoiseTrace.Hardware.Windows.Interop.NativeMethods;

namespace NoiseTrace.Hardware.Windows;

/// <summary>
/// Reads what kind of PC this is, from the registry, DXGI and kernel32. Takes a few milliseconds, needs no
/// administrator rights and reads no serial numbers.
/// </summary>
public static class MachineInfoReader
{
    private const string BiosKey = @"HARDWARE\DESCRIPTION\System\BIOS";

    /// <summary>Reads the machine description. Parts that cannot be read are left null.</summary>
    public static MachineInfo Read()
    {
        using var bios = OpenKey(BiosKey);
        var manufacturer = Clean(bios?.GetValue("SystemManufacturer") as string);
        var model = Clean(bios?.GetValue("SystemProductName") as string);
        var boardMaker = Clean(bios?.GetValue("BaseBoardManufacturer") as string);
        var board = Clean(bios?.GetValue("BaseBoardProduct") as string);
        return new MachineInfo
        {
            CpuName = ReadCpuName(),
            GpuNames = [.. GpuAdapters.Enumerate().Select(a => a.Name)],
            MotherboardName = board is null ? boardMaker : boardMaker is null ? board : $"{boardMaker} {board}",
            SystemManufacturer = manufacturer,
            SystemModel = model,
            OsDescription = ReadOsDescription(),
            TotalMemoryMegabytes = ReadTotalMemoryMegabytes(),
            HasBattery = PowerReader.Read().BatteryPresent,
            IsVirtualMachine = IsVirtualMachine(manufacturer, model, boardMaker, bios?.GetValue("BIOSVendor") as string),
        };
    }

    /// <summary>True when the firmware identifies this PC as a virtual machine.</summary>
    internal static bool IsVirtualMachine()
    {
        using var bios = OpenKey(BiosKey);
        return IsVirtualMachine(
            bios?.GetValue("SystemManufacturer") as string, bios?.GetValue("SystemProductName") as string,
            bios?.GetValue("BaseBoardManufacturer") as string, bios?.GetValue("BIOSVendor") as string);
    }

    /// <summary>
    /// Conservative virtual-machine test on firmware strings only. The CPUID hypervisor bit is useless for this: it
    /// is also set on ordinary PCs whose Windows runs on top of Hyper-V (memory integrity, WSL).
    /// </summary>
    internal static bool IsVirtualMachine(string? manufacturer, string? model, string? boardManufacturer, string? biosVendor)
    {
        // Microsoft also builds real PCs (Surface), so its name counts only together with the Hyper-V model string.
        if (Has(manufacturer, "Microsoft") && Has(model, "Virtual Machine")) return true;
        if (Has(manufacturer, "Google") && Has(model, "Google Compute Engine")) return true;
        if (Has(manufacturer, "Amazon EC2")) return true;
        foreach (var text in (string?[])[manufacturer, model, boardManufacturer, biosVendor])
            foreach (var marker in (string[])["VMware", "VirtualBox", "innotek", "QEMU", "KVM", "Xen", "Parallels", "Bochs", "BHYVE", "SeaBIOS"])
                if (SensorRoles.HasToken(text, marker)) return true;
        return false;

        static bool Has(string? text, string part) => text is not null && text.Contains(part, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Processor brand string, e.g. "Intel(R) Core(TM) i7-13700K". Null when the registry has none.</summary>
    internal static string? ReadCpuName()
    {
        using var key = OpenKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
        return Clean(key?.GetValue("ProcessorNameString") as string);
    }

    /// <summary>
    /// Collapses white space and drops the placeholders board makers leave in SMBIOS ("To Be Filled By O.E.M.").
    /// </summary>
    internal static string? Clean(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var clean = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        string[] placeholders =
        [
            "To Be Filled By O.E.M.", "Default string", "System Product Name", "System manufacturer", "System Version",
            "Not Applicable", "Not Specified", "None", "N/A", "OEM", "O.E.M.", "INVALID", "Unknown", "Undefined",
        ];
        foreach (var placeholder in placeholders)
            if (clean.Equals(placeholder, StringComparison.OrdinalIgnoreCase)) return null;
        return clean;
    }

    /// <summary>
    /// Windows product name with release and build. The registry of Windows 11 still says "Windows 10", so the
    /// product generation is taken from the build number.
    /// </summary>
    internal static string FormatOs(string? productName, string? displayVersion, int build, int revision)
    {
        var name = string.IsNullOrWhiteSpace(productName) ? "Windows" : productName.Trim();
        if (build >= 22000) name = name.Replace("Windows 10", "Windows 11", StringComparison.OrdinalIgnoreCase);
        var release = string.IsNullOrWhiteSpace(displayVersion) ? "" : " " + displayVersion.Trim();
        var number = revision > 0 ? string.Create(CultureInfo.InvariantCulture, $"{build}.{revision}") : build.ToString(CultureInfo.InvariantCulture);
        return $"{name}{release} ({number})";
    }

    private static string ReadOsDescription()
    {
        using var key = OpenKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
        return FormatOs(key?.GetValue("ProductName") as string, key?.GetValue("DisplayVersion") as string,
            Environment.OSVersion.Version.Build, key?.GetValue("UBR") as int? ?? 0);
    }

    private static long? ReadTotalMemoryMegabytes()
    {
        if (GetPhysicallyInstalledSystemMemory(out var kilobytes) && kilobytes > 0) return (long)(kilobytes / 1024);
        // Virtual machines often lack the SMBIOS table behind the call above; use what the OS can address.
        var status = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        return GlobalMemoryStatusEx(ref status) ? (long)(status.ullTotalPhys / (1024 * 1024)) : null;
    }

    private static RegistryKey? OpenKey(string path)
    {
        try
        {
            return Registry.LocalMachine.OpenSubKey(path);
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return null;
        }
    }
}
