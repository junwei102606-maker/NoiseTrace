using NoiseTrace.Core;
using NoiseTrace.Core.Audio;
using NoiseTrace.Dsp;
using NoiseTrace.Engine;

namespace NoiseTrace.Verification.Engine;

/// <summary>Everything that is measured on the sound of one opening of the microphone. Fed by the analysis thread, read from any thread.</summary>
internal sealed class SoundCollector(IClock clock) : IAudioConsumer
{
    private const double LevelSeconds = 0.1;

    private readonly Lock _gate = new();
    private readonly InputHealthMonitor _health = new(double.PositiveInfinity);
    private readonly JumpCounter _jumps = new();
    private readonly List<(double Time, float Db)> _levels = [];
    private double _sum;
    private int _summed;
    private double _delaySum, _maxDelay, _maxDelayAt = double.NaN;

    public BlockTimeline Timeline { get; } = new();
    /// <summary>Clock time at which the first sound arrived; NaN before.</summary>
    public double FirstArrival { get; private set; } = double.NaN;

    public void Process(in AudioBlock block)
    {
        var now = clock.Now;
        lock (_gate)
        {
            if (double.IsNaN(FirstArrival)) FirstArrival = now;
            Timeline.Add(block.Timestamp, block.SampleRate, block.Count, block.Flags);
            var delay = now - (block.Timestamp + block.Duration);
            _delaySum += delay;
            if (delay > _maxDelay || double.IsNaN(_maxDelayAt)) (_maxDelay, _maxDelayAt) = (delay, now);
            _health.Process(block);
            var samples = block.Samples.Span;
            _jumps.Process(samples, block.Flags.HasFlag(AudioBlockFlags.Discontinuity));
            var needed = (int)(block.SampleRate * LevelSeconds);
            for (var i = 0; i < samples.Length; i++)
            {
                _sum += (double)samples[i] * samples[i];
                if (++_summed < needed) continue;
                _levels.Add((block.Timestamp + i / (double)block.SampleRate, Db.FromPower(2 * _sum / _summed))); // a full-scale sine is 0 dBFS, as everywhere
                (_sum, _summed) = (0, 0);
            }
        }
    }

    public T Read<T>(Func<SoundCollector, T> read)
    {
        lock (_gate) return read(this);
    }

    public InputHealthReport Health { get { lock (_gate) return _health.Evaluate(); } }

    /// <summary>Sudden steps between two samples with calm sound on both sides, as they appear where samples are missing unannounced.</summary>
    public long Jumps { get { lock (_gate) return _jumps.Count; } }

    /// <summary>Mean time from the end of a block until it reached the analysis, seconds.</summary>
    public double MeanDelay { get { lock (_gate) return Timeline.Blocks > 0 ? _delaySum / Timeline.Blocks : double.NaN; } }
    public double MaxDelay { get { lock (_gate) return Timeline.Blocks > 0 ? _maxDelay : double.NaN; } }

    /// <summary>Level that is exceeded for the given share of the time, dBFS.</summary>
    public double Level(double quantile, double start = double.NegativeInfinity, double end = double.PositiveInfinity)
    {
        lock (_gate) return Numbers.Quantile(_levels.Where(l => l.Time >= start && l.Time <= end).Select(l => (double)l.Db), quantile);
    }
}

/// <summary>How well the time stamps of sound blocks follow the number of samples.</summary>
/// <param name="Ppm">How much faster the clock of the microphone runs than the clock of the PC, parts per million.</param>
/// <param name="Uncertainty">95 % range of <paramref name="Ppm"/> either way.</param>
/// <param name="Seconds">Time it is based on.</param>
internal sealed record ClockFit(double Ppm, double Uncertainty, double Seconds);

/// <summary>
/// The time line of a stream: lost sound, interruptions, scatter of the time stamps, and the speed of the microphone's clock. Needs a constant
/// amount of memory per second, so that it does not disturb the measurement of memory in a long recording.
/// </summary>
internal sealed class BlockTimeline
{
    private const double BinSeconds = 1;
    private const int MaxGaps = 500;
    /// <summary>
    /// A jump of the time stamps without any notice from Windows counts as a gap from here on. Time stamps of an ordinary driver scatter by a
    /// few milliseconds; estimated ones by the length of the device buffer, some 40 ms.
    /// </summary>
    private const double SilentGapSeconds = 0.1;

