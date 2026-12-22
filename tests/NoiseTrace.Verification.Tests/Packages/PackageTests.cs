using System.IO.Compression;
using System.Net.NetworkInformation;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using NoiseTrace.Core;
using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Localization;
using NoiseTrace.Verification.Engine.SoundChain;
using NoiseTrace.Verification.Packages;

namespace NoiseTrace.Verification.Tests.Packages;

/// <summary>The .ntverify format: what goes in, what must never go in, and what comes back from good and bad files.</summary>
public sealed class PackageTests : IDisposable
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;
    private static readonly Guid SessionId = Guid.Parse("7d3f0f52-6a5b-4c11-9d8e-0b7a5c21e9f4");
    private static readonly PrivateNames Names = new() { Users = ["Hannelore", "Hannelore Brinkmann"], Computers = ["BRINKMANN-PC7"], ProfilePaths = [@"C:\Users\Hannelore"], Networks = ["FRITZ-Oben-5G"] };
    private readonly string _folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "noisetrace-package-" + Guid.NewGuid().ToString("N"))).FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string File_(string name) => Path.Combine(_folder, name);
    private VerificationPackages Packages(PrivateNames? names = null, bool audio = false) => new(() => names ?? Names, audio ? _ => File_("sound.wav") : null, English);
    private static readonly JsonLocalizer English = new JsonLocalizer().RegisterAssembly(typeof(VerificationPackages).Assembly).RegisterAssembly(typeof(SoundChainChecks).Assembly);

    /// <summary>A run with something in every field, and names and numbers in all places where a mistake could put them.</summary>
    private static VerificationRun Run(params string[] secrets)
    {
        var everything = string.Join(" ; ", secrets);
        return new VerificationRun
        {
            Id = Guid.Parse("c0c1c2c3-1111-4222-8333-444455556666"), Mode = VerificationMode.Noise, StartedUtc = new DateTimeOffset(2026, 12, 21, 23, 37, 42, TimeSpan.FromHours(8)),
            Seconds = 254.37, AppVersion = "0.12.0", Origin = DataOrigin.Simulated, Notes = "The whine starts after a minute. 频率大约是 8 kHz。 " + everything,
            System = new SystemFacts
            {
                OsVersion = "Windows 11 26300", Architecture = "x64", Runtime = ".NET 10.0.1", CpuName = "Intel(R) Core(TM) i7-13700K", GpuNames = ["NVIDIA GeForce RTX 4080"], LogicalProcessors = 24,
                MemoryMegabytes = 32691, HasBattery = true, IsElevated = true,
                Microphones =
                [
                    new MicrophoneFacts { Name = "Mikrofon (Blue Yeti 4711)", FormFactor = "Microphone", IsDefault = true, IsActive = true, MixFormat = "48000 Hz / 32-bit float / 2 ch", SampleRates = [44100, 48000], Raw = Tristate.Yes, Effects = Tristate.No, Origin = DataOrigin.Simulated },
                ],
                Sensors = [new SensorFacts(SensorRole.GpuPower, HardwareKind.Gpu, 1, "NVML", null), new SensorFacts(SensorRole.PumpRpm, HardwareKind.Cooling, 0, null, UnavailableReason.NeedsDriver)],
            },
            Checks =
            [
                new CheckResult
                {
                    Id = "audio.capture", Group = CheckGroup.Audio, Outcome = CheckOutcome.Passed, Summary = new("verify.sound.ready", everything), Origin = DataOrigin.Simulated, Seconds = 12.04,
                    Measurements = [new("glitches", 0), new("level", -51.2345678, "dBFS"), new("missing_value", double.NaN, "ms")],
                    Facts = new Dictionary<string, string> { ["format"] = "48000 Hz / 32-bit float / 2 ch", ["microphone_name"] = "Mikrofon (Blue Yeti 4711)", ["raw_mode"] = "Yes", ["never_seen_before"] = everything, ["sources"] = "NVML: 9, " + everything },
                },
                new CheckResult
                {
                    Id = "storage.session", Group = CheckGroup.Storage, Outcome = CheckOutcome.Failed, Summary = LocalizedText.Literal("written by hand " + everything), Origin = DataOrigin.Simulated,
                    Causes = [new("verify.sound.why.load", new LocalizedText("verify.sound.latency.good", everything))], Advice = [new("verify.sound.do.closer")],
                    Error = "SessionStorageException 0x80131500 / IOException 0x80070070 " + everything,
                },
                new CheckResult { Id = "phone.connect", Group = CheckGroup.Phone, Outcome = CheckOutcome.NotConnected, Summary = new("verify.sound.lost"), Origin = DataOrigin.Simulated },
                new CheckResult { Id = "noise.feedback", Group = CheckGroup.Noise, Outcome = CheckOutcome.NeedsConfirmation, Summary = new("verify.noise.feedback.none"), Origin = DataOrigin.Simulated },
            ],
            Performance = [.. Enumerable.Range(0, 1000).Select(i => new PerformancePoint(i, 3.14159 + i % 7, 180 + i * 0.01, 0, 0))],
            Noise = new NoiseObservation
            {
                Suspicion = NoiseSuspicion.Custom, CustomText = "loose grille " + everything, SessionId = SessionId, DiagnosedUtc = new DateTimeOffset(2026, 12, 21, 15, 44, 1, TimeSpan.Zero),
                Diagnosis = new DiagnosisFacts
                {
                    Headline = new("analysis.headline.source", new LocalizedText("analysis.tone.title", "8.2 kHz"), new LocalizedText("term.NoiseSource.GpuElectronics")), State = SoundState.Unusual,
                    Confidence = ConfidenceLevel.Moderate, Traits = SoundTraits.HighTone | SoundTraits.Airflow, Sources = [new(NoiseSource.GpuElectronics, SupportLevel.Moderate), new(NoiseSource.GpuFan, SupportLevel.Weak)],
                    Tones = [new(8203.44, -47.31, 12.2, 0.871)], BandCentersHz = [100, 1000, 10000], BandLevels = new Dictionary<string, float[]> { ["idle"] = [-60, -62.5f, float.NaN], ["active"] = [-58, -55, -48] },
                },
                Feedback = new UserFeedback
                {
                    Verdict = FeedbackVerdict.PartlyCorrect, ActualSource = NoiseSource.GpuElectronics, ActualText = "coils " + everything, Evidence = SourceEvidence.ComparisonTest, EvidenceText = "swapped the card " + everything,
                    GivenUtc = new DateTimeOffset(2026, 12, 22, 8, 12, 33, TimeSpan.Zero),
                },
            },
        };
    }

    private static readonly string[] Everything =
    [
        "Hannelore", "hannelore brinkmann", "BRINKMANN-PC7", @"C:\Users\Hannelore\Documents\My sounds\test one.wav", "D:/Aufnahmen/Schlafzimmer/x.wav", @"\\nas-keller\musik\a b", "h.brinkmann@example.org",
        "192.168.178.23", "fe80::1c2d:3eff:fe4f:5a6b", "A4-B1-C1-D2-E3-F4", "a4:b1:c1:d2:e3:f5", "FRITZ-Oben-5G", "S/N: PF3XK71Q", "序列号：CN0H8D5F72872", "{0.0.1.00000000}.{3b1f2c64-9a77-4c1e-8f0e-5b7f1b2c3d4e}",
        "S-1-5-21-1085031214-1563985344-725345543-1001", "9f86d081884c7d659a2feaa0c55ad015", "+49 171 2345678", "https://example.org/?token=abc123", "dGhpc0lzQVNlY3JldEtleTEyMzQ1Njc4OQ==",
    ];

    /// <summary>Pieces that would show that something slipped through, whatever stood around them.</summary>
    private static readonly string[] Traces =
    [
        "Hannelore", "Brinkmann", "PC7", "My sounds", "test one", "Aufnahmen", "Schlafzimmer", "nas-keller", "musik", "example.org", "192.168", "178.23", "fe80", "1c2d", "A4-B1", "a4:b1", "FRITZ", "Oben",
        "PF3XK71Q", "CN0H8D5F72872", "3b1f2c64", "1085031214", "9f86d081", "2345678", "abc123", "dGhpc0", SessionId.ToString()[..8], "c0c1c2c3", "23:37", "15:37", "15:44", "08:12",
    ];

    public static TheoryData<bool, bool, bool, bool> AllOptions()
    {
        var data = new TheoryData<bool, bool, bool, bool>();
        for (var i = 0; i < 16; i++) data.Add((i & 1) != 0, (i & 2) != 0, (i & 4) != 0, (i & 8) != 0);
        return data;
    }

    private static void AssertAbsent(string secret, IReadOnlyList<(string Where, byte[] Bytes)> parts)
    {
        foreach (var encoding in new[] { Encoding.UTF8, Encoding.Unicode })
        {
            // Without regard to capital letters, as somebody who searches for it would.
            foreach (var (where, bytes) in parts) Assert.False(encoding.GetString(bytes).Contains(secret, StringComparison.OrdinalIgnoreCase), $"'{secret}' stands in {where}");
        }
    }

    private static List<(string Where, byte[] Bytes)> Parts(string path)
    {
        var parts = new List<(string, byte[])> { ("the file itself", File.ReadAllBytes(path)) };
        using var zip = ZipFile.OpenRead(path);
        foreach (var entry in zip.Entries)
        {
            using var stream = entry.Open();
            var copy = new MemoryStream();
            stream.CopyTo(copy);
            parts.Add((entry.FullName, copy.ToArray()));
            parts.Add(("the names of the entries", Encoding.UTF8.GetBytes(entry.FullName + entry.Comment)));
            Assert.Equal(new DateTime(1980, 1, 1), entry.LastWriteTime.DateTime); // not when it was exported
        }
        return parts;
    }

    /// <summary>A recording whose file also carries a text chunk with a name, as other programs write them.</summary>
    private void WriteSound(double seconds = 1)
    {
        using (var wav = new WavWriter(File_("sound.wav"), 48000)) wav.Write([.. Enumerable.Range(0, (int)(seconds * 48000)).Select(i => (float)(0.1 * Math.Sin(i * 0.1)))]);
        using var file = new FileStream(File_("sound.wav"), FileMode.Append);
        file.Write("LIST"u8);
        file.Write(BitConverter.GetBytes(26));
        file.Write("INFOIART"u8);
        file.Write(BitConverter.GetBytes(14));
        file.Write("Hannelore B.\0\0"u8);
    }

    [Theory]
    [MemberData(nameof(AllOptions))]
    public async Task No_private_data_in_any_combination_of_options(bool hardware, bool devices, bool notes, bool audio)
    {
        WriteSound();
        var options = new PackageOptions { HardwareNames = hardware, DeviceNames = devices, Notes = notes, Audio = audio };
        var run = Run(Everything);
        var packages = Packages(audio: true);
        await packages.ExportAsync(run, options, File_("a.ntverify"), Token);
        var parts = Parts(File_("a.ntverify"));
        foreach (var secret in Everything.Concat(Traces)) AssertAbsent(secret, parts);

        // What the options are about is there or not, nothing in between.
        var json = Encoding.UTF8.GetString(parts.Single(p => p.Where == "verification.json").Bytes);
        Assert.Equal(hardware, json.Contains("13700K") && json.Contains("RTX 4080"));
        Assert.Equal(devices, json.Contains("Blue Yeti"));
        Assert.Equal(notes, json.Contains("The whine starts after a minute"));
        Assert.Equal(notes, json.Contains("swapped the card"));
        Assert.Equal(audio, parts.Any(p => p.Where == "audio.wav"));
        Assert.DoesNotContain("never_seen_before", json); // nobody has declared this fact harmless
        Assert.Contains("SessionStorageException 0x80131500 / IOException 0x80070070", json);

        // The preview is the package: the same text, and lines that agree with it.
        var preview = packages.Preview(run, options);
        Assert.Equal(json, preview.Json);
        foreach (var secret in Traces) AssertAbsent(secret, [("the preview", Encoding.UTF8.GetBytes(string.Join('\n', preview.Lines.Select(l => English.Resolve(l.Name) + ": " + English.Resolve(l.Value)))))]);
        Assert.Equal(hardware, preview.Lines.Single(l => l.Name.Key.EndsWith(".hardware")).Included);
        Assert.Equal(devices, preview.Lines.Single(l => l.Name.Key.EndsWith(".devices")).Included);
        Assert.Equal(notes, preview.Lines.Single(l => l.Name.Key.EndsWith(".notes")).Included);
        Assert.Equal(audio, preview.Lines.Single(l => l.Name.Key.EndsWith(".audio")).Included);
        Assert.Contains(preview.Lines, l => l is { Included: false } && l.Name.Key.EndsWith(".unknown") && l.Value.Key.Contains("never_seen_before"));
        Assert.InRange(new FileInfo(File_("a.ntverify")).Length, preview.ApproximateBytes * 0.5, preview.ApproximateBytes * 2.0);
    }

    /// <summary>The same with what this PC really is called and has: user, computer, addresses, account and machine ids.</summary>
    [Fact]
    public async Task Nothing_of_this_pc_is_in_a_package()
    {
        var names = PrivateNames.FromEnvironment();
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var real = new List<string> { Environment.UserName, Environment.MachineName, profile, profile.Replace('\\', '/'), Path.Combine(profile, "Music", "a.wav"), _folder, AppContext.BaseDirectory };
        real.AddRange(names.Users.Concat(names.Computers));
        foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces())
        {
            real.Add(adapter.Id);
            var mac = adapter.GetPhysicalAddress().GetAddressBytes();
            if (mac.Length == 6) real.AddRange([Convert.ToHexString(mac), string.Join(":", mac.Select(b => b.ToString("x2"))), string.Join("-", mac.Select(b => b.ToString("X2")))]);
            real.AddRange(adapter.GetIPProperties().UnicastAddresses.Select(a => a.Address.ToString()));
        }
        if (OperatingSystem.IsWindows())
        {
            using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
            real.AddRange([identity.User!.Value, identity.Name]);
        }
        // "::1" and "127.0.0.1" say nothing about anybody, and very short names cannot be told from other text.
        real = [.. real.Where(r => r.Length >= 5 && r is not "127.0.0.1").Distinct()];
        Assert.NotEmpty(real);

        for (var i = 0; i < 8; i++)
        {
            var options = new PackageOptions { HardwareNames = (i & 1) != 0, DeviceNames = (i & 2) != 0, Notes = (i & 4) != 0 };
            // Once hidden in all texts, once as an ordinary run.
            foreach (var run in new[] { Run([.. real]), Run() })
            {
                await new VerificationPackages(null, null, English).ExportAsync(run, options, File_($"{i}.ntverify"), Token);
                foreach (var secret in real) AssertAbsent(secret, Parts(File_($"{i}.ntverify")));
            }
        }
    }

    [Fact]
    public async Task What_was_measured_comes_back_unchanged()
    {
        WriteSound();
        var run = Run();
        var all = new PackageOptions { DeviceNames = true, Audio = true };
        await Packages(audio: true).ExportAsync(run, all, File_("a.ntverify"), Token);
        var read = await Packages().ReadAsync(File_("a.ntverify"), Token);
        Assert.Equal((PackageProblem.None, null, true), (read.Problem, read.Detail, read.HasAudio));
        var back = read.Run!;
        Assert.Equal((run.Mode, run.AppVersion, run.Origin, 254.4), (back.Mode, back.AppVersion, back.Origin, back.Seconds));
        Assert.Equal(new DateTimeOffset(2026, 12, 21, 15, 0, 0, TimeSpan.Zero), back.StartedUtc);
        Assert.NotEqual(run.Id, back.Id);
        Assert.Null(back.Noise!.SessionId);
        Assert.Equal((run.System.CpuName, run.System.OsVersion, 24, 32768L), (back.System.CpuName, back.System.OsVersion, back.System.LogicalProcessors, back.System.MemoryMegabytes));
        Assert.Equal(run.System.GpuNames, back.System.GpuNames);
        Assert.Equal(run.System.Sensors, back.System.Sensors);
        Assert.Equal(run.System.Microphones[0] with { SampleRates = [] }, back.System.Microphones[0] with { SampleRates = [] });
        Assert.Equal(run.Checks.Select(c => (c.Id, c.Group, c.Outcome, c.Origin)), back.Checks.Select(c => (c.Id, c.Group, c.Outcome, c.Origin)));
        Assert.Equal([0, -51.2346, double.NaN], back.Checks[0].Measurements.Select(m => m.Value)); // a missing value stays missing
        Assert.Equal(run.Checks[1].Causes[0].Args, back.Checks[1].Causes[0].Args);
        Assert.Equal(400, back.Performance.Count);
        Assert.Equal((0d, 999d), (back.Performance[0].Time, back.Performance[^1].Time));
        var (a, b) = (run.Noise!.Diagnosis!, back.Noise.Diagnosis!);
        Assert.Equal((a.Headline.Key, a.State, a.Confidence, a.Traits), (b.Headline.Key, b.State, b.Confidence, b.Traits));
        Assert.Equal(a.Headline.Args, b.Headline.Args);
        Assert.Equal(a.Sources, b.Sources);
        Assert.Equal(a.BandLevels["idle"], b.BandLevels["idle"]);
        Assert.Equal((run.Noise.Feedback!.Verdict, run.Noise.Feedback.Evidence, run.Noise.Feedback.ActualSource, true), (back.Noise.Feedback!.Verdict, back.Noise.Feedback.Evidence, back.Noise.Feedback.ActualSource, back.Noise.Feedback.IsReference));
        // The sound is complete, and only the sound.
        using var zip = ZipFile.OpenRead(File_("a.ntverify"));
        using var sound = zip.GetEntry("audio.wav")!.Open();
        var copy = new MemoryStream();
        sound.CopyTo(copy);
        copy.Position = 0;
        using var wav = new WavReader(copy);
        Assert.Equal((48000, 48000L), (wav.SampleRate, wav.Length));
    }

    [Fact]
    public async Task Sound_goes_in_only_when_it_was_switched_on_and_kept()
    {
        var run = Run();
        async Task<bool> Has(VerificationPackages packages, PackageOptions options)
        {
            await packages.ExportAsync(run, options, File_("a.ntverify"), Token);
            return (await packages.ReadAsync(File_("a.ntverify"), Token)).HasAudio;
        }
        Assert.False(await Has(Packages(audio: true), new PackageOptions { Audio = true })); // asked for, but there is none
        WriteSound();
        Assert.False(await Has(Packages(audio: true), new PackageOptions()));
        Assert.False(await Has(Packages(), new PackageOptions { Audio = true }));
        Assert.True(await Has(Packages(audio: true), new PackageOptions { Audio = true }));
        Assert.False(new PackageOptions().Audio);
        Assert.False(new PackageOptions().DeviceNames);
    }

    // ------------------------------------------------------------------ repeats and changes

    [Fact]
    public async Task The_fingerprint_recognises_the_same_run_and_only_that()
    {
        async Task<string> Print(VerificationRun run, PackageOptions options)
        {
            await Packages().ExportAsync(run, options, File_("a.ntverify"), Token);
            return (await Packages().ReadAsync(File_("a.ntverify"), Token)).Fingerprint;
        }
        var run = Run();
        var print = await Print(run, new PackageOptions());
        Assert.StartsWith("sha256:", print);
        Assert.Equal(print, await Print(run, new PackageOptions { HardwareNames = false, DeviceNames = true, Notes = false }));
        // Feedback that was changed later does not make it another run.
        var later = NoiseTrace.Verification.Engine.Noise.NoiseFeedback.Give(run with { Notes = "something else" }, new UserFeedback { Verdict = FeedbackVerdict.Wrong, Evidence = SourceEvidence.Technician }, DateTimeOffset.UtcNow);
        Assert.Equal(print, await Print(later, new PackageOptions()));
        Assert.NotEqual(print, await Print(run with { Seconds = 255 }, new PackageOptions()));
        Assert.NotEqual(print, await Print(run with { Checks = [run.Checks[0] with { Outcome = CheckOutcome.Attention }, .. run.Checks.Skip(1)] }, new PackageOptions()));
    }

    private void Rewrite(string name, Func<JsonObject, JsonNode> change) => Pack(name, ("verification.json", Encoding.UTF8.GetBytes(change(JsonNode.Parse(Packages().Preview(Run(), new PackageOptions()).Json)!.AsObject()).ToJsonString())));

    private void Pack(string name, params (string Name, byte[] Bytes)[] entries)
    {
        using var zip = new ZipArchive(File.Create(File_(name)), ZipArchiveMode.Create);
        foreach (var (entry, bytes) in entries)
        {
            using var stream = zip.CreateEntry(entry).Open();
            stream.Write(bytes);
        }
    }

    private async Task<PackageContent> Read(string name) => await Packages().ReadAsync(File_(name), Token);

    [Fact]
    public async Task Newer_versions_are_read_as_far_as_they_are_understood()
    {
        Rewrite("minor.ntverify", d =>
        {
            d["version"] = "1.7";
            d["somethingNew"] = new JsonObject { ["a"] = 1 };
            d["run"]!["checks"]![0]!["colour"] = "green";
            d["run"]!["system"]!["sensors"]!.AsArray().Add(new JsonObject { ["role"] = "Smell", ["hardware"] = "Cpu", ["count"] = 1 });
            return d;
        });
        var minor = await Read("minor.ntverify");
        Assert.Equal(PackageProblem.None, minor.Problem);
        Assert.Equal(4, minor.Run!.Checks.Count);
        Assert.Equal(2, minor.Run.System.Sensors.Count); // the unknown one is left out, and that is said
        Assert.Contains("1 values", minor.Detail);

        Rewrite("major.ntverify", d => { d["version"] = "2.0"; d["run"] = "looks different now"; return d; });
        var major = await Read("major.ntverify");
        Assert.Equal((PackageProblem.TooNew, "2.0"), (major.Problem, major.Detail));
        Assert.Null(major.Run);
    }

    [Fact]
    public async Task An_unknown_result_never_counts_as_something_else()
    {
        var run = Run();
        var document = new PackageWriter(run, new PackageOptions(), Names, null).Build(false);
        document.Run!.Checks![1] = document.Run.Checks[1] with { Outcome = "Exploded" };
        document.Run.Checks[2] = document.Run.Checks[2] with { Outcome = "1" }; // a number would be "Passed" today
        document = document with { Fingerprint = "sha256:" + Convert.ToHexStringLower(PackageDocument.Hash(document.Run)) };
        Pack("x.ntverify", ("verification.json", document.ToBytes()));
        var read = await Read("x.ntverify");
        Assert.Equal(["audio.capture", "noise.feedback"], read.Run!.Checks.Select(c => c.Id));
        Assert.Contains("2 values", read.Detail);
        // Neither is an origin nobody knows taken for real hardware.
        document.Run.Checks[0] = document.Run.Checks[0] with { Origin = "Guessed" };
        document = document with { Fingerprint = "sha256:" + Convert.ToHexStringLower(PackageDocument.Hash(document.Run)) };
        Pack("y.ntverify", ("verification.json", document.ToBytes()));
        Assert.Equal(DataOrigin.Simulated, (await Read("y.ntverify")).Run!.Checks[0].Origin);
    }

    [Fact]
    public async Task Changed_values_are_noticed()
    {
        Rewrite("a.ntverify", d => { d["run"]!["checks"]![1]!["outcome"] = "Passed"; return d; });
        Assert.Equal(PackageProblem.Damaged, (await Read("a.ntverify")).Problem);
    }

    // ------------------------------------------------------------------ bad files

    [Fact]
    public async Task Damaged_files_are_refused_and_never_throw()
    {
        await Packages().ExportAsync(Run(), new PackageOptions(), File_("good.ntverify"), Token);
        var good = await File.ReadAllBytesAsync(File_("good.ntverify"), Token);
        for (var length = 0; length < good.Length; length += Math.Max(1, good.Length / 60))
        {
            await File.WriteAllBytesAsync(File_("short.ntverify"), good[..length], Token);
            var content = await Read("short.ntverify");
            Assert.Contains(content.Problem, new[] { PackageProblem.NotAPackage, PackageProblem.Damaged });
            Assert.Null(content.Run);
        }
        var random = new Random(4);
        var refused = 0;
        for (var i = 0; i < 300; i++)
        {
            var bad = (byte[])good.Clone();
            bad[random.Next(bad.Length)] ^= (byte)(1 << random.Next(8));
            await File.WriteAllBytesAsync(File_("bad.ntverify"), bad, Token);
            var content = await Read("bad.ntverify");
            // Either it is noticed, or the flipped bit was in a place that carries no meaning.
            if (content.Problem != PackageProblem.None) refused++;
            else Assert.Equal(4, content.Run!.Checks.Count);
        }
        Assert.True(refused > 200, $"{refused} of 300");
    }

    [Fact]
    public async Task Files_that_are_something_else_get_a_clear_answer()
    {
        await File.WriteAllTextAsync(File_("text.ntverify"), "hello", Token);
        Assert.Equal(PackageProblem.NotAPackage, (await Read("text.ntverify")).Problem);
        Assert.Equal(PackageProblem.NotAPackage, (await Read("missing.ntverify")).Problem);
        Assert.Equal(PackageProblem.NotAPackage, (await Packages().ReadAsync("", Token)).Problem);
        Assert.Equal(PackageProblem.NotAPackage, (await Packages().ReadAsync(_folder, Token)).Problem);
        Pack("other.ntverify", ("manifest.json", "{}"u8.ToArray()));
        Assert.Equal(PackageProblem.NotAPackage, (await Read("other.ntverify")).Problem);
        Pack("foreign.ntverify", ("verification.json", """{"format":"something","version":"1.0"}"""u8.ToArray()));
        Assert.Equal(PackageProblem.NotAPackage, (await Read("foreign.ntverify")).Problem);
        Pack("noversion.ntverify", ("verification.json", """{"format":"ntverify","version":"abc"}"""u8.ToArray()));
        Assert.Equal(PackageProblem.Damaged, (await Read("noversion.ntverify")).Problem);
    }

    [Fact]
    public async Task Tricks_are_refused()
    {
        var good = Encoding.UTF8.GetBytes(Packages().Preview(Run(), new PackageOptions()).Json);
        foreach (var name in new[] { "../evil.txt", @"..\..\evil.txt", "/etc/passwd", @"C:\Windows\x.dll", "a/../../b", "x\u0001y" })
        {
            Pack("path.ntverify", ("verification.json", good), (name, [1, 2, 3]));
            Assert.Equal(PackageProblem.Damaged, (await Read("path.ntverify")).Problem);
        }
        Pack("twice.ntverify", ("verification.json", good), ("verification.json", good));
        Assert.Equal(PackageProblem.Damaged, (await Read("twice.ntverify")).Problem);
        Pack("noaudio.ntverify", ("verification.json", good), ("audio.wav", "MZ this is a program"u8.ToArray()));
        Assert.Equal(PackageProblem.Damaged, (await Read("noaudio.ntverify")).Problem);
        Pack("harmless.ntverify", ("verification.json", good), ("future/extra.bin", [1]), ("VERIFICATION.JSON", "{}"u8.ToArray()));
        Assert.Equal(PackageProblem.None, (await Read("harmless.ntverify")).Problem);

        // 60 MB of blanks in 60 kB, and a thousand entries.
        Pack("bomb.ntverify", ("verification.json", [.. good, .. Enumerable.Repeat((byte)' ', 60 << 20)]));
        Assert.True(new FileInfo(File_("bomb.ntverify")).Length < 1 << 20);
        Assert.Equal(PackageProblem.TooLarge, (await Read("bomb.ntverify")).Problem);
        Pack("many.ntverify", [.. Enumerable.Range(0, 1000).Select(i => ($"{i}", new byte[1])), ("verification.json", good)]);
        Assert.Equal(PackageProblem.TooLarge, (await Read("many.ntverify")).Problem);
        // One that claims to be small: the size in the directory is changed, the content is not.
        Pack("liar.ntverify", ("verification.json", [.. good, .. Enumerable.Repeat((byte)' ', 20 << 20)]));
        var bytes = await File.ReadAllBytesAsync(File_("liar.ntverify"), Token);
        var directory = bytes.AsSpan().LastIndexOf("PK\u0001\u0002"u8);
        BitConverter.TryWriteBytes(bytes.AsSpan(directory + 24), good.Length);
        await File.WriteAllBytesAsync(File_("liar.ntverify"), bytes, Token);
        Assert.NotEqual(PackageProblem.None, (await Read("liar.ntverify")).Problem);
    }

    [Theory]
    [InlineData("\"seconds\": 254.4", "\"seconds\": 1e999")]
    [InlineData("\"seconds\": 254.4", "\"seconds\": NaN")]
    [InlineData("\"seconds\": 254.4", "\"seconds\": \"NaN\"")]
    [InlineData("\"seconds\": 254.4", "\"seconds\": 1e200")]
    [InlineData("\"logicalProcessors\": 24", "\"logicalProcessors\": 99999999999999999999")]
    [InlineData("\"logicalProcessors\": 24", "\"logicalProcessors\": -5")]
    [InlineData("\"id\": \"audio.capture\"", "\"id\": null")]
    [InlineData("\"id\": \"audio.capture\"", "\"id\": \"../../x\"")]
    [InlineData("\"notes\": ", "\"notes\": [1], \"x\": ")]
    [InlineData("\"mode\": \"Noise\"", "\"mode\": \"Noise\", \"mode\": \"Quick\"")]
    [InlineData("\"sampleRates\": [", "\"sampleRates\": [null, ")]
    public async Task Impossible_values_are_refused(string from, string to)
    {
        var json = Packages().Preview(Run(), new PackageOptions()).Json;
        Assert.Contains(from, json);
        var at = json.IndexOf(from, StringComparison.Ordinal);
        Pack("x.ntverify", ("verification.json", Encoding.UTF8.GetBytes(json[..at] + to + json[(at + from.Length)..])));
        Assert.Equal(PackageProblem.Damaged, (await Read("x.ntverify")).Problem);
    }

    [Fact]
    public async Task Endless_nesting_and_lists_are_refused()
    {
        var deep = "{\"format\":\"ntverify\",\"version\":\"1.0\",\"x\":" + string.Concat(Enumerable.Repeat("[", 5000)) + string.Concat(Enumerable.Repeat("]", 5000)) + "}";
        Pack("deep.ntverify", ("verification.json", Encoding.UTF8.GetBytes(deep)));
        Assert.Equal(PackageProblem.Damaged, (await Read("deep.ntverify")).Problem);
        Rewrite("long.ntverify", d =>
        {
            var checks = d["run"]!["checks"]!.AsArray();
            var one = checks[2]!.ToJsonString();
            for (var i = 0; i < 2000; i++) checks.Add(JsonNode.Parse(one));
            return d;
        });
        Assert.Equal(PackageProblem.TooLarge, (await Read("long.ntverify")).Problem);
        Rewrite("text.ntverify", d => { d["run"]!["notes"] = new string('x', 100_000); return d; });
        Assert.Equal(PackageProblem.TooLarge, (await Read("text.ntverify")).Problem);
    }

    /// <summary>Whatever is in a run, what is written can be read again.</summary>
    [Fact]
    public async Task Even_an_absurd_run_becomes_a_valid_package()
    {
        var run = Run() with
        {
            Notes = string.Concat(Enumerable.Repeat("very long 噪声 😀 ", 2000)), Seconds = double.PositiveInfinity, AppVersion = @"C:\x 0.12", Performance = [new(double.NaN, -1, 1e300, long.MaxValue, 3)],
            Checks =
            [
                .. Enumerable.Range(0, 500).Select(i => new CheckResult
                {
                    Id = i == 7 ? "Not an id!" : $"c.{i}", Group = CheckGroup.Audio, Outcome = CheckOutcome.Passed, Summary = new LocalizedText(), Error = "no error type at all, C:\\Users\\Hannelore",
                    Measurements = [new("a", double.NegativeInfinity), new("", 1), new("b", 1e300)], Facts = new Dictionary<string, string> { ["format"] = new string('f', 9999), [""] = "x" },
                }),
            ],
        };
        await Packages().ExportAsync(run, new PackageOptions(), File_("a.ntverify"), Token);
        var read = await Read("a.ntverify");
        Assert.Equal(PackageProblem.None, read.Problem);
        Assert.Equal(PackageWriter.MaxChecks, read.Run!.Checks.Count);
        Assert.Equal((0, ""), (read.Run.Seconds, read.Run.AppVersion));
        Assert.All(read.Run.Checks, c => Assert.True(c.Error is null && c.Measurements.All(m => double.IsNaN(m.Value))));
        Assert.True(read.Run.Notes.Length <= 4000);
    }

    // ------------------------------------------------------------------ exports that fail

    [Fact]
    public async Task A_failed_export_leaves_nothing_behind_and_the_old_file_alone()
    {
        WriteSound(20);
        var packages = Packages(audio: true);
        var with = new PackageOptions { Audio = true };
        var target = File_("a.ntverify");
        await File.WriteAllTextAsync(target, "old", Token);
        var before = Directory.GetFileSystemEntries(_folder).Order().ToArray();
        void Unchanged()
        {
            Assert.Equal(before, Directory.GetFileSystemEntries(_folder).Order());
            Assert.Equal("old", File.ReadAllText(target));
        }

        // The folder has gone.
        await Assert.ThrowsAnyAsync<IOException>(() => packages.ExportAsync(Run(), with, File_(@"gone\a.ntverify"), Token));
        Unchanged();
        // The recording cannot be read, in the middle of writing.
        using (new FileStream(File_("sound.wav"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            await Assert.ThrowsAnyAsync<IOException>(() => packages.ExportAsync(Run(), with, target, Token));
        Unchanged();
        // Somebody has the old file open.
        using (new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.Read))
            await Assert.ThrowsAnyAsync<Exception>(() => packages.ExportAsync(Run(), new PackageOptions(), target, Token));
        Unchanged();
        // Cancelled at different moments.
        for (var milliseconds = 0; milliseconds < 60; milliseconds += 6)
        {
            using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Token);
            var export = packages.ExportAsync(Run(), with, File_("b.ntverify"), cancel.Token);
            await Task.Delay(milliseconds, Token);
            await cancel.CancelAsync();
            try
            {
                await export;
                File.Delete(File_("b.ntverify")); // it was faster
            }
            catch (OperationCanceledException)
            {
            }
            Unchanged();
        }
        await packages.ExportAsync(Run(), with, target, Token);
        Assert.Equal(PackageProblem.None, (await Read("a.ntverify")).Problem);
        Assert.Equal(before, Directory.GetFileSystemEntries(_folder).Order());
    }

    /// <summary>A drive with room for only so many bytes.</summary>
    private sealed class FullDrive(string path, long room) : FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 1)
    {
        // The other ways to write end here as well.
        public override void Write(byte[] buffer, int offset, int count)
        {
            if (Position + count > room) throw new IOException("There is not enough space on the disk.", unchecked((int)0x80070070));
            base.Write(buffer, offset, count);
        }
        public override void WriteByte(byte value) => Write([value], 0, 1);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(500)]
    [InlineData(6000)]
    [InlineData(200_000)]
    public async Task A_full_drive_leaves_no_half_package(long room)
    {
        WriteSound(20);
        var packages = new VerificationPackages(() => Names, _ => File_("sound.wav"), English) { CreateFile = path => new FullDrive(path, room) };
        var error = await Assert.ThrowsAnyAsync<IOException>(() => packages.ExportAsync(Run(), new PackageOptions { Audio = true }, File_("a.ntverify"), Token));
        Assert.Equal(unchecked((int)0x80070070), error.HResult);
        Assert.Equal([File_("sound.wav")], Directory.GetFileSystemEntries(_folder));
    }

    // ------------------------------------------------------------------ texts

    [Fact]
    public async Task Texts_exist_in_both_languages_and_the_note_goes_with_every_package()
    {
        var localizer = new JsonLocalizer().RegisterAssembly(typeof(VerificationPackages).Assembly);
        Assert.Equal(localizer.Keys("en").Order(), localizer.Keys("zh-CN").Order());
        WriteSound();
        for (var i = 0; i < 16; i++)
        {
            var options = new PackageOptions { HardwareNames = (i & 1) != 0, DeviceNames = (i & 2) != 0, Notes = (i & 4) != 0, Audio = (i & 8) != 0 };
            foreach (var line in Packages(audio: true).Preview(Run("x"), options).Lines)
            {
                Assert.True(localizer.HasKey(line.Name.Key), line.Name.Key);
                if (line.Value.Key.StartsWith("verify.", StringComparison.Ordinal)) Assert.True(localizer.HasKey(line.Value.Key), line.Value.Key);
            }
        }
        foreach (var problem in Enum.GetValues<PackageProblem>().Where(p => p != PackageProblem.None)) Assert.True(localizer.HasKey("verify.package.problem." + problem));
        await Packages().ExportAsync(Run(), new PackageOptions(), File_("a.ntverify"), Token);
        using var zip = ZipFile.OpenRead(File_("a.ntverify"));
        using var reader = new StreamReader(zip.GetEntry("readme.txt")!.Open());
        var note = await reader.ReadToEndAsync(Token);
        Assert.Contains("NoiseTrace validation package", note);
        Assert.Contains("NoiseTrace 验证包", note);
        Assert.DoesNotContain("audio.wav", note);
    }

    /// <summary>Somebody without NoiseTrace can read the results: every sentence also stands there in English.</summary>
    [Fact]
    public void Sentences_are_readable_without_the_tables()
    {
        using var json = JsonDocument.Parse(Packages().Preview(Run(), new PackageOptions()).Json);
        var checks = json.RootElement.GetProperty("run").GetProperty("checks");
        Assert.Equal("You and the microphone both hear the test sound.", checks[0].GetProperty("summary").GetProperty("en").GetString());
        Assert.StartsWith("written by hand", checks[1].GetProperty("summary").GetProperty("en").GetString());
    }
}

