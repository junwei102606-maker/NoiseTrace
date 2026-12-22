using NoiseTrace.Core;
using NoiseTrace.Core.Signal;

namespace NoiseTrace.Dsp.Internal;

/// <summary>
/// Finds tonal peaks in consecutive power spectra. Two detectors run side by side:
/// <list type="bullet">
/// <item><b>Immediate</b>: peaks of the current spectrum about 12.5 dB above the noise floor. Catches strong, new and
/// drifting tones without delay and measures them on the current spectrum alone.</item>
/// <item><b>Averaged</b>: peaks at least 6 dB above the floor of the mean of the last 16 spectra. Finds weak steady tones
/// that a single spectrum cannot separate from noise; they are measured on the mean of the last four spectra. A weak
/// tone that moves more than about one bin per second smears in the average and may be missed until it is strong enough
/// for the immediate detector.</item>
/// </list>
/// Both thresholds correspond to the same false-alarm rate, roughly 1e-7 per bin and spectrum, and allow for the
/// uncertainty of the floor estimate, so they are a little higher at low frequencies where fewer bins describe the floor.
/// </summary>
internal sealed class ToneFinder
{
    private const int LongAverage = 16;
    private const int ShortAverage = 4;
    private const double MinRatio = 4;              // 6 dB above the floor
    private const double FalseAlarmSigmas = 5.2;    // one-sided 1e-7
    private const float FloorSigmas = 2;            // allowance for the error of the floor estimate
    private const double MinToneHz = 20;
    private const float MinPower = 1e-14f;          // -140 dBFS: below any converter's noise
    private const double MaxWidthOfCriticalBand = 0.15;

    private readonly int _bins;
    private readonly double _binHz;
    private readonly double _noiseBandwidth;
    private readonly int _maxTones;
    private readonly WindowKind _window;
    private readonly int _mainLobe;
    private readonly int _firstBin;
    private readonly int _lastBin;
    private readonly NoiseFloorEstimator _floorEstimator;
    private readonly double[] _independent;         // equivalent independent spectra in a mean of n
    private readonly float[] _floorError;           // allowance per bin for a single spectrum
    private readonly float[][] _ring;
    private readonly float[] _mean;
    private readonly float[] _meanFloor;
    private readonly float[] _recent;
    private readonly float[] _currentFloor;
    private readonly double[] _currentNoise;        // prefix sums over bins that belong to no tone
    private readonly double[] _recentNoise;
    private readonly int[] _free;
    private readonly bool[] _claimed;
    private readonly List<Candidate> _candidates = [];
    private readonly List<Tone> _tones = [];
    private int _count;
    private int _next;

    private readonly record struct Candidate(int Bin, float Power, float Floor, bool Immediate);

    private struct Tone
    {
        public int Peak;
        public float Floor;
        public bool Immediate;
        public double Hz;
        public double Power;        // of the tone alone, full-scale sine = 1
        public double Prominence;   // dB
    }

    public ToneFinder(int bins, double binHz, SpectralWindow window, int hop, int maxTones)
    {
        _bins = bins;
        _binHz = binHz;
        _window = window.Kind;
        _noiseBandwidth = window.NoiseBandwidthBins;
        _maxTones = maxTones;
        _mainLobe = window.Kind switch
        {
            WindowKind.Rectangular => 1,
            WindowKind.Hann or WindowKind.Hamming => 2,
            WindowKind.Blackman => 3,
            WindowKind.BlackmanHarris => 4,
            _ => 5,
        };
        _firstBin = Math.Max((int)Math.Ceiling(MinToneHz / binHz), _mainLobe + 2);
        _lastBin = bins - _mainLobe - 3;
        _floorEstimator = new NoiseFloorEstimator(bins, binHz);
        _independent = IndependentAverages(window, hop);
        _floorError = new float[bins];
        for (var k = 2; k < bins; k++) _floorError[k] = FloorSigmas * _floorEstimator.RelativeError(k, _noiseBandwidth);
        _ring = new float[LongAverage][];
        for (var i = 0; i < LongAverage; i++) _ring[i] = new float[bins];
        _mean = new float[bins];
        _meanFloor = new float[bins];
        _recent = new float[bins];
        _currentFloor = new float[bins];
        _currentNoise = new double[bins + 1];
        _recentNoise = new double[bins + 1];
        _free = new int[bins + 1];
        _claimed = new bool[bins];
    }