    private readonly List<(int Stretch, double X, double R)> _bins = [];
    private double _start, _expected = double.NaN, _last = double.NaN;
    private long _samplesInStretch;
    private double _binX, _binR;
    private int _binCount;
    private double _binStart;
    private int _stretch;
    // Sums for a straight line through (time by samples, deviation of the stamp) within the current stretch, and those of the finished ones.
    private double _n, _mx, _my, _sxx, _sxy, _syy;
    private double _allN, _allXx, _allXy, _allYy;

    public int SampleRate { get; private set; }
    public bool RateChanged { get; private set; }
    public long Blocks { get; private set; }
    public long Samples { get; private set; }
    /// <summary>Clock time of the first sample and of the end of the last block.</summary>
    public double Start { get; private set; } = double.NaN;
    public double End { get; private set; } = double.NaN;
    public int Interruptions { get; private set; }
    public double LostSeconds { get; private set; }
    public double LongestGap { get; private set; }
    /// <summary>Blocks that begin before the one before them.</summary>
    public int Backwards { get; private set; }
    /// <summary>Blocks whose time Windows did not supply.</summary>
    public long Estimated { get; private set; }
    public List<(double Time, double Seconds)> Gaps { get; } = [];

    public double Seconds => End - Start;
    public double LostShare => Seconds > 0 ? LostSeconds / Seconds : 0;

    public void Add(double timestamp, int sampleRate, int count, AudioBlockFlags flags)
    {
        if (count <= 0 || sampleRate <= 0) return;
        if (Blocks == 0)
        {
            SampleRate = sampleRate;
            Start = timestamp;
            Begin(timestamp);
        }
        else
        {
            if (sampleRate != SampleRate) RateChanged = true;
            if (timestamp <= _last) Backwards++;
            var gap = timestamp - _expected;
            if (flags.HasFlag(AudioBlockFlags.Discontinuity) || gap > SilentGapSeconds)
            {
                Interruptions++;
                if (gap > 0)
                {
                    LostSeconds += gap;
                    LongestGap = Math.Max(LongestGap, gap);
                    if (Gaps.Count < MaxGaps) Gaps.Add((timestamp, gap));
                }
                Finish();
                Begin(timestamp);
            }
        }
        if (flags.HasFlag(AudioBlockFlags.TimestampEstimated)) Estimated++;
        Blocks++;
        Samples += count;
        if (sampleRate == SampleRate) Follow(timestamp);
        _samplesInStretch += count;
        _last = timestamp;
        _expected = End = timestamp + count / (double)sampleRate;
    }

    private void Begin(double timestamp)
    {
        _start = timestamp;
        _samplesInStretch = 0;
        _stretch++;
        (_binX, _binR, _binCount, _binStart) = (0, 0, 0, 0);
        (_n, _mx, _my, _sxx, _sxy, _syy) = (0, 0, 0, 0, 0, 0);
    }

    private void Follow(double timestamp)
    {
        var x = _samplesInStretch / (double)SampleRate;
        var r = timestamp - _start - x;
        if (x - _binStart >= BinSeconds && _binCount > 0)
        {
            _bins.Add((_stretch, _binX / _binCount, _binR / _binCount));
            (_binX, _binR, _binCount, _binStart) = (0, 0, 0, x);
        }
        _binX += x;
        _binR += r;
        _binCount++;

        _n++;
        var dx = x - _mx;
        var dy = r - _my;
        _mx += dx / _n;
        _my += dy / _n;
        _sxx += dx * (x - _mx);
        _sxy += dx * (r - _my);
        _syy += dy * (r - _my);
    }

    private void Finish()
    {
        _allN += Math.Max(0, _n - 1);
        _allXx += _sxx;
        _allXy += _sxy;
        _allYy += _syy;
        (_n, _sxx, _sxy, _syy) = (0, 0, 0, 0);
    }

