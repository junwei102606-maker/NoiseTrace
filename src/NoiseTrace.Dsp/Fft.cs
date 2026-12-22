using System.Numerics;

namespace NoiseTrace.Dsp;

/// <summary>
/// Single-precision FFT of real signals with a power-of-two length. All tables and work buffers are allocated in the
/// constructor; transforms never allocate.
/// <para>Convention: X[k] = sum x[n] exp(-j 2 pi k n / N), unscaled; <see cref="Inverse"/> divides by N, so it undoes
/// <see cref="Forward"/>.</para>
/// <para>An instance owns its work buffers and must not be used by two threads at the same time.</para>
/// </summary>
public sealed class Fft
{
    /// <summary>Smallest supported transform length.</summary>
    public const int MinSize = 16;

    /// <summary>Largest supported transform length.</summary>
    public const int MaxSize = 1 << 20;

    private readonly int _half;              // complex length N/2
    private readonly int[] _bitReversed;
    private readonly float[] _twiddleRe;     // stage with half-size m uses [m, 2m)
    private readonly float[] _twiddleIm;
    private readonly float[] _splitRe;       // exp(-j 2 pi k / N), k = 0..N/4
    private readonly float[] _splitIm;
    private readonly float[] _re;
    private readonly float[] _im;

    /// <summary>Prepares a transform of <paramref name="size"/> real samples (a power of two).</summary>
    public Fft(int size)
    {
        if (!IsSupportedSize(size))
            throw new ArgumentOutOfRangeException(nameof(size), size,
                $"The FFT size must be a power of two between {MinSize} and {MaxSize}.");
        Size = size;
        _half = size / 2;
        _re = new float[_half];
        _im = new float[_half];

        var bits = BitOperations.Log2((uint)_half);
        _bitReversed = new int[_half];
        for (var i = 0; i < _half; i++)
        {
            var r = 0;
            for (var b = 0; b < bits; b++)
                if ((i & (1 << b)) != 0) r |= 1 << (bits - 1 - b);
            _bitReversed[i] = r;
        }

        _twiddleRe = new float[_half];
        _twiddleIm = new float[_half];
        for (var m = 1; m < _half; m <<= 1)
        {
            for (var j = 0; j < m; j++)
            {
                var (sin, cos) = Math.SinCos(-Math.PI * j / m);
                _twiddleRe[m + j] = (float)cos;
                _twiddleIm[m + j] = (float)sin;
            }
        }

        var quarter = size / 4;
        _splitRe = new float[quarter + 1];
        _splitIm = new float[quarter + 1];
        for (var k = 0; k <= quarter; k++)
        {
            var (sin, cos) = Math.SinCos(-2 * Math.PI * k / size);
            _splitRe[k] = (float)cos;
            _splitIm[k] = (float)sin;
        }
    }

    /// <summary>Whether <paramref name="size"/> is a power of two in the supported range.</summary>
    public static bool IsSupportedSize(int size) => size is >= MinSize and <= MaxSize && BitOperations.IsPow2(size);

    /// <summary>Transform length N in real samples.</summary>
    public int Size { get; }

    /// <summary>Number of output bins, N/2 + 1 (DC to Nyquist inclusive).</summary>
    public int BinCount => _half + 1;

    /// <summary>Transforms <see cref="Size"/> real samples into <see cref="BinCount"/> complex bins.</summary>
    public void Forward(ReadOnlySpan<float> input, Span<float> real, Span<float> imaginary)
    {
        Check(input.Length == Size, nameof(input));
        Check(real.Length == BinCount, nameof(real));
        Check(imaginary.Length == BinCount, nameof(imaginary));

        // Pack even samples into the real part and odd samples into the imaginary part of a half-length transform.
        var reversed = _bitReversed;
        for (var i = 0; i < reversed.Length; i++)
        {
            var source = reversed[i] * 2;
            _re[i] = input[source];
            _im[i] = input[source + 1];
        }

        Butterflies(_re, _im);

        // Separate the spectra of the even and odd samples and combine them.
        real[0] = _re[0] + _im[0];
        imaginary[0] = 0;
        real[_half] = _re[0] - _im[0];
        imaginary[_half] = 0;
        for (var k = 1; k <= _half / 2; k++)
        {
            var j = _half - k;
            float ar = _re[k], ai = _im[k], br = _re[j], bi = _im[j];
            var evenRe = 0.5f * (ar + br);
            var evenIm = 0.5f * (ai - bi);
            var oddRe = 0.5f * (ai + bi);
            var oddIm = 0.5f * (br - ar);
            var wr = _splitRe[k];
            var wi = _splitIm[k];
            var tr = oddRe * wr - oddIm * wi;
            var ti = oddRe * wi + oddIm * wr;
            real[k] = evenRe + tr;
            imaginary[k] = evenIm + ti;
            real[j] = evenRe - tr;
            imaginary[j] = ti - evenIm;
        }
    }

