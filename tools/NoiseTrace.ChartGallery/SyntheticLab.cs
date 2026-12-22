using NoiseTrace.Charts;
using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Signal;

namespace NoiseTrace.ChartGallery;

/// <summary>
/// Synthetic data for the gallery: an invented PC noise scene (hum, a fan tone that follows an invented fan speed, a
/// drifting whine that appears under load, clicks). Nothing here is a measurement. Deterministic for a given seed.
/// </summary>
internal sealed class SyntheticLab
{
    public const int SampleRate = 48000;
    public const int FftSize = 4096;
    public const int Hop = 1024;
    public const double BinHz = SampleRate / (double)FftSize;

    public const double HopSeconds = Hop / (double)SampleRate;

    private readonly Random _random = new(20251);
    private readonly float[] _spectrum = new float[FftSize / 2 + 1];
    private readonly double[] _power = new double[FftSize / 2 + 1];
    private readonly float[] _samples = new float[Hop];
    private double _fanPhase;
    private double _whinePhase;
    private double _humPhase;
    private double _click;
    private double _powerWatts = 40;
    private double _temperature = 45;
    private long _frame;
    private double _target = 100;

    public SpectrumStore Spectra { get; } = new(historyColumns: 4096);

    public SampleRingBuffer Samples { get; } = new(SampleRate, SampleRate * 12);

    public TimeSeriesBuffer Rms { get; } = new();

    public TimeSeriesBuffer Peak { get; } = new();

    /// <summary>Invented telemetry, one reading per second; the fan sensor drops out now and then.</summary>
    public TimeSeriesBuffer GpuLoad { get; } = new();

    public TimeSeriesBuffer GpuPower { get; } = new();

    public TimeSeriesBuffer GpuTemperature { get; } = new();

    public TimeSeriesBuffer GpuFan { get; } = new();

    public TimeSeriesBuffer CpuFan { get; } = new();

    public TimeSeriesBuffer HighBand { get; } = new();

    public LevelStore Level { get; } = new();

    public BandLevelStore BandLevels { get; } = new();

    public static IReadOnlyList<FrequencyBand> Bands { get; } = AnalysisConfig.ForSampleRate(SampleRate).Bands;

    public ReadOnlySpan<float> LatestSpectrum => _spectrum;

    public float[] LatestBands { get; } = new float[Bands.Count];

    /// <summary>Raised after every spectrum with the new time.</summary>
    public event Action<double>? Stepped;

    public double Time { get; private set; } = 100;

    /// <summary>Invented load: high for 9 s of every 20 s.</summary>
    public static double Load(double time) => time % 20 is > 6 and < 15 ? 1 : 0;

    /// <summary>Invented fan speed that follows the load with a lag, rpm.</summary>
    public static double FanRpm(double time)
    {
        var phase = time % 20;
        var warm = phase < 6 ? Math.Exp(-(phase + 5) / 4) : phase < 15 ? 1 - Math.Exp(-(phase - 6) / 3) : Math.Exp(-(phase - 15) / 4);
        return 1150 + 900 * warm;
    }

    /// <summary>Invented whine frequency.</summary>
    public static double WhineHz(double time) => 8400 + 260 * Math.Sin(time * 0.9) + 60 * Math.Sin(time * 4.1);

    /// <summary>Produces data until the given number of seconds has been added.</summary>
    public void Advance(double seconds)
    {
        _target += seconds;
        while (Time + HopSeconds <= _target + 1e-9) Step();
    }

    private void Step()
    {
        Time = 100 + ++_frame * (Hop / (double)SampleRate);
        var t = Time;
        var fanHz = FanRpm(t) / 60 * 7;
        var load = Load(t);
        for (var i = 0; i < _power.Length; i++)
        {
            var hz = Math.Max(i * BinHz, 8);
            var floorDb = -78 - 9.5 * Math.Log2(Math.Max(hz, 60) / 60) * 0.62 + 5 * load * Math.Exp(-Math.Pow(Math.Log2(hz / 900), 2));
            _power[i] = Math.Pow(10, floorDb / 10) * -Math.Log(1 - _random.NextDouble());
        }

        for (var h = 1; h <= 6; h++) AddTone(50 * h, -58 - 6 * (h - 1) - (h % 2 == 0 ? 0 : 8));
        for (var h = 1; h <= 4; h++) AddTone(fanHz * h, -52 - 9 * (h - 1) + 8 * (fanHz - 135) / 100);
        if (load > 0)
        {
            AddTone(WhineHz(t), -57);
            AddTone(WhineHz(t) * 1.5, -74);
        }

        for (var i = 0; i < _spectrum.Length; i++) _spectrum[i] = (float)(10 * Math.Log10(_power[i] + 1e-16));
        Spectra.Publish(_spectrum, BinHz, t);

        float peak = 0;
        var sum = 0.0;
        for (var i = 0; i < _samples.Length; i++)
        {
            _fanPhase += 2 * Math.PI * fanHz / SampleRate;
            _whinePhase += 2 * Math.PI * WhineHz(t) / SampleRate;
            _humPhase += 2 * Math.PI * 100 / SampleRate;
            if (_random.NextDouble() < 1.2 / SampleRate) _click = 0.09;
            _click *= 0.985;
            var s = 0.004 * (1 + load) * Math.Sin(_fanPhase) + 0.0025 * load * Math.Sin(_whinePhase) +
                    0.002 * Math.Sin(_humPhase) + (_random.NextDouble() - 0.5) * (0.006 + 0.004 * load) +
                    _click * (_random.NextDouble() - 0.5);
            _samples[i] = (float)s;
            peak = MathF.Max(peak, MathF.Abs(_samples[i]));
            sum += s * s;
        }

        Samples.Write(_samples);
        Rms.Append(t, (float)(10 * Math.Log10(2 * sum / _samples.Length)));
        Peak.Append(t, 20 * MathF.Log10(peak));
        Level.Publish((float)(10 * Math.Log10(2 * sum / _samples.Length)), 20 * MathF.Log10(peak), peak >= 1, t);

        for (var b = 0; b < Bands.Count; b++)
        {
            var total = 0.0;
            var from = Bands[b].LowHz / BinHz;
            var to = Bands[b].HighHz / BinHz;
            for (var i = (int)from; i <= Math.Min((int)to, _power.Length - 1); i++)
                total += _power[i] * Math.Max(0, Math.Min(i + 1, to) - Math.Max(i, from));
            LatestBands[b] = (float)(10 * Math.Log10(total / 1.5));
        }

        BandLevels.Publish(LatestBands, t);
        HighBand.Append(t, LatestBands[^4]);

        Stepped?.Invoke(t);
        if (_frame % 47 != 0) return;
        GpuLoad.Append(t, (float)(6 + 90 * load + _random.NextDouble() * 4));
        _powerWatts += ((load > 0 ? 238 : 34) - _powerWatts) * 0.7;
        GpuPower.Append(t, (float)(_powerWatts + _random.NextDouble() * 6));
        _temperature += ((load > 0 ? 71 : 43) - _temperature) * 0.12;
        GpuTemperature.Append(t, (float)Math.Round(_temperature));
        GpuFan.Append(t, t % 47 > 42 ? float.NaN : (float)Math.Round(FanRpm(t)));
        CpuFan.Append(t, (float)Math.Round(880 + 40 * Math.Sin(t / 7) + _random.NextDouble() * 10));
    }

