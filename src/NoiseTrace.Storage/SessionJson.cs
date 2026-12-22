using System.Reflection;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using NoiseTrace.Core;
using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Localization;
using NoiseTrace.Core.Sessions;

namespace NoiseTrace.Storage;

/// <summary>
/// The JSON conventions of the session format (see docs/SESSION_FORMAT.md): camelCase property names, enums as
/// their names, NaN and infinities as the strings "NaN" / "Infinity" / "-Infinity", null members omitted, unknown
/// properties ignored and missing optional ones defaulted, <see cref="LocalizedText"/> as
/// <c>{"key": "...", "args": ["..."]}</c>. Other modules may use these options to write the same dialect.
/// </summary>
public static class SessionJson
{
    /// <summary>Indented (human-readable) variant; used for the small files.</summary>
    public static JsonSerializerOptions Options { get; } = Create(indented: true, scrub: false);

    /// <summary>Single-line variant; used for analysis.json and the index.</summary>
    public static JsonSerializerOptions CompactOptions { get; } = Create(indented: false, scrub: false);

    internal static JsonSerializerOptions ScrubOptions { get; } = Create(indented: true, scrub: true);

    internal static JsonSerializerOptions ScrubCompactOptions { get; } = Create(indented: false, scrub: true);

    internal static byte[] Serialize<T>(T value, bool indented = true) =>
        JsonSerializer.SerializeToUtf8Bytes(value, indented ? Options : CompactOptions);

    /// <summary>
    /// Like <see cref="Options"/>, but an explicit null for a member that is never null is an error, so that no code
    /// behind the store meets one.
    /// </summary>
    private static JsonSerializerOptions StrictOptions { get; } = Create(indented: false, scrub: false, strict: true);

    /// <summary>Parses a document of the session format. Lists never contain null, so a null element is an error as well.</summary>
    /// <exception cref="JsonException">Not valid for <typeparamref name="T"/>.</exception>
    internal static T? Deserialize<T>(ReadOnlySpan<byte> utf8)
    {
        utf8 = StripBom(utf8);
        var reader = new Utf8JsonReader(utf8, new JsonReaderOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        var previous = JsonTokenType.None;
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.Null && reader.CurrentDepth > 0 && previous != JsonTokenType.PropertyName)
                throw new JsonException("A list contains null.");
            previous = reader.TokenType;
        }
        return JsonSerializer.Deserialize<T>(utf8, StrictOptions);
    }

    /// <summary>
    /// Parses a manifest. Explicit nulls are tolerated here and replaced by <see cref="SessionStore.Sanitize"/>: a
    /// manifest edited by hand should not cost the user the session.
    /// </summary>
    internal static SessionManifest? DeserializeManifest(ReadOnlySpan<byte> utf8) =>
        JsonSerializer.Deserialize<SessionManifest>(StripBom(utf8), Options);

    /// <summary>Reads and parses a JSON file. Returns default when the file does not exist.</summary>
    /// <exception cref="JsonException">The file is not valid for <typeparamref name="T"/>.</exception>
    internal static T? ReadFile<T>(string path) => ReadBytes(path) is { } bytes ? Deserialize<T>(bytes) : default;

    /// <inheritdoc cref="ReadFile{T}"/>
    internal static SessionManifest? ReadManifestFile(string path) => ReadBytes(path) is { } bytes ? DeserializeManifest(bytes) : null;

    private static byte[]? ReadBytes(string path)
    {
        try
        {
            return File.ReadAllBytes(path);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    internal static ReadOnlySpan<byte> StripBom(ReadOnlySpan<byte> utf8) =>
        utf8.StartsWith(Encoding.UTF8.Preamble) ? utf8[Encoding.UTF8.Preamble.Length..] : utf8;

    private static JsonSerializerOptions Create(bool indented, bool scrub, bool strict = false)
    {
        var resolver = new DefaultJsonTypeInfoResolver();
        if (scrub) resolver.Modifiers.Add(RedactionJson.KeepIdentifiersVerbatim);
        var options = new JsonSerializerOptions
        {
            WriteIndented = indented,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
            NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            IgnoreReadOnlyProperties = true,
            RespectNullableAnnotations = strict,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
            // Files stay on the user's disk or travel inside a zip; they are never embedded in HTML, so keeping
            // non-ASCII text (Chinese notes, "°C") readable is worth more than HTML-safe escaping.
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            TypeInfoResolver = resolver,
        };
        options.Converters.Add(new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false));
        options.Converters.Add(new LocalizedTextJsonConverter(scrub));
        if (scrub) options.Converters.Add(new ScrubbingStringConverter());
        options.MakeReadOnly();
        return options;
    }
}

