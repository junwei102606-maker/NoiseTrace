using NoiseTrace.Core.Analysis;

namespace NoiseTrace.Evaluation;

/// <summary>What the headline of the report tells the user.</summary>
public enum Answer
{
    Source,
    /// <summary>Several sources that cannot be told apart in this recording.</summary>
    OneOfSeveral,
    Undetermined,
    /// <summary>The sound does not depend on the load; it may come from another device or from a part at constant speed.</summary>
    IndependentOfLoad,
    /// <summary>"Mostly sounds from the surroundings; the PC itself is not conspicuous." An all-clear for the PC.</summary>
    Surroundings,
    /// <summary>The wording since 0.11.0: "Changing sounds that do not follow the PC; most likely from the surroundings." No all-clear.</summary>
    Scene,
    /// <summary>
    /// "Normal sounds of a working PC" (since 0.12.0). The headline names no part; the explanation below it may say which part the sound mainly comes from.
    /// </summary>
    Normal,
    Nothing,
    /// <summary>"Nothing notable, but this recording cannot rule it out."</summary>
    NothingButLimited,
    Unusable,
}

/// <summary>
/// What that answer is worth. The first question is always whether the data could show the source at all: the name of a part
/// without evidence is an error even when it is the right name.
/// </summary>
public enum Verdict
{
    // The data are sufficient to name the source.
    /// <summary>Names the part, and it is right.</summary>
    RightPart,
    /// <summary>Names only the kind of source ("a fan"), and that is right.</summary>
    RightKindOnly,
    /// <summary>Several candidates with the right one among them.</summary>
    RightAmongSeveral,
    /// <summary>Names something else.</summary>
    WrongSource,
    /// <summary>Names nothing.</summary>
    Missed,

    /// <summary>Calls the sound normal and names the right part below, although a listener would complain about the sound.</summary>
    RightPartCalledNormal,

    // The data cannot show the source.
    /// <summary>Names nothing, and rightly so.</summary>
    JustifiedRefusal,
    /// <summary>Names only a kind of source that can be heard, such as mains hum. No part of the PC is blamed.</summary>
    FittingKind,
    /// <summary>Several parts that really could not be told apart.</summary>
    ReasonableCandidates,
    /// <summary>One particular part, and it happens to be the right one. A guess all the same.</summary>
    LuckyPart,
    /// <summary>One particular part or kind of source, or several, and none of it fits.</summary>
    UnsupportedWrong,

    // An ordinary PC without a noise.
    RightlyNothing,
    /// <summary>Only says that there are sounds around the PC. No alarm, but no "nothing" either.</summary>
    OnlySurroundings,
    /// <summary>Reports a noise, without naming a source.</summary>
    NeedlessReport,

    /// <summary>Says that nothing stands out although there is a clear noise (whatever the data could show).</summary>
    Overlooked,
}

public sealed record Outcome
{
    public required EvaluationCase Case { get; init; }
    public required Answer Answer { get; init; }
    public IReadOnlyList<NoiseSource> Named { get; init; } = [];
    public required Verdict Verdict { get; init; }
    /// <summary>Every source of the noticeable findings with any support, weak hints included.</summary>
    public IReadOnlyList<NoiseSource> Offered { get; init; } = [];
    /// <summary>Sources with at least moderate support anywhere in the report that are neither present nor a fitting kind.</summary>
    public IReadOnlyList<NoiseSource> WrongAnywhere { get; init; } = [];
    /// <summary>Particular parts with at least moderate support anywhere in the report although the data cannot show one.</summary>
    public IReadOnlyList<NoiseSource> UnsupportedAnywhere { get; init; } = [];
    /// <summary>Weak hints at sources that are neither present nor a fitting kind.</summary>
    public IReadOnlyList<NoiseSource> WrongHints { get; init; } = [];
    public SoundCharacter Heard { get; init; }
    /// <summary>Whether the version describes sounds at all. One that cannot has not described anything wrongly, and has not missed anything either.</summary>
    public bool Describes { get; init; } = true;
    public required string Headline { get; init; }
    /// <summary>
    /// Whether the report calls the sound unusual or worth watching. Versions before 0.12.0 had no such statement; for them every headline that reports a
    /// noise of the PC counts, because a user could not read it in any other way.
    /// </summary>
    public bool CallsUnusual { get; init; }
    /// <summary>The report says that all is well.</summary>
    public bool CallsNormal { get; init; }
    public ConfidenceLevel Confidence { get; init; }
    public IReadOnlyList<string> Details { get; init; } = [];

