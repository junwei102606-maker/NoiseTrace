using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace NoiseTrace.Probe;

/// <summary>What happened to one binary message.</summary>
internal enum ChunkOutcome
{
    /// <summary>Converted and handed to the audio source.</summary>
    Accepted,
    /// <summary>Entirely before the next expected frame (a resend after a resume); ignored.</summary>
    Duplicate,
    /// <summary>Well-formed header but unusable samples (not finite or absurdly large); counted as a gap.</summary>
    InvalidSamples,
    /// <summary>Belongs to an earlier epoch; ignored.</summary>
    Stale,
    /// <summary>Malformed: the connection is closed.</summary>
    Violation,
}

/// <summary>Numbers of the incoming stream for <see cref="ProbeStatus"/>.</summary>
internal readonly record struct StreamSnapshot(
    int SampleRate,
    ProbeSampleFormat Format,
    double SecondsReceived,
    long Gaps,
    long FramesLost,
    long FramesResent,
    double RoundTripMs,
    double ClockOffsetSeconds,
    double ClockOffsetUncertaintyMs,
    double DriftPpm,
    double LatencyMs,
    double LastAudioAt,
    bool HasStream,
    uint Epoch,
    long NextFrame);

/// <summary>
/// Turns the phone's binary chunks into timestamped mono float blocks.
/// <para>
/// Timeline: the frame index in each chunk header is the phone's audio clock. A <see cref="SampleClockModel"/>
/// relates it to the phone's monotonic clock, a <see cref="ClockOffsetEstimator"/> relates that clock to the PC
/// clock, and a first-order smoother keeps consecutive block timestamps consistent while those estimates are
/// refined. Audio is never resampled or zero-filled: only timestamps are corrected, and anything missing becomes
/// a discontinuity on the next block.
/// </para>
/// Thread-safe; chunks are processed under one lock, so blocks reach the source strictly in order.
/// </summary>
internal sealed class ProbeStreamProcessor
{
    /// <summary>Time constant with which block timestamps follow the model.</summary>
    private const double SmoothingSeconds = 0.5;
    /// <summary>Model corrections larger than this are applied at once instead of being smoothed in.</summary>
    private const double StepThresholdSeconds = 0.1;
    private const double LatencySmoothing = 0.05;
    /// <summary>Sound cannot be older than the outage a session survives plus what a phone keeps meanwhile.</summary>
    private const double MaxAgeSeconds = 120;

    private readonly Lock _sync = new();
    private readonly ProbeSourceHub _hub;
    private readonly float[] _pcm = new float[ProbeProtocol.MaxChunkFrames];
    private readonly ClockOffsetEstimator _offset = new();
    private readonly SampleClockModel _clockModel = new();

    private bool _hasEpoch;
    private uint _epoch;
    private int _rate;
    private long _expected;
    private bool _pendingDiscontinuity;
    private bool _anyAccepted;

    private bool _smootherValid;
    private long _lastFrame;
    private double _lastTimestamp;

    private ProbeSampleFormat _format;
    private double _secondsReceived;
    private long _gaps;
    private long _framesLost;
    private long _framesResent;
    private double _latencySeconds = double.NaN;
    private double _lastAudioAt = double.NegativeInfinity;
    private double _inputLatencySeconds;

    public ProbeStreamProcessor(ProbeSourceHub hub)
    {
        _hub = hub;
    }

    /// <summary>PC clock seconds of the most recent accepted chunk (negative infinity before the first).</summary>
    public double LastAudioAt
    {
        get { lock (_sync) return _lastAudioAt; }
    }

    /// <summary>
    /// Input latency the phone reports for its capture track (seconds). Subtracted from the timestamps; 0 when the
    /// browser reports nothing, in which case timestamps are late by the (unknown) input latency.
    /// </summary>
    public void SetReportedInputLatency(double? seconds)
    {
        lock (_sync)
            _inputLatencySeconds = seconds is > 0 and < 0.5 ? seconds.Value : 0;
    }

