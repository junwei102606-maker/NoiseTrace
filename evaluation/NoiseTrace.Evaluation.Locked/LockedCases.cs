using NoiseTrace.Evaluation.Locked.Cases;

namespace NoiseTrace.Evaluation.Locked;

/// <summary>
/// Entry point of the locked cases. Only run them to measure a finished version (evaluation/README.md).
/// <para>
/// Whoever changes the analysis must not read this project. The cases are described in Cases, the sounds are made in Synthesis,
/// Check holds the program that tests the cases themselves (labels, audibility, readings, repeatability).
/// </para>
/// </summary>
public static class LockedCases
{
    /// <summary>
    /// All 323 cases of the first locked set of 0.11.0. Its ordinary PCs and hard disks were opened during 0.11.0, the rest for 0.12.0. Nothing is
    /// computed before <see cref="EvaluationCase.Render"/> is called.
    /// </summary>
    public static IReadOnlyList<EvaluationCase> Load() => All();

    private static EvaluationCase[] All()
    {
        var library = RealAudioLibrary.Open();
        return
        [
            .. SimulatedCases.All().Concat(RecordedCases.Hybrid(library)).Concat(RecordedCases.Processed(library)).Select(d => d.Case),
            .. RecordedCases.AsTheyAre(library),
        ];
    }
}
