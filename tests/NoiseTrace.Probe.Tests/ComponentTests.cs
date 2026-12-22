using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using NoiseTrace.Core.Localization;

namespace NoiseTrace.Probe.Tests;

public class CertificateTests
{
    private static readonly IPAddress Address = IPAddress.Parse("192.168.1.23");
    private static readonly DateTimeOffset Now = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Certificate_has_the_profile_browsers_expect()
    {
        using var probe = ProbeCertificates.Create(Address, Now);
        var certificate = probe.Certificate;
        Assert.Equal([Address], certificate.Extensions.OfType<X509SubjectAlternativeNameExtension>().Single().EnumerateIPAddresses());
        var usage = certificate.Extensions.OfType<X509EnhancedKeyUsageExtension>().Single().EnhancedKeyUsages;
        Assert.Equal(["1.3.6.1.5.5.7.3.1"], usage.Cast<Oid>().Select(o => o.Value));
        Assert.False(certificate.Extensions.OfType<X509BasicConstraintsExtension>().Single().CertificateAuthority);
        Assert.Equal("nistP256", certificate.GetECDsaPublicKey()!.ExportParameters(false).Curve.Oid.FriendlyName);
        Assert.Equal((Now.AddDays(-2), Now.AddDays(397)), (probe.NotBefore, probe.NotAfter));
        Assert.Equal(Convert.ToHexString(SHA256.HashData(certificate.RawData)), probe.Sha256Fingerprint.Replace(":", ""));
        Assert.Throws<ArgumentException>(() => ProbeCertificates.Create(IPAddress.IPv6Loopback, Now));
    }

    [Fact]
    public void Certificate_is_reused_until_the_address_changes_or_it_expires_soon()
    {
        using var folder = new TempFolder();
        using var first = ProbeCertificates.LoadOrCreate(folder.Path, Address, Now);
        using var again = ProbeCertificates.LoadOrCreate(folder.Path, Address, Now.AddDays(366));
        Assert.Equal((false, true), (first.WasReused, again.WasReused));
        Assert.Equal(first.Sha256Fingerprint, again.Sha256Fingerprint);

        using var other = ProbeCertificates.LoadOrCreate(folder.Path, IPAddress.Parse("10.0.0.5"), Now);
        using var renewed = ProbeCertificates.LoadOrCreate(folder.Path, Address, Now.AddDays(368)); // 29 days left
        using var forced = ProbeCertificates.LoadOrCreate(folder.Path, Address, Now.AddDays(368), forceNew: true);
        Assert.Equal(4, new[] { first, other, renewed, forced }.Select(c => c.Sha256Fingerprint).Distinct().Count());
        Assert.False(renewed.WasReused);
    }

    [Fact]
    public void Stored_certificate_is_protected_and_damage_is_survived()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "DPAPI exists on Windows only.");
        using var folder = new TempFolder();
        using (ProbeCertificates.LoadOrCreate(folder.Path, Address, Now))
        {
        }
        Assert.Equal(2, Directory.GetFiles(folder.Path).Length);
        var file = Directory.GetFiles(folder.Path, "probe-cert-*").Single();
        var identity = Directory.GetFiles(folder.Path, "probe-identity*").Single();
        Assert.ThrowsAny<CryptographicException>(() => X509CertificateLoader.LoadPkcs12FromFile(file, null));
        using (var key = ECDsa.Create())
            Assert.ThrowsAny<CryptographicException>(() => key.ImportPkcs8PrivateKey(File.ReadAllBytes(identity), out _));

        File.WriteAllBytes(file, [1, 2, 3]);
        using var replaced = ProbeCertificates.LoadOrCreate(folder.Path, Address, Now);
        Assert.Equal((false, true), (replaced.WasReused, replaced.IsPersisted));
        Assert.NotNull(replaced.PersistenceWarning);
        Assert.Equal(1, ProbeCertificates.DeleteStored(folder.Path));
        Assert.Empty(Directory.GetFiles(folder.Path));
    }

    [Fact]
    public void The_key_that_phones_pin_outlives_renewal_and_a_new_address_but_not_a_reset()
    {
        using var folder = new TempFolder();
        using var first = ProbeCertificates.LoadOrCreate(folder.Path, Address, Now);
        using var elsewhere = ProbeCertificates.LoadOrCreate(folder.Path, IPAddress.Parse("10.0.0.5"), Now);
        using var renewed = ProbeCertificates.LoadOrCreate(folder.Path, Address, Now.AddDays(390));
        Assert.Equal(SHA256.HashData(first.Certificate.PublicKey.ExportSubjectPublicKeyInfo()), first.PublicKeyPin);
        Assert.NotEqual(first.Sha256Fingerprint, renewed.Sha256Fingerprint);
        Assert.Equal(first.PublicKeyPin, elsewhere.PublicKeyPin);
        Assert.Equal(first.PublicKeyPin, renewed.PublicKeyPin);

        using var reset = ProbeCertificates.LoadOrCreate(folder.Path, Address, Now, forceNew: true);
        Assert.NotEqual(first.PublicKeyPin, reset.PublicKeyPin);
        using var after = ProbeCertificates.LoadOrCreate(folder.Path, IPAddress.Parse("10.0.0.5"), Now);
        Assert.Equal(reset.PublicKeyPin, after.PublicKeyPin); // no certificate of the old key is left in use
        Assert.False(after.WasReused);
    }
}

