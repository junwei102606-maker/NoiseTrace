using System.Globalization;
using System.Text;
using NoiseTrace.Core.Localization;

namespace NoiseTrace.VerifyTool;

/// <summary>Texts in the chosen language, and texts of strangers made harmless.</summary>
internal static class Words
{
    public static JsonLocalizer Load(string language) =>
        new JsonLocalizer(language).RegisterAssembly(typeof(LocalizedText).Assembly).RegisterAssembly(typeof(VerificationRun).Assembly).RegisterAssembly(typeof(Words).Assembly);

    /// <summary>
    /// One line that shows what it says. Everything in a package was written by somebody else: control characters could steer the console, marks
    /// for the direction of writing could turn a word round, and an endless text would bury the rest.
    /// </summary>
    public static string Line(string? text, int longest = 200)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var result = new StringBuilder(Math.Min(text.Length, longest + 1));
        foreach (var rune in text.EnumerateRunes())
        {
            switch (Rune.GetUnicodeCategory(rune))
            {
                case UnicodeCategory.Control or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator:
                    if (result.Length > 0 && result[^1] != ' ') result.Append(' ');
                    break;
                case UnicodeCategory.Format or UnicodeCategory.PrivateUse or UnicodeCategory.Surrogate or UnicodeCategory.OtherNotAssigned:
                    break;
                default:
                    result.Append(rune);
                    break;
            }
            if (result.Length > longest) return result.ToString(0, char.IsHighSurrogate(result[longest - 2]) ? longest - 2 : longest - 1).TrimEnd() + "…";
        }
        return result.ToString().Trim();
    }

    /// <summary>A sentence of a package in the chosen language; one whose key this version does not know appears with its key.</summary>
    public static string Say(this ILocalizer text, LocalizedText sentence, int longest = 400) => Line(text.Resolve(sentence), longest);

    /// <summary>The same sentence whatever was filled in, for counting: "The sound jumped … times."</summary>
    public static string Pattern(this ILocalizer text, LocalizedText sentence) =>
        Line(sentence.IsLiteral ? sentence.Key[1..] : text.Format(sentence.Key, [.. Enumerable.Repeat<object>("…", 10)]), 240);

    /// <summary>Some titles of the app speak to the user, who is somebody else here.</summary>
    public static string CheckTitle(this ILocalizer text, string id) => text.HasKey("tool.title." + id, JsonLocalizer.FallbackLanguage) ? text.Get("tool.title." + id)
        : text.HasKey($"verify.check.{id}.title", JsonLocalizer.FallbackLanguage) ? text.Get($"verify.check.{id}.title") : id;

    public static string Measure(this ILocalizer text, string id) => text.HasKey("verify.measure." + id, JsonLocalizer.FallbackLanguage) ? text.Get("verify.measure." + id) : id;

    public static string Term<T>(this ILocalizer text, T value) where T : struct, Enum => text.Get($"term.{typeof(T).Name}.{value}");

    /// <summary>A value of <see cref="DeviceClasses"/> in words.</summary>
    public static string ClassValue(this ILocalizer text, string dimension, string value) => value switch
    {
        DeviceClasses.NotStated => text.Get("tool.notStated"),
        "other" when dimension is DeviceClasses.Processor or DeviceClasses.Graphics or DeviceClasses.Phone => text.Get("tool.class.other"),
        Devices.NoMicrophone when dimension is DeviceClasses.Microphone or DeviceClasses.MicrophoneFormat => text.Get("tool.class.noMicrophone"),
        _ when dimension == DeviceClasses.Readings => text.Get("tool.readings." + value),
        _ when dimension == DeviceClasses.Microphone && text.HasKey("audio.formFactor." + value, JsonLocalizer.FallbackLanguage) => text.Get("audio.formFactor." + value),
        _ => value,
    };

    public static string With(this ILocalizer text, string main, string addition) => text.Format("tool.with", main, addition);

    public static string List(this ILocalizer text, IEnumerable<string> parts) => string.Join(text.Get("tool.separator"), parts);

    /// <summary>Rows with columns of equal width. A Chinese character takes two places.</summary>
    public static IEnumerable<string> Columns(IReadOnlyList<string[]> rows)
    {
        if (rows.Count == 0) return [];
        var widths = Enumerable.Range(0, rows.Max(r => r.Length)).Select(i => rows.Max(r => i < r.Length ? Width(r[i]) : 0)).ToArray();
        return rows.Select(r => string.Concat(r.Select((cell, i) => i == r.Length - 1 ? cell : cell + new string(' ', widths[i] - Width(cell) + 2))).TrimEnd());
    }

    internal static int Width(string text) => text.EnumerateRunes().Sum(r => r.Value is >= 0x1100 and <= 0x115F or >= 0x2E80 and <= 0xA4CF or >= 0xAC00 and <= 0xD7A3 or >= 0xF900 and <= 0xFAFF
        or >= 0xFE30 and <= 0xFE6F or >= 0xFF00 and <= 0xFF60 or >= 0xFFE0 and <= 0xFFE6 or >= 0x1F300 and <= 0x1FAFF or >= 0x20000 and <= 0x3FFFD ? 2 : 1);
}
