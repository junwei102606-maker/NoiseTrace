using NoiseTrace.Core;
using NoiseTrace.Core.Audio;
using NoiseTrace.Dsp.Internal;

namespace NoiseTrace.Dsp;

/// <summary>Whether a signal is arriving at all.</summary>
public enum SignalPresence
{
    /// <summary>Less than a second of audio has been seen.</summary>
    Unknown,
    /// <summary>There is a usable signal.</summary>
    Present,
    /// <summary>The slow level has been below <see cref="LevelMeter.LowLevelDb"/> for at least a second.</summary>
    VeryLow,
    /// <summary>Every sample has had the same value for at least a second: muted, blocked or gated input.</summary>
    None,
}

/// <summary>One consistent reading of a <see cref="LevelMeter"/>. Levels are dBFS; NaN = nothing measured yet.</summary>
public readonly record struct LevelSnapshot
{
    /// <summary>Clock time of the newest sample.</summary>
    public double Time { get; init; }
    /// <summary>RMS level with a 125 ms time constant (full-scale sine = 0 dBFS), DC removed.</summary>
    public float FastRmsDb { get; init; }
    /// <summary>RMS level with a 1 s time constant, DC removed.</summary>
    public float SlowRmsDb { get; init; }
    /// <summary>Highest absolute sample of the last 100 ms (|x| = 1 is 0 dBFS), DC included.</summary>
    public float PeakDb { get; init; }
    /// <summary>Highest peak of the last <see cref="LevelMeter.PeakHoldSeconds"/> s, then falling at 20 dB/s.</summary>
    public float PeakHoldDb { get; init; }
    /// <summary>True when clipping was detected within the last 100 ms.</summary>
    public bool Clipped { get; init; }
    /// <summary>Clipped samples since start or reset. Poll this to catch every event at a low refresh rate.</summary>
    public long ClippedSamples { get; init; }
    /// <summary>Clock time of the most recent clipping; NaN when there was none.</summary>
    public double LastClipTime { get; init; }
    /// <summary>Whether a signal is arriving.</summary>
    public SignalPresence Presence { get; init; }
    /// <summary>How long the input has been constant (digital silence), seconds.</summary>
    public double ConstantSeconds { get; init; }

    /// <summary>The reading before any audio arrived.</summary>
    public static LevelSnapshot Empty { get; } = new()
    {
        Time = double.NaN,
        FastRmsDb = float.NaN,
        SlowRmsDb = float.NaN,
        PeakDb = float.NaN,
        PeakHoldDb = float.NaN,
        LastClipTime = double.NaN,
    };
}

/// <summary>
/// Live level meter: fast and slow RMS, sample peak with hold, clipping and silence detection.
/// <para>Threading: <see cref="Process(in AudioBlock)"/> is called by one thread at a time; <see cref="Latest"/>,
/// <see cref="Version"/> and <see cref="Reset"/> may be used from any thread.</para>
/// </summary>
public sealed class LevelMeter
{
    /// <summary>Slow level below which the input counts as very low.</summary>
    public const float LowLevelDb = -70f;

    private const double FastSeconds = 0.125;
    private const double SlowSeconds = 1.0;
    private const double PeakDecayDbPerSecond = 20;
    private const int PeakSlots = 10; // of 10 ms each

    private readonly Lock _gate = new();
    private LevelSnapshot _latest = LevelSnapshot.Empty;
    private long _version;
    private long _resetCount;

    // Owned by the processing thread.
    private long _seenReset;
    private int _sampleRate;
    private DcBlocker _dc = new(48000);
    private ClipDetector _clip = new(48000);
    private double _fastWeight, _slowWeight;
    private double _fast, _slow, _fastNorm, _slowNorm;
    private readonly float[] _slotPeaks = new float[PeakSlots];
    private readonly bool[] _slotClips = new bool[PeakSlots];
    private int _slot, _slotLength, _slotFill;
    private float _heldPeak;        // linear
    private double _heldAge;
    private float _previous;
    private long _constantRun;
    private long _lowRun;
    private long _total;
    private double _lastClipTime = double.NaN;

    /// <summary>Creates a meter.</summary>
    /// <param name="peakHoldSeconds">How long <see cref="LevelSnapshot.PeakHoldDb"/> holds a peak.</param>
    public LevelMeter(double peakHoldSeconds = 2)
    {
        if (!(peakHoldSeconds >= 0)) throw new ArgumentOutOfRangeException(nameof(peakHoldSeconds));
        PeakHoldSeconds = peakHoldSeconds;
    }

    /// <summary>Peak hold time in seconds.</summary>
    public double PeakHoldSeconds { get; }

    /// <summary>Increases with every processed block and on reset.</summary>
    public long Version => Interlocked.Read(ref _version);

    /// <summary>The latest reading.</summary>
    public LevelSnapshot Latest
    {
        get
        {
            lock (_gate) return _latest;
        }
    }

    /// <summary>Clears all readings and counters.</summary>
    public void Reset()
    {
        lock (_gate)
        {
            _resetCount++;
            _latest = LevelSnapshot.Empty;
            _version++;
        }
    }

