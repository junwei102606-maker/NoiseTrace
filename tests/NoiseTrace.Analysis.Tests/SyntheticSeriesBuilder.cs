using NoiseTrace.Core;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Signal;
using NoiseTrace.Dsp.Synthesis;

namespace NoiseTrace.Analysis.Tests;

/// <summary>
/// Builds recorded series directly, without audio: tones with any trajectory, random peaks, band levels, envelopes with
/// impulses or modulation, and sensors with delay, quantisation and noise. Everything is seeded.
/// </summary>
internal sealed class SyntheticSeriesBuilder
{
    private readonly double _seconds;
    private readonly NoiseRandom _random;
    private readonly List<TonalPeak>[] _tones;
    private readonly float[] _broad;
    private readonly float[] _high;
    private readonly List<SensorDescriptor> _sensors = [];
    private readonly List<float[]> _readings = [];
    private readonly double[] _telemetryTime;

    public SyntheticSeriesBuilder(double seconds, long seed = 1, int sampleRate = 48000)
    {
        _seconds = seconds;
        _random = new NoiseRandom(seed);
        Config = AnalysisConfig.ForSampleRate(sampleRate);
        var frames = Math.Max(0, (int)((seconds * sampleRate - Config.FftSize) / Config.HopSize) + 1);
        var features = new FeatureFrame[frames];
        _tones = new List<TonalPeak>[frames];
        for (var i = 0; i < frames; i++)
        {
            features[i] = new FeatureFrame
            {
                Time = (Config.FftSize / 2.0 + i * (double)Config.HopSize) / sampleRate,
                RmsDb = -50, PeakDb = -38, NoiseFloorDb = -95, Flatness = 0.5f, FluxDb = 0.4f, CentroidHz = 2000,
                BandDb = new float[Config.Bands.Count],
            };
            _tones[i] = [];
        }

        Frames = features;
        Bands((_, _) => -65);

        // Envelope of steady noise: the RMS of a block of white noise scatters by 1 / sqrt(2 x samples).
        var values = (int)(seconds * Config.EnvelopeRate);
        _broad = new float[values];
        _high = new float[values];
        var scatter = 1 / Math.Sqrt(2.0 * sampleRate / Config.EnvelopeRate);
        for (var i = 0; i < values; i++)
        {
            _broad[i] = (float)(0.002 * (1 + scatter * _random.NextGaussian()));
            _high[i] = (float)(0.001 * (1 + scatter * _random.NextGaussian()));
        }

        _telemetryTime = new double[(int)seconds];
        for (var i = 0; i < _telemetryTime.Length; i++) _telemetryTime[i] = i + 0.4;
    }

    public AnalysisConfig Config { get; }
    public FeatureFrame[] Frames { get; }

    /// <param name="hz">Frequency over time; NaN = silent.</param>
    /// <param name="levelDb">Level over time.</param>
    /// <param name="prominenceDb">Tone-to-noise ratio.</param>
    /// <param name="jitterHz">Standard deviation of the measured frequency.</param>
    /// <param name="dropout">Probability that a frame misses the tone.</param>
    public SyntheticSeriesBuilder Tone(Func<double, double> hz, Func<double, double>? levelDb = null, double prominenceDb = 12,
        double jitterHz = 0.03, double dropout = 0)
    {
        for (var i = 0; i < Frames.Length; i++)
        {
            var f = hz(Frames[i].Time);
            var jitter = jitterHz * _random.NextGaussian();
            if (double.IsNaN(f) || _random.NextUniform() < dropout) continue;
            _tones[i].Add(new TonalPeak((float)(f + jitter), (float)(levelDb?.Invoke(Frames[i].Time) ?? -55), (float)prominenceDb));
        }

        return this;
    }

    public SyntheticSeriesBuilder Tone(double hz, double levelDb = -55, double prominenceDb = 12, double jitterHz = 0.03, double dropout = 0) =>
        Tone(_ => hz, _ => levelDb, prominenceDb, jitterHz, dropout);

    /// <summary>False peaks: a Poisson number per frame at log-uniform frequencies, strong enough to count as real tones.</summary>
    public SyntheticSeriesBuilder SpuriousPeaks(double perFrame)
    {
        foreach (var tones in _tones)
        {
            var count = 0;
            for (var limit = Math.Exp(-perFrame) ; ; count++)
            {
                var product = _random.NextUniform();
                for (var k = 0; k < count; k++) product *= _random.NextUniform();
                if (product < limit || count >= Config.MaxTones) break;
            }

            for (var k = 0; k < count; k++)
                tones.Add(new TonalPeak((float)(50 * Math.Pow(300, _random.NextUniform())), -80, 2));
        }

        return this;
    }

