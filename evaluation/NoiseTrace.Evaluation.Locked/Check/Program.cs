using System.Diagnostics;
using System.Globalization;
using NoiseTrace.Evaluation.Locked.Cases;
using NoiseTrace.Evaluation.Locked.Synthesis;

namespace NoiseTrace.Evaluation.Locked.Check;

/// <summary>
/// Tests the cases, not the analysis: <c>dotnet run -c Release -- [--quick] [--repeat] [--recorded] [--details] [--wav folder] [first]
/// [count]</c>. Prints numbers and the ids of cases with problems; <c>--quick</c> leaves out everything that has to be rendered,
/// <c>--repeat</c> renders twice and compares, <c>--recorded</c> takes only the cases made from recordings. <c>--details</c> and
/// <c>--wav</c> give away what the cases contain: not for anybody who works on the analysis. Exit code 1 when something is wrong.
/// </summary>
internal static class Program
{
    private static int Main(string[] args)
    {
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        var folder = args.SkipWhile(a => a != "--wav").Skip(1).FirstOrDefault();
        var numbers = args.Where(a => !a.StartsWith('-') && a != folder).Select(int.Parse).ToArray();
        var library = RealAudioLibrary.Open();
        Draft[] recorded = [.. RecordedCases.Hybrid(library), .. RecordedCases.Processed(library)];
        Draft[] drafts = args.Contains("--recorded") ? recorded : [.. SimulatedCases.All(), .. recorded];
        List<string> problems = [.. ToolCheck.Run(), .. LabelCheck.Run(LockedCases.Load())];
        var details = args.Contains("--details");
        Summary.Print(LockedCases.Load(), details);

        if (!args.Contains("--quick"))
        {
            var watch = Stopwatch.StartNew();
            var part = drafts.Skip(numbers.ElementAtOrDefault(0)).Take(numbers.Length > 1 ? numbers[1] : int.MaxValue).ToArray();
            var results = new SoundCheck.Result[part.Length];
            Parallel.For(0, part.Length, new ParallelOptions { MaxDegreeOfParallelism = 6 }, i => results[i] = SoundCheck.Run(part[i], args.Contains("--repeat"), folder));
            foreach (var r in results)
            {
                if (details) Console.WriteLine(r.Details);
                problems.AddRange(r.Problems);
            }
            Console.WriteLine($"{part.Length} cases rendered and measured in {watch.Elapsed.TotalSeconds:0} s");
        }
        if (!args.Contains("--quick") && numbers.Length == 0) problems.AddRange(AsTheyAre([.. RecordedCases.AsTheyAre(library)], details));
        foreach (var p in problems) Console.WriteLine("PROBLEM " + p);
        Console.WriteLine(problems.Count == 0 ? "No problems." : $"{problems.Count} problems.");
        return problems.Count == 0 ? 0 : 1;
    }

    /// <summary>
    /// Recordings that are used as they are. Their labels come from the catalogue, so a contradiction with what can be measured is
    /// only pointed out.
    /// </summary>
    private static IEnumerable<string> AsTheyAre(EvaluationCase[] cases, bool details)
    {
        var results = new (string? Problem, string Line, int Doubts)[cases.Length];
        Parallel.For(0, cases.Length, new ParallelOptions { MaxDegreeOfParallelism = 6 }, i =>
        {
            var c = cases[i];
            var r = c.Render();
            var seconds = r.Audio.Length / (double)r.SampleRate;
            var measured = CharacterCheck.Measure(r.Audio, r.SampleRate);
            string[] doubts = [.. CharacterCheck.Compare(measured, c.Character, c.AlsoAcceptable, withPc: false)];
            results[i] = (seconds is < 8 or > 310 || !r.Audio.All(float.IsFinite) || r.Telemetry.Count > 0 || c.Character == default ? $"{c.Id}: cannot be used" : null,
                $"{c.Id} {seconds:0} s | {c.Character} ({c.AlsoAcceptable}) | {measured} | {string.Join("; ", doubts)}", doubts.Length);
        });
        if (details) foreach (var r in results) Console.WriteLine(r.Line);
        Console.WriteLine($"{cases.Length} recordings as they are, the label of {results.Count(r => r.Doubts > 0)} is doubtful by measurement");
        return results.Select(r => r.Problem).OfType<string>();
    }
}
