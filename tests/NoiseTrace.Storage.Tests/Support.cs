using System.Collections;
using System.Reflection;
using NoiseTrace.Core;
using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Localization;
using NoiseTrace.Core.Sessions;
using NoiseTrace.Core.Signal;

namespace NoiseTrace.Storage.Tests;

/// <summary>A library in a temp folder that is removed afterwards.</summary>
internal sealed class TempLibrary : IDisposable
{
    public TempLibrary(SessionStoreOptions? options = null)
    {
        Base = Path.Combine(Path.GetTempPath(), "noisetrace-storage-" + Guid.NewGuid().ToString("N"));
        Root = Path.Combine(Base, "library");
        Directory.CreateDirectory(Root);
        Options = options ?? new SessionStoreOptions();
        Store = new SessionStore(Root, Options);
    }

    /// <summary>Scratch folder around the library, for archives.</summary>
    public string Base { get; }
    public string Root { get; }
    public SessionStoreOptions Options { get; }
    public SessionStore Store { get; private set; }

    public SessionStore Reopen()
    {
        Store.Dispose();
        return Store = new SessionStore(Root, Options);
    }

    public string FileOf(Guid id, string name) => Path.Combine(Store.GetSessionDirectory(id), name);

    public void Dispose()
    {
        Store.Dispose();
        for (var attempt = 0; attempt < 10; attempt++)
        {
            try
            {
                Directory.Delete(Base, true);
                return;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(50);
            }
        }
    }
}

/// <summary>Deterministic session content: element i of every stream depends on i alone.</summary>
internal static class Sample
{
    public const int Rate = 48000;
    public static readonly AnalysisConfig Config = AnalysisConfig.ForSampleRate(Rate);

    public static IReadOnlyList<SensorDescriptor> Sensors(int count = 3) =>
    [
        .. Enumerable.Range(0, count).Select(i => new SensorDescriptor
        {
            Id = $"test/device{i}/power", Hardware = (HardwareKind)(i % 3), HardwareName = $"Device {i}", Kind = SensorKind.Power,
            Role = SensorRole.GpuPower, Name = $"Power {i}", Unit = "W", Provider = "Test", Origin = DataOrigin.Simulated,
            AveragingWindowSeconds = i == 1 ? 0.5 : null, HardwareIndex = i,
        }),
    ];

    public static SessionManifest Manifest(string name = "Test") => new()
    {
        Id = Guid.NewGuid(), Name = name, Notes = "Notes – 备注", CreatedUtc = new DateTimeOffset(2026, 5, 4, 3, 2, 1, TimeSpan.Zero),
        Kind = SessionKind.FreeRecording, Origin = DataOrigin.Simulated, AppVersion = "1.2.3", TelemetryIntervalSeconds = 1,
        Audio = new AudioCaptureSummary { DeviceName = "Test microphone", Kind = AudioSourceKind.Simulator, SampleRate = Rate, Format = "48000 Hz", RawMode = Tristate.Yes, EndpointVolume = 0.5f },
        Machine = new MachineInfo { CpuName = "Test CPU", GpuNames = ["Test GPU"], TotalMemoryMegabytes = 32768 },
        Tags = ["a", "b"],
    };

    public static double FrameTime(long i) => 0.17 + i * Config.HopSize / (double)Rate;

    public static FeatureFrame Frame(long i, int tones = -1)
    {
        var bands = new float[Config.Bands.Count];
        for (var b = 0; b < bands.Length; b++) bands[b] = (i + b) % 17 == 0 ? float.NaN : -30 - b - i % 50;
        var peaks = new TonalPeak[tones >= 0 ? tones : (int)(i % (Config.MaxTones + 1))];
        for (var t = 0; t < peaks.Length; t++) peaks[t] = new TonalPeak(1000 * (t + 1) + i % 100, -40 - t, t == 2 ? float.NaN : 12.5f - t);
        return new FeatureFrame
        {
            Time = FrameTime(i), RmsDb = -40 + i % 7, PeakDb = -20 - i % 11, ClipFraction = i % 13 / 1000f, NoiseFloorDb = i % 19 == 0 ? float.NaN : -90,
            CentroidHz = 1500 + i % 300, Flatness = 0.25f, FluxDb = i % 5, Kurtosis = i % 23 == 0 ? float.NegativeInfinity : 0.5f, BandDb = bands, Tones = peaks,
            Discontinuity = i % 29 == 0,
        };
    }

