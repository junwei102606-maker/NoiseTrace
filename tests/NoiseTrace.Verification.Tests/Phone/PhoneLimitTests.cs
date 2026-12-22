using System.Text.Json;
using System.Text.RegularExpressions;
using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Localization;
using NoiseTrace.Probe;
using NoiseTrace.Verification.Engine;

namespace NoiseTrace.Verification.Tests.Phone;

/// <summary>Limits on numbers alone, and the texts.</summary>
public class PhoneLimitTests
{
    private static readonly PhoneServices Services = new(new ProbeServer(), () => null!, PhoneBench.Texts, new PhoneCheckOptions());
    private static CheckInfo Info(string name) => new() { Id = "phone." + name, Group = CheckGroup.Phone, ExpectedSeconds = 1 };

    /// <summary>Only makes results.</summary>
    private sealed class Paper : CheckContext
    {
        private readonly Engine.FakeHost _host = new(1);
        public override VerificationRequest Request { get; } = new() { Mode = VerificationMode.Phone };
        public override IVerificationHost Host => _host;
        public override VerificationRun Run { get; } = new() { Id = Guid.NewGuid(), Mode = VerificationMode.Phone };
        public override Task<PromptReply> AskAsync(VerificationPrompt prompt, CancellationToken cancellationToken) => throw new NotSupportedException();
        public override void Report(double fraction, LocalizedText? activity = null, double levelDb = double.NaN) { }
        public override Task WaitWhilePausedAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public override void Update(Func<VerificationRun, VerificationRun> change) { }
        public override T? Get<T>(string key) where T : class => null;
        public override void Set(string key, object value) { }
    }

    private static ProbePing[] Pings(int count, Func<int, double> ms) => [.. Enumerable.Range(0, count).Select(i => new ProbePing(i * 0.1, ms(i) / 1000))];
    private static ProbeThroughput Speed(double mbit) => new((long)(mbit * 1e6 / 8), 1);

    [Theory]
    [InlineData(8, 50, 0, CheckOutcome.Passed, "ok")]
    [InlineData(80, 50, 0, CheckOutcome.Passed, "ok")]          // a phone in power saving
    [InlineData(200, 50, 0, CheckOutcome.Attention, "slow")]
    [InlineData(8, 2.5, 0, CheckOutcome.Attention, "tight")]    // the sound needs 1.5 Mbit/s
    [InlineData(8, 0.6, 0, CheckOutcome.Failed, "tooSlow")]
    [InlineData(8, 50, 1, CheckOutcome.Attention, "broke")]
    public void Network(double ms, double mbit, int reconnects, CheckOutcome outcome, string text)
    {
        var result = new PhoneNetworkCheck(Info("network"), Services).Judge(new Paper(), Pings(120, _ => ms), Speed(mbit), 48000, reconnects);
        Assert.Equal((outcome, "verify.result.phone.network." + text), (result.Outcome, result.Summary.Key));
        Assert.Equal(1.54, PhoneBench.Value(result, "phone_speed_needed"), 0.02);
    }

    [Fact]
    public void Questions_without_an_answer_are_never_a_good_time()
    {
        var check = new PhoneNetworkCheck(Info("network"), Services);
        var none = check.Judge(new Paper(), Pings(100, _ => double.NaN), null, 48000, 0);
        Assert.Equal((CheckOutcome.Failed, 100), (none.Outcome, PhoneBench.Value(none, "phone_unanswered")));
        Assert.DoesNotContain(none.Measurements, m => m.Id is "phone_round_trip" or "phone_speed"); // missing, not zero
        var some = check.Judge(new Paper(), Pings(100, i => i % 10 == 0 ? double.NaN : 5), null, 48000, 0);
        Assert.Equal((5, 10), (PhoneBench.Value(some, "phone_round_trip"), PhoneBench.Value(some, "phone_unanswered")));
        // Asked for speed, and nothing came.
        Assert.Equal(CheckOutcome.Failed, check.Judge(new Paper(), Pings(100, _ => 5), new ProbeThroughput(0, 0), 48000, 0).Outcome);
    }

