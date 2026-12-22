using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using NoiseTrace.Core;
using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Localization;
using NoiseTrace.Verification.Packages;
using NoiseTrace.VerifyTool;

namespace NoiseTrace.Verification.Tests.Tool;

using Statistics = NoiseTrace.VerifyTool.Statistics;

/// <summary>Invented packages for the tests. They live in memory or in a temporary folder and never leave it; only there may they call themselves real.</summary>
internal static class Community
{
    public static DateTimeOffset Start { get; } = new(2026, 3, 1, 8, 0, 0, TimeSpan.Zero);

    public static readonly VerificationPackages Writer = new(() => new PrivateNames());

    /// <summary>A PC that differs from the others in its processor.</summary>
    public static SystemFacts Pc(int device, string? gpu = "NVIDIA GeForce RTX 3070", bool fans = true) => new()
    {
        OsVersion = "Windows 11 26100", Architecture = "X64", CpuName = $"AMD Ryzen 5 {5000 + device}X", GpuNames = gpu is null ? [] : [gpu], LogicalProcessors = 12, MemoryMegabytes = 32768,
        Sensors = fans ? [new(SensorRole.CpuLoad, HardwareKind.Cpu, 1, "Windows", null), new(SensorRole.CpuFanRpm, HardwareKind.Cooling, 1, "LibreHardwareMonitor", null)]
            : [new(SensorRole.CpuLoad, HardwareKind.Cpu, 1, "Windows", null), new(SensorRole.CpuFanRpm, HardwareKind.Cooling, 0, null, UnavailableReason.NotExposedByFirmware)],
    };

    public static CheckResult Check(string id, CheckOutcome outcome, string? key = null, DataOrigin origin = DataOrigin.Real) => new()
    {
        Id = id, Outcome = outcome, Summary = new(key ?? $"verify.result.{id}.{outcome}"), Origin = origin,
        Group = id.Split('.')[0] switch { "audio" => CheckGroup.Audio, "sensors" => CheckGroup.Sensors, "storage" => CheckGroup.Storage, "phone" => CheckGroup.Phone, "noise" => CheckGroup.Noise, "performance" => CheckGroup.Performance, _ => CheckGroup.System },
    };

    public static VerificationRun Run(int device, int hours, string version, params CheckResult[] checks) =>
        new() { Id = Guid.NewGuid(), Mode = VerificationMode.Quick, StartedUtc = Start.AddHours(hours), Seconds = 60 + hours + device / 10.0, AppVersion = version, System = Pc(device), Checks = checks };

    public static StoredRun Stored(VerificationRun run, params string[] files)
    {
        // The real fingerprint, so that equal runs are equal here as well.
        var part = new PackageWriter(run, new PackageOptions(), new PrivateNames(), null).Build(false);
        return new StoredRun { Fingerprint = part.Fingerprint!, Run = run, Files = [.. files.DefaultIfEmpty("a.ntverify").Select(f => new StoredFile(f, 1000, false, null))] };
    }

    public static Statistics Count(IEnumerable<VerificationRun> runs, bool simulated = false) => Statistics.Of(new Collection([.. runs.Select(r => Stored(r))], []), simulated);

    /// <summary>Same as an export, but with a change that no export would make.</summary>
    public static void WriteForged(string path, VerificationRun run, Func<RunPart, RunPart> change)
    {
        var document = new PackageWriter(run, new PackageOptions { DeviceNames = true }, new PrivateNames(), null).Build(false);
        var part = change(document.Run!);
        document = document with { Run = part, Fingerprint = "sha256:" + Convert.ToHexStringLower(PackageDocument.Hash(part)) };
        WriteZip(path, ("verification.json", document.ToBytes()));
    }

    public static void WriteZip(string path, params (string Name, byte[] Bytes)[] entries)
    {
        using var zip = new ZipArchive(File.Create(path), ZipArchiveMode.Create);
        foreach (var (name, bytes) in entries)
        {
            using var stream = zip.CreateEntry(name, CompressionLevel.Fastest).Open();
            stream.Write(bytes);
        }
    }

