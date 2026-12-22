using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Localization;
using NoiseTrace.Core.Sessions;

namespace NoiseTrace.Analysis.Diagnosis;

/// <summary>
/// The room as it was recorded away from the PC at the beginning of a session (<see cref="SessionConditions.Environment"/>). A tone that is just as loud a few metres
/// away does not come from the PC: everything a PC emits gets softer with the distance, except in a reverberant corner, and there by no more than a few
/// decibels. The other way round nothing is proven: what gets softer may still be another device on the same desk.
/// </summary>
internal sealed class RoomBaseline
{
    /// <summary>Doubling the distance takes about 6 dB off a sound outdoors, indoors rather 3 to 4.</summary>
    private const double SameDb = 3;
    private const double LeastSeconds = 5;

    private readonly Slice _away;
    private readonly Slice _near;

    private RoomBaseline(Slice away, Slice near, double end) => (_away, _near, End) = (away, near, end);

    /// <summary>Session seconds at which the recording at the PC begins.</summary>
    public double End { get; }

    public static RoomBaseline? Of(SessionData session, AnalysisOptions options)
    {
        if (options.StartTime is not null || options.EndTime is not null || session.Features is not { Count: > 0 }) return null;
        var room = session.Segments.Where(s => s.Condition == SessionConditions.Environment).ToList();
        if (room.Count == 0 || room.Sum(s => s.Duration) < LeastSeconds) return null;
        // Only a beginning can be left out of the analysis; later the readings and the sound have to stay one piece.
        var end = room.Max(s => s.End);
        var near = session.Segments.Where(s => s.Start >= end - 0.5 && s.Condition != SessionConditions.Environment).ToList();
        if (near.Count == 0 || session.Segments.Any(s => s.Condition != SessionConditions.Environment && s.Start < end - 0.5)) return null;
        return new RoomBaseline(new Slice(session, [.. room.Select(s => (s.Start + 0.2, s.End - 0.2))]), new Slice(session, [.. near.Select(s => (s.Start + 0.2, s.End - 0.2))]), end);
    }

    /// <summary>Whether a tone is as loud away from the PC as next to it, and how much louder it is there.</summary>
    public bool IsFromTheRoom(double hz, out double louderNearDb)
    {
        // A tone, not just the noise at that frequency: what is masked away from the PC proves nothing.
        var there = _away.Tones().Where(t => Math.Abs(t.Hz / hz - 1) < 0.015).Select(t => t.LevelDb).DefaultIfEmpty(float.NaN).Max();
        louderNearDb = _near.LevelAt(hz) - there;
        return louderNearDb < SameDb;
    }

    /// <summary>A finding about a tone that was heard in the room just as well.</summary>
    public Finding Check(Finding f)
    {
        if (f.FrequencyHz is not { } hz || f.Kind == FindingKind.ConditionDifference || !IsFromTheRoom(hz, out var db)) return f;
        // Whatever it seemed to follow: a source next to the microphone would have been louder there.
        return f with
        {
            State = SoundState.SoundFound, Severity = FindingSeverity.Info,
            PossibleSources = [new SourceHypothesis { Source = NoiseSource.EnvironmentOrExternal, Support = SupportLevel.Moderate, Reasons = [new LocalizedText("analysis.reason.room", FindingBuilder.F(Math.Max(0, db)))] }],
            Interpretation = new LocalizedText("analysis.interpret." + NoiseSource.EnvironmentOrExternal),
            NextSteps = [new LocalizedText("analysis.next.pcOff")],
        };
    }
}