/// <summary>The last net: what is replaced, and what has to stay readable.</summary>
public sealed class PrivacyFilterTests
{
    private static readonly PrivacyFilter Filter = new(new PrivateNames { Users = ["ivo", "Ivo Marsh-Becker"], Computers = ["DESKTOP-9K2"], ProfilePaths = [@"C:\Users\ivo"], Networks = ["Café Nord"] }, [("Blue Yeti", "[device]")]);

    [Theory]
    [InlineData("Ivo hat es gehört", "[user] hat es gehört")]
    [InlineData("ask Marsh-Becker", "ask [user]")]
    [InlineData("on DESKTOP-9K2.", "on [computer].")]
    [InlineData("Wi-Fi Café Nord is slow", "Wi-Fi [network] is slow")]
    [InlineData(@"saved in C:\Users\ivo\Music\a b\noise 1.wav today", "saved in [path] today")]
    [InlineData(@"see E:\temp and then listen", "see [path] and then listen")]
    [InlineData(@"\\server\share\x", "[path]")]
    [InlineData("mail me: a.b+c@mail.example.com!", "mail me: [e-mail]!")]
    [InlineData("router 192.168.0.1:8080 and 10.0.0.7", "router [address] and [address]")]
    [InlineData("fe80::1%12 or 2001:db8:0:0:1:0:0:1", "[address] or [address]")]
    [InlineData("AA:BB:CC:DD:EE:0F", "[address]")]
    [InlineData("Serial number: 5CD1234XYZ", "[serial number]")]
    [InlineData("ring 0171 / 234 56 78 please", "ring [number] please")]
    [InlineData("电话 13812345678", "电话 [number]")]
    [InlineData("hash 0123456789abcdef01", "hash [id]")]
    [InlineData("C:\\Users\\ivo", "[path]")]
    [InlineData("my Blue Yeti hums", "my [device] hums")]
    public void Private_things_are_replaced(string text, string expected) => Assert.Equal(expected, Filter.Written(text));

