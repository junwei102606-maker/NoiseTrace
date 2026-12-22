using NoiseTrace.Core;
using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Hardware;
using NoiseTrace.VerifyTool;
using static NoiseTrace.Verification.Tests.Tool.Community;

namespace NoiseTrace.Verification.Tests.Tool;

using Statistics = NoiseTrace.VerifyTool.Statistics;

/// <summary>What is counted, checked against numbers that can be counted by hand.</summary>
public class StatisticsTests
{
    private const string V1 = "0.12.0", V2 = "0.13.0";

    [Fact]
    public void Only_what_ran_and_was_right_counts_as_passed()
    {
        var s = Count(Enum.GetValues<CheckOutcome>().Select((o, i) => Run(i, i, V1, Check("audio.capture", o))));
        var t = Assert.Single(s.Checks).Tally;
        Assert.Equal((8, 8, 8), (t.Devices, t.Packages, t.Results));
        Assert.Equal((3, 5), (t.Ran, t.NoResult)); // passed, attention, failed; everything else has no result
        Assert.All(Enum.GetValues<CheckOutcome>(), o => Assert.Equal(1, t[o]));
        Assert.Equal((1, 3), (t.Of(CheckOutcome.Passed).Part, t.Of(CheckOutcome.Passed).Whole));
        Assert.Equal((5, 8), (t.WithoutResult.Part, t.WithoutResult.Whole));
    }

    [Theory]
    [InlineData(4, 4, 4, null)]
    [InlineData(3, 4, 4, null)]
    [InlineData(5, 5, 5, 100)]
    [InlineData(0, 5, 5, 0)]
    [InlineData(20, 40, 4, null)] // forty results of four devices are not forty cases
    [InlineData(1, 3, 8, null)]
    [InlineData(999, 1000, 1000, 99)] // not all of them
    [InlineData(1, 1000, 1000, 1)] // not none
    [InlineData(0, 0, 0, null)]
    public void A_percentage_needs_five_cases_and_never_rounds_to_all_or_none(int part, int whole, int cases, int? percent) => Assert.Equal(percent, new Share(part, whole, cases).Percent);

    [Fact]
    public void Many_packages_of_one_device_count_once_with_the_newest_result()
    {
        var runs = Enumerable.Range(0, 9).Select(i => Run(1, i, V1, Check("audio.quality", CheckOutcome.Failed))).Append(Run(1, 20, V1, Check("audio.quality", CheckOutcome.Passed))).Append(Run(2, 3, V1, Check("audio.quality", CheckOutcome.Attention)));
        var t = Count(runs).Checks.Single().Tally;
        Assert.Equal((2, 11), (t.Devices, t.Packages));
        Assert.Equal((1, 1, 0), (t[CheckOutcome.Passed], t[CheckOutcome.Attention], t[CheckOutcome.Failed]));
        // The failures do not disappear: the list of problems looks at every package.
        var problem = Count(runs).Problems.Single(p => p.Outcome == CheckOutcome.Failed);
        Assert.Equal((9, 1), (problem.Packages, problem.Devices));

        // Within the same hour nobody knows which came first, so the worse one counts.
        t = Count([Run(1, 5, V1, Check("audio.quality", CheckOutcome.Passed)), Run(1, 5, V1, Check("audio.quality", CheckOutcome.Failed)) with { Seconds = 7 }]).Checks.Single().Tally;
        Assert.Equal((0, 1), (t[CheckOutcome.Passed], t[CheckOutcome.Failed]));
        // A run that was cancelled says nothing new; without anything else it stays "not run".
        t = Count([Run(1, 5, V1, Check("audio.quality", CheckOutcome.Attention)), Run(1, 9, V1, Check("audio.quality", CheckOutcome.NotRun)), Run(2, 9, V1, Check("audio.quality", CheckOutcome.NotRun))]).Checks.Single().Tally;
        Assert.Equal((0, 1, 1), (t[CheckOutcome.Passed], t[CheckOutcome.Attention], t[CheckOutcome.NotRun]));
    }