    public static float[] Column(long i)
    {
        var db = new float[Config.SpectrogramBins];
        for (var r = 0; r < db.Length; r++) db[r] = -130 + (i * 7 + r * 3) % 120;
        return db;
    }

    public static float Broadband(long i) => (i % 1009 + 1) / 1010f;
    public static float HighBand(long i) => (i % 499 + 1) / 5000f;

    public static void Envelope(ISessionRecorder recorder, long first, int count)
    {
        var broad = new float[count];
        var high = new float[count];
        for (var k = 0; k < count; k++) (broad[k], high[k]) = (Broadband(first + k), HighBand(first + k));
        recorder.AppendEnvelope(first / 250.0, broad, high);
    }

    public static TelemetrySample Telemetry(long i, int sensors = 3)
    {
        var values = new float[sensors];
        for (var s = 0; s < sensors; s++) values[s] = (i + s) % 10 == 0 ? float.NaN : 100 * s + i % 60 + 0.25f;
        return new TelemetrySample(i + 1, values);
    }

    /// <summary>A ramp whose every 16-bit step is distinguishable.</summary>
    public static float Pcm(long i) => (i % 20000 - 10000) / 32767f;

    public static float[] Pcm(long first, int count)
    {
        var samples = new float[count];
        for (var k = 0; k < count; k++) samples[k] = Pcm(first + k);
        return samples;
    }

    /// <summary>Appends audio faster than real time without overrunning the queue.</summary>
    public static void Audio(ISessionRecorder recorder, long first, long count)
    {
        for (long done = 0; done < count; done += Rate)
        {
            recorder.AppendAudio(Pcm(first + done, (int)Math.Min(Rate, count - done)));
            Assert.True(((ISessionRecorderDiagnostics)recorder).WaitForDrain(TimeSpan.FromSeconds(20)));
        }
    }

    /// <summary>A finished session with every part filled.</summary>
    public static async Task<SessionManifest> RecordAsync(SessionStore store, int frames = 60, bool audio = false, SessionManifest? manifest = null,
        IReadOnlyList<SensorDescriptor>? sensors = null)
    {
        sensors ??= Sensors();
        await using var recorder = store.BeginSession(manifest ?? Manifest(), Config, sensors, new RecordingOptions { SaveAudio = audio });
        Append(recorder, frames, audio, sensors.Count);
        return await recorder.CompleteAsync();
    }

    public static void Append(ISessionRecorder recorder, int frames, bool audio, int sensors = 3)
    {
        var seconds = frames * Config.HopSize / (double)Rate;
        for (var i = 0; i < frames; i++)
        {
            recorder.AppendFeature(Frame(i));
            recorder.AppendSpectrogramColumn(FrameTime(i), Column(i));
        }
        Envelope(recorder, 0, (int)(seconds * 250));
        for (var i = 0; i < (int)seconds; i++) recorder.AppendTelemetry(Telemetry(i, sensors));
        if (audio) Audio(recorder, 0, frames * Config.HopSize);
        recorder.AddEvent(new TimelineEvent { Time = 1, Kind = EventKind.LoadStarted });
        recorder.AddEvent(new TimelineEvent { Time = 2, Kind = EventKind.Custom, Label = "用户标记 \"quoted\"" });
        recorder.AddEvent(new TimelineEvent { Time = 0.5, Kind = EventKind.Suspended, Origin = EventOrigin.Automatic });
        recorder.AddSegment(new SessionSegment { Id = "idle#1", Start = 0, End = 2, Condition = "idle", Label = new LocalizedText("engine.idle", 1, "@engine.arg") });
        recorder.AddSegment(new SessionSegment { Id = "load#1", Start = 2, End = 4, Condition = "load", Label = LocalizedText.Literal("Last"), Repeat = 2, PositionId = "front" });
        recorder.SetMap(new AcousticMapInfo { LayoutId = "tower", DistanceNote = "10 cm", Positions = [new MapPosition { Id = "front", Label = new LocalizedText("map.front"), X = 0.25, Y = 0.75 }] });
    }

