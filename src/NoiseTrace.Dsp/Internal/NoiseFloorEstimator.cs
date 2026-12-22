using System.Numerics;
using System.Runtime.InteropServices;

namespace NoiseTrace.Dsp.Internal;

/// <summary>
/// Noise floor along the frequency axis: running median of the power spectrum over about one critical band
/// (31 to 201 bins), corrected for the difference between median and mean of averaged noise periodograms. Tones do
/// not lift it as long as they fill less than half of the window. The median is evaluated on a grid of four points
/// per window and interpolated. Towards 0 Hz the window shrinks symmetrically so that a spectrum falling steeply with
/// frequency is not misread; at the upper end, where spectra are flat on this scale, it is shifted instead.
/// </summary>
internal sealed class NoiseFloorEstimator
{
    private const int MinHalfWidth = 15;
    private const int MaxHalfWidth = 100;

    private readonly int _bins;
    private readonly double _binHz;
    private readonly int[] _centre;
    private readonly int[] _start;
    private readonly int[] _length;

    public NoiseFloorEstimator(int bins, double binHz)
    {
        _bins = bins;
        _binHz = binHz;
        var centres = new List<int>();
        var starts = new List<int>();
        var lengths = new List<int>();
        for (var c = 2; c < bins - 2;)
        {
            var (start, length) = Window(c);
            centres.Add(c);
            starts.Add(start);
            lengths.Add(length);
            c += Math.Max(1, length / 4);
        }

        _centre = [.. centres];
        _start = [.. starts];
        _length = [.. lengths];
    }

    /// <summary>The bins whose median describes the floor at a bin.</summary>
    private (int Start, int Length) Window(int bin)
    {
        var half = (int)Math.Clamp(CriticalBand.WidthHz(bin * _binHz) / _binHz / 2, MinHalfWidth, MaxHalfWidth);
        half = Math.Min(half, bin - 1);
        return (Math.Min(bin - half, _bins - 2 - 2 * half), 2 * half + 1);
    }

    /// <summary>
    /// Relative standard error of the floor at a bin for a single spectrum; it falls with the square root of the number
    /// of averages. (The median of exponentially distributed values has 1.44 times the error of their mean.)
    /// </summary>
    public float RelativeError(int bin, double noiseBandwidthBins) =>
        (float)(1.44 / Math.Sqrt(Window(bin).Length / noiseBandwidthBins));

    /// <param name="power">Power per bin.</param>
    /// <param name="averages">Equivalent number of independent spectra averaged in <paramref name="power"/>.</param>
    /// <param name="floor">Receives the mean noise power per bin.</param>
    public void Estimate(ReadOnlySpan<float> power, double averages, Span<float> floor)
    {
        var correction = (float)(1 / MedianToMean(averages));
        var previousBin = 0;
        var previous = 0f;
        for (var i = 0; i < _centre.Length; i++)
        {
            var value = OrderStatistics.MedianOfPowers(power.Slice(_start[i], _length[i])) * correction;
            if (i == 0) previous = value;
            var step = (value - previous) / (_centre[i] - previousBin);
            for (var k = previousBin; k < _centre[i]; k++) floor[k] = previous + step * (k - previousBin);
            previousBin = _centre[i];
            previous = value;
        }

        floor[previousBin.._bins].Fill(previous);
    }

    /// <summary>The floor at a single bin, evaluated directly.</summary>
    public float EstimateAt(ReadOnlySpan<float> power, double averages, int bin)
    {
        var (start, length) = Window(bin);
        return OrderStatistics.MedianOfPowers(power.Slice(start, length)) * (float)(1 / MedianToMean(averages));
    }

    /// <summary>
    /// Median divided by mean of a gamma distribution with shape n, i.e. of noise power averaged over n independent
    /// spectra (Wilson-Hilferty approximation, exact value ln 2 for n = 1).
    /// </summary>
    public static double MedianToMean(double n) => n <= 1 ? Math.Log(2) : Math.Pow(1 - 1 / (9 * n), 3);

    /// <summary>
    /// Ratio to the mean that averaged noise power exceeds with the one-sided probability of
    /// <paramref name="sigmas"/> standard deviations of a normal distribution (Wilson-Hilferty).
    /// </summary>
    public static double ExceedanceRatio(double n, double sigmas) =>
        Math.Pow(1 - 1 / (9 * n) + sigmas / (3 * Math.Sqrt(n)), 3);
}

/// <summary>Selection without sorting.</summary>
internal static class OrderStatistics
{
    /// <summary>Median (upper median for an even count). Reorders <paramref name="values"/>.</summary>
    public static float Median(Span<float> values) => Select(values, values.Length / 2);

    /// <summary>
    /// Median of non-negative values, accurate to 0.002 dB, without reordering them. The bit patterns of non-negative
    /// floats sort like the numbers, so the median is found by bisection with a vectorised count per step, which is
    /// several times faster than selection for windows of about 200 values.
    /// </summary>
    public static float MedianOfPowers(ReadOnlySpan<float> values)
    {
        const int resolution = 1 << 12; // of 2^23 steps per octave
        var bits = MemoryMarshal.Cast<float, int>(values);
        int low = int.MaxValue, high = 0;
        foreach (var b in bits)
        {
            low = Math.Min(low, b);
            high = Math.Max(high, b);
        }

        while (high - low > resolution)
        {
            var middle = low + (high - low) / 2;
            if (CountUpTo(bits, middle) > values.Length / 2) high = middle;
            else low = middle + 1;
        }

        return BitConverter.Int32BitsToSingle(high);
    }

    private static int CountUpTo(ReadOnlySpan<int> values, int limit)
    {
        var counts = Vector<int>.Zero;
        var limits = new Vector<int>(limit);
        var i = 0;
        for (; i <= values.Length - Vector<int>.Count; i += Vector<int>.Count)
            counts -= Vector.LessThanOrEqual(new Vector<int>(values[i..]), limits);
        var count = Vector.Sum(counts);
        for (; i < values.Length; i++)
            if (values[i] <= limit) count++;
        return count;
    }

    /// <summary>The k-th smallest value. Reorders <paramref name="values"/>.</summary>
    public static float Select(Span<float> values, int k)
    {
        int low = 0, high = values.Length - 1;
        while (low < high)
        {
            var pivot = values[k];
            int i = low, j = high;
            do
            {
                while (values[i] < pivot) i++;
                while (pivot < values[j]) j--;
                if (i > j) break;
                (values[i], values[j]) = (values[j], values[i]);
                i++;
                j--;
            } while (i <= j);

            if (j < k) low = i;
            if (k < i) high = j;
        }

        return values[k];
    }
}
