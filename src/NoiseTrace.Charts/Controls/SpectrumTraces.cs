using System.Numerics;

namespace NoiseTrace.Charts;

/// <summary>A labelled spectral peak.</summary>
internal struct SpectralPeak
{
    /// <summary>Interpolated frequency.</summary>
    public double Hz;

    /// <summary>Interpolated level, dBFS.</summary>
    public float LevelDb;

    /// <summary>Level above the mean level of the surrounding bins, dB.</summary>
    public float ProminenceDb;
}

/// <summary>Finds narrow peaks that stand out from their surroundings in a magnitude spectrum.</summary>
internal static class SpectralPeakFinder
{
    private const int Guard = 3;

    /// <summary>
    /// Lists local maxima between two frequencies that rise at least <paramref name="minProminenceDb"/> above the mean
    /// level of the neighbourhood (±12 % of the frequency, at least ±20 bins, without the three bins either side of the
    /// peak, which belong to the main lobe of the window). When there are more than fit, the strongest are kept.
    /// </summary>
    /// <param name="db">Level per bin in dBFS.</param>
    /// <param name="prefix">Scratch, at least one element longer than <paramref name="db"/>.</param>
    /// <param name="binHz">Bin spacing.</param>
    /// <param name="lowHz">Lowest frequency to report.</param>
    /// <param name="highHz">Highest frequency to report.</param>
    /// <param name="minProminenceDb">Required height above the surroundings.</param>
    /// <param name="found">Receives the peaks in ascending frequency.</param>
    /// <returns>Number of peaks written.</returns>
    public static int Find(ReadOnlySpan<float> db, Span<double> prefix, double binHz, double lowHz, double highHz,
        float minProminenceDb, Span<SpectralPeak> found)
    {
        var n = db.Length;
        if (n < 2 * Guard + 3 || found.IsEmpty || !(binHz > 0)) return 0;
        prefix[0] = 0;
        for (var i = 0; i < n; i++)
        {
            var v = db[i];
            prefix[i + 1] = prefix[i] + (float.IsFinite(v) ? Math.Max(v, -300f) : -300f);
        }

        var first = Math.Max(Guard, (int)Math.Ceiling(lowHz / binHz));
        var last = Math.Min(n - 1 - Guard, (int)Math.Floor(highHz / binHz));
        var count = 0;
        for (var i = first; i <= last; i++)
        {
            var v = db[i];
            if (!(v > db[i - 1]) || !(v >= db[i + 1]) || !(v > db[i - 2]) || !(v >= db[i + 2]) ||
                !(v > db[i - 3]) || !(v >= db[i + 3])) continue;

            var reach = Math.Max(20, (int)(i * 0.12));
            var lo = Math.Max(0, i - reach);
            var hi = Math.Min(n - 1, i + reach);
            var sum = prefix[i - Guard] - prefix[lo] + prefix[hi + 1] - prefix[i + Guard + 1];
            var bins = i - Guard - lo + (hi - i - Guard);
            if (bins <= 0) continue;
            var prominence = v - sum / bins;
            if (prominence < minProminenceDb) continue;

            var (hz, level) = Interpolate(db[i - 1], v, db[i + 1], i, binHz);
            var peak = new SpectralPeak { Hz = hz, LevelDb = level, ProminenceDb = (float)prominence };
            if (count < found.Length)
            {
                found[count++] = peak;
                continue;
            }

            // Full: replace the weakest entry, keeping the list in frequency order.
            var weakest = 0;
            for (var k = 1; k < count; k++)
                if (found[k].LevelDb < found[weakest].LevelDb) weakest = k;
            if (peak.LevelDb <= found[weakest].LevelDb) continue;
            found[(weakest + 1)..count].CopyTo(found[weakest..]);
            found[count - 1] = peak;
        }

        return count;
    }

    /// <summary>Vertex of the parabola through a bin and its two neighbours (in dB): frequency and level between the bins.</summary>
    public static (double Hz, float LevelDb) Interpolate(double below, double at, double above, int bin, double binHz)
    {
        var curvature = below - 2 * at + above;
        var offset = curvature < -1e-9 ? Math.Clamp(0.5 * (below - above) / curvature, -0.5, 0.5) : 0;
        return ((bin + offset) * binHz, (float)(at - 0.25 * (below - above) * offset));
    }
}

