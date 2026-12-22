using NoiseTrace.Core;

namespace NoiseTrace.Dsp.Internal;

/// <summary>
/// Looks for the footprint of noise suppression by spectral gating: single time-frequency cells that are switched on or
/// off independently of their neighbours ("musical noise"). In blocks of two seconds every cell is compared with the
/// median level of its frequency and with the common level of its moment, so steady tones, level changes and broadband
/// clicks cancel out. What remains in natural noise follows the known scatter of noise spectra, in which cells 12 dB
/// above the median occur about once in 60 000 and cells 25 dB below about twice in 1000.
/// </summary>
internal sealed class SpectralGateDetector
{
    private const double BlockSeconds = 2;
    private const double LowHz = 300;
    private const float IslandDb = 12;
    private const float HoleDb = -25;
    private const float NeighbourHighDb = 8;
    private const float NeighbourNormalDb = -8;
    private const int TimeReach = 3;
    private const int BinReach = 6;

    private readonly int _firstBin;
    private readonly int _bins;
    private readonly int _frames;
    private readonly float[] _level;    // [frame * bins + bin]
    private readonly float[] _scratch;
    private int _filled;

    public SpectralGateDetector(int bins, double binHz, double frameSeconds)
    {
        _firstBin = (int)Math.Ceiling(LowHz / binHz);
        _bins = (int)(0.9 * (bins - 1)) - _firstBin;
        _frames = (int)(BlockSeconds / frameSeconds);
        _level = new float[_frames * _bins];
        _scratch = new float[Math.Max(_frames, _bins)];
    }

    /// <summary>Cells examined since the last <see cref="TakeCounts"/>.</summary>
    public long Cells { get; private set; }
    /// <summary>Isolated cells far above their surroundings.</summary>
    public long Islands { get; private set; }
    /// <summary>Isolated cells far below their surroundings.</summary>
    public long Holes { get; private set; }

    public void TakeCounts(out long cells, out long islands, out long holes)
    {
        (cells, islands, holes) = (Cells, Islands, Holes);
        Cells = Islands = Holes = 0;
    }

    public void Break() => _filled = 0;

    /// <summary>Adds a spectrum in dB.</summary>
    public void Add(ReadOnlySpan<float> db)
    {
        db.Slice(_firstBin, _bins).CopyTo(_level.AsSpan(_filled * _bins));
        if (++_filled < _frames) return;
        _filled = 0;
        Examine();
    }

    private void Examine()
    {
        for (var k = 0; k < _bins; k++)
        {
            for (var t = 0; t < _frames; t++) _scratch[t] = _level[t * _bins + k];
            var median = OrderStatistics.Median(_scratch.AsSpan(0, _frames));
            for (var t = 0; t < _frames; t++) _level[t * _bins + k] -= median;
        }

        for (var t = 0; t < _frames; t++)
        {
            var row = _level.AsSpan(t * _bins, _bins);
            row.CopyTo(_scratch);
            var median = OrderStatistics.Median(_scratch.AsSpan(0, _bins));
            for (var k = 0; k < _bins; k++) row[k] -= median;
        }

        for (var t = TimeReach; t < _frames - TimeReach; t++)
        {
            var row = _level.AsSpan(t * _bins, _bins);
            var earlier = _level.AsSpan((t - TimeReach) * _bins, _bins);
            var later = _level.AsSpan((t + TimeReach) * _bins, _bins);
            for (var k = BinReach; k < _bins - BinReach; k++)
            {
                if (row[k] > IslandDb)
                {
                    if (row[k - BinReach] < NeighbourHighDb && row[k + BinReach] < NeighbourHighDb &&
                        AllBelow(earlier, k) && AllBelow(later, k)) Islands++;
                }
                else if (row[k] < HoleDb && row[k - TimeReach] > NeighbourNormalDb && row[k + TimeReach] > NeighbourNormalDb)
                {
                    Holes++;
                }
            }

            Cells += _bins - 2 * BinReach;
        }
    }

    private static bool AllBelow(ReadOnlySpan<float> row, int k)
    {
        foreach (var value in row.Slice(k - BinReach, 2 * BinReach + 1))
            if (value >= NeighbourHighDb) return false;
        return true;
    }
}
