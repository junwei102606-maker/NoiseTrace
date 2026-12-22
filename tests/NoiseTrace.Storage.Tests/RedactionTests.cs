using NoiseTrace.Core;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Localization;
using NoiseTrace.Core.Sessions;

namespace NoiseTrace.Storage.Tests;

public sealed class RedactionTests
{
    private const string Cpu = "Intel(R) Core(TM) i7-13700K", Gpu = "NVIDIA GeForce RTX 4080 SUPER", Gpu2 = "AMD Radeon(TM) Graphics", Board = "ASUS ROG STRIX Z790-E";
    private const string CpuInSensors = "Intel Core i7-13700K";
    private const string Maker ="Contoso Computers", Model = "Workbench 9000", Os = "Microsoft Windows 11 Pro 10.0.26100", Disk = "Samsung SSD 990 PRO 2TB";
    private const string Microphone = "麦克风 (Yeti Stereo \"X\" Microphone)", User = "wangxiaoming", Machine = "DESKTOP-7QX2";
    private const string Profile = @"C:\Users\" + User;

    private static readonly RedactionContext Context = new() { UserNames = [User, "王芳"], ProfilePaths = [Profile], MachineNames = [Machine] };

    /// <summary>Everything that must not be found, per option.</summary>
    private static readonly Dictionary<string, string[]> Secrets = new()
    {
        ["hardware"] = [Cpu, "13700K", Gpu, "4080", Gpu2, "Radeon", Board, "Z790", Disk, "990 PRO"],
        ["device"] = [Microphone, "Yeti"],
        ["system"] = [Maker, "Contoso", Model, "Workbench", "26100", Machine, Board, "Z790"],
        ["user"] = [User, "王芳", "Users\\", "Users/"],
        ["notes"] = ["private remark"],
    };

    private static SensorDescriptor Sensor(string id, HardwareKind kind, string hardware, string name, int index = 0) => new()
    {
        Id = id, Hardware = kind, HardwareName = hardware, Kind = SensorKind.Power, Role = SensorRole.GpuPower, Name = name, Unit = "W", Provider = "NVML", HardwareIndex = index,
    };

    private static readonly SensorDescriptor[] Sensors =
    [
        Sensor("nvml/gpu0/power", HardwareKind.Gpu, Gpu, "GPU power"),
        Sensor($"lhm/{Gpu}/fan", HardwareKind.Gpu, Gpu, $"{Gpu} Fan 1"),
        Sensor("lhm/gpu1/power", HardwareKind.Gpu, Gpu2, "Power", 1),
        Sensor("lhm/cpu0/power", HardwareKind.Cpu, CpuInSensors, "Package of " + Cpu.ToUpperInvariant()),
        Sensor("lhm/board/temp", HardwareKind.Motherboard, Board, "Temperature"),
        Sensor("lhm/disk0/temp", HardwareKind.Storage, Disk, "Temperature"),
    ];

    private static string Everything => $"{Cpu}; {Gpu}, {Gpu2}/{Board} {Maker} {Model} {Os} {Disk} {Microphone} {User} 王芳说 {Machine} {Profile}\\Documents\\x.wav C:/Users/{User}/y /home/{User}/z {Profile.ToUpperInvariant()}";

