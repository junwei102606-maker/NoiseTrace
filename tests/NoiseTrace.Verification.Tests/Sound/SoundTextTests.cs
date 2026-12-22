using System.Text.RegularExpressions;
using NoiseTrace.Core.Localization;
using NoiseTrace.Verification.Engine;
using NoiseTrace.Verification.Packages;

namespace NoiseTrace.Verification.Tests.Sound;

/// <summary>The texts of the test sounds, the noise test and the packages, compared with the source that uses them.</summary>
public class SoundTextTests
{
    [Fact]
    public void Every_text_that_is_used_exists_and_every_text_that_exists_is_used() => Compare();

    private static void Compare([System.Runtime.CompilerServices.CallerFilePath] string here = "")
    {
        var english = new JsonLocalizer().RegisterAssembly(typeof(VerificationEngine).Assembly).RegisterAssembly(typeof(VerificationPackages).Assembly);
        var chinese = new JsonLocalizer("zh-CN").RegisterAssembly(typeof(VerificationEngine).Assembly).RegisterAssembly(typeof(VerificationPackages).Assembly);
        var root = here;
        while (!File.Exists(Path.Combine(root, "NoiseTrace.slnx"))) root = Path.GetDirectoryName(root) ?? throw new DirectoryNotFoundException();
        var source = string.Join('\n', new[] { @"NoiseTrace.Verification.Engine\SoundChain", @"NoiseTrace.Verification.Engine\Noise", @"NoiseTrace.Verification\Packages" }
            .SelectMany(folder => Directory.EnumerateFiles(Path.Combine(root, "src", folder), "*.cs")).Select(File.ReadAllText));
        var used = Regex.Matches(source, @"""(verify\.(?:sound|noise|package)\.[A-Za-z.]*[A-Za-z])""").Select(m => m.Groups[1].Value)
            .Concat(Regex.Matches(source, @"""((?:chain|noise)_[a-z_]+)""").Select(m => "verify.measure." + m.Groups[1].Value)).ToHashSet();
        Assert.True(used.Count > 150, $"{used.Count}");
        Assert.Equal([], used.Where(k => !english.HasKey(k)));

        // Keys that are put together: their beginnings stand in the source, their ends are tested where they are made.
        var built = new[] { "verify.noise.step.", "verify.noise.condition.", "verify.package.line.", "verify.package.out.", "verify.package.value.", "verify.package.problem.", "verify.check.chain.", "verify.check.noise." };
        foreach (var file in new[] { @"NoiseTrace.Verification.Engine\Strings\verify-sound", @"NoiseTrace.Verification.Engine\Strings\verify-noise", @"NoiseTrace.Verification\Strings\verify-package" })
        {
            var keys = Regex.Matches(File.ReadAllText(Path.Combine(root, "src", file + ".en.json")), @"(?m)^\s*""([^""]+)"":").Select(m => m.Groups[1].Value).ToList();
            Assert.Equal(keys.Count, keys.Distinct().Count());
            Assert.Equal([], keys.Where(k => !used.Contains(k) && !built.Any(b => k.StartsWith(b, StringComparison.Ordinal))));
            foreach (var key in keys)
            {
                static string Places(string text) => string.Concat(Regex.Matches(text, @"\{\d\}").Select(m => m.Value).Distinct().Order());
                Assert.True(chinese.HasKey(key, "zh-CN") && Places(english.Get(key)) == Places(chinese.Get(key)), key);
                Assert.DoesNotMatch("电平|探头", chinese.Get(key));
                Assert.DoesNotMatch("(?i)defect(ive)?|warranty|guarantee", english.Get(key)); // no fear and no promises
            }
        }
    }
}