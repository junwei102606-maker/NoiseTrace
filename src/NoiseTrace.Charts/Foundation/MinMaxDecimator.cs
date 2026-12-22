namespace NoiseTrace.Charts;

/// <summary>
/// Reduces a long series to at most two points per pixel column while keeping every column's minimum and maximum,
/// so a decimated trace looks the same as drawing every sample (peaks and dips never disappear) but costs a few
/// thousand line segments instead of millions.
/// <para>
/// Output is a polyline as parallel x/y arrays: x in pixels, y still in data units. A point whose y is NaN marks a
/// gap (the input contained NaN there); the line must be broken at such points. Per column the two extreme samples
/// are emitted in their original order; a column holding a single sample keeps that sample's exact x.
/// </para>
/// Pure functions, no allocation.
/// </summary>
public static class MinMaxDecimator
{
    /// <summary>Upper bound of points written for a plot of <paramref name="pixelWidth"/> columns: two per column plus slack for gaps.</summary>
    public static int RequiredCapacity(int pixelWidth) => Math.Max(0, pixelWidth) * 3 + 16;

    /// <summary>Decimates evenly spaced samples: sample <c>i</c> sits at pixel <c>firstPixel + i * pixelsPerSample</c>.</summary>
    /// <param name="values">The samples; NaN marks a gap.</param>
    /// <param name="firstPixel">Pixel position of the first sample.</param>
    /// <param name="pixelsPerSample">Distance between samples in pixels (must be positive).</param>
    /// <param name="outX">Receives pixel positions.</param>
    /// <param name="outY">Receives values (NaN for gap markers).</param>
    /// <returns>Number of points written (limited by the output capacity).</returns>
    public static int Reduce(ReadOnlySpan<float> values, double firstPixel, double pixelsPerSample, Span<float> outX,
        Span<float> outY) =>
        ReduceCore(new UniformPositions(firstPixel, pixelsPerSample), values, outX, outY);

    /// <summary>Decimates samples whose pixel positions are given explicitly (must not decrease).</summary>
    /// <param name="pixels">Pixel position of each sample, same length as <paramref name="values"/>.</param>
    /// <param name="values">The samples; NaN marks a gap.</param>
    /// <param name="outX">Receives pixel positions.</param>
    /// <param name="outY">Receives values (NaN for gap markers).</param>
    /// <returns>Number of points written.</returns>
    public static int Reduce(ReadOnlySpan<float> pixels, ReadOnlySpan<float> values, Span<float> outX,
        Span<float> outY)
    {
        if (pixels.Length < values.Length) throw new ArgumentException("One position per value is required.", nameof(pixels));
        return ReduceCore(new ExplicitPositions(pixels), values, outX, outY);
    }

    /// <summary>Decimates time-stamped samples: a sample at time <c>t</c> sits at pixel <c>(t - timeAtPixelZero) * pixelsPerSecond</c>.</summary>
    /// <param name="times">Sample times, non-decreasing, same length as <paramref name="values"/>.</param>
    /// <param name="values">The samples; NaN marks a gap.</param>
    /// <param name="timeAtPixelZero">Time shown at pixel 0.</param>
    /// <param name="pixelsPerSecond">Horizontal scale (must be positive).</param>
    /// <param name="outX">Receives pixel positions.</param>
    /// <param name="outY">Receives values (NaN for gap markers).</param>
    /// <returns>Number of points written.</returns>
    public static int Reduce(ReadOnlySpan<double> times, ReadOnlySpan<float> values, double timeAtPixelZero,
        double pixelsPerSecond, Span<float> outX, Span<float> outY)
    {
        if (times.Length < values.Length) throw new ArgumentException("One time per value is required.", nameof(times));
        return ReduceCore(new TimePositions(times, timeAtPixelZero, pixelsPerSecond), values, outX, outY);
    }

