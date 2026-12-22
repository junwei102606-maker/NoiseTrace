using Avalonia.Media;
using SkiaSharp;

namespace NoiseTrace.Charts;

/// <summary>Font weights the charts use (design scale: Caption 11/500, Small 12/400, Body 13/400, Strong 13/600).</summary>
internal enum ChartFontWeight
{
    Regular = 0,
    Medium = 1,
    SemiBold = 2,
}

/// <summary>
/// The typefaces charts draw text with. Charts render text through Skia directly (so a frame allocates nothing),
/// which means Avalonia's font fallback is not available; this class provides the equivalent: a primary typeface for
/// Latin text and numbers, a Simplified-Chinese typeface for CJK, and a per-character system lookup for anything else.
/// <para>
/// By default the primary typeface is taken from the application's font (the font family inherited by the first
/// chart that is attached, normally Inter) and the CJK typeface is the first installed one of Microsoft YaHei UI,
/// Microsoft YaHei, PingFang SC, Noto Sans CJK SC, Noto Sans SC, Source Han Sans SC. Call <see cref="Configure"/> to
/// override, for example when rendering without an Avalonia application.
/// </para>
/// Thread-safe.
/// </summary>
public static class ChartTypography
{
    private static readonly string[] CjkFamilies =
    [
        "Microsoft YaHei UI", "Microsoft YaHei", "PingFang SC", "Noto Sans CJK SC", "Noto Sans SC",
        "Source Han Sans SC", "WenQuanYi Micro Hei",
    ];

    private static readonly string[] LatinFamilies = ["Inter", "Segoe UI", "Helvetica Neue", "Arial", "DejaVu Sans"];
    private static readonly string[] ChineseLanguages = ["zh-Hans", "zh-CN", "zh"];

    private static readonly Lock Gate = new();
    private static readonly SKTypeface?[] Primary = new SKTypeface?[3];
    private static readonly SKTypeface?[] Cjk = new SKTypeface?[3];
    private static readonly Dictionary<(int Block, int Weight), SKTypeface?> BlockFallbacks = new();
    private static bool _primaryResolved;
    private static bool _cjkResolved;
    private static int _generation;

    /// <summary>Incremented whenever the typefaces change, so text caches can rebuild.</summary>
    internal static int Generation => Volatile.Read(ref _generation);

    /// <summary>
    /// Sets the typefaces explicitly. Pass <see langword="null"/> for a slot to keep automatic selection.
    /// The typefaces must stay alive for as long as charts are in use; the charts never dispose them.
    /// </summary>
    /// <param name="regular">Latin typeface, weight 400.</param>
    /// <param name="medium">Latin typeface, weight 500 (axis labels).</param>
    /// <param name="semiBold">Latin typeface, weight 600 (emphasised values).</param>
    /// <param name="cjk">Typeface used for characters the Latin typeface lacks (Simplified Chinese).</param>
    public static void Configure(SKTypeface? regular, SKTypeface? medium = null, SKTypeface? semiBold = null,
        SKTypeface? cjk = null)
    {
        lock (Gate)
        {
            if (regular is not null)
            {
                Primary[0] = regular;
                Primary[1] = medium ?? regular;
                Primary[2] = semiBold ?? medium ?? regular;
                _primaryResolved = true;
            }

            if (cjk is not null)
            {
                Cjk[0] = Cjk[1] = Cjk[2] = cjk;
                _cjkResolved = true;
            }

            BlockFallbacks.Clear();
            _generation++;
        }
    }

    /// <summary>Forgets all resolved typefaces; they are looked up again on next use (for example after the application font changed).</summary>
    public static void Reset()
    {
        lock (Gate)
        {
            Array.Clear(Primary);
            Array.Clear(Cjk);
            BlockFallbacks.Clear();
            _primaryResolved = false;
            _cjkResolved = false;
            _generation++;
        }
    }

    /// <summary>
    /// Resolves the primary typefaces from an Avalonia font family, unless they were already resolved or configured.
    /// Called by charts on the UI thread when they are attached.
    /// </summary>
    internal static void EnsureFromAvalonia(FontFamily? family)
    {
        lock (Gate)
        {
            if (_primaryResolved) return;
            var regular = TryFromAvalonia(family, FontWeight.Normal);
            if (regular is null) return; // no Avalonia font manager (yet): fall back to system fonts on first use
            Primary[0] = regular;
            Primary[1] = TryFromAvalonia(family, FontWeight.Medium) ?? regular;
            Primary[2] = TryFromAvalonia(family, FontWeight.SemiBold) ?? Primary[1];
            _primaryResolved = true;
            _generation++;
        }
    }

