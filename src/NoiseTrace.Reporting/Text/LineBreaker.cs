using System.Globalization;
using System.Text;

namespace NoiseTrace.Reporting.Text;

internal enum TextAtomKind
{
    /// <summary>A run that must stay on one line (a Latin word, a number, one CJK character with its punctuation).</summary>
    Word,
    /// <summary>One or more spaces: a break opportunity that disappears at the end of a line.</summary>
    Space,
    /// <summary>A forced line break.</summary>
    NewLine,
}

internal readonly record struct TextAtom(int Start, int Length, TextAtomKind Kind);

/// <summary>
/// Finds line-break opportunities in mixed Latin / CJK text. A deliberately small subset of UAX #14 that covers what
/// reports contain:
/// <list type="bullet">
/// <item>Latin words and numbers break only at spaces, after a hyphen between letters and after a slash.</item>
/// <item>A break is allowed between any two CJK characters and between CJK and Latin text.</item>
/// <item>A line never starts with closing punctuation (，。、；：？！）》」 and their ASCII counterparts) and never
/// ends with opening punctuation (（《「“ ...).</item>
/// <item>A no-break space never breaks; "\n" always does.</item>
/// </list>
/// Complex scripts that need shaping or dictionary breaking (Thai, Arabic, Indic) are outside its scope.
/// </summary>
internal static class LineBreaker
{
    private const string Closers = ",.;:!?)]}%\u00B0\u2019\u201D\u00BB" +
                                   "\u3001\u3002\uFF0C\uFF0E\uFF1B\uFF1A\uFF1F\uFF01\uFF09\uFF3D\uFF5D\u3009\u300B\u300D\u300F\u3011\u3015\u3017\u3019\u301B" +
                                   "\u2026\u2025\u30FB\u00B7\u3005\u30FC\uFF05\u2030\u2103\uFE50\uFE51\uFE52\uFE54\uFE55\uFE56\uFE57";

    private const string Openers = "([{\u2018\u201C\u00AB" +
                                   "\uFF08\uFF3B\uFF5B\u3008\u300A\u300C\u300E\u3010\u3014\u3016\u3018\u301A";

    /// <summary>Appends the atoms of <paramref name="text"/> to <paramref name="atoms"/>.</summary>
    public static void Tokenize(ReadOnlySpan<char> text, List<TextAtom> atoms)
    {
        var index = 0;
        var atomStart = -1;
        var previous = default(Rune);
        var beforePrevious = default(Rune);
        var hasPrevious = false;

        while (index < text.Length)
        {
            if (Rune.DecodeFromUtf16(text[index..], out var rune, out var consumed) != System.Buffers.OperationStatus.Done)
            {
                rune = Rune.ReplacementChar;
                consumed = 1;
            }

            if (rune.Value == '\r')
            {
                // Swallow: "\r\n" and a lone "\r" are both one break, emitted at the "\n" or right here.
                if (index + 1 < text.Length && text[index + 1] == '\n')
                {
                    index += consumed;
                    continue;
                }
                rune = new Rune('\n');
            }

            if (rune.Value == '\n')
            {
                Flush(atoms, ref atomStart, index);
                atoms.Add(new TextAtom(index, consumed, TextAtomKind.NewLine));
                hasPrevious = false;
                index += consumed;
                continue;
            }

            if (IsBreakingSpace(rune))
            {
                Flush(atoms, ref atomStart, index);
                var spaceStart = index;
                index += consumed;
                while (index < text.Length && IsBreakingSpace(new Rune(text[index]))) index++;
                atoms.Add(new TextAtom(spaceStart, index - spaceStart, TextAtomKind.Space));
                hasPrevious = false;
                continue;
            }

            if (atomStart < 0)
            {
                atomStart = index;
            }
            else if (hasPrevious && BreakAllowed(beforePrevious, previous, rune, text, index + consumed))
            {
                Flush(atoms, ref atomStart, index);
                atomStart = index;
            }

            beforePrevious = hasPrevious ? previous : default;
            previous = rune;
            hasPrevious = true;
            index += consumed;
        }
        Flush(atoms, ref atomStart, text.Length);
    }

