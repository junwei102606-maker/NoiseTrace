using NoiseTrace.Core.Localization;

namespace NoiseTrace.Core;

/// <summary>
/// The shared vocabulary: how enum values are named to the user. The app, the reports and the analysis texts all use these
/// entries (string table <c>core</c>), so the same thing has the same name everywhere.
/// </summary>
public static class Terms
{
    /// <summary>Key of an enum value: <c>term.&lt;EnumName&gt;.&lt;Value&gt;</c>.</summary>
    public static string Key<T>(T value) where T : struct, Enum => $"term.{typeof(T).Name}.{value}";

    public static LocalizedText Text<T>(T value) where T : struct, Enum => new(Key(value));
}
