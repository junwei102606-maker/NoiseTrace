using System.Reflection;
using System.Text;
using Avalonia.Platform;
using SkiaSharp;

namespace NoiseTrace.AssetGen;

/// <summary>
/// Draws the NoiseTrace mark (same geometry as <c>assets/brand/logo-mark.svg</c>) at every size the product needs,
/// packs the Windows icon, and writes the word-mark SVGs.
/// </summary>
internal static class BrandAssets
{
    // Brand colours (DESIGN.md section 8). The mark always uses the dark values, on any background.
    private static readonly SKColor Tile = SKColor.Parse("#101418");
    private static readonly SKColor TileBorder = SKColor.Parse("#232B32");
    private static readonly SKColor Trace = SKColor.Parse("#3FD9C1");

    private static readonly int[] PngSizes = [16, 20, 24, 32, 40, 48, 64, 128, 256, 512];
    private static readonly int[] IcoSizes = [16, 20, 24, 32, 40, 48, 64, 128, 256];
    private static readonly int[] AppPngSizes = [32, 64, 128, 256];

    /// <summary>
    /// Geometry of the mark in device pixels for one output size. Large sizes scale the canonical 256 grid; small
    /// sizes are hinted by hand: stems sit on whole pixels, the stroke is a whole number of pixels and the locator
    /// ring is drawn larger than scale so its hole survives.
    /// </summary>
    private readonly record struct MarkSpec(
        float TileRadius, float Stroke, float XLeft, float XRight, float YBottom, float YTop,
        float RingCy, float RingRadius, float RingStroke, bool Detail);

    private static MarkSpec SpecFor(int size) => size switch
    {
        //            tile  stroke  xL     xR     yBot   yTop   ringCy ringR ringStroke
        16 => new MarkSpec(3.5f, 2f, 5f, 11f, 11.5f, 5.5f, 4.75f, 1.5f, 1.5f, false),
        20 => new MarkSpec(4.5f, 2f, 6f, 14f, 14.5f, 6.5f, 5.75f, 2f, 1.5f, false),
        24 => new MarkSpec(5.25f, 2f, 7f, 17f, 17.5f, 7.5f, 6.75f, 2f, 1.5f, false),
        32 => new MarkSpec(7f, 3f, 9.5f, 22.5f, 23f, 10f, 9f, 2.5f, 2f, false),
        40 => new MarkSpec(8.75f, 3f, 11.5f, 28.5f, 28.5f, 12.5f, 11f, 3f, 2f, false),
        48 => new MarkSpec(10.5f, 4f, 14f, 34f, 34.5f, 15.5f, 13.5f, 3.5f, 2.5f, false),
        _ => Scaled(size),
    };

    private static MarkSpec Scaled(int size)
    {
        var s = size / 256f;
        return new MarkSpec(56 * s, 20 * s, 76 * s, 180 * s, 184 * s, 84 * s, 72 * s, 16 * s, 10 * s, true);
    }