/// <summary>sensors.json</summary>
internal sealed record SensorsDocument
{
    public int Version { get; init; } = 1;
    public IReadOnlyList<SensorDescriptor> Sensors { get; init; } = [];
}

/// <summary>events.json</summary>
internal sealed record EventsDocument
{
    public int Version { get; init; } = 1;
    public IReadOnlyList<TimelineEvent> Events { get; init; } = [];
}

/// <summary>segments.json</summary>
internal sealed record SegmentsDocument
{
    public int Version { get; init; } = 1;
    public IReadOnlyList<SessionSegment> Segments { get; init; } = [];
}

/// <summary>
/// <see cref="LocalizedText"/> as <c>{"key": "...", "args": [...]}</c> ("args" omitted when empty). A bare JSON
/// string is accepted on read as a key without arguments. In scrub mode literal keys ("=text") and plain
/// arguments pass through the active <see cref="TextScrubber"/>; message keys and "@key" arguments never do.
/// </summary>
internal sealed class LocalizedTextJsonConverter(bool scrub) : JsonConverter<LocalizedText>
{
    public override LocalizedText Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String) return new LocalizedText { Key = reader.GetString() ?? "" };
        if (reader.TokenType != JsonTokenType.StartObject)
            throw new JsonException("A localized text must be a JSON string or an object with \"key\" and \"args\".");

        var key = "";
        List<string>? args = null;
        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            if (reader.TokenType != JsonTokenType.PropertyName) throw new JsonException("Malformed localized text.");
            var name = reader.GetString();
            if (!reader.Read()) throw new JsonException("Malformed localized text.");
            if (string.Equals(name, "key", StringComparison.OrdinalIgnoreCase))
            {
                key = ReadScalar(ref reader);
            }
            else if (string.Equals(name, "args", StringComparison.OrdinalIgnoreCase))
            {
                if (reader.TokenType == JsonTokenType.Null) continue;
                if (reader.TokenType != JsonTokenType.StartArray) throw new JsonException("\"args\" must be an array.");
                args = [];
                while (reader.Read() && reader.TokenType != JsonTokenType.EndArray) args.Add(ReadScalar(ref reader));
            }
            else
            {
                reader.Skip();
            }
        }
        return new LocalizedText { Key = key, Args = args is null or { Count: 0 } ? Array.Empty<string>() : args.ToArray() };
    }

    private static string ReadScalar(ref Utf8JsonReader reader) => reader.TokenType switch
    {
        JsonTokenType.String => reader.GetString() ?? "",
        JsonTokenType.Null => "",
        JsonTokenType.True => "true",
        JsonTokenType.False => "false",
        JsonTokenType.Number => Encoding.UTF8.GetString(reader.HasValueSequence ? System.Buffers.BuffersExtensions.ToArray(reader.ValueSequence) : reader.ValueSpan),
        _ => throw new JsonException("Localized text keys and arguments must be scalars."),
    };

    public override void Write(Utf8JsonWriter writer, LocalizedText value, JsonSerializerOptions options)
    {
        var scrubber = scrub ? RedactionJson.Current : null;
        var key = value.Key ?? "";
        if (scrubber is not null && key.StartsWith('=')) key = "=" + scrubber.Apply(key[1..]);
        writer.WriteStartObject();
        writer.WriteString("key", key);
        if (value.Args is { Count: > 0 } args)
        {
            writer.WriteStartArray("args");
            foreach (var arg in args)
            {
                var text = arg ?? "";
                // "@key" arguments are message keys resolved at display time; everything else is data.
                if (scrubber is not null && !(text.Length > 1 && text[0] == '@')) text = scrubber.Apply(text);
                writer.WriteStringValue(text);
            }
            writer.WriteEndArray();
        }
        writer.WriteEndObject();
    }
}

/// <summary>
/// Serialisation hooks used only while producing a redacted copy: every string value and dictionary key goes
/// through the <see cref="TextScrubber"/> that is active on the calling thread, except properties that hold
/// identifiers NoiseTrace itself defines (message keys, condition tags, layout ids ...), which must stay intact
/// for the copy to remain usable.
/// </summary>
internal static class RedactionJson
{
    [ThreadStatic] private static TextScrubber? t_current;

    public static TextScrubber? Current => t_current;

