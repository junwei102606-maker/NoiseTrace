using NoiseTrace.Core;
using NoiseTrace.Dsp;
using NoiseTrace.Dsp.Synthesis;

namespace NoiseTrace.Simulation;

/// <summary>
/// A sinusoid with continuous phase. Call <see cref="Begin"/> once per tick, then <see cref="Next"/> per sample.
/// The frequency is constant within a tick, the amplitude ramps linearly to its new value, so nothing ever clicks.
/// </summary>
internal sealed class Tone
{
    private readonly int _sampleRate;
    private double _re, _im;
    private double _cos = 1, _sin;
    private double _amplitude, _step;
    private bool _primed;

    public Tone(string name, int sampleRate, NoiseRandom random, double? order = null)
    {
        Name = name;
        Order = order;
        _sampleRate = sampleRate;
        // Random start phases keep a sum of harmonics from adding up to one tall peak.
        (_im, _re) = Math.SinCos(2 * Math.PI * random.NextUniform());
    }

    public string Name { get; }

    /// <summary>Multiple of the shaft rate, for rotating sources.</summary>
    public double? Order { get; }

    /// <summary>Frequency during the current tick, NaN while silent.</summary>
    public double Hz { get; private set; } = double.NaN;

    /// <summary>Level of this spectral line, dBFS. Gated sources correct it for the gating.</summary>
    public double LevelDb { get; set; } = Db.Floor;

    public bool IsSilent => _amplitude == 0 && _step == 0;

    /// <param name="hz">Frequency.</param>
    /// <param name="amplitude">Peak amplitude to reach at the end of the tick.</param>
    /// <param name="samples">Samples in the tick.</param>
    public void Begin(double hz, double amplitude, int samples)
    {
        // Nothing close to the Nyquist frequency: it could not be captured either.
        if (!(hz > 0 && hz < 0.49 * _sampleRate)) amplitude = 0;
        if (!_primed) _amplitude = amplitude;
        _primed = true;
        _step = (amplitude - _amplitude) / samples;
        if (Math.Abs(_step) < 1e-15)
        {
            _step = 0;
            _amplitude = amplitude;
        }

        LevelDb = Db.FromAmplitude(amplitude);
        Hz = amplitude > 0 ? hz : double.NaN;
        if (hz > 0) (_sin, _cos) = Math.SinCos(2 * Math.PI * hz / _sampleRate);
        var norm = 1 / Math.Sqrt(_re * _re + _im * _im);
        _re *= norm;
        _im *= norm;
    }

    public double Next()
    {
        (_re, _im) = (_re * _cos - _im * _sin, _re * _sin + _im * _cos);
        _amplitude += _step;
        return _amplitude * _im;
    }

    public void AddTo(Span<double> mix)
    {
        if (IsSilent) return;
        for (var i = 0; i < mix.Length; i++) mix[i] += Next();
    }
}

/// <summary>Filtered Gaussian noise at 0 dBFS (the power of a full-scale sine). Multiply it by the wanted amplitude.</summary>
internal sealed class FilteredNoise
{
    private readonly NoiseRandom _random;
    private readonly BiquadFilter? _filter;
    private readonly double _gain;

    public FilteredNoise(int sampleRate, long seed, params ReadOnlySpan<BiquadCoefficients> sections)
    {
        _random = new NoiseRandom(seed);
        var power = 1.0;
        if (!sections.IsEmpty)
        {
            // Power gain for white noise = energy of the impulse response.
            _filter = new BiquadFilter(sections);
            power = 0;
            for (var i = 0; i < sampleRate; i++)
            {
                var h = _filter.Process(i == 0 ? 1 : 0);
                power += h * h;
            }

            _filter.Reset();
        }

        _gain = Math.Sqrt(0.5 / power);
        for (var i = 0; i < sampleRate / 10; i++) Next(); // settle
    }

    public double Next()
    {
        var white = _gain * _random.NextGaussian();
        return _filter is null ? white : _filter.Process(white);
    }

    /// <summary>
    /// Pink noise: pairs of a pole and a zero one octave above it, two octaves apart from 10 Hz on. Every pair halves
    /// the amplitude over a fourfold frequency, which is 3 dB per octave with less than 1 dB of ripple.
    /// </summary>
    public static FilteredNoise Pink(int sampleRate, long seed)
    {
        double Root(double hz) => Math.Exp(-2 * Math.PI * hz / sampleRate);
        var sections = new BiquadCoefficients[3];
        for (var i = 0; i < sections.Length; i++)
        {
            var low = 10 * Math.Pow(16, i);
            var (p1, p2, z1, z2) = (Root(low), Root(low * 4), Root(low * 2), Root(low * 8));
            sections[i] = new BiquadCoefficients(1, -(z1 + z2), z1 * z2, -(p1 + p2), p1 * p2);
        }

        return new FilteredNoise(sampleRate, seed, sections);
    }

    /// <summary>Band-pass noise, or null when the band does not fit below the Nyquist frequency.</summary>
    public static FilteredNoise? Band(int sampleRate, long seed, double hz, double q) =>
        hz < 0.45 * sampleRate ? new FilteredNoise(sampleRate, seed, BiquadCoefficients.BandPass(sampleRate, hz, q)) : null;
}

/// <summary>Short noise bursts with exponential decay: ticks, clicks, knocks.</summary>
internal sealed class Burst(FilteredNoise? noise, int sampleRate, double decaySeconds)
{
    private readonly double _decay = Math.Exp(-1 / (decaySeconds * sampleRate));
    private double _amplitude;

    public double DecaySeconds => decaySeconds;

    /// <summary>Current level of the decaying burst.</summary>
    public double LevelDb => Db.FromAmplitude(_amplitude);

    public void Trigger(double amplitude) => _amplitude = Math.Max(_amplitude, amplitude);

    public double Next()
    {
        if (_amplitude < 1e-7 || noise is null) return 0;
        var value = _amplitude * noise.Next();
        _amplitude *= _decay;
        return value;
    }

    /// <summary>Mean level of a train of bursts: the energy of one burst is amplitude^2 * decay / 2.</summary>
    public double TrainLevelDb(double amplitude, double ratePerSecond) =>
        Db.FromPower(amplitude * amplitude * Math.Min(1, ratePerSecond * decaySeconds / 2));
}
