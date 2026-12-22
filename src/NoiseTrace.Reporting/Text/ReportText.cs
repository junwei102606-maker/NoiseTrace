using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using NoiseTrace.Core;
using NoiseTrace.Core.Localization;

[assembly: InternalsVisibleTo("NoiseTrace.Reporting.Tests")]

namespace NoiseTrace.Reporting.Text;

/// <summary>
/// Language-resolved text source of one report. Wraps the caller's <see cref="ILocalizer"/> without ever switching
/// its language, adds the Reporting string tables, and guarantees that resolving text never throws: an unknown key
/// comes back as the key itself (plus its arguments) so a reader can still see what was meant.
/// <para>Instances are immutable after construction and may be used from any thread.</para>
/// </summary>
internal sealed class ReportText
{
    /// <summary>Shown wherever a value could not be measured (DESIGN.md: an em dash, never a zero).</summary>
    public const string Missing = "\u2014";

    private const string AssemblyPrefix = "NoiseTrace";

    private readonly ILocalizer? _caller;
    private readonly JsonLocalizer _own;
    private readonly bool _sameLanguage;
    private readonly CultureInfo _culture;

    public ReportText(ILocalizer? localizer, string? language = null)
    {
        _caller = localizer;
        var callerLanguage = SafeLanguage(localizer);
        Language = string.IsNullOrWhiteSpace(language) ? callerLanguage : language.Trim();
        _sameLanguage = localizer is not null && string.Equals(Language, callerLanguage, StringComparison.OrdinalIgnoreCase);

        _own = new JsonLocalizer(Language);
        TryRegister(_own, typeof(ReportText).Assembly);
        TryRegister(_own, typeof(Terms).Assembly);
        if (!_sameLanguage)
        {
            // Text owned by other modules (analysis findings ...) has to come from their embedded tables, because
            // the caller's localizer speaks another language and must not be switched.
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (assembly.IsDynamic || ReferenceEquals(assembly, typeof(ReportText).Assembly)) continue;
                var name = assembly.GetName().Name;
                if (name is null || !name.StartsWith(AssemblyPrefix, StringComparison.Ordinal)) continue;
                TryRegister(_own, assembly);
            }
        }

