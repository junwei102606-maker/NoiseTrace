using NoiseTrace.Core;

namespace NoiseTrace.Dsp.Internal;

/// <summary>
/// Looks for the footprint of an automatic gain control. When a sound stops, an AGC has turned the gain down; the
/// remaining background is too quiet at first and then rises for a while, by the same number of dB in every band. When a
/// sound starts, the level overshoots and is pulled down in the same uniform way. Ordinary sounds do neither: their
/// level settles at once or decays, and rarely by the same amount at all frequencies.
/// <para>Only abrupt level steps followed by at least 0.6 s without another step can be examined.</para>
/// </summary>
internal sealed class GainRegulationDetector
{
    private const int Bands = 8;
    private const double LowHz = 600;
    private const double HighHz = 10000;
    private const double StepDb = 3.5;
    private const double MinResponseDb = 2;
    private const double MaxSpreadDb = 1.2;
    private const double MinActiveDb = -110;
    private const double HorizonSeconds = 4;
    private const double MinHorizonSeconds = 0.6;
    private const double StartSettleSeconds = 8;
    private const int Side = 4;

    private readonly int[] _edges = new int[Bands + 1];
    private readonly double _noiseBandwidth;
    private readonly double _frameSeconds;
    private readonly int _horizon;
    private readonly int _capacity;
    private readonly double[] _levels;      // band power per frame, ring
    private readonly double[] _change;      // common level change around a frame, dB, ring
    private readonly double[] _a = new double[Bands];
    private readonly double[] _b = new double[Bands];
    private readonly double[] _differences = new double[Bands];
    private readonly double[] _startLevels = new double[Bands];
    private long _frames;
    private long _pending = -1;
    private int _pendingSign;
    private bool _stepSinceStart;

    public GainRegulationDetector(int bins, double binHz, double noiseBandwidth, double frameSeconds)
    {
        _noiseBandwidth = noiseBandwidth;
        _frameSeconds = frameSeconds;
        var high = Math.Min(HighHz, 0.8 * (bins - 1) * binHz);
        for (var b = 0; b <= Bands; b++)
            _edges[b] = (int)Math.Round(LowHz * Math.Pow(high / LowHz, b / (double)Bands) / binHz);
        for (var b = 1; b <= Bands; b++) _edges[b] = Math.Max(_edges[b], _edges[b - 1] + 1);
        _horizon = (int)(HorizonSeconds / frameSeconds);
        _capacity = _horizon + 64;
        _levels = new double[_capacity * Bands];
        _change = new double[_capacity];
    }

    /// <summary>Steps examined since the last <see cref="TakeCounts"/>.</summary>
    public int Steps { get; private set; }
    /// <summary>Down-steps followed by a uniform rise.</summary>
    public int Recoveries { get; private set; }
    /// <summary>Up-steps followed by a uniform fall to a level above the old one.</summary>
    public int Overshoots { get; private set; }
    /// <summary>Sum of the responses of all regulated steps in dB.</summary>
    public double ResponseDb { get; private set; }

    /// <summary>Uniform fall of the level over the first seconds; NaN until it can be told.</summary>
    public double StartFadeDb { get; private set; } = double.NaN;

    public void TakeCounts(out int steps, out int recoveries, out int overshoots, out double responseDb)
    {
        (steps, recoveries, overshoots, responseDb) = (Steps, Recoveries, Overshoots, ResponseDb);
        Steps = Recoveries = Overshoots = 0;
        ResponseDb = 0;
    }

    /// <summary>Samples were lost: levels before and after must not be compared.</summary>
    public void Break()
    {
        _frames = 0;
        _pending = -1;
        _stepSinceStart = true; // the start of the stream cannot be judged any more
    }

    /// <summary>Forgets everything, including that the stream has started.</summary>
    public void Reset()
    {
        Break();
        _stepSinceStart = false;
        StartFadeDb = double.NaN;
        TakeCounts(out _, out _, out _, out _);
    }