    [Fact]
    public void Devices_are_told_apart_by_what_packages_say()
    {
        var pc = Pc(1);
        Assert.Equal(Devices.Key(pc), Devices.Key(pc with { OsVersion = "Windows 11 29000", IsElevated = true, IsPortable = true, Runtime = "x", Microphones = [new MicrophoneFacts()], Sensors = [] }));
        Assert.Equal(Devices.Key(pc with { GpuNames = ["A", "B"] }), Devices.Key(pc with { GpuNames = ["B", "A"] }));
        Assert.Equal(Devices.Key(pc with { CpuName = "Intel(R) Core(TM) i5-9400F CPU @ 2.90GHz" }), Devices.Key(pc with { CpuName = "Intel Core  i5-9400F" }));
        Assert.All(new[] { pc with { CpuName = "Other" }, pc with { GpuNames = ["Other"] }, pc with { MemoryMegabytes = 16384 }, pc with { LogicalProcessors = 8 }, pc with { HasBattery = true }, pc with { CpuName = null, GpuNames = [] } }, other => Assert.NotEqual(Devices.Key(pc), Devices.Key(other)));
        // Without names, PCs of the same size cannot be told apart. The report says how many that concerns.
        var s = Count([Run(1, 1, V1) with { System = Pc(1) with { CpuName = null, GpuNames = [] } }, Run(2, 2, V1) with { System = Pc(2) with { CpuName = null, GpuNames = [] } }]);
        Assert.Equal((1, 2), (s.Devices.Count, s.WithoutNames));
        // A simulated PC is never the same as a real one that happens to be called the same.
        Assert.NotEqual(Stored(Run(1, 1, V1)).Device, Stored(Run(1, 1, V1) with { Origin = DataOrigin.Simulated }).Device);
    }

    [Fact]
    public void Simulated_data_are_left_out_unless_somebody_asks_for_them()
    {
        VerificationRun[] runs =
        [
            Run(1, 1, V1, Check("audio.capture", CheckOutcome.Passed), Check("sensors.failure", CheckOutcome.Passed, origin: DataOrigin.Simulated)),
            Run(2, 2, V1, Check("audio.capture", CheckOutcome.Failed, origin: DataOrigin.Simulated)) with { Origin = DataOrigin.Simulated, Noise = Noise([NoiseSource.Pump], new UserFeedback { Verdict = FeedbackVerdict.Correct, ActualSource = NoiseSource.Pump, Evidence = SourceEvidence.Technician }, Start) },
            Run(3, 3, "0.99.0", Check("audio.capture", CheckOutcome.Failed)) with { Origin = DataOrigin.Imported },
        ];
        var s = Count(runs);
        Assert.False(s.IncludesSimulated);
        Assert.Equal((1, 2, 1), (s.Counted.Count, s.Simulated.Count, s.Devices.Count));
        Assert.Equal("audio.capture", Assert.Single(s.Checks).Check);
        Assert.Equal(1, s.Checks[0].Tally[CheckOutcome.Passed]);
        Assert.Empty(s.Problems);
        Assert.Empty(s.Answers);
        Assert.Equal([V1], s.Versions);
        Assert.Equal([("sensors.failure", 1)], s.SimulatedResults); // a part of a real package, and still not counted

        s = Count(runs, simulated: true);
        Assert.True(s.IncludesSimulated);
        Assert.Equal((3, 3, 2), (s.Counted.Count, s.Devices.Count, s.Checks.Count));
        Assert.False(Count(runs[..1] is var one ? [one[0] with { Checks = one[0].Checks.Take(1).ToList() }] : [], simulated: true).IncludesSimulated); // nothing simulated there
    }

    [Fact]
    public void Versions_are_compared_check_by_check_and_on_the_same_devices()
    {
        var s = Count(
        [
            Run(1, 1, V1, Check("audio.capture", CheckOutcome.Failed), Check("audio.buffer", CheckOutcome.Passed)), Run(1, 9, V2, Check("audio.capture", CheckOutcome.Passed), Check("audio.buffer", CheckOutcome.Attention)),
            Run(2, 2, V1, Check("audio.capture", CheckOutcome.Passed)), Run(2, 9, V2, Check("audio.capture", CheckOutcome.Passed)),
            Run(3, 3, V1, Check("audio.capture", CheckOutcome.Passed)), Run(3, 9, V2, Check("audio.capture", CheckOutcome.NotRun)),
            Run(4, 9, V2, Check("audio.capture", CheckOutcome.Failed)), Run(5, 0, "0.9.0", Check("audio.capture", CheckOutcome.Passed)),
        ]);
        Assert.Equal(["0.9.0", V1, V2], s.Versions);
        var capture = s.ByVersion.Where(v => v.Check == "audio.capture").ToDictionary(v => v.Version, v => v.Tally);
        Assert.Equal((2, 0, 1, 3), (capture[V1][CheckOutcome.Passed], capture[V1][CheckOutcome.Attention], capture[V1][CheckOutcome.Failed], capture[V1].Ran));
        Assert.Equal((2, 0, 1, 1), (capture[V2][CheckOutcome.Passed], capture[V2][CheckOutcome.Attention], capture[V2][CheckOutcome.Failed], capture[V2].NoResult)); // device 3 did not run it: not passed
        Assert.Equal((V1, V2), s.Compared);
        // Device 3 has no result with the new version, device 4 none with the old one: neither can have become better or worse.
        Assert.Equal([new ChangeRow("audio.buffer", 1, 0, 0, 1), new ChangeRow("audio.capture", 2, 1, 1, 0)], s.Changes);
    }

