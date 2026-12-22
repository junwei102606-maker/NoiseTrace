using System.Collections.Concurrent;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NoiseTrace.Audio.Wasapi.Interop;
using NoiseTrace.Core;
using NoiseTrace.Core.Audio;

namespace NoiseTrace.Audio.Wasapi;

/// <summary>
/// Reads everything NoiseTrace shows about a capture endpoint. Read-only and best effort: a fact that cannot be
/// read becomes null / <see cref="Tristate.Unknown"/>, never a guess. No stream is initialised or started.
/// </summary>
internal static class EndpointInspector
{
    // PKEY_Devices_AudioDevice_RawProcessingSupported
    public static readonly PropertyKey RawProcessingSupportedKey = new(new Guid("8943b373-388c-4395-b557-bc6dbaffafdb"), 2);
    // DEVPKEY_Device_EnumeratorName: "USB", "HDAUDIO", "BTHENUM", "BTHHFENUM", "SWD" ...
    private static readonly PropertyKey EnumeratorNameKey = new(new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), 24);
    // DEVINTERFACE_AUDIO_CAPTURE
    private const string CaptureInterfaceClass = "{2eef81be-33fa-4800-9670-1cd474972c3f}";
    private const uint SysFxDisabled = 1; // ENDPOINT_SYSFX_DISABLED

    /// <summary>Exclusive-mode probing asks the driver about many formats; the answer only depends on the endpoint and its format.</summary>
    private static readonly ConcurrentDictionary<string, int[]> s_rateCache = new(StringComparer.Ordinal);

    /// <summary>Describes one endpoint. Never throws for an endpoint that is half gone; missing facts stay unknown.</summary>
    public static AudioDeviceInfo Describe(MMDevice device, string? defaultId, string? communicationsId)
    {
        var id = device.ID;
        var active = Try(() => device.State == DeviceState.Active, false);
        WaveFormat? mix = null;
        int[] rates = [];
        if (active)
        {
            try
            {
                using var client = device.CreateAudioClient();
                mix = client.MixFormat;
                rates = ProbeSampleRates(device, client, id, mix);
            }
            catch (Exception)
            {
                // Device vanished between enumeration and activation, or the driver refuses: leave the facts unknown.
            }
        }

        return new AudioDeviceInfo
        {
            Id = id,
            Name = Try(() => device.FriendlyName, null) ?? "",
            Kind = AudioSourceKind.Microphone,
            Origin = DataOrigin.Real,
            IsDefault = id == defaultId,
            IsDefaultCommunications = id == communicationsId,
            IsActive = active,
            MixFormat = WasapiFormats.ToAudioFormat(mix),
            SupportedSampleRates = rates,
            SupportsRawMode = ReadRawSupport(device),
            SystemEffectsEnabled = active ? QueryEffects(device, raw: false) : Tristate.Unknown,
            FormFactor = ReadFormFactor(device),
            InterfaceName = Try(() => device.DeviceFriendlyName, null),
        };
    }

    /// <summary>Whether the endpoint advertises RAW capture.</summary>
    public static Tristate ReadRawSupport(MMDevice device) =>
        TryRead<bool>(device, RawProcessingSupportedKey, out var supported)
            ? supported ? Tristate.Yes : Tristate.No
            : Tristate.Unknown;

    /// <summary>
    /// Whether Windows reports audio processing objects for a capture stream of category Other in the given mode.
    /// Falls back to the endpoint's "disable system effects" switch when the effect list is not available.
    /// </summary>
    public static Tristate QueryEffects(MMDevice device, bool raw)
    {
        var id = Try(() => device.ID, null);
        if (id is null) return Tristate.Unknown;
        var hr = WinRtInterop.TryGetCaptureEffects(ToDeviceInterfacePath(id),
            raw ? WinRtInterop.AudioProcessing.Raw : WinRtInterop.AudioProcessing.Default, out var effects);
        if (hr >= 0) return effects.Length > 0 ? Tristate.Yes : Tristate.No;
        return TryRead<uint>(device, PropertyKeys.PKEY_AudioEndpoint_Disable_SysFx, out var value) && value == SysFxDisabled
            ? Tristate.No
            : Tristate.Unknown;
    }

    /// <summary>Device-interface path of a capture endpoint, the id format WinRT device APIs expect.</summary>
    public static string ToDeviceInterfacePath(string endpointId) => @"\\?\SWD#MMDEVAPI#" + endpointId + "#" + CaptureInterfaceClass;

    /// <summary>Id of the default capture endpoint for a role, or null when there is none.</summary>
    public static string? DefaultEndpointId(MMDeviceEnumerator enumerator, Role role)
    {
        if (!enumerator.TryGetDefaultAudioEndpoint(DataFlow.Capture, role, out var device) || device is null) return null;
        using (device) return device.ID;
    }

    private static int[] ProbeSampleRates(MMDevice device, AudioClient client, string id, WaveFormat mix)
    {
        // Asking a Bluetooth driver for capture formats may switch the headset from music to hands-free mode.
        if (TryRead<string>(device, EnumeratorNameKey, out var bus) && bus is not null &&
            bus.StartsWith("BTH", StringComparison.OrdinalIgnoreCase))
            return [mix.SampleRate];

        var key = $"{id}|{mix.SampleRate}|{mix.Channels}|{mix.BitsPerSample}";
        if (s_rateCache.TryGetValue(key, out var cached)) return cached;
        var rates = new SortedSet<int> { mix.SampleRate };
        try
        {
            foreach (var rate in WasapiFormats.ProbeRates)
                if (WasapiFormats.FindExclusiveFormat(client, rate, mix) is not null) rates.Add(rate);
        }
        catch (Exception)
        {
            // Exclusive mode switched off for the device, or the endpoint is held by someone else right now.
            // Do not cache a partial answer.
            return [.. rates];
        }

        return s_rateCache[key] = [.. rates];
    }

    private static string? ReadFormFactor(MMDevice device) =>
        TryRead<uint>(device, PropertyKeys.PKEY_AudioEndpoint_FormFactor, out var value) && value < AudioText.FormFactors.Count
            ? AudioText.FormFactors[(int)value] // same order as the EndpointFormFactor enumeration
            : null;

    private static bool TryRead<T>(MMDevice device, PropertyKey key, out T? value)
    {
        try
        {
            return device.Properties.TryGetValue(key, out value);
        }
        catch (Exception)
        {
            value = default;
            return false;
        }
    }

    private static T Try<T>(Func<T> read, T fallback)
    {
        try
        {
            return read();
        }
        catch (Exception)
        {
            return fallback;
        }
    }
}
