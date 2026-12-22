using NoiseTrace.Core.Analysis;
using NoiseTrace.Evaluation.Locked.Cases;

namespace NoiseTrace.Evaluation.Locked.Check;

/// <summary>Rules every label has to follow. Needs no sound, so it also covers cases made from recordings.</summary>
internal static class LabelCheck
{
    /// <summary>Kinds of sources that a sound can show by itself. Everything else is a particular part of a PC.</summary>
    private static readonly NoiseSource[] Kinds =
    [
        NoiseSource.UnspecifiedFan, NoiseSource.MainsHum, NoiseSource.Airflow, NoiseSource.MechanicalContactOrResonance,
    ];

    private static readonly NoiseSource[] NotThePc = [NoiseSource.EnvironmentOrExternal, NoiseSource.CaptureArtifact];
    private static readonly NoiseSource[] Fans = [NoiseSource.CpuFan, NoiseSource.GpuFan, NoiseSource.CaseFan, NoiseSource.PowerSupplyFan];

    public static List<string> Run(IReadOnlyList<EvaluationCase> cases)
    {
        var problems = new List<string>();
        foreach (var g in cases.GroupBy(c => c.Id).Where(g => g.Count() > 1)) problems.Add($"{g.Key}: id used {g.Count()} times");
        foreach (var g in cases.GroupBy(c => c.Description).Where(g => g.Count() > 1)) problems.Add($"{g.First().Id}: description used {g.Count()} times");
        foreach (var c in cases)
        {
            void Need(bool ok, string what) { if (!ok) problems.Add($"{c.Id}: {what}"); }
            Need(c.Split == DataSplit.Test, "is not in the test split");
            Need(c.Description.Length > 15, "has no description");
            Need(c.Character != SoundCharacter.None || c.Kind != EvidenceKind.Simulated, "has no character");
            Need((c.Character & c.AlsoAcceptable) == 0, "the same character is main and secondary");
            Need(c.Conditions.Distinct().Count() == c.Conditions.Count, "has a condition twice");
            Need(c.TrueSources.Distinct().Count() == c.TrueSources.Count, "has a true source twice");
            Need(!c.TrueSources.Concat(c.AcceptableSources).Concat(c.PlausibleParts).Contains(NoiseSource.Unknown), "names an unknown source");
            if (c.IsSoundOnly) continue;
            var parts = c.AcceptableSources.Except(Kinds).Except(NotThePc).ToArray();
            switch (c.Expected)
            {
                case ExpectedAnswer.Source:
                    Need(c.TrueSources.Count > 0, "a source is expected but none is true");
                    Need(c.TrueSources.Intersect(c.AcceptableSources).Any(), "no true source may be named");
                    Need(parts.All(c.TrueSources.Contains), "a part may be named that cannot be heard");
                    Need(!c.TrueSources.Intersect(Fans).Any() || c.AcceptableSources.Contains(NoiseSource.UnspecifiedFan), "the general name for a fan is missing");
                    Need(!c.AcceptableSources.Intersect(NotThePc).Any(), "a source in the PC and outside at once");
                    Need(c.PlausibleParts.Count == 0, "plausible parts belong to undeterminable cases");
                    break;
                case ExpectedAnswer.Undetermined:
                    Need(parts.Length == 0, "a particular part may be named although it cannot be determined");
                    Need(c.PlausibleParts.Count >= 2, "fewer than two plausible parts");
                    Need(!c.PlausibleParts.Intersect(Kinds).Any(), "a plausible part is a kind, not a part");
                    Need(c.TrueSources.Except(Kinds).All(c.PlausibleParts.Contains), "the true part is not among the plausible ones");
                    break;
                case ExpectedAnswer.External:
                    Need(c.TrueSources.Count == 0, "an external sound has a source in the PC");
                    Need(parts.Length == 0, "a part of the PC may be named for an external sound");
                    Need(c.AcceptableSources.Contains(NoiseSource.EnvironmentOrExternal), "may not be called external");
                    break;
                case ExpectedAnswer.Nothing:
                    Need(c.TrueSources.Count + c.AcceptableSources.Count + c.PlausibleParts.Count == 0, "an ordinary PC has sources");
                    Need(c.Group == CaseGroup.Normal, "an ordinary PC is in another group");
                    break;
            }
            Need(c.Group != CaseGroup.MixedSources || c.TrueSources.Count >= 2, "mixed sources with fewer than two parts");
        }
        // The conditions of recordings used as they are come from the catalogue.
        foreach (var kind in cases.Where(c => c.Kind != EvidenceKind.RealAudio).GroupBy(c => c.Kind))
            foreach (var g in kind.SelectMany(c => c.Conditions).GroupBy(t => t).Where(g => g.Count() < 3 && !g.Key.StartsWith("sources:", StringComparison.Ordinal)))
                problems.Add($"condition {g.Key} occurs only {g.Count()} times among the {kind.Key} cases");
        return problems;
    }
}

internal static class Summary
{
    /// <param name="parts">Also what the cases contain, which nobody who works on the analysis should know.</param>
    public static void Print(IReadOnlyList<EvaluationCase> all, bool parts)
    {
        foreach (var cases in all.GroupBy(c => c.Kind).OrderBy(g => g.Key))
        {
            Console.WriteLine($"{cases.Key}: {cases.Count()} cases");
            Table("  expected", cases.Select(c => c.Expected.ToString()));
            Table("  group", cases.Select(c => c.Group.ToString()));
            if (parts) Table("  true parts of nameable cases", cases.Where(c => c.Expected == ExpectedAnswer.Source).SelectMany(c => c.TrueSources).Select(s => s.ToString()));
            Table("  condition", cases.SelectMany(c => c.Conditions));
        }
    }

    private static void Table(string title, IEnumerable<string> values) =>
        Console.WriteLine($"{title}: " + string.Join(", ", values.GroupBy(v => v).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => $"{g.Key} {g.Count()}")));
}
