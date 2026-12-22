using NoiseTrace.Analysis.Common;
using NoiseTrace.Dsp;

namespace NoiseTrace.Analysis.Detection;

/// <summary>The repetition found in one stretch of the envelope.</summary>
/// <param name="RateHz">Repetition rate.</param>
/// <param name="Strength">Share of the variation of the (logarithmic) envelope that repeats at this rate, 0 to 1.</param>
/// <param name="Autocorrelation">Autocorrelation of the envelope at one period.</param>
/// <param name="Regularity">Autocorrelation at the following periods relative to the first: 1 = steady clock, near 0 = chance or strong jitter.</param>
/// <param name="Harmonics">Number of harmonics found in the envelope spectrum, the fundamental included.</param>
/// <param name="PulseDuty">Share of the period during which the averaged envelope is above half height; NaN above a fifth of the envelope rate.</param>
/// <param name="PeakToTroughDb">Height of the averaged envelope over one period, dB; NaN like <paramref name="PulseDuty"/>.</param>
/// <param name="ModulationIndex">Amplitude of the fundamental of the linear envelope relative to its mean: 1 = fully modulated sine, up to 2 for short pulses.</param>
internal readonly record struct PeriodicityReading(double RateHz, double Strength, double Autocorrelation, double Regularity,
    int Harmonics, double PulseDuty, double PeakToTroughDb, double ModulationIndex);

/// <summary>
/// Finds the strongest repetition in a window of a level envelope. The envelope is taken relative to its running median
/// in dB, so slow level changes drop out and loud pulses do not dominate. Its power spectrum shows a repetition at f0 as
/// lines at f0, 2 f0, 3 f0 ...; the share of the power in those lines equals the autocorrelation averaged over all
/// multiples of the period, but gives a much finer rate than lags of 4 ms would.
/// Not thread-safe (owns work buffers).
/// </summary>
internal sealed class EnvelopePeriodicity
{
    private const double LineThreshold = 15;        // x mean noise density; a noise bin exceeds it with p = 3e-7
    private const double HarmonicThreshold = 6;
    private const double MinPeriodShare = 0.85;     // the highest rate that explains this share of the best result wins
    private const int MaxPeaks = 24;

    private readonly int _size;
    private readonly double _rate;
    private readonly double _binHz;
    private readonly Fft _fft;
    private readonly double[] _window;
    private readonly float[] _input;
    private readonly float[] _re;
    private readonly float[] _im;
    private readonly double[] _power;
    private readonly double[] _floor;
    private readonly double[] _scratch;
    private readonly bool[] _counted;

    /// <param name="size">Window length in envelope values.</param>
    /// <param name="rate">Envelope values per second.</param>
    public EnvelopePeriodicity(int size, double rate)
    {
        _size = size;
        _rate = rate;
        var length = Fft.MinSize;
        while (length < 2 * size) length *= 2;
        _fft = new Fft(length);
        _binHz = rate / length;
        _window = new double[size];
        for (var i = 0; i < size; i++) _window[i] = 0.5 - 0.5 * Math.Cos(2 * Math.PI * (i + 0.5) / size);
        _input = new float[length];
        _re = new float[_fft.BinCount];
        _im = new float[_fft.BinCount];
        _power = new double[_fft.BinCount];
        _floor = new double[_fft.BinCount];
        _scratch = new double[_fft.BinCount];
        _counted = new bool[_fft.BinCount];
    }

    /// <summary>Half the main lobe of the window, Hz.</summary>
    private double LobeHz => 2 * _rate / _size;