public class LanInterfaceTests(ITestOutputHelper output)
{
    private static LanInterfaceInfo Candidate(string address, string name, bool gateway = true, bool isVirtual = false,
        LanInterfaceKind kind = LanInterfaceKind.Ethernet) => new()
    {
        Address = IPAddress.Parse(address), Name = name, HasGateway = gateway, IsLikelyVirtual = isVirtual, Kind = kind,
        IsPrivateRange = LanInterfaces.IsPrivate(IPAddress.Parse(address)), IsLinkLocal = LanInterfaces.IsLinkLocal(IPAddress.Parse(address)),
    };

    [Fact]
    public void Real_private_adapters_with_a_gateway_come_first()
    {
        var ranked = LanInterfaces.Rank(
        [
            Candidate("172.20.0.1", "vEthernet (WSL)", gateway: false, isVirtual: true),
            Candidate("169.254.8.8", "Ethernet 3", gateway: false),
            Candidate("203.0.113.9", "Ethernet 2"),
            Candidate("192.168.56.1", "Ethernet 4", gateway: false),
            Candidate("192.168.1.23", "Wi-Fi", kind: LanInterfaceKind.WiFi),
        ]);
        Assert.Equal(["192.168.1.23", "203.0.113.9", "192.168.56.1", "169.254.8.8", "172.20.0.1"], ranked.Select(c => c.Address.ToString()));
    }

    [Theory]
    [InlineData("10.1.2.3", true)]
    [InlineData("172.15.0.1", false)]
    [InlineData("172.31.255.1", true)]
    [InlineData("172.32.0.1", false)]
    [InlineData("192.168.0.1", true)]
    [InlineData("100.64.0.1", false)]
    public void Private_ranges(string address, bool expected) => Assert.Equal(expected, LanInterfaces.IsPrivate(IPAddress.Parse(address)));

    [Fact]
    public void Listing_the_adapters_of_this_PC_never_offers_loopback()
    {
        var candidates = LanInterfaces.GetCandidates();
        foreach (var c in candidates)
            output.WriteLine($"{c.Kind}: gateway {c.HasGateway}, private {c.IsPrivateRange}, link-local {c.IsLinkLocal}, virtual {c.IsLikelyVirtual}, default route {c.IsDefaultRoute}");
        Assert.DoesNotContain(candidates, c => IPAddress.IsLoopback(c.Address));
    }
}

public class UserAgentTests
{
    [Theory]
    [InlineData("Mozilla/5.0 (Linux; Android 16; SM-S938B) AppleWebKit/537.36 (KHTML, like Gecko) SamsungBrowser/29.0 Chrome/136.0.0.0 Mobile Safari/537.36", ProbeBrowserFamily.SamsungInternet, "29", "Android")]
    [InlineData("Mozilla/5.0 (Android 16; Mobile; rv:146.0) Gecko/146.0 Firefox/146.0", ProbeBrowserFamily.Firefox, "146", "Android")]
    [InlineData("Mozilla/5.0 (Linux; Android 10; K) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/159.0.0.0 Mobile Safari/537.36 EdgA/159.0.0.0", ProbeBrowserFamily.Edge, "159", "Android")]
    [InlineData("Mozilla/5.0 (iPhone; CPU iPhone OS 26_1 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/26.1 Mobile/15E148 Safari/604.1", ProbeBrowserFamily.Safari, "26", "iOS")]
    [InlineData("NoiseTraceProbe/0.10.0 (Android 17; Pixel 9)", ProbeBrowserFamily.NativeApp, "0.10.0", "Android")]
    [InlineData("curl/8.9.1", ProbeBrowserFamily.Other, null, "Other")]
    [InlineData("", ProbeBrowserFamily.Unknown, null, "Other")]
    public void Browsers_are_told_apart(string userAgent, ProbeBrowserFamily family, string? version, string platform)
    {
        var client = UserAgents.Describe(userAgent, "10.0.0.2");
        Assert.Equal((family, version, platform), (client.Browser, client.BrowserVersion, client.Platform));
    }
}

