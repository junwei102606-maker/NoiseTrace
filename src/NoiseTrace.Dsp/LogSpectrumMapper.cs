using NoiseTrace.Core.Signal;

namespace NoiseTrace.Dsp;

/// <summary>
/// Maps FFT bins to display columns that are evenly spaced on a logarithmic or linear frequency axis. A column that
/// contains bin centres shows their maximum, so a narrow peak never disappears; a column finer than the bin spacing is
/// interpolated between its neighbouring bins. Columns above the last bin are NaN (nothing was measured there).
/// <para>Immutable after construction; <see cref="Map"/> may be called from several threads.</para>
/// </summary>
public sealed class LogSpectrumMapper
{
    private readonly int[] _first;
    private readonly int[] _end;          // exclusive; equal to _first when interpolating
    private readonly float[] _fraction;   // position between _first and _first + 1 when interpolating, NaN = outside

    /// <summary>Precomputes the mapping.</summary>
    /// <param name="binCount">Number of input bins, N / 2 + 1.</param>
    /// <param name="binHz">Frequency spacing of the bins.</param>
    /// <param name="columns">Number of output columns.</param>
    /// <param name="minHz">Frequency at the left edge of column 0 (must be positive on a logarithmic axis).</param>
    /// <param name="maxHz">Frequency at the right edge of the last column.</param>
    /// <param name="scale">Axis type.</param>
    public LogSpectrumMapper(int binCount, double binHz, int columns, double minHz, double maxHz,
        FrequencyScale scale = FrequencyScale.Logarithmic)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(binCount, 2);
        ArgumentOutOfRangeException.ThrowIfLessThan(columns, 1);
        if (!(binHz > 0)) throw new ArgumentOutOfRangeException(nameof(binHz));
        if (!(minHz >= 0) || (scale == FrequencyScale.Logarithmic && minHz <= 0))
            throw new ArgumentOutOfRangeException(nameof(minHz), minHz, "A logarithmic axis must start above 0 Hz.");
        if (!(maxHz > minHz) || double.IsInfinity(maxHz)) throw new ArgumentOutOfRangeException(nameof(maxHz));

        BinCount = binCount;
        Columns = columns;
        MinHz = minHz;
        MaxHz = maxHz;
        Scale = scale;
        _first = new int[columns];
        _end = new int[columns];
        _fraction = new float[columns];

        for (var c = 0; c < columns; c++)
        {
            var first = (int)Math.Max(0, Math.Ceiling(HzAt(c) / binHz - 1e-9));
            var end = (int)Math.Min(binCount, Math.Ceiling(HzAt(c + 1) / binHz - 1e-9));
            if (end > first)
            {
                _first[c] = first;
                _end[c] = end;
                continue;
            }

            var position = HzAt(c + 0.5) / binHz;
            var below = (int)position;
            if (below >= binCount - 1)
            {
                _first[c] = _end[c] = binCount - 1;
                _fraction[c] = position <= binCount - 1 ? 0 : float.NaN;
                continue;
            }

            _first[c] = _end[c] = below;
            _fraction[c] = (float)(position - below);
        }
    }

    /// <summary>Number of input bins expected by <see cref="Map"/>.</summary>
    public int BinCount { get; }

    /// <summary>Number of output columns.</summary>
    public int Columns { get; }

    /// <summary>Left edge of the axis.</summary>
    public double MinHz { get; }

    /// <summary>Right edge of the axis.</summary>
    public double MaxHz { get; }

    /// <summary>Axis type.</summary>
    public FrequencyScale Scale { get; }

    /// <summary>
    /// Frequency at a horizontal position measured in columns: c is the left edge of column c, c + 0.5 its centre.
    /// </summary>
    public double HzAt(double column) => Scale == FrequencyScale.Logarithmic
        ? MinHz * Math.Pow(MaxHz / MinHz, column / Columns)
        : MinHz + (MaxHz - MinHz) * column / Columns;

    /// <summary>Inverse of <see cref="HzAt"/>.</summary>
    public double ColumnAt(double hz) => Scale == FrequencyScale.Logarithmic
        ? Math.Log(hz / MinHz) / Math.Log(MaxHz / MinHz) * Columns
        : (hz - MinHz) / (MaxHz - MinHz) * Columns;

    /// <summary>Maps one spectrum (dB values) to columns.</summary>
    public void Map(ReadOnlySpan<float> binsDb, Span<float> columnsDb)
    {
        if (binsDb.Length != BinCount) throw new ArgumentException("Unexpected number of bins.", nameof(binsDb));
        if (columnsDb.Length < Columns) throw new ArgumentException("The destination is too short.", nameof(columnsDb));
        for (var c = 0; c < _first.Length; c++)
        {
            var first = _first[c];
            var end = _end[c];
            if (end > first)
            {
                var max = binsDb[first];
                for (var i = first + 1; i < end; i++) max = MathF.Max(max, binsDb[i]);
                columnsDb[c] = max;
            }
            else if (_fraction[c] == 0)
            {
                columnsDb[c] = binsDb[first];
            }
            else if (float.IsNaN(_fraction[c]))
            {
                columnsDb[c] = float.NaN;
            }
            else
            {
                columnsDb[c] = binsDb[first] + (binsDb[first + 1] - binsDb[first]) * _fraction[c];
            }
        }
    }
}
