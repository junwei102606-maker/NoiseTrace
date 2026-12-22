using System.Globalization;
using System.Reflection;
using System.Text.Json;

namespace NoiseTrace.Core.Localization;

/// <summary>
/// A piece of user-facing text that is stored as a key plus arguments and only turned into words when shown.
/// Analysis results are persisted in this form so a saved session can be rendered in any language.
/// <para>Conventions: a key starting with '=' is a literal (user-supplied text, shown as is);
/// an argument starting with '@' is itself a text and is resolved too (see <see cref="ParseArgument"/>).</para>
/// </summary>
public sealed record LocalizedText
{
    public string Key { get; init; } = "";
    public IReadOnlyList<string> Args { get; init; } = [];

    public LocalizedText() { }

    public LocalizedText(string key, params object?[] args)
    {
        Key = key;
        Args = args.Length == 0 ? [] : Array.ConvertAll(args, FormatArg);
    }

    /// <summary>Text that must be shown verbatim (a user-entered label, a device name).</summary>
    public static LocalizedText Literal(string text) => new() { Key = "=" + text };

    public bool IsLiteral => Key.StartsWith('=');
    public bool IsEmpty => string.IsNullOrEmpty(Key);

    // Unit and record separator: control characters that never occur in names or numbers. The second one keeps one more level
    // of nesting apart.
    private const char Separator = (char)0x1F;
    private const char InnerSeparator = (char)0x1E;

    /// <summary>The text inside an argument that stands for another text, or null when the argument is plain.</summary>
    public static LocalizedText? ParseArgument(string argument)
    {
        if (argument.Length < 2 || argument[0] != '@') return null;
        var parts = argument[1..].Split(Separator);
        return new LocalizedText { Key = parts[0], Args = [.. parts.Skip(1).Select(p => p.Replace(InnerSeparator, Separator))] };
    }

    private static string FormatArg(object? arg) => arg switch
    {
        null => "",
        // Text from users may itself start with '@'; as a nested literal it stays what it is.
        string s => s.StartsWith('@') ? "@=" + s.Replace(Separator, ' ') : s,
        LocalizedText { IsLiteral: true } t => FormatArg(t.Key[1..]),
        LocalizedText t => "@" + string.Join(Separator, t.Args.Select(a => a.Replace(Separator, InnerSeparator)).Prepend(t.Key)),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => arg.ToString() ?? "",
    };

    public override string ToString() => Args.Count == 0 ? Key : $"{Key}({string.Join(", ", Args)})";
}

public sealed record LanguageInfo(string Code, string NativeName, string EnglishName);

public interface ILocalizer
{
    /// <summary>Current language code ("en", "zh-CN").</summary>
    string Language { get; }

    IReadOnlyList<LanguageInfo> AvailableLanguages { get; }

    /// <summary>Raised after <see cref="SetLanguage"/>. UI listens to this to refresh bound text.</summary>
    event Action? LanguageChanged;

    void SetLanguage(string code);

    /// <summary>Returns the text for a key in the current language, falling back to English, then to the key itself.</summary>
    string Get(string key);

    /// <summary>Like <see cref="Get"/> with composite formatting ({0}, {1:0.0} ...).</summary>
    string Format(string key, params object?[] args);

    string Resolve(LocalizedText text);

    bool HasKey(string key, string? language = null);
}

/// <summary>
/// Localizer backed by flat JSON string tables embedded in assemblies as
/// <c>NoiseTrace.Strings.&lt;area&gt;.&lt;lang&gt;.json</c> (see Directory.Build.props).
/// </summary>
public sealed class JsonLocalizer : ILocalizer
{
    public const string ResourcePrefix = "NoiseTrace.Strings.";
    public const string FallbackLanguage = "en";

    private static readonly LanguageInfo[] KnownLanguages =
    [
        new("en", "English", "English"),
        new("zh-CN", "简体中文", "Chinese (Simplified)"),
    ];

    private readonly Dictionary<string, Dictionary<string, string>> _tables = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _registered = [];
    private readonly Lock _gate = new();
    private Dictionary<string, string> _current = new();
    private Dictionary<string, string> _fallback = new();
    private CultureInfo _culture = CultureInfo.InvariantCulture;

