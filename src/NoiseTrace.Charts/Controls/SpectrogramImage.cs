using NoiseTrace.Core.Signal;
using SkiaSharp;

namespace NoiseTrace.Charts;

/// <summary>
/// Maps the pixel rows of a spectrogram to frequency bins. Row 0 is the top row (highest frequency). A row that
/// contains one or more bin centres takes the strongest of them, so narrow tones stay visible; a row that falls
/// between two bins interpolates linearly in dB.
/// </summary>
internal sealed class RowMap
{
    private Row[] _rows = [];
    private (FrequencyAxis Axis, int Rows, double BinHz, int Bins, SpectrogramSeries? Series) _key;

    public int Rows { get; private set; }

    /// <summary>Maps rows to evenly spaced FFT bins. Returns true when the mapping changed.</summary>
    public bool Configure(FrequencyAxis axis, int rows, double binHz, int bins)
    {
        var key = (axis, rows, binHz, bins, (SpectrogramSeries?)null);
        if (key == _key) return false;
        _key = key;
        FillLinear(axis, rows, bins, binHz);
        return true;
    }

    /// <summary>Maps rows to the logarithmically spaced rows of a recorded spectrogram. Returns true when the mapping changed.</summary>
    public bool Configure(FrequencyAxis axis, int rows, SpectrogramSeries series)
    {
        var key = (axis, rows, 0.0, 0, (SpectrogramSeries?)series);
        if (key == _key) return false;
        _key = key;
        Fill(axis, rows, series.Bins, series.HzToRow);
        return true;
    }

    // Separate method, so the closure is only allocated when the mapping really changes.
    private void FillLinear(FrequencyAxis axis, int rows, int bins, double binHz) => Fill(axis, rows, bins, hz => hz / binHz);

    private void Fill(FrequencyAxis axis, int rows, int bins, Func<double, double> toBin)
    {
        Rows = rows;
        if (_rows.Length < rows) _rows = new Row[rows];
        for (var r = 0; r < rows; r++)
        {
            var high = toBin(axis.FromUnit(1 - r / (double)rows));
            var low = toBin(axis.FromUnit(1 - (r + 1) / (double)rows));
            var first = (int)Math.Max(0, Math.Ceiling(low));
            var last = (int)Math.Ceiling(high) - 1; // a bin exactly on the upper edge belongs to the row above
            ref var row = ref _rows[r];
            if (last >= first)
            {
                row = first >= bins ? Row.Outside : new Row(first, Math.Min(last, bins - 1), 0f);
                continue;
            }

            var centre = Math.Max(0, (low + high) / 2);
            var below = (int)Math.Floor(centre);
            row = below + 1 >= bins
                ? below < bins ? new Row(below, below, 0f) : Row.Outside
                : new Row(below, -1, (float)(centre - below));
        }
    }

    /// <summary>Bins covered by a row (first to last inclusive); false when the row lies above the data's highest bin.</summary>
    public bool TryGetBins(int row, out int first, out int last)
    {
        var r = _rows[row];
        first = r.First;
        last = r.Last < 0 ? r.First + 1 : r.Last;
        return r.First >= 0;
    }

    /// <summary>Reduces a column of quantised levels to pixel rows; combines with <paramref name="rows"/> by maximum when <paramref name="merge"/> is set.</summary>
    public void Reduce(ReadOnlySpan<ushort> bins, Span<float> rows, bool merge)
    {
        for (var r = 0; r < Rows; r++)
        {
            var map = _rows[r];
            float value;
            if (map.First < 0)
            {
                value = float.NaN;
            }
            else if (map.Last < 0)
            {
                value = LevelCode.ToDb(bins[map.First]) * (1 - map.Fraction) + LevelCode.ToDb(bins[map.First + 1]) * map.Fraction;
            }
            else
            {
                var max = bins[map.First];
                for (var i = map.First + 1; i <= map.Last; i++)
                    if (bins[i] > max) max = bins[i];
                value = LevelCode.ToDb(max);
            }

            rows[r] = merge && !(value > rows[r]) && !float.IsNaN(rows[r]) ? rows[r] : value;
        }
    }

