using System.Globalization;
using NoiseTrace.Core;
using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Localization;
using NoiseTrace.Core.Signal;
using NoiseTrace.Dsp.Internal;

namespace NoiseTrace.Dsp;

/// <summary>
/// Watches the input for problems that spoil the analysis: no or very little signal, clipping, DC offset, limited
/// bandwidth, automatic gain control and noise suppression. Each check states its outcome, the number behind it and a
/// confidence, and says "not assessable" when the signal so far does not allow a statement.
/// <para>Live use: read <see cref="Latest"/>, refreshed once per second and based on the last
/// <see cref="WindowSeconds"/>. Offline use: construct with an infinite window, feed the whole recording and call
/// <see cref="Evaluate"/>.</para>
/// <para>Threading: <see cref="Process(in AudioBlock)"/> and <see cref="Evaluate"/> belong to one thread;
/// <see cref="Latest"/> and <see cref="Reset"/> may be used from any thread.</para>
/// </summary>
public sealed class InputHealthMonitor
{
    /// <summary>Offset from which the DC check reports a problem, relative to full scale.</summary>
    public const double DcLimit = 0.01;

    private const int MinBandwidthSeconds = 2;
    private const double MinCliffDb = 15;
    private const double NaturalHoles = 0.002;     // share of isolated holes in untouched noise
    private const double GateSuspicion = 0.001;    // untouched noise, speech, sweeps and gated whine stay below 0.0004
    private const double GateLimit = 0.002;
    private const double StartFadeLimitDb = 8;

    private readonly int _segmentLimit; // 0 = keep everything in one segment
    private readonly Queue<Segment> _history = new();
    private InputHealthReport _latest;
    private int _resetRequested;

    private int _sampleRate;
    private PowerSpectrum _spectrum = null!;
    private SampleHistory _samples = null!;
    private ClipDetector _clip = null!;
    private GainRegulationDetector _gain = null!;
    private SpectralGateDetector _gate = null!;
    private float[] _window = [];
    private float[] _power = [];
    private float[] _db = [];
    private float[] _second = [];   // spectrum sum of the current second
    private int _secondFrames;
    private Segment _segment = null!;
    private long _nextFrame;
    private int _hop;
    private long _segmentSamples;
    private float _previous;
    private long _constantRun;
    private double _time = double.NaN;

    /// <summary>Additive statistics of about one second of audio.</summary>
    private sealed class Segment(int bins)
    {
        public long Samples, Clipped, HardClipped;
        public double Sum;
        public float Peak;
        public long LongestConstantRun;
        public readonly int[] LevelHistogram = new int[161];   // 1 dB steps from -160 dBFS
        public readonly float[] QuietestSpectrum = new float[bins]; // lowest one-second mean power per bin
        public int Seconds;
        public long Frames;
        public int Steps, Recoveries, Overshoots;
        public double ResponseDb;
        public long Cells, Islands, Holes;

        public void Add(Segment other)
        {
            Samples += other.Samples;
            Clipped += other.Clipped;
            HardClipped += other.HardClipped;
            Sum += other.Sum;
            Peak = MathF.Max(Peak, other.Peak);
            LongestConstantRun = Math.Max(LongestConstantRun, other.LongestConstantRun);
            for (var i = 0; i < LevelHistogram.Length; i++) LevelHistogram[i] += other.LevelHistogram[i];
            if (other.Seconds > 0) AddSecond(other.QuietestSpectrum, other.Seconds);
            Frames += other.Frames;
            Steps += other.Steps;
            Recoveries += other.Recoveries;
            Overshoots += other.Overshoots;
            ResponseDb += other.ResponseDb;
            Cells += other.Cells;
            Islands += other.Islands;
            Holes += other.Holes;
        }

        public void AddSecond(ReadOnlySpan<float> spectrum, int seconds)
        {
            for (var i = 0; i < QuietestSpectrum.Length; i++)
                QuietestSpectrum[i] = Seconds == 0 ? spectrum[i] : MathF.Min(QuietestSpectrum[i], spectrum[i]);
            Seconds += seconds;
        }
    }