    /// <summary>Reconstructs <see cref="Size"/> real samples from <see cref="BinCount"/> complex bins.</summary>
    public void Inverse(ReadOnlySpan<float> real, ReadOnlySpan<float> imaginary, Span<float> output)
    {
        Check(real.Length == BinCount, nameof(real));
        Check(imaginary.Length == BinCount, nameof(imaginary));
        Check(output.Length == Size, nameof(output));

        // Rebuild the packed half-length spectrum, conjugated so that the forward butterflies compute the inverse.
        var reversed = _bitReversed;
        for (var i = 0; i < _half; i++)
        {
            var k = reversed[i];
            var j = _half - k;
            var evenRe = 0.5f * (real[k] + real[j]);
            var evenIm = 0.5f * (imaginary[k] - imaginary[j]);
            var diffRe = 0.5f * (real[k] - real[j]);
            var diffIm = 0.5f * (imaginary[k] + imaginary[j]);
            float wr, wi; // exp(+j 2 pi k / N)
            if (k <= _half / 2)
            {
                wr = _splitRe[k];
                wi = -_splitIm[k];
            }
            else
            {
                wr = -_splitRe[j];
                wi = -_splitIm[j];
            }

            var oddRe = diffRe * wr - diffIm * wi;
            var oddIm = diffRe * wi + diffIm * wr;
            _re[i] = evenRe - oddIm;
            _im[i] = -(evenIm + oddRe);
        }

        Butterflies(_re, _im);

        var scale = 1f / _half;
        for (var i = 0; i < _half; i++)
        {
            output[2 * i] = _re[i] * scale;
            output[2 * i + 1] = -_im[i] * scale;
        }
    }

    /// <summary>In-place decimation-in-time butterflies on bit-reversed data (forward sign).</summary>
    private void Butterflies(float[] re, float[] im)
    {
        var n = re.Length;

        // First two stages combined: the only twiddle factors are 1 and -j.
        for (var i = 0; i < n; i += 4)
        {
            float r0 = re[i], i0 = im[i], r1 = re[i + 1], i1 = im[i + 1];
            float r2 = re[i + 2], i2 = im[i + 2], r3 = re[i + 3], i3 = im[i + 3];
            float a0 = r0 + r1, b0 = i0 + i1, a1 = r0 - r1, b1 = i0 - i1;
            float a2 = r2 + r3, b2 = i2 + i3, a3 = r2 - r3, b3 = i2 - i3;
            re[i] = a0 + a2;
            im[i] = b0 + b2;
            re[i + 1] = a1 + b3;
            im[i + 1] = b1 - a3;
            re[i + 2] = a0 - a2;
            im[i + 2] = b0 - b2;
            re[i + 3] = a1 - b3;
            im[i + 3] = b1 + a3;
        }

        for (var m = 4; m < n; m <<= 1)
        {
            var wr = _twiddleRe.AsSpan(m, m);
            var wi = _twiddleIm.AsSpan(m, m);
            for (var start = 0; start < n; start += 2 * m)
            {
                var ur = re.AsSpan(start, m);
                var ui = im.AsSpan(start, m);
                var vr = re.AsSpan(start + m, m);
                var vi = im.AsSpan(start + m, m);
                var j = 0;
                for (; j <= m - Vector<float>.Count; j += Vector<float>.Count)
                {
                    var cos = new Vector<float>(wr[j..]);
                    var sin = new Vector<float>(wi[j..]);
                    var xr = new Vector<float>(vr[j..]);
                    var xi = new Vector<float>(vi[j..]);
                    var tr = xr * cos - xi * sin;
                    var ti = xr * sin + xi * cos;
                    var yr = new Vector<float>(ur[j..]);
                    var yi = new Vector<float>(ui[j..]);
                    (yr + tr).CopyTo(ur[j..]);
                    (yi + ti).CopyTo(ui[j..]);
                    (yr - tr).CopyTo(vr[j..]);
                    (yi - ti).CopyTo(vi[j..]);
                }

                for (; j < m; j++)
                {
                    var tr = vr[j] * wr[j] - vi[j] * wi[j];
                    var ti = vr[j] * wi[j] + vi[j] * wr[j];
                    vr[j] = ur[j] - tr;
                    vi[j] = ui[j] - ti;
                    ur[j] += tr;
                    ui[j] += ti;
                }
            }
        }
    }

    private static void Check(bool condition, string parameter)
    {
        if (!condition) throw new ArgumentException("The buffer length does not match the FFT size.", parameter);
    }
}
