using System.Text.Json;
using System.Text.RegularExpressions;
using NoiseTrace.Analysis.Diagnosis;
using NoiseTrace.Audio;
using NoiseTrace.Core;
using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Localization;
using NoiseTrace.Dsp;
using NoiseTrace.Dsp.Synthesis;
using NoiseTrace.Hardware;
using NoiseTrace.Reporting;
using NoiseTrace.Verification.Engine;
using static NoiseTrace.Verification.Tests.Engine.Bench;

namespace NoiseTrace.Verification.Tests.Engine;

/// <summary>Texts and plan of the checks.</summary>
public class CheckTextTests
{
    [Fact]
    public void All_texts_exist_in_both_languages_with_the_same_places_for_numbers() => TextsAreComplete();

    private static void TextsAreComplete([System.Runtime.CompilerServices.CallerFilePath] string here = "")
    {
        var own = new JsonLocalizer().RegisterAssembly(typeof(VerificationEngine).Assembly);
        var chinese = new JsonLocalizer("zh-CN").RegisterAssembly(typeof(VerificationEngine).Assembly);
        Assert.Equal(own.Keys("en").Order(), own.Keys("zh-CN").Order());
        static string Places(string text) => string.Concat(Regex.Matches(text, @"\{\d\}").Select(m => m.Value).Distinct().Order());
        foreach (var key in own.Keys("en")) Assert.True(Places(own.Get(key)) == Places(chinese.Get(key)), key);
        Assert.All(own.Keys("zh-CN"), k => Assert.DoesNotMatch("电平|探头", chinese.Get(k)));

        // Every text that a check can ask for, read from the source: a missing one would show its key to the user.
        var root = here;
        while (!File.Exists(Path.Combine(root, "NoiseTrace.slnx"))) root = Path.GetDirectoryName(root) ?? throw new DirectoryNotFoundException();
        var source = Directory.EnumerateFiles(Path.Combine(root, "src", "NoiseTrace.Verification.Engine", "Checks"), "*.cs").Concat(Directory.EnumerateFiles(Path.Combine(root, "src", "NoiseTrace.Verification.Engine", "Runner"), "*.cs"))
            .Select(File.ReadAllText).ToList();
        IEnumerable<string> Find(string pattern, string prefix) => source.SelectMany(s => Regex.Matches(s, pattern).Select(m => prefix + m.Groups[1].Value));
        var used = Find(@"\bWhy\(""(\w+)""", "verify.why.").Concat(Find(@"\bDo\(""(\w+)""", "verify.do.")).Concat(Find(@"\bDoing\(""(\w+)""", "verify.doing.")).Concat(Find(@"""(verify\.[a-zA-Z.]*[a-zA-Z])""", ""))
            .Concat(Find(@"\.Add\(""([a-z_]+)"", ", "verify.measure.")).Where(k => k is not "verify.sound" and not "verify.measure.")
            .Concat(Find(@"\bPrompt\(""([\w.]+)""", "verify.prompt.").SelectMany(p => new[] { p + ".title", p + ".text" }));
        var checks = EngineChecks.Create(new ReportExporter(Texts), null, Texts);
        used = used.Concat(source.SelectMany(s => Regex.Matches(s, @"=> Bad\(CheckOutcome\.\w+, ""(\w+)"", (?:null|""(\w+)""), ""(\w+)""\)")).SelectMany(m => new[] { "verify.microphone." + m.Groups[1].Value, "verify.why." + m.Groups[2].Value, "verify.do." + m.Groups[3].Value }).Where(k => !k.EndsWith('.')));
        // "Say" belongs to the class it is in, and the class to an id.
        used = used.Concat(source.SelectMany(s => Regex.Split(s, @"(?=\bclass \w+Check\()")).SelectMany(part =>
            Regex.Match(part, @"^class (\w+)") is { Success: true } m && checks.FirstOrDefault(c => c.GetType().Name == m.Groups[1].Value) is { } check
                ? Regex.Matches(part, @"\b(?:Say|Bad)\((?:CheckOutcome\.\w+, )?""(\w+)""").Select(x => $"verify.result.{check.Info.Id}.{x.Groups[1].Value}") : [])).ToList();
        Assert.Equal([], used.Distinct().Where(k => !own.HasKey(k)));
        // And nothing is translated that nobody says. The phone, the sound chain and the noise test have files and tests of their own.
        using var file = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "src", "NoiseTrace.Verification.Engine", "Strings", "verify-checks.en.json")));
        Assert.Equal([], file.RootElement.EnumerateObject().Select(p => p.Name).Where(k => Regex.IsMatch(k, @"^verify\.(why|do|doing|measure|prompt|run|microphone|sound)\.") && !Regex.IsMatch(k, "_(before|after)$")).Except(used));
        Assert.Equal([], checks.SelectMany(c => new[] { c.Info.Title.Key, c.Info.Description.Key }).Where(k => !own.HasKey(k)));
        Assert.Equal(25, checks.Count);
        Assert.Equal(11, checks.Count(c => c.Info.Modes.Contains(VerificationMode.Quick)));
        Assert.All(checks, c => Assert.Contains(VerificationMode.Full, c.Info.Modes));
    }

    /// <summary>What the owner asked for: one to three minutes, and ten to twenty with the length that is set.</summary>
    [Fact]
    public void The_expected_times_fit_the_modes()
    {
        var runner = new VerificationRunner(EngineChecks.Create(new ReportExporter(Texts), null, Texts), () => null!, null!);
        Assert.InRange(runner.Plan(new VerificationRequest { Mode = VerificationMode.Quick }).Sum(c => c.ExpectedSeconds), 30, 180);
        var full = runner.Plan(new VerificationRequest { Mode = VerificationMode.Full }).Sum(c => c.ExpectedSeconds);
        Assert.InRange(full, 600, 1200);
        Assert.Equal(full + 600, runner.Plan(new VerificationRequest { Mode = VerificationMode.Full, ContinuousSeconds = 1200 }).Sum(c => c.ExpectedSeconds));
    }
}
