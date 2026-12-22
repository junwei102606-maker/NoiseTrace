using NoiseTrace.Core.Analysis;
using NoiseTrace.Evaluation.Locked.Synthesis;

namespace NoiseTrace.Evaluation.Locked.Cases;

/// <summary>
/// The locked cases made from real recordings, apart from the simulated ones. Only recordings whose split in the catalogue is
/// "locked" are used, and there simply are no cases when they are not on this PC.
/// </summary>
internal static class RecordedCases
{
    /// <summary>The recordings as they are.</summary>
    public static IEnumerable<EvaluationCase> AsTheyAre(RealAudioLibrary library) => RealAudioCases.All(library, "locked", DataSplit.Test);

    /// <summary>A recording combined with invented readings.</summary>
    public static IReadOnlyList<Draft> Hybrid(RealAudioLibrary library)
    {
        var m = new Material(library);
        return [.. HybridPartCases.All(m), .. HybridOpenCases.All(m), .. HybridOrdinaryCases.All(m)];
    }

    /// <summary>A recording made harder on purpose, without readings: moved away, compressed, mixed.</summary>
    public static IReadOnlyList<Draft> Processed(RealAudioLibrary library) => ProcessedCases.All(new Material(library));
}

/// <summary>Collects cases that need recordings. The numbers stay the same when some of the recordings are missing.</summary>
internal sealed class RecordedList(Material material, int first, EvidenceKind kind)
{
    private readonly CaseList _list = new(first, kind);

    public IReadOnlyList<Draft> Drafts => _list.Drafts;

    /// <param name="recordings">Identifiers in the catalogue, separated by spaces. The first one is the main sound.</param>
    /// <returns>False when a recording is missing on this PC.</returns>
    public bool Add(string recordings, CaseGroup group, ExpectedAnswer expected, SoundCharacter character, string description, Action<Scene> setUp,
        NoiseSource[]? heard = null, NoiseSource[]? right = null, NoiseSource[]? possible = null, SoundCharacter also = SoundCharacter.None)
    {
        var ids = recordings.Split(' ');
        _list.Add(group, expected, character, $"{description} [{string.Join(", ", ids)}]", setUp, heard, right, possible, also);
        if (!ids.All(material.Has))
        {
            _list.Drafts.RemoveAt(_list.Drafts.Count - 1);
            return false;
        }
        // A label that rests on a doubtful recording is no better than the recording.
        var entries = ids.Select(material.Entry).ToArray();
        var worst = entries.MaxBy(e => Array.IndexOf(["high", "medium", "low"], e.LabelReliability))!;
        Change(c => c with { LabelReliability = $"{worst.LabelReliability}: {string.Join(" / ", entries.Select(e => e.LabelReason))}" });
        return true;
    }

    public void Change(Func<EvaluationCase, EvaluationCase> change) => _list.Drafts[^1] = _list.Drafts[^1] with { Case = change(_list.Drafts[^1].Case) };
}