    /// <summary>The same reduction for the 8-bit levels of a recorded spectrogram; the result stays in 0..255, NaN above the data.</summary>
    public void Reduce(ReadOnlySpan<byte> bins, Span<float> rows)
    {
        for (var r = 0; r < Rows; r++)
        {
            var map = _rows[r];
            if (map.First < 0)
            {
                rows[r] = float.NaN;
            }
            else if (map.Last < 0)
            {
                rows[r] = bins[map.First] + (bins[map.First + 1] - bins[map.First]) * map.Fraction;
            }
            else
            {
                var max = bins[map.First];
                for (var i = map.First + 1; i <= map.Last; i++)
                    if (bins[i] > max) max = bins[i];
                rows[r] = max;
            }
        }
    }

    private readonly record struct Row(int First, int Last, float Fraction)
    {
        public static Row Outside => new(-1, -1, 0f);
    }
}

/// <summary>Levels stored as 16-bit codes: 0.01 dB steps from -400 dB, 0 = not measured.</summary>
internal static class LevelCode
{
    public static ushort FromDb(float db)
    {
        if (float.IsNaN(db)) return 0;
        return (ushort)Math.Clamp((db + 400f) * 100f + 0.5f, 1f, 65535f);
    }

    public static float ToDb(ushort code) => code == 0 ? float.NaN : code * 0.01f - 400f;
}

/// <summary>
/// Recent spectra kept for redrawing: a ring of time slots, each the maximum of the spectra that arrived during it.
/// Slots are never shorter than <see cref="SlotSeconds"/>, so the memory used is bounded whatever the analysis rate.
/// </summary>
internal sealed class WaterfallHistory
{
    /// <summary>Number of slots kept; also the finest time resolution of a full window.</summary>
    public const int Capacity = 2048;

    private readonly ushort[]?[] _columns = new ushort[]?[Capacity];
    private readonly double[] _times = new double[Capacity];
    private readonly bool[] _gapBefore = new bool[Capacity];
    private double _typicalInterval;
    private double _lastTime = double.NaN;

    public int BinCount { get; private set; }

    public double BinHz { get; private set; }

    /// <summary>Number of the oldest slot held.</summary>
    public long First { get; private set; }

    /// <summary>Number one past the newest slot.</summary>
    public long End { get; private set; }

    /// <summary>Shortest slot; set from the window length.</summary>
    public double SlotSeconds { get; set; }

    public bool IsEmpty => End == First;

    /// <summary>Time of the newest spectrum.</summary>
    public double LastTime => _lastTime;

    public void Clear()
    {
        First = End;
        _lastTime = double.NaN;
        _typicalInterval = 0;
    }

    /// <summary>Adds a spectrum; returns the number of the slot it went into.</summary>
    public long Add(ReadOnlySpan<float> db, double binHz, double time)
    {
        if (db.Length != BinCount || binHz != BinHz || time < _lastTime)
        {
            if (db.Length != BinCount) Array.Clear(_columns);
            BinCount = db.Length;
            BinHz = binHz;
            Clear();
        }

        var gap = false;
        if (!double.IsNaN(_lastTime))
        {
            var interval = time - _lastTime;
            gap = _typicalInterval > 0 && interval > Math.Max(0.35, 4 * _typicalInterval);
            if (!gap) _typicalInterval = _typicalInterval <= 0 ? interval : _typicalInterval + 0.1 * (interval - _typicalInterval);
        }

        _lastTime = time;
        if (!IsEmpty && !gap && time - _times[Index(End - 1)] < SlotSeconds)
        {
            var slot = _columns[Index(End - 1)]!;
            for (var i = 0; i < slot.Length; i++)
            {
                var code = LevelCode.FromDb(db[i]);
                if (code > slot[i]) slot[i] = code;
            }

            return End - 1;
        }

        var index = Index(End);
        var column = _columns[index] ??= new ushort[BinCount];
        for (var i = 0; i < column.Length; i++) column[i] = LevelCode.FromDb(db[i]);
        _times[index] = time;
        _gapBefore[index] = gap;
        End++;
        if (End - First > Capacity) First = End - Capacity;
        return End - 1;
    }

