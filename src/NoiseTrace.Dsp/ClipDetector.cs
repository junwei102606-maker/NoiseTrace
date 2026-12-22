namespace NoiseTrace.Dsp;

/// <summary>
/// Finds clipped samples by their shape: runs of practically identical samples at a waveform extreme, entered or left
/// by a sharp step.
/// <list type="bullet">
/// <item>Hard clipping: at least 3 such samples at or above <see cref="HardThreshold"/>.</item>
/// <item>Upstream clipping (the signal was clipped first and attenuated later, e.g. by a gain control): a run of at
/// least 4 samples (83 µs at 48 kHz, scaled with the sample rate) between half and full scale.</item>
/// <item>Overs: any sample beyond ±1.0, possible in floating-point streams.</item>
/// </list>
/// A loud but undistorted sine is not reported. Results do not depend on how the stream is cut into blocks.
/// Not thread-safe.
/// </summary>
public sealed class ClipDetector
{
    /// <summary>-0.1 dBFS: level from which a flat run counts as hard clipping.</summary>
    public const float HardThreshold = 0.98855309f;

    /// <summary>One 16-bit step: samples this close together count as identical.</summary>
    private const float Tolerance = 1f / 32768;
    private const float Shoulder = 8 * Tolerance;
    private const float UpstreamThreshold = 0.5f;
    private const int HardRun = 3;

    private readonly int _upstreamRun;
    private float _level;       // first sample of the current run
    private float _before;      // sample preceding the run
    private int _length;
    private bool _counted;      // the current run is already known to be hard clipping

    /// <summary>Creates a detector for a sample rate.</summary>
    public ClipDetector(int sampleRate)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(sampleRate, 1);
        _upstreamRun = Math.Max(4, (int)Math.Ceiling(sampleRate * 4 / 48000.0));
    }

    /// <summary>Samples in hard-clipped runs, plus overs outside such runs.</summary>
    public long HardClippedSamples { get; private set; }

    /// <summary>Samples in flat runs below full scale.</summary>
    public long UpstreamClippedSamples { get; private set; }

    /// <summary>Samples beyond ±1.0.</summary>
    public long Overs { get; private set; }

    /// <summary>Samples processed.</summary>
    public long TotalSamples { get; private set; }

    /// <summary>All samples recognised as clipped.</summary>
    public long ClippedSamples => HardClippedSamples + UpstreamClippedSamples;

    /// <summary>Feeds samples and returns how many of them completed or extended a clipped run.</summary>
    public long Process(ReadOnlySpan<float> samples)
    {
        var before = ClippedSamples;
        foreach (var x in samples)
        {
            var over = MathF.Abs(x) > 1f;
            if (over) Overs++;

            if (_length > 0 && MathF.Abs(x - _level) <= Tolerance)
            {
                _length++;
                if (_counted)
                {
                    HardClippedSamples++;
                    continue;
                }

                if (_length >= HardRun && MathF.Abs(_level) >= HardThreshold && IsStep(_before))
                {
                    _counted = true;
                    HardClippedSamples += MathF.Abs(_level) > 1f ? 1 : _length; // overs were counted one by one
                    continue;
                }
            }
            else
            {
                CloseRun(x);
                _before = _level;
                _level = x;
                _length = 1;
                _counted = false;
            }

            if (over) HardClippedSamples++;
        }

        TotalSamples += samples.Length;
        return ClippedSamples - before;
    }

    /// <summary>Forgets the current run but keeps the counters (call when samples were lost).</summary>
    public void BreakRun()
    {
        _length = 0;
        _counted = false;
        _before = _level = 0;
    }

    /// <summary>Clears all counters and state.</summary>
    public void Reset()
    {
        BreakRun();
        HardClippedSamples = UpstreamClippedSamples = Overs = TotalSamples = 0;
    }

    private void CloseRun(float after)
    {
        if (_counted) return;
        var magnitude = MathF.Abs(_level);
        if (magnitude > 1f) return;
        if (_length >= HardRun && magnitude >= HardThreshold && IsStep(after))
            HardClippedSamples += _length;
        else if (_length >= _upstreamRun && magnitude >= UpstreamThreshold && IsStep(_before) && IsStep(after))
            UpstreamClippedSamples += _length;
    }

    /// <summary>Whether a neighbouring sample lies clearly closer to zero than the run.</summary>
    private bool IsStep(float neighbour) => MathF.CopySign(1f, _level) * (_level - neighbour) > Shoulder;
}