    /// <summary>Noise floor of the spectrum passed to the last <see cref="Find"/> call, mean power per bin.</summary>
    public ReadOnlySpan<float> CurrentFloor => _currentFloor;

    /// <summary>Forgets earlier spectra.</summary>
    public void Reset()
    {
        _count = 0;
        _next = 0;
    }

    /// <summary>Adds the next spectrum and returns its tones, strongest prominence first.</summary>
    public TonalPeak[] Find(ReadOnlySpan<float> current)
    {
        Accumulate(current);
        _floorEstimator.Estimate(current, 1, _currentFloor);
        _floorEstimator.Estimate(_mean, _independent[_count], _meanFloor);

        CollectCandidates(current);
        if (_candidates.Count == 0) return [];
        ClaimBands(current);
        if (_tones.Count == 0) return [];
        ComputeProminence(current);

        _tones.Sort(static (a, b) => b.Prominence.CompareTo(a.Prominence));
        var result = new TonalPeak[Math.Min(_maxTones, _tones.Count)];
        for (var i = 0; i < result.Length; i++)
        {
            var tone = _tones[i];
            result[i] = new TonalPeak((float)tone.Hz, Db.FromPower(tone.Power), (float)tone.Prominence);
        }

        return result;
    }

    private void Accumulate(ReadOnlySpan<float> current)
    {
        current.CopyTo(_ring[_next]);
        _next = (_next + 1) % LongAverage;
        _count = Math.Min(_count + 1, LongAverage);

        // Summing afresh each time costs little and leaves no residue of loud events that have passed.
        Array.Clear(_mean);
        for (var f = 0; f < _count; f++) VectorMath.AddScaled(_ring[f], 1f / _count, _mean);
        var recentCount = Math.Min(_count, ShortAverage);
        Array.Clear(_recent);
        for (var f = 1; f <= recentCount; f++)
            VectorMath.AddScaled(_ring[(_next - f + LongAverage) % LongAverage], 1f / recentCount, _recent);
    }

    private void CollectCandidates(ReadOnlySpan<float> current)
    {
        _candidates.Clear();
        var immediate = (float)NoiseFloorEstimator.ExceedanceRatio(1, FalseAlarmSigmas);
        for (var k = _firstBin; k <= _lastBin; k++)
            if (current[k] >= immediate * (1 + _floorError[k]) * _currentFloor[k] && current[k] >= MinPower &&
                IsLocalMaximum(current, k))
                _candidates.Add(new Candidate(k, current[k], _currentFloor[k], true));

        // With few spectra averaged the threshold is higher, so start-up does not produce false tones.
        var averaged = (float)Math.Max(MinRatio,
            NoiseFloorEstimator.ExceedanceRatio(_independent[_count], FalseAlarmSigmas));
        var errorScale = (float)(1 / Math.Sqrt(_independent[_count]));
        for (var k = _firstBin; k <= _lastBin; k++)
        {
            if (_mean[k] < averaged * (1 + errorScale * _floorError[k]) * _meanFloor[k] || _mean[k] < MinPower ||
                !IsLocalMaximum(_mean, k)) continue;

            // The tone must still be there: look for it around the same place in the recent spectra.
            var peak = k;
            for (var i = Math.Max(_firstBin, k - 2); i <= Math.Min(_lastBin, k + 2); i++)
                if (_recent[i] > _recent[peak]) peak = i;
            var now = MathF.Max(current[peak], MathF.Max(current[peak - 1], current[peak + 1]));
            if (_recent[peak] < 0.1f * _mean[k] || now < 0.1f * _recent[peak] || !IsLocalMaximum(_recent, peak)) continue;
            var floor = _floorEstimator.EstimateAt(_recent, _independent[Math.Min(_count, ShortAverage)], peak);
            if (_recent[peak] < 2 * floor) continue;
            _candidates.Add(new Candidate(peak, _recent[peak], floor, false));
        }

        // Immediate detections first, stronger ones first: they claim their bins before weaker neighbours.
        _candidates.Sort(static (a, b) =>
            a.Immediate != b.Immediate ? b.Immediate.CompareTo(a.Immediate) : b.Power.CompareTo(a.Power));
    }