    public static void AssertFrames(FeatureSeries actual, int count)
    {
        Assert.Equal(count, actual.Count);
        Same.Assert(FeatureSeries.FromFrames(Config, [.. Enumerable.Range(0, count).Select(i => Frame(i))]), actual);
    }

    public static void AssertColumns(SpectrogramSeries actual, int count)
    {
        Assert.Equal(count, actual.Columns);
        Assert.Equal(count * actual.Bins, actual.Data.Length);
        for (var c = 0; c < count; c++)
        {
            Assert.Equal(FrameTime(c), actual.Time[c]);
            var expected = Column(c);
            for (var r = 0; r < expected.Length; r++)
                if (actual.Data[c * actual.Bins + r] != actual.DbToByte(expected[r])) Assert.Fail($"Column {c}, row {r}");
        }
    }
}

/// <summary>
/// Compares two object graphs member by member through reflection, so that a field added to Core later is compared as
/// well. NaN equals NaN, lists are compared by content.
/// </summary>
internal static class Same
{
    public static void Assert(object? expected, object? actual) => Compare(expected, actual, "$");

    private static void Compare(object? expected, object? actual, string path)
    {
        if (expected is null || actual is null)
        {
            if (!(expected is null && actual is null)) Xunit.Assert.Fail($"{path}: expected {expected ?? "null"}, got {actual ?? "null"}");
            return;
        }
        var type = expected.GetType();
        if (type.IsPrimitive || type.IsEnum || expected is string or Guid or DateTimeOffset or decimal)
        {
            // Equals (not ==) treats NaN as equal to itself; the bit check tells 0.0 from -0.0.
            var equal = expected.Equals(actual) && (expected, actual) switch
            {
                (double a, double b) => double.IsNegative(a) == double.IsNegative(b) || double.IsNaN(a),
                (float a, float b) => float.IsNegative(a) == float.IsNegative(b) || float.IsNaN(a),
                _ => true,
            };
            if (!equal) Xunit.Assert.Fail($"{path}: expected {expected}, got {actual}");
            return;
        }
        if (expected is IDictionary or IEnumerable && IsDictionary(type))
        {
            var left = ((IEnumerable)expected).Cast<object>().Select(Pair).OrderBy(p => (string)p.Key, StringComparer.Ordinal).ToList();
            var right = ((IEnumerable)actual).Cast<object>().Select(Pair).OrderBy(p => (string)p.Key, StringComparer.Ordinal).ToList();
            if (!left.Select(p => p.Key).SequenceEqual(right.Select(p => p.Key))) Xunit.Assert.Fail($"{path}: keys differ");
            for (var i = 0; i < left.Count; i++) Compare(left[i].Value, right[i].Value, $"{path}[{left[i].Key}]");
            return;
        }
        if (expected is IEnumerable a1 && actual is IEnumerable b1)
        {
            var left = a1.Cast<object?>().ToList();
            var right = b1.Cast<object?>().ToList();
            if (left.Count != right.Count) Xunit.Assert.Fail($"{path}: expected {left.Count} elements, got {right.Count}");
            for (var i = 0; i < left.Count; i++) Compare(left[i], right[i], $"{path}[{i}]");
            return;
        }
        if (actual.GetType() != type) Xunit.Assert.Fail($"{path}: expected a {type.Name}, got a {actual.GetType().Name}");
        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.GetIndexParameters().Length == 0))
            Compare(property.GetValue(expected), property.GetValue(actual), $"{path}.{property.Name}");
        foreach (var field in type.GetFields(BindingFlags.Public | BindingFlags.Instance))
            Compare(field.GetValue(expected), field.GetValue(actual), $"{path}.{field.Name}");
    }

    private static bool IsDictionary(Type type) =>
        type.GetInterfaces().Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IReadOnlyDictionary<,>));

    private static (object Key, object? Value) Pair(object pair) =>
        (pair.GetType().GetProperty("Key")!.GetValue(pair)!, pair.GetType().GetProperty("Value")!.GetValue(pair));
}

