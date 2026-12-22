using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NoiseTrace.Audio.Wasapi.Interop;
using NoiseTrace.Core;
using NoiseTrace.Core.Audio;

namespace NoiseTrace.Audio.Wasapi;

/// <summary>
/// Plays test sounds on the default loudspeakers of Windows in shared mode. Volume and mute are only read, never changed. Holds nothing between
/// two sounds; one sound at a time in the whole process, because two together could be louder than allowed.
/// <para>A device that is missing, lost or taken exclusively ends in an <see cref="IOException"/> whose <see cref="Exception.HResult"/> is the
/// one of Windows. Nothing plays any more when a call has returned, however it ended.</para>
/// </summary>
public sealed class WasapiSpeakerOutput : ISpeakerOutput
{
    private const uint Headphones = 3, Headset = 5; // EndpointFormFactor
    private static int s_playing;

    /// <inheritdoc />
    public SpeakerInfo? GetDefault()
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            if (!enumerator.TryGetDefaultAudioEndpoint(DataFlow.Render, Role.Console, out var device) || device is null) return null;
            using (device)
            {
                using var client = device.CreateAudioClient();
                return new SpeakerInfo
                {
                    Name = Read(() => device.FriendlyName, ""),
                    IsHeadphones = Read<Tristate>(() => device.Properties.TryGetValue(PropertyKeys.PKEY_AudioEndpoint_FormFactor, out uint form)
                        ? form is Headphones or Headset ? Tristate.Yes : Tristate.No : Tristate.Unknown, Tristate.Unknown),
                    Volume = Read<float?>(() => device.AudioEndpointVolume.MasterVolumeLevelScalar, null),
                    Muted = Read<bool?>(() => device.AudioEndpointVolume.Mute, null),
                    SampleRate = client.MixFormat.SampleRate,
                };
            }
        }
        catch (Exception)
        {
            return null; // no audio service, or the device went away while it was being asked
        }

        static T Read<T>(Func<T> read, T fallback)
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

    /// <inheritdoc />
    /// <remarks>NaN when it was cancelled before the first sample could be heard.</remarks>
    /// <exception cref="ArgumentException">Louder than <see cref="ISpeakerOutput.MaxLevelDb"/>, not a number, too long or an unusual sample rate.</exception>
    /// <exception cref="InvalidOperationException">Another test sound is playing.</exception>
    /// <exception cref="IOException">There are no loudspeakers, or they were lost or taken by another program.</exception>
    public Task<double> PlayAsync(ReadOnlyMemory<float> samples, int sampleRate, CancellationToken cancellationToken = default)
    {
        SpeakerPlayback.Check(samples.Span, sampleRate);
        if (samples.IsEmpty || cancellationToken.IsCancellationRequested) return Task.FromResult(double.NaN);
        if (Interlocked.CompareExchange(ref s_playing, 1, 0) != 0) throw new InvalidOperationException("Another test sound is playing.");
        var done = new TaskCompletionSource<double>(TaskCreationOptions.RunContinuationsAsynchronously);
        new Thread(() =>
        {
            var start = double.NaN;
            Exception? error = null;
            var mmcss = Mmcss.Enter("Pro Audio");
            try
            {
                using var stream = SpeakerStream.Open(sampleRate);
                start = SpeakerPlayback.Run(stream, samples.Span, MonotonicClock.Shared, cancellationToken);
            }
            catch (Exception ex)
            {
                error = ex as IOException ?? new IOException("The loudspeakers cannot be used: " + HResults.Format(ex.HResult), ex.HResult);
            }
            Mmcss.Leave(mmcss);
            Volatile.Write(ref s_playing, 0);
            if (error is null) done.SetResult(start);
            else done.SetException(error);
        }) { IsBackground = true, Name = "NoiseTrace test sound", Priority = ThreadPriority.Highest }.Start();
        return done.Task;
    }
}