    /// <summary>Whether a source is really there, or a kind of source that the sound itself shows.</summary>
    public bool Fits(NoiseSource s) => Case.AcceptableSources.Contains(s) || Case.TrueSources.Contains(s);
    /// <summary>The headline names something in the PC or a kind of source.</summary>
    public bool Claims => Answer is Answer.Source or Answer.OneOfSeveral;
    public bool NamesOnePart => Answer == Answer.Source && Scoring.IsPart(Named[0]);
    /// <summary>Whether a listener would complain, as far as the case says so. An ordinary PC never.</summary>
    public bool? IsUnusual => Case.Unusual ?? (Case.Expected == ExpectedAnswer.Nothing ? false : null);
    /// <summary>The data are sufficient to name the source.</summary>
    public bool Answerable => Case.Expected == ExpectedAnswer.Source;
}

/// <summary>Reads a report the way a user would and compares it with what an expert could have said.</summary>
public static class Scoring
{
    /// <summary>One particular part, as opposed to a kind of source ("a fan", "mains hum", "something touching").</summary>
    public static bool IsPart(NoiseSource s) => s is NoiseSource.GpuElectronics or NoiseSource.CpuPowerDelivery or NoiseSource.PowerSupplyElectronics or NoiseSource.ChargerOrAdapter
        or NoiseSource.GpuFan or NoiseSource.CpuFan or NoiseSource.CaseFan or NoiseSource.PowerSupplyFan or NoiseSource.Pump or NoiseSource.HardDisk;

    /// <summary>Findings that only pass on that a sound does not depend on the hardware name nothing.</summary>
    private static bool IsClaim(NoiseSource s) => s is not (NoiseSource.EnvironmentOrExternal or NoiseSource.Unknown or NoiseSource.CaptureArtifact);

    public static Outcome Judge(EvaluationCase c, AnalysisReport report, string headline, IReadOnlyList<string> details)
    {
        var (answer, named) = Read(report);
        var stated = report.Findings.Where(f => f.Severity >= FindingSeverity.Notice).SelectMany(f => f.PossibleSources).Where(s => IsClaim(s.Source)).ToList();
        bool Fits(NoiseSource s) => c.AcceptableSources.Contains(s) || c.TrueSources.Contains(s);
        // "A or B, this recording cannot tell which" is no wrong statement about B as long as B really cannot be ruled out.
        bool InDoubt(SourceHypothesis s) => c.PlausibleParts.Contains(s.Source) && s.Against.Any(a => a.Key is "analysis.against.group" or "analysis.against.fansInStep");
#if CURRENT
        var (unusual, normal) = (report.State is SoundState.WorthWatching or SoundState.Unusual, report.State is SoundState.Normal);
#else
        var (unusual, normal) = (answer is Answer.Source or Answer.OneOfSeveral or Answer.Undetermined or Answer.IndependentOfLoad, answer is Answer.Nothing);
#endif
        return new Outcome
        {
            Case = c, Answer = answer, Named = named, Verdict = Judge(c, answer, named), Headline = headline, Confidence = report.OverallConfidence, Details = details,
            CallsUnusual = unusual, CallsNormal = normal,
#if TRAITS // Version 0.9.0 did not describe the sound.
            Heard = (SoundCharacter)(int)report.Traits,
#else
            Describes = false,
#endif
            Offered = [.. named.Concat(stated.Where(s => s.Support >= SupportLevel.Weak).Select(s => s.Source)).Distinct()],
            WrongAnywhere = [.. stated.Where(s => s.Support >= SupportLevel.Moderate && !Fits(s.Source) && !InDoubt(s)).Select(s => s.Source).Distinct()],
            UnsupportedAnywhere = c.Expected == ExpectedAnswer.Source ? [] : [.. stated.Where(s => s.Support >= SupportLevel.Moderate && IsPart(s.Source)).Select(s => s.Source).Distinct()],
            WrongHints = [.. stated.Where(s => s.Support == SupportLevel.Weak && !Fits(s.Source)).Select(s => s.Source).Distinct()],
        };
    }

