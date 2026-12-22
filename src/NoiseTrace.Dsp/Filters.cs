namespace NoiseTrace.Dsp;

/// <summary>
/// Coefficients of a second-order IIR section, normalised so that a0 = 1:
/// y[n] = b0 x[n] + b1 x[n-1] + b2 x[n-2] - a1 y[n-1] - a2 y[n-2].
/// The factory methods follow the well-known "Audio EQ Cookbook" forms by Robert Bristow-Johnson (bilinear transform).
/// </summary>
public readonly record struct BiquadCoefficients(double B0, double B1, double B2, double A1, double A2)
{
    /// <summary>Q of a second-order Butterworth filter.</summary>
    public const double ButterworthQ = 0.70710678118654752;

    /// <summary>Second-order low-pass.</summary>
    public static BiquadCoefficients LowPass(double sampleRate, double hz, double q = ButterworthQ)
    {
        var (cos, alpha) = Prepare(sampleRate, hz, q);
        return Normalise((1 - cos) / 2, 1 - cos, (1 - cos) / 2, 1 + alpha, -2 * cos, 1 - alpha);
    }

    /// <summary>Second-order high-pass.</summary>
    public static BiquadCoefficients HighPass(double sampleRate, double hz, double q = ButterworthQ)
    {
        var (cos, alpha) = Prepare(sampleRate, hz, q);
        return Normalise((1 + cos) / 2, -(1 + cos), (1 + cos) / 2, 1 + alpha, -2 * cos, 1 - alpha);
    }

    /// <summary>Band-pass with unity gain at the centre frequency; the -3 dB bandwidth is about hz / q.</summary>
    public static BiquadCoefficients BandPass(double sampleRate, double hz, double q)
    {
        var (cos, alpha) = Prepare(sampleRate, hz, q);
        return Normalise(alpha, 0, -alpha, 1 + alpha, -2 * cos, 1 - alpha);
    }

    /// <summary>Notch.</summary>
    public static BiquadCoefficients Notch(double sampleRate, double hz, double q)
    {
        var (cos, alpha) = Prepare(sampleRate, hz, q);
        return Normalise(1, -2 * cos, 1, 1 + alpha, -2 * cos, 1 - alpha);
    }

    /// <summary>Peaking equaliser with the given gain at the centre frequency.</summary>
    public static BiquadCoefficients Peaking(double sampleRate, double hz, double q, double gainDb)
    {
        var (cos, alpha) = Prepare(sampleRate, hz, q);
        var a = Math.Pow(10, gainDb / 40);
        return Normalise(1 + alpha * a, -2 * cos, 1 - alpha * a, 1 + alpha / a, -2 * cos, 1 - alpha / a);
    }

    /// <summary>Low shelf with the given gain far below <paramref name="hz"/>.</summary>
    public static BiquadCoefficients LowShelf(double sampleRate, double hz, double gainDb, double q = ButterworthQ)
    {
        var (cos, alpha) = Prepare(sampleRate, hz, q);
        var a = Math.Pow(10, gainDb / 40);
        var s = 2 * Math.Sqrt(a) * alpha;
        return Normalise(
            a * (a + 1 - (a - 1) * cos + s), 2 * a * (a - 1 - (a + 1) * cos), a * (a + 1 - (a - 1) * cos - s),
            a + 1 + (a - 1) * cos + s, -2 * (a - 1 + (a + 1) * cos), a + 1 + (a - 1) * cos - s);
    }

    /// <summary>High shelf with the given gain far above <paramref name="hz"/>.</summary>
    public static BiquadCoefficients HighShelf(double sampleRate, double hz, double gainDb, double q = ButterworthQ)
    {
        var (cos, alpha) = Prepare(sampleRate, hz, q);
        var a = Math.Pow(10, gainDb / 40);
        var s = 2 * Math.Sqrt(a) * alpha;
        return Normalise(
            a * (a + 1 + (a - 1) * cos + s), -2 * a * (a - 1 + (a + 1) * cos), a * (a + 1 + (a - 1) * cos - s),
            a + 1 - (a - 1) * cos + s, 2 * (a - 1 - (a + 1) * cos), a + 1 - (a - 1) * cos - s);
    }

    /// <summary>Gain (linear magnitude) at a frequency.</summary>
    public double Magnitude(double sampleRate, double hz)
    {
        var w = 2 * Math.PI * hz / sampleRate;
        var z1 = System.Numerics.Complex.FromPolarCoordinates(1, -w);
        var z2 = z1 * z1;
        return ((B0 + B1 * z1 + B2 * z2) / (1 + A1 * z1 + A2 * z2)).Magnitude;
    }

    private static (double Cos, double Alpha) Prepare(double sampleRate, double hz, double q)
    {
        if (!(sampleRate > 0)) throw new ArgumentOutOfRangeException(nameof(sampleRate));
        if (!(hz > 0 && hz < sampleRate / 2))
            throw new ArgumentOutOfRangeException(nameof(hz), hz, "Must lie between 0 and the Nyquist frequency.");
        if (!(q > 0)) throw new ArgumentOutOfRangeException(nameof(q));
        var (sin, cos) = Math.SinCos(2 * Math.PI * hz / sampleRate);
        return (cos, sin / (2 * q));
    }

    private static BiquadCoefficients Normalise(double b0, double b1, double b2, double a0, double a1, double a2) =>
        new(b0 / a0, b1 / a0, b2 / a0, a1 / a0, a2 / a0);
}