/// <summary>An output that takes mono samples. The seam between the playback and Windows, for the tests.</summary>
internal interface ISpeakerStream : IDisposable
{
    int SampleRate { get; }
    /// <summary>Samples handed over but not yet taken by the audio engine.</summary>
    int Queued { get; }
    /// <summary>Hands over samples; never more than fit (<see cref="SpeakerPlayback.QueueSeconds"/> is far below the size of the buffer).</summary>
    void Write(ReadOnlySpan<float> mono);
    void Start();
    void Stop();
    /// <summary>Waits until the device has taken something, at most this long.</summary>
    void Wait(int milliseconds);
    /// <summary>How many seconds of sound have been played at a clock time. False while the device does not say.</summary>
    bool TryGetPosition(out double played, out double clock);
}

/// <summary>Feeds an output so that it can be silenced at once: only a few hundredths of a second are ever handed over in advance.</summary>
internal static class SpeakerPlayback
{
    public const double QueueSeconds = 0.04;
    private const double FadeSeconds = 0.012;
    private const double MaxSeconds = 60;
    private const double StallSeconds = 1.0;
    private const double PositionSeconds = 1.5;

    /// <summary>Refuses what must not be played. The peak counts, so that no kind of signal can be louder than a sine at the limit.</summary>
    public static void Check(ReadOnlySpan<float> samples, int sampleRate)
    {
        if (sampleRate is < 8000 or > 192000) throw new ArgumentOutOfRangeException(nameof(sampleRate), sampleRate, "Expected 8 to 192 kHz.");
        if (samples.Length > MaxSeconds * sampleRate) throw new ArgumentException("A test sound may last a minute at most.", nameof(samples));
        var limit = (float)Db.ToAmplitude(ISpeakerOutput.MaxLevelDb + 0.01);
        foreach (var x in samples)
            if (!(MathF.Abs(x) <= limit)) throw new ArgumentException($"A test sound may not exceed {ISpeakerOutput.MaxLevelDb} dBFS.", nameof(samples)); // also NaN
    }

    /// <summary>Plays to the end or until it is cancelled; the stream is stopped in every case. Returns the clock time of the first sample.</summary>
    public static double Run(ISpeakerStream stream, ReadOnlySpan<float> samples, IClock clock, CancellationToken cancellationToken)
    {
        var rate = stream.SampleRate;
        var fade = Math.Min((int)(FadeSeconds * rate), samples.Length / 2);
        var queue = Math.Max(1, (int)(QueueSeconds * rate));
        var chunk = new float[queue];
        var starts = new List<double>();
        var end = samples.Length; // moves forward when cancelled
        var fadeOut = samples.Length - fade;
        var written = 0;
        var cancelled = false;
        try
        {
            Feed(samples);
            var started = clock.Now;
            var moved = started;
            var queued = stream.Queued;
            stream.Start();
            while (true)
            {
                stream.Wait(10);
                var now = clock.Now;
                if (cancellationToken.IsCancellationRequested && !cancelled)
                {
                    cancelled = true;
                    fadeOut = Math.Min(fadeOut, written);
                    end = Math.Min(end, fadeOut + fade);
                }
                if (stream.TryGetPosition(out var played, out var at) && played > 0 && played < PositionSeconds) starts.Add(at - played);
                var left = stream.Queued;
                if (left != queued) moved = now;
                Feed(samples);
                queued = stream.Queued;
                // Everything taken, and heard as far as the device can tell. What has been faded out need not be waited for.
                if (written >= end && left == 0 && (cancelled || played >= end / (double)rate || now - moved > 0.15)) break;
                if (queued > 0 && now - moved > StallSeconds) throw new IOException("The loudspeakers have stopped taking sound.", HResults.AUDCLNT_E_DEVICE_INVALIDATED);
            }
            if (starts.Count == 0) return started;
            starts.Sort();
            return starts[starts.Count / 2];
        }
        finally
        {
            stream.Stop();
        }

        void Feed(ReadOnlySpan<float> source)
        {
            var count = Math.Min(queue - stream.Queued, end - written);
            if (count <= 0) return;
            var part = chunk.AsSpan(0, count);
            source.Slice(written, count).CopyTo(part);
            for (var i = 0; i < count; i++)
            {
                var n = written + i;
                if (n < fade) part[i] *= Ramp(n);
                if (n >= fadeOut) part[i] *= Ramp(end - 1 - n);
            }
            stream.Write(part);
            written += count;
        }

        float Ramp(int n) => (float)(0.5 - 0.5 * Math.Cos(Math.PI * Math.Min(1, (n + 0.5) / fade)));
    }
}