    [Theory]
    [InlineData(20, 15, 2, CheckOutcome.Passed, "ok")]
    [InlineData(-1500, 100, 2, CheckOutcome.Attention, "off")]
    [InlineData(88000, 100, 2, CheckOutcome.Failed, "wrongRate")]
    [InlineData(20, 900, 2, CheckOutcome.NotRun, "tooShort")]    // not known is not passed
    [InlineData(20, 15, 120, CheckOutcome.Attention, "vague")]
    [InlineData(20, 15, 10, CheckOutcome.Passed, "ok")]
    [InlineData(300, 15, 35, CheckOutcome.NotRun, "tooShort")]   // the network alone could hide a thousandth
    [InlineData(20, 15, double.NaN, CheckOutcome.NotRun, "tooShort")]
    public void Clock(double ppm, double uncertainty, double ms, CheckOutcome outcome, string text)
    {
        var result = new PhoneClockCheck(Info("clock"), Services).Judge(new Paper(), new ClockFit(ppm, uncertainty, 70), ms, 0.3);
        Assert.Equal((outcome, "verify.result.phone.clock." + text), (result.Outcome, result.Summary.Key));
    }

    [Theory]
    [InlineData("cut", new[] { 0.4, 0.5 }, 20, 20, 0, CheckOutcome.Passed, "okCut")]
    [InlineData("wifi", new[] { 7.0 }, 20, 19.8, 0, CheckOutcome.Passed, "ok")]
    [InlineData("wifi", new[] { 25.0 }, 40, 24, 16, CheckOutcome.Passed, "okLong")]
    [InlineData("wifi", new[] { 7.0 }, 20, 15, 5, CheckOutcome.Attention, "lost")]       // it should have been kept
    [InlineData("cut", new[] { 0.4 }, 20, 15, 0, CheckOutcome.Failed, "unannounced")]
    [InlineData("cut", new[] { 0.4 }, 20, 25, 0, CheckOutcome.Failed, "twice")]
    [InlineData("cut", new[] { 0.2 }, 20, 22, 0, CheckOutcome.Passed, "okCut", 0)]       // late sound from before; nothing was sent again
    public void Reconnect(string way, double[] outages, double elapsed, double received, double lost, CheckOutcome outcome, string text, double resent = 0.5)
    {
        var result = new PhoneReconnectCheck(Info("reconnect"), Services).Judge(new Paper(), way, outages, new PhoneCount(elapsed, received, lost, resent, 0, 1, true));
        Assert.Equal((outcome, "verify.result.phone.reconnect." + text), (result.Outcome, result.Summary.Key));
    }

    [Theory]
    [InlineData(0.05, 0.1, CheckOutcome.Passed, "ok")]
    [InlineData(0.7, 0.8, CheckOutcome.Attention, "lagging")]
    [InlineData(0.1, 1.4, CheckOutcome.Attention, "lagging")]      // mostly quick, sometimes far behind
    [InlineData(4, 6, CheckOutcome.Failed, "farBehind")]
    public void Latency(double usual, double sometimes, CheckOutcome outcome, string text)
    {
        var minute = new PhoneMinute
        {
            Count = new PhoneCount(60, 60, 0, 0, 0, 0, true), Sound = new SoundCollector(new Engine.FastClock(1)), Ages = [.. Enumerable.Range(0, 100).Select(i => i % 10 == 0 ? sometimes : usual)], Dropped = 0,
            OffsetChangeMs = 0, OffsetUncertaintyMs = 2, InputLatencyKnown = true,
        };
        var result = new PhoneLatencyCheck(Info("latency"), Services).Judge(new Paper(), minute);
        Assert.Equal((outcome, "verify.result.phone.latency." + text), (result.Outcome, result.Summary.Key));
        Assert.Equal(usual * 1000, PhoneBench.Value(result, "phone_delay"));
        Assert.Equal(CheckOutcome.NotRun, new PhoneLatencyCheck(Info("latency"), Services).Judge(new Paper(), new PhoneMinute
        {
            Count = minute.Count, Sound = minute.Sound, Ages = [], Dropped = 0, OffsetChangeMs = 0, OffsetUncertaintyMs = 2, InputLatencyKnown = true,
        }).Outcome);
    }

    /// <summary>
    /// Sound from a phone comes in order by construction, only its time is an estimate. When uneven answers move it back, the network is to blame: this is no error of the
    /// program that somebody should report.
    /// </summary>
    [Fact]
    public void A_corrected_time_is_not_sound_in_the_wrong_order()
    {
        var sound = new SoundCollector(new Engine.FastClock(1));
        foreach (var time in new[] { 10.00, 10.02, 9.90, 9.92, 9.94 }) sound.Timeline.Add(time, 48000, 960, AudioBlockFlags.TimestampEstimated);
        Assert.Equal(1, sound.Timeline.Backwards);
        var result = new PhoneContinuityCheck(Info("continuity"), Services).Judge(new Paper(), new PhoneMinute
        {
            Count = new PhoneCount(60, 60, 0, 0, 0, 0, true), Sound = sound, Ages = [], Dropped = 0, OffsetChangeMs = 0, OffsetUncertaintyMs = 30, InputLatencyKnown = true,
        });
        Assert.Equal((CheckOutcome.Attention, "verify.result.phone.continuity.corrected"), (result.Outcome, result.Summary.Key));
        Assert.DoesNotContain(result.Advice, a => a.Key == "verify.do.report");
    }