    /// <param name="relativeDb">Envelope relative to its running median, dB (one window).</param>
    /// <param name="linear">Linear envelope divided by its running median (same window).</param>
    /// <param name="minHz">Lowest rate reported. A slower repetition is recognised as such and yields null, not its double.</param>
    /// <param name="maxHz">Highest rate reported.</param>
    public PeriodicityReading? Analyse(ReadOnlySpan<float> relativeDb, ReadOnlySpan<float> linear, double minHz, double maxHz)
    {
        var total = Transform(relativeDb);
        if (!(total > 0)) return null;
        EstimateFloor();
        var firstBin = Math.Max(2, (int)(Math.Max(LobeHz, 0.4 * minHz) / _binHz));
        var peaks = FindPeaks(firstBin);
        if (peaks.Count == 0) return null;

        double bestShare = 0;
        var evaluated = new List<(double Rate, double Share, int Harmonics)>();
        foreach (var candidate in Candidates(peaks, Math.Max(LobeHz * 1.5, 0.4 * minHz), maxHz))
        {
            var (rate, share, harmonics) = Comb(candidate, total);
            if (harmonics == 0) continue;
            evaluated.Add((rate, share, harmonics));
            bestShare = Math.Max(bestShare, share);
        }

        (double Rate, double Share, int Harmonics)? chosen = null;
        foreach (var e in evaluated)
            if (e.Share >= MinPeriodShare * bestShare && (chosen is null || e.Rate > chosen.Value.Rate)) chosen = e;
        if (chosen is not { } found || found.Rate < minHz || found.Rate > maxHz) return null;

        var period = _rate / found.Rate;
        var (first, regularity) = Regularity(period);
        var (duty, height) = Fold(relativeDb, period);
        return new PeriodicityReading(found.Rate, Math.Min(1, found.Share), first, regularity, found.Harmonics, duty, height,
            ModulationIndex(linear, found.Rate));
    }

    /// <summary>
    /// Strongest line within a range relative to the local noise density, for tests at a known rate. Returns 0 when the
    /// range cannot be resolved.
    /// </summary>
    public (double Ratio, double Hz) StrongestLine(ReadOnlySpan<float> relativeDb, double lowHz, double highHz)
    {
        if (!(Transform(relativeDb) > 0)) return (0, double.NaN);
        EstimateFloor();
        var from = Math.Max(2, (int)Math.Ceiling(Math.Max(lowHz, LobeHz) / _binHz));
        var to = Math.Min(_power.Length - 2, (int)Math.Floor(highHz / _binHz));
        var best = 0;
        for (var k = from; k <= to; k++)
            if (best == 0 || _power[k] / _floor[k] > _power[best] / _floor[best]) best = k;
        return best == 0 ? (0, double.NaN) : (_power[best] / _floor[best], best * _binHz);
    }

    /// <summary>Amplitude of the repetition at a known rate relative to the mean of the linear envelope.</summary>
    public double ModulationIndex(ReadOnlySpan<float> linear, double hz)
    {
        double re = 0, im = 0, mean = 0;
        for (var i = 0; i < _size; i++)
        {
            var angle = 2 * Math.PI * hz * i / _rate;
            var x = _window[i] * linear[i];
            re += x * Math.Cos(angle);
            im += x * Math.Sin(angle);
            mean += x;
        }

        if (!(mean > 0)) return double.NaN;
        // Averaging over a block of 1 / rate seconds damps the modulation by sinc(f / rate).
        var phase = Math.PI * hz / _rate;
        return 2 * Math.Sqrt(re * re + im * im) / mean * phase / Math.Sin(phase);
    }

    private double Transform(ReadOnlySpan<float> values)
    {
        double mean = 0;
        for (var i = 0; i < _size; i++) mean += values[i];
        mean /= _size;
        Array.Clear(_input);
        for (var i = 0; i < _size; i++) _input[i] = (float)(_window[i] * (values[i] - mean));
        _fft.Forward(_input, _re, _im);
        double total = 0;
        for (var k = 0; k < _power.Length; k++)
        {
            _power[k] = (double)_re[k] * _re[k] + (double)_im[k] * _im[k];
            if (k > 0) total += _power[k];
        }

        return total;
    }