    private static void Flush(List<TextAtom> atoms, ref int atomStart, int end)
    {
        if (atomStart >= 0 && end > atomStart) atoms.Add(new TextAtom(atomStart, end - atomStart, TextAtomKind.Word));
        atomStart = -1;
    }

    private static bool IsBreakingSpace(Rune rune) => rune.Value is ' ' or '\t' or 0x3000 or 0x2002 or 0x2003 or 0x2009;

    private static bool BreakAllowed(Rune beforePrevious, Rune previous, Rune current, ReadOnlySpan<char> text, int nextIndex)
    {
        if (IsCombining(current)) return false;
        if (IsCloser(current) || IsOpener(previous)) return false;
        if (previous.Value == 0x00A0 || current.Value == 0x00A0) return false;
        if (IsCjk(previous) || IsCjk(current)) return true;

        // "lag-optimised" may break after the hyphen, "-12.5" and "10-20" may not.
        if (previous.Value == '-' && Rune.IsLetter(current) && Rune.IsLetter(beforePrevious)) return true;
        // "fan/pump", "C:\a\b": break after a slash that is followed by a real word. Units such as "MB/s" or
        // "dB/W" stay in one piece because fewer than three letters follow.
        return previous.Value is '/' or '\\'
               && Rune.IsLetterOrDigit(current)
               && nextIndex + 1 < text.Length
               && char.IsLetterOrDigit(text[nextIndex])
               && char.IsLetterOrDigit(text[nextIndex + 1]);
    }

    private static bool IsCloser(Rune rune) => rune.IsBmp && Closers.Contains((char)rune.Value);

    private static bool IsOpener(Rune rune) => rune.IsBmp && Openers.Contains((char)rune.Value);

    private static bool IsCombining(Rune rune) =>
        Rune.GetUnicodeCategory(rune) is UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark
            or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.Format;

    /// <summary>Characters that behave like ideographs for line breaking (a break is possible on either side).</summary>
    public static bool IsCjk(Rune rune)
    {
        var c = rune.Value;
        return c is >= 0x2E80 and <= 0x303F      // radicals, CJK symbols and punctuation
            or >= 0x3040 and <= 0x30FF           // Hiragana, Katakana
            or >= 0x3100 and <= 0x312F           // Bopomofo
            or >= 0x3130 and <= 0x318F           // Hangul compatibility jamo
            or >= 0x31A0 and <= 0x31FF
            or >= 0x3200 and <= 0x4DBF           // enclosed CJK, compatibility, Extension A
            or >= 0x4E00 and <= 0x9FFF           // CJK Unified Ideographs
            or >= 0xA960 and <= 0xA97F
            or >= 0xAC00 and <= 0xD7AF           // Hangul syllables
            or >= 0xF900 and <= 0xFAFF           // compatibility ideographs
            or >= 0xFE30 and <= 0xFE6F           // CJK compatibility and small forms
            or >= 0xFF00 and <= 0xFF60           // full-width forms
            or >= 0xFFE0 and <= 0xFFE6
            or >= 0x20000 and <= 0x3FFFF;        // supplementary ideographic planes
    }

    /// <summary>
    /// Splits an over-long unbreakable atom into user-perceived characters, so it can be broken anywhere as a last
    /// resort without tearing a surrogate pair or a base letter from its accent.
    /// </summary>
    public static void SplitGraphemes(string text, int start, int length, List<(int Start, int Length)> output)
    {
        var enumerator = StringInfo.GetTextElementEnumerator(text.Substring(start, length));
        var positions = new List<int>();
        while (enumerator.MoveNext()) positions.Add(enumerator.ElementIndex);
        for (var i = 0; i < positions.Count; i++)
        {
            var end = i + 1 < positions.Count ? positions[i + 1] : length;
            output.Add((start + positions[i], end - positions[i]));
        }
    }
}
