using NoiseTrace.Core;
using NoiseTrace.Core.Audio;

namespace NoiseTrace.Audio;

/// <summary>How a <see cref="WavFileAudioSource"/> delivers its blocks.</summary>
public enum WavPlaybackMode
{
    /// <summary>
    /// Paced like a live device: block k is released when its last sample "has happened" on the clock, and its
    /// timestamp is <c>start + sampleIndex / sampleRate</c> on that clock.
    /// </summary>
    RealTime,
    /// <summary>
    /// As fast as the subscribers can take it, for re-analysis. Timestamps are derived from the sample index alone:
    /// <c><see cref="WavPlaybackOptions.OfflineStartTimestamp"/> + sampleIndex / sampleRate</c>.
    /// </summary>
    Offline,
}

/// <summary>Options for <see cref="WavFileAudioSource"/>.</summary>
public sealed record WavPlaybackOptions
{
    /// <summary>Real-time pacing (default) or offline.</summary>
    public WavPlaybackMode Mode { get; init; } = WavPlaybackMode.RealTime;

    /// <summary>Block length in milliseconds (1 to 1000). The default of 10 ms matches a WASAPI shared-mode packet.</summary>
    public int BlockMilliseconds { get; init; } = 10;

    /// <summary>Start again from the first sample when the end of the file is reached, until stopped.</summary>
    public bool Loop { get; init; }

    /// <summary>Channel to play: -1 averages all channels, otherwise a zero-based channel index.</summary>
    public int Channel { get; init; } = SampleConverter.AverageChannels;

    /// <summary>Timestamp given to the first sample in <see cref="WavPlaybackMode.Offline"/> mode (seconds).</summary>
    public double OfflineStartTimestamp { get; init; }

    /// <summary>
    /// Origin reported for the audio. <see cref="DataOrigin.Imported"/> for a file supplied by the user; pass the
    /// origin of the session when replaying audio that NoiseTrace recorded itself, so simulated audio stays labelled.
    /// </summary>
    public DataOrigin Origin { get; init; } = DataOrigin.Imported;

    /// <summary>Clock used for real-time pacing and timestamps; defaults to <see cref="MonotonicClock.Shared"/>.</summary>
    public IClock? Clock { get; init; }
}

/// <summary>
/// Plays a WAV file as an <see cref="IAudioSource"/> (<see cref="AudioSourceKind.File"/>), either paced in real time
/// or offline as fast as possible. Multi-channel files are reduced to mono (average or one channel).
/// <para>
/// A dedicated background thread reads the file and raises <see cref="PushAudioSource.BlockAvailable"/>. At the end
/// of the file the state becomes <see cref="AudioSourceState.Stopped"/> and <see cref="Completion"/> completes;
/// <see cref="PushAudioSource.StartAsync"/> then plays the file again from the start.
/// </para>
/// <para>
/// Timestamps are exact by construction (they are computed from the sample index), so blocks are not flagged
/// <see cref="AudioBlockFlags.TimestampEstimated"/>. Real-time pacing is drift-free: release times are absolute
/// offsets from the start, so the average rate equals the file's sample rate; individual blocks are released up to
/// one OS timer tick late (about 16 ms on Windows) and at most 0.5 ms early.
/// </para>
/// </summary>
public sealed class WavFileAudioSource : PushAudioSource
{
    private const double EarlyReleaseToleranceSeconds = 0.0005;
    private static readonly TimeSpan ThreadJoinTimeout = TimeSpan.FromSeconds(5);

    private readonly WavReader _reader;
    private readonly WavPlaybackOptions _options;
    private readonly IClock _clock;
    private readonly ManualResetEventSlim _wake = new(false, 0);
    private readonly int _blockFrames;
    private Thread? _thread;
    private TaskCompletionSource _completion = NewCompletion();
    private long _positionFrames;
    private int _loopsCompleted;
    private volatile bool _stopRequested;
    private volatile bool _endOfFileReached;

    /// <summary>Opens a WAV file for playback.</summary>
    /// <exception cref="IOException">The file cannot be opened.</exception>
    /// <exception cref="InvalidDataException">The file is not a WAV file this reader understands.</exception>
    public WavFileAudioSource(string path, WavPlaybackOptions? options = null)
        : this(new WavReader(path), "file:" + Path.GetFullPath(path), Path.GetFileName(path), options)
    {
    }