    public JsonLocalizer(string language = FallbackLanguage)
    {
        Language = language;
        Rebind();
    }

    public string Language { get; private set; }

    public IReadOnlyList<LanguageInfo> AvailableLanguages
    {
        get
        {
            lock (_gate)
            {
                var list = new List<LanguageInfo>();
                foreach (var known in KnownLanguages)
                    if (_tables.ContainsKey(known.Code)) list.Add(known);
                foreach (var code in _tables.Keys)
                    if (!list.Exists(l => string.Equals(l.Code, code, StringComparison.OrdinalIgnoreCase)))
                        list.Add(new LanguageInfo(code, code, code));
                return list;
            }
        }
    }

    public event Action? LanguageChanged;

    /// <summary>Loads every embedded string table of the assembly. Idempotent.</summary>
    public JsonLocalizer RegisterAssembly(Assembly assembly)
    {
        lock (_gate)
        {
            if (!_registered.Add(assembly.FullName ?? assembly.GetName().Name ?? "")) return this;
        }

        foreach (var name in assembly.GetManifestResourceNames())
        {
            if (!name.StartsWith(ResourcePrefix, StringComparison.Ordinal) ||
                !name.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) continue;
            // NoiseTrace.Strings.<area>.<lang>.json
            var middle = name[ResourcePrefix.Length..^".json".Length];
            var dot = middle.LastIndexOf('.');
            if (dot <= 0) continue;
            var language = middle[(dot + 1)..];
            using var stream = assembly.GetManifestResourceStream(name);
            if (stream is null) continue;
            var table = JsonSerializer.Deserialize<Dictionary<string, string>>(stream, JsonOptions);
            if (table is not null) RegisterTable(language, table);
        }
        return this;
    }

    public void RegisterTable(string language, IReadOnlyDictionary<string, string> table)
    {
        lock (_gate)
        {
            if (!_tables.TryGetValue(language, out var target))
                _tables[language] = target = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (key, value) in table) target[key] = value;
            Rebind();
        }
    }

    /// <summary>All keys known for a language (used by tests that check en/zh-CN parity).</summary>
    public IReadOnlyCollection<string> Keys(string language)
    {
        lock (_gate)
            return _tables.TryGetValue(language, out var t) ? [.. t.Keys] : [];
    }

    public void SetLanguage(string code)
    {
        lock (_gate)
        {
            if (string.Equals(code, Language, StringComparison.OrdinalIgnoreCase)) return;
            Language = code;
            Rebind();
        }
        LanguageChanged?.Invoke();
    }

    public string Get(string key)
    {
        if (string.IsNullOrEmpty(key)) return "";
        if (key[0] == '=') return key[1..];
        var current = _current;
        if (current.TryGetValue(key, out var text)) return text;
        return _fallback.TryGetValue(key, out text) ? text : key;
    }

    public string Format(string key, params object?[] args)
    {
        var template = Get(key);
        if (args.Length == 0) return template;
        try
        {
            return string.Format(_culture, template, args);
        }
        catch (FormatException)
        {
            return template;
        }
    }

    public string Resolve(LocalizedText text)
    {
        if (text.IsEmpty) return "";
        if (text.IsLiteral) return text.Key[1..];
        if (text.Args.Count == 0) return Get(text.Key);
        var args = new object?[text.Args.Count];
        for (var i = 0; i < args.Length; i++)
        {
            var arg = text.Args[i];
            args[i] = LocalizedText.ParseArgument(arg) is { } nested ? Resolve(nested) : arg;
        }
        return Format(text.Key, args);
    }

    public bool HasKey(string key, string? language = null)
    {
        lock (_gate)
            return _tables.TryGetValue(language ?? Language, out var t) && t.ContainsKey(key);
    }

    private void Rebind()
    {
        _fallback = _tables.TryGetValue(FallbackLanguage, out var fb) ? fb : new Dictionary<string, string>();
        _current = _tables.TryGetValue(Language, out var cur) ? cur : _fallback;
        try
        {
            _culture = CultureInfo.GetCultureInfo(Language);
        }
        catch (CultureNotFoundException)
        {
            _culture = CultureInfo.InvariantCulture;
        }
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };
}
