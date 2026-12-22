using NoiseTrace.Core;
using NoiseTrace.Core.Audio;

namespace NoiseTrace.Verification.Engine.SoundChain;

/// <summary>The microphone could not be opened, or it stopped delivering.</summary>
internal sealed class MicrophoneException(AudioIssue issue) : Exception($"The microphone delivers nothing: {issue}")
{
    public AudioIssue Issue { get; } = issue;
}

/// <summary>
/// The microphone while a test sound is played. Opened for one sound and closed directly after it. Keeps the samples in memory, at their place in
/// time: what is lost on the way is silence.
/// </summary>
internal sealed class Ear : IAsyncDisposable
{
    private const double MaxSeconds = 60;
    /// <summary>How long nothing may arrive, in real time.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(4);

    private readonly IAudioSource _source;
    private readonly Lock _gate = new();
    private float[] _samples = [];
    private int _count;
    private int _rate;
    private double _first = double.NaN;
    private readonly List<(int Place, double Time)> _marks = [];
    private int _wanted = int.MaxValue;
    private TaskCompletionSource _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private double _loudness;
    private long _arrivals;
    private bool _isFull;

    private Ear(IAudioSource source) => _source = source;

    public static async Task<Ear> OpenAsync(IAudioDeviceService devices, string? deviceId, CancellationToken cancellationToken)
    {
        // The way NoiseTrace always listens: that is what is being checked.
        var ear = new Ear(devices.Open(deviceId, new AudioCaptureOptions()));
        try
        {
            ear._source.BlockAvailable += ear.OnBlock;
            await ear._source.StartAsync(cancellationToken).ConfigureAwait(false);
            if (ear._source.Status is { State: not AudioSourceState.Running } status) throw new MicrophoneException(status.Issue);
            return ear;
        }
        catch
        {
            await ear.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    public AudioSourceStatus Status => _source.Status;
    public AudioDeviceInfo Device => _source.Device;

    /// <summary>Level of the last moments, dBFS.</summary>
    public double LevelDb { get { lock (_gate) return Db.FromPower(2 * _loudness); } }

    /// <summary>Seconds of sound so far.</summary>
    public double Seconds { get { lock (_gate) return _rate == 0 ? 0 : _count / (double)_rate; } }

    /// <summary>Returns when this many further seconds of sound have arrived. Time is measured by the sound itself, not by a timer.</summary>
    public async Task ListenAsync(double seconds, Action? tick, CancellationToken cancellationToken)
    {
        var start = Seconds;
        var seen = -1L;
        var silent = TimeSpan.Zero;
        while (true)
        {
            Task reached;
            lock (_gate)
            {
                if (_rate > 0 && _count / (double)_rate >= start + seconds) return;
                if (_isFull) throw new MicrophoneException(AudioIssue.Unknown); // no test sound takes a minute: something is stuck
                _wanted = _rate > 0 ? (int)((start + seconds) * _rate) : 1;
                _reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                reached = _reached.Task;
                silent = _arrivals == seen ? silent + TimeSpan.FromMilliseconds(100) : TimeSpan.Zero;
                seen = _arrivals;
            }
            cancellationToken.ThrowIfCancellationRequested();
            if (_source.Status.State is AudioSourceState.Faulted or AudioSourceState.Stopped || silent > Patience)
                throw new MicrophoneException(_source.Status.Issue is AudioIssue.None ? AudioIssue.DeviceUnplugged : _source.Status.Issue);
            tick?.Invoke();
            await Task.WhenAny(reached, Task.Delay(100, cancellationToken)).ConfigureAwait(false);
        }
    }

    /// <summary>Everything heard so far, for a sound that began at a moment of the shared clock.</summary>
    public Take TakeSince(double playedAt)
    {
        lock (_gate)
        {
            // Counted from the block that arrived just then: the clock of a microphone may be off by a few parts in ten thousand.
            var mark = _marks.FindLast(m => m.Time <= playedAt);
            var place = _marks.Count == 0 ? 0 : mark == default ? playedAt - _first : mark.Place / (double)_rate + playedAt - mark.Time;
            return ChainMath.Reduce(new Take(_samples.AsSpan(0, _count).ToArray(), _rate, place));
        }
    }

    public async ValueTask DisposeAsync()
    {
        _source.BlockAvailable -= OnBlock;
        await _source.StopAsync().ConfigureAwait(false);
        await _source.DisposeAsync().ConfigureAwait(false);
    }

    private void OnBlock(in AudioBlock block)
    {
        lock (_gate)
        {
            _arrivals++;
            if (_rate == 0)
            {
                _rate = block.SampleRate;
                _first = block.Timestamp;
                _samples = new float[(int)(MaxSeconds * _rate)];
            }
            if (block.SampleRate != _rate) return; // another device took over; what is there stays usable
            var place = _count;
            if (block.Flags.HasFlag(AudioBlockFlags.Discontinuity)) place = Math.Max(_count, (int)Math.Round((block.Timestamp - _first) * _rate));
            var samples = block.Samples.Span;
            if (place + samples.Length > _samples.Length)
            {
                _isFull = true;
                return;
            }
            _marks.Add((place, block.Timestamp));
            samples.CopyTo(_samples.AsSpan(place));
            _count = place + samples.Length;
            double sum = 0;
            foreach (var x in samples) sum += (double)x * x;
            _loudness += Math.Min(1, block.Duration / 0.125) * (sum / Math.Max(1, samples.Length) - _loudness);
            if (_count >= _wanted) _reached.TrySetResult();
        }
    }
}