    /// <summary>Creates a monitor.</summary>
    /// <param name="windowSeconds">
    /// Length of the sliding window (5 to 600 s), or <see cref="double.PositiveInfinity"/> to judge everything since the
    /// start.
    /// </param>
    public InputHealthMonitor(double windowSeconds = 60)
    {
        if (!(windowSeconds is >= 5 and <= 600) && !double.IsPositiveInfinity(windowSeconds))
            throw new ArgumentOutOfRangeException(nameof(windowSeconds), windowSeconds, "Expected 5 to 600 s or infinity.");
        WindowSeconds = windowSeconds;
        _segmentLimit = double.IsPositiveInfinity(windowSeconds) ? 0 : (int)Math.Ceiling(windowSeconds);
        _latest = EmptyReport();
    }

    /// <summary>Length of the sliding window in seconds.</summary>
    public double WindowSeconds { get; }

    /// <summary>The most recent report; never null.</summary>
    public InputHealthReport Latest => Volatile.Read(ref _latest);

    /// <summary>Starts over, for example after switching the device. Takes effect with the next block.</summary>
    public void Reset()
    {
        Volatile.Write(ref _resetRequested, 1);
        Volatile.Write(ref _latest, EmptyReport());
    }

    /// <summary>Feeds one block of audio.</summary>
    public void Process(in AudioBlock block) =>
        Process(block.Samples.Span, block.SampleRate, block.Timestamp, block.Flags);