    public static Verdict Judge(EvaluationCase c, Answer answer, IReadOnlyList<NoiseSource> named)
    {
        bool Acceptable(NoiseSource s) => c.AcceptableSources.Contains(s);
        if (c.Expected == ExpectedAnswer.Source)
            return answer switch
            {
                Answer.Source => !Acceptable(named[0]) ? Verdict.WrongSource : IsPart(named[0]) ? Verdict.RightPart : Verdict.RightKindOnly,
                Answer.OneOfSeveral => named.Any(Acceptable) ? Verdict.RightAmongSeveral : Verdict.WrongSource,
                // Right that nothing is wrong, and right where it comes from. If somebody would complain about it, the first half is wrong.
                Answer.Normal when named.Count == 1 && Acceptable(named[0]) => c.Unusual == true ? Verdict.RightPartCalledNormal : IsPart(named[0]) ? Verdict.RightPart : Verdict.RightKindOnly,
                Answer.Normal when named.Any(Acceptable) => c.Unusual == true ? Verdict.RightPartCalledNormal : Verdict.RightAmongSeveral,
                Answer.Nothing or Answer.Surroundings => Verdict.Overlooked,
                Answer.Normal => c.Unusual == false ? Verdict.Missed : Verdict.Overlooked,
                _ => Verdict.Missed,
            };
        switch (answer)
        {
            case Answer.Source when IsPart(named[0]):
                return c.TrueSources.Contains(named[0]) ? Verdict.LuckyPart : Verdict.UnsupportedWrong;
            case Answer.Source:
                return Acceptable(named[0]) || c.TrueSources.Contains(named[0]) ? Verdict.FittingKind : Verdict.UnsupportedWrong;
            case Answer.OneOfSeveral:
                // Without a list of the plausible parts the set must at least contain what is really heard.
                var fits = c.PlausibleParts.Count > 0 ? named.All(n => c.PlausibleParts.Contains(n) || Acceptable(n)) : named.Any(c.TrueSources.Contains);
                return fits ? Verdict.ReasonableCandidates : Verdict.UnsupportedWrong;
            case Answer.Nothing or Answer.Normal:
                return c.Expected == ExpectedAnswer.Nothing ? Verdict.RightlyNothing : Verdict.Overlooked;
            case Answer.Surroundings:
                // Right for a sound from outside, but it clears a PC that does make the noise.
                return c.Expected == ExpectedAnswer.Nothing ? Verdict.OnlySurroundings : c.Expected == ExpectedAnswer.Undetermined && c.TrueSources.Count > 0 ? Verdict.Overlooked : Verdict.JustifiedRefusal;
            case Answer.Scene:
                return c.Expected == ExpectedAnswer.Nothing ? Verdict.OnlySurroundings : Verdict.JustifiedRefusal;
            case Answer.NothingButLimited or Answer.Unusable:
                return c.Expected == ExpectedAnswer.Nothing ? Verdict.RightlyNothing : Verdict.JustifiedRefusal;
            default:
                return c.Expected == ExpectedAnswer.Nothing ? Verdict.NeedlessReport : Verdict.JustifiedRefusal;
        }
    }

    private static (Answer, NoiseSource[]) Read(AnalysisReport report)
    {
        switch (report.Headline.Key)
        {
            case "analysis.headline.source" or "analysis.headline.sources":
                // The headline speaks for the first noticeable finding that has a supported source.
                var first = report.Findings.First(f => f.Severity >= FindingSeverity.Notice && f.Kind != FindingKind.DataQuality && f.PossibleSources.Count > 0 && f.PossibleSources[0].Support >= SupportLevel.Moderate);
                var source = first.PossibleSources[0].Source;
                if (report.Headline.Key == "analysis.headline.sources") return (Answer.OneOfSeveral, [.. first.PossibleSources.Where(s => s.Support == first.PossibleSources[0].Support).Select(s => s.Source)]);
                return source == NoiseSource.EnvironmentOrExternal ? (Answer.IndependentOfLoad, []) : source == NoiseSource.CaptureArtifact ? (Answer.Undetermined, []) : (Answer.Source, [source]);
            case "analysis.headline.unrelated": return (Answer.IndependentOfLoad, []);
            case "analysis.headline.nothing" or "analysis.headline.noDifference": return (Answer.Nothing, []);
            case "analysis.headline.unusable": return (Answer.Unusable, []);
            case "analysis.headline.surroundings": return (Answer.Surroundings, []);
            case "analysis.headline.scene": return (Answer.Scene, []);
            case "analysis.headline.normal":
                var explained = report.Findings.First(f => f.Kind == FindingKind.NothingNotable).PossibleSources;
                return (Answer.Normal, [.. explained.Where(s => s.Support >= SupportLevel.Moderate && s.Support == explained[0].Support && (s == explained[0] || explained[0].Against.Any(a => a.Key is "analysis.against.group" or "analysis.against.fansInStep"))).Select(s => s.Source)]);
            case "analysis.headline.nothingLimited": return (Answer.NothingButLimited, []);
            default: return (Answer.Undetermined, []);
        }
    }

    /// <summary>95 % interval of a proportion (Wilson), in percent.</summary>
    public static (double Low, double High) Wilson(int hits, int n)
    {
        if (n == 0) return (double.NaN, double.NaN);
        const double z = 1.96;
        var p = hits / (double)n;
        var centre = p + z * z / (2 * n);
        var half = z * Math.Sqrt(p * (1 - p) / n + z * z / (4.0 * n * n));
        return (100 * Math.Max(0, (centre - half) / (1 + z * z / n)), 100 * Math.Min(1, (centre + half) / (1 + z * z / n)));
    }

    /// <summary>Two-sided exact sign test for paired results: how likely is a split this uneven without a real difference?</summary>
    public static double SignTest(int better, int worse)
    {
        var n = better + worse;
        if (n == 0) return 1;
        double term = Math.Pow(0.5, n), sum = 0;
        for (var k = 0; k <= Math.Min(better, worse); k++) { sum += term; term *= (n - k) / (double)(k + 1); }
        return Math.Min(1, 2 * sum);
    }
}