using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NoiseTrace.Audio.Wasapi.Interop;
using NoiseTrace.Core;
using NoiseTrace.Core.Audio;

namespace NoiseTrace.Audio.Wasapi;

/// <summary>
/// An event-driven WASAPI capture stream on one endpoint with its own capture thread (MMCSS "Pro Audio").
/// The thread drains every waiting packet, converts it to mono float in a preallocated buffer and hands it on;
/// nothing is allocated per packet. The thread also owns the teardown of the audio client, so a subscriber that
/// blocks can never cause the COM objects to be released underneath it.
/// </summary>
internal sealed unsafe class WasapiCaptureStream : ICaptureStream
{
    /// <summary>
    /// Lower bound for the shared-mode buffer. The buffer is only headroom for scheduling stalls: capture latency is
    /// the distance between the engine's write position and our read position, not the buffer size.
    /// </summary>
    private const int MinSharedBufferMs = 200;
    private const int MaxSharedBufferMs = 2000;
    private const int WaitMilliseconds = 200;
    private const double LatencySmoothing = 0.05;
    private static readonly TimeSpan JoinTimeout = TimeSpan.FromSeconds(2);

    private readonly MMDevice _device;
    private readonly AudioClient _client;
    private readonly AudioCaptureClient _capture;
    private readonly AutoResetEvent _packetReady;
    private readonly AudioEndpointVolume? _volume;
    private readonly SampleFormat _format;
    private readonly PacketTimeline _timeline;
    private readonly TaskCompletionSource<Exception?> _ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly bool _exclusive;
    private readonly int _channel;
    private float[] _mono;
    private CapturePacketHandler? _handler;
    private Thread? _thread;
    private double _lastPacketTime;
    private double _latencySeconds;
    private bool _latencyMeasured;
    private volatile bool _stopRequested;
    private int _disposed;
    private int _released;

    private WasapiCaptureStream(MMDevice device, AudioDeviceInfo info, OpenedClient opened, AudioCaptureOptions options)
    {
        _device = device;
        _client = opened.Client;
        _capture = opened.Capture;
        _packetReady = opened.PacketReady;
        _format = opened.Format;
        _exclusive = options.ExclusiveMode;
        _timeline = new PacketTimeline(_format.SampleRate);
        _mono = new float[Math.Max(opened.BufferFrames, 1024)];
        _latencySeconds = opened.InitialLatencySeconds;
        _lastPacketTime = MonotonicClock.Shared.Now;
        Device = info;
        Format = _format.ToAudioFormat();
        RawModeActive = opened.Raw ? Tristate.Yes : Tristate.No;
        // An exclusive stream bypasses the Windows audio engine, and with it every system effect.
        SystemEffectsEnabled = _exclusive ? Tristate.No : EndpointInspector.QueryEffects(device, opened.Raw);
        _channel = options.Channel >= 0 && options.Channel < _format.Channels ? options.Channel : SampleConverter.AverageChannels;
        Note = DescribeDeviations(options);
        try
        {
            _volume = device.AudioEndpointVolume;
            _volume.OnVolumeNotification += OnVolumeNotification;
        }
        catch (Exception)
        {
            _volume = null; // no volume control on this endpoint: the status fields stay null
        }
    }

    public AudioDeviceInfo Device { get; }
    public AudioFormat Format { get; }
    public Tristate RawModeActive { get; }
    public Tristate SystemEffectsEnabled { get; }
    public string? Note { get; }
    public double LatencyMs => Math.Max(0, Volatile.Read(ref _latencySeconds) * 1000.0); // some drivers stamp slightly ahead
    public double SecondsSinceLastPacket => MonotonicClock.Shared.Now - Volatile.Read(ref _lastPacketTime);
    public Task<Exception?> Ended => _ended.Task;

    public event Action? VolumeChanged;

    /// <summary>
    /// Opens <paramref name="device"/>. On success the stream owns the device object; on failure the caller keeps it.
    /// RAW is attempted unless the endpoint says it has none, and dropped when the driver refuses it after all.
    /// </summary>
    /// <param name="device">Endpoint to open.</param>
    /// <param name="info">Its description.</param>
    /// <param name="options">Capture options.</param>
    /// <param name="loopback">
    /// Record what an output endpoint plays. Verification only (MicProbe and the tests), for PCs without a microphone; shared mode without RAW.
    /// </param>
    public static WasapiCaptureStream Open(MMDevice device, AudioDeviceInfo info, AudioCaptureOptions options, bool loopback = false)
    {
        if (loopback)
            return new WasapiCaptureStream(device, info, OpenShared(device, options, raw: false, AudioClientStreamFlags.Loopback), options);

        var raw = options.PreferRaw && info.SupportsRawMode != Tristate.No;
        OpenedClient opened;
        try
        {
            opened = OpenClient(device, options, raw);
        }
        catch (Exception ex) when (raw && MayBeCausedByRaw(ex.HResult))
        {
            opened = OpenClient(device, options, raw: false);
        }

        return new WasapiCaptureStream(device, info, opened, options);
    }