/// <summary>
/// The traces derived from the stream of live spectra: the latest spectrum, peak hold, long average and a short
/// average that feeds the peak labels. UI thread only; buffers are reused while the bin layout stays the same.
/// </summary>
internal sealed class SpectrumTraces
{
    private const float DecayDbPerSecond = 20f;
    private const double ShortAverageSeconds = 0.4;
    private const double LabelIntervalSeconds = 0.1;
    private const double LabelLingerSeconds = 0.7;
    private const double LabelTextSeconds = 0.25;
    private const float NewLabelProminenceDb = 11f;
    private const float KeepLabelProminenceDb = 7f;
    private const float KeepLabelBonusDb = 3f;
    private const int MaxLabels = 16;

    private readonly SpectralPeak[] _candidates = new SpectralPeak[48];
    private Label[] _labels = new Label[MaxLabels];
    private Label[] _nextLabels = new Label[MaxLabels];
    private float[] _live = [];
    private float[] _peak = [];
    private float[] _peakAge = [];
    private float[] _averagePower = [];
    private float[] _shortPower = [];
    private float[] _power = [];
    private float[] _averageDb = [];
    private float[] _shortDb = [];
    private double[] _prefix = [];
    private double _lastTime = double.NaN;
    private double _lastLabelTime = double.NaN;
    private bool _averageStale = true;

    public int BinCount { get; private set; }

    public double BinHz { get; private set; }

    public bool HasData { get; private set; }

    public int LabelCount { get; private set; }

    public ReadOnlySpan<float> Live => _live.AsSpan(0, BinCount);

    public ReadOnlySpan<float> PeakHold => _peak.AsSpan(0, BinCount);

    /// <summary>The long average in dBFS (converted from power on first use after a change).</summary>
    public ReadOnlySpan<float> Average
    {
        get
        {
            if (_averageStale)
            {
                ToDb(_averagePower.AsSpan(0, BinCount), _averageDb);
                _averageStale = false;
            }

            return _averageDb.AsSpan(0, BinCount);
        }
    }

    public ref readonly Label LabelAt(int index) => ref _labels[index];

    public void Clear()
    {
        HasData = false;
        BinCount = 0;
        LabelCount = 0;
        _lastTime = _lastLabelTime = double.NaN;
    }

    /// <summary>Restarts peak hold and averages from the next spectrum.</summary>
    public void ResetStatistics()
    {
        _peak.AsSpan().Fill(float.NegativeInfinity);
        _averagePower.AsSpan().Fill(float.NaN);
        _averageStale = true;
    }

    /// <summary>Takes in one spectrum.</summary>
    /// <param name="db">Level per bin, dBFS.</param>
    /// <param name="binHz">Bin spacing.</param>
    /// <param name="time">Source time in seconds.</param>
    /// <param name="holdSeconds">Peak-hold time; infinity keeps peaks until reset.</param>
    /// <param name="averageSeconds">Time constant of the long average.</param>
    public void Accept(ReadOnlySpan<float> db, double binHz, double time, double holdSeconds, double averageSeconds)
    {
        if (db.Length != BinCount || binHz != BinHz || !HasData) Restart(db.Length, binHz);
        var dt = double.IsNaN(_lastTime) ? 0 : Math.Max(0, time - _lastTime);
        _lastTime = time;
        HasData = true;
        db.CopyTo(_live);

        var step = (float)dt;
        var decay = DecayDbPerSecond * step;
        var hold = (float)holdSeconds;
        var peak = _peak.AsSpan(0, db.Length);
        var age = _peakAge.AsSpan(0, db.Length);
        for (var i = 0; i < db.Length; i++)
        {
            var v = db[i];
            if (v >= peak[i])
            {
                peak[i] = v;
                age[i] = 0;
                continue;
            }

            age[i] += step;
            if (age[i] > hold) peak[i] = float.IsNaN(v) ? peak[i] - decay : MathF.Max(v, peak[i] - decay);
        }

        ToPower(db, _power);
        Average1(_averagePower, db.Length, dt, averageSeconds);
        Average1(_shortPower, db.Length, dt, ShortAverageSeconds);
        _averageStale = true;
    }

