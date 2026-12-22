using NoiseTrace.Core;
using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Localization;
using NoiseTrace.Core.Sessions;

namespace NoiseTrace.Core.Tests;

public class TermsTests
{
    [Fact]
    public void Every_shared_term_is_named_in_both_languages()
    {
        var localizer = new JsonLocalizer().RegisterAssembly(typeof(Terms).Assembly);
        Type[] enums =
        [
            typeof(SupportLevel), typeof(ConfidenceLevel), typeof(AssociationStrength), typeof(NotAssessableReason), typeof(FindingKind),
            typeof(FindingSeverity), typeof(NoiseSource), typeof(EventKind), typeof(DataOrigin), typeof(SessionKind), typeof(SoundTraits),
            typeof(SoundState),
        ];
        // "No traits" is a sentence of its own, not a name.
        var expected = enums.SelectMany(t => Enum.GetNames(t).Select(n => $"term.{t.Name}.{n}")).Where(k => k != "term.SoundTraits.None")
            .Concat(Enum.GetNames<ConfidenceLevel>().Select(n => "summary.confidence." + n)).Append("summary.notExcluded").Append("summary.also").Order().ToList();
        Assert.Equal(expected, localizer.Keys("en").Order());
        Assert.Equal(expected, localizer.Keys("zh-CN").Order());
        Assert.Equal("term.SupportLevel.Weak", Terms.Key(SupportLevel.Weak));
    }
}