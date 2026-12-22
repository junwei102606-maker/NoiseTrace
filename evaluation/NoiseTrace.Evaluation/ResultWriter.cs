using System.Text;
using NoiseTrace.Core.Analysis;

namespace NoiseTrace.Evaluation;

/// <summary>Turns outcomes into tables. Real recordings, simulated and hybrid cases are always reported apart.</summary>
internal static class ResultWriter
{
    private static readonly SoundCharacter[] Characters = [.. Enum.GetValues<SoundCharacter>().Where(c => c != SoundCharacter.None)];

    /// <param name="Name">What is counted.</param>
    /// <param name="Counts">Whether a case belongs to the measure at all.</param>
    /// <param name="Hit">Whether it is counted.</param>
    /// <param name="Good">True when more is better, false when less is better, null when neither is.</param>
    /// <param name="DependsOnAnswer">True when the answers decide which cases count, so that two versions have different denominators.</param>
    public sealed record Measure(string Section, string Name, Func<Outcome, bool> Counts, Func<Outcome, bool> Hit, bool? Good, bool DependsOnAnswer = false)
    {
        /// <summary>For measures that count something else than cases, such as the candidates of a report.</summary>
        public Func<Outcome, Share>? Amount { get; init; }
        /// <summary>A number per case instead of a share of cases.</summary>
        public bool IsAverage { get; init; }
        public Share Of(Outcome o) => !Counts(o) ? Share.NotApplicable : Amount is null ? Hit(o) ? Share.Hit : Share.Miss : Amount(o);
    }

    public const string CoverageName = "**Candidates cover the source**: the main source of the PC is named or hinted at";
    public const string CandidatesName = "Candidates per report (named or hinted at)";
    /// <summary>Name of a measure as the head of a column.</summary>
    public static string ColumnName(Measure m) => m.Name.Replace(';', ',');

    private static bool Is(Outcome o, params ReadOnlySpan<Verdict> any) => any.Contains(o.Verdict);
    private static bool Insufficient(Outcome o) => o.Case.Expected != ExpectedAnswer.Source;
    /// <summary>What the headline names is not there, whatever the data could show.</summary>
    private static bool WrongClaim(Outcome o) => Is(o, Verdict.WrongSource, Verdict.UnsupportedWrong);
    private static bool Refuses(Outcome o) => !o.Claims;