    [Fact]
    public void Versions_are_ordered_as_people_expect()
    {
        string[] order = ["", "nonsense", "0.9.0", "0.12.0-beta.1", "0.12.0-beta.2", "0.12.0", "0.12.1", "0.13.0-sample", "0.13.0", "1.0.0", "10.0.0"];
        Assert.Equal(order, order.Reverse().Order(Statistics.VersionOrder));
        Assert.Equal(order, order.OrderBy(_ => Random.Shared.Next()).Order(Statistics.VersionOrder));
    }

    [Fact]
    public void Results_are_split_by_kind_of_device()
    {
        var two = Pc(3) with { GpuNames = ["NVIDIA GeForce RTX 4080 Laptop GPU", "Intel(R) Iris(R) Xe Graphics"], CpuName = "13th Gen Intel(R) Core(TM) i9-13900H", OsVersion = "Windows 10 19045" };
        var headset = new MicrophoneFacts { FormFactor = "Headset", IsActive = true, IsDefault = true, MixFormat = "16000 Hz / 16-bit / 1 ch" };
        var s = Count(
        [
            Run(1, 1, V1, Check("audio.capture", CheckOutcome.Passed), Check("system.windows", CheckOutcome.Passed)) with { System = Pc(1, "AMD Radeon RX 7800 XT", fans: false) with { Microphones = [headset] } },
            Run(2, 1, V1, Check("audio.capture", CheckOutcome.Failed) with { Facts = new Dictionary<string, string> { ["form_factor"] = "Microphone", ["format"] = "48000 Hz / 32-bit float / 2 ch" } }) with { System = Pc(2) with { Microphones = [headset] } },
            Run(3, 1, V1, Check("audio.devices", CheckOutcome.NotConnected), Check("phone.device", CheckOutcome.Passed) with { Facts = new Dictionary<string, string> { ["phone_model"] = "Google Pixel 8", ["phone_android"] = "16" } }) with { System = two },
            Run(4, 1, V1, Check("phone.connect", CheckOutcome.NotConnected), Check("system.windows", CheckOutcome.Passed)) with { System = Pc(4, null) with { CpuName = null, Sensors = [] } },
        ]);
        ClassRow Of(string dimension, string value) => s.Classes.Single(c => c.Dimension == dimension && c.Value == value);
        IEnumerable<string> Values(string dimension) => s.Classes.Where(c => c.Dimension == dimension).Select(c => c.Value).Order(StringComparer.Ordinal);
        Assert.Equal(["AMD", "Intel", "not-stated"], Values(DeviceClasses.Processor));
        Assert.Equal(["AMD", "Intel", "not-stated", "NVIDIA"], Values(DeviceClasses.Graphics).Order(StringComparer.OrdinalIgnoreCase)); // the laptop has two and belongs to both
        Assert.Contains("NVIDIA GeForce RTX 4080 Laptop GPU", Values(DeviceClasses.GraphicsModel));
        Assert.Equal(["Windows 10 19045", "Windows 11 26100"], Values(DeviceClasses.Windows));
        // The microphone that was really used, not merely the default one.
        Assert.Equal(["Headset", "Microphone", "none"], Values(DeviceClasses.Microphone));
        Assert.Equal(1, Of(DeviceClasses.Microphone, "Microphone").Tally[CheckOutcome.Failed]);
        Assert.Equal(["audio.capture"], Of(DeviceClasses.MicrophoneFormat, "16000 Hz / 16-bit / 1 ch").Checks.Select(c => c.Check)); // the version of Windows does not depend on the microphone
        Assert.Equal(["Google Pixel 8"], Values(DeviceClasses.Phone)); // a phone that never connected is no phone
        Assert.Equal(["Android 16"], Values(DeviceClasses.Android));

        var fan = s.Sensors.Single(r => r.Role == SensorRole.CpuFanRpm);
        Assert.Equal((2, 3), (fan.Available.Part, fan.Available.Whole)); // the package without a list says nothing
        Assert.Equal([(UnavailableReason.NotExposedByFirmware, 1)], fan.Reasons);
        Assert.Equal([("LibreHardwareMonitor", 2)], fan.Providers);
        Assert.DoesNotContain(s.Sensors, r => r.Role == SensorRole.PumpRpm);
        Assert.Equal(("load", "fans", null), (Devices.ReadingsOf(Pc(1, fans: false)), Devices.ReadingsOf(Pc(1)), Devices.ReadingsOf(new SystemFacts())));
    }

