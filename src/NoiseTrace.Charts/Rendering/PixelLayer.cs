using SkiaSharp;

namespace NoiseTrace.Charts;

/// <summary>
/// A block of pixels that is edited on the CPU and drawn on any Skia canvas (GPU or software) without allocating in
/// steady state. Pixels are written into a pinned scratch buffer and copied into raster surfaces from there.
/// <para>
/// The layer is split into vertical tiles. Drawing a mutable raster surface makes Skia copy its pixels and, on a GPU
/// canvas, upload them as a new texture every time. A tile that has not changed for a couple of frames is therefore
/// frozen into an immutable image, whose texture Skia keeps. In a waterfall only the tile the newest column falls into
/// is copied and uploaded per frame, not the whole picture.
/// </para>
/// </summary>
internal sealed class PixelLayer : IDisposable
{
    private const int FreezeAfterDraws = 2;
    private readonly uint[] _scratch;
    private readonly SKImage _scratchImage;
    private readonly SKPaint _copy;
    private readonly Tile[] _tiles;
    private readonly int _tileWidth;

    /// <summary>Creates a transparent layer. <paramref name="tileWidth"/> matters only for layers that change a few columns at a time.</summary>
    public PixelLayer(int width, int height, int tileWidth = int.MaxValue)
    {
        Width = Math.Max(1, width);
        Height = Math.Max(1, height);
        _tileWidth = Math.Clamp(tileWidth, 1, Width);
        _scratch = GC.AllocateArray<uint>(Width * Height, pinned: true);
        unsafe
        {
            fixed (uint* p = _scratch)
                _scratchImage = SKImage.FromPixels(InfoFor(Width, Height), (IntPtr)p, Width * sizeof(uint));
        }

        _copy = new SKPaint { BlendMode = SKBlendMode.Src, IsAntialias = false };
        _tiles = new Tile[(Width + _tileWidth - 1) / _tileWidth];
        for (var i = 0; i < _tiles.Length; i++)
        {
            var tileLeft = i * _tileWidth;
            var surface = SKSurface.Create(InfoFor(Math.Min(_tileWidth, Width - tileLeft), Height))
                          ?? throw new InvalidOperationException("Could not create a raster surface.");
            surface.Canvas.Clear(SKColors.Transparent);
            _tiles[i] = new Tile(surface, tileLeft);
        }
    }

    public int Width { get; }

    public int Height { get; }

    /// <summary>Scratch pixels, row-major, premultiplied BGRA. Nothing is visible until uploaded.</summary>
    public Span<uint> Pixels => _scratch;

    /// <summary>Number of tiles that are currently frozen (tests).</summary>
    public int FrozenTiles => _tiles.Count(t => t.Frozen is not null);

    /// <summary>Copies the whole scratch buffer into the layer.</summary>
    public void Upload()
    {
        foreach (var tile in _tiles) tile.Edit().DrawImage(_scratchImage, -tile.Left, 0, _copy);
    }

    /// <summary>Copies scratch columns [<paramref name="x"/>, +<paramref name="count"/>) into the layer.</summary>
    public void UploadColumns(int x, int count)
    {
        var end = Math.Min(Width, x + count);
        while (x < end)
        {
            var tile = _tiles[x / _tileWidth];
            var stop = Math.Min(end, tile.Left + _tileWidth);
            tile.Edit().DrawImage(_scratchImage, new SKRect(x, 0, stop, Height),
                new SKRect(x - tile.Left, 0, stop - tile.Left, Height), SKSamplingOptions.Default, _copy);
            x = stop;
        }
    }

    /// <summary>Fills the layer with one colour.</summary>
    public void Clear(SKColor color)
    {
        foreach (var tile in _tiles) tile.Edit().Clear(color);
    }

    /// <summary>Draws the layer with its top-left corner at (<paramref name="x"/>, <paramref name="y"/>).</summary>
    public void Draw(SKCanvas canvas, float x, float y, SKPaint? paint = null)
    {
        foreach (var tile in _tiles) tile.Draw(canvas, x + tile.Left, y, paint);
    }

    /// <summary>Draws layer columns [<paramref name="sourceX"/>, +<paramref name="count"/>) at <paramref name="x"/>.</summary>
    public void DrawColumns(SKCanvas canvas, int sourceX, int count, float x, float y)
    {
        if (count <= 0) return;
        canvas.Save();
        canvas.ClipRect(new SKRect(x, y, x + count, y + Height));
        for (var i = sourceX / _tileWidth; i <= (sourceX + count - 1) / _tileWidth && i < _tiles.Length; i++)
            _tiles[i].Draw(canvas, x - sourceX + _tiles[i].Left, y, null);
        canvas.Restore();
    }

    /// <summary>Reads back one pixel of the layer (tests and hover read-outs).</summary>
    public uint ReadPixel(int x, int y)
    {
        if ((uint)x >= (uint)Width || (uint)y >= (uint)Height) return 0;
        var tile = _tiles[x / _tileWidth];
        using var pixmap = tile.Surface.PeekPixels();
        if (pixmap is null) return 0;
        unsafe
        {
            var row = (uint*)((byte*)pixmap.GetPixels() + (long)y * pixmap.RowBytes);
            return row[x - tile.Left];
        }
    }

    public void Dispose()
    {
        foreach (var tile in _tiles) tile.Dispose();
        _copy.Dispose();
        _scratchImage.Dispose();
    }

    private static SKImageInfo InfoFor(int width, int height) => new(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);

    private sealed class Tile(SKSurface surface, int left) : IDisposable
    {
        private int _drawsSinceEdit;

        public SKSurface Surface { get; } = surface;

        public int Left { get; } = left;

        public SKImage? Frozen { get; private set; }

        /// <summary>Returns the tile's canvas for writing. The frozen image goes first, so Skia need not copy the pixels.</summary>
        public SKCanvas Edit()
        {
            Frozen?.Dispose();
            Frozen = null;
            _drawsSinceEdit = 0;
            return Surface.Canvas;
        }

        public void Draw(SKCanvas canvas, float x, float y, SKPaint? paint)
        {
            if (Frozen is null && ++_drawsSinceEdit > FreezeAfterDraws) Frozen = Surface.Snapshot();
            if (Frozen is not null) canvas.DrawImage(Frozen, x, y, paint);
            else Surface.Draw(canvas, x, y, paint);
        }

        public void Dispose()
        {
            Frozen?.Dispose();
            Surface.Dispose();
        }
    }
}