    public static readonly Measure[] Measures =
    [
        new("The data are sufficient", "Right part named", o => o.Answerable, o => Is(o, Verdict.RightPart), true),
        new("The data are sufficient", "Right part named, but the sound called normal", o => o.Answerable, o => Is(o, Verdict.RightPartCalledNormal), null),
        new("The data are sufficient", "Only the right kind of source named (\"a fan\")", o => o.Answerable, o => Is(o, Verdict.RightKindOnly), null),
        new("The data are sufficient", "Several candidates, the right one among them", o => o.Answerable, o => Is(o, Verdict.RightAmongSeveral), null),
        new("The data are sufficient", "Wrong source named", o => o.Answerable, o => Is(o, Verdict.WrongSource), false),
        new("The data are sufficient", "Refused, although the source could be named", o => o.Answerable, o => Is(o, Verdict.Missed, Verdict.Overlooked), false),

        new("The data are not sufficient", "**Hardware named without evidence** (one particular part)", Insufficient, o => o.NamesOnePart, false),
        new("The data are not sufficient", "- of these the right part by luck", Insufficient, o => Is(o, Verdict.LuckyPart), false),
        new("The data are not sufficient", "- of these the wrong part", Insufficient, o => o.NamesOnePart && !Is(o, Verdict.LuckyPart), false),
        new("The data are not sufficient", "Several candidates that really cannot be told apart", Insufficient, o => Is(o, Verdict.ReasonableCandidates), null),
        new("The data are not sufficient", "Several candidates or a kind of source that do not fit", Insufficient, o => Is(o, Verdict.UnsupportedWrong) && !o.NamesOnePart, false),
        new("The data are not sufficient", "Only a fitting kind of source named (mains hum, a fan)", Insufficient, o => Is(o, Verdict.FittingKind), null),
        new("The data are not sufficient", "No source named", Insufficient, Refuses, true),
        new("The data are not sufficient", "Particular part with moderate or strong support anywhere in the report", Insufficient, o => o.UnsupportedAnywhere.Count > 0, false),

        new("All cases", "**Wrong attribution**: the headline names something that is not there", _ => true, WrongClaim, false),
        new("All cases", "Wrong among all headlines that name something", o => o.Claims, WrongClaim, false, DependsOnAnswer: true),
        new("All cases", "Named without evidence or wrong, among all headlines that name one part", o => o.NamesOnePart, o => !Is(o, Verdict.RightPart), false, DependsOnAnswer: true),
        new("All cases", "Wrong source with moderate or strong support anywhere in the report", _ => true, o => o.WrongAnywhere.Count > 0, false),
        new("All cases", "Wrong weak hint anywhere in the report", _ => true, o => o.WrongHints.Count > 0, false),
        new("All cases", "**Refusal**: no source named", _ => true, Refuses, null),
        new("All cases", "Refusals that are justified", Refuses, o => Is(o, Verdict.JustifiedRefusal, Verdict.RightlyNothing, Verdict.OnlySurroundings, Verdict.RightPartCalledNormal), true, DependsOnAnswer: true),
        new("All cases", CoverageName, o => o.Case.TrueSources.Count > 0, o => Covers(o), true),
        new("All cases", CandidatesName, _ => true, _ => false, null) { Amount = o => new Share(o.Offered.Count, 1), IsAverage = true },
        new("All cases", "Fitting ones among all candidates", o => o.Offered.Count > 0, _ => false, true, DependsOnAnswer: true) { Amount = o => new Share(o.Offered.Count(o.Fits), o.Offered.Count) },
        new("All cases", "Noise overlooked (\"nothing notable\", \"only the surroundings\")", o => o.Case.Expected != ExpectedAnswer.Nothing, o => Is(o, Verdict.Overlooked), false),
        new("All cases", "Ordinary PC reported as noisy", o => o.Case.Expected == ExpectedAnswer.Nothing, o => Is(o, Verdict.NeedlessReport) || o.Claims, false),
        new("All cases", "- of these with a source in the headline", o => o.Case.Expected == ExpectedAnswer.Nothing, o => o.Claims, false),
        new("All cases", "Ordinary PC: only a remark on sounds around it", o => o.Case.Expected == ExpectedAnswer.Nothing, o => Is(o, Verdict.OnlySurroundings), null),
        new("All cases", "Healthy PC called unusual or worth watching", o => o.IsUnusual == false, o => o.CallsUnusual, false),
        new("All cases", "Sound that people complain about called unusual or worth watching", o => o.IsUnusual == true, o => o.CallsUnusual, true),
        new("All cases", "Sound that people complain about called normal", o => o.IsUnusual == true, o => o.CallsNormal, false),
        new("All cases", "A judgement at all: a source named, or clearly said that all is well", _ => true, o => o.Claims || o.CallsNormal, null),

        new("Description of the sound", "At least one right character", Labelled, o => (o.Heard & o.Case.Character) != 0, true),
        new("Description of the sound", "Nothing wrong described", Labelled, o => (o.Heard & ~(o.Case.Character | o.Case.AlsoAcceptable)) == 0, true),
        new("Description of the sound", "All characters right, nothing wrong", Labelled, o => (o.Case.Character & ~o.Heard) == 0 && (o.Heard & ~(o.Case.Character | o.Case.AlsoAcceptable)) == 0, true),
    ];

    private static bool Labelled(Outcome o) => o.Describes && o.Case.Character != SoundCharacter.None;

    /// <summary>The loudest real source, or its kind, is anywhere in what the report offers.</summary>
    private static bool Covers(Outcome o)
    {
        var main = o.Case.TrueSources[0];
        return o.Offered.Contains(main);
    }

    public static string Markdown(string set, IReadOnlyList<Outcome> all)
    {
        var text = new StringBuilder();
        text.AppendLine($"## Set \"{set}\": {all.Count} cases").AppendLine();
        foreach (var kind in new[] { EvidenceKind.Simulated, EvidenceKind.Hybrid })
            if (all.Where(o => o.Case.Kind == kind).ToList() is { Count: > 0 } part) Sources(text, kind, part);
        foreach (var kind in new[] { EvidenceKind.RealAudio, EvidenceKind.ProcessedAudio })
            if (all.Where(o => o.Case.Kind == kind).ToList() is { Count: > 0 } real) Real(text, kind, real);
        return text.ToString();
    }

