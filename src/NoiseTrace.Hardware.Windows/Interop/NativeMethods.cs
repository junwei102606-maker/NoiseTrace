using System.Runtime.InteropServices;

namespace NoiseTrace.Hardware.Windows.Interop;

/// <summary>
/// P/Invoke declarations. Every function here only reads state; there is deliberately no declaration that could
/// change a power setting, a device or a driver.
/// </summary>
internal static partial class NativeMethods
{
    // ------------------------------------------------------------------ kernel32

    [StructLayout(LayoutKind.Sequential)]
    internal struct SYSTEM_POWER_STATUS
    {
        public byte ACLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public uint BatteryLifeTime;
        public uint BatteryFullLifeTime;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS status);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX status);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetPhysicallyInstalledSystemMemory(out ulong totalMemoryInKilobytes);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool QueryUnbiasedInterruptTime(out ulong unbiasedTime100Ns);

    internal const uint FILE_SHARE_READ = 0x1;
    internal const uint FILE_SHARE_WRITE = 0x2;
    internal const uint OPEN_EXISTING = 3;
    internal const int ERROR_FILE_NOT_FOUND = 2;
    internal const int ERROR_PATH_NOT_FOUND = 3;
    internal const int ERROR_ACCESS_DENIED = 5;
    internal static readonly nint INVALID_HANDLE_VALUE = -1;

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    internal static partial nint CreateFile(
        string fileName, uint desiredAccess, uint shareMode, nint securityAttributes,
        uint creationDisposition, uint flagsAndAttributes, nint templateFile);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool CloseHandle(nint handle);

    // ------------------------------------------------------------------ user32

    [LibraryImport("user32.dll")]
    internal static partial nint GetForegroundWindow();

    [LibraryImport("user32.dll")]
    internal static partial uint GetWindowThreadProcessId(nint window, out uint processId);

    // ------------------------------------------------------------------ powrprof

    /// <summary>POWER_INFORMATION_LEVEL.SystemBatteryState.</summary>
    internal const int SystemBatteryState = 5;

    internal const uint BATTERY_UNKNOWN_RATE = 0x80000000;

    [StructLayout(LayoutKind.Sequential)]
    internal struct SYSTEM_BATTERY_STATE
    {
        public byte AcOnLine;
        public byte BatteryPresent;
        public byte Charging;
        public byte Discharging;
        public byte Spare1;
        public byte Spare2;
        public byte Spare3;
        public byte Tag;
        public uint MaxCapacity;
        public uint RemainingCapacity;
        public uint Rate;
        public uint EstimatedTime;
        public uint DefaultAlert1;
        public uint DefaultAlert2;
    }

    /// <summary>Returns an NTSTATUS (0 = success).</summary>
    [LibraryImport("powrprof.dll")]
    internal static partial int CallNtPowerInformation(
        int informationLevel, nint inputBuffer, uint inputBufferLength,
        out SYSTEM_BATTERY_STATE outputBuffer, uint outputBufferLength);

    internal const uint DEVICE_NOTIFY_CALLBACK = 2;
    internal const uint PBT_APMSUSPEND = 0x0004;
    internal const uint PBT_APMRESUMESUSPEND = 0x0007;
    internal const uint PBT_APMRESUMEAUTOMATIC = 0x0012;
    internal const uint PBT_POWERSETTINGCHANGE = 0x8013;

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct DEVICE_NOTIFY_SUBSCRIBE_PARAMETERS
    {
        /// <summary>ULONG CALLBACK(PVOID Context, ULONG Type, PVOID Setting).</summary>
        public delegate* unmanaged[Stdcall]<nint, uint, nint, uint> Callback;
        public nint Context;
    }

    /// <summary>Header of POWERBROADCAST_SETTING; <c>DataLength</c> bytes of data follow.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct POWERBROADCAST_SETTING
    {
        public Guid PowerSetting;
        public uint DataLength;
    }

    /// <summary>Subscribes to changes of one power setting. Returns a Win32 error code (0 = success).</summary>
    [LibraryImport("powrprof.dll")]
    internal static partial uint PowerSettingRegisterNotification(
        in Guid settingGuid, uint flags, in DEVICE_NOTIFY_SUBSCRIBE_PARAMETERS recipient, out nint registrationHandle);

    [LibraryImport("powrprof.dll")]
    internal static partial uint PowerSettingUnregisterNotification(nint registrationHandle);

    /// <summary>Subscribes to suspend / resume. Returns a Win32 error code (0 = success).</summary>
    [LibraryImport("powrprof.dll")]
    internal static partial uint PowerRegisterSuspendResumeNotification(
        uint flags, in DEVICE_NOTIFY_SUBSCRIBE_PARAMETERS recipient, out nint registrationHandle);

    [LibraryImport("powrprof.dll")]
    internal static partial uint PowerUnregisterSuspendResumeNotification(nint registrationHandle);

    // ------------------------------------------------------------------ pdh

    internal const uint PDH_MORE_DATA = 0x800007D2;
    internal const uint PDH_NO_DATA = 0x800007D5;
    internal const uint PDH_CSTATUS_VALID_DATA = 0x00000000;
    internal const uint PDH_CSTATUS_NEW_DATA = 0x00000001;
    internal const uint PDH_CSTATUS_INVALID_DATA = 0xC0000BBA;
    internal const uint PDH_CSTATUS_NO_OBJECT = 0xC0000BB8;
    internal const uint PDH_CSTATUS_NO_COUNTER = 0xC0000BB9;
    internal const uint PDH_FMT_DOUBLE = 0x00000200;
    internal const uint PDH_FMT_NOCAP100 = 0x00008000;

    /// <summary>PDH_FMT_COUNTERVALUE: a status followed by a union whose widest member is 8 bytes.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 16)]
    internal struct PDH_FMT_COUNTERVALUE
    {
        [FieldOffset(0)] public uint CStatus;
        [FieldOffset(8)] public double DoubleValue;
    }

    /// <summary>PDH_FMT_COUNTERVALUE_ITEM_W.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct PDH_FMT_COUNTERVALUE_ITEM
    {
        public char* Name;
        public PDH_FMT_COUNTERVALUE Value;
    }

    [LibraryImport("pdh.dll", EntryPoint = "PdhOpenQueryW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial uint PdhOpenQuery(string? dataSource, nint userData, out nint query);

    [LibraryImport("pdh.dll", EntryPoint = "PdhAddEnglishCounterW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial uint PdhAddEnglishCounter(nint query, string fullCounterPath, nint userData, out nint counter);

    [LibraryImport("pdh.dll")]
    internal static partial uint PdhCollectQueryData(nint query);

    [LibraryImport("pdh.dll")]
    internal static partial uint PdhGetFormattedCounterValue(nint counter, uint format, out uint type, out PDH_FMT_COUNTERVALUE value);

    [LibraryImport("pdh.dll", EntryPoint = "PdhGetFormattedCounterArrayW")]
    internal static unsafe partial uint PdhGetFormattedCounterArray(
        nint counter, uint format, ref uint bufferSize, out uint itemCount, PDH_FMT_COUNTERVALUE_ITEM* itemBuffer);

    [LibraryImport("pdh.dll")]
    internal static partial uint PdhCloseQuery(nint query);

    // ------------------------------------------------------------------ dxgi

    internal const uint DXGI_ADAPTER_FLAG_SOFTWARE = 2;
    internal const int DXGI_ERROR_NOT_FOUND = unchecked((int)0x887A0002);

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct DXGI_ADAPTER_DESC1
    {
        public fixed char Description[128];
        public uint VendorId;
        public uint DeviceId;
        public uint SubSysId;
        public uint Revision;
        public nuint DedicatedVideoMemory;
        public nuint DedicatedSystemMemory;
        public nuint SharedSystemMemory;
        public uint AdapterLuidLow;
        public int AdapterLuidHigh;
        public uint Flags;
    }

    /// <summary>Creates an IDXGIFactory1. Returns an HRESULT.</summary>
    [LibraryImport("dxgi.dll")]
    internal static partial int CreateDXGIFactory1(in Guid riid, out nint factory);

    // ------------------------------------------------------------------ d3dkmt (documented in d3dkmthk.h)

    internal const int KMTQAITYPE_ADAPTERTYPE = 15;

    /// <summary>D3DKMT_ADAPTERTYPE.IndirectDisplayDevice: a virtual screen that borrows the name of the GPU rendering it.</summary>
    internal const uint ADAPTERTYPE_INDIRECT_DISPLAY = 1u << 6;

    [StructLayout(LayoutKind.Sequential)]
    internal struct D3DKMT_OPENADAPTERFROMLUID
    {
        public uint LuidLow;
        public int LuidHigh;
        public uint Adapter;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct D3DKMT_QUERYADAPTERINFO
    {
        public uint Adapter;
        public int Type;
        public nint PrivateDriverData;
        public uint PrivateDriverDataSize;
    }

    /// <summary>Returns an NTSTATUS (0 = success).</summary>
    [LibraryImport("gdi32.dll")]
    internal static partial int D3DKMTOpenAdapterFromLuid(ref D3DKMT_OPENADAPTERFROMLUID request);

    [LibraryImport("gdi32.dll")]
    internal static partial int D3DKMTQueryAdapterInfo(in D3DKMT_QUERYADAPTERINFO request);

    [LibraryImport("gdi32.dll")]
    internal static partial int D3DKMTCloseAdapter(in uint adapter);
}
