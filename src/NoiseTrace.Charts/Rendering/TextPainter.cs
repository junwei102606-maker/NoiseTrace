using System.Runtime.InteropServices;
using System.Text;
using SkiaSharp;

namespace NoiseTrace.Charts;

/// <summary>Text styles of the design system's type scale (sizes in device-independent pixels).</summary>
internal enum TextStyle
{
    /// <summary>11 px, weight 500: axis labels.</summary>
    Caption = 0,

    /// <summary>12 px, weight 400: legends, read-out tags, marker labels.</summary>
    Small = 1,

    /// <summary>12 px, weight 600: emphasised values inside legends and tags.</summary>
    SmallStrong = 2,

    /// <summary>13 px, weight 400.</summary>
    Body = 3,

    /// <summary>13 px, weight 600.</summary>
    Strong = 4,
}

internal enum TextAlign
{
    Left,
    Center,
    Right,
}

/// <summary>
/// Draws and measures short runs of text on a Skia canvas without allocating once its glyph caches are warm.
/// Each character is drawn from a cached single-glyph blob at its advance position, which also gives the option of
/// tabular (fixed-width) digits so changing numbers do not jitter. Characters missing from the primary typeface
/// (CJK) fall back per character through <see cref="ChartTypography"/>.
/// Not thread-safe: one instance belongs to one scene and is used under that scene's lock.
/// </summary>
internal sealed class TextPainter : IDisposable
{
    private const int StyleCount = 5;
    private static readonly float[] Sizes = [11f, 12f, 12f, 13f, 13f];

    private static readonly ChartFontWeight[] Weights =
    [
        ChartFontWeight.Medium, ChartFontWeight.Regular, ChartFontWeight.SemiBold, ChartFontWeight.Regular,
        ChartFontWeight.SemiBold,
    ];

    private readonly FontSlot?[] _slots = new FontSlot?[StyleCount];
    private SKPaint? _paint;
    private float _scale = 1f;
    private int _generation = -1;

    /// <summary>Sets the device scale (device pixels per DIP). Glyph caches are rebuilt when it changes.</summary>
    public void SetScale(float scale)
    {
        if (!(scale > 0) || !float.IsFinite(scale)) scale = 1f;
        var generation = ChartTypography.Generation;
        if (Math.Abs(scale - _scale) < 1e-4f && generation == _generation) return;
        _scale = scale;
        _generation = generation;
        ReleaseSlots();
    }

    /// <summary>Distance from the baseline up to the top of capital letters and digits, in pixels.</summary>
    public float CapHeight(TextStyle style) => Slot(style).CapHeight;

    /// <summary>Recommended line height in pixels (integer).</summary>
    public float LineHeight(TextStyle style) => Slot(style).LineHeight;

    /// <summary>Baseline that vertically centres digits and capitals on <paramref name="centerY"/> (snapped to a whole pixel).</summary>
    public float BaselineForCenter(TextStyle style, float centerY) =>
        MathF.Round(centerY + Slot(style).CapHeight / 2f);

    /// <summary>Baseline for text whose line box starts at <paramref name="top"/> (snapped to a whole pixel).</summary>
    public float BaselineForTop(TextStyle style, float top)
    {
        var slot = Slot(style);
        return MathF.Round(top + (slot.LineHeight + slot.CapHeight) / 2f);
    }

    /// <summary>Width of a run in pixels.</summary>
    public float Measure(ReadOnlySpan<char> text, TextStyle style, bool tabular = false)
    {
        var slot = Slot(style);
        var width = 0f;
        var i = 0;
        while (i < text.Length)
        {
            var codepoint = NextCodepoint(text, ref i);
            ref var glyph = ref slot.Glyph(codepoint);
            width += tabular && IsDigit(codepoint) ? slot.DigitAdvance : glyph.Advance;
        }

        return width;
    }

    /// <summary>
    /// Number of leading characters of <paramref name="text"/> that fit into <paramref name="maxWidth"/>.
    /// When the text has to be cut, room for an ellipsis is reserved (draw it with <see cref="DrawEllipsized"/>).
    /// </summary>
    public int FitLength(ReadOnlySpan<char> text, TextStyle style, float maxWidth)
    {
        if (Measure(text, style) <= maxWidth) return text.Length;
        var slot = Slot(style);
        var budget = maxWidth - slot.Glyph('\u2026').Advance;
        var width = 0f;
        var i = 0;
        while (i < text.Length)
        {
            var start = i;
            var codepoint = NextCodepoint(text, ref i);
            width += slot.Glyph(codepoint).Advance;
            if (width > budget) return start;
        }

        return text.Length;
    }

    /// <summary>Draws a run. <paramref name="x"/> is the left, centre or right of the run depending on <paramref name="align"/>; returns the run width.</summary>
    public float Draw(SKCanvas canvas, ReadOnlySpan<char> text, float x, float baseline, TextStyle style,
        SKColor color, TextAlign align = TextAlign.Left, bool tabular = false)
    {
        if (text.IsEmpty) return 0;
        var slot = Slot(style);
        var width = align == TextAlign.Left ? 0f : Measure(text, style, tabular);
        var pen = align switch
        {
            TextAlign.Center => x - width / 2f,
            TextAlign.Right => x - width,
            _ => x,
        };

        pen = MathF.Round(pen);
        var start = pen;
        var paint = _paint ??= new SKPaint { IsAntialias = true, Style = SKPaintStyle.Fill };
        paint.Color = color;
        var i = 0;
        while (i < text.Length)
        {
            var codepoint = NextCodepoint(text, ref i);
            ref var glyph = ref slot.Glyph(codepoint);
            if (tabular && IsDigit(codepoint))
            {
                if (glyph.Blob is not null)
                    canvas.DrawText(glyph.Blob, pen + (slot.DigitAdvance - glyph.Advance) / 2f, baseline, paint);
                pen += slot.DigitAdvance;
            }
            else
            {
                if (glyph.Blob is not null) canvas.DrawText(glyph.Blob, pen, baseline, paint);
                pen += glyph.Advance;
            }
        }

        return pen - start;
    }