    /// <summary>Refreshes the peak labels when it is time to (data time, about ten times per second).</summary>
    public void UpdateLabels(int wanted, double lowHz, double highHz)
    {
        wanted = Math.Clamp(wanted, 0, MaxLabels);
        if (wanted == 0 || !HasData)
        {
            LabelCount = 0;
            return;
        }

        if (_lastTime - _lastLabelTime < LabelIntervalSeconds && _lastTime >= _lastLabelTime && LabelCount <= wanted)
            return;
        _lastLabelTime = _lastTime;
        ToDb(_shortPower.AsSpan(0, BinCount), _shortDb);
        var found = SpectralPeakFinder.Find(_shortDb.AsSpan(0, BinCount), _prefix, BinHz, lowHz, highHz,
            KeepLabelProminenceDb, _candidates);

        // Carry existing labels over to the candidate that continues them; a label keeps its place for a moment when
        // its peak drops out, and gets a small bonus over newcomers, so labels neither flicker nor swap.
        var next = 0;
        Span<bool> used = stackalloc bool[_candidates.Length];
        used.Clear();
        for (var l = 0; l < LabelCount; l++)
        {
            ref var label = ref _labels[l];
            var tolerance = Math.Max(4 * BinHz, label.Peak.Hz * 0.04);
            var best = -1;
            for (var c = 0; c < found; c++)
            {
                if (used[c]) continue;
                var distance = Math.Abs(_candidates[c].Hz - label.Peak.Hz);
                if (distance <= tolerance && (best < 0 || distance < Math.Abs(_candidates[best].Hz - label.Peak.Hz)))
                    best = c;
            }

            if (best >= 0)
            {
                used[best] = true;
                label.Peak = OnLiveTrace(_candidates[best]);
                label.Score = label.Peak.LevelDb + KeepLabelBonusDb;
                label.LastSeen = _lastTime;
                if (_lastTime - label.TextTime >= LabelTextSeconds) label.SetText(_lastTime);
            }
            else if (_lastTime - label.LastSeen > LabelLingerSeconds || label.Peak.Hz < lowHz || label.Peak.Hz > highHz)
            {
                continue;
            }

            Insert(label, ref next, wanted);
        }

        for (var c = 0; c < found; c++)
        {
            if (used[c] || _candidates[c].ProminenceDb < NewLabelProminenceDb) continue;
            var label = new Label { Peak = OnLiveTrace(_candidates[c]), LastSeen = _lastTime };
            label.Score = label.Peak.LevelDb;
            label.SetText(_lastTime);
            Insert(label, ref next, wanted);
        }

        (_labels, _nextLabels) = (_nextLabels, _labels);
        LabelCount = next;
    }

    /// <summary>
    /// Moves a peak found in the short average to where it is in the latest spectrum, so a label always reads what the
    /// live trace shows, also for a tone that moves.
    /// </summary>
    private SpectralPeak OnLiveTrace(SpectralPeak peak)
    {
        var centre = (int)Math.Round(peak.Hz / BinHz);
        var reach = Math.Max(3, (int)(centre * 0.035));
        var best = -1;
        for (var i = Math.Max(1, centre - reach); i <= Math.Min(BinCount - 2, centre + reach); i++)
            if (float.IsFinite(_live[i]) && (best < 0 || _live[i] > _live[best])) best = i;
        if (best < 0) return peak;
        (peak.Hz, peak.LevelDb) = SpectralPeakFinder.Interpolate(_live[best - 1], _live[best], _live[best + 1], best, BinHz);
        return peak;
    }

    /// <summary>Keeps the strongest <paramref name="limit"/> labels; of two that are very close only the stronger one.</summary>
    private void Insert(in Label label, ref int count, int limit)
    {
        var spacing = Math.Max(4 * BinHz, label.Peak.Hz * 0.03);
        for (var i = count - 1; i >= 0; i--)
        {
            if (Math.Abs(_nextLabels[i].Peak.Hz - label.Peak.Hz) >= spacing) continue;
            if (_nextLabels[i].Score >= label.Score) return;
            _nextLabels.AsSpan(i + 1, count - i - 1).CopyTo(_nextLabels.AsSpan(i));
            count--;
        }

        var position = count;
        while (position > 0 && _nextLabels[position - 1].Score < label.Score) position--;
        if (position >= limit) return;
        var moved = Math.Min(count, limit - 1) - position;
        if (moved > 0) _nextLabels.AsSpan(position, moved).CopyTo(_nextLabels.AsSpan(position + 1));
        _nextLabels[position] = label;
        count = Math.Min(count + 1, limit);
    }