    /// <summary>Band levels as a function of time and centre frequency, with Gaussian scatter.</summary>
    public SyntheticSeriesBuilder Bands(Func<double, double, double> levelDb, double scatterDb = 0.6)
    {
        foreach (var frame in Frames)
        {
            double power = 0;
            for (var b = 0; b < frame.BandDb.Length; b++)
            {
                frame.BandDb[b] = (float)(levelDb(frame.Time, Config.Bands[b].CenterHz) + scatterDb * _random.NextGaussian());
                power += Db.ToPower(frame.BandDb[b]);
            }

            frame.RmsDb = Db.FromPower(power);
        }

        return this;
    }

    /// <summary>Changes single fields of the frames.</summary>
    public SyntheticSeriesBuilder EachFrame(Action<FeatureFrame> change)
    {
        foreach (var frame in Frames) change(frame);
        return this;
    }

    /// <summary>Short events: the envelope jumps by a factor and decays within a few blocks; kurtosis and flux respond.</summary>
    public SyntheticSeriesBuilder Impulses(IEnumerable<double> times, double heightDb = 20, double decaySeconds = 0.002)
    {
        var factor = Math.Pow(10, heightDb / 20);
        foreach (var time in times)
        {
            var first = (int)(time * Config.EnvelopeRate);
            for (var i = first; i < Math.Min(_high.Length, first + 12); i++)
            {
                if (i < 0) continue;
                // Mean power of an exponential decay within this block.
                var from = Math.Max(0, i / (double)Config.EnvelopeRate - time);
                var to = (i + 1) / (double)Config.EnvelopeRate - time;
                var power = decaySeconds / 2 * (Math.Exp(-2 * from / decaySeconds) - Math.Exp(-2 * to / decaySeconds)) * Config.EnvelopeRate;
                _high[i] = (float)Math.Sqrt(_high[i] * _high[i] + power * Math.Pow(0.001 * factor, 2));
                _broad[i] = (float)Math.Sqrt(_broad[i] * _broad[i] + power * Math.Pow(0.001 * factor, 2));
            }

            foreach (var frame in Frames)
            {
                if (Math.Abs(frame.Time - time) < 0.045) frame.Kurtosis = Math.Max(frame.Kurtosis, 20);
                if (time - frame.Time is > 0.05 and < 0.17) frame.FluxDb = Math.Max(frame.FluxDb, 2);
            }
        }

        return this;
    }

    /// <summary>Multiplies the high band (and optionally the broad band) with a gain over time.</summary>
    public SyntheticSeriesBuilder Modulate(Func<double, double> gain, bool broadBand = false)
    {
        // Average over each block, as the extractor does.
        const int steps = 16;
        for (var i = 0; i < _high.Length; i++)
        {
            double power = 0;
            for (var s = 0; s < steps; s++) power += Math.Pow(gain((i + (s + 0.5) / steps) / Config.EnvelopeRate), 2) / steps;
            _high[i] *= (float)Math.Sqrt(power);
            if (broadBand) _broad[i] *= (float)Math.Sqrt(power);
        }

        return this;
    }

    /// <param name="value">True value over time.</param>
    /// <param name="lag">Delay of the reading, seconds.</param>
    /// <param name="step">Quantisation.</param>
    /// <param name="noise">Relative standard deviation.</param>
    /// <param name="missing">Probability of a missing reading (NaN).</param>
    public SyntheticSeriesBuilder Sensor(string id, SensorRole role, SensorKind kind, Func<double, double> value, double lag = 0,
        double step = 0, double noise = 0, double missing = 0)
    {
        _sensors.Add(new SensorDescriptor
        {
            Id = id, Hardware = HardwareKind.Cooling, HardwareName = "Test", Kind = kind, Role = role, Name = id,
            Unit = SensorDescriptor.UnitFor(kind), Provider = "Test", Origin = DataOrigin.Simulated,
        });
        var readings = new float[_telemetryTime.Length];
        for (var i = 0; i < readings.Length; i++)
        {
            var v = value(Math.Max(0, _telemetryTime[i] - lag)) * (1 + noise * _random.NextGaussian());
            if (step > 0) v = Math.Round(v / step) * step;
            readings[i] = _random.NextUniform() < missing ? float.NaN : (float)v;
        }

        _readings.Add(readings);
        return this;
    }

    public SyntheticSeriesBuilder Fan(string id, Func<double, double> rpm, double lag = 1, double step = 10, double noise = 0.003,
        double missing = 0, SensorRole role = SensorRole.CaseFanRpm) =>
        Sensor(id, role, SensorKind.FanRpm, rpm, lag, step, noise, missing);

    public FeatureSeries Features()
    {
        for (var i = 0; i < Frames.Length; i++)
            Frames[i].Tones = [.. _tones[i].OrderByDescending(t => t.ProminenceDb).Take(Config.MaxTones)];
        return FeatureSeries.FromFrames(Config, Frames);
    }

    public EnvelopeSeries Envelope() => new() { Rate = Config.EnvelopeRate, StartTime = 0, Broadband = _broad, HighBand = _high };

    public TelemetrySeries Telemetry() => new() { Sensors = _sensors, Time = _telemetryTime, Values = [.. _readings] };

    public double Seconds => _seconds;
}