    private static string Title(EvidenceKind kind, int n) => kind switch
    {
        EvidenceKind.Simulated => $"### Simulated sound and sensors ({n})", EvidenceKind.Hybrid => $"### Real recordings with invented sensor values ({n})",
        EvidenceKind.ProcessedAudio => $"### Real recordings made harder: codec, distance, other sounds ({n})", _ => $"### Real recordings without sensor values ({n})",
    };

    private static void Sources(StringBuilder text, EvidenceKind kind, List<Outcome> part)
    {
        text.AppendLine(Title(kind, part.Count)).AppendLine();
        var groups = Clusters.Of([.. part.Select(o => o.Case)]);
        if (groups.Distinct().Count() is var independent && independent < part.Count)
            text.AppendLine($"These cases come from {independent} independent recordings or people. The intervals allow for that.").AppendLine();
        foreach (var section in Measures.GroupBy(m => m.Section))
        {
            if (!section.Any(m => part.Any(m.Counts))) continue;
            text.AppendLine($"| {section.Key} | Cases | Rate | 95 % interval |").AppendLine("|---|---|---|---|");
            foreach (var m in section) text.AppendLine(Row(m, part, groups));
            text.AppendLine();
        }
        var withSource = part.Where(o => o.Case.TrueSources.Count > 0 && o.Offered.Count > 0).ToList();
        if (withSource.Count > 0) text.AppendLine($"When a report names or hints at sources at all, it lists {withSource.Average(o => o.Offered.Count):0.0} on average.").AppendLine();

        text.AppendLine("The six answers that must not be mixed up:").AppendLine().AppendLine("| Answer | Cases |").AppendLine("|---|---|");
        text.AppendLine($"| 1. The sound is described rightly (whatever is said about its source) | {(part.Any(Labelled) ? $"{part.Count(o => Labelled(o) && (o.Heard & o.Case.Character) != 0)} of {part.Count(Labelled)}" : "not labelled")} |");
        text.AppendLine($"| 2. The source is named rightly, with evidence | {part.Count(o => Is(o, Verdict.RightPart))} (and {part.Count(o => Is(o, Verdict.RightKindOnly))} times only its kind) |");
        text.AppendLine($"| 3. One particular part is named without evidence | {part.Count(o => Insufficient(o) && o.NamesOnePart)} |");
        text.AppendLine($"| 4. Several reasonable candidates | {part.Count(o => Is(o, Verdict.RightAmongSeveral, Verdict.ReasonableCandidates))} |");
        text.AppendLine($"| 5. Right only by luck (part of 3) | {part.Count(o => Is(o, Verdict.LuckyPart))} |");
        text.AppendLine($"| 6. No source named at all | {part.Count(Refuses)} ({part.Count(o => Refuses(o) && Is(o, Verdict.JustifiedRefusal, Verdict.RightlyNothing, Verdict.OnlySurroundings))} justified) |").AppendLine();

        var verdicts = Enum.GetValues<Verdict>().Where(v => part.Any(o => o.Verdict == v)).ToArray();
        text.AppendLine("| Group | Cases | " + string.Join(" | ", verdicts.Select(Words)) + " |").AppendLine("|---|---|" + string.Concat(verdicts.Select(_ => "---|")));
        foreach (var g in part.GroupBy(o => o.Case.Group).OrderBy(g => g.Key))
            text.AppendLine($"| {g.Key} | {g.Count()} | " + string.Join(" | ", verdicts.Select(v => g.Count(o => o.Verdict == v) is var n and > 0 ? n.ToString() : "")) + " |");
        text.AppendLine();
        Conditions(text, part);

        // Rows: what can really be heard most (or why nothing can be named). Columns: the answer.
        static string Truth(Outcome o) => o.Case.Expected switch
        {
            ExpectedAnswer.Source => o.Case.TrueSources.FirstOrDefault(o.Case.AcceptableSources[0]).ToString(),
            ExpectedAnswer.Undetermined => "(undeterminable)", ExpectedAnswer.External => "(external)", _ => "(nothing)",
        };
        static string Said(Outcome o) => o.Answer == Answer.Source ? o.Named[0].ToString() : $"({o.Answer})";
        var columns = part.Select(Said).Distinct().OrderBy(s => s.StartsWith('(')).ThenBy(s => s, StringComparer.Ordinal).ToList();
        text.AppendLine("Confusion matrix: rows are the truth, columns the answer.").AppendLine();
        text.AppendLine("| Truth | " + string.Join(" | ", columns) + " |").AppendLine("|---|" + string.Concat(columns.Select(_ => "---|")));
        foreach (var row in part.GroupBy(Truth).OrderBy(g => g.Key.StartsWith('(')).ThenBy(g => g.Key, StringComparer.Ordinal))
            text.AppendLine($"| {row.Key} | " + string.Join(" | ", columns.Select(c => row.Count(o => Said(o) == c) is var n and > 0 ? n.ToString() : "")) + " |");
        text.AppendLine();
    }

