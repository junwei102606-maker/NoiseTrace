namespace NoiseTrace.Evaluation.Blind;

/// <summary>
/// Entry point of the independent cases. They were made from physics and real recordings, without looking at the detector or
/// at the built-in simulator.
/// </summary>
public static class BlindCases
{
    /// <summary>The development cases of 0.10.0. Nothing is computed before <see cref="EvaluationCase.Render"/> is called.</summary>
    public static IReadOnlyList<EvaluationCase> Development()
    {
        var library = RealAudioLibrary.Open();
        return [.. RealAudioCases.All(library, "dev", DataSplit.Development), .. DevelopmentSimulated.All(), .. DevelopmentHybrid.All(library)];
    }

    /// <summary>
    /// The locked set of 0.10.0. It was opened for 0.11.0 to find out why sources were missed, so it is development data now:
    /// good results on it prove nothing any more. The locked cases of today are in NoiseTrace.Evaluation.Locked.
    /// </summary>
    public static IReadOnlyList<EvaluationCase> FormerTest()
    {
        var library = RealAudioLibrary.Open();
        return [.. RealAudioCases.All(library, "former-test", DataSplit.Development), .. TestSimulated.All(), .. TestHybrid.All(library)];
    }
}
