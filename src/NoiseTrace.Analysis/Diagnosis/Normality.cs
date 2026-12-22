using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Localization;

namespace NoiseTrace.Analysis.Diagnosis;

/// <summary>
/// How unusual a sound is for a healthy PC. This is a question of its own: a fan that speeds up in a game can be named with certainty and is
/// perfectly normal, and a strange tone stays strange when nobody knows where it comes from. Nothing here therefore looks at how well a source is
/// supported, only at what kind of thing it would be. And nothing here says that a part is defective; a recording cannot show that.
/// </summary>
internal static class Normality
{
    /// <summary>
    /// Ten decibels more are heard as twice as loud. The range of the level leaves out the loudest and the softest moments, so nine measured here are about ten.
    /// Less than that is what the fans of a healthy PC do when it works.
    /// </summary>
    public const double TwiceAsLoudDb = 9;

    /// <summary>
    /// The heads of a mechanical disk can be heard, and the drive is fine. The usual clicking raises the level by up to about four decibels over the PC at rest;
    /// from five on it is what people complain about.
    /// </summary>
    public const double LoudDiskDb = 5;

    /// <summary>Hiss and buzz of electronics have no business in the normal sound of a PC, but a trace of it is there in most.</summary>
    public const double LoudElectronicsDb = 5;

    /// <summary>A tone.</summary>
    /// <param name="hz">Its frequency.</param>
    /// <param name="prominenceDb">Tone-to-noise ratio while it is at its clearest.</param>
    /// <param name="noticeable">Whether somebody who just listens would remark on it (see <see cref="FindingBuilder"/>).</param>
    public static SoundState OfTone(double hz, double prominenceDb, bool noticeable) =>
        !noticeable ? SoundState.Normal : prominenceDb >= ToneCandidate.ProminentDb(hz) ? SoundState.Unusual : SoundState.WorthWatching;

    /// <summary>The level as a whole goes up and down.</summary>
    /// <param name="source">What would explain it best, or null.</param>
    /// <param name="rangeDb">How much it changes.</param>
    /// <param name="diskDb">How much of it goes with the activity of a disk.</param>
    public static SoundState OfLevel(NoiseSource? source, double rangeDb, double diskDb) => source switch
    {
        NoiseSource.HardDisk => diskDb >= LoudDiskDb ? SoundState.WorthWatching : SoundState.Normal,
        NoiseSource.GpuElectronics or NoiseSource.CpuPowerDelivery or NoiseSource.PowerSupplyElectronics or NoiseSource.ChargerOrAdapter => rangeDb >= LoudElectronicsDb ? SoundState.Unusual : SoundState.WorthWatching,
        NoiseSource.MechanicalContactOrResonance => rangeDb >= LoudElectronicsDb ? SoundState.Unusual : SoundState.WorthWatching,
        _ => rangeDb >= TwiceAsLoudDb ? SoundState.WorthWatching : SoundState.Normal,
    };

    /// <summary>Clicks without a rhythm.</summary>
    public static SoundState OfClicks(NoiseSource? source, SupportLevel support, double diskDb) =>
        support < SupportLevel.Moderate ? SoundState.SoundFound : source == NoiseSource.HardDisk ? diskDb >= LoudDiskDb ? SoundState.WorthWatching : SoundState.Normal : SoundState.Unusual;

    /// <summary>Clicks with a rhythm: something touches something else, and does so once per turn.</summary>
    public static SoundState OfTicking(double regularity, bool followsFan) => followsFan || regularity >= 0.85 ? SoundState.Unusual : SoundState.WorthWatching;

    /// <summary>The state of a whole recording is the one of its most unusual sound.</summary>
    public static SoundState Of(IEnumerable<Finding> findings, bool unusable, bool limited, bool soundOnly)
    {
        if (unusable) return SoundState.NotEnoughEvidence;
        // Without readings nobody can say what the device was doing, so nobody can say whether this belongs to it.
        if (soundOnly) return SoundState.SoundFound;
        var worst = findings.Select(f => f.State).Where(s => s is not (SoundState.NotAssessed or SoundState.NotEnoughEvidence)).DefaultIfEmpty(SoundState.Normal).MaxBy(Rank);
        return worst is SoundState.Normal && limited ? SoundState.NotEnoughEvidence : worst;
    }

    public static int Rank(SoundState s) => s switch { SoundState.Unusual => 3, SoundState.WorthWatching => 2, SoundState.SoundFound => 1, _ => 0 };

    /// <summary>Why this state: one sentence for the person who has to decide something.</summary>
    public static LocalizedText Reason(SoundState state, Finding? main, bool soundOnly)
    {
        var source = main?.PossibleSources.Count > 0 && main.PossibleSources[0].Support >= SupportLevel.Moderate ? main.PossibleSources[0].Source : (NoiseSource?)null;
        return new LocalizedText("analysis.state." + state switch
        {
            SoundState.Normal when source == NoiseSource.HardDisk => "normal.disk",
            SoundState.Normal when main?.Metrics.ContainsKey("range_db") == true => "normal.fans",
            SoundState.Normal => "normal",
            SoundState.SoundFound => soundOnly ? "found.soundOnly" : "found",
            SoundState.WorthWatching => source == NoiseSource.HardDisk ? "watch.disk" : main?.Kind == FindingKind.BroadbandChange ? "watch.louder" : "watch",
            SoundState.Unusual => main?.Kind == FindingKind.PeriodicImpulse ? "unusual.ticking" : "unusual",
            _ => "unclear",
        });
    }
}