    private void ClaimBands(ReadOnlySpan<float> current)
    {
        _tones.Clear();
        Array.Clear(_claimed);
        foreach (var candidate in _candidates)
        {
            var peak = candidate.Bin;
            if (_claimed[peak]) continue;
            var spectrum = candidate.Immediate ? current : _recent;
            if (IsLeakageOfAnUnsteadyTone(spectrum, peak)) continue;

            // Everything connected to the peak within 6 dB belongs to it: a drifting tone is wider than the main lobe.
            var limit = Math.Max(spectrum[peak] / 4, 4 * candidate.Floor);
            int low = peak, high = peak;
            while (low > 1 && !_claimed[low - 1] && spectrum[low - 1] > limit) low--;
            while (high < _bins - 2 && !_claimed[high + 1] && spectrum[high + 1] > limit) high++;
            var maxWidth = Math.Max(2 * _mainLobe + 1,
                MaxWidthOfCriticalBand * CriticalBand.WidthHz(peak * _binHz) / _binHz);
            var tooWide = high - low + 1 > maxWidth;

            low = Math.Min(low, peak - _mainLobe);
            high = Math.Max(high, peak + _mainLobe);
            double power = 0;
            for (var k = low; k <= high; k++)
            {
                if (_claimed[k]) continue;
                power += spectrum[k] - candidate.Floor;
                if (!tooWide) _claimed[k] = true;
            }

            power /= _noiseBandwidth;
            if (tooWide || power <= 0) continue;
            _tones.Add(new Tone
            {
                Peak = peak,
                Floor = candidate.Floor,
                Immediate = candidate.Immediate,
                Hz = (peak + Offset(spectrum, peak)) * _binHz,
                Power = power,
            });
        }
    }

    /// <summary>
    /// A tone that starts, stops or jumps inside the window has slowly decaying side lobes (about 1/d in amplitude)
    /// whose ripples look like further tones. A steady tone has practically none at four or more bins from the peak,
    /// which is how the two are told apart.
    /// </summary>
    private bool IsLeakageOfAnUnsteadyTone(ReadOnlySpan<float> spectrum, int bin)
    {
        const float steadySkirt = 6.3e-4f; // -32 dB at 4 to 7 bins; a steady sine is below -41 dB with a Hann window
        var near = _mainLobe + 2;
        foreach (var tone in _tones)
        {
            if (spectrum[tone.Peak] <= spectrum[bin]) continue;
            var left = Skirt(spectrum, tone.Peak - near - 3);
            var right = Skirt(spectrum, tone.Peak + near);
            var skirt = Math.Min(left, right);
            if (skirt < steadySkirt * spectrum[tone.Peak]) continue;
            var distance = Math.Max(1, Math.Abs(bin - tone.Peak));
            var scale = (near + 1.5f) / distance;
            if (spectrum[bin] < 10 * skirt * scale * scale) return true;
        }

        return false;
    }

    private float Skirt(ReadOnlySpan<float> spectrum, int start)
    {
        if (start < 1 || start + 4 > _bins) return float.PositiveInfinity;
        return (spectrum[start] + spectrum[start + 1] + spectrum[start + 2] + spectrum[start + 3]) / 4;
    }