    /// <summary>A session with the sensitive strings in every field that can hold text.</summary>
    private static async Task<SessionManifest> RecordAsync(SessionStore store)
    {
        var manifest = Sample.Manifest("Test " + Everything) with
        {
            Notes = "private remark " + Everything, Tags = ["tag " + Everything],
            Audio = new AudioCaptureSummary { DeviceName = Microphone, SampleRate = Sample.Rate, Format = "48000 Hz" },
            Machine = new MachineInfo { CpuName = Cpu, GpuNames = [Gpu, Gpu2], MotherboardName = Board, SystemManufacturer = Maker, SystemModel = Model, OsDescription = Os },
        };
        await using var recorder = store.BeginSession(manifest, Sample.Config, Sensors, new RecordingOptions { SaveAudio = true });
        for (var i = 0; i < 5; i++) recorder.AppendFeature(Sample.Frame(i));
        recorder.AppendAudio(Sample.Pcm(0, 4800));
        recorder.AddEvent(new TimelineEvent { Time = 1, Kind = EventKind.Custom, Label = Everything });
        recorder.AddSegment(new SessionSegment { Id = "a#1", Start = 0, End = 1, Condition = "a", Label = LocalizedText.Literal(Everything) });
        recorder.SetMap(new AcousticMapInfo { LayoutId = "custom", DistanceNote = Everything, Positions = [new MapPosition { Id = "p", Label = new LocalizedText("map.custom", Everything), IsCustom = true }] });
        var completed = await recorder.CompleteAsync();

        // Every text of the report, whatever field it is in; identifiers NoiseTrace defines itself stay as they are.
        var report = new Filler { Text = Everything }.Create<AnalysisReport>();
        store.SaveAnalysis(completed.Id, report with
        {
            AppVersion = "1", Map = report.Map! with { LayoutId = "custom", Points = [.. report.Map.Points.Select(p => p with { PositionId = "p" })] },
            Findings = [.. report.Findings.Select(f => f with { Id = "f", Metrics = new Dictionary<string, double> { ["level_db"] = 1 } })],
            Associations = [.. report.Associations.Select(a => a with { FeatureId = "level", SensorUnit = "W", SensorId = Sensors[1].Id })],
            Comparisons = [.. report.Comparisons.Select(c => c with { ConditionA = "a", ConditionB = "b" })],
        });
        return store.GetManifest(completed.Id)!;
    }

    /// <summary>Every byte of the archive as it lies on disk and after unpacking, searched in the encodings text could have.</summary>
    private static string? Find(string archive, string secret)
    {
        var parts = new List<(string Name, byte[] Bytes)> { ("the container", File.ReadAllBytes(archive)) };
        using (var zip = ZipFile.OpenRead(archive))
            foreach (var entry in zip.Entries)
            {
                using var stream = entry.Open();
                var copy = new MemoryStream();
                stream.CopyTo(copy);
                parts.Add((entry.FullName, copy.ToArray()));
            }
        foreach (var (name, bytes) in parts)
        {
            foreach (var needle in new[] { secret, JsonSerializer.Serialize(secret)[1..^1], JsonSerializer.Serialize(secret, SessionJson.Options)[1..^1] })
            foreach (var encoding in new[] { Encoding.UTF8, Encoding.Unicode })
                if (encoding.GetString(bytes).Contains(needle, StringComparison.OrdinalIgnoreCase) || bytes.AsSpan().IndexOf(encoding.GetBytes(needle)) >= 0) return name;
            // Whatever escapes were used: compare the decoded strings too.
            if (name.EndsWith(".json", StringComparison.Ordinal) && Strings(JsonDocument.Parse(bytes).RootElement).Any(s => s.Contains(secret, StringComparison.OrdinalIgnoreCase))) return name;
        }
        return null;
    }

    private static IEnumerable<string> Strings(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.String => [element.GetString()!],
        JsonValueKind.Array => element.EnumerateArray().SelectMany(Strings),
        JsonValueKind.Object => element.EnumerateObject().SelectMany(p => Strings(p.Value).Prepend(p.Name)),
        _ => [],
    };

