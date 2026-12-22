using System.Runtime.InteropServices;

namespace NoiseTrace.Audio.Wasapi.Interop;

/// <summary>
/// Minimal hand-written access to the two WinRT APIs this assembly needs, so that the project can stay on the
/// plain <c>net10.0</c> target instead of pulling the whole Windows SDK projection (and forcing a Windows-specific
/// target framework on every project that references it).
/// <para>
/// Interface ids and v-table slots were taken from the system metadata (Windows.Devices.winmd, Windows.Media.winmd);
/// slots 0-5 are IUnknown + IInspectable. Every call is defensive: any failure HRESULT is returned to the caller,
/// nothing throws for an API that is missing on an older Windows build.
/// </para>
/// </summary>
internal static unsafe partial class WinRtInterop
{
    private const string DeviceAccessInformationClass = "Windows.Devices.Enumeration.DeviceAccessInformation";
    private const string AudioEffectsManagerClass = "Windows.Media.Effects.AudioEffectsManager";

    // Windows.Devices.Enumeration.IDeviceAccessInformationStatics
    private static readonly Guid IID_IDeviceAccessInformationStatics = new("574bd3d3-5f30-45cd-8a94-724fe5973084");
    // Windows.Media.Effects.IAudioEffectsManagerStatics
    private static readonly Guid IID_IAudioEffectsManagerStatics = new("66406c04-86fa-47cc-a315-f489d8c3fe10");

    private const int DeviceClassAudioCapture = 1;   // Windows.Devices.Enumeration.DeviceClass.AudioCapture
    private const int MediaCategoryOther = 0;        // Windows.Media.Capture.MediaCategory.Other
    private const int MaxEffectsPerEndpoint = 64;

    private static int s_mtaInitialised;

    /// <summary>Values of Windows.Devices.Enumeration.DeviceAccessStatus.</summary>
    internal enum DeviceAccessStatus
    {
        Unspecified = 0,
        Allowed = 1,
        DeniedByUser = 2,
        DeniedBySystem = 3,
    }

    /// <summary>Values of Windows.Media.AudioProcessing.</summary>
    internal enum AudioProcessing
    {
        Default = 0,
        Raw = 1,
    }

    /// <summary>
    /// DeviceAccessInformation.CreateFromDeviceClass(DeviceClass.AudioCapture).CurrentStatus.
    /// Returns the HRESULT of the first failing step (0 on success).
    /// </summary>
    public static int TryGetMicrophoneAccessStatus(out DeviceAccessStatus status)
    {
        status = DeviceAccessStatus.Unspecified;
        var hr = GetActivationFactory(DeviceAccessInformationClass, in IID_IDeviceAccessInformationStatics, out var factory);
        if (hr < 0) return hr;
        nint info = 0;
        try
        {
            // [8] HRESULT CreateFromDeviceClass(DeviceClass deviceClass, IDeviceAccessInformation** value)
            hr = ((delegate* unmanaged[Stdcall]<nint, int, nint*, int>)Slot(factory, 8))(factory, DeviceClassAudioCapture, &info);
            if (hr < 0 || info == 0) return hr < 0 ? hr : E_POINTER;
            int value;
            // [8] HRESULT get_CurrentStatus(DeviceAccessStatus* value)
            hr = ((delegate* unmanaged[Stdcall]<nint, int*, int>)Slot(info, 8))(info, &value);
            if (hr < 0) return hr;
            status = value is >= 0 and <= 3 ? (DeviceAccessStatus)value : DeviceAccessStatus.Unspecified;
            return 0;
        }
        finally
        {
            Release(info);
            Release(factory);
        }
    }