    public ReadOnlySpan<ushort> Column(long slot) => _columns[Index(slot)];

    public double TimeOf(long slot) => _times[Index(slot)];

    public bool HasGapBefore(long slot) => _gapBefore[Index(slot)];

    /// <summary>
    /// The slots a pixel column shows (pixel = time / <paramref name="secondsPerPixel"/>, rounded down): all slots that
    /// fall into it, or else the next later one, whose picture reaches back over it. False when there is no data there.
    /// </summary>
    public bool TryGetSlots(long pixel, double secondsPerPixel, out long first, out long last)
    {
        first = FirstAtOrAfter(pixel, secondsPerPixel);
        last = FirstAtOrAfter(pixel + 1, secondsPerPixel) - 1;
        if (last >= first) return true;
        last = first;
        return first < End && first > First && !HasGapBefore(first);
    }

    private long FirstAtOrAfter(long pixel, double secondsPerPixel)
    {
        long lo = First, hi = End;
        while (lo < hi)
        {
            var mid = (lo + hi) / 2;
            if (Math.Floor(TimeOf(mid) / secondsPerPixel) < pixel) lo = mid + 1;
            else hi = mid;
        }

        return lo;
    }

    private static int Index(long slot) => (int)(slot % Capacity);
}

/// <summary>
/// The scrolling picture of a waterfall. Pixel columns are numbered on an absolute time grid (column = time divided
/// by seconds per pixel, rounded down) and stored in a ring, so scrolling only moves the point where the ring is cut
/// into two blits; existing pixels are never redrawn.
/// </summary>
internal sealed class WaterfallImage : IDisposable
{
    /// <summary>Value of <see cref="Newest"/> while the picture is empty.</summary>
    public const long None = long.MinValue;

    private readonly RowMap _rowMap = new();
    private PixelLayer? _layer;
    private float[] _rows = [];
    private Colormap? _colormap;
    private float _floor;
    private float _ceiling;
    private double _secondsPerPixel;
    private bool _dirty = true;

    public int Width => _layer?.Width ?? 0;

    public int Height => _layer?.Height ?? 0;

    /// <summary>Absolute number of the newest pixel column, or <see cref="None"/>.</summary>
    public long Newest { get; private set; } = None;

    public double SecondsPerPixel => _secondsPerPixel;

    public RowMap RowMap => _rowMap;

    /// <summary>Applies size, mapping and colours; marks the picture for a full rebuild when any of them changed.</summary>
    public void Configure(int width, int height, FrequencyAxis axis, double binHz, int bins, double secondsPerPixel,
        Colormap colormap, float floorDb, float ceilingDb)
    {
        if (_layer is null || _layer.Width != width || _layer.Height != height)
        {
            _layer?.Dispose();
            _layer = new PixelLayer(width, height, tileWidth: 128);
            _rows = new float[height];
            _dirty = true;
        }

        _dirty |= _rowMap.Configure(axis, height, binHz, bins);
        if (secondsPerPixel == _secondsPerPixel && ReferenceEquals(colormap, _colormap) && floorDb == _floor &&
            ceilingDb == _ceiling) return;
        _secondsPerPixel = secondsPerPixel;
        _colormap = colormap;
        _floor = floorDb;
        _ceiling = ceilingDb;
        _dirty = true;
    }

    public void Invalidate() => _dirty = true;

    /// <summary>Brings the picture up to date after slots from <paramref name="firstChanged"/> on were added or extended.</summary>
    public void Update(WaterfallHistory history, long firstChanged)
    {
        if (_layer is null) return;
        if (_dirty || firstChanged < history.First) Rebuild(history);
        else
            for (var slot = firstChanged; slot < history.End; slot++) Append(history, slot, upload: true);
    }

