using NoiseTrace.Core.Signal;

namespace NoiseTrace.Dsp;

/// <summary>
/// A window function in its periodic ("DFT-even") form together with the two numbers needed to read levels from a
/// windowed spectrum. Immutable and safe to share between threads.
/// </summary>
public sealed class SpectralWindow
{
    private readonly float[] _coefficients;

    /// <summary>Creates a window of <paramref name="length"/> samples.</summary>
    public SpectralWindow(WindowKind kind, int length)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(length, 8);
        Kind = kind;
        _coefficients = new float[length];

        // Cosine-sum windows: w[n] = a0 - a1 cos(x) + a2 cos(2x) - a3 cos(3x) + a4 cos(4x), x = 2 pi n / N.
        var a = CosineTerms(kind);
        double sum = 0, sumSquares = 0;
        for (var n = 0; n < length; n++)
        {
            var x = 2 * Math.PI * n / length;
            var w = a[0];
            for (var k = 1; k < a.Length; k++) w += ((k & 1) == 0 ? a[k] : -a[k]) * Math.Cos(k * x);
            _coefficients[n] = (float)w;
            sum += w;
            sumSquares += w * w;
        }

        Sum = sum;
        SumOfSquares = sumSquares;
    }

    /// <summary>Which window this is.</summary>
    public WindowKind Kind { get; }

    /// <summary>Number of samples.</summary>
    public int Length => _coefficients.Length;

    /// <summary>The window samples.</summary>
    public ReadOnlySpan<float> Coefficients => _coefficients;

    /// <summary>Sum of the window samples (S1).</summary>
    public double Sum { get; }

    /// <summary>Sum of the squared window samples (S2).</summary>
    public double SumOfSquares { get; }

    /// <summary>Coherent gain S1 / N: the factor by which the window lowers the peak of a sinusoid.</summary>
    public double CoherentGain => Sum / Length;

    /// <summary>Equivalent noise bandwidth N * S2 / S1^2 in FFT bins.</summary>
    public double NoiseBandwidthBins => Length * SumOfSquares / (Sum * Sum);

    private static double[] CosineTerms(WindowKind kind) => kind switch
    {
        WindowKind.Rectangular => [1.0],
        WindowKind.Hann => [0.5, 0.5],
        WindowKind.Hamming => [0.54, 0.46],
        WindowKind.Blackman => [0.42, 0.5, 0.08],
        WindowKind.BlackmanHarris => [0.35875, 0.48829, 0.14128, 0.01168],
        WindowKind.FlatTop => [0.21557895, 0.41663158, 0.277263158, 0.083578947, 0.006947368],
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };
}