    [Fact]
    public async Task Nothing_sensitive_is_left_in_the_exported_bytes()
    {
        using var library = new TempLibrary(new SessionStoreOptions { RedactionContext = Context });
        var manifest = await RecordAsync(library.Store);
        var path = Path.Combine(library.Base, "x.ntsession");

        // The search does find the strings when nothing is redacted.
        await library.Store.ExportAsync(manifest.Id, path, new SessionExportOptions());
        Assert.All(Secrets.Values.SelectMany(s => s), s => Assert.NotNull(Find(path, s)));

        (string Name, RedactionOptions Options)[] cases =
        [
            ("hardware", RedactionOptions.None with { HideHardwareNames = true }),
            ("device", RedactionOptions.None with { HideDeviceNames = true }),
            ("system", RedactionOptions.None with { HideSystemIdentity = true }),
            ("user", RedactionOptions.None with { HideUserNames = true }),
            ("notes", RedactionOptions.None with { HideNotes = true }),
        ];
        foreach (var (name, options) in cases)
        {
            await library.Store.ExportAsync(manifest.Id, path, new SessionExportOptions { Redaction = options });
            foreach (var secret in Secrets[name]) Assert.True(Find(path, secret) is null, $"{name}: \"{secret}\" is in {Find(path, secret)}");
            // One option hides its own kind only. (The board is both hardware and system identity.)
            if (name != "user") Assert.NotNull(Find(path, User));
            if (name != "hardware") Assert.NotNull(Find(path, "4080"));
            if (name != "device") Assert.NotNull(Find(path, "Yeti"));
        }

        await library.Store.ExportAsync(manifest.Id, path, new SessionExportOptions { Redaction = RedactionOptions.Everything });
        foreach (var secret in Secrets.Values.SelectMany(s => s)) Assert.True(Find(path, secret) is null, $"\"{secret}\" is in {Find(path, secret)}");

        // The archive is still a session, and the one in the library is unchanged.
        using var other = new TempLibrary();
        var data = other.Store.Load(await other.Store.ImportAsync(path));
        Assert.Equal(5, data.Features!.Count);
        Assert.Equal("", data.Manifest.Notes);
        Assert.Equal("Microphone", data.Manifest.Audio.DeviceName);
        Assert.Equal(["GPU 1", "GPU 1", "GPU 2", "CPU", "Motherboard", "Drive"], data.Telemetry.Sensors.Select(s => s.HardwareName));
        Assert.Equal(["GPU 1", "GPU 2"], data.Manifest.Machine!.GpuNames);
        Assert.Equal("Windows", data.Manifest.Machine.OsDescription);
        Assert.Null(data.Manifest.Machine.SystemModel);
        // Associations still point at their sensor.
        Assert.All(data.Analysis!.Associations, a => Assert.True(data.Telemetry.IndexOf(a.SensorId) == 1, a.SensorId));
        Same.Assert(manifest, library.Store.GetManifest(manifest.Id));
        Assert.Equal(CpuInSensors, library.Store.Load(manifest.Id).Telemetry.Sensors[3].HardwareName);
    }

    [Fact]
    public async Task Loaded_sessions_are_redacted_the_same_way()
    {
        using var library = new TempLibrary(new SessionStoreOptions { RedactionContext = Context });
        var data = library.Store.Load((await RecordAsync(library.Store)).Id);
        var redacted = SessionRedactor.Redact(data, RedactionOptions.Everything, Context);
        var json = JsonSerializer.Serialize(new object?[] { redacted.Manifest, redacted.Telemetry.Sensors, redacted.Events, redacted.Segments, redacted.Map, redacted.Analysis }, SessionJson.Options);
        var texts = Strings(JsonDocument.Parse(json).RootElement).ToList();
        foreach (var secret in Secrets.Values.SelectMany(s => s)) Assert.DoesNotContain(texts, t => t.Contains(secret, StringComparison.OrdinalIgnoreCase));
        Assert.Same(data.Features, redacted.Features);
        Assert.Equal(CpuInSensors, data.Telemetry.Sensors[3].HardwareName); // the input is untouched
        Assert.Same(data, SessionRedactor.Redact(data, RedactionOptions.None, Context));
    }

    private static string Scrub(string text, RedactionOptions? options = null, RedactionContext? context = null) =>
        SessionRedactor.Create(Sample.Manifest() with
        {
            Machine = new MachineInfo { CpuName = Cpu, GpuNames = [Gpu], MotherboardName = Board, SystemManufacturer = Maker, SystemModel = Model, OsDescription = Os },
            Audio = new AudioCaptureSummary { DeviceName = Microphone },
        }, [], options ?? RedactionOptions.Everything, context ?? Context).RedactText(text);

    [Theory]
    [InlineData("my RTX 4080 SUPER whines", "my GPU 1 whines")] // how people write it
    [InlineData("GeForce RTX 4080 SUPER", "GPU 1")]
    [InlineData("NVIDIA GeForce RTX 4080 SUPER", "GPU 1")]
    [InlineData("RTX4080 rattles", "GPU 1 rattles")]
    [InlineData("i7-13700K at 5 GHz", "CPU at 5 GHz")]
    [InlineData("13700k", "CPU")]
    [InlineData("Intel Core i7-13700K", "CPU")]
    [InlineData("the Yeti Stereo \"X\" Microphone", "the Microphone")]
    [InlineData("the super core is at 13 degrees, graphics off, Intel inside", "the super core is at 13 degrees, graphics off, Intel inside")]
    [InlineData("in C:\\Users\\someone else\\a.wav", "in C:\\Users\\[user]\\a.wav")]
    [InlineData("\\\\?\\C:\\Users\\wangxiaoming\\a.wav", "\\\\?\\%USERPROFILE%\\a.wav")]
    [InlineData("file:///C:/Users/wangxiaoming/a%20b", "file:///%USERPROFILE%/a%20b")]
    [InlineData("WangXiaoMing's microphone", "[user]'s microphone")]
    [InlineData("和王芳一起录制", "和[user]一起录制")]
    [InlineData("wangxiaomingsson", "wangxiaomingsson")] // another word
    [InlineData("", "")]
    public void Free_text(string text, string expected) => Assert.Equal(expected, Scrub(text));

