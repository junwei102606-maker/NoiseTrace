using NAudio.Wave;
using NoiseTrace.Core.Audio;

namespace NoiseTrace.Audio.Wasapi;

/// <summary>
/// Plays a recorded WAV file through the default output device. Members may be called from any thread;
/// <see cref="Ended"/> is raised on a thread-pool thread.
/// </summary>
public sealed class AudioFilePlayer : IAsyncDisposable
{
    private readonly WavReader _reader;
    private readonly Provider _provider;
    private readonly WasapiPlayer _player;
    private double _stopAt = double.PositiveInfinity;

    /// <exception cref="IOException">The file cannot be opened.</exception>
    /// <exception cref="InvalidDataException">The file is not a usable WAV file.</exception>
    /// <exception cref="System.Runtime.InteropServices.COMException">No output device is available.</exception>
    public AudioFilePlayer(string path)
    {
        _reader = new WavReader(path);
        _provider = new Provider(this);
        try
        {
            _player = new WasapiPlayerBuilder().WithDefaultDeviceStreamRouting().WithSharedMode().Build();
            _player.Init(_provider);
        }
        catch
        {
            _player?.Dispose();
            _reader.Dispose();
            throw;
        }
        _player.PlaybackStopped += (_, _) => Ended?.Invoke();
    }

    /// <summary>The end of the file or of the selected range was reached, playback was stopped, or the device failed.</summary>
    public event Action? Ended;

    public double Duration => _reader.DurationSeconds;

    public bool IsPlaying => _player.PlaybackState == PlaybackState.Playing;

    /// <summary>Position being heard, seconds: what was handed to the device minus its buffer.</summary>
    public double Position
    {
        get
        {
            double read;
            lock (_reader) read = _reader.Position / (double)_reader.SampleRate;
            return IsPlaying ? Math.Max(0, read - _player.LatencyMilliseconds / 1000.0) : read;
        }
    }

    /// <summary>Plays from <paramref name="from"/> (null = current position) to <paramref name="to"/> (null = end).</summary>
    public void Play(double? from = null, double? to = null)
    {
        lock (_reader)
        {
            if (from is { } start) _reader.Position = (long)(Math.Clamp(start, 0, Duration) * _reader.SampleRate);
            else if (_reader.Position >= _reader.Length) _reader.Position = 0;
            _stopAt = to ?? double.PositiveInfinity;
        }
        _player.Play();
    }

    public void Pause() => _player.Pause();

    public void Seek(double seconds)
    {
        lock (_reader) _reader.Position = (long)(Math.Clamp(seconds, 0, Duration) * _reader.SampleRate);
    }

    public async ValueTask DisposeAsync()
    {
        await _player.DisposeAsync().ConfigureAwait(false);
        lock (_reader) _reader.Dispose();
    }

    private sealed class Provider(AudioFilePlayer owner) : IWaveProvider
    {
        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(owner._reader.SampleRate, 1);

        public int Read(Span<byte> buffer)
        {
            var samples = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, float>(buffer);
            lock (owner._reader)
            {
                var left = (owner._stopAt - owner._reader.Position / (double)owner._reader.SampleRate) * owner._reader.SampleRate;
                if (left < samples.Length) samples = samples[..(int)Math.Max(0, left)];
                return owner._reader.Read(samples) * sizeof(float);
            }
        }
    }
}