    /// <summary>Feeds one block of audio.</summary>
    public void Process(in AudioBlock block) =>
        Process(block.Samples.Span, block.SampleRate, block.Timestamp, block.Flags);

    /// <summary>Feeds audio samples; <paramref name="timestamp"/> is the clock time of the first one.</summary>
    public void Process(ReadOnlySpan<float> samples, int sampleRate, double timestamp,
        AudioBlockFlags flags = AudioBlockFlags.None)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(sampleRate, 1);
        long reset;
        lock (_gate) reset = _resetCount;
        if (reset != _seenReset || sampleRate != _sampleRate)
        {
            _seenReset = reset;
            Configure(sampleRate);
        }

        if ((flags & AudioBlockFlags.Discontinuity) != 0) _clip.BreakRun();
        var measured = false;
        foreach (var run in new UsableRuns(samples))
        {
            if (run.AfterGap || _openGap) _clip.BreakRun();
            _openGap = false;
            Measure(samples.Slice(run.Offset, run.Length), timestamp + run.Offset / (double)sampleRate);
            measured = true;
        }

        _openGap |= UsableRuns.EndsInGap(samples);
        if (measured) Publish(timestamp + samples.Length / (double)sampleRate);
    }

    private bool _openGap;

    private void Configure(int sampleRate)
    {
        _sampleRate = sampleRate;
        _dc = new DcBlocker(sampleRate);
        _clip = new ClipDetector(sampleRate);
        _fastWeight = 1 - Math.Exp(-1 / (FastSeconds * sampleRate));
        _slowWeight = 1 - Math.Exp(-1 / (SlowSeconds * sampleRate));
        _fast = _slow = _fastNorm = _slowNorm = 0;
        Array.Clear(_slotPeaks);
        Array.Clear(_slotClips);
        _slot = _slotFill = 0;
        _slotLength = Math.Max(1, sampleRate / 100);
        _heldPeak = 0;
        _heldAge = 0;
        _previous = float.NaN;
        _constantRun = _lowRun = _total = 0;
        _lastClipTime = double.NaN;
    }

    private void Measure(ReadOnlySpan<float> samples, double timestamp)
    {
        var processed = 0;
        while (processed < samples.Length)
        {
            var part = samples.Slice(processed, Math.Min(samples.Length - processed, _slotLength - _slotFill));
            var peak = _slotPeaks[_slot];
            foreach (var x in part)
            {
                peak = MathF.Max(peak, MathF.Abs(x));
                var y = _dc.Process((double)x);
                var square = y * y;
                _fast += _fastWeight * (square - _fast);
                _slow += _slowWeight * (square - _slow);
                _fastNorm += _fastWeight * (1 - _fastNorm); // removes the start-up bias of the averages
                _slowNorm += _slowWeight * (1 - _slowNorm);
                _constantRun = x == _previous ? _constantRun + 1 : 0;
                _previous = x;
            }

            _slotPeaks[_slot] = peak;
            _total += part.Length;
            processed += part.Length;
            if (_clip.Process(part) > 0)
            {
                _slotClips[_slot] = true;
                _lastClipTime = timestamp + processed / (double)_sampleRate;
            }

            _slotFill += part.Length;
            if (_slotFill == _slotLength) FinishSlot(peak);
        }
    }

    private void FinishSlot(float peak)
    {
        var seconds = _slotLength / (double)_sampleRate;
        if (peak >= _heldPeak)
        {
            _heldPeak = peak;
            _heldAge = 0;
        }
        else
        {
            _heldAge += seconds;
            if (_heldAge > PeakHoldSeconds)
                _heldPeak = MathF.Max(peak, _heldPeak * (float)Db.ToAmplitude(-PeakDecayDbPerSecond * seconds));
        }

        _lowRun = Db.FromPower(2 * _slow / _slowNorm) < LowLevelDb ? _lowRun + _slotLength : 0;
        _slotFill = 0;
        _slot = (_slot + 1) % PeakSlots;
        _slotPeaks[_slot] = 0;
        _slotClips[_slot] = false;
    }

    private void Publish(double time)
    {
        var peak = 0f;
        var clipped = false;
        for (var i = 0; i < PeakSlots; i++)
        {
            peak = MathF.Max(peak, _slotPeaks[i]);
            clipped |= _slotClips[i];
        }

        var presence = _constantRun >= _sampleRate ? SignalPresence.None
            : _total < _sampleRate ? SignalPresence.Unknown
            : _lowRun >= _sampleRate ? SignalPresence.VeryLow
            : SignalPresence.Present;
        var snapshot = new LevelSnapshot
        {
            Time = time,
            FastRmsDb = Db.FromPower(2 * _fast / _fastNorm),
            SlowRmsDb = Db.FromPower(2 * _slow / _slowNorm),
            PeakDb = Db.FromAmplitude(peak),
            PeakHoldDb = Db.FromAmplitude(MathF.Max(peak, _heldPeak)),
            Clipped = clipped,
            ClippedSamples = _clip.ClippedSamples,
            LastClipTime = _lastClipTime,
            Presence = presence,
            ConstantSeconds = _constantRun / (double)_sampleRate,
        };
        lock (_gate)
        {
            if (_resetCount != _seenReset) return;
            _latest = snapshot;
            _version++;
        }
    }
}
