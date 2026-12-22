using System.Runtime.InteropServices;

namespace NoiseTrace.Audio.Wasapi.Interop;

/// <summary>
/// The few calls of Windows Media Foundation that are needed to decode the sound of a file (mfplat.dll, mfreadwrite.dll;
/// v-table slots from mfobjects.h and mfreadwrite.h). Every call returns its HRESULT; nothing here throws except when the
/// libraries themselves are missing, as on the "N" editions of Windows.
/// </summary>
internal static unsafe partial class MediaFoundation
{
    public const uint AllStreams = 0xFFFFFFFE, FirstAudioStream = 0xFFFFFFFD, FirstVideoStream = 0xFFFFFFFC, MediaSource = 0xFFFFFFFF;

    public const int MF_E_INVALIDMEDIATYPE = unchecked((int)0xC00D36B4);
    public const int MF_E_INVALIDSTREAMNUMBER = unchecked((int)0xC00D36B3);
    public const int MF_E_UNSUPPORTED_BYTESTREAM_TYPE = unchecked((int)0xC00D36C4);
    public const int MF_E_DRM_UNSUPPORTED = unchecked((int)0xC00D3700);
    public const int MF_E_TOPO_CODEC_NOT_FOUND = unchecked((int)0xC00D5212);

    /// <summary>Flags returned with a sample.</summary>
    [Flags]
    public enum ReadFlags { Error = 0x1, EndOfStream = 0x2, CurrentTypeChanged = 0x20 }

    // mfapi.h, mfidl.h
    public static readonly Guid MajorType = new("48eba18e-f8c9-4687-bf11-0a74c9f96a8f");
    public static readonly Guid SubType = new("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
    public static readonly Guid ChannelCount = new("37e48bf5-645e-4c5b-89de-ada9e29b696a");
    public static readonly Guid SamplesPerSecond = new("5faeeae7-0290-4c31-9e8a-c534f68d9dba");
    public static readonly Guid BytesPerSecond = new("1aab75c8-cfef-451c-ab95-ac034b8e1731");
    public static readonly Guid BitsPerSample = new("f2deb57f-40fa-4764-aa33-ed4f2d1ff669");
    public static readonly Guid Duration = new("6c990d33-bb8e-477a-8598-0d5d96fcd88a");
    public static readonly Guid AudioType = new("73647561-0000-0010-8000-00aa00389b71");
    public static readonly Guid ProtectedType = new("7b4b6fe6-9d04-4494-be14-7e0bd076c8e4");
    public static readonly Guid Float = new("00000003-0000-0010-8000-00aa00389b71");
    public static readonly Guid Vorbis = new("8d2fd10b-5841-4a6b-8905-588fec1aded9");

    private static readonly Lazy<int> Started = new(() => MFStartup(0x00020070, 1)); // MFSTARTUP_NOSOCKET: local files only

    /// <summary>Starts the platform once for the lifetime of the process.</summary>
    public static int Start() => Started.Value;

    // ---- IMFSourceReader

    public static int SetStreamSelection(nint reader, uint stream, bool selected) =>
        ((delegate* unmanaged[Stdcall]<nint, uint, int, int>)Slot(reader, 4))(reader, stream, selected ? 1 : 0);

    public static int GetNativeMediaType(nint reader, uint stream, out nint type)
    {
        fixed (nint* p = &type) return ((delegate* unmanaged[Stdcall]<nint, uint, uint, nint*, int>)Slot(reader, 5))(reader, stream, 0, p);
    }

    public static int GetCurrentMediaType(nint reader, uint stream, out nint type)
    {
        fixed (nint* p = &type) return ((delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)Slot(reader, 6))(reader, stream, p);
    }

    public static int SetCurrentMediaType(nint reader, uint stream, nint type) =>
        ((delegate* unmanaged[Stdcall]<nint, uint, nint, nint, int>)Slot(reader, 7))(reader, stream, 0, type);

    /// <summary>Decodes the next piece. <paramref name="sample"/> can be 0 although the call succeeded.</summary>
    public static int ReadSample(nint reader, uint stream, out ReadFlags flags, out nint sample)
    {
        uint actual;
        long time;
        fixed (ReadFlags* f = &flags)
        fixed (nint* s = &sample)
            return ((delegate* unmanaged[Stdcall]<nint, uint, uint, uint*, ReadFlags*, long*, nint*, int>)Slot(reader, 9))(reader, stream, 0, &actual, f, &time, s);
    }

    /// <summary>Length of the file in seconds, or NaN.</summary>
    public static double GetDuration(nint reader)
    {
        var value = stackalloc byte[24]; // PROPVARIANT
        new Span<byte>(value, 24).Clear();
        fixed (Guid* key = &Duration)
            if (((delegate* unmanaged[Stdcall]<nint, uint, Guid*, byte*, int>)Slot(reader, 12))(reader, MediaSource, key, value) < 0) return double.NaN;
        return *(ushort*)value == 21 ? *(ulong*)(value + 8) / 1e7 : double.NaN; // VT_UI8, units of 100 ns
    }

    // ---- IMFMediaType (IMFAttributes)

    public static int GetInt32(nint attributes, in Guid key)
    {
        int value = 0;
        fixed (Guid* k = &key) return ((delegate* unmanaged[Stdcall]<nint, Guid*, int*, int>)Slot(attributes, 7))(attributes, k, &value) < 0 ? 0 : value;
    }

    public static Guid GetGuid(nint attributes, in Guid key)
    {
        Guid value = default;
        fixed (Guid* k = &key) return ((delegate* unmanaged[Stdcall]<nint, Guid*, Guid*, int>)Slot(attributes, 10))(attributes, k, &value) < 0 ? default : value;
    }

    public static int SetGuid(nint attributes, in Guid key, in Guid value)
    {
        fixed (Guid* k = &key)
        fixed (Guid* v = &value) return ((delegate* unmanaged[Stdcall]<nint, Guid*, Guid*, int>)Slot(attributes, 24))(attributes, k, v);
    }

    // ---- IMFSample, IMFMediaBuffer

    /// <summary>Copies the 32-bit float samples into <paramref name="target"/>, which grows when needed, and returns their number.</summary>
    public static int CopySamples(nint sample, ref float[] target)
    {
        nint buffer;
        if (((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(sample, 41))(sample, &buffer) < 0) return 0;
        try
        {
            byte* data;
            uint length;
            if (((delegate* unmanaged[Stdcall]<nint, byte**, uint*, uint*, int>)Slot(buffer, 3))(buffer, &data, null, &length) < 0) return 0;
            var count = (int)(length / sizeof(float));
            if (target.Length < count) target = new float[count];
            new ReadOnlySpan<float>(data, count).CopyTo(target);
            ((delegate* unmanaged[Stdcall]<nint, int>)Slot(buffer, 4))(buffer);
            return count;
        }
        finally
        {
            Release(buffer);
        }
    }

    public static void Release(nint instance)
    {
        if (instance != 0) ((delegate* unmanaged[Stdcall]<nint, uint>)Slot(instance, 2))(instance);
    }

    private static nint Slot(nint instance, int index) => (*(nint**)instance)[index];

    [LibraryImport("mfplat.dll")]
    private static partial int MFStartup(uint version, uint flags);

    [LibraryImport("mfplat.dll")]
    public static partial int MFCreateMediaType(out nint type);

    [LibraryImport("mfreadwrite.dll", StringMarshalling = StringMarshalling.Utf16)]
    public static partial int MFCreateSourceReaderFromURL(string url, nint attributes, out nint reader);
}