/// <summary>
/// Fills every settable property of a type with a value that differs from its default, recursively, so that a round trip
/// covers fields nobody listed by hand.
/// </summary>
internal sealed class Filler
{
    private static readonly double[] Numbers = [1.1, double.NaN, -0.0, double.PositiveInfinity, double.Epsilon, 1e300, Math.PI, double.NegativeInfinity, -7.25, 0.1 + 0.2];
    private int _next;

    public HashSet<string> Touched { get; } = [];

    /// <summary>Put into every string when set.</summary>
    public string? Text { get; init; }

    public T Create<T>() => (T)Create(typeof(T), 0)!;

    private object? Create(Type type, int depth)
    {
        var n = _next++;
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (type == typeof(string) && Text is not null) return $"{n} {Text}";
        if (type == typeof(string)) return $"text {n} \"quoted\" \\ C:\\x <&> 中文 😀\n\t'";
        if (type == typeof(bool)) return true;
        if (type == typeof(int)) return n % 5 == 0 ? int.MinValue + n : 1 + n;
        if (type == typeof(long)) return long.MaxValue - n;
        if (type == typeof(double)) return Numbers[n % Numbers.Length];
        if (type == typeof(float)) return n % 4 == 0 ? float.NaN : (float)(0.1 * n);
        if (type == typeof(Guid)) return new Guid(n + 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11);
        if (type == typeof(DateTimeOffset)) return new DateTimeOffset(2026, 1, 2, 3, 4, 5, 678, TimeSpan.FromHours(8)).AddTicks(n + 1);
        if (type.IsEnum)
        {
            var values = Enum.GetValues(type);
            return values.GetValue(1 + n % (values.Length - 1));
        }
        if (type == typeof(LocalizedText))
            return (n % 3) switch
            {
                0 => new LocalizedText("key." + n, 1.5, "@arg.key", "", Text ?? "中文"),
                1 => LocalizedText.Literal($"literal \" {n} {Text}"),
                _ => new LocalizedText("key." + n),
            };
        if (type.IsArray) return Fill(type.GetElementType()!, depth);
        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IReadOnlyList<>)) return Fill(type.GetGenericArguments()[0], depth);
        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IReadOnlyDictionary<,>))
        {
            var dictionary = (IDictionary)Activator.CreateInstance(typeof(Dictionary<,>).MakeGenericType(type.GetGenericArguments()))!;
            for (var i = 0; i < 4; i++) dictionary["key " + i] = Create(type.GetGenericArguments()[1], depth + 1);
            return dictionary;
        }

        var instance = Activator.CreateInstance(type) ?? throw new InvalidOperationException(type.Name);
        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (property.SetMethod is null) continue;
            property.SetValue(instance, Create(property.PropertyType, depth + 1));
            Touched.Add($"{type.Name}.{property.Name}");
        }
        return instance;
    }

    private Array Fill(Type element, int depth)
    {
        var array = Array.CreateInstance(element, 3);
        for (var i = 0; i < array.Length; i++) array.SetValue(Create(element, depth + 1), i);
        return array;
    }
}
