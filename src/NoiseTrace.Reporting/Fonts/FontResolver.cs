using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using SkiaSharp;

namespace NoiseTrace.Reporting.Fonts;

/// <summary>A stretch of text that one typeface can draw.</summary>
internal readonly record struct FontRun(int Start, int Length, SKTypeface Typeface);

/// <summary>
/// Chooses typefaces for report text (charts and PDF). Latin text uses the first installed family of the DESIGN.md
/// stack; every other character is matched per run: first against a chain of Simplified Chinese families, then
/// through <see cref="SKFontManager.MatchCharacter(string, SKFontStyle, string[], int)"/>. Nothing here throws when a
/// font is missing: the worst case is the primary typeface drawing its "missing glyph" box.
/// <para>Thread-safe. Typefaces are immutable native objects that live for the whole process, so they are cached
/// and never disposed.</para>
/// </summary>
internal sealed class FontResolver
{
    /// <summary>DESIGN.md section 3, minus variable fonts (they cannot be subset into a PDF as Type 0 fonts).</summary>
    private static readonly string[] LatinFamilies =
        ["Inter", "Segoe UI", "Arial", "Helvetica Neue", "Liberation Sans", "DejaVu Sans", "Noto Sans"];

    private static readonly string[] CjkFamilies =
    [
        "Microsoft YaHei UI", "Microsoft YaHei", "PingFang SC", "Noto Sans CJK SC", "Noto Sans SC",
        "Source Han Sans SC", "DengXian", "SimHei", "SimSun", "WenQuanYi Micro Hei",
    ];

    private static readonly string[] ChineseTags = ["zh-Hans", "zh-CN", "zh"];

    private const int ProbeHan = 0x4E2D; // 中

    private static readonly Lazy<FontResolver> SharedInstance = new(() => new FontResolver());

    /// <summary>Process-wide instance (font discovery happens once).</summary>
    public static FontResolver Shared => SharedInstance.Value;

    private readonly SKFontManager _manager;
    private readonly bool _managerSubstitutes;
    private readonly string? _substituteFamily;
    private readonly Face _regular;
    private readonly Face _bold;

    private FontResolver()
    {
        _manager = SKFontManager.Default;
        // Some font managers (fontconfig) answer a request for an unknown family with a substitute instead of null.
        // (Typefaces handed out by the manager are never disposed here: SkiaSharp may return one shared wrapper for
        // the same native font, so disposing a "duplicate" could pull a cached typeface out from under a report.)
        var bogus = SafeMatchFamily("NoiseTrace-No-Such-Family-7F3A", SKFontStyle.Normal);
        _managerSubstitutes = bogus is not null;
        _substituteFamily = bogus?.FamilyName;
        _regular = new Face(this, new SKFontStyle(SKFontStyleWeight.Normal, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright));
        _bold = new Face(this, new SKFontStyle(SKFontStyleWeight.SemiBold, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright));
    }

    /// <summary>Typeface used for Latin text and digits.</summary>
    public SKTypeface Primary(bool bold) => (bold ? _bold : _regular).Primary;

    /// <summary>Family name of the Simplified Chinese typeface in use, or null when the machine has none.</summary>
    public string? CjkFamilyName => _regular.Cjk?.FamilyName;

    /// <summary>The typeface that will draw the code point. Falls back to the primary typeface when no installed font has it.</summary>
    public SKTypeface Resolve(int codePoint, bool bold) => (bold ? _bold : _regular).Resolve(codePoint);

    /// <summary>True when the chosen typeface really contains a glyph for the code point.</summary>
    public bool Covers(int codePoint, bool bold = false) => Resolve(codePoint, bold).ContainsGlyph(codePoint);