    /// <summary>Noise density: median over about 1/8 of the range around each frequency; lines are too narrow to matter.</summary>
    private void EstimateFloor()
    {
        const int segments = 16;
        Span<double> level = stackalloc double[segments];
        var first = Math.Max(1, (int)(LobeHz / _binHz));
        var width = (_power.Length - first) / (double)segments;
        for (var s = 0; s < segments; s++)
        {
            var from = first + (int)(Math.Max(0, s - 0.5) * width);
            var to = Math.Min(_power.Length, first + (int)((s + 1.5) * width));
            _power.AsSpan(from, to - from).CopyTo(_scratch);
            // The power of noise is exponentially distributed: its median is ln 2 times the mean.
            level[s] = RobustStats.MedianInPlace(_scratch.AsSpan(0, to - from)) / Math.Log(2);
        }

        for (var k = 0; k < _floor.Length; k++)
        {
            var position = Math.Clamp((k - first) / width - 0.5, 0, segments - 1);
            var s = Math.Min((int)position, segments - 2);
            _floor[k] = Math.Max(1e-12, level[s] + (level[s + 1] - level[s]) * (position - s));
        }
    }

    /// <summary>The strongest local maxima above the line threshold, in ascending frequency.</summary>
    private List<double> FindPeaks(int firstBin)
    {
        var peaks = new List<(double Hz, double Power)>();
        for (var k = firstBin; k < _power.Length - 1; k++)
            if (_power[k] > _power[k - 1] && _power[k] >= _power[k + 1] && _power[k] > LineThreshold * _floor[k])
                peaks.Add(((k + Offset(k)) * _binHz, _power[k]));
        peaks.Sort(static (a, b) => b.Power.CompareTo(a.Power));
        if (peaks.Count > MaxPeaks) peaks.RemoveRange(MaxPeaks, peaks.Count - MaxPeaks);

        // Side lobes of a strong line.
        var strongest = peaks.Count > 0 ? peaks[0].Power : 0;
        return [.. peaks.Where(p => p.Power > 1e-3 * strongest).Select(p => p.Hz).Order()];
    }

    private double Offset(int k)
    {
        double a = Math.Log(_power[k - 1] + 1e-30), b = Math.Log(_power[k] + 1e-30), c = Math.Log(_power[k + 1] + 1e-30);
        var curvature = a - 2 * b + c;
        return curvature < 0 ? Math.Clamp(0.5 * (a - c) / curvature, -0.5, 0.5) : 0;
    }

    private static IEnumerable<double> Candidates(List<double> peaks, double minHz, double maxHz)
    {
        var seen = new List<double>();
        for (var p = 0; p < peaks.Count; p++)
        {
            for (var divisor = 1; divisor <= 6; divisor++)
                if (Fresh(peaks[p] / divisor)) yield return peaks[p] / divisor;
            // Of a train of short pulses all harmonics are equally strong; their distance is the rate.
            if (p > 0 && Fresh(peaks[p] - peaks[p - 1])) yield return peaks[p] - peaks[p - 1];
        }

        bool Fresh(double hz)
        {
            if (hz < minHz || hz > maxHz * 1.01 || seen.Any(s => Math.Abs(s - hz) < 0.002 * hz)) return false;
            seen.Add(hz);
            return true;
        }
    }

