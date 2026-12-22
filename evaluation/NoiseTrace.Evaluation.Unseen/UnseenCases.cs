namespace NoiseTrace.Evaluation.Unseen;

/// <summary>
/// The locked cases of 0.12.0. They were written without any look at the analysis, its simulator, its tests or older cases, and they are only
/// run to measure a finished version. Whoever improves the analysis must not read them.
/// </summary>
public static class UnseenCases
{
    /// <summary>All cases. Without the recordings on this PC only the simulated ones, under the same ids.</summary>
    public static IReadOnlyList<EvaluationCase> Load()
    {
        var library = RealAudioLibrary.Open();
        var numbered = Numbered().Where(d => d.Draft.Recordings.All(id => library.Get(id) is not null)).Select(d => d.Draft.ToCase(d.Id));
        return [.. numbered, .. RealAudioCases.All(library, "locked12", DataSplit.Test)];
    }

    /// <summary>Every case with its id. The order says nothing, and the numbers stay the same when recordings are missing.</summary>
    internal static IReadOnlyList<(string Id, Draft Draft)> Numbered()
    {
        Draft[] all = [.. OrdinaryPcs.All(), .. NoisyPcs.All(), .. NamedOrdinary.All(), .. OpenCases.All(), .. FromRecordings.All()];
        var r = new Rng(0x0C12_2026);
        for (var i = all.Length - 1; i > 0; i--)
        {
            var k = r.Below(i + 1);
            (all[i], all[k]) = (all[k], all[i]);
        }
        return [.. all.Select((d, i) => ($"unseen-{i + 1:000}", d))];
    }
}