/// <summary>A shared-mode stream in 32-bit float stereo; Windows converts when the loudspeakers run at another rate or number of channels.</summary>
internal sealed class SpeakerStream : ISpeakerStream
{
    private const int Channels = 2;
    private readonly MMDevice _device;
    private readonly AudioClient _client;
    private readonly AudioRenderClient _render;
    private readonly AudioClockClient _position;
    private readonly AutoResetEvent _taken;
    private readonly double _frequency;
    private float[] _interleaved = [];

    private SpeakerStream(MMDevice device, AudioClient client, AudioRenderClient render, AudioClockClient position, AutoResetEvent taken, int sampleRate)
    {
        (_device, _client, _render, _position, _taken, SampleRate) = (device, client, render, position, taken, sampleRate);
        _frequency = position.Frequency;
    }

    public int SampleRate { get; }
    public int Queued => _client.CurrentPadding;

    public static SpeakerStream Open(int sampleRate)
    {
        using var enumerator = new MMDeviceEnumerator();
        if (!enumerator.TryGetDefaultAudioEndpoint(DataFlow.Render, Role.Console, out var device) || device is null)
            throw new IOException("There are no loudspeakers.", HResults.E_NOTFOUND);
        AudioClient? client = null;
        AudioRenderClient? render = null;
        AudioClockClient? position = null;
        var taken = new AutoResetEvent(false);
        try
        {
            client = device.CreateAudioClient();
            client.Initialize(AudioClientShareMode.Shared, AudioClientStreamFlags.EventCallback | AudioClientStreamFlags.AutoConvertPcm | AudioClientStreamFlags.SrcDefaultQuality,
                2_000_000, 0, WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, Channels), Guid.Empty);
            client.SetEventHandle(taken.SafeWaitHandle.DangerousGetHandle());
            render = client.AudioRenderClient;
            position = client.AudioClockClient;
            return new SpeakerStream(device, client, render, position, taken, sampleRate);
        }
        catch
        {
            position?.Dispose();
            render?.Dispose();
            client?.Dispose();
            device.Dispose();
            taken.Dispose();
            throw;
        }
    }

    public void Write(ReadOnlySpan<float> mono)
    {
        if (_interleaved.Length < mono.Length * Channels) _interleaved = new float[mono.Length * Channels];
        for (var i = 0; i < mono.Length; i++) _interleaved[2 * i] = _interleaved[2 * i + 1] = mono[i];
        Marshal.Copy(_interleaved, 0, _render.GetBuffer(mono.Length), mono.Length * Channels);
        _render.ReleaseBuffer(mono.Length, AudioClientBufferFlags.None);
    }

    public void Start() => _client.Start();

    public void Stop()
    {
        try
        {
            _client.Stop();
        }
        catch (Exception)
        {
            // The device is gone, and the sound with it.
        }
    }

    public void Wait(int milliseconds) => _taken.WaitOne(milliseconds);

    public bool TryGetPosition(out double played, out double clock)
    {
        _position.GetPosition(out var position, out var qpc);
        played = _frequency > 0 ? position / _frequency : 0;
        clock = MonotonicClock.Shared.FromQpcHundredNanoseconds((long)qpc);
        return played > 0 && qpc > 0;
    }

    public void Dispose()
    {
        foreach (var part in new IDisposable[] { _position, _render, _client, _device, _taken })
        {
            try
            {
                part.Dispose();
            }
            catch (Exception)
            {
                // Tearing down a stream whose device is gone.
            }
        }
    }
}