    [Fact]
    public void Background()
    {
        var check = new PhoneBackgroundCheck(Info("background"), Services);
        PhoneBackgroundCheck.Phase Phase(double seconds, double received, double lost = 0) => new(new PhoneCount(seconds, received, lost, 0, lost > 0 ? 1 : 0, 0, true), true);
        (CheckOutcome, string) Of(ProbePhoneReport? phone, PhoneBackgroundCheck.Phase? dark, PhoneBackgroundCheck.Phase? behind, bool back = true)
        {
            var result = check.Judge(new Paper(), phone, dark, behind, back);
            Assert.True(result.Outcome is CheckOutcome.Passed or CheckOutcome.NotRun || result.Advice.Count > 0);
            return (result.Outcome, result.Summary.Key["verify.result.phone.background.".Length..]);
        }

        Assert.Equal((CheckOutcome.Passed, "ok"), Of(null, Phase(45, 45), Phase(20, 19.9)));
        Assert.Equal((CheckOutcome.Passed, "okDark"), Of(null, Phase(45, 45), null)); // and says that the other half was not checked
        Assert.Equal((CheckOutcome.Passed, "okHidden"), Of(null, null, Phase(20, 20)));
        Assert.Equal((CheckOutcome.NotRun, "skipped"), Of(null, null, null));
        Assert.Equal((CheckOutcome.Attention, "darkGaps"), Of(null, Phase(45, 40, 5), Phase(20, 20)));
        Assert.Equal((CheckOutcome.Failed, "darkStops"), Of(null, Phase(45, 8), Phase(20, 20)));
        Assert.Equal((CheckOutcome.Failed, "hiddenStops"), Of(null, Phase(45, 45), Phase(20, 3)));
        Assert.Equal((CheckOutcome.Failed, "gone"), Of(null, null, null, back: false));
        Assert.Equal((CheckOutcome.Failed, "gone"), Of(null, Phase(45, 45), null, back: false));
        // What helps depends on what the phone says about itself.
        var saving = check.Judge(new Paper(), new ProbePhoneReport { PowerSaving = Core.Audio.Tristate.Yes }, Phase(45, 8), null, true);
        Assert.Contains("verify.phone.do.powerSavingOff", saving.Advice.Select(a => a.Key));
        Assert.Equal("verify.phone.why.powerSaving", saving.Causes[0].Key);
    }

    /// <summary>Silence announces nothing; only the clock of this PC tells.</summary>
    [Fact]
    public void Missing_sound_is_measured_against_the_clock()
    {
        Assert.Equal(0, Math.Max(0, new PhoneCount(60, 59.9, 0, 0, 0, 0, true).Missing));
        Assert.Equal(39, new PhoneCount(60, 20, 0, 0, 0, 0, true).Missing);
        Assert.Equal(3, new PhoneCount(60, 57, 3, 0, 1, 0, true).Missing);
        var before = new ProbeStatus { SampleRate = 48000, SecondsReceived = 10, FramesLost = 4800, Gaps = 0, Session = 1 };
        var after = new ProbeStatus { SampleRate = 48000, SecondsReceived = 12, Gaps = 1, Session = 2 }; // a new session counts from zero
        var count = PhoneCount.Between(before, 10, after, 40);
        Assert.Equal((12, 0, 1, false), (count.Received, count.Lost, count.Gaps, count.SameSession));
        Assert.Equal(17, count.Missing);
    }

    [Theory]
    [InlineData("Pixel 9", false)]
    [InlineData("Samsung SM-S931B", false)]
    [InlineData("Xiaomi 2201117SG", false)]
    [InlineData("Google sdk_gphone64_x86_64", true)]
    [InlineData("Google Android SDK built for x86", true)]
    [InlineData("Genymotion Pixel 7", true)]
    [InlineData("unknown Emulator", true)]
    public void Emulators_are_recognised_by_name(string name, bool expected) => Assert.Equal(expected, PhoneLink.IsEmulator(new ProbeClientInfo { DeviceName = name }));

