using System.Collections.Concurrent;
using System.ComponentModel;
using System.Globalization;
using Avalonia.Data;
using Avalonia.Markup.Xaml;
using NoiseTrace.Core;
using NoiseTrace.Core.Localization;

namespace NoiseTrace.App.Localization;

/// <summary>Application-wide access to localized text. The language changes at run time; bound text follows.</summary>
public static class Loc
{
    private static readonly ConcurrentDictionary<string, LocalizedValue> Values = new(StringComparer.Ordinal);

    public static JsonLocalizer Current { get; } = new JsonLocalizer().RegisterAssembly(typeof(Loc).Assembly).RegisterAssembly(typeof(Terms).Assembly);

    public static string T(string key) => Current.Get(key);

    public static string T(string key, params object?[] args) => Current.Format(key, args);

    /// <summary>Name of an enum value from the shared vocabulary.</summary>
    public static string Term<T>(T value) where T : struct, Enum => Current.Get(Terms.Key(value));

    public static bool IsChinese => Current.Language.StartsWith("zh", StringComparison.OrdinalIgnoreCase);

    /// <summary>The language to use when the user has not chosen one.</summary>
    public static string SystemDefault() =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "zh" ? "zh-CN" : "en";

    internal static LocalizedValue Observe(string key) => Values.GetOrAdd(key, static k => new LocalizedValue(k));
}

/// <summary>Bindable text of one key. One shared instance per key lives for the whole process.</summary>
public sealed class LocalizedValue : INotifyPropertyChanged
{
    private static readonly PropertyChangedEventArgs ValueChanged = new(nameof(Value));
    private readonly string _key;

    internal LocalizedValue(string key)
    {
        _key = key;
        Loc.Current.LanguageChanged += () => PropertyChanged?.Invoke(this, ValueChanged);
    }

    public string Value => Loc.T(_key);

    public event PropertyChangedEventHandler? PropertyChanged;
}

/// <summary><c>{l:T nav.overview}</c>: localized text that updates when the language changes.</summary>
public sealed class TExtension(string key) : MarkupExtension
{
    public string Key { get; set; } = key;

    public override object ProvideValue(IServiceProvider serviceProvider) =>
        new ReflectionBinding(nameof(LocalizedValue.Value)) { Source = Loc.Observe(Key), Mode = BindingMode.OneWay };
}