    /// <summary>Scatter of the time stamps around a straight line, milliseconds. A constant difference of the two clocks is not part of it.</summary>
    public double JitterMs
    {
        get
        {
            double n = _allN + Math.Max(0, _n - 1), xx = _allXx + _sxx, xy = _allXy + _sxy, yy = _allYy + _syy;
            return n < 3 || xx <= 0 ? double.NaN : 1000 * Math.Sqrt(Math.Max(0, yy - xy * xy / xx) / (n - 1));
        }
    }

    /// <summary>
    /// Speed of the microphone's clock against the one of the PC: a straight line through the mean deviation of every second, with one slope for
    /// all stretches between interruptions. Neighbouring deviations resemble each other, so the uncertainty is widened by their correlation;
    /// taking every block for independent would promise ten times too much. Null when there is less than <paramref name="minimumSeconds"/>.
    /// </summary>
    public ClockFit? FitClock(double minimumSeconds = 10)
    {
        var groups = _bins.GroupBy(b => b.Stretch).Where(g => g.Count() >= 3).Select(g => g.ToArray()).ToArray();
        var count = groups.Sum(g => g.Length);
        if (count * BinSeconds < minimumSeconds) return null;
        double sxx = 0, sxy = 0;
        foreach (var g in groups)
        {
            double mx = g.Average(b => b.X), mr = g.Average(b => b.R);
            foreach (var b in g)
            {
                sxx += (b.X - mx) * (b.X - mx);
                sxy += (b.X - mx) * (b.R - mr);
            }
        }
        if (sxx <= 0) return null;
        var slope = sxy / sxx;
        double ss = 0, lagged = 0;
        foreach (var g in groups)
        {
            double mx = g.Average(b => b.X), mr = g.Average(b => b.R), previous = 0;
            for (var i = 0; i < g.Length; i++)
            {
                var e = g[i].R - mr - slope * (g[i].X - mx);
                ss += e * e;
                if (i > 0) lagged += e * previous;
                previous = e;
            }
        }
        var free = Math.Max(1, count - groups.Length - 1);
        var rho = ss > 0 ? Math.Clamp(lagged / ss, 0, 0.95) : 0;
        var error = Math.Sqrt(ss / free / sxx * (1 + rho) / (1 - rho));
        // Time stamps come in steps of 100 ns, so nothing is known better than that over the whole time.
        var floor = 1e-7 / (count * BinSeconds);
        var t = free < 10 ? 2.6 : 2.0; // Student's factor for 95 %
        return new ClockFit((1 / (1 + slope) - 1) * 1e6, Math.Max(floor, t * error) * 1e6, count * BinSeconds);
    }
}

/// <summary>
/// Finds single steps between two neighbouring samples that are far larger than the changes around them. A microphone cannot make them: its
/// converter filters everything above half the sample rate, so real clicks always spread over several samples. They appear where samples were left out.
/// </summary>
internal sealed class JumpCounter
{
    /// <summary>
    /// Ten times the mean change is 8 standard deviations for noise: less than once in a year of listening by chance. The neighbours must be
    /// calm, which a real click is not.
    /// </summary>
    private const float Factor = 10, Calm = 4;
    /// <summary>About -74 dBFS: below that, steps of a 16-bit converter look like jumps.</summary>
    private const float Smallest = 2e-4f;

    private float _a, _b, _c; // the last three samples
    private int _have;

    public long Count { get; private set; }

    public void Process(ReadOnlySpan<float> samples, bool interrupted)
    {
        if (interrupted) _have = 0;
        if (samples.Length < 32) return;
        var sum = 0f;
        for (var i = 1; i < samples.Length; i++) sum += MathF.Abs(samples[i] - samples[i - 1]);
        var mean = sum / (samples.Length - 1);
        var limit = Math.Max(Smallest, Factor * mean);
        var calm = Calm * mean + Smallest / 4;
        foreach (var x in samples)
        {
            // a, b, c, x: the step in question is b to c.
            if (_have >= 3 && MathF.Abs(_c - _b) > limit && MathF.Abs(_b - _a) < calm && MathF.Abs(x - _c) < calm) Count++;
            (_a, _b, _c) = (_b, _c, x);
            if (_have < 3) _have++;
        }
    }
}