    /// <summary>Adds the main lobe of a Hann-windowed sinusoid.</summary>
    private void AddTone(double hz, double levelDb)
    {
        var centre = hz / BinHz;
        var amplitude = Math.Pow(10, levelDb / 20);
        for (var i = Math.Max(0, (int)centre - 6); i <= Math.Min(_power.Length - 1, (int)centre + 7); i++)
        {
            var d = i - centre;
            var response = Math.Abs(d) < 1e-6 ? 1 :
                Math.Abs(Math.Abs(d) - 1) < 1e-6 ? 0.5 : Math.Sin(Math.PI * d) / (Math.PI * d * (1 - d * d));
            _power[i] += Math.Pow(amplitude * response, 2);
        }
    }
}

/// <summary>A made-up recorded session: a spectrogram in the recorded format with the tone tracks that belong to it.</summary>
internal sealed record SyntheticSession(SyntheticLab Lab, SpectrogramSeries Spectrogram, IReadOnlyList<ToneTrack> Tracks, double Start, double End)
{
    private static SyntheticSession? _threeMinutes;

    /// <summary>Three minutes with a four-second hole in the recording, created once.</summary>
    public static SyntheticSession ThreeMinutes => _threeMinutes ??= Create(180);

    private static SyntheticSession Create(double seconds)
    {
        const int rows = 256;
        const double minHz = 20, maxHz = 24000;
        var lab = new SyntheticLab();
        var times = new List<double>();
        var data = new List<byte>();
        var whineTimes = new List<double>();
        var whineHz = new List<float>();
        var fanTimes = new List<double>();
        var fanHz = new List<float>();
        var series = new SpectrogramSeries { Bins = rows, MinHz = minHz, MaxHz = maxHz, FloorDb = -130, CeilingDb = -10 };
        var start = lab.Time;
        while (lab.Time < start + seconds)
        {
            lab.Advance(4 * SyntheticLab.HopSeconds);
            var t = lab.Time;
            if (t - start is > 121 and < 125) continue;
            times.Add(t);
            for (var r = 0; r < rows; r++)
            {
                var low = (int)(minHz * Math.Pow(maxHz / minHz, r / (double)rows) / SyntheticLab.BinHz);
                var high = (int)(minHz * Math.Pow(maxHz / minHz, (r + 1) / (double)rows) / SyntheticLab.BinHz);
                var best = float.NegativeInfinity;
                for (var b = low; b <= Math.Min(high, lab.LatestSpectrum.Length - 1); b++) best = Math.Max(best, lab.LatestSpectrum[b]);
                data.Add(series.DbToByte(best));
            }

            fanTimes.Add(t);
            fanHz.Add((float)(SyntheticLab.FanRpm(t) / 60 * 7));
            if (SyntheticLab.Load(t) <= 0) continue;
            whineTimes.Add(t);
            whineHz.Add((float)SyntheticLab.WhineHz(t));
        }

        return new SyntheticSession(lab,
            new SpectrogramSeries
            {
                Bins = rows, MinHz = minHz, MaxHz = maxHz, FloorDb = -130, CeilingDb = -10, Time = [.. times], Data = [.. data],
            },
            [Track(1, fanTimes, fanHz), Track(2, whineTimes, whineHz)], start, start + seconds);
    }

    private static ToneTrack Track(int id, List<double> times, List<float> hz) => new()
    {
        Id = id, StartTime = times[0], EndTime = times[^1], Times = [.. times], Hz = [.. hz],
    };
}