    /// <summary>Splits text into runs of one typeface each. Runs are appended to <paramref name="runs"/>.</summary>
    public void Split(ReadOnlySpan<char> text, bool bold, List<FontRun> runs)
    {
        var face = bold ? _bold : _regular;
        SKTypeface? current = null;
        var runStart = 0;
        var index = 0;
        while (index < text.Length)
        {
            if (Rune.DecodeFromUtf16(text[index..], out var rune, out var consumed) != System.Buffers.OperationStatus.Done)
            {
                rune = Rune.ReplacementChar;
                consumed = 1;
            }

            SKTypeface typeface;
            if (current is not null && SticksToRun(rune))
                typeface = current;
            else
                typeface = face.Resolve(rune.Value);

            if (current is null)
            {
                current = typeface;
            }
            else if (!ReferenceEquals(typeface, current))
            {
                runs.Add(new FontRun(runStart, index - runStart, current));
                runStart = index;
                current = typeface;
            }
            index += consumed;
        }
        if (current is not null && index > runStart) runs.Add(new FontRun(runStart, index - runStart, current));
    }

    /// <summary>Spaces, joiners, variation selectors and combining marks stay with the run they follow.</summary>
    private static bool SticksToRun(Rune rune)
    {
        if (rune.Value == ' ' || rune.Value == 0x00A0) return true;
        return Rune.GetUnicodeCategory(rune) is UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark
            or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.Format;
    }

    private SKTypeface? FindFamily(string family, SKFontStyle style)
    {
        var typeface = SafeMatchFamily(family, style);
        if (typeface is null) return null;
        if (!_managerSubstitutes) return typeface;
        // A substituting manager only counts when it returned what was asked for.
        if (string.Equals(typeface.FamilyName, family, StringComparison.OrdinalIgnoreCase)) return typeface;
        return string.Equals(typeface.FamilyName, _substituteFamily, StringComparison.OrdinalIgnoreCase) ? null : typeface;
    }

    private SKTypeface? SafeMatchFamily(string family, SKFontStyle style)
    {
        try
        {
            return _manager.MatchFamily(family, style);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private SKTypeface? SafeMatchCharacter(string? family, SKFontStyle style, int codePoint)
    {
        try
        {
            return _manager.MatchCharacter(family, style, ChineseTags, codePoint);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>One weight: its primary typeface, its CJK typeface and a cache of per-character decisions.</summary>
    private sealed class Face
    {
        private readonly FontResolver _owner;
        private readonly SKFontStyle _style;
        private readonly ConcurrentDictionary<int, SKTypeface> _byCodePoint = new();
        private readonly ConcurrentDictionary<string, SKTypeface> _byFamily = new(StringComparer.OrdinalIgnoreCase);

        public Face(FontResolver owner, SKFontStyle style)
        {
            _owner = owner;
            _style = style;

            SKTypeface? primary = null;
            foreach (var family in LatinFamilies)
            {
                primary = owner.FindFamily(family, style);
                if (primary is not null) break;
            }
            Primary = primary ?? SKTypeface.Default;

            foreach (var family in CjkFamilies)
            {
                var candidate = owner.FindFamily(family, style);
                if (candidate is null) continue;
                if (!candidate.ContainsGlyph(ProbeHan)) continue;
                Cjk = candidate;
                break;
            }
            // No known family: ask the system which font it would use for a Han character.
            if (Cjk is null)
            {
                var matched = owner.SafeMatchCharacter(Primary.FamilyName, style, ProbeHan);
                if (matched is not null && matched.ContainsGlyph(ProbeHan)) Cjk = matched;
            }
        }

        public SKTypeface Primary { get; }

        public SKTypeface? Cjk { get; }

        public SKTypeface Resolve(int codePoint)
        {
            if (_byCodePoint.TryGetValue(codePoint, out var cached)) return cached;
            var typeface = Find(codePoint);
            return _byCodePoint.GetOrAdd(codePoint, typeface);
        }

        private SKTypeface Find(int codePoint)
        {
            // Control characters have no glyph anywhere; do not go looking for one.
            if (codePoint < 0x20 || Primary.ContainsGlyph(codePoint)) return Primary;
            if (Cjk is not null && Cjk.ContainsGlyph(codePoint)) return Cjk;
            var matched = _owner.SafeMatchCharacter(Primary.FamilyName, _style, codePoint);
            if (matched is null || !matched.ContainsGlyph(codePoint)) return Primary;
            // The manager may hand out a new object per call; reuse one per family so neighbouring characters
            // end up in the same run.
            var interned = _byFamily.GetOrAdd(matched.FamilyName ?? "", matched);
            return interned.ContainsGlyph(codePoint) ? interned : matched;
        }
    }
}