    /// <summary>
    /// Computes the envelope of a series: one point per occupied pixel column with the column's minimum and maximum.
    /// A column holding a single sample keeps that sample's exact x. Gaps (NaN input) produce one point that is NaN
    /// throughout.
    /// </summary>
    /// <param name="pixels">Pixel position of each sample (must not decrease), same length as <paramref name="values"/>.</param>
    /// <param name="values">The samples; NaN marks a gap.</param>
    /// <param name="outX">Receives pixel positions.</param>
    /// <param name="outMin">Receives column minima.</param>
    /// <param name="outMax">Receives column maxima.</param>
    /// <returns>Number of points written (limited by the output capacity; <see cref="RequiredCapacity"/> is enough).</returns>
    public static int Envelope(ReadOnlySpan<float> pixels, ReadOnlySpan<float> values, Span<float> outX,
        Span<float> outMin, Span<float> outMax)
    {
        if (pixels.Length < values.Length) throw new ArgumentException("One position per value is required.", nameof(pixels));
        var capacity = Math.Min(outX.Length, Math.Min(outMin.Length, outMax.Length));
        var written = 0;
        var i = 0;
        while (i < values.Length && written < capacity)
        {
            var value = values[i];
            if (float.IsNaN(value))
            {
                if (written > 0 && !float.IsNaN(outX[written - 1]))
                {
                    outX[written] = outMin[written] = outMax[written] = float.NaN;
                    written++;
                }

                i++;
                continue;
            }

            var column = MathF.Floor(pixels[i]);
            var start = i;
            float min = value, max = value;
            for (i++; i < values.Length; i++)
            {
                var next = values[i];
                if (float.IsNaN(next) || pixels[i] >= column + 1) break;
                if (next < min) min = next;
                if (next > max) max = next;
            }

            outX[written] = i - start == 1 ? pixels[start] : column + 0.5f;
            outMin[written] = min;
            outMax[written++] = max;
        }

        return written;
    }

    private static int ReduceCore<TPositions>(TPositions positions, ReadOnlySpan<float> values, Span<float> outX,
        Span<float> outY)
        where TPositions : struct, IPositions, allows ref struct
    {
        var capacity = Math.Min(outX.Length, outY.Length);
        var written = 0;
        var column = 0;
        var inColumn = 0;
        float min = 0, max = 0, singleX = 0;
        int minIndex = 0, maxIndex = 0;

        for (var i = 0; i < values.Length; i++)
        {
            var value = values[i];
            if (float.IsNaN(value))
            {
                if (!Flush(outX, outY, capacity, ref written, column, inColumn, min, max, minIndex, maxIndex, singleX))
                    return written;
                inColumn = 0;
                if (written > 0 && !float.IsNaN(outY[written - 1]))
                {
                    if (written >= capacity) return written;
                    outX[written] = float.NaN;
                    outY[written++] = float.NaN;
                }

                continue;
            }

            var x = positions.At(i);
            var c = (int)MathF.Floor(x);
            if (inColumn > 0 && c == column)
            {
                if (value < min)
                {
                    min = value;
                    minIndex = i;
                }
                else if (value > max)
                {
                    max = value;
                    maxIndex = i;
                }

                inColumn++;
                continue;
            }

            if (!Flush(outX, outY, capacity, ref written, column, inColumn, min, max, minIndex, maxIndex, singleX))
                return written;
            column = c;
            inColumn = 1;
            min = max = value;
            minIndex = maxIndex = i;
            singleX = x;
        }

        Flush(outX, outY, capacity, ref written, column, inColumn, min, max, minIndex, maxIndex, singleX);
        return written;
    }

    private static bool Flush(Span<float> outX, Span<float> outY, int capacity, ref int written, int column,
        int inColumn, float min, float max, int minIndex, int maxIndex, float singleX)
    {
        if (inColumn == 0) return true;
        if (inColumn == 1 || min == max)
        {
            if (written >= capacity) return false;
            outX[written] = inColumn == 1 ? singleX : column + 0.5f;
            outY[written++] = min;
            return true;
        }

        if (written + 2 > capacity) return false;
        var x = column + 0.5f;
        var minFirst = minIndex < maxIndex;
        outX[written] = x;
        outY[written++] = minFirst ? min : max;
        outX[written] = x;
        outY[written++] = minFirst ? max : min;
        return true;
    }

    private interface IPositions
    {
        float At(int index);
    }

    private readonly struct UniformPositions(double first, double step) : IPositions
    {
        public float At(int index) => (float)(first + index * step);
    }

    private readonly ref struct ExplicitPositions(ReadOnlySpan<float> pixels) : IPositions
    {
        private readonly ReadOnlySpan<float> _pixels = pixels;

        public float At(int index) => _pixels[index];
    }

    private readonly ref struct TimePositions(ReadOnlySpan<double> times, double origin, double scale) : IPositions
    {
        private readonly ReadOnlySpan<double> _times = times;

        public float At(int index) => (float)((_times[index] - origin) * scale);
    }
}
