namespace NoiseTrace.Evaluation;

/// <summary>
/// The locked cases of 0.12.0 ran once in full. The summary showed fewer false alarms, but also more noises that were missed. To find out why, the simulated cases
/// with an odd number were opened and are development data since then. The author had numbered the cases in random order, so the choice favours nobody. The even
/// numbers stay locked, and so does everything made of real recordings, because the same recordings appear in several cases.
/// </summary>
internal static class Opened
{
    public static bool Contains(EvaluationCase c) => c.Kind == EvidenceKind.Simulated && c.Id.StartsWith("unseen-", StringComparison.Ordinal) && (c.Id[^1] - '0') % 2 == 1;
}