    /// <summary>Draws the ring as two blits; the newest column ends at the right edge.</summary>
    public void Draw(SKCanvas canvas, float left, float top)
    {
        if (_layer is null || Newest == None) return;
        var cut = RingIndex(Newest + 1);
        _layer.DrawColumns(canvas, cut, _layer.Width - cut, left, top);
        _layer.DrawColumns(canvas, 0, cut, left + _layer.Width - cut, top);
    }

    /// <summary>Reads a displayed pixel: <paramref name="column"/> 0 is the left edge of the picture (tests).</summary>
    public uint ReadPixel(int column, int row)
    {
        if (_layer is null || Newest == None) return 0;
        return _layer.ReadPixel(RingIndex(Newest - _layer.Width + 1 + column), row);
    }

    public void Dispose()
    {
        _layer?.Dispose();
        _layer = null;
        _dirty = true;
        Newest = None;
    }

    private int RingIndex(long column)
    {
        var index = (int)(column % _layer!.Width);
        return index < 0 ? index + _layer.Width : index;
    }

    private void Rebuild(WaterfallHistory history)
    {
        _dirty = false;
        _layer!.Pixels.Clear();
        Newest = None;
        if (!history.IsEmpty)
        {
            var oldest = (long)Math.Floor(history.LastTime / _secondsPerPixel) - _layer.Width;
            var slot = history.First;
            // Skip what has scrolled out; start one slot early because a slot's picture reaches back to its predecessor.
            while (slot < history.End - 1 && Math.Floor(history.TimeOf(slot + 1) / _secondsPerPixel) < oldest) slot++;
            for (; slot < history.End; slot++) Append(history, slot, upload: false);
        }

        _layer.Upload();
    }

    private void Append(WaterfallHistory history, long slot, bool upload)
    {
        var column = (long)Math.Floor(history.TimeOf(slot) / _secondsPerPixel);
        var merge = column <= Newest;
        _rowMap.Reduce(history.Column(slot), _rows, merge);
        var width = _layer!.Width;
        if (merge || Newest == None)
        {
            if (!merge && upload) _layer.Clear(SKColors.Transparent);
            Newest = Math.Max(Newest, column);
            Write(Newest, blank: false, upload);
            return;
        }

        // Pixels between the previous spectrum and this one show this one (its window reaches back in time), unless
        // data is missing there, which stays visibly empty.
        var blank = history.HasGapBefore(slot);
        for (var p = Math.Max(Newest + 1, column - width + 1); p <= column; p++) Write(p, blank && p < column, upload);
        Newest = column;
    }

    private void Write(long column, bool blank, bool upload)
    {
        var layer = _layer!;
        var x = RingIndex(column);
        var pixels = layer.Pixels;
        var table = _colormap!.Table;
        var scale = 255f / MathF.Max(_ceiling - _floor, 0.001f);
        for (int r = 0, i = x; r < layer.Height; r++, i += layer.Width)
        {
            var value = _rows[r];
            pixels[i] = blank || float.IsNaN(value) ? 0u : table[(int)Math.Clamp((value - _floor) * scale, 0f, 255f)];
        }

        if (upload) layer.UploadColumns(x, 1);
    }
}

/// <summary>The colour legend of a spectrogram or heat map: a vertical strip, floor at the bottom.</summary>
internal sealed class ColorStrip : IDisposable
{
    private PixelLayer? _layer;
    private Colormap? _colormap;

    public void Draw(SKCanvas canvas, float left, float top, int width, int height, Colormap colormap)
    {
        if (width <= 0 || height <= 0) return;
        if (_layer is null || _layer.Width != width || _layer.Height != height || !ReferenceEquals(_colormap, colormap))
        {
            _layer?.Dispose();
            _layer = new PixelLayer(width, height);
            _colormap = colormap;
            for (var y = 0; y < height; y++)
                _layer.Pixels.Slice(y * width, width).Fill(colormap[(height - 1 - y) * 255 / Math.Max(1, height - 1)]);
            _layer.Upload();
        }

        _layer.Draw(canvas, left, top);
    }

    public void Dispose()
    {
        _layer?.Dispose();
        _layer = null;
    }
}