    public static void Generate(string repositoryRoot, string? previewPath)
    {
        var brandDir = Path.Combine(repositoryRoot, "assets", "brand");
        var appAssets = Path.Combine(repositoryRoot, "src", "NoiseTrace.App", "Assets");
        Console.WriteLine("Brand assets:");

        var pngs = new Dictionary<int, byte[]>();
        var bitmaps = new Dictionary<int, SKBitmap>();
        try
        {
            foreach (var size in PngSizes)
            {
                bitmaps[size] = Render(size);
                pngs[size] = EncodePng(bitmaps[size]);
                Program.WriteIfChanged(Path.Combine(brandDir, $"logo-mark-{size}.png"), pngs[size]);
            }
            foreach (var size in AppPngSizes)
                Program.WriteIfChanged(Path.Combine(appAssets, "Brand", $"logo-mark-{size}.png"), pngs[size]);

            var ico = BuildIco(IcoSizes.Select(s => (s, bitmaps[s], pngs[s])).ToList());
            Program.WriteIfChanged(Path.Combine(brandDir, "noisetrace.ico"), ico);
            Program.WriteIfChanged(Path.Combine(appAssets, "noisetrace.ico"), ico);

            using var wordmark = Wordmark.Create();
            var dark = wordmark.ToSvg(noiseFill: "#E7EBEE", traceFill: "#3FD9C1", "for dark backgrounds");
            var light = wordmark.ToSvg(noiseFill: "#161A1E", traceFill: "#0B9C89", "for light backgrounds");
            Program.WriteIfChanged(Path.Combine(brandDir, "logo-wordmark.svg"), dark);
            Program.WriteIfChanged(Path.Combine(brandDir, "logo-wordmark-dark.svg"), dark);
            Program.WriteIfChanged(Path.Combine(brandDir, "logo-wordmark-light.svg"), light);

            if (previewPath is not null)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(previewPath))!);
                File.WriteAllBytes(previewPath, RenderPreview(bitmaps, wordmark));
                Console.WriteLine($"  preview    {previewPath}");
            }
        }
        finally
        {
            foreach (var bitmap in bitmaps.Values) bitmap.Dispose();
        }
    }

    // ------------------------------------------------------------------------------------------------ mark

    private static SKBitmap Render(int size)
    {
        var bitmap = new SKBitmap(new SKImageInfo(size, size, SKColorType.Bgra8888, SKAlphaType.Premul));
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Transparent);
        DrawMark(canvas, size);
        return bitmap;
    }

    /// <summary>Draws the mark into the square (0,0)-(size,size) of the canvas.</summary>
    public static void DrawMark(SKCanvas canvas, int size)
    {
        var spec = SpecFor(size);
        var scale = size / 256f;

        using var tilePaint = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Fill, Color = Tile };
        canvas.DrawRoundRect(new SKRect(0, 0, size, size), spec.TileRadius, spec.TileRadius, tilePaint);

        if (spec.Detail)
        {
            // Hairline edge so the tile does not melt into dark backgrounds (1 unit on the 256 grid, at least 1 px).
            var edge = Math.Max(1f, scale);
            using var borderPaint = new SKPaint
            {
                IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = edge, Color = TileBorder,
            };
            var inset = edge / 2;
            canvas.DrawRoundRect(new SKRect(inset, inset, size - inset, size - inset),
                spec.TileRadius - inset, spec.TileRadius - inset, borderPaint);
        }

        using var tracePaint = new SKPaint
        {
            IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = spec.Stroke, Color = Trace,
            StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round,
        };
        // The right stem ends where its round cap meets the centre line of the ring, as in the SVG (98 = 72 + 16 + 10).
        var stemEnd = spec.RingCy + spec.RingRadius + spec.Stroke / 2;
        using var trace = new SKPath();
        trace.MoveTo(spec.XLeft, spec.YBottom);
        trace.LineTo(spec.XLeft, spec.YTop);
        trace.LineTo(spec.XRight, spec.YBottom);
        trace.LineTo(spec.XRight, stemEnd);
        canvas.DrawPath(trace, tracePaint);

        using var ringPaint = new SKPaint
        {
            IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = spec.RingStroke, Color = Trace,
        };
        canvas.DrawCircle(spec.XRight, spec.RingCy, spec.RingRadius, ringPaint);

        if (spec.Detail)
            canvas.DrawCircle(spec.XLeft, spec.YBottom, 5 * scale, tilePaint);
    }

    private static byte[] EncodePng(SKBitmap bitmap)
    {
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    // ------------------------------------------------------------------------------------------------- ico

    /// <summary>
    /// Packs a Windows .ico. Sizes below 256 are stored as 32-bit DIBs with an AND mask (readable by every Windows
    /// component, including the resource compiler); 256 is stored as PNG, as Windows expects.
    /// </summary>
    private static byte[] BuildIco(IReadOnlyList<(int Size, SKBitmap Bitmap, byte[] Png)> images)
    {
        var payloads = images.Select(i => i.Size >= 256 ? i.Png : EncodeDib(i.Bitmap)).ToList();
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write((ushort)0);              // reserved
        writer.Write((ushort)1);              // type: icon
        writer.Write((ushort)images.Count);
        var offset = 6 + 16 * images.Count;
        for (var i = 0; i < images.Count; i++)
        {
            var size = images[i].Size;
            writer.Write((byte)(size >= 256 ? 0 : size));
            writer.Write((byte)(size >= 256 ? 0 : size));
            writer.Write((byte)0);            // palette colours
            writer.Write((byte)0);            // reserved
            writer.Write((ushort)1);          // planes
            writer.Write((ushort)32);         // bits per pixel
            writer.Write((uint)payloads[i].Length);
            writer.Write((uint)offset);
            offset += payloads[i].Length;
        }
        foreach (var payload in payloads) writer.Write(payload);
        writer.Flush();
        return stream.ToArray();
    }

    private static byte[] EncodeDib(SKBitmap bitmap)
    {
        int width = bitmap.Width, height = bitmap.Height;
        var maskStride = (width + 31) / 32 * 4;
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(40);                     // BITMAPINFOHEADER size
        writer.Write(width);
        writer.Write(height * 2);             // colour bitmap + mask
        writer.Write((ushort)1);
        writer.Write((ushort)32);
        writer.Write(0);                      // BI_RGB
        writer.Write(width * height * 4 + maskStride * height);
        writer.Write(0);
        writer.Write(0);
        writer.Write(0);
        writer.Write(0);
        for (var y = height - 1; y >= 0; y--)
        {
            for (var x = 0; x < width; x++)
            {
                var c = bitmap.GetPixel(x, y); // straight (non-premultiplied) alpha, as the format requires
                writer.Write(c.Blue);
                writer.Write(c.Green);
                writer.Write(c.Red);
                writer.Write(c.Alpha);
            }
        }
        var maskRow = new byte[maskStride];
        for (var y = height - 1; y >= 0; y--)
        {
            Array.Clear(maskRow);
            for (var x = 0; x < width; x++)
                if (bitmap.GetPixel(x, y).Alpha == 0)
                    maskRow[x / 8] |= (byte)(0x80 >> (x % 8));
            writer.Write(maskRow);
        }
        writer.Flush();
        return stream.ToArray();
    }

    // --------------------------------------------------------------------------------------------- preview

    /// <summary>QA sheet: small sizes enlarged with nearest-neighbour sampling, all sizes at 1:1, and the word-marks.</summary>
    private static byte[] RenderPreview(IReadOnlyDictionary<int, SKBitmap> bitmaps, Wordmark wordmark)
    {
        const int width = 1500, height = 900;
        using var surface = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
        var canvas = surface.Canvas;
        canvas.Clear(SKColor.Parse("#0E1114"));
        using var lightPaint = new SKPaint { Color = SKColor.Parse("#F4F5F7") };
        using var midPaint = new SKPaint { Color = SKColor.Parse("#5B6670") };
        canvas.DrawRect(new SKRect(0, 600, width, 750), lightPaint);
        canvas.DrawRect(new SKRect(0, 750, width, height), midPaint);

        // Row 1: enlarged x10 with hard pixels.
        var sampling = new SKSamplingOptions(SKFilterMode.Nearest);
        float x = 20;
        foreach (var size in new[] { 16, 20, 24, 32 })
        {
            using var image = SKImage.FromBitmap(bitmaps[size]);
            canvas.DrawImage(image, new SKRect(x, 20, x + size * 10, 20 + size * 10), sampling);
            x += size * 10 + 20;
        }
        x = 20;
        foreach (var size in new[] { 40, 48 })
        {
            using var image = SKImage.FromBitmap(bitmaps[size]);
            canvas.DrawImage(image, new SKRect(x, 350, x + size * 5, 350 + size * 5), sampling);
            x += size * 5 + 20;
        }

        // Rows on three backgrounds at 1:1.
        foreach (var top in new[] { 350f, 610f, 760f })
        {
            x = top == 350f ? 520 : 20;
            foreach (var size in PngSizes.Where(s => s <= 128))
            {
                using var image = SKImage.FromBitmap(bitmaps[size]);
                canvas.DrawImage(image, x, top);
                x += size + 16;
            }
        }

        canvas.Save();
        canvas.Translate(1000, 370);
        wordmark.Draw(canvas, SKColor.Parse("#E7EBEE"), Trace);
        canvas.Restore();
        canvas.Save();
        canvas.Translate(600, 640);
        wordmark.Draw(canvas, SKColor.Parse("#161A1E"), SKColor.Parse("#0B9C89"));
        canvas.Restore();
        canvas.Save();
        canvas.Translate(1000, 450);
        canvas.Scale(2);
        wordmark.Draw(canvas, SKColor.Parse("#E7EBEE"), Trace);
        canvas.Restore();

        using var snapshot = surface.Snapshot();
        using var data = snapshot.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    // -------------------------------------------------------------------------------------------- wordmark

    /// <summary>
    /// "NoiseTrace" set in Inter SemiBold next to the mark, converted to outlines so the SVG renders identically
    /// without the font installed. "Noise" and "Trace" are separate paths because they take different colours.
    /// </summary>
    private sealed class Wordmark : IDisposable
    {
        private const float Height = 64;          // the mark is drawn 64 x 64
        private const float FontSize = 36;
        private const float Gap = 16;             // between mark and text
        private const float Tracking = -0.012f;   // em; Inter reads tighter at display sizes
        private readonly SKPath _noise;
        private readonly SKPath _trace;

        private Wordmark(SKPath noise, SKPath trace, float width)
        {
            _noise = noise;
            _trace = trace;
            Width = width;
        }

        public float Width { get; }

        public static Wordmark Create()
        {
            var loader = new StandardAssetLoader(Assembly.Load("Avalonia.Fonts.Inter"));
            using var fontStream = loader.Open(new Uri("avares://Avalonia.Fonts.Inter/Assets/Inter-SemiBold.ttf"));
            using var memory = new MemoryStream();
            fontStream.CopyTo(memory);
            memory.Position = 0;
            using var typeface = SKTypeface.FromStream(memory)
                                 ?? throw new InvalidOperationException("Could not load Inter SemiBold.");
            using var font = new SKFont(typeface, FontSize)
            {
                Hinting = SKFontHinting.None, Subpixel = true, LinearMetrics = true, Edging = SKFontEdging.Antialias,
            };

            // Centre the capital height on the mark.
            var capHeight = font.Metrics.CapHeight > 0 ? font.Metrics.CapHeight : FontSize * 0.727f;
            var baseline = MathF.Round(Height / 2 + capHeight / 2, 2);
            var pen = Height + Gap;

            var noise = new SKPath();
            var trace = new SKPath();
            pen = Append(font, "Noise", noise, pen, baseline);
            pen = Append(font, "Trace", trace, pen, baseline);
            return new Wordmark(noise, trace, MathF.Ceiling(pen + 2));
        }

        private static float Append(SKFont font, string text, SKPath target, float pen, float baseline)
        {
            for (var i = 0; i < text.Length; i++)
            {
                var glyph = text[i].ToString();
                using var outline = font.GetTextPath(glyph, new SKPoint(pen, baseline));
                target.AddPath(outline);
                pen += font.MeasureText(glyph) + Tracking * FontSize;
                // Simple outlining ignores the font's kerning table; restore the one pair that shows ("Tr").
                if (text[i] == 'T' && i + 1 < text.Length && text[i + 1] == 'r') pen -= 0.045f * FontSize;
            }
            return pen;
        }

        public void Draw(SKCanvas canvas, SKColor noiseColor, SKColor traceColor)
        {
            DrawMark(canvas, (int)Height);
            using var paint = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Fill, Color = noiseColor };
            canvas.DrawPath(_noise, paint);
            paint.Color = traceColor;
            canvas.DrawPath(_trace, paint);
        }

        public string ToSvg(string noiseFill, string traceFill, string variant)
        {
            var w = Program.F(Width);
            var svg = new StringBuilder();
            svg.AppendLine($"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 {w} 64\" width=\"{w}\" height=\"64\" role=\"img\" aria-label=\"NoiseTrace\">");
            svg.AppendLine("  <!--");
            svg.AppendLine($"    NoiseTrace word-mark, {variant}. GENERATED by tools/NoiseTrace.AssetGen; do not edit by hand.");
            svg.AppendLine("    Mark: same geometry as logo-mark.svg. Text: \"NoiseTrace\" in Inter SemiBold (SIL OFL 1.1), converted to outlines.");
            svg.AppendLine("    Original artwork for the NoiseTrace project, MIT licensed with the rest of the repository.");
            svg.AppendLine("  -->");
            svg.AppendLine("  <g transform=\"scale(0.25)\">");
            svg.AppendLine("    <rect width=\"256\" height=\"256\" rx=\"56\" fill=\"#101418\"/>");
            svg.AppendLine("    <rect x=\"0.5\" y=\"0.5\" width=\"255\" height=\"255\" rx=\"55.5\" fill=\"none\" stroke=\"#232B32\"/>");
            svg.AppendLine("    <path d=\"M76 184 V84 L180 184 V98\" fill=\"none\" stroke=\"#3FD9C1\" stroke-width=\"20\" stroke-linecap=\"round\" stroke-linejoin=\"round\"/>");
            svg.AppendLine("    <circle cx=\"180\" cy=\"72\" r=\"16\" fill=\"none\" stroke=\"#3FD9C1\" stroke-width=\"10\"/>");
            svg.AppendLine("    <circle cx=\"76\" cy=\"184\" r=\"5\" fill=\"#101418\"/>");
            svg.AppendLine("  </g>");
            svg.AppendLine($"  <path fill=\"{noiseFill}\" d=\"{_noise.ToSvgPathData()}\"/>");
            svg.AppendLine($"  <path fill=\"{traceFill}\" d=\"{_trace.ToSvgPathData()}\"/>");
            svg.AppendLine("</svg>");
            return svg.ToString();
        }

        public void Dispose()
        {
            _noise.Dispose();
            _trace.Dispose();
        }
    }
}