    /// <summary>Feeds audio samples; <paramref name="timestamp"/> is the clock time of the first one.</summary>
    public void Process(ReadOnlySpan<float> samples, int sampleRate, double timestamp,
        AudioBlockFlags flags = AudioBlockFlags.None)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(sampleRate, 8000);
        if (Interlocked.Exchange(ref _resetRequested, 0) != 0 || sampleRate != _sampleRate) Configure(sampleRate);
        if ((flags & AudioBlockFlags.Discontinuity) != 0) Break();
        foreach (var run in new UsableRuns(samples))
        {
            if (run.AfterGap || _openGap) Break();
            _openGap = false;
            _time = timestamp + (run.Offset + run.Length) / (double)sampleRate;
            Append(samples.Slice(run.Offset, run.Length));
        }
        _openGap |= UsableRuns.EndsInGap(samples);
    }

    private bool _openGap;

    /// <summary>Evaluates everything received so far, publishes it as <see cref="Latest"/> and returns it.</summary>
    public InputHealthReport Evaluate()
    {
        if (_sampleRate == 0 || Volatile.Read(ref _resetRequested) != 0) return Latest;
        CollectDetectorCounts();
        var total = new Segment(_power.Length);
        foreach (var segment in _history) total.Add(segment);
        total.Add(_segment);
        total.LongestConstantRun = Math.Max(total.LongestConstantRun, _constantRun);
        var report = total.Samples == 0 ? EmptyReport() : Judge(total);
        Volatile.Write(ref _latest, report);
        if (Volatile.Read(ref _resetRequested) != 0) Volatile.Write(ref _latest, EmptyReport()); // reset meanwhile
        return report;
    }

    private void Configure(int sampleRate)
    {
        _sampleRate = sampleRate;
        var size = 256;
        while (size < sampleRate * 0.0185) size <<= 1; // 1024 at 44.1 and 48 kHz, about 21 ms
        _hop = size / 2;
        _spectrum = new PowerSpectrum(size, WindowKind.Hann);
        var binHz = sampleRate / (double)size;
        var frameSeconds = _hop / (double)sampleRate;
        _samples = new SampleHistory(size);
        _window = new float[size];
        _power = new float[_spectrum.BinCount];
        _db = new float[_spectrum.BinCount];
        _second = new float[_spectrum.BinCount];
        _secondFrames = 0;
        _clip = new ClipDetector(sampleRate);
        _gain = new GainRegulationDetector(_power.Length, binHz, _spectrum.NoiseBandwidthBins, frameSeconds);
        _gate = new SpectralGateDetector(_power.Length, binHz, frameSeconds);
        _history.Clear();
        _segment = new Segment(_power.Length);
        _segmentSamples = 0;
        _nextFrame = size;
        _previous = float.NaN;
        _constantRun = 0;
    }

    private void Break()
    {
        _nextFrame = _samples.End + _spectrum.FftSize;
        _clip.BreakRun();
        _gain.Break();
        _gate.Break();
    }

    private void Append(ReadOnlySpan<float> samples)
    {
        while (!samples.IsEmpty)
        {
            var take = (int)Math.Min(Math.Min(samples.Length, _sampleRate - _segmentSamples), _nextFrame - _samples.End);
            var part = samples[..Math.Min(take, _samples.Capacity)];
            MeasureSamples(part);
            _samples.Write(part);
            samples = samples[part.Length..];
            if (_samples.End == _nextFrame) MeasureFrame();
            if (_segmentSamples >= _sampleRate) CloseSegment();
        }
    }

    private void MeasureSamples(ReadOnlySpan<float> samples)
    {
        var sum = 0.0;
        var peak = _segment.Peak;
        foreach (var x in samples)
        {
            sum += x;
            peak = MathF.Max(peak, MathF.Abs(x));
            if (x == _previous)
            {
                _constantRun++;
            }
            else
            {
                _segment.LongestConstantRun = Math.Max(_segment.LongestConstantRun, _constantRun);
                _constantRun = 0;
            }

            _previous = x;
        }

        var hard = _clip.HardClippedSamples;
        _segment.Clipped += _clip.Process(samples);
        _segment.HardClipped += _clip.HardClippedSamples - hard;
        _segment.Sum += sum;
        _segment.Peak = peak;
        _segment.Samples += samples.Length;
        _segmentSamples += samples.Length;
    }

    private void MeasureFrame()
    {
        _nextFrame += _hop;
        _samples.Read(_samples.End - _window.Length, _window);
        double mean = 0, square = 0;
        foreach (var x in _window)
        {
            mean += x;
            square += (double)x * x;
        }

        mean /= _window.Length;
        var rms = Db.FromPower(2 * (square / _window.Length - mean * mean));
        _segment.LevelHistogram[Math.Clamp((int)(rms - Db.Floor), 0, 160)]++;

        _spectrum.Compute(_window, _power);
        VectorMath.AddScaled(_power, 1, _second);
        _secondFrames++;
        _segment.Frames++;
        PowerSpectrum.ToDb(_power, _db);
        _gain.Add(_power);
        _gate.Add(_db);
    }

    private void CollectDetectorCounts()
    {
        _gain.TakeCounts(out var steps, out var recoveries, out var overshoots, out var response);
        _segment.Steps += steps;
        _segment.Recoveries += recoveries;
        _segment.Overshoots += overshoots;
        _segment.ResponseDb += response;
        _gate.TakeCounts(out var cells, out var islands, out var holes);
        _segment.Cells += cells;
        _segment.Islands += islands;
        _segment.Holes += holes;
    }

    private void CloseSegment()
    {
        if (_secondFrames > 0)
        {
            for (var k = 0; k < _second.Length; k++) _second[k] /= _secondFrames;
            _segment.AddSecond(_second, 1);
            Array.Clear(_second);
            _secondFrames = 0;
        }

        Evaluate();
        _segmentSamples = 0;
        if (_segmentLimit == 0) return;
        _history.Enqueue(_segment);
        while (_history.Count >= _segmentLimit) _history.Dequeue();
        _segment = new Segment(_power.Length);
    }

    private InputHealthReport Judge(Segment s)
    {
        var checks = new InputHealthCheck[7];
        var constantSeconds = s.LongestConstantRun / (double)_sampleRate;
        var noSignal = constantSeconds >= 1;
        checks[(int)InputHealthIssue.NoSignal] = Check(InputHealthIssue.NoSignal,
            noSignal ? InputHealthState.Detected : InputHealthState.Ok, 1, constantSeconds, Number(constantSeconds, "0.0"));

        var level = MedianLevel(s.LevelHistogram);
        var silent = level <= Db.Floor + 1;
        checks[(int)InputHealthIssue.LevelTooLow] = s.Frames < 20
            ? Unknown(InputHealthIssue.LevelTooLow)
            : Check(InputHealthIssue.LevelTooLow,
                level < LevelMeter.LowLevelDb ? InputHealthState.Detected : InputHealthState.Ok, 1, level, Number(level, "0"));

        var share = s.Clipped / (double)s.Samples;
        checks[(int)InputHealthIssue.Clipping] = Check(InputHealthIssue.Clipping,
            s.Clipped >= 10 ? InputHealthState.Detected : s.Clipped > 0 ? InputHealthState.Suspected : InputHealthState.Ok,
            s.Clipped >= 10 && s.HardClipped == 0 ? 0.8 : s.Clipped is > 0 and < 10 ? 0.5 : 1,
            share, Number(share * 100, share >= 0.001 ? "0.0" : "0.0000"));

        var offset = s.Sum / s.Samples;
        checks[(int)InputHealthIssue.DcOffset] = s.Samples < _sampleRate / 2
            ? Unknown(InputHealthIssue.DcOffset)
            : Check(InputHealthIssue.DcOffset, Math.Abs(offset) >= DcLimit ? InputHealthState.Detected : InputHealthState.Ok,
                1, offset, Number(offset * 100, "0.0"));

        var (bandwidth, drop) = JudgeBandwidth(s, silent);
        checks[(int)InputHealthIssue.BandwidthLimited] = double.IsNaN(bandwidth)
            ? Unknown(InputHealthIssue.BandwidthLimited)
            : Check(InputHealthIssue.BandwidthLimited,
                double.IsNaN(drop) ? InputHealthState.Ok : drop >= 20 ? InputHealthState.Detected : InputHealthState.Suspected,
                double.IsNaN(drop) ? 0.8 : Math.Clamp((drop - 5) / 30, 0.4, 1), bandwidth,
                Number(bandwidth / 1000, "0.0"), Number(double.IsNaN(drop) ? 0 : drop, "0"));

        checks[(int)InputHealthIssue.AutomaticGain] = JudgeGain(s);
        checks[(int)InputHealthIssue.NoiseSuppression] = JudgeSuppression(s, silent);

        return new InputHealthReport
        {
            Time = _time,
            ObservedSeconds = s.Samples / (double)_sampleRate,
            Checks = checks,
            PeakDb = Db.FromAmplitude(s.Peak),
            EffectiveBandwidthHz = bandwidth,
            BandwidthDropDb = drop,
            LevelSteps = s.Steps,
            RegulatedSteps = s.Recoveries + s.Overshoots,
            StartFadeDb = _gain.StartFadeDb,
        };
    }

    private static InputHealthCheck JudgeGain(Segment s)
    {
        if (s.Steps == 0) return Unknown(InputHealthIssue.AutomaticGain);
        var regulated = s.Recoveries + s.Overshoots;
        var evidence = s.Recoveries + 0.5 * s.Overshoots; // an overshoot has more natural explanations than a recovery
        var share = regulated / (double)s.Steps;
        var response = regulated > 0 ? s.ResponseDb / regulated : 0;
        var confidence = Math.Min(0.95, 1 - Math.Pow(0.5, evidence)) * Math.Min(1, 1.25 * share);
        if (confidence >= 0.25)
            return Check(InputHealthIssue.AutomaticGain,
                confidence >= 0.7 ? InputHealthState.Detected : InputHealthState.Suspected, confidence, response,
                Number(response, "0.0"), Number(regulated, "0"), Number(s.Steps, "0"));
        return Check(InputHealthIssue.AutomaticGain, InputHealthState.Ok, Math.Min(0.9, 1 - Math.Pow(0.6, s.Steps - regulated)), response,
            Number(response, "0.0"), Number(regulated, "0"), Number(s.Steps, "0"));
    }

    private InputHealthCheck JudgeSuppression(Segment s, bool silent)
    {
        var fade = _gain.StartFadeDb;
        var faded = fade >= StartFadeLimitDb;
        if (silent || (s.Cells == 0 && !faded)) return Unknown(InputHealthIssue.NoiseSuppression);
        var share = s.Cells == 0 ? 0 : (s.Islands + Math.Max(0, s.Holes - NaturalHoles * s.Cells)) / s.Cells;
        var percent = Number(share * 100, "0.00");
        if (share >= GateSuspicion)
        {
            var confidence = Math.Min(0.95, 0.5 + 0.1 * (share - GateSuspicion) / GateSuspicion + (faded ? 0.2 : 0));
            return Check(InputHealthIssue.NoiseSuppression,
                share >= GateLimit ? InputHealthState.Detected : InputHealthState.Suspected, confidence, share, percent);
        }

        if (faded)
            return new InputHealthCheck(InputHealthIssue.NoiseSuppression, InputHealthState.Suspected, 0.5, share,
                new LocalizedText("dsp.health.noiseSuppression.fade", Number(fade, "0")));
        return Check(InputHealthIssue.NoiseSuppression, InputHealthState.Ok, 0.6, share, percent);
    }

    /// <summary>
    /// Finds a cliff in the spectrum of the quietest moments: a drop of at least 15 dB within about a quarter octave
    /// after which nothing comes back. Natural roll-off is far less steep, and using the quietest second of every bin
    /// keeps sources that are themselves band-limited (speech, sweeps) from being mistaken for a limit of the input.
    /// </summary>
    private (double Hz, double DropDb) JudgeBandwidth(Segment s, bool silent)
    {
        if (silent || s.Seconds < MinBandwidthSeconds) return (double.NaN, double.NaN);
        var bins = s.QuietestSpectrum.Length;
        var binHz = _sampleRate / 2.0 / (bins - 1);
        PowerSpectrum.ToDb(s.QuietestSpectrum, _db);

        var scratch = new float[bins];
        float Level(int from, int to, double quantile)
        {
            var values = scratch.AsSpan(0, to - from);
            _db.AsSpan(from, to - from).CopyTo(values);
            return OrderStatistics.Select(values, (int)(quantile * values.Length));
        }

        // Below a candidate edge the lower quartile counts, so a few harmonics on a low floor do not look like a full band.
        float Below(int k) => Level((int)(0.82 * k), Math.Max((int)(0.82 * k) + 1, (int)(0.97 * k)), 0.25);

        var last = (int)(0.98 * (bins - 1));
        var best = 0.0;
        var bestBin = 0;
        for (var k = (int)(1500 / binHz); k <= 0.92 * (bins - 1); k++)
        {
            var below = Below(k);
            var aboveStart = (int)Math.Ceiling(1.04 * k) + 1;
            var aboveEnd = Math.Min(last, Math.Max(aboveStart + 3, (int)(1.2 * k)));
            if (aboveEnd - aboveStart < 3) break;
            var drop = below - Level(aboveStart, aboveEnd, 0.5);
            if (drop <= best || below - Level(aboveStart, last, 0.5) < MinCliffDb) continue;
            best = drop;
            bestBin = k;
        }

        if (best < MinCliffDb) return ((bins - 1) * binHz, double.NaN);

        // The edge is where the level has clearly started to fall.
        var top = Below(bestBin);
        var edge = (int)(0.9 * bestBin);
        while (edge < 1.1 * bestBin && edge < last && _db[edge] > top - 10) edge++;
        return (edge * binHz, best);
    }

    private static float MedianLevel(int[] histogram)
    {
        long total = 0;
        foreach (var count in histogram) total += count;
        long seen = 0;
        for (var i = 0; i < histogram.Length; i++)
        {
            seen += histogram[i];
            if (2 * seen >= total && total > 0) return Db.Floor + i + (i > 0 ? 0.5f : 0);
        }

        return Db.Floor;
    }

    private static InputHealthReport EmptyReport() => new() { Checks = [.. Enum.GetValues<InputHealthIssue>().Select(Unknown)] };

    internal static string Key(InputHealthIssue issue) =>
        "dsp.health." + char.ToLowerInvariant(issue.ToString()[0]) + issue.ToString()[1..];

    private static InputHealthCheck Unknown(InputHealthIssue issue) =>
        new(issue, InputHealthState.NotAssessable, 0, double.NaN, new LocalizedText(Key(issue) + ".unknown"));

    private static InputHealthCheck Check(InputHealthIssue issue, InputHealthState state, double confidence, double value,
        params string[] numbers)
    {
        var suffix = state switch
        {
            InputHealthState.Ok => ".ok",
            InputHealthState.Suspected => ".suspected",
            _ => ".detected",
        };
        return new InputHealthCheck(issue, state, confidence, value, new LocalizedText(Key(issue) + suffix, [.. numbers]));
    }

    private static string Number(double value, string format)
    {
        var text = value.ToString(format, CultureInfo.InvariantCulture);
        return text.AsSpan().IndexOfAnyExcept("-0.") < 0 ? text.TrimStart('-') : text; // no "-0.0"
    }
}