    [Theory]
    [InlineData("12th Gen Intel(R) Core(TM) i7-12700H", "Intel")]
    [InlineData("AMD Ryzen 7 7700X 8-Core Processor", "AMD")]
    [InlineData("Snapdragon(R) X Elite - X1E78100 - Qualcomm(R) Oryon(TM) CPU", "Qualcomm")]
    [InlineData("VIA Nano", "other")]
    [InlineData(null, "not-stated")]
    public void Processor_makers_are_recognised(string? name, string maker) => Assert.Equal(maker, Devices.ProcessorMaker(name));

    [Theory]
    [InlineData("NVIDIA GeForce RTX 4070 Ti SUPER", "NVIDIA")]
    [InlineData("AMD Radeon(TM) Graphics", "AMD")]
    [InlineData("Radeon RX 580 Series", "AMD")]
    [InlineData("Intel(R) Arc(TM) A770 Graphics", "Intel")]
    [InlineData("Qualcomm(R) Adreno(TM) X1-85 GPU", "Qualcomm")]
    [InlineData("Microsoft Basic Display Adapter", "other")]
    [InlineData("Some Compatible Corporation", "other")] // "ati" is in it, but not as a word
    public void Graphics_makers_are_recognised(string name, string maker) => Assert.Equal(maker, Devices.GraphicsMaker(name));

    [Fact]
    public void A_guess_never_becomes_a_known_answer()
    {
        var at = Start;
        VerificationRun Test(int device, NoiseSource[] named, FeedbackVerdict verdict, NoiseSource? actual, SourceEvidence evidence) =>
            Run(device, device, V1, Check("noise.analysis", CheckOutcome.Passed), Check("noise.feedback", CheckOutcome.Passed)) with { Noise = Noise(named, new UserFeedback { Verdict = verdict, ActualSource = actual, Evidence = evidence }, at) };
        var s = Count(
        [
            Test(1, [NoiseSource.GpuElectronics, NoiseSource.Pump], FeedbackVerdict.Correct, NoiseSource.GpuElectronics, SourceEvidence.ComparisonTest),
            Test(2, [NoiseSource.GpuElectronics, NoiseSource.Pump], FeedbackVerdict.PartlyCorrect, NoiseSource.Pump, SourceEvidence.Technician),
            Test(3, [NoiseSource.HardDisk], FeedbackVerdict.Wrong, NoiseSource.Pump, SourceEvidence.KnownSource),
            Test(4, [], FeedbackVerdict.Wrong, NoiseSource.Pump, SourceEvidence.ComparisonTest),
            Test(5, [NoiseSource.UnspecifiedFan], FeedbackVerdict.Correct, NoiseSource.CpuFan, SourceEvidence.ComparisonTest), // less exact, not wrong
            Test(6, [NoiseSource.GpuFan], FeedbackVerdict.Wrong, NoiseSource.CpuFan, SourceEvidence.ComparisonTest), // another fan is another part
            // None of these may be used, however right they may be.
            Test(7, [NoiseSource.Pump], FeedbackVerdict.Correct, NoiseSource.Pump, SourceEvidence.Guess),
            Test(8, [NoiseSource.Pump], FeedbackVerdict.Correct, NoiseSource.Pump, SourceEvidence.None),
            Test(9, [NoiseSource.Pump], FeedbackVerdict.Correct, null, SourceEvidence.Technician),
            Test(10, [NoiseSource.Pump], FeedbackVerdict.SourceUnknown, NoiseSource.Unknown, SourceEvidence.ComparisonTest),
            Run(11, 11, V1) with { Noise = Noise([NoiseSource.Pump], null, at) },
        ]);
        Assert.Equal((11, 10, 6), (s.NoiseTests, s.Answers.Count, s.Answers.Count(a => a.IsKnown)));
        Assert.Equal(6, s.Known.Sum(k => k.Tests));
        var pump = s.Known.Single(k => k.Actual == NoiseSource.Pump);
        Assert.Equal((3, 0, 1, 1, 1), (pump.Tests, pump.Of(Naming.First).Part, pump.Of(Naming.Further).Part, pump.Of(Naming.OtherOnly).Part, pump.Of(Naming.Nothing).Part));
        var fan = s.Known.Single(k => k.Actual == NoiseSource.CpuFan);
        Assert.Equal((1, 1), (fan.Of(Naming.First).Part, fan.Of(Naming.OtherOnly).Part));
        // "Passed" of the feedback check only says that somebody agreed. It is no result of NoiseTrace.
        Assert.DoesNotContain(s.Checks, c => c.Check == "noise.feedback");
    }