    [Fact]
    public void All_texts_exist_in_both_languages_and_none_is_left_over() => TextsAreComplete();

    private static void TextsAreComplete([System.Runtime.CompilerServices.CallerFilePath] string here = "")
    {
        var root = here;
        while (!File.Exists(Path.Combine(root, "NoiseTrace.slnx"))) root = Path.GetDirectoryName(root) ?? throw new DirectoryNotFoundException();
        var engine = Path.Combine(root, "src", "NoiseTrace.Verification.Engine");
        Dictionary<string, string> Table(string language) => JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(engine, "Strings", $"verify-phone.{language}.json")))!;
        var (english, chinese) = (Table("en"), Table("zh-CN"));
        Assert.Equal(english.Keys, chinese.Keys);
        static string Places(string text) => string.Concat(Regex.Matches(text, @"\{\d\}").Select(m => m.Value).Distinct().Order());
        Assert.All(english.Keys, k => Assert.True(Places(english[k]) == Places(chinese[k]) && english[k].Length > 0 && chinese[k].Length > 0, k));
        Assert.All(chinese.Values, v => Assert.DoesNotMatch("电平|探头", v));

        var source = Directory.EnumerateFiles(Path.Combine(engine, "Phone"), "*.cs").Select(File.ReadAllText).ToList();
        IEnumerable<string> Find(string pattern, string prefix) => source.SelectMany(s => Regex.Matches(s, pattern).Select(m => prefix + m.Groups[1].Value));
        var used = Find(@"\bWhy\(""(\w+)""", "verify.phone.why.").Concat(Find(@"\bDo\(""(\w+)""", "verify.phone.do.")).Concat(Find(@"\bDoing\((?:[^()]*\? )?""(\w+)""", "verify.phone.doing.")).Concat(Find(@": ""(send)""\)", "verify.phone.doing."))
            .Concat(Find(@"\bTell\(""(\w+)""", "verify.phone.tell.")).Concat(Find(@"\bBad\(CheckOutcome\.\w+, ""(\w+)""", "verify.phone.tell.")).Concat(Find(@"\.Add\(""([a-z_]+)"", ", "verify.measure.")).Concat(Find(@"""(verify\.[a-zA-Z.]*[a-zA-Z])""", ""))
            .Concat(Find(@"\bAsk\(""(\w+)""", "verify.phone.prompt.").Concat(Find(@"PhaseAsync\(""[\w-]+"", ""(\w+)""", "verify.phone.prompt.")).SelectMany(p => new[] { p + ".title", p + ".text" })).Concat(Find(@"PhaseAsync\(""[\w-]+"", ""(\w+)""", "verify.phone.doing."))
            .Concat(Find(@"\[""([a-z_]+)""\] = ", "verify.fact.")).Concat(Find(@"facts\[""([a-z_]+)""\]", "verify.fact.")).Concat(["verify.fact.phone_app", "verify.fact.phone_browser"]);
        // "Say" belongs to the class it is in, and the class to an id.
        var ids = PhoneChecks.Create(new ProbeServer(), () => null!, PhoneBench.Texts).ToDictionary(c => c.GetType().Name, c => c.Info.Id);
        used = used.Concat(source.SelectMany(s => Regex.Split(s, @"(?=\bclass \w+Check\()")).SelectMany(part => Regex.Match(part, @"^class (\w+)") is { Success: true } m && ids.TryGetValue(m.Groups[1].Value, out var id)
            ? Regex.Matches(part, @"\bSay\((?:""(\w+)""|(\w+))").Select(x => $"verify.result.{id}.{x.Groups[1].Value}").Where(k => !k.EndsWith('.')) : []))
            .Concat(new[] { "darkStops", "darkGaps", "hiddenStops", "hiddenGaps" }.Select(k => "verify.result.phone.background." + k)) // chosen by a variable
            .Concat(new[] { "device", "background", "recording" }.Select(c => $"verify.result.phone.{c}.browser"))                       // said by the base class
            .Concat(ids.Values.SelectMany(id => new[] { $"verify.check.{id}.title", $"verify.check.{id}.description" })).Distinct().ToList();
        var all = PhoneBench.Texts;
        // Facts may do without a label, then their key is shown; everything else must exist.
        Assert.Equal([], used.Where(k => !k.StartsWith("verify.fact.", StringComparison.Ordinal) && !all.HasKey(k, "en")));
        Assert.Equal([], english.Keys.Except(used));
    }
}