    public EndpointVolumeState ReadVolume()
    {
        if (_volume is null) return default;
        return new EndpointVolumeState(
            Read(static v => v.MasterVolumeLevelScalar), Read(static v => v.MasterVolumeLevel), Read(static v => v.Mute));

        T? Read<T>(Func<AudioEndpointVolume, T> read) where T : struct
        {
            try
            {
                return read(_volume);
            }
            catch (Exception)
            {
                return null;
            }
        }
    }

    public void Begin(CapturePacketHandler handler)
    {
        _handler = handler;
        Volatile.Write(ref _lastPacketTime, MonotonicClock.Shared.Now);
        _thread = new Thread(CaptureThread)
        {
            IsBackground = true,
            Name = "NoiseTrace microphone capture",
            Priority = ThreadPriority.Highest, // effective only if MMCSS refuses the registration
        };
        _thread.Start();
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _stopRequested = true;
        if (_volume is not null) _volume.OnVolumeNotification -= OnVolumeNotification;
        var thread = _thread;
        if (thread is null)
        {
            Release();
            _ended.TrySetResult(null);
            return;
        }

        try
        {
            _packetReady.Set();
        }
        catch (ObjectDisposedException)
        {
            return; // the thread has already ended and cleaned up
        }

        if (thread != Thread.CurrentThread) thread.Join(JoinTimeout); // on timeout the thread cleans up when its handler returns
    }

    private void CaptureThread()
    {
        Exception? error = null;
        var mmcss = Mmcss.Enter("Pro Audio");
        try
        {
            while (!_stopRequested)
            {
                var signalled = _packetReady.WaitOne(WaitMilliseconds);
                if (_stopRequested) break;
                // Shared mode also looks without a signal: that is how a vanished device is noticed when events stop.
                if (_exclusive)
                {
                    if (signalled) DrainExclusive();
                }
                else
                {
                    DrainShared();
                }
            }
        }
        catch (Exception ex)
        {
            error = ex;
        }
        finally
        {
            Mmcss.Leave(mmcss);
            Release();
            _ended.TrySetResult(error);
        }
    }

    private void DrainShared()
    {
        while (!_stopRequested && _capture.GetNextPacketSize() > 0)
            if (!ReadPacket()) return;
    }

    private void DrainExclusive()
    {
        // GetNextPacketSize is specified for shared mode only; GetBuffer reports "empty" through a zero frame count.
        while (!_stopRequested && ReadPacket())
        {
        }
    }

    private bool ReadPacket()
    {
        var buffer = _capture.GetBuffer(out var frames, out var packetFlags, out var devicePosition, out var qpcPosition);
        if (frames <= 0) return false;
        double timestamp;
        AudioBlockFlags flags;
        try
        {
            var now = MonotonicClock.Shared.Now;
            Volatile.Write(ref _lastPacketTime, now);
            var deviceTime = qpcPosition > 0 ? MonotonicClock.Shared.FromQpcHundredNanoseconds(qpcPosition) : double.NaN;
            timestamp = _timeline.Stamp(deviceTime, devicePosition, frames, packetFlags, now, out flags);
            TrackLatency(now - timestamp);

            if (_mono.Length < frames) _mono = new float[frames]; // cannot happen for a conforming driver
            if ((packetFlags & AudioClientBufferFlags.Silent) != 0 || buffer == 0)
            {
                _mono.AsSpan(0, frames).Clear(); // the buffer content is undefined for silent packets
                flags |= AudioBlockFlags.Silent;
            }
            else
            {
                SampleConverter.ToMono(new ReadOnlySpan<byte>((void*)buffer, frames * _format.BytesPerFrame), in _format, _mono, _channel);
            }
        }
        finally
        {
            _capture.ReleaseBuffer(frames); // before the handlers run, so a slow one does not hold the device buffer
        }

        _handler!(new ReadOnlyMemory<float>(_mono, 0, frames), timestamp, flags);
        return true;
    }

    private void TrackLatency(double age)
    {
        if (!_latencyMeasured)
        {
            _latencyMeasured = true;
            Volatile.Write(ref _latencySeconds, age);
            return;
        }

        Volatile.Write(ref _latencySeconds, _latencySeconds + LatencySmoothing * (age - _latencySeconds));
    }

    private void OnVolumeNotification(AudioVolumeNotificationData data) => VolumeChanged?.Invoke();

    private void Release()
    {
        if (Interlocked.Exchange(ref _released, 1) != 0) return;
        Quietly(_client.Stop);
        Quietly(_capture.Dispose);
        Quietly(_client.Dispose);
        Quietly(_device.Dispose); // owns the endpoint volume object
        _packetReady.Dispose();
    }

