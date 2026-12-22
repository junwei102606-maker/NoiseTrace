using System.Numerics;
using NoiseTrace.Core;
using NoiseTrace.Core.Signal;

namespace NoiseTrace.Dsp;

/// <summary>
/// Windowed power spectrum in the scale used throughout NoiseTrace: a full-scale sine centred on a bin reads 1.0
/// (0 dBFS) whatever the window and FFT size. Dividing a sum over bins by <see cref="NoiseBandwidthBins"/> gives the
/// true power of the band on the same scale (AES17: full-scale sine = 1.0).
/// <para>Owns work buffers: use one instance per thread.</para>
/// </summary>
public sealed class PowerSpectrum
{
    private readonly Fft _fft;
    private readonly SpectralWindow _window;
    private readonly float[] _windowed;
    private readonly float[] _re;
    private readonly float[] _im;
    private readonly float _scale;

    /// <summary>Prepares the window and FFT tables.</summary>
    public PowerSpectrum(int fftSize, WindowKind window)
    {
        _fft = new Fft(fftSize);
        _window = new SpectralWindow(window, fftSize);
        _windowed = new float[fftSize];
        _re = new float[_fft.BinCount];
        _im = new float[_fft.BinCount];
        _scale = (float)(4.0 / (_window.Sum * _window.Sum));
    }

    /// <summary>FFT length in samples.</summary>
    public int FftSize => _fft.Size;

    /// <summary>Number of bins, FftSize / 2 + 1.</summary>
    public int BinCount => _fft.BinCount;

    /// <summary>The window in use.</summary>
    public SpectralWindow Window => _window;

    /// <summary>Equivalent noise bandwidth of the window in bins.</summary>
    public double NoiseBandwidthBins => _window.NoiseBandwidthBins;

    /// <summary>
    /// Computes the spectrum of <see cref="FftSize"/> samples into <paramref name="power"/> (linear, full-scale
    /// sine = 1). DC and Nyquist are scaled so that power sums stay correct there too.
    /// </summary>
    public void Compute(ReadOnlySpan<float> samples, Span<float> power)
    {
        if (samples.Length != FftSize) throw new ArgumentException("Expected exactly one FFT length.", nameof(samples));
        if (power.Length != BinCount) throw new ArgumentException("Expected one value per bin.", nameof(power));

        Multiply(samples, _window.Coefficients, _windowed);
        _fft.Forward(_windowed, _re, _im);

        var i = 0;
        var scale = new Vector<float>(_scale);
        for (; i <= power.Length - Vector<float>.Count; i += Vector<float>.Count)
        {
            var re = new Vector<float>(_re, i);
            var im = new Vector<float>(_im, i);
            ((re * re + im * im) * scale).CopyTo(power[i..]);
        }

        for (; i < power.Length; i++) power[i] = (_re[i] * _re[i] + _im[i] * _im[i]) * _scale;

        // These two bins have no mirror image: half the one-sided factor keeps their contribution to power sums right.
        power[0] *= 0.5f;
        power[^1] *= 0.5f;
    }

    /// <summary>Converts linear power to dB, clamped at <see cref="Db.Floor"/>.</summary>
    public static void ToDb(ReadOnlySpan<float> power, Span<float> db)
    {
        if (db.Length < power.Length) throw new ArgumentException("The destination is too short.", nameof(db));
        const float dbPerOctave = 3.01029995663981195f;
        const float smallest = 1e-16f;
        var i = 0;
        var factor = new Vector<float>(dbPerOctave);
        var min = new Vector<float>(smallest);
        var floor = new Vector<float>(Db.Floor);
        for (; i <= power.Length - Vector<float>.Count; i += Vector<float>.Count)
        {
            var p = Vector.Max(new Vector<float>(power[i..]), min);
            Vector.Max(Vector.Log2(p) * factor, floor).CopyTo(db[i..]);
        }

        for (; i < power.Length; i++)
            db[i] = MathF.Max(MathF.Log2(MathF.Max(power[i], smallest)) * dbPerOctave, Db.Floor);
    }

    private static void Multiply(ReadOnlySpan<float> a, ReadOnlySpan<float> b, Span<float> result)
    {
        var i = 0;
        for (; i <= result.Length - Vector<float>.Count; i += Vector<float>.Count)
            (new Vector<float>(a[i..]) * new Vector<float>(b[i..])).CopyTo(result[i..]);
        for (; i < result.Length; i++) result[i] = a[i] * b[i];
    }
}