public partial class StringTests
{
    private static readonly Dictionary<string, string> PageEnglish = PageTable("en"), PageChinese = PageTable("zh-CN");

    private static Dictionary<string, string> PageTable(string language) =>
        JsonSerializer.Deserialize<Dictionary<string, string>>(StaticContent.Files[$"/strings.{language}.json"].Body)!;

    private static string PageFile(string path) => Encoding.UTF8.GetString(StaticContent.Files[path].Body);

    [Fact]
    public void Desktop_strings_exist_in_both_languages_for_every_enum_value()
    {
        var localizer = new JsonLocalizer().RegisterAssembly(typeof(ProbeServer).Assembly);
        var english = localizer.Keys("en").Order().ToArray();
        Assert.Equal(english, localizer.Keys("zh-CN").Order());
        Assert.All(english, key => Assert.StartsWith("probe.", key));
        Assert.All(Enum.GetValues<ProbeState>(), s => Assert.Contains(ProbeText.StateKey(s), english));
        Assert.All(Enum.GetValues<ProbeErrorReason>(), r => Assert.Contains(ProbeText.ErrorKey(r), english));
        Assert.All(Enum.GetValues<ProbeBrowserFamily>(), b => Assert.Contains(ProbeText.BrowserKey(b), english));
        Assert.Contains(ProbeText.SourceNameKey, english);
        Assert.All(english, key => Assert.Equal(Placeholders(localizer, "en", key), Placeholders(localizer, "zh-CN", key)));

        static string[] Placeholders(JsonLocalizer localizer, string language, string key)
        {
            localizer.SetLanguage(language);
            return [.. NumberedPlaceholder().Matches(localizer.Get(key)).Select(m => m.Value).Order()];
        }
    }

    [Fact]
    public void Page_strings_exist_in_both_languages_for_every_key_in_use()
    {
        Assert.Equal(PageEnglish.Keys.Order(), PageChinese.Keys.Order());
        Assert.All(PageEnglish.Values.Concat(PageChinese.Values), text => Assert.False(string.IsNullOrWhiteSpace(text)));

        var script = PageFile("/app.js");
        var used = HtmlKey().Matches(PageFile("/")).Select(m => m.Groups[1].Value)
            .Concat(ScriptKey().Matches(script).Select(m => m.Groups[1].Value))
            .Concat(typeof(ByeReason).GetFields().Select(f => $"end.{f.GetRawConstantValue()}"))
            .Concat(["end.unreachable", "end.left"])
            .Distinct().ToArray();
        Assert.True(used.Length > 40);
        Assert.All(used, key => Assert.True(PageEnglish.ContainsKey(key) || (PageEnglish.ContainsKey(key + ".title") && PageEnglish.ContainsKey(key + ".text")), key));
    }

    [Fact]
    public void Levels_are_never_called_sound_pressure()
    {
        var localizer = new JsonLocalizer().RegisterAssembly(typeof(ProbeServer).Assembly);
        Assert.All(localizer.Keys("en").Select(localizer.Get).Concat(PageEnglish.Values).Concat(PageChinese.Values),
            text => Assert.DoesNotContain("SPL", text));
    }

    [GeneratedRegex(@"\{\d+\}")]
    private static partial Regex NumberedPlaceholder();

    [GeneratedRegex("data-i18n=\"([^\"]+)\"")]
    private static partial Regex HtmlKey();

    [GeneratedRegex(@"'((?:action|status|meter|facts|problem|positions)\.[A-Za-z0-9.]+)'")]
    private static partial Regex ScriptKey();
}