    [Fact]
    public void Problems_errors_and_speed_are_summed_up()
    {
        var full = Check("storage.exports", CheckOutcome.Failed) with { Error = "IOException 0x80070070" };
        CheckResult Jumps(int n) => Check("audio.quality", CheckOutcome.Attention) with { Summary = new("verify.result.audio.quality.jumps", n) };
        PerformancePoint[] Use(double cpu, double memory, long lost) => [new(0, cpu, memory - 20, 0, 0), new(10, cpu + 2, memory, lost, 0)];
        var s = Count(
        [
            Run(1, 1, V1, Jumps(3), full) with { Performance = Use(4, 200, 0) }, Run(2, 2, V1, Jumps(17)) with { Performance = Use(6, 260, 2) }, Run(3, 3, V2, Jumps(1), Check("storage.session", CheckOutcome.Failed) with { Error = "IOException 0x80070070" }) with { Performance = Use(8, 300, 0) },
            Run(3, 2, V2, Jumps(1)), Run(4, 4, V2, Check("audio.capture", CheckOutcome.NotConnected, "verify.run.noMicrophone"), Check("audio.quality", CheckOutcome.NotConnected, "verify.run.noMicrophone")),
        ]);
        // The number in the sentence does not make it another problem.
        Assert.Equal(("verify.result.audio.quality.jumps", 4, 3), (s.Problems[0].Text.Key, s.Problems[0].Packages, s.Problems[0].Devices));
        Assert.Equal([V1, V2], s.Problems[0].Versions);
        Assert.DoesNotContain(s.Problems, p => p.Outcome == CheckOutcome.NotConnected);
        var reason = Assert.Single(s.Hindrances);
        Assert.Equal((1, 1, 2), (reason.Packages, reason.Devices, reason.Checks.Count));
        var error = Assert.Single(s.Errors);
        Assert.Equal(("IOException 0x80070070", 2, 2), (error.Code, error.Packages, error.Devices));
        Assert.Equal(["storage.exports", "storage.session"], error.Checks.Order());

        Assert.Equal([V1, V2], s.Performance.Select(p => p.Version));
        var first = s.Performance[0];
        Assert.Equal(new Spread(2, 6, 5, 7), first.Processor);
        Assert.Equal(new Spread(2, 230, 200, 260), first.Memory);
        Assert.Equal((1, 2, null), (first.LostSound.Part, first.LostSound.Whole, first.LostSound.Percent));
    }

    [Fact]
    public void Measurements_are_summed_up_per_version_and_device()
    {
        CheckResult Speed(double v) => Check("performance.basic", CheckOutcome.Passed) with { Measurements = [new("speed", v, "x"), new("missing", double.NaN, "x")] };
        var s = Count([Run(1, 1, V1, Speed(10)), Run(1, 2, V1, Speed(30)), Run(2, 1, V1, Speed(50)), Run(3, 1, V1, Speed(70)), Run(3, 9, V2, Speed(90))]);
        Assert.Equal([("speed", V1, new Spread(3, 50, 30, 70)), ("speed", V2, new Spread(1, 90, 90, 90))], s.Measures.Select(m => (m.Measure, m.Version, m.Values))); // what could not be measured is no zero
    }
}