    [Fact]
    public void Short_and_ordinary_names_do_not_mangle_text()
    {
        var context = new RedactionContext { UserNames = ["Al", "Fan", "李"], ProfilePaths = [@"C:\Users\Al"] };
        Assert.Equal("ALC897 total: Fans, 李子", Scrub("ALC897 total: Fans, 李子", context: context));
        Assert.Equal("%USERPROFILE%\\x", Scrub(@"C:\Users\Al\x", context: context));
        Assert.Equal("[user] is loud", Scrub("Fan is loud", context: context));
    }

    [Fact]
    public void Labels_follow_the_language_and_the_environment_supplies_the_names()
    {
        var chinese = new JsonLocalizer("zh-CN").RegisterAssembly(typeof(SessionStore).Assembly);
        Assert.Equal("[用户] 麦克风", Scrub($"{User} {Microphone}", context: Context with { Localizer = chinese }));
        var environment = RedactionContext.FromEnvironment();
        Assert.Contains(Environment.UserName, environment.UserNames);
        Assert.Contains(Environment.MachineName, environment.MachineNames);
        Assert.DoesNotContain(Environment.UserName, Scrub($"C:\\Users\\{Environment.UserName}\\x", context: environment));
    }

    [Theory]
    [InlineData("13th Gen Intel(R) Core(TM) i7-13700K", "Intel Core i7-13700K", true)]
    [InlineData("AMD Ryzen 7 7800X3D 8-Core Processor", "AMD Ryzen 7 7800X3D", true)]
    [InlineData("AMD Ryzen 7 7840HS w/ Radeon 780M Graphics", "Ryzen 7 7840HS", true)]
    [InlineData("Intel(R) Core(TM) i9-9900K CPU @ 3.60GHz", "Intel Core i9-9900K", true)]
    [InlineData("Intel Core i7-13700K", "Intel Core i7-13700KF", false)]
    [InlineData("AMD Ryzen 7 7800X3D", "AMD Ryzen 9 7950X", false)]
    public void Same_processor(string a, string b, bool same)
    {
        Assert.Equal(same, NameVariants.IsSamePart(HardwareKind.Cpu, a, b));
        Assert.Equal(same, NameVariants.IsSamePart(HardwareKind.Cpu, b, a));
    }

    [Fact]
    public void A_longer_graphics_card_name_is_another_card()
    {
        Assert.False(NameVariants.IsSamePart(HardwareKind.Gpu, "NVIDIA GeForce RTX 4080", "NVIDIA GeForce RTX 4080 SUPER"));
        Assert.False(NameVariants.IsSamePart(HardwareKind.Gpu, "AMD Radeon Graphics", "Graphics"));
    }

    [Fact]
    public void Two_spellings_of_one_processor_get_one_label()
    {
        // Windows and the sensor library report the same part differently.
        var redactor = SessionRedactor.Create(
            Sample.Manifest() with { Machine = new MachineInfo { CpuName = Cpu, GpuNames = [Gpu] } },
            [Sensor("a", HardwareKind.Cpu, "Intel Core i7-13700K", "x"), Sensor("b", HardwareKind.Gpu, "GeForce RTX 4080 SUPER", "x")], RedactionOptions.Everything, Context);
        Assert.Equal("CPU", redactor.GetHardwareLabel(HardwareKind.Cpu, "Intel Core i7-13700K"));
        Assert.Equal("CPU", redactor.GetHardwareLabel(HardwareKind.Cpu, Cpu));
        Assert.Equal("GPU 1", redactor.GetHardwareLabel(HardwareKind.Gpu, "GeForce RTX 4080 SUPER"));
    }
}
