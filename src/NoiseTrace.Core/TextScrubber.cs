using System.Buffers;
using System.Text;
using System.Text.RegularExpressions;

namespace NoiseTrace.Core;

/// <summary>
/// Replaces known sensitive strings inside free text in a single left-to-right pass (earliest match first, the
/// longest when several start at the same place), so a replacement is never itself rewritten. Matching is
/// case-insensitive and respects word boundaries for scripts that separate words, which keeps a user called
/// "Al" or "Fan" from mangling "ALC897" or "Fans". Immutable and thread-safe.
/// </summary>
public sealed partial class TextScrubber
{
    /// <summary>What a profile folder is replaced by. A system convention, so it is not localised.</summary>
    public const string ProfileToken = "%USERPROFILE%";

    private readonly (string Original, string Replacement)[] _rules;
    private readonly SearchValues<string> _anyOriginal;
    private readonly bool _scrubProfilePaths;
    private readonly string _userToken;

    public TextScrubber(IEnumerable<(string Original, string Replacement)> rules, bool scrubProfilePaths, string userToken)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var list = new List<(string, string)>();
        foreach (var (original, replacement) in rules)
        {
            var trimmed = original?.Trim() ?? "";
            if (!IsDistinctive(trimmed) || string.Equals(trimmed, replacement, StringComparison.Ordinal)) continue;
            if (seen.Add(trimmed)) list.Add((trimmed, replacement));
        }
        _rules = [.. list.OrderByDescending(r => r.Item1.Length)];
        _anyOriginal = SearchValues.Create([.. seen], StringComparison.OrdinalIgnoreCase);
        _scrubProfilePaths = scrubProfilePaths;
        _userToken = userToken;
    }

    /// <summary>
    /// Shorter names are too likely to be part of ordinary text to be searched for. Two characters are a complete and
    /// common name in Chinese, though.
    /// </summary>
    private static bool IsDistinctive(string name) => name.Length >= 3 || (name.Length == 2 && name.All(c => c >= '\u2E80'));

    public string Apply(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;
        // One quick search for all names first: nearly every string of a session contains none of them.
        var result = _rules.Length == 0 || !text.AsSpan().ContainsAny(_anyOriginal) ? text : ApplyRules(text);
        if (_scrubProfilePaths && result.AsSpan().IndexOfAny('\\', '/') >= 0)
            result = ProfilePathPattern().Replace(result, match =>
                string.Equals(match.Groups["name"].Value, _userToken, StringComparison.Ordinal)
                    ? match.Value
                    : match.Groups["lead"].Value + _userToken);
        return result;
    }

    private string ApplyRules(string text)
    {
        StringBuilder? builder = null;
        var position = 0;
        while (position < text.Length)
        {
            var bestIndex = -1;
            var bestRule = -1;
            for (var r = 0; r < _rules.Length; r++)
            {
                var original = _rules[r].Original;
                var index = Find(text, original, position);
                // Rules are ordered longest first, so on a tie the longer name wins.
                if (index >= 0 && (bestIndex < 0 || index < bestIndex))
                {
                    bestIndex = index;
                    bestRule = r;
                }
            }
            if (bestIndex < 0) break;
            builder ??= new StringBuilder(text.Length);
            builder.Append(text, position, bestIndex - position).Append(_rules[bestRule].Replacement);
            position = bestIndex + _rules[bestRule].Original.Length;
        }
        if (builder is null) return text;
        return builder.Append(text, position, text.Length - position).ToString();
    }

    private static int Find(string text, string original, int start)
    {
        while (start <= text.Length - original.Length)
        {
            var index = text.IndexOf(original, start, StringComparison.OrdinalIgnoreCase);
            if (index < 0) return -1;
            if (IsWholeWord(text, index, original)) return index;
            start = index + 1;
        }
        return -1;
    }

    private static bool IsWholeWord(string text, int index, string original)
    {
        if (index > 0 && IsWordCharacter(original[0]) && IsWordCharacter(text[index - 1])) return false;
        var end = index + original.Length;
        return end >= text.Length || !IsWordCharacter(original[^1]) || !IsWordCharacter(text[end]);
    }

    /// <summary>
    /// Letters and digits of scripts that put spaces between words. CJK text has no word separators, so a
    /// Chinese name is matched wherever it occurs.
    /// </summary>
    private static bool IsWordCharacter(char c) => c < '\u2E80' && char.IsLetterOrDigit(c);

    /// <summary>Any "...\Users\name", "/home/name" style profile path, whoever the user is. Names with spaces are recognised when the path goes on.</summary>
    [GeneratedRegex("""(?<lead>(?:[A-Za-z]:)?[\\/]+(?:Users|Documents and Settings|home)[\\/]+)(?<name>[^\\/"'<>|:*?,;\r\n]+(?=[\\/])|[^\\/\s"'<>|:*?,;]+)""",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ProfilePathPattern();
}