    /// <summary>Plays WAV data from a seekable stream.</summary>
    /// <param name="stream">Seekable stream positioned at the RIFF header.</param>
    /// <param name="name">Display name reported in <see cref="AudioDeviceInfo.Name"/>.</param>
    /// <param name="options">Playback options.</param>
    /// <param name="leaveOpen">Leave the stream open when the source is disposed.</param>
    public WavFileAudioSource(Stream stream, string name, WavPlaybackOptions? options = null, bool leaveOpen = false)
        : this(new WavReader(stream, leaveOpen), "stream:" + name, name, options)
    {
    }

    private WavFileAudioSource(WavReader reader, string id, string name, WavPlaybackOptions? options)
        : base(CreateDeviceInfo(reader, id, name, options), reader.SampleRate, options?.Clock)
    {
        _reader = reader;
        _options = options ?? new WavPlaybackOptions();
        _clock = _options.Clock ?? MonotonicClock.Shared;
        try
        {
            if (_options.Channel < SampleConverter.AverageChannels || _options.Channel >= reader.Format.Channels)
                throw new ArgumentOutOfRangeException(nameof(options), _options.Channel,
                    $"Channel must be -1 or less than {reader.Format.Channels}.");
            if (_options.BlockMilliseconds is < 1 or > 1000)
                throw new ArgumentOutOfRangeException(nameof(options), _options.BlockMilliseconds, "BlockMilliseconds must be 1 to 1000.");
        }
        catch
        {
            reader.Dispose();
            throw;
        }

        _blockFrames = Math.Max(1, (int)((long)reader.SampleRate * _options.BlockMilliseconds / 1000));
    }

    /// <summary>Format of the file as stored (before the reduction to mono float).</summary>
    public AudioFormat FileFormat => _reader.Format;

    /// <summary>Length of the file in sample frames.</summary>
    public long LengthFrames => _reader.Length;

    /// <summary>Length of the file in seconds.</summary>
    public double DurationSeconds => _reader.DurationSeconds;

    /// <summary>Position of the next frame to be played, in sample frames from the start of the file.</summary>
    public long PositionFrames => Interlocked.Read(ref _positionFrames);

    /// <summary>How many times playback wrapped around (only with <see cref="WavPlaybackOptions.Loop"/>).</summary>
    public int LoopsCompleted => Volatile.Read(ref _loopsCompleted);

    /// <summary>True when the last run ended because the end of the file was reached (not because it was stopped).</summary>
    public bool EndOfFileReached => _endOfFileReached;

    /// <summary>
    /// Completes when the current (or, before the first start, the upcoming) run has ended: end of file, stop, or a
    /// read error. Never faults; read <see cref="PushAudioSource.Status"/> and <see cref="EndOfFileReached"/> for the
    /// reason. Every restart creates a new task.
    /// </summary>
    public Task Completion => Volatile.Read(ref _completion).Task;

