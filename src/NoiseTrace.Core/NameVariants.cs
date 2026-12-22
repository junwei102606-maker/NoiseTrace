using System.Text.RegularExpressions;
using NoiseTrace.Core.Hardware;

namespace NoiseTrace.Core;

/// <summary>
/// The ways people and programs write a product name. Windows reports "Intel(R) Core(TM) i7-13700K", a sensor library
/// "Intel Core i7-13700K", and a note says "my 13700K": hiding the name means hiding all of them.
/// </summary>
public static partial class NameVariants
{
    private const int MaxWords = 12;

    private static readonly HashSet<string> CompanyWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "inc", "inc.", "co", "co.", "co.,", "ltd", "ltd.", "corp", "corp.", "corporation", "company", "gmbh", "ag", "llc", "limited",
        "computer", "computers", "international", "technology", "technologies", "electronics", "group",
    };

    /// <summary>
    /// A product name, the name without trade marks, and every run of its words that contains the model number:
    /// "RTX 4080 SUPER", "RTX 4080", "4080 SUPER", "RTX4080". A bare number is never used, it could be a reading.
    /// </summary>
    public static IEnumerable<string> OfProduct(string name)
    {
        yield return name;
        var plain = WithoutMarks(name);
        yield return plain;
        var words = plain.Split(' ');
        if (words.Length > MaxWords) words = words[..MaxWords];
        var models = Array.ConvertAll(words, IsModel);
        if (!models.Contains(true))
        {
            // "AMD Radeon Graphics": nothing is as specific as a model number, so keep at least two words together.
            for (var first = 1; first <= words.Length - 2; first++) yield return string.Join(' ', words[first..]);
            yield break;
        }

        for (var first = 0; first < words.Length; first++)
        {
            for (var last = first; last < words.Length; last++)
            {
                var run = words[first..(last + 1)];
                if (!models.AsSpan(first, run.Length).Contains(true) || !run.Any(w => w.Any(char.IsLetter))) continue;
                yield return string.Join(' ', run);
                if (run.Length is 2 or 3) yield return string.Concat(run);
            }
            // "i7-13700K" is also known as "13700K".
            if (models[first])
                foreach (var part in words[first].Split('-', StringSplitOptions.RemoveEmptyEntries))
                    if (part.Length >= 4 && IsModel(part) && part.Any(char.IsLetter)) yield return part;
        }
    }

    /// <summary>An audio device: Windows names them "Microphone (Product)", so the product alone counts as well.</summary>
    public static IEnumerable<string> OfDevice(string name)
    {
        yield return name;
        yield return WithoutMarks(name);
        var open = name.IndexOf('(');
        var close = name.LastIndexOf(')');
        if (open < 0 || close <= open + 1) yield break;
        foreach (var variant in OfProduct(name[(open + 1)..close].Trim())) yield return variant;
    }

    /// <summary>A manufacturer with and without "Inc.", "Computer Co., Ltd." and the like.</summary>
    public static IEnumerable<string> OfCompany(string name)
    {
        yield return name;
        var words = WithoutMarks(name).Split(' ');
        var length = words.Length;
        while (length > 1 && CompanyWords.Contains(words[length - 1])) length--;
        yield return string.Join(' ', words[..length]).TrimEnd(',');
    }

    /// <summary>True when two names denote the same part, only written differently.</summary>
    public static bool IsSamePart(HardwareKind kind, string a, string b)
    {
        a = Core(kind, a);
        b = Core(kind, b);
        if (a.Length < b.Length) (a, b) = (b, a);
        // One may carry the maker or "13th Gen" in front. Something behind it ("SUPER") makes it another product.
        return a.EndsWith(b, StringComparison.OrdinalIgnoreCase) && (a.Length == b.Length || a[^(b.Length + 1)] == ' ') &&
               (a.Length == b.Length || b.Split(' ').Any(IsModel));
    }

    private static string Core(HardwareKind kind, string name)
    {
        name = WithoutMarks(name);
        if (kind != HardwareKind.Cpu) return name;
        var match = CpuDescription().Match(name);
        return match.Success && match.Index > 0 ? name[..match.Index] : name;
    }

    private static string WithoutMarks(string name) => Spaces().Replace(TradeMarks().Replace(name, " "), " ").Trim();

    /// <summary>Three digits or more, or letters and digits mixed as in "A40i"; sizes and speeds are not models.</summary>
    private static bool IsModel(string word)
    {
        var digits = word.Count(char.IsAsciiDigit);
        if (digits < 2 || Quantity().IsMatch(word)) return false;
        return digits >= 3 || (word.Length >= 4 && char.IsLetter(word[0]));
    }

    [GeneratedRegex(@"\((?:R|TM|C)\)|[®™©]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TradeMarks();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"^[\d.]+(?:[KMGT]i?B|[KMG]?Hz|MT/s|W|V|rpm)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Quantity();

    /// <summary>What follows the model of a processor: "CPU @ 3.60GHz", "8-Core Processor", "w/ Radeon 780M Graphics".</summary>
    [GeneratedRegex(@"\s(?:CPU\b|w/|with\b|\d+-Core\b|Processor\b|@)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CpuDescription();
}