    [Theory]
    [InlineData("8.2 kHz at -47.3 dB, 12:34:56, 3 of 5 rounds")]
    [InlineData("48000 Hz / 32-bit float / 2 ch")]
    [InlineData("IOException 0x80070070")]
    [InlineData("NVIDIA GeForce RTX 4080, driver 576.88")]
    [InlineData("44100, 48000, 88200, 96000, 176400, 192000")]
    [InlineData("LibreHardwareMonitor: 17, Windows: 4")]
    [InlineData("Windows 11 26300, .NET 10.0.16")]
    [InlineData("The ivory fan, not the pump; 100 % load")]
    [InlineData("风扇在 1200 转时发出嗡嗡声")]
    public void Ordinary_text_stays_as_it_is(string text)
    {
        Assert.Equal(text, Filter.Written(text));
        Assert.Equal(text, Filter.Machine(text));
    }

    [Fact]
    public void Hidden_characters_and_endless_text_do_no_harm()
    {
        Assert.Equal("[user] was here", Filter.Written("I\u200Bvo was\u202E here"));
        Assert.Equal("", Filter.Written("  \r\n "));
        var clock = System.Diagnostics.Stopwatch.StartNew();
        foreach (var evil in new[] { new string('a', 200_000), new string('1', 200_000), string.Concat(Enumerable.Repeat("a:", 50_000)), "C:\\" + string.Concat(Enumerable.Repeat("a b\\", 20_000)), string.Concat(Enumerable.Repeat("a.", 50_000)) + "@", new string('-', 100_000) })
            Assert.True(Filter.Written(evil).Length <= 4000);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(30), clock.Elapsed.ToString());
    }
}