    /// <summary>Feeds one ping/pong exchange (seconds). Returns false when the exchange was unusable.</summary>
    public bool AddTimeSample(double t1Pc, double t2Phone, double t3Phone, double t4Pc)
    {
        lock (_sync) return _offset.AddSample(t1Pc, t2Phone, t3Phone, t4Pc);
    }

    /// <summary>The phone's monotonic clock started over (the page was reloaded): forget the offset between the clocks.</summary>
    public void ResetPhoneClock()
    {
        lock (_sync) _offset.Reset();
    }

    /// <summary>A gap message from the phone. Gaps are counted from the frame timeline; this only marks the next block.</summary>
    public void NoteGapAnnounced()
    {
        lock (_sync)
        {
            if (_anyAccepted) _pendingDiscontinuity = true;
        }
    }

    /// <summary>Validates, converts and delivers one binary message.</summary>
    /// <param name="message">The complete WebSocket message.</param>
    /// <param name="pcArrival">PC clock seconds when the message was read.</param>
    /// <param name="violation">Set when the result is <see cref="ChunkOutcome.Violation"/>.</param>
    public ChunkOutcome Process(ReadOnlySpan<byte> message, double pcArrival, out string? violation)
    {
        if (!AudioChunkHeader.TryParse(message, out var header, out violation))
            return ChunkOutcome.Violation;

        lock (_sync)
        {
            var discontinuity = false;
            var hardStep = false;

            if (!_hasEpoch || header.Epoch != _epoch)
            {
                if (_hasEpoch && header.Epoch < _epoch) return ChunkOutcome.Stale;
                // A new AudioContext: new frame counter, possibly a new rate, fresh clock model.
                _hasEpoch = true;
                _epoch = header.Epoch;
                _rate = header.SampleRate;
                _expected = header.FirstFrame;
                _clockModel.Reset(header.SampleRate);
                discontinuity = _anyAccepted;
                hardStep = true;
            }
            else if (header.SampleRate != _rate)
            {
                violation = "sample rate changed within an epoch";
                return ChunkOutcome.Violation;
            }

            var first = header.FirstFrame;
            var count = header.FrameCount;
            var skip = 0;
            var contiguous = first == _expected;
            if (first < _expected)
            {
                _framesResent += Math.Min(count, _expected - first);
                if (first + count <= _expected) return ChunkOutcome.Duplicate;
                skip = (int)(_expected - first);
            }
            else if (first > _expected)
            {
                _framesLost += first - _expected;
                _gaps++;
                discontinuity = true;
            }
            if (header.GapBefore && contiguous && _anyAccepted && !hardStep)
            {
                // The sender says capture was interrupted although the frame counter did not skip (a stall).
                _gaps++;
                discontinuity = true;
            }

            var frames = count - skip;
            var payload = message[(ProbeProtocol.ChunkHeaderBytes + skip * header.BytesPerSample)..];
            if (!Convert(payload, header.Format, _pcm.AsSpan(0, frames)))
            {
                _expected = first + count;
                _gaps++;
                _framesLost += frames;
                _pendingDiscontinuity = true;
                return ChunkOutcome.InvalidSamples;
            }

            // Clock model: when did this chunk become available on the phone, and what is that on the PC clock?
            var phoneTime = header.PhoneTimeMs / 1000.0;
            if (!_offset.HasEstimate) _offset.SeedFromArrival(phoneTime, pcArrival);
            if (_clockModel.Add(first + count, phoneTime, header.GapBefore && contiguous))
            {
                if (!discontinuity) _gaps++;
                discontinuity = true;
                hardStep = true;
            }

            var startFrame = first + skip;
            var duration = frames / (double)_rate;
            var modelled = _offset.PhoneToPc(_clockModel.TimeOfFrame(startFrame) - _inputLatencySeconds);
            // A phone whose clocks contradict each other: its sound belongs to the moment at which it arrives.
            var latest = pcArrival - duration;
            if (!(Math.Abs(modelled - latest) <= MaxAgeSeconds)) modelled = latest;
            double timestamp;
            if (!_smootherValid || hardStep)
            {
                timestamp = modelled;
            }
            else
            {
                var elapsed = (startFrame - _lastFrame) / (double)_rate;
                var predicted = _lastTimestamp + elapsed;
                var error = modelled - predicted;
                if (Math.Abs(error) > StepThresholdSeconds)
                {
                    // Nothing was lost, but the block times no longer continue from the previous block.
                    timestamp = modelled;
                    discontinuity = true;
                }
                else
                {
                    timestamp = predicted + error * (1 - Math.Exp(-elapsed / SmoothingSeconds));
                }
            }
            // Causality: the last frame of a chunk cannot have been captured after the chunk reached the PC.
            if (timestamp > latest) timestamp = latest;

            _smootherValid = true;
            _lastFrame = startFrame;
            _lastTimestamp = timestamp;
            _expected = first + count;
            _format = header.Format;
            _secondsReceived += duration;
            _lastAudioAt = pcArrival;
            var latency = pcArrival - timestamp;
            _latencySeconds = double.IsNaN(_latencySeconds)
                ? latency
                : _latencySeconds + (latency - _latencySeconds) * LatencySmoothing;

            var flagged = (discontinuity || _pendingDiscontinuity) && _anyAccepted;
            _pendingDiscontinuity = false;
            _anyAccepted = true;

            _hub.Deliver(_pcm.AsMemory(0, frames), _rate, header.Format, timestamp, flagged, _latencySeconds * 1000.0);
            return ChunkOutcome.Accepted;
        }
    }