    internal static SKTypeface GetPrimary(ChartFontWeight weight)
    {
        lock (Gate)
        {
            if (!_primaryResolved) ResolvePrimaryFromSystem();
            return Primary[(int)weight] ?? Primary[0] ?? SKTypeface.Default;
        }
    }

    /// <summary>Finds a typeface that has a glyph for <paramref name="codepoint"/>, or null when none is installed.</summary>
    internal static SKTypeface? GetFallback(int codepoint, ChartFontWeight weight)
    {
        lock (Gate)
        {
            if (!_cjkResolved) ResolveCjkFromSystem();
            var cjk = Cjk[(int)weight];
            if (cjk is not null && cjk.GetGlyph(codepoint) != 0) return cjk;

            // Cache per 256-codepoint block: characters of one script live together and share a font.
            var key = (codepoint >> 8, (int)weight);
            if (BlockFallbacks.TryGetValue(key, out var cached) && (cached is null || cached.GetGlyph(codepoint) != 0))
                return cached;
            SKTypeface? matched = null;
            try
            {
                matched = SKFontManager.Default.MatchCharacter(null, SkiaWeight(weight), SKFontStyleWidth.Normal,
                    SKFontStyleSlant.Upright, ChineseLanguages, codepoint);
            }
            catch (Exception)
            {
                // Font enumeration can fail on exotic systems; the glyph is then drawn as a missing-glyph box.
            }

            BlockFallbacks[key] = matched;
            return matched;
        }
    }

    private static void ResolvePrimaryFromSystem()
    {
        foreach (var name in LatinFamilies)
        {
            var regular = MatchExact(name, ChartFontWeight.Regular);
            if (regular is null) continue;
            Primary[0] = regular;
            Primary[1] = MatchExact(name, ChartFontWeight.Medium) ?? regular;
            Primary[2] = MatchExact(name, ChartFontWeight.SemiBold) ?? Primary[1];
            break;
        }

        Primary[0] ??= SKTypeface.Default;
        Primary[1] ??= Primary[0];
        Primary[2] ??= Primary[0];
        _primaryResolved = true;
        _generation++;
    }

    private static void ResolveCjkFromSystem()
    {
        foreach (var name in CjkFamilies)
        {
            var regular = MatchExact(name, ChartFontWeight.Regular);
            if (regular is null || regular.GetGlyph(0x4E2D) == 0) continue;
            Cjk[0] = regular;
            Cjk[1] = regular;
            Cjk[2] = MatchExact(name, ChartFontWeight.SemiBold) ?? regular;
            break;
        }

        _cjkResolved = true;
    }

    private static SKTypeface? MatchExact(string family, ChartFontWeight weight)
    {
        try
        {
            using var style = new SKFontStyle(SkiaWeight(weight), SKFontStyleWidth.Normal, SKFontStyleSlant.Upright);
            var typeface = SKFontManager.Default.MatchFamily(family, style);
            if (typeface is null) return null;
            if (typeface.FamilyName.Contains(family, StringComparison.OrdinalIgnoreCase) ||
                family.Contains(typeface.FamilyName, StringComparison.OrdinalIgnoreCase)) return typeface;
            return null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static SKFontStyleWeight SkiaWeight(ChartFontWeight weight) => weight switch
    {
        ChartFontWeight.Medium => SKFontStyleWeight.Medium,
        ChartFontWeight.SemiBold => SKFontStyleWeight.SemiBold,
        _ => SKFontStyleWeight.Normal,
    };

    private static SKTypeface? TryFromAvalonia(FontFamily? family, FontWeight weight)
    {
        try
        {
            var manager = FontManager.Current;
            var typeface = new Typeface(family ?? manager.DefaultFontFamily, FontStyle.Normal, weight, FontStretch.Normal);
            if (!manager.TryGetGlyphTypeface(typeface, out var glyphTypeface) || glyphTypeface is null) return null;
            if (!glyphTypeface.PlatformTypeface.TryGetStream(out var stream) || stream is null) return null;
            using (stream)
            {
                using var memory = new MemoryStream();
                stream.CopyTo(memory);
                using var data = SKData.CreateCopy(memory.GetBuffer().AsSpan(0, (int)memory.Length));
                return SKTypeface.FromData(data);
            }
        }
        catch (Exception)
        {
            // No Avalonia application / font manager, or a font that cannot be exported: use system fonts instead.
            return null;
        }
    }
}