        try
        {
            _culture = CultureInfo.GetCultureInfo(Language);
        }
        catch (CultureNotFoundException)
        {
            _culture = CultureInfo.InvariantCulture;
        }
    }

    /// <summary>Language code of the report ("en", "zh-CN").</summary>
    public string Language { get; }

    /// <summary>True for Chinese.</summary>
    public bool IsChinese => Language.StartsWith("zh", StringComparison.OrdinalIgnoreCase);

    /// <summary>Text for a key; the key itself when nobody knows it.</summary>
    public string Get(string key) => TryGet(key, out var text) ? text : key;

    /// <summary>
    /// Looks a key up in the report language, then English, then (as a last resort) the caller's language. Keys owned
    /// by this module are always taken from its own table: the application has "report.*" entries of its own.
    /// </summary>
    public bool TryGet(string key, out string text)
    {
        text = "";
        if (string.IsNullOrEmpty(key)) return true;
        if (key[0] == '=')
        {
            text = key[1..];
            return true;
        }

        var own = key.StartsWith("report.", StringComparison.Ordinal) && _own.HasKey(key, JsonLocalizer.FallbackLanguage);
        if (!own && _sameLanguage && CallerHas(key, null) && CallerGet(key, out text)) return true;
        if (_own.HasKey(key, Language))
        {
            text = _own.Get(key);
            return true;
        }
        if (_sameLanguage && CallerGet(key, out text)) return true; // the caller's own English fallback
        if (_own.HasKey(key, JsonLocalizer.FallbackLanguage))
        {
            text = _own.Get(key);
            return true;
        }
        if (!_sameLanguage && CallerGet(key, out text)) return true; // wrong language still beats a raw key

        text = key;
        return false;
    }

    /// <summary>
    /// Composite formatting of one of the report's own strings. Never throws. Where a Chinese sentence meets a Latin
    /// word or a number that was filled in, the customary space is added.
    /// </summary>
    public string Format(string key, params object?[] args)
    {
        var template = Get(key);
        if (args.Length == 0) return template;
        if (IsChinese) template = SpacePlaceholders(template, args);
        try
        {
            return string.Format(CultureInfo.InvariantCulture, template, args);
        }
        catch (FormatException)
        {
            return template;
        }
    }

    private static string SpacePlaceholders(string template, object?[] args)
    {
        var result = new StringBuilder(template.Length + 8);
        var position = 0;
        while (template.IndexOf('{', position) is >= 0 and var open && template.IndexOf('}', open) is > 0 and var close)
        {
            var number = template.AsSpan(open + 1, close - open - 1);
            if (number.IndexOf(':') is >= 0 and var colon) number = number[..colon];
            var value = int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var index) && index < args.Length
                ? Convert.ToString(args[index], CultureInfo.InvariantCulture) ?? ""
                : "";
            result.Append(template, position, open - position);
            if (value.Length > 0 && open > 0 && IsHan(template[open - 1]) && char.IsAsciiLetterOrDigit(value[0])) result.Append(' ');
            position = close + 1;
            result.Append(template, open, position - open);
            if (value.Length > 0 && position < template.Length && IsHan(template[position]) && char.IsAsciiLetterOrDigit(value[^1])) result.Append(' ');
        }
        return result.Append(template, position, template.Length - position).ToString();
    }

    private static bool IsHan(char c) => c is >= '\u4E00' and <= '\u9FFF';

    /// <summary>
    /// Turns stored text (key + arguments) into words. Literals are returned verbatim, arguments that stand for
    /// another text are resolved first, unknown keys degrade to "key (arg, arg)". Never throws.
    /// </summary>
    public string Resolve(LocalizedText? text)
    {
        if (text is null || text.IsEmpty) return "";
        if (text.IsLiteral) return text.Key[1..];

        var known = TryGet(text.Key, out var template);
        var count = text.Args?.Count ?? 0;
        if (count == 0) return known ? template : text.Key;

        var args = new object?[count];
        for (var i = 0; i < count; i++)
        {
            var arg = text.Args![i] ?? "";
            args[i] = LocalizedText.ParseArgument(arg) is { } nested ? Resolve(nested) : arg;
        }

        if (!known) return text.Key + " (" + string.Join(", ", args) + ")";
        try
        {
            return string.Format(_culture, template, args);
        }
        catch (FormatException)
        {
            return template;
        }
    }

    /// <summary>Name of an enum value in the vocabulary shared with the application (<see cref="Terms"/>); the value name when missing.</summary>
    public string Term<T>(T value) where T : struct, Enum =>
        TryGet(Terms.Key(value), out var text) ? text : value.ToString();

    /// <summary>
    /// Name of a kind of measurement, from the string table of the hardware layer. Null when that table is not loaded.
    /// </summary>
    public string? SensorKindName(Core.Hardware.SensorKind kind) =>
        TryGet("hardware.sensorkind." + kind, out var text) ? text : null;

    /// <summary>Joins names the way the language does ("a, b" / "a、b").</summary>
    public string Join(IEnumerable<string> items) => string.Join(Get("report.unit.separator"), items);
    // ---- numbers (always invariant: a report must read the same on every machine) ----

    public static string Number(double value, string format = "0.0") =>
        double.IsFinite(value) ? value.ToString(format, CultureInfo.InvariantCulture) : Missing;

    public static string Signed(double value, string format = "0.0") =>
        double.IsFinite(value) ? value.ToString("+" + format + ";-" + format + ";" + format, CultureInfo.InvariantCulture) : Missing;

    /// <summary>"-42.3 dBFS"; an em dash when not available.</summary>
    public string Dbfs(double value) =>
        double.IsFinite(value) ? Number(value) + " " + Get("report.unit.dbfs") : Missing;

    /// <summary>"+3.2 dB" (level difference).</summary>
    public string DeltaDb(double value) =>
        double.IsFinite(value) ? Signed(value) + " " + Get("report.unit.db") : Missing;

    /// <summary>"12.4 kHz" / "440 Hz".</summary>
    public static string Hz(double hz)
    {
        if (!double.IsFinite(hz)) return Missing;
        var abs = Math.Abs(hz);
        if (abs >= 1000)
            return (hz / 1000).ToString(abs >= 10000 ? "0.#" : "0.##", CultureInfo.InvariantCulture) + " kHz";
        return hz.ToString(abs >= 100 ? "0" : "0.#", CultureInfo.InvariantCulture) + " Hz";
    }

    /// <summary>Position on the session timeline: "0:07.5", "12:03", "1:02:03".</summary>
    public static string Clock(double seconds, bool tenths = false)
    {
        if (!double.IsFinite(seconds)) return Missing;
        var negative = seconds < 0;
        var s = Math.Abs(seconds);
        if (tenths)
        {
            var totalTenths = (long)Math.Round(s * 10, MidpointRounding.AwayFromZero);
            var whole = totalTenths / 10;
            var text = whole >= 3600
                ? $"{whole / 3600}:{whole / 60 % 60:00}:{whole % 60:00}.{totalTenths % 10}"
                : $"{whole / 60}:{whole % 60:00}.{totalTenths % 10}";
            return negative ? "-" + text : text;
        }
        else
        {
            var whole = (long)Math.Round(s, MidpointRounding.AwayFromZero);
            var text = whole >= 3600
                ? $"{whole / 3600}:{whole / 60 % 60:00}:{whole % 60:00}"
                : $"{whole / 60}:{whole % 60:00}";
            return negative ? "-" + text : text;
        }
    }

    /// <summary>Length of time in words: "42.5 s", "3 min 20 s", "1 h 05 min".</summary>
    public string Duration(double seconds)
    {
        if (!double.IsFinite(seconds) || seconds < 0) return Missing;
        if (seconds < 60) return Format("report.unit.duration_s", Number(seconds, seconds < 10 ? "0.0" : "0"));
        var whole = (long)Math.Round(seconds, MidpointRounding.AwayFromZero);
        if (whole < 3600) return Format("report.unit.duration_ms", whole / 60, whole % 60);
        return Format("report.unit.duration_hm", whole / 3600, whole / 60 % 60);
    }

    /// <summary>Local wall-clock time in an unambiguous ISO-like form.</summary>
    /// <param name="time">The time.</param>
    /// <param name="withZone">Add the UTC offset. It tells in which part of the world the PC stands.</param>
    public static string DateTime(DateTimeOffset time, bool withZone)
    {
        if (!withZone) return time.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        var offset = time.Offset;
        var sign = offset < TimeSpan.Zero ? "-" : "+";
        var abs = offset.Duration();
        return time.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) +
               " (UTC" + sign + abs.Hours.ToString("00", CultureInfo.InvariantCulture) + ":" +
               abs.Minutes.ToString("00", CultureInfo.InvariantCulture) + ")";
    }

    private static string SafeLanguage(ILocalizer? localizer)
    {
        try
        {
            var language = localizer?.Language;
            return string.IsNullOrWhiteSpace(language) ? JsonLocalizer.FallbackLanguage : language;
        }
        catch (Exception)
        {
            return JsonLocalizer.FallbackLanguage;
        }
    }

    private bool CallerHas(string key, string? language)
    {
        try
        {
            return _caller is not null && _caller.HasKey(key, language);
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>True when the caller's localizer produced something other than the key itself.</summary>
    private bool CallerGet(string key, out string text)
    {
        text = "";
        if (_caller is null) return false;
        try
        {
            var value = _caller.Get(key);
            if (string.IsNullOrEmpty(value) || string.Equals(value, key, StringComparison.Ordinal)) return false;
            text = value;
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static void TryRegister(JsonLocalizer localizer, Assembly assembly)
    {
        try
        {
            localizer.RegisterAssembly(assembly);
        }
        catch (Exception)
        {
            // A broken string table in another module must not take the report down; its keys simply stay unresolved.
        }
    }
}