    /// <summary>
    /// Tone-to-noise ratio per ECMA-418-1: the noise is the mean density of the bins in the critical band that belong
    /// to no tone, scaled to the full band width. A weaker tone close to a stronger one is added to it.
    /// </summary>
    private void ComputeProminence(ReadOnlySpan<float> current)
    {
        for (var k = 0; k < _bins; k++)
        {
            var free = !_claimed[k];
            _free[k + 1] = _free[k] + (free ? 1 : 0);
            _currentNoise[k + 1] = _currentNoise[k] + (free ? current[k] : 0);
            _recentNoise[k + 1] = _recentNoise[k] + (free ? _recent[k] : 0);
        }

        for (var t = 0; t < _tones.Count; t++)
        {
            var tone = _tones[t];
            var (lowHz, highHz) = CriticalBand.Edges(tone.Hz);
            var low = Math.Clamp((int)Math.Ceiling(lowHz / _binHz), _firstBin, _bins - 1);
            var high = Math.Clamp((int)Math.Floor(highHz / _binHz) + 1, low + 1, _bins);
            var prefix = tone.Immediate ? _currentNoise : _recentNoise;
            var free = _free[high] - _free[low];
            var density = free > 0 ? (prefix[high] - prefix[low]) / free : tone.Floor;
            var noise = density * (highHz - lowHz) / _binHz / _noiseBandwidth;

            var combined = tone.Power;
            var proximity = CriticalBand.ProximityHz(tone.Hz);
            for (var o = 0; o < _tones.Count; o++)
            {
                var other = _tones[o];
                if (o == t || other.Power > tone.Power || other.Hz < lowHz || other.Hz > highHz) continue;
                if (Math.Abs(other.Hz - tone.Hz) < proximity) combined += other.Power;
            }

            tone.Prominence = 10 * Math.Log10(combined / Math.Max(noise, 1e-16));
            _tones[t] = tone;
        }
    }

    /// <summary>Distance of the true maximum from the peak bin, in bins.</summary>
    private double Offset(ReadOnlySpan<float> power, int peak)
    {
        double left = power[peak - 1], centre = power[peak], right = power[peak + 1];
        if (_window == WindowKind.Hann)
        {
            // Two-bin amplitude ratio, exact for a sine in a Hann window (Grandke 1983).
            var side = right >= left ? 1 : -1;
            var ratio = Math.Sqrt(Math.Max(left, right) / centre);
            return side * Math.Clamp((2 * ratio - 1) / (ratio + 1), 0, 0.5);
        }

        // Parabola through the dB values.
        const double tiny = 1e-30;
        var a = Math.Log(left + tiny);
        var b = Math.Log(centre + tiny);
        var c = Math.Log(right + tiny);
        var curvature = a - 2 * b + c;
        return curvature < 0 ? Math.Clamp(0.5 * (a - c) / curvature, -0.5, 0.5) : 0;
    }

    private static bool IsLocalMaximum(ReadOnlySpan<float> power, int k) =>
        power[k] > power[k - 1] && power[k] >= power[k + 1];

    /// <summary>
    /// Equivalent number of independent periodograms in the mean of n overlapping ones (Welch): the correlation of two
    /// periodograms is the squared normalised autocorrelation of the window at their distance.
    /// </summary>
    private static double[] IndependentAverages(SpectralWindow window, int hop)
    {
        var w = window.Coefficients;
        var correlation = new double[LongAverage];
        for (var m = 1; m < LongAverage && m * hop < w.Length; m++)
        {
            double sum = 0;
            for (var i = m * hop; i < w.Length; i++) sum += (double)w[i] * w[i - m * hop];
            correlation[m] = Math.Pow(sum / window.SumOfSquares, 2);
        }

        var result = new double[LongAverage + 1];
        for (var n = 1; n <= LongAverage; n++)
        {
            var variance = 1.0;
            for (var m = 1; m < n; m++) variance += 2 * (1 - m / (double)n) * correlation[m];
            result[n] = n / variance;
        }

        return result;
    }
}
