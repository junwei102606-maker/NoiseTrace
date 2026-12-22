using SkiaSharp;

namespace NoiseTrace.Reporting.Fonts;

internal enum HAlign { Left, Center, Right }

/// <summary>
/// Measures and draws single lines of mixed-script text with per-run font fallback.
/// One instance belongs to one rendering job: it caches <see cref="SKFont"/> objects and is not thread-safe.
/// </summary>
internal sealed class TextPainter : IDisposable
{
    private readonly FontResolver _fonts;
    private readonly Dictionary<(SKTypeface Typeface, float Size), SKFont> _cache = [];
    private readonly List<FontRun> _runs = [];
    private bool _disposed;

    public TextPainter(FontResolver? fonts = null) => _fonts = fonts ?? FontResolver.Shared;

    public FontResolver Fonts => _fonts;

    /// <summary>While set, <see cref="DrawRun"/> only notes which characters of each typeface would be drawn.</summary>
    public Dictionary<SKTypeface, HashSet<int>>? Usage { get; set; }

    /// <summary>Typefaces that <see cref="DrawRun"/> uses in place of the measured ones (reduced copies with the same metrics).</summary>
    public IReadOnlyDictionary<SKTypeface, SKTypeface>? Substitutes { get; set; }

    /// <summary>Draws text that is already known to fit one typeface.</summary>
    public void DrawRun(SKCanvas canvas, string text, SKTypeface typeface, float size, float x, float baseline, SKPaint paint)
    {
        if (Usage is not null)
        {
            if (!Usage.TryGetValue(typeface, out var codePoints)) Usage[typeface] = codePoints = [];
            foreach (var rune in text.EnumerateRunes()) codePoints.Add(rune.Value);
            return;
        }
        if (Substitutes is not null && Substitutes.TryGetValue(typeface, out var substitute)) typeface = substitute;
        canvas.DrawText(text, x, baseline, Font(typeface, size), paint);
    }

    /// <summary>A cached font object for the typeface at the size (owned by this painter).</summary>
    public SKFont Font(SKTypeface typeface, float size)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_cache.TryGetValue((typeface, size), out var font)) return font;
        font = new SKFont(typeface, size)
        {
            Subpixel = true,
            Edging = SKFontEdging.Antialias,
            Hinting = SKFontHinting.None,
            LinearMetrics = true,
        };
        _cache[(typeface, size)] = font;
        return font;
    }

    /// <summary>Distance from the baseline to the top (ascent) and bottom (descent) of the primary typeface, both positive.</summary>
    public (float Ascent, float Descent, float CapHeight) Metrics(float size, bool bold = false)
    {
        var metrics = Font(_fonts.Primary(bold), size).Metrics;
        var cap = metrics.CapHeight > 0 ? metrics.CapHeight : size * 0.72f;
        return (-metrics.Ascent, metrics.Descent, cap);
    }

    public float Measure(ReadOnlySpan<char> text, float size, bool bold = false)
    {
        if (text.IsEmpty) return 0;
        _runs.Clear();
        _fonts.Split(text, bold, _runs);
        var width = 0f;
        foreach (var run in _runs)
            width += Font(run.Typeface, size).MeasureText(text.Slice(run.Start, run.Length));
        return width;
    }

    /// <summary>Draws one line. <paramref name="x"/> is the left edge, centre or right edge according to <paramref name="align"/>; <paramref name="baseline"/> is the text baseline.</summary>
    public float Draw(SKCanvas canvas, ReadOnlySpan<char> text, float x, float baseline, float size, SKPaint paint,
        bool bold = false, HAlign align = HAlign.Left)
    {
        if (text.IsEmpty) return 0;
        _runs.Clear();
        _fonts.Split(text, bold, _runs);

        Span<float> widths = _runs.Count <= 32 ? stackalloc float[_runs.Count] : new float[_runs.Count];
        var total = 0f;
        for (var i = 0; i < _runs.Count; i++)
        {
            var run = _runs[i];
            widths[i] = Font(run.Typeface, size).MeasureText(text.Slice(run.Start, run.Length));
            total += widths[i];
        }

        var cursor = align switch
        {
            HAlign.Center => x - total / 2,
            HAlign.Right => x - total,
            _ => x,
        };
        for (var i = 0; i < _runs.Count; i++)
        {
            var run = _runs[i];
            canvas.DrawText(text.Slice(run.Start, run.Length).ToString(), cursor, baseline, Font(run.Typeface, size), paint);
            cursor += widths[i];
        }
        return total;
    }

    /// <summary>Shortens text with an ellipsis until it fits.</summary>
    public string Ellipsize(string text, float maxWidth, float size, bool bold = false)
    {
        if (string.IsNullOrEmpty(text) || Measure(text, size, bold) <= maxWidth) return text;
        const string ellipsis = "\u2026";
        var low = 0;
        var high = text.Length;
        while (low < high)
        {
            var mid = (low + high + 1) / 2;
            var cut = mid;
            if (cut > 0 && cut < text.Length && char.IsLowSurrogate(text[cut])) cut--;
            if (Measure(string.Concat(text.AsSpan(0, cut).TrimEnd(), ellipsis), size, bold) <= maxWidth) low = mid;
            else high = mid - 1;
        }
        if (low > 0 && low < text.Length && char.IsLowSurrogate(text[low])) low--;
        return low <= 0 ? ellipsis : string.Concat(text.AsSpan(0, low).TrimEnd(), ellipsis);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (var font in _cache.Values) font.Dispose();
        _cache.Clear();
    }
}