    /// <summary>
    /// CLR properties whose strings are machine identifiers defined by NoiseTrace and never contain user,
    /// device or hardware names. Everything else is scrubbed, so a property added to Core later is protected by
    /// default.
    /// </summary>
    private static readonly HashSet<(Type Type, string Property)> Identifiers =
    [
        (typeof(SessionManifest), nameof(SessionManifest.GuidedTestId)),
        (typeof(SessionManifest), nameof(SessionManifest.AppVersion)),
        (typeof(SensorDescriptor), nameof(SensorDescriptor.Unit)),
        (typeof(SessionSegment), nameof(SessionSegment.Id)),
        (typeof(SessionSegment), nameof(SessionSegment.Condition)),
        (typeof(SessionSegment), nameof(SessionSegment.PositionId)),
        (typeof(MapPosition), nameof(MapPosition.Id)),
        (typeof(AcousticMapInfo), nameof(AcousticMapInfo.LayoutId)),
        (typeof(Finding), nameof(Finding.Id)),
        (typeof(AssociationResult), nameof(AssociationResult.FeatureId)),
        (typeof(AssociationResult), nameof(AssociationResult.SensorUnit)),
        (typeof(ConditionComparison), nameof(ConditionComparison.ConditionA)),
        (typeof(ConditionComparison), nameof(ConditionComparison.ConditionB)),
        (typeof(MapPointResult), nameof(MapPointResult.PositionId)),
        (typeof(MapResult), nameof(MapResult.LayoutId)),
        (typeof(AnalysisReport), nameof(AnalysisReport.AppVersion)),
    ];

    public static void KeepIdentifiersVerbatim(JsonTypeInfo info)
    {
        if (info.Kind != JsonTypeInfoKind.Object) return;
        foreach (var property in info.Properties)
        {
            var clrName = (property.AttributeProvider as MemberInfo)?.Name ?? property.Name;
            if (property.PropertyType == typeof(string) && Identifiers.Contains((info.Type, clrName)))
                property.CustomConverter = VerbatimStringConverter.Instance;
            else if (property.PropertyType == typeof(IReadOnlyDictionary<string, double>) &&
                     info.Type == typeof(Finding) && clrName == nameof(Finding.Metrics))
                property.CustomConverter = VerbatimMetricsConverter.Instance; // stable snake_case metric names
        }
    }

    /// <summary>Serialises <paramref name="value"/> with every free-text string passed through <paramref name="scrubber"/>.</summary>
    public static byte[] Serialize<T>(T value, TextScrubber scrubber, bool indented)
    {
        var previous = t_current;
        t_current = scrubber;
        try
        {
            return JsonSerializer.SerializeToUtf8Bytes(value, indented ? SessionJson.ScrubOptions : SessionJson.ScrubCompactOptions);
        }
        finally
        {
            t_current = previous;
        }
    }

    private sealed class VerbatimStringConverter : JsonConverter<string>
    {
        public static readonly VerbatimStringConverter Instance = new();

        public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            reader.GetString();

        public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value);
    }

    private sealed class VerbatimMetricsConverter : JsonConverter<IReadOnlyDictionary<string, double>>
    {
        public static readonly VerbatimMetricsConverter Instance = new();

        public override IReadOnlyDictionary<string, double>? Read(ref Utf8JsonReader reader, Type typeToConvert,
            JsonSerializerOptions options) =>
            JsonSerializer.Deserialize<Dictionary<string, double>>(ref reader, SessionJson.CompactOptions);

        public override void Write(Utf8JsonWriter writer, IReadOnlyDictionary<string, double> value,
            JsonSerializerOptions options)
        {
            writer.WriteStartObject();
            foreach (var (name, number) in value)
            {
                writer.WritePropertyName(name);
                if (double.IsFinite(number)) writer.WriteNumberValue(number);
                else writer.WriteStringValue(double.IsNaN(number) ? "NaN" : number > 0 ? "Infinity" : "-Infinity");
            }
            writer.WriteEndObject();
        }
    }
}

/// <summary>Scrubs every string value and every string dictionary key it is asked to write.</summary>
internal sealed class ScrubbingStringConverter : JsonConverter<string>
{
    public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.GetString();

    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) =>
        writer.WriteStringValue(Scrub(value));

    public override string ReadAsPropertyName(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.GetString() ?? "";

    public override void WriteAsPropertyName(Utf8JsonWriter writer, string value, JsonSerializerOptions options) =>
        writer.WritePropertyName(Scrub(value));

    private static string Scrub(string value) => RedactionJson.Current is { } scrubber ? scrubber.Apply(value) : value;
}