    private void Restart(int bins, double binHz)
    {
        if (_live.Length < bins)
        {
            _live = new float[bins];
            _peak = new float[bins];
            _peakAge = new float[bins];
            _averagePower = new float[bins];
            _shortPower = new float[bins];
            _power = new float[bins];
            _averageDb = new float[bins];
            _shortDb = new float[bins];
            _prefix = new double[bins + 1];
        }

        BinCount = bins;
        BinHz = binHz;
        LabelCount = 0;
        _lastTime = _lastLabelTime = double.NaN;
        _peakAge.AsSpan().Clear();
        _shortPower.AsSpan().Fill(float.NaN);
        ResetStatistics();
    }

    private void Average1(float[] average, int count, double dt, double timeConstant)
    {
        var alpha = timeConstant > 0 ? (float)(1 - Math.Exp(-dt / timeConstant)) : 1f;
        var power = _power.AsSpan(0, count);
        var target = average.AsSpan(0, count);
        var i = 0;
        var a = new Vector<float>(alpha);
        for (; i <= count - Vector<float>.Count; i += Vector<float>.Count)
        {
            var old = new Vector<float>(target[i..]);
            var value = new Vector<float>(power[i..]);
            var blended = old + a * (value - old);
            // NaN marks "nothing averaged yet" in the average and "not measured" in the input.
            blended = Vector.ConditionalSelect(Vector.Equals(old, old), blended, value);
            blended = Vector.ConditionalSelect(Vector.Equals(value, value), blended, old);
            blended.CopyTo(target[i..]);
        }

        for (; i < count; i++)
        {
            if (float.IsNaN(power[i])) continue;
            target[i] = float.IsNaN(target[i]) ? power[i] : target[i] + alpha * (power[i] - target[i]);
        }
    }

    internal static void ToPower(ReadOnlySpan<float> db, Span<float> power)
    {
        const float k = 0.23025850929940457f; // ln(10) / 10
        var factor = new Vector<float>(k);
        var i = 0;
        for (; i <= db.Length - Vector<float>.Count; i += Vector<float>.Count)
            Vector.Exp(new Vector<float>(db[i..]) * factor).CopyTo(power[i..]);
        for (; i < db.Length; i++) power[i] = MathF.Exp(db[i] * k);
    }

    internal static void ToDb(ReadOnlySpan<float> power, Span<float> db)
    {
        const float k = 4.3429448190325182f; // 10 / ln(10)
        var factor = new Vector<float>(k);
        var i = 0;
        for (; i <= power.Length - Vector<float>.Count; i += Vector<float>.Count)
            (Vector.Log(new Vector<float>(power[i..])) * factor).CopyTo(db[i..]);
        for (; i < power.Length; i++) db[i] = MathF.Log(power[i]) * k;
    }

    [System.Runtime.CompilerServices.InlineArray(40)]
    internal struct LabelChars
    {
        private char _first;
    }

    /// <summary>A peak label with its text, which is refreshed only a few times per second so it can be read.</summary>
    internal struct Label
    {
        public SpectralPeak Peak;
        public double LastSeen;
        public double TextTime;
        public float Score;
        private LabelChars _chars;
        private int _hertzLength;
        private int _totalLength;

        [System.Diagnostics.CodeAnalysis.UnscopedRef]
        public readonly ReadOnlySpan<char> HertzText => ((ReadOnlySpan<char>)_chars)[.._hertzLength];

        [System.Diagnostics.CodeAnalysis.UnscopedRef]
        public readonly ReadOnlySpan<char> LevelText => ((ReadOnlySpan<char>)_chars)[_hertzLength.._totalLength];

        public void SetText(double time)
        {
            TextTime = time;
            Span<char> buffer = _chars;
            ChartFormat.TryHertz(Peak.Hz, buffer, out _hertzLength, 4, trimZeros: false);
            ChartFormat.TryDecibels(Peak.LevelDb, buffer[_hertzLength..], out var n, 1, "dBFS");
            _totalLength = _hertzLength + n;
        }
    }
}