    /// <summary>Current numbers; <paramref name="pcNow"/> is the PC clock time the offset is evaluated for.</summary>
    public StreamSnapshot Snapshot(double pcNow)
    {
        lock (_sync)
        {
            var hasOffset = _offset.HasEstimate && !_offset.IsProvisional;
            var drift = _clockModel.DriftPpm;
            if (!double.IsNaN(drift) && _offset.HasSkew) drift += _offset.SkewPpm;
            return new StreamSnapshot(
                SampleRate: _hasEpoch ? _rate : 0,
                Format: _format,
                SecondsReceived: _secondsReceived,
                Gaps: _gaps,
                FramesLost: _framesLost,
                FramesResent: _framesResent,
                RoundTripMs: _offset.LastDelay * 1000.0,
                ClockOffsetSeconds: hasOffset ? _offset.OffsetAt(pcNow) : double.NaN,
                ClockOffsetUncertaintyMs: hasOffset ? _offset.BestDelay * 500.0 : double.NaN,
                DriftPpm: _hasEpoch ? drift : double.NaN,
                LatencyMs: _latencySeconds * 1000.0,
                LastAudioAt: _lastAudioAt,
                HasStream: _hasEpoch,
                Epoch: _epoch,
                NextFrame: _expected);
        }
    }

    /// <summary>
    /// Little-endian PCM to float. Returns false when a sample is not finite or larger than
    /// <see cref="ProbeProtocol.MaxSampleMagnitude"/>: such a chunk cannot come from a capture chain.
    /// </summary>
    internal static bool Convert(ReadOnlySpan<byte> payload, ProbeSampleFormat format, Span<float> destination)
    {
        if (format == ProbeSampleFormat.Float32)
        {
            if (BitConverter.IsLittleEndian)
            {
                MemoryMarshal.Cast<byte, float>(payload)[..destination.Length].CopyTo(destination);
            }
            else
            {
                for (var i = 0; i < destination.Length; i++)
                    destination[i] = BinaryPrimitives.ReadSingleLittleEndian(payload[(i * 4)..]);
            }

            for (var i = 0; i < destination.Length; i++)
            {
                // Written so that NaN fails the comparison too.
                if (!(MathF.Abs(destination[i]) <= ProbeProtocol.MaxSampleMagnitude)) return false;
            }
            return true;
        }

        const float scale = 1f / 32768f;
        if (BitConverter.IsLittleEndian)
        {
            var source = MemoryMarshal.Cast<byte, short>(payload);
            for (var i = 0; i < destination.Length; i++) destination[i] = source[i] * scale;
        }
        else
        {
            for (var i = 0; i < destination.Length; i++)
                destination[i] = BinaryPrimitives.ReadInt16LittleEndian(payload[(i * 2)..]) * scale;
        }
        return true;
    }
}