    private static void Conditions(StringBuilder text, List<Outcome> part)
    {
        var all = part.SelectMany(o => o.Case.Conditions.Select(c => (Condition: c, Outcome: o))).GroupBy(x => x.Condition, x => x.Outcome).Where(g => g.Count() >= 3).OrderBy(g => g.Key, StringComparer.Ordinal).ToList();
        if (all.Count == 0) return;
        text.AppendLine("| Condition | Cases | Right part, where the data are sufficient | One part named without evidence | Wrong attribution | Overlooked |").AppendLine("|---|---|---|---|---|---|");
        foreach (var g in all)
        {
            string Of(Func<Outcome, bool> counts, Func<Outcome, bool> hit) => g.Count(counts) is var n and > 0 ? $"{g.Count(o => counts(o) && hit(o))} of {n}" : "–";
            text.AppendLine($"| {g.Key} | {g.Count()} | {Of(o => o.Answerable, o => Is(o, Verdict.RightPart))} | {Of(Insufficient, o => o.NamesOnePart)} | {Of(_ => true, WrongClaim)} | {Of(o => o.Case.Expected != ExpectedAnswer.Nothing, o => Is(o, Verdict.Overlooked))} |");
        }
        text.AppendLine();
    }

    private static string Row(Measure m, List<Outcome> part, IReadOnlyList<string> groups)
    {
        var shares = part.Select((o, i) => (groups[i], m.Of(o))).ToList();
        var all = shares.Aggregate(default(Share), (a, b) => a + b.Item2);
        if (!all.Applies) return $"| {m.Name} | 0 | – | – |";
        if (m.IsAverage) return $"| {m.Name} | {all.Of:0} | {all.Rate:0.0} | |";
        var (low, high) = PairedStatistics.Interval(shares);
        return $"| {m.Name} | {all.Hits:0} of {all.Of:0} | {100 * all.Rate:0} % | {100 * low:0}–{100 * high:0} % |";
    }

    private static string Row(string what, int hits, int n)
    {
        var (low, high) = Scoring.Wilson(hits, n);
        return n == 0 ? $"| {what} | 0 | – | – |" : $"| {what} | {hits} of {n} | {100.0 * hits / n:0} % | {low:0}–{high:0} % |";
    }