    /// <summary>Draws a left-aligned run cut to <paramref name="maxWidth"/> with an ellipsis when it does not fit; returns the width drawn.</summary>
    public float DrawEllipsized(SKCanvas canvas, ReadOnlySpan<char> text, float x, float baseline, TextStyle style,
        SKColor color, float maxWidth)
    {
        var fit = FitLength(text, style, maxWidth);
        if (fit == text.Length) return Draw(canvas, text, x, baseline, style, color);
        if (fit <= 0) return 0;
        var width = Draw(canvas, text[..fit], x, baseline, style, color);
        ReadOnlySpan<char> ellipsis = ['\u2026'];
        return width + Draw(canvas, ellipsis, MathF.Round(x) + width, baseline, style, color);
    }

    public void Dispose()
    {
        ReleaseSlots();
        _paint?.Dispose();
        _paint = null;
    }

    private static bool IsDigit(int codepoint) => (uint)(codepoint - '0') <= 9;

    private static int NextCodepoint(ReadOnlySpan<char> text, ref int index)
    {
        var c = text[index++];
        if (char.IsHighSurrogate(c) && index < text.Length && char.IsLowSurrogate(text[index]))
            return char.ConvertToUtf32(c, text[index++]);
        return c;
    }

    private FontSlot Slot(TextStyle style)
    {
        var index = (int)style;
        return _slots[index] ??= new FontSlot(Weights[index], Sizes[index] * _scale);
    }

    private void ReleaseSlots()
    {
        for (var i = 0; i < _slots.Length; i++)
        {
            _slots[i]?.Dispose();
            _slots[i] = null;
        }
    }

    internal struct GlyphEntry
    {
        public SKTextBlob? Blob;
        public float Advance;
        public bool Ready;
    }

    private sealed class FontSlot : IDisposable
    {
        private readonly ChartFontWeight _weight;
        private readonly float _size;
        private readonly SKFont _primary;
        private readonly List<SKFont> _fallbacks = new(2);
        private readonly GlyphEntry[] _ascii = new GlyphEntry[128];
        private readonly Dictionary<int, GlyphEntry> _other = new();

        public FontSlot(ChartFontWeight weight, float size)
        {
            _weight = weight;
            _size = size;
            _primary = CreateFont(ChartTypography.GetPrimary(weight), size);
            _primary.GetFontMetrics(out var metrics);
            CapHeight = metrics.CapHeight > 0 ? metrics.CapHeight : -metrics.Ascent * 0.72f;
            LineHeight = MathF.Ceiling(size * 1.35f);
            var widest = 0f;
            for (var c = '0'; c <= '9'; c++) widest = MathF.Max(widest, Glyph(c).Advance);
            DigitAdvance = widest;
        }

        public float CapHeight { get; }

        public float LineHeight { get; }

        public float DigitAdvance { get; }

        public ref GlyphEntry Glyph(int codepoint)
        {
            if ((uint)codepoint < 128u)
            {
                ref var entry = ref _ascii[codepoint];
                if (!entry.Ready) Build(codepoint, ref entry);
                return ref entry;
            }

            ref var slot = ref CollectionsMarshal.GetValueRefOrAddDefault(_other, codepoint, out _);
            if (!slot.Ready) Build(codepoint, ref slot);
            return ref slot;
        }

        public void Dispose()
        {
            foreach (ref var entry in _ascii.AsSpan()) entry.Blob?.Dispose();
            foreach (var entry in _other.Values) entry.Blob?.Dispose();
            _other.Clear();
            Array.Clear(_ascii);
            foreach (var font in _fallbacks) font.Dispose();
            _fallbacks.Clear();
            _primary.Dispose();
        }

        private static SKFont CreateFont(SKTypeface typeface, float size) => new(typeface, size)
        {
            Subpixel = true,
            Edging = SKFontEdging.Antialias,
            Hinting = SKFontHinting.Slight,
        };

        private void Build(int codepoint, ref GlyphEntry entry)
        {
            entry.Ready = true;
            Span<char> chars = stackalloc char[2];
            var length = new Rune(Rune.IsValid(codepoint) ? codepoint : 0xFFFD).EncodeToUtf16(chars);
            var text = chars[..length];
            var font = _primary;
            if (codepoint > 0x20 && _primary.GetGlyph(codepoint) == 0) font = FallbackFor(codepoint) ?? _primary;
            entry.Advance = font.MeasureText(text);
            entry.Blob = codepoint <= 0x20 || codepoint == 0xA0 ? null : SKTextBlob.Create(text, font);
        }

        private SKFont? FallbackFor(int codepoint)
        {
            foreach (var existing in _fallbacks)
                if (existing.GetGlyph(codepoint) != 0) return existing;
            var typeface = ChartTypography.GetFallback(codepoint, _weight);
            if (typeface is null) return null;
            foreach (var existing in _fallbacks)
                if (ReferenceEquals(existing.Typeface, typeface)) return existing;
            var font = CreateFont(typeface, _size);
            _fallbacks.Add(font);
            return font;
        }
    }
}
