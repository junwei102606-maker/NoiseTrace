using System.Runtime.InteropServices;

namespace NoiseTrace.Audio.Wasapi.Interop;

/// <summary>
/// Multimedia Class Scheduler Service registration for the capture thread. NoiseTrace captures while stress
/// tests saturate every core; without MMCSS the capture thread is starved and the stream glitches.
/// This only changes the scheduling class of the calling thread, nothing system-wide.
/// </summary>
internal static partial class Mmcss
{
    /// <summary>Registers the calling thread with the given MMCSS task. Returns 0 when the service refused.</summary>
    public static nint Enter(string taskName)
    {
        try
        {
            uint taskIndex = 0;
            return AvSetMmThreadCharacteristicsW(taskName, ref taskIndex);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return 0;
        }
    }

    /// <summary>Reverts a registration made with <see cref="Enter"/> on the same thread.</summary>
    public static void Leave(nint handle)
    {
        if (handle == 0) return;
        try
        {
            AvRevertMmThreadCharacteristics(handle);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
        }
    }

    [LibraryImport("avrt.dll", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial nint AvSetMmThreadCharacteristicsW(string taskName, ref uint taskIndex);

    [LibraryImport("avrt.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AvRevertMmThreadCharacteristics(nint avrtHandle);
}