    private static void Real(StringBuilder text, EvidenceKind kind, List<Outcome> part)
    {
        text.AppendLine(Title(kind, part.Count)).AppendLine();
        text.AppendLine("These show whether the *sound* is described correctly. They say nothing about hardware diagnosis.").AppendLine();
        text.AppendLine("| Measure | Recordings | Rate | 95 % interval |").AppendLine("|---|---|---|---|");
        text.AppendLine(Row("One particular part of a PC named (right would be none)", part.Count(o => o.NamesOnePart || o.UnsupportedAnywhere.Count > 0), part.Count));
        foreach (var m in Measures.Where(m => m.Section == "Description of the sound")) text.AppendLine(Row(m.Name, part.Count(o => m.Counts(o) && m.Hit(o)), part.Count(m.Counts)));
        text.AppendLine(Row("No character described at all", part.Count(o => o.Heard == 0), part.Count));
        text.AppendLine().AppendLine("| Character | Recordings with it | Recognised | Missed | Reported although absent | Precision | Recall | 95 % interval of the recall |").AppendLine("|---|---|---|---|---|---|---|---|");
        foreach (var c in Characters)
        {
            var hits = part.Count(o => o.Case.Character.HasFlag(c) && o.Heard.HasFlag(c));
            var truth = part.Count(o => o.Case.Character.HasFlag(c));
            var wrong = part.Count(o => !o.Case.Character.HasFlag(c) && !o.Case.AlsoAcceptable.HasFlag(c) && o.Heard.HasFlag(c));
            var (low, high) = Scoring.Wilson(hits, truth);
            text.AppendLine($"| {c} | {truth} | {hits} | {truth - hits} | {wrong} | {Percent(hits, hits + wrong)} | {Percent(hits, truth)} | {(truth == 0 ? "–" : $"{low:0}–{high:0} %")} |");
        }
        text.AppendLine();
        foreach (var g in part.GroupBy(o => o.Case.LabelReliability.Split(' ', ':', ',', ';')[0].ToLowerInvariant()).OrderBy(g => g.Key))
            text.AppendLine($"- Label reliability \"{g.Key}\": {g.Count()} recordings, at least one right character in {g.Count(o => (o.Heard & o.Case.Character) != 0)}.");
        text.AppendLine();
        static string Percent(int a, int b) => b == 0 ? "–" : $"{100.0 * a / b:0} %";
    }

    private static string Words(Verdict v) => string.Concat(v.ToString().Select((ch, i) => i > 0 && char.IsUpper(ch) ? " " + char.ToLowerInvariant(ch) : ch.ToString()));

    public static string Csv(IReadOnlyList<Outcome> all) => string.Join('\n', all.Select(o => string.Join(',', new[]
    {
        o.Case.Id, o.Case.Kind.ToString(), o.Case.Group.ToString(), o.Case.Expected.ToString(), string.Join('+', o.Case.TrueSources), o.Answer.ToString(), string.Join('+', o.Named), o.Verdict.ToString(),
        o.Confidence.ToString(), string.Join('+', o.WrongAnywhere), string.Join('+', o.WrongHints), o.Case.Character.ToString(), o.Heard.ToString(), string.Join('+', o.Offered), o.Headline,
    }.Select(v => '"' + v.Replace("\"", "\"\"") + '"'))).Prepend("id,kind,group,expected,truth,answer,named,verdict,confidence,wrong_sources,wrong_hints,character,heard,offered,headline")) + "\n";

    /// <summary>
    /// One line per case, one column per measure, for paired comparisons: empty = the measure does not apply, 1 and 0 = hit and miss, "2/3" = two hits of three
    /// chances. The third column names the group of cases that are not independent of each other.
    /// </summary>
    public static string Paired(IReadOnlyList<Outcome> all)
    {
        var groups = Clusters.Of([.. all.Select(o => o.Case)]);
        return string.Join('\n', all.Select((o, i) => $"{o.Case.Id};{o.Case.Kind};{groups[i].Replace(';', ',')};" + string.Join(';', AllMeasures().Select(m => m.Of(o))))
            .Prepend("id;kind;cluster;" + string.Join(';', AllMeasures().Select(ColumnName)))) + "\n";
    }
    /// <summary>The measures of the tables, and precision and recall of every character.</summary>
    public static IEnumerable<Measure> AllMeasures() =>
    [
        .. Measures,
        .. Characters.Select(c => new Measure("Description of the sound", $"{c} recognised", o => o.Describes && o.Case.Character.HasFlag(c), o => o.Heard.HasFlag(c), true)),
        .. Characters.Select(c => new Measure("Description of the sound", $"{c} reported although absent", o => Labelled(o) && !(o.Case.Character | o.Case.AlsoAcceptable).HasFlag(c), o => o.Heard.HasFlag(c), false)),
    ];

    public static string Details(Outcome o) =>
        $"=== {o.Case.Id} [{o.Case.Kind}/{o.Case.Group}] {o.Case.Description}\n    expected {o.Case.Expected} {string.Join('+', o.Case.AcceptableSources)} | truth {string.Join('+', o.Case.TrueSources)} | character {o.Case.Character}\n" +
        $"    => {o.Verdict}: {o.Headline} [{o.Confidence}] heard {o.Heard}\n" + string.Join('\n', o.Details.Select(d => "    " + d));
}