    /// <summary>
    /// Follows the harmonics of a candidate upwards, refining the rate on the way, and sums the power in the lines.
    /// Harmonics above half the envelope rate appear folded back; without them a gate at 100 Hz, whose second and third
    /// harmonic fold to 50 Hz, would be taken for a repetition at 50 Hz. Folded lines are damped by the averaging over one
    /// envelope value, so a line that is not clearly weaker than the fundamental is something else. Slower repetitions have
    /// enough harmonics of their own.
    /// </summary>
    private (double Rate, double Share, int Harmonics) Comb(double candidate, double total)
    {
        double sumKf = 0, sumKk = 0, power = 0;
        var rate = candidate;
        var harmonics = 0;
        var nyquist = _rate / 2;
        double fundamental = 0;
        Array.Clear(_counted);
        for (var k = 1; k * rate < (candidate >= _rate / 6 ? 3 * nyquist : nyquist - LobeHz / 2); k++)
        {
            var isFolded = k * rate >= nyquist - LobeHz / 2;
            var centre = RepetitionDetector.Folded(k * rate, _rate);
            if (isFolded && (centre < LobeHz || centre > nyquist - LobeHz / 2)) continue;
            var reach = Math.Min(0.4 * rate, LobeHz / 2 + 0.003 * centre);
            var from = Math.Max(1, (int)Math.Ceiling((centre - reach) / _binHz));
            var to = Math.Min(_power.Length - 2, (int)Math.Floor((centre + reach) / _binHz));
            var best = from;
            for (var b = from + 1; b <= to; b++)
                if (_power[b] > _power[best]) best = b;
            if (_power[best] < HarmonicThreshold * _floor[best]) continue;
            if (k == 1) fundamental = _power[best];
            if (isFolded && _power[best] > 0.5 * fundamental) continue;
            if (!isFolded)
            {
                harmonics++;
                var hz = (best + Offset(best)) * _binHz;
                sumKf += k * hz;
                sumKk += k * k;
                rate = sumKf / sumKk;
            }

            // Main lobe, without the noise underneath.
            var half = (int)Math.Round(Math.Min(0.5 * rate, LobeHz) / _binHz);
            for (var b = Math.Max(1, best - half); b <= Math.Min(_power.Length - 1, best + half); b++)
            {
                if (_counted[b]) continue;
                _counted[b] = true;
                power += Math.Max(0, _power[b] - _floor[b]);
            }
        }

        return (rate, power / total, harmonics);
    }

    /// <summary>Autocorrelation at one period, and how well it holds over the next periods.</summary>
    private (double First, double Regularity) Regularity(double period)
    {
        var first = Autocorrelation(period);
        var count = Math.Min(8, (int)(0.5 * _size / period));
        if (count < 2 || first <= 0) return (first, 0);
        double sum = 0;
        for (var k = 2; k <= count; k++) sum += Autocorrelation(k * period);
        return (first, Math.Clamp(sum / (count - 1) / first, 0, 1));
    }

    /// <summary>Normalised autocorrelation at a fractional lag, from the power spectrum, corrected for the window.</summary>
    private double Autocorrelation(double lag)
    {
        double sum = 0, total = 0;
        var step = 2 * Math.PI * lag / _fft.Size;
        for (var k = 1; k < _power.Length; k++)
        {
            sum += _power[k] * Math.Cos(step * k);
            total += _power[k];
        }

        double overlap = 0, energy = 0;
        var shift = (int)Math.Round(lag);
        for (var i = 0; i < _size; i++)
        {
            energy += _window[i] * _window[i];
            if (i + shift < _size) overlap += _window[i] * _window[i + shift];
        }

        return overlap > 0 ? sum / total * energy / overlap : 0;
    }

    /// <summary>Average envelope over one period: width of the pulse at half height and its height.</summary>
    private (double Duty, double HeightDb) Fold(ReadOnlySpan<float> values, double period)
    {
        if (period < 5) return (double.NaN, double.NaN);
        var bins = Math.Min(50, (int)period);
        Span<double> sum = stackalloc double[bins];
        Span<int> count = stackalloc int[bins];
        for (var i = 0; i < _size; i++)
        {
            var phase = i / period;
            var bin = Math.Min(bins - 1, (int)((phase - Math.Floor(phase)) * bins));
            sum[bin] += values[i];
            count[bin]++;
        }

        double low = double.PositiveInfinity, high = double.NegativeInfinity;
        for (var b = 0; b < bins; b++)
        {
            sum[b] = count[b] > 0 ? sum[b] / count[b] : 0;
            low = Math.Min(low, sum[b]);
            high = Math.Max(high, sum[b]);
        }

        var above = 0;
        for (var b = 0; b < bins; b++)
            if (sum[b] > (low + high) / 2) above++;
        return (above / (double)bins, high - low);
    }
}
