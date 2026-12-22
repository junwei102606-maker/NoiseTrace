using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NoiseTrace.Core.Hardware;

namespace NoiseTrace.Audio.Wasapi;

/// <summary>
/// How loud the PC itself is playing: the level meter that Windows shows next to every output, in percent. Nothing that is played is recorded or looked at, only
/// this one number. The sound of a game starts and stops together with the load on the graphics card; without this reading, a microphone next to loudspeakers
/// cannot tell it from the noise of the hardware.
/// </summary>
public sealed class PlaybackTelemetryProvider : ITelemetryProvider
{
    /// <summary>The meter shows the last few milliseconds only, so it is read far more often than the other sensors.</summary>
    private static readonly TimeSpan ReadEvery = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan LookForDeviceEvery = TimeSpan.FromSeconds(5);

    private readonly Func<IPlaybackMeter?> _open;
    private readonly TimeProvider _time;
    private readonly Lock _gate = new();
    private ITimer? _timer;
    private IPlaybackMeter? _meter;
    private long _opened, _polled;
    private float _loudest = float.NaN;
    private bool _disposed;

    public PlaybackTelemetryProvider() : this(DefaultOutput.Open) { }

    /// <param name="open">Opens the meter of the current output, or returns null when there is none.</param>
    /// <param name="time">For tests.</param>
    internal PlaybackTelemetryProvider(Func<IPlaybackMeter?> open, TimeProvider? time = null) => (_open, _time) = (open, time ?? TimeProvider.System);

    public string Name => "Windows audio";
    public IReadOnlyList<SensorDescriptor> Sensors { get; } =
    [
        new SensorDescriptor
        {
            Id = "windows/audio/playback", Hardware = HardwareKind.System, HardwareName = "Windows", Kind = SensorKind.Level, Role = SensorRole.PlaybackLevel, Name = "Playback level",
            Unit = SensorDescriptor.UnitFor(SensorKind.Level), Provider = "Windows audio", AveragingWindowSeconds = 1,
        },
    ];
    public IReadOnlyList<UnavailableSensor> Unavailable => [];

    public ProviderStatus Initialize()
    {
        lock (_gate)
        {
            if (_disposed) return new ProviderStatus(Name, false, 0);
            _polled = _time.GetTimestamp();
            _timer ??= _time.CreateTimer(_ => Read(), null, TimeSpan.Zero, ReadEvery);
        }
        return new ProviderStatus(Name, true, Sensors.Count);
    }

    /// <summary>The loudest moment since the last poll. NaN without an output; 0 is silence.</summary>
    public void Poll(Span<float> values)
    {
        lock (_gate)
        {
            _polled = _time.GetTimestamp();
            values[0] = _loudest;
            // Without a device it stays unknown; with one the next interval starts silent.
            if (float.IsFinite(_loudest)) _loudest = 0;
        }
    }

    private void Read()
    {
        // A read that takes longer than the interval is not overtaken by the next one.
        if (!_gate.TryEnter()) return;
        try
        {
            // Nobody has asked for a while: the monitor is stopped.
            if (_disposed || _time.GetElapsedTime(_polled) > LookForDeviceEvery) return;
            if (_meter is null || _time.GetElapsedTime(_opened) > LookForDeviceEvery)
            {
                // The default output changes when headphones are plugged in; asking again now and then is enough.
                _meter?.Dispose();
                _meter = null;
                _opened = _time.GetTimestamp();
                _meter = _open();
            }
            if (_meter is null) { _loudest = float.NaN; return; }
            var level = 100 * Math.Clamp(_meter.Peak(), 0, 1);
            _loudest = float.IsFinite(_loudest) ? Math.Max(_loudest, level) : level;
        }
        catch (Exception e) when (e is COMException or InvalidCastException or UnauthorizedAccessException)
        {
            _meter = null;
            _loudest = float.NaN;
        }
        finally { _gate.Exit(); }
    }

    public void Dispose()
    {
        ITimer? timer;
        lock (_gate)
        {
            _disposed = true;
            (timer, _timer) = (_timer, null);
            _meter?.Dispose();
            _meter = null;
        }
        timer?.Dispose();
    }

    private sealed class DefaultOutput(MMDevice device) : IPlaybackMeter
    {
        public static IPlaybackMeter? Open()
        {
            using var devices = new MMDeviceEnumerator();
            if (!devices.HasDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia)) return null;
            var device = devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            // No microphone hears what is played into headphones. Many of them are reported as loudspeakers, so the opposite is not certain.
            if (!IsHeadphones(device)) return new DefaultOutput(device);
            device.Dispose();
            return null;
        }

        private const int Headphones = 3, Headset = 5; // EndpointFormFactor
        private static bool IsHeadphones(MMDevice device) =>
            device.Properties.Contains(PropertyKeys.PKEY_AudioEndpoint_FormFactor) && device.Properties[PropertyKeys.PKEY_AudioEndpoint_FormFactor].Value is uint and (Headphones or Headset);

        /// <summary>What leaves the output: the meter stands before the volume control.</summary>
        public float Peak() => device.AudioEndpointVolume.Mute ? 0 : device.AudioMeterInformation.MasterPeakValue * device.AudioEndpointVolume.MasterVolumeLevelScalar;
        public void Dispose() => device.Dispose();
    }
}

/// <summary>Level of an output, 0..1.</summary>
internal interface IPlaybackMeter : IDisposable
{
    float Peak();
}