    /// <inheritdoc />
    protected override Task OnStartAsync(CancellationToken cancellationToken)
    {
        if (!JoinThread())
            throw new InvalidOperationException("The previous playback thread is still blocked inside a BlockAvailable subscriber.");
        _stopRequested = false;
        _endOfFileReached = false;
        _wake.Reset();
        _reader.Position = 0;
        Interlocked.Exchange(ref _positionFrames, 0);
        Volatile.Write(ref _loopsCompleted, 0);
        // A task handed out before the first start must complete at the end of that first run, so only a task
        // that has already completed is replaced.
        if (Volatile.Read(ref _completion).Task.IsCompleted) Volatile.Write(ref _completion, NewCompletion());

        // Publish Running before the first block can possibly be raised, so observers see Starting -> Running -> Stopped.
        UpdateStatus(s => s with { State = AudioSourceState.Running, Format = _reader.Format });
        _thread = new Thread(PlaybackThread)
        {
            IsBackground = true,
            Name = "NoiseTrace WAV playback",
        };
        _thread.Start();
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    protected override Task OnStopAsync()
    {
        _stopRequested = true;
        _wake.Set();
        JoinThread();
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    protected override ValueTask OnDisposeAsync()
    {
        Volatile.Read(ref _completion).TrySetResult();
        _reader.Dispose();
        _wake.Dispose();
        return ValueTask.CompletedTask;
    }

    /// <summary>
    /// Waits for the playback thread to end. Bounded: if a subscriber blocks the playback thread while waiting for
    /// this very stop, waiting is abandoned (returns false) and the thread ends on its own as soon as its handler returns.
    /// </summary>
    private bool JoinThread()
    {
        var thread = _thread;
        if (thread is null) return true;
        if (thread == Thread.CurrentThread) return false;
        if (!thread.Join(ThreadJoinTimeout)) return false;
        _thread = null;
        return true;
    }

    private void PlaybackThread()
    {
        var completion = Volatile.Read(ref _completion);
        try
        {
            var reachedEnd = _options.Mode == WavPlaybackMode.Offline ? RunOffline() : RunRealTime();
            if (reachedEnd)
            {
                _endOfFileReached = true;
                Complete();
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or ObjectDisposedException or UnauthorizedAccessException)
        {
            Fault(AudioIssue.Unknown, ex.Message);
        }
        finally
        {
            completion.TrySetResult();
        }
    }

    /// <summary>Returns true at the end of the file, false when stopped.</summary>
    private bool RunOffline()
    {
        var sampleRate = (double)_reader.SampleRate;
        var buffer = new float[_blockFrames];
        var emitted = 0L;
        var seam = false;
        while (!_stopRequested)
        {
            var read = ReadBlock(buffer, ref seam, out var afterSeam);
            if (read == 0) return true;
            var flags = afterSeam ? AudioBlockFlags.Discontinuity : AudioBlockFlags.None;
            if (!Emit(buffer.AsMemory(0, read), _options.OfflineStartTimestamp + emitted / sampleRate, flags, countDiscontinuity: false))
                return false;
            emitted += read;
        }

        return false;
    }

    /// <summary>Returns true at the end of the file, false when stopped.</summary>
    private bool RunRealTime()
    {
        var sampleRate = (double)_reader.SampleRate;
        var buffer = new float[_blockFrames];
        // Falling further behind than this (suspend, debugger, starvation) re-anchors the time base instead of
        // replaying the backlog in a burst with timestamps that lie far in the past.
        var maxLagSeconds = Math.Max(0.5, 10.0 * _blockFrames / sampleRate);
        var origin = _clock.Now;
        var emitted = 0L;
        var seam = false;
        while (!_stopRequested)
        {
            var read = ReadBlock(buffer, ref seam, out var afterSeam);
            if (read == 0) return true;

            var due = origin + (emitted + read) / sampleRate;
            if (!WaitUntil(due)) return false;

            var flags = afterSeam ? AudioBlockFlags.Discontinuity : AudioBlockFlags.None;
            var lag = _clock.Now - due;
            if (lag > maxLagSeconds)
            {
                origin += lag;
                MarkDiscontinuity(countAsGlitch: true); // a real gap on the timeline
            }

            if (!Emit(buffer.AsMemory(0, read), origin + emitted / sampleRate, flags, countDiscontinuity: false))
                return false;
            emitted += read;
        }

        return false;
    }

    /// <summary>
    /// Reads the next block, wrapping around when looping. <paramref name="afterSeam"/> is true for the first block
    /// after a wrap: the waveform is spliced there, which analysers must treat as a discontinuity.
    /// </summary>
    private int ReadBlock(float[] buffer, ref bool seamPending, out bool afterSeam)
    {
        var read = _reader.Read(buffer, _options.Channel);
        if (read == 0 && _options.Loop && _reader.Length > 0 && !_stopRequested)
        {
            _reader.Position = 0;
            Interlocked.Increment(ref _loopsCompleted);
            seamPending = true;
            read = _reader.Read(buffer, _options.Channel);
        }

        afterSeam = seamPending && read > 0;
        if (afterSeam) seamPending = false;
        Interlocked.Exchange(ref _positionFrames, _reader.Position);
        return read;
    }

    /// <summary>Sleeps until the clock reaches <paramref name="due"/>. Returns false when a stop was requested.</summary>
    private bool WaitUntil(double due)
    {
        while (true)
        {
            if (_stopRequested) return false;
            var remaining = due - _clock.Now;
            if (remaining <= EarlyReleaseToleranceSeconds) return true;
            // The stop signal doubles as the sleep primitive, so a stop request ends the wait immediately.
            _wake.Wait(Math.Max(1, (int)(remaining * 1000.0)));
        }
    }

    private static TaskCompletionSource NewCompletion() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private static AudioDeviceInfo CreateDeviceInfo(WavReader reader, string id, string name, WavPlaybackOptions? options) => new()
    {
        Id = id,
        Name = name,
        Kind = AudioSourceKind.File,
        Origin = options?.Origin ?? DataOrigin.Imported,
        IsDefault = false,
        IsDefaultCommunications = false,
        IsActive = true,
        MixFormat = reader.Format,
        SupportedSampleRates = [reader.SampleRate],
        SupportsRawMode = Tristate.Unknown,
        SystemEffectsEnabled = Tristate.Unknown,
    };
}
