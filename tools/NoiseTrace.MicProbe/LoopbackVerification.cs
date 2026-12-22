using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NoiseTrace.Audio;
using NoiseTrace.Audio.Wasapi;
using NoiseTrace.Core.Audio;

namespace NoiseTrace.MicProbe;

/// <summary>
/// Lets the production capture source record what an output device plays, to check timestamps, conversion and
/// start/stop against a real driver on a PC without a microphone. For MicProbe and the tests only: it uses internals
/// of NoiseTrace.Audio.Wasapi that the application cannot reach, and is never a noise source.
/// </summary>
internal sealed class LoopbackBackend(string outputDeviceId) : ICaptureBackend
{
    public event Action<DeviceSignals>? Signalled
    {
        add { }
        remove { }
    }

    /// <summary>Id of the default playback device, or null when there is none.</summary>
    public static string? DefaultOutput()
    {
        using var enumerator = new MMDeviceEnumerator();
        return Default(enumerator, Role.Console);
    }

    /// <summary>Active playback devices that are not the default for any role, virtual ones first.</summary>
    public static IReadOnlyList<string> NonDefaultOutputs()
    {
        using var enumerator = new MMDeviceEnumerator();
        var defaults = new[] { Role.Console, Role.Multimedia, Role.Communications }.Select(role => Default(enumerator, role)).ToHashSet();
        using var outputs = enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active);
        return [.. outputs.OrderBy(d => d.FriendlyName.Contains("Stream", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .Select(d => d.ID).Where(id => !defaults.Contains(id))];
    }

    public string? GetDefaultDeviceId() => outputDeviceId;

    public bool IsActive(string deviceId) => true;

    public ICaptureStream Open(string? deviceId, AudioCaptureOptions options)
    {
        using var enumerator = new MMDeviceEnumerator();
        var device = enumerator.GetDevice(outputDeviceId);
        try
        {
            var info = EndpointInspector.Describe(device, null, null);
            return WasapiCaptureStream.Open(device, info with { Name = "Loopback of " + info.Name }, options, loopback: true);
        }
        catch
        {
            device.Dispose();
            throw;
        }
    }

    public void Renew()
    {
    }

    public void Dispose()
    {
    }

    private static string? Default(MMDeviceEnumerator enumerator, Role role)
    {
        if (!enumerator.TryGetDefaultAudioEndpoint(DataFlow.Render, role, out var device) || device is null) return null;
        using (device) return device.ID;
    }
}

/// <summary>Renders a sine in shared mode; loopback delivers packets only while something is being rendered.</summary>
internal sealed class QuietTone : IDisposable
{
    private readonly ManualResetEvent _stop = new(false);
    private readonly MMDevice _device;
    private readonly AudioClient _client;
    private readonly AudioRenderClient _render;
    private readonly SampleFormat _format;
    private readonly Thread _thread;
    private readonly int _capacity;
    private readonly double _frequency;
    private readonly double _amplitude;
    private long _position;

    /// <exception cref="NotSupportedException">The output does not mix in 32-bit float.</exception>
    public QuietTone(string outputDeviceId, double frequency, double amplitude)
    {
        (_frequency, _amplitude) = (frequency, amplitude);
        using var enumerator = new MMDeviceEnumerator();
        _device = enumerator.GetDevice(outputDeviceId);
        _client = _device.CreateAudioClient();
        var mix = _client.MixFormat;
        if (!WasapiFormats.TryDescribe(mix, out _format) || _format.Encoding != SampleEncoding.IeeeFloat || _format.BitsPerSample != 32)
        {
            _client.Dispose();
            _device.Dispose();
            throw new NotSupportedException($"The output uses an unusual mix format ({mix}).");
        }

        _client.Initialize(AudioClientShareMode.Shared, AudioClientStreamFlags.None, 2_000_000, 0, mix, Guid.Empty);
        _render = _client.AudioRenderClient;
        _capacity = _client.BufferSize;
        Fill();
        _client.Start();
        _thread = new Thread(Run) { IsBackground = true, Name = "Loopback test tone" };
        _thread.Start();
    }

    public void Dispose()
    {
        _stop.Set();
        _thread.Join(2000);
        _client.Stop();
        _render.Dispose();
        _client.Dispose();
        _device.Dispose();
        _stop.Dispose();
    }

    private void Run()
    {
        while (!_stop.WaitOne(20)) Fill();
    }

    private void Fill()
    {
        var frames = _capacity - _client.CurrentPadding;
        if (frames <= 0) return;
        var buffer = _render.GetBuffer(frames);
        var data = new float[frames * _format.Channels];
        for (var i = 0; i < data.Length; i++)
            data[i] = (float)(_amplitude * Math.Sin(2 * Math.PI * _frequency * (_position + i / _format.Channels) / _format.SampleRate));
        Marshal.Copy(data, 0, buffer, data.Length);
        _render.ReleaseBuffer(frames, AudioClientBufferFlags.None);
        _position += frames;
    }
}