    public void Add(ReadOnlySpan<float> power)
    {
        var slot = (int)(_frames % _capacity) * Bands;
        for (var b = 0; b < Bands; b++)
        {
            double sum = 0;
            for (var k = _edges[b]; k < _edges[b + 1]; k++) sum += power[k];
            _levels[slot + b] = sum / _noiseBandwidth;
        }

        _frames++;
        JudgeStart();

        // The change around frame c needs Side frames after it; a step is a local extreme of that change.
        var c = _frames - 1 - Side;
        if (c < Side) return;
        Mean(c - Side, c, _a);
        Mean(c + 1, c + 1 + Side, _b);
        _change[c % _capacity] = CommonDifference(_a, _b, out _);

        var m = c - Side;
        if (m >= 2 * Side && IsStep(m))
        {
            _stepSinceStart = true;
            if (_pending >= 0) Assess(_pending, _pendingSign, m - Side);
            _pending = m;
            _pendingSign = Math.Sign(_change[m % _capacity]);
        }
        else if (_pending >= 0 && _frames - 1 - _pending >= _horizon)
        {
            Assess(_pending, _pendingSign, _frames);
            _pending = -1;
        }
    }

    private bool IsStep(long m)
    {
        var value = Math.Abs(_change[m % _capacity]);
        if (!(value >= StepDb)) return false;
        for (var i = m - Side; i <= m + Side; i++)
        {
            var other = Math.Abs(_change[i % _capacity]);
            if (other > value || (other == value && i < m)) return false;
        }

        return true;
    }

    private void Assess(long step, int sign, long end)
    {
        var settle = Math.Max(1, (int)(0.3 / _frameSeconds));
        if ((end - step) * _frameSeconds < MinHorizonSeconds + 0.3) return;
        Steps++;

        Mean(end - settle, end, _b);
        Mean(step + 1, step + 1 + Side, _a);
        var response = -sign * CommonDifference(_a, _b, out var spread);
        if (sign < 0)
        {
            // The sound may take a while to die away: the recovery starts at the lowest point of the next second.
            const int length = 2 * Side;
            var last = Math.Min(step + (long)(1 / _frameSeconds), end - settle - length);
            for (var from = step + 1 + Side; from <= last; from += Side)
            {
                Mean(from, from + length, _a);
                var rise = CommonDifference(_a, _b, out var riseSpread);
                if (rise > response && riseSpread <= MaxSpreadDb) (response, spread) = (rise, riseSpread);
            }
        }

        if (!(response >= MinResponseDb) || spread > MaxSpreadDb) return;
        if (sign < 0)
        {
            Recoveries++;
        }
        else
        {
            // An impact that simply dies away also falls after its onset, but back to where it came from.
            Mean(Math.Max(0, step - Side), step, _a);
            if (!(CommonDifference(_a, _b, out _) >= 1)) return;
            Overshoots++;
        }

        ResponseDb += response;
    }

    private void JudgeStart()
    {
        if (_stepSinceStart) return;
        var seconds = _frames * _frameSeconds;
        var earlyEnd = (int)(0.5 / _frameSeconds);
        if (_frames == earlyEnd) Mean((int)(0.1 / _frameSeconds), earlyEnd, _startLevels);
        if (seconds < StartSettleSeconds) return;
        _stepSinceStart = true;
        Mean(_frames - (int)(2 / _frameSeconds), _frames, _b);
        var fall = -CommonDifference(_startLevels, _b, out var spread);
        StartFadeDb = fall >= MinResponseDb && spread <= 3 ? fall : 0;
    }

    private void Mean(long from, long to, double[] result)
    {
        Array.Clear(result);
        from = Math.Max(from, _frames - _capacity);
        for (var f = from; f < to; f++)
        {
            var slot = (int)(f % _capacity) * Bands;
            for (var b = 0; b < Bands; b++) result[b] += _levels[slot + b];
        }

        for (var b = 0; b < Bands; b++) result[b] /= Math.Max(1, to - from);
    }

    /// <summary>Median over the active bands of the level difference b - a in dB, and its robust spread.</summary>
    private double CommonDifference(double[] a, double[] b, out double spread)
    {
        var count = 0;
        for (var i = 0; i < Bands; i++)
        {
            double before = Db.FromPower(a[i]), after = Db.FromPower(b[i]);
            if (Math.Max(before, after) > MinActiveDb) _differences[count++] = after - before;
        }

        spread = double.PositiveInfinity;
        if (count < Bands / 2) return 0;
        var values = _differences.AsSpan(0, count);
        values.Sort();
        var median = Middle(values);
        for (var i = 0; i < count; i++) values[i] = Math.Abs(values[i] - median);
        values.Sort();
        spread = 1.48 * Middle(values);
        return median;
    }

    private static double Middle(ReadOnlySpan<double> sorted) =>
        (sorted[(sorted.Length - 1) / 2] + sorted[sorted.Length / 2]) / 2;
}