    /// <summary>
    /// AudioEffectsManager.CreateAudioCaptureEffectsManager(deviceInterfaceId, MediaCategory.Other, mode)
    /// .GetAudioCaptureEffects(), returned as Windows.Media.Effects.AudioEffectType values.
    /// Returns the HRESULT of the first failing step (0 on success).
    /// </summary>
    public static int TryGetCaptureEffects(string deviceInterfaceId, AudioProcessing mode, out int[] effectTypes)
    {
        effectTypes = [];
        var hr = GetActivationFactory(AudioEffectsManagerClass, in IID_IAudioEffectsManagerStatics, out var factory);
        if (hr < 0) return hr;
        nint deviceId = 0, manager = 0, view = 0;
        try
        {
            hr = WindowsCreateString(deviceInterfaceId, (uint)deviceInterfaceId.Length, out deviceId);
            if (hr < 0) return hr;
            // [9] HRESULT CreateAudioCaptureEffectsManager(HSTRING deviceId, MediaCategory category, AudioProcessing mode,
            //                                              IAudioCaptureEffectsManager** value)
            hr = ((delegate* unmanaged[Stdcall]<nint, nint, int, int, nint*, int>)Slot(factory, 9))(
                factory, deviceId, MediaCategoryOther, (int)mode, &manager);
            if (hr < 0 || manager == 0) return hr < 0 ? hr : E_POINTER;
            // [8] HRESULT GetAudioCaptureEffects(IVectorView<AudioEffect>** effects)
            hr = ((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(manager, 8))(manager, &view);
            if (hr < 0 || view == 0) return hr < 0 ? hr : E_POINTER;
            uint count;
            // IVectorView<T>: [6] GetAt(uint index, T* value), [7] get_Size(uint* value)
            hr = ((delegate* unmanaged[Stdcall]<nint, uint*, int>)Slot(view, 7))(view, &count);
            if (hr < 0) return hr;
            count = Math.Min(count, MaxEffectsPerEndpoint);
            var result = new int[count];
            for (uint i = 0; i < count; i++)
            {
                nint effect = 0;
                hr = ((delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)Slot(view, 6))(view, i, &effect);
                if (hr < 0 || effect == 0) return hr < 0 ? hr : E_POINTER;
                try
                {
                    int type;
                    // IAudioEffect: [6] HRESULT get_AudioEffectType(AudioEffectType* value)
                    hr = ((delegate* unmanaged[Stdcall]<nint, int*, int>)Slot(effect, 6))(effect, &type);
                    if (hr < 0) return hr;
                    result[i] = type;
                }
                finally
                {
                    Release(effect);
                }
            }

            effectTypes = result;
            return 0;
        }
        finally
        {
            Release(view);
            Release(manager);
            if (deviceId != 0) WindowsDeleteString(deviceId);
            Release(factory);
        }
    }

    private const int E_POINTER = unchecked((int)0x80004003);

    private static int GetActivationFactory(string className, in Guid iid, out nint factory)
    {
        factory = 0;
        EnsureMultithreadedApartment();
        var hr = WindowsCreateString(className, (uint)className.Length, out var classId);
        if (hr < 0) return hr;
        try
        {
            hr = RoGetActivationFactory(classId, in iid, out factory);
            return hr < 0 || factory != 0 ? hr : E_POINTER;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return ex.HResult < 0 ? ex.HResult : unchecked((int)0x80004001); // E_NOTIMPL
        }
        finally
        {
            WindowsDeleteString(classId);
        }
    }

    /// <summary>
    /// WinRT activation needs an initialised apartment on the calling thread. Keeping one MTA reference for the
    /// lifetime of the process makes every thread that has not chosen an apartment an implicit MTA member.
    /// </summary>
    private static void EnsureMultithreadedApartment()
    {
        if (Volatile.Read(ref s_mtaInitialised) != 0) return;
        try
        {
            if (CoIncrementMTAUsage(out _) >= 0) Volatile.Write(ref s_mtaInitialised, 1);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            // Pre-Windows 8: RoGetActivationFactory will fail as well and the caller reports "unknown".
        }
    }

    private static nint Slot(nint instance, int index) => (*(nint**)instance)[index];

    private static void Release(nint instance)
    {
        if (instance != 0) ((delegate* unmanaged[Stdcall]<nint, uint>)Slot(instance, 2))(instance);
    }

    [LibraryImport("combase.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int WindowsCreateString(string sourceString, uint length, out nint hstring);

    [LibraryImport("combase.dll")]
    private static partial int WindowsDeleteString(nint hstring);

    [LibraryImport("combase.dll")]
    private static partial int RoGetActivationFactory(nint activatableClassId, in Guid iid, out nint factory);

    [LibraryImport("combase.dll")]
    private static partial int CoIncrementMTAUsage(out nint cookie);
}