/// <summary>A cascade of biquad sections with state (transposed direct form II, double precision). Not thread-safe.</summary>
public sealed class BiquadFilter
{
    private readonly BiquadCoefficients[] _sections;
    private readonly double[] _z1;
    private readonly double[] _z2;

    /// <summary>Creates a filter from one or more sections applied in series.</summary>
    public BiquadFilter(params ReadOnlySpan<BiquadCoefficients> sections)
    {
        if (sections.IsEmpty) throw new ArgumentException("At least one section is required.", nameof(sections));
        _sections = sections.ToArray();
        _z1 = new double[_sections.Length];
        _z2 = new double[_sections.Length];
    }

    /// <summary>Fourth-order Butterworth high-pass (24 dB per octave).</summary>
    public static BiquadFilter HighPass4(double sampleRate, double hz) => new(
        BiquadCoefficients.HighPass(sampleRate, hz, 0.54119610014619698),
        BiquadCoefficients.HighPass(sampleRate, hz, 1.3065629648763766));

    /// <summary>Fourth-order Butterworth low-pass (24 dB per octave).</summary>
    public static BiquadFilter LowPass4(double sampleRate, double hz) => new(
        BiquadCoefficients.LowPass(sampleRate, hz, 0.54119610014619698),
        BiquadCoefficients.LowPass(sampleRate, hz, 1.3065629648763766));

    /// <summary>Filters one sample.</summary>
    public double Process(double x)
    {
        for (var s = 0; s < _sections.Length; s++)
        {
            ref readonly var c = ref _sections[s];
            var y = c.B0 * x + _z1[s];
            _z1[s] = c.B1 * x - c.A1 * y + _z2[s];
            _z2[s] = c.B2 * x - c.A2 * y;
            x = y;
        }

        return x;
    }

    /// <summary>Filters a block; input and output may be the same memory.</summary>
    public void Process(ReadOnlySpan<float> input, Span<float> output)
    {
        if (output.Length < input.Length) throw new ArgumentException("The output is too short.", nameof(output));
        for (var i = 0; i < input.Length; i++) output[i] = (float)Process((double)input[i]);
    }

    /// <summary>Clears the filter memory.</summary>
    public void Reset()
    {
        Array.Clear(_z1);
        Array.Clear(_z2);
    }

    /// <summary>Gain (linear magnitude) of the cascade at a frequency.</summary>
    public double Magnitude(double sampleRate, double hz)
    {
        var gain = 1.0;
        foreach (var section in _sections) gain *= section.Magnitude(sampleRate, hz);
        return gain;
    }
}

/// <summary>
/// Removes a constant offset with a first-order high-pass. The default corner of 5 Hz lowers a 25 Hz component by
/// only 0.17 dB, so even the lowest third-octave band stays accurate. The filter starts settled on the first sample,
/// which avoids a start-up thump. Not thread-safe.
/// </summary>
public sealed class DcBlocker
{
    /// <summary>Corner frequency used throughout this library.</summary>
    public const double DefaultCornerHz = 5;

    private readonly double _r;
    private readonly double _gain;
    private double _x;
    private double _y;
    private bool _primed;

    /// <summary>Creates a blocker for a sample rate.</summary>
    public DcBlocker(double sampleRate, double cornerHz = DefaultCornerHz)
    {
        if (!(sampleRate > 0)) throw new ArgumentOutOfRangeException(nameof(sampleRate));
        if (!(cornerHz > 0 && cornerHz < sampleRate / 8)) throw new ArgumentOutOfRangeException(nameof(cornerHz));
        _r = Math.Exp(-2 * Math.PI * cornerHz / sampleRate);
        _gain = (1 + _r) / 2; // unity gain at high frequencies
    }

    /// <summary>Filters one sample.</summary>
    public double Process(double x)
    {
        if (!_primed)
        {
            _primed = true;
            _x = x;
        }

        _y = _gain * (x - _x) + _r * _y;
        _x = x;
        return _y;
    }

    /// <summary>Filters a block; input and output may be the same memory.</summary>
    public void Process(ReadOnlySpan<float> input, Span<float> output)
    {
        if (output.Length < input.Length) throw new ArgumentException("The output is too short.", nameof(output));
        for (var i = 0; i < input.Length; i++) output[i] = (float)Process((double)input[i]);
    }

    /// <summary>Forgets the offset; the next sample is treated as the first one.</summary>
    public void Reset()
    {
        _primed = false;
        _x = _y = 0;
    }
}