    public static string Hash(string folder) => string.Join('\n', Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal)
        .Select(f => $"{Path.GetRelativePath(folder, f)} {File.GetLastWriteTimeUtc(f):O} {Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f)))}"));

    // ------------------------------------------------------------------ many at once

    private static readonly string[] Processors = ["Intel(R) Core(TM) i5-9400F CPU @ 2.90GHz", "12th Gen Intel(R) Core(TM) i7-12700H", "AMD Ryzen 5 5600X 6-Core Processor", "AMD Ryzen 9 7950X 16-Core Processor", "Snapdragon(R) X Elite - X1E78100 - Qualcomm(R) Oryon(TM) CPU", "Intel(R) Pentium(R) Silver N5000 CPU @ 1.10GHz"];
    private static readonly string[] Cards = ["NVIDIA GeForce RTX 3060", "NVIDIA GeForce GTX 1650", "AMD Radeon RX 6700 XT", "Intel(R) UHD Graphics 630", "Qualcomm(R) Adreno(TM) X1-85 GPU", "Microsoft Basic Display Adapter"];
    private static readonly string[] Systems = ["Windows 11 26100", "Windows 11 22631", "Windows 10 19045"];
    private static readonly string[] Forms = ["Microphone", "Headset", "LineLevel"];
    private static readonly string[] Ids = ["system.windows", "system.hardware", "sensors.list", "sensors.refresh", "audio.devices", "audio.capture", "audio.quality", "audio.buffer", "signal.spectrum", "performance.basic", "storage.session"];
    private static readonly string[] Versions = ["0.12.0", "0.12.1", "0.13.0"];

    /// <summary>Runs of a few hundred different PCs with all sorts of troubles, the same every time.</summary>
    public static IEnumerable<VerificationRun> Many(int count, int seed = 7)
    {
        var random = new Random(seed);
        T Pick<T>(T[] from) => from[random.Next(from.Length)];
        var devices = Enumerable.Range(0, count * 3 / 5).Select(_ =>
        {
            var (form, rate, fans) = (Pick(Forms), Pick([44100, 48000, 96000]), random.Next(3) > 0);
            return new SystemFacts
            {
                OsVersion = Pick(Systems), Architecture = "X64", CpuName = Pick(Processors), GpuNames = random.Next(5) == 0 ? [Pick(Cards), "Intel(R) UHD Graphics 630"] : [Pick(Cards)], LogicalProcessors = Pick([4, 8, 12, 16, 24, 32]), MemoryMegabytes = 1024 * Pick([8, 16, 32, 64]),
                HasBattery = random.Next(2) == 0, Sensors = Pc(0, fans: fans).Sensors,
                Microphones = random.Next(6) == 0 ? [] : [new MicrophoneFacts { FormFactor = form, IsActive = true, IsDefault = true, MixFormat = $"{rate} Hz / 32-bit float / 2 ch" }],
            };
        }).ToArray();
        for (var i = 0; i < count; i++)
        {
            var pc = Pick(devices);
            var simulated = random.Next(25) == 0;
            var origin = simulated ? DataOrigin.Simulated : DataOrigin.Real;
            CheckResult Judge(string id)
            {
                var needs = id is "audio.capture" or "audio.quality" or "audio.buffer";
                if (needs && pc.Microphones.Count == 0) return Check(id, CheckOutcome.NotConnected, "verify.run.noMicrophone", origin);
                return random.Next(20) switch
                {
                    0 => Check(id, CheckOutcome.Failed, "verify.run.error", origin) with { Error = Pick(["IOException 0x80070070", "COMException 0x88890004", "TimeoutException 0x80131505"]) },
                    1 or 2 when id == "audio.quality" => Check(id, CheckOutcome.Attention, "verify.result.audio.quality.quiet", origin),
                    3 => Check(id, CheckOutcome.NotRun, "verify.run.cancelled", origin),
                    _ => Check(id, CheckOutcome.Passed, $"verify.result.{id}.ok", origin) with { Measurements = id == "performance.basic" ? [new("speed", random.Next(20, 300), "x")] : [new("open_time", random.Next(50, 900), "ms")] },
                };
            }
            var run = new VerificationRun
            {
                Id = Guid.NewGuid(), Mode = VerificationMode.Quick, StartedUtc = Start.AddHours(i * 5), Seconds = 30 + random.Next(100), AppVersion = Versions[Math.Min(2, i * 3 / count)], Origin = origin, System = pc, Checks = [.. Ids.Select(Judge)],
                Performance = [.. Enumerable.Range(0, 60).Select(t => new PerformancePoint(t, 3 + random.Next(80) / 10.0, 200 + random.Next(90), random.Next(400) == 0 ? 1 : 0, 0))],
            };
            yield return random.Next(4) == 0 && pc.Microphones.Count > 0 ? run with { Mode = VerificationMode.Noise, Noise = Noise(random, run.StartedUtc) } : run;
        }
    }

    public static NoiseObservation Noise(NoiseSource[] named, UserFeedback? feedback, DateTimeOffset at, string custom = "") => new()
    {
        Suspicion = NoiseSuspicion.Fan, CustomText = custom, DiagnosedUtc = at, Feedback = feedback is null ? null : feedback with { GivenUtc = at },
        Diagnosis = new DiagnosisFacts
        {
            Headline = new("analysis.headline.nothing"), State = SoundState.SoundFound, Confidence = ConfidenceLevel.Low, Sources = [.. named.Select((s, i) => new SourceFacts(s, i == 0 ? SupportLevel.Moderate : SupportLevel.Weak))], Tones = [new(8000, -50, 9, 0.5)],
        },
    };

    private static NoiseObservation Noise(Random random, DateTimeOffset at)
    {
        NoiseSource[] sources = [NoiseSource.GpuElectronics, NoiseSource.CpuFan, NoiseSource.HardDisk, NoiseSource.Pump, NoiseSource.UnspecifiedFan];
        var named = sources.OrderBy(_ => random.Next()).Take(random.Next(3)).ToArray();
        return Noise(named, random.Next(3) == 0 ? null : new UserFeedback { Verdict = (FeedbackVerdict)random.Next(6), ActualSource = sources[random.Next(sources.Length)], Evidence = (SourceEvidence)random.Next(5), ActualText = "=HYPERLINK(1)" }, at);
    }

    public static async Task<string> WriteManyAsync(string folder, int count, CancellationToken token)
    {
        Directory.CreateDirectory(folder);
        await Parallel.ForEachAsync(Many(count).Select((run, i) => (run, i)), token, async (x, t) => await Writer.ExportAsync(x.run, new PackageOptions { HardwareNames = x.i % 15 != 0 }, Path.Combine(folder, $"p{x.i:0000}.ntverify"), t));
        return folder;
    }
}