    private string? DescribeDeviations(AudioCaptureOptions options)
    {
        List<string>? notes = null;
        if (!_exclusive && options.SampleRate is { } rate && rate != _format.SampleRate)
            (notes ??= []).Add($"{rate} Hz was requested, but shared mode always runs at the Windows default format ({_format.SampleRate} Hz).");
        if (options.Channel >= _format.Channels)
            (notes ??= []).Add($"Channel {options.Channel + 1} was requested, but the stream has {_format.Channels}; all channels are averaged.");
        return notes is null ? null : string.Join(" ", notes);
    }

    private static OpenedClient OpenClient(MMDevice device, AudioCaptureOptions options, bool raw) =>
        options.ExclusiveMode ? OpenExclusive(device, options, raw) : OpenShared(device, options, raw);

    private static OpenedClient OpenShared(MMDevice device, AudioCaptureOptions options, bool raw,
        AudioClientStreamFlags extraFlags = AudioClientStreamFlags.None)
    {
        var client = CreateClient(device, raw);
        try
        {
            var mix = client.MixFormat;
            if (!WasapiFormats.TryDescribe(mix, out var format)) throw UnsupportedFormat($"The mix format '{mix}' is not PCM or float.");
            var milliseconds = Math.Clamp(options.BufferMilliseconds, MinSharedBufferMs, MaxSharedBufferMs);
            client.Initialize(AudioClientShareMode.Shared, AudioClientStreamFlags.EventCallback | extraFlags, milliseconds * 10_000L, 0, mix, Guid.Empty);
            return StartClient(client, format, raw);
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    private static OpenedClient OpenExclusive(MMDevice device, AudioCaptureOptions options, bool raw)
    {
        var client = CreateClient(device, raw);
        try
        {
            var mix = client.MixFormat;
            var rate = options.SampleRate ?? mix.SampleRate;
            var wave = WasapiFormats.FindExclusiveFormat(client, rate, mix)
                       ?? throw UnsupportedFormat($"The device accepts no PCM or float format at {rate} Hz in exclusive mode.");
            WasapiFormats.TryDescribe(wave, out var format);

            // Event-driven exclusive streams need buffer duration == period.
            var period = Math.Max(client.DefaultDevicePeriod, client.MinimumDevicePeriod);
            try
            {
                client.Initialize(AudioClientShareMode.Exclusive, AudioClientStreamFlags.EventCallback, period, period, wave, Guid.Empty);
            }
            catch (Exception ex) when (ex.HResult == HResults.AUDCLNT_E_BUFFER_SIZE_NOT_ALIGNED)
            {
                // Documented procedure: ask for the next aligned size and start over with a fresh client.
                var alignedFrames = client.BufferSize;
                client.Dispose();
                period = (long)Math.Round(10_000_000.0 * alignedFrames / rate);
                client = CreateClient(device, raw);
                client.Initialize(AudioClientShareMode.Exclusive, AudioClientStreamFlags.EventCallback, period, period, wave, Guid.Empty);
            }

            return StartClient(client, format, raw);
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    private static AudioClient CreateClient(MMDevice device, bool raw)
    {
        var client = device.CreateAudioClient();
        if (!raw) return client;
        try
        {
            client.SetClientProperties(AudioStreamCategory.Other, AudioClientStreamOptions.Raw);
            return client;
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    private static OpenedClient StartClient(AudioClient client, SampleFormat format, bool raw)
    {
        var packetReady = new AutoResetEvent(false);
        AudioCaptureClient? capture = null;
        try
        {
            client.SetEventHandle(packetReady.SafeWaitHandle.DangerousGetHandle());
            capture = client.AudioCaptureClient;
            var bufferFrames = client.BufferSize;
            var latency = (client.StreamLatency + client.DefaultDevicePeriod) / 1e7;
            client.Start();
            return new OpenedClient(client, capture, packetReady, format, raw, bufferFrames, latency);
        }
        catch
        {
            capture?.Dispose();
            packetReady.Dispose();
            throw;
        }
    }

    /// <summary>Failures that have nothing to do with the RAW option; opening again without it would only repeat them.</summary>
    private static bool MayBeCausedByRaw(int hresult) => hresult is not (
        HResults.E_ACCESSDENIED or HResults.AUDCLNT_E_DEVICE_INVALIDATED or HResults.AUDCLNT_E_DEVICE_IN_USE or
        HResults.AUDCLNT_E_EXCLUSIVE_MODE_NOT_ALLOWED or HResults.AUDCLNT_E_SERVICE_NOT_RUNNING);

    private static COMException UnsupportedFormat(string message) => new(message, HResults.AUDCLNT_E_UNSUPPORTED_FORMAT);

    private static void Quietly(Action action)
    {
        try
        {
            action();
        }
        catch (Exception)
        {
            // Tearing down a stream whose device is gone; there is nothing left to do about it.
        }
    }

    private sealed record OpenedClient(AudioClient Client, AudioCaptureClient Capture, AutoResetEvent PacketReady, SampleFormat Format,
        bool Raw, int BufferFrames, double InitialLatencySeconds);
}