/// <summary>
/// The tool reads packages on all processors at once. Other tests of this project measure times while an accelerated clock runs, so these wait until they are done.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ToolCollection
{
    public const string Name = "Tool for packages";
}

/// <summary>Runs the tool like a person at the console would, in a folder of its own.</summary>
internal sealed class Bench : IDisposable
{
    public string Folder { get; } = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "noisetrace-tool-" + Guid.NewGuid().ToString("N"))).FullName;
    public string Store => Path.Combine(Folder, NoiseTrace.VerifyTool.Tool.DataFolderName);
    public string Report => Path.Combine(Store, "report", Reports.PageName);
    public string Output { get; private set; } = "";
    public string Error { get; private set; } = "";

    public string In(string name) => Path.Combine(Folder, name);

    public async Task<ExitCode> Run(params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var tool = new NoiseTrace.VerifyTool.Tool(output, error, Folder, System.Globalization.CultureInfo.GetCultureInfo("en-US"), TimeProvider.System);
        var code = await tool.RunAsync(args, TestContext.Current.CancellationToken);
        (Output, Error) = (output.ToString(), error.ToString());
        return code;
    }

    public async Task<string> Export(string name, VerificationRun run, PackageOptions? options = null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(In(name))!);
        await Community.Writer.ExportAsync(run, options ?? new PackageOptions(), In(name), TestContext.Current.CancellationToken);
        return In(name);
    }

    /// <summary>A table as other programs read it, by the names of its columns.</summary>
    public List<Dictionary<string, string>> Csv(string name) => ReadCsv(File.ReadAllText(Path.Combine(Store, "report", name)));

    public static List<Dictionary<string, string>> ReadCsv(string text)
    {
        var rows = new List<List<string>> { new() };
        var cell = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted)
            {
                if (c != '"') cell.Append(c);
                else if (i + 1 < text.Length && text[i + 1] == '"') cell.Append(text[++i]);
                else quoted = false;
            }
            else if (c == '"') quoted = true;
            else if (c is ',' or '\n')
            {
                rows[^1].Add(cell.ToString());
                cell.Clear();
                if (c == '\n') rows.Add([]);
            }
            else if (c != '\r') cell.Append(c);
        }
        Assert.Equal((false, 0, 0), (quoted, cell.Length, rows[^1].Count)); // the last line is complete
        rows.RemoveAt(rows.Count - 1);
        Assert.All(rows, r => Assert.Equal(rows[0].Count, r.Count));
        rows[0][0] = rows[0][0].TrimStart('\uFEFF');
        return [.. rows.Skip(1).Select(r => rows[0].Zip(r).ToDictionary(x => x.First, x => x.Second))];
    }

    public void Dispose() => Directory.Delete(Folder, recursive: true);
}
