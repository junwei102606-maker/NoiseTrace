using System.Globalization;
using NoiseTrace.Analysis.Detection;
using NoiseTrace.Core;
using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Localization;
using NoiseTrace.Core.Signal;
using Stat = NoiseTrace.Statistics;

namespace NoiseTrace.Analysis.Diagnosis;

/// <summary>
/// Turns measurements into findings. Every source that is named follows from a rule with a measured reason, and the rules are
/// deliberately few:
/// <list type="bullet">
/// <item>A tone whose frequency follows a fan's speed belongs to that fan (order analysis).</item>
/// <item>A tone on the mains grid comes from mains-powered electronics or from the wiring.</item>
/// <item>A high sound that follows the power of a component at once points to the electronics supplying it. One that follows only
/// after a while follows the heat, and that means a fan.</item>
/// <item>A sound that comes and goes with the charger points to the charger, one that follows the activity of a disk to that disk.</item>
/// <item>A sound that stays the same while the hardware clearly changed does not depend on the load. That fits another device, but
/// also a pump, a disk or a fan at constant speed.</item>
/// </list>
/// The support of a source never exceeds the grade of the statistics, and drops when several readings moved together.
/// </summary>
internal sealed class FindingBuilder(DetectionResult detection, Associations associations, double seconds, double loudness, IReadOnlyList<ConditionComparison>? comparisons = null, bool hasReadings = true, bool restless = false)
{
    /// <summary>Above this, tones that follow power are read as electronics; below it fans and vibration are as likely.</summary>
    private const double ElectronicToneHz = 1000;
    private const double MaxCoincidence = 0.25;

    private readonly HashSet<string> _used = [];
    private static readonly SensorRole[] PowerRoles = [SensorRole.GpuPower, SensorRole.CpuPower, SensorRole.GpuLoad, SensorRole.CpuLoad];

    /// <summary>Usual spindle speeds of hard disks, kept by a quartz clock: 4200, 5400, 5900, 7200, 10000 and 15000 RPM.</summary>
    private static readonly double[] SpindleHz = [70, 90, 5900 / 60.0, 120, 10000 / 60.0, 250];
    /// <summary>With nothing else to go by the frequency has to fit exactly. Data sheets allow the drive 0.2 to 0.5 %.</summary>
    private const double SpindleMatch = 0.0015, KnownSpindleMatch = 0.005;

    // ------------------------------------------------------------------ tones

    public Finding Tone(ToneCandidate tone)
    {
        var track = tone.Track;
        var detail = tone.Detail;
        var hz = Hz(tone.Hz);
        var sources = new Sources();
        var evidence = new List<EvidenceItem>();
        var kind = tone.Family is { Members.Count: > 1 } ? FindingKind.HarmonicSeries
            : detail?.Stability == ToneStability.Drifting ? FindingKind.DriftingTone : FindingKind.SteadyTone;

        evidence.Add(Item("analysis.ev.frequency", track.MaxHz - track.MinHz > Math.Max(5, 0.01 * track.MedianHz)
            ? new LocalizedText("analysis.value.range", Hz(track.MinHz), Hz(track.MaxHz)) : LocalizedText.Literal(hz)));
        evidence.Add(Item("analysis.ev.prominence", new LocalizedText("analysis.value.db", F(tone.ClearProminenceDb))));
        var share = Math.Clamp(track.Duration * track.Coverage / Math.Max(1, seconds), 0, 1);
        evidence.Add(Item("analysis.ev.share", new LocalizedText("analysis.value.seconds", F0(track.Duration * track.Coverage), F0(seconds))));
        if (tone.Family is { } family)
            evidence.Add(Item("analysis.ev.overtones", LocalizedText.Literal(string.Join(", ", family.Members.Select(m => "×" + m.Number.ToString(CultureInfo.InvariantCulture))))));

        // 1. Does the pitch follow a fan?
        var order = tone.TrackIds.Select(detection.Orders.BestFor).Where(r => r is not null).OrderByDescending(r => r!.Outcome).FirstOrDefault();
        if (order is not null)
        {
            var sensor = detection.Orders.Fans.First(f => f.SensorId == order.SensorId);
            var source = FanSource(sensor.Role);
            var fan = Role(sensor.Role);
            switch (order.Outcome)
            {
                case RelationOutcome.Confirmed:
                    kind = FindingKind.FanOrder;
                    sources.Add(source, order.AlsoConfirmedFor.Count > 0 ? SupportLevel.Moderate : SupportLevel.Strong, new LocalizedText("analysis.reason.order", fan, order.NearestOrder, F0(sensor.MinRpm), F0(sensor.MaxRpm)));
                    if (order.AlsoConfirmedFor.Count > 0) sources.Against(source, new LocalizedText("analysis.against.fansInStep"));
                    foreach (var other in order.AlsoConfirmedFor)
                    {
                        var role = detection.Orders.Fans.First(f => f.SensorId == other).Role;
                        sources.Add(FanSource(role), SupportLevel.Moderate, new LocalizedText("analysis.reason.followsSpeed.same", Role(role)));
                        sources.Against(FanSource(role), new LocalizedText("analysis.against.fansInStep"));
                    }
                    evidence.Add(Item("analysis.ev.order", new LocalizedText("analysis.value.order", order.NearestOrder, fan), SupportLevel.Strong));
                    if (order.Kind == OrderKind.BladePass && sensor.BladeCount is { } blades)
                        evidence.Add(Item("analysis.ev.blades", LocalizedText.Literal(blades.ToString(CultureInfo.InvariantCulture))));
                    break;
                case RelationOutcome.FollowsSpeed:
                    kind = FindingKind.FanOrder;
                    // One change of speed is quickly matched by chance.
                    var seldom = order.Points < 20;
                    sources.Add(NoiseSource.UnspecifiedFan, seldom ? SupportLevel.Weak : SupportLevel.Moderate, new LocalizedText("analysis.reason.followsSpeed", fan));
                    if (seldom) sources.Against(NoiseSource.UnspecifiedFan, new LocalizedText("analysis.against.fewRepeats"));
                    break;
                // Many orders of several fans cover the low frequencies densely; a likely coincidence is not worth mentioning.
                // Fans are not clocked: a tone as steady as a quartz clock is not one of them, whatever the numbers say.
                // An unknown number of blades and its multiples fit nearly anything, so only the basic orders count, and only for
                // a tone that can be heard.
                case RelationOutcome.ConsistentUnconfirmed when order.CoincidenceProbability < MaxCoincidence && detail?.FrequencyLocked != true && !tone.IsFaint && order.NearestOrder <= 13:
                    sources.Add(source, SupportLevel.Weak, new LocalizedText("analysis.reason.orderSnapshot", fan, order.NearestOrder));
                    sources.Against(source, new LocalizedText("analysis.against.snapshot"));
                    break;
            }
        }

        // 2. Is it on the mains grid?
        var mains = detection.Mains;
        if (kind != FindingKind.FanOrder && mains.Evidence != MainsEvidence.None && mains.Contains(track))
        {
            var grid = mains.GridHz ?? 50;
            var sure = mains.Evidence == MainsEvidence.Family && !mains.Ambiguous && !mains.FitsHardDisk;
            kind = FindingKind.MainsHum;
            sources.Add(NoiseSource.MainsHum, sure ? SupportLevel.Moderate : SupportLevel.Weak, new LocalizedText("analysis.reason.mains", grid));
            // Transformers and chokes hum on the even multiples, but the one in the lamp does so as well as the one in the PC.
            if (mains.EvenMultiplesOnly) sources.Add(NoiseSource.PowerSupplyElectronics, SupportLevel.Weak, new LocalizedText("analysis.reason.mainsEven", 2 * grid));
            else sources.Add(NoiseSource.CaptureArtifact, SupportLevel.Weak, new LocalizedText("analysis.reason.mainsOdd"));
            if (mains.FitsHardDisk && hasReadings && associations.SpinningDisk != false) AddSpindle(120);
        }

        // The spindle of a hard disk is clocked, too, and runs at one of a few speeds.
        if (kind is not (FindingKind.FanOrder or FindingKind.MainsHum) && associations.SpinningDisk != false && detail?.FrequencyLocked == true)
        {
            var lowest = tone.Family is null ? tone.Hz : detection.ToneTracks.Where(t => tone.TrackIds.Contains(t.Id)).Min(t => t.MedianHz);
            var spindle = associations.SpindleHz.Concat(SpindleHz).FirstOrDefault(s => Math.Abs(lowest / s - 1) < (DiskHeard || associations.SpindleHz.Contains(s) ? KnownSpindleMatch : SpindleMatch));
            if (spindle > 0) AddSpindle(spindle);
        }
        void AddSpindle(double hz)
        {
            var rpm = F0(hz * 60);
            if (associations.SpindleHz.Any(s => Math.Abs(s / hz - 1) < KnownSpindleMatch))
            {
                // Where the mains have 60 Hz, everything that hums does so at the pitch of a disk with 7200 turns.
                var mainsAsWell = Math.Abs(hz / 120 - 1) < 0.01 && !(detection.Mains is { Evidence: not MainsEvidence.None, GridHz: 50 });
                sources.Add(NoiseSource.HardDisk, mainsAsWell && !DiskHeard ? SupportLevel.Weak : SupportLevel.Moderate, new LocalizedText("analysis.reason.spindleKnown", rpm));
                if (mainsAsWell) sources.Against(NoiseSource.HardDisk, new LocalizedText("analysis.against.mains60"));
            }
            else sources.Add(NoiseSource.HardDisk, DiskHeard ? SupportLevel.Moderate : SupportLevel.Weak, new LocalizedText("analysis.reason.spindle", rpm));
            if (DiskHeard) sources.Add(NoiseSource.HardDisk, SupportLevel.Moderate, new LocalizedText("analysis.reason.diskHeard"));
            if (associations.SpinningDisk is null) sources.Against(NoiseSource.HardDisk, new LocalizedText("analysis.against.noDisk"));
        }

        // 3. Does the level follow a reading?
        var feature = tone.FeatureId;
        if (kind != FindingKind.FanOrder) AddAssociations(feature, tone.Hz, sources, evidence, allowFans: false, isMains: kind == FindingKind.MainsHum, wanders: detail?.Stability == ToneStability.Drifting && track.MaxHz / Math.Max(1, track.MinHz) >= 1.03, faint: tone.IsFaint);

        // 4. Is it switched at the frame rate of the game?
        if (tone.Hz >= ElectronicToneHz && detection.Repetitions.FrameRates.FirstOrDefault(r => r.Outcome is RelationOutcome.Confirmed or RelationOutcome.ConsistentUnconfirmed) is { } frames)
        {
            sources.Add(NoiseSource.GpuElectronics, frames.Outcome == RelationOutcome.Confirmed ? SupportLevel.Moderate : SupportLevel.Weak, new LocalizedText("analysis.reason.frameRate", F0(frames.MedianFps)));
            evidence.Add(Item("analysis.ev.frameRate", new LocalizedText("analysis.value.fps", F0(frames.MedianFps))));
        }

        // 5. Does it differ between the situations of a guided test?
        var change = ChangeBetweenSituations(tone.Hz);
        if (change is { } c) evidence.Add(Item("analysis.ev.situations", new LocalizedText("analysis.value.louderIn", F(c.Db), c.Louder, c.Quieter)));

        // A pitch that wanders smoothly belongs to something that turns. Whether that is in the PC is another question: a hint at
        // one of its fans is only fair while there are fans without a reading.
        var turns = sources.IsEmpty && tone.Hz < 1500 && detail?.Stability == ToneStability.Drifting && track.MaxHz / Math.Max(1, track.MinHz) >= 1.03
            && track.Duration * track.Coverage >= Math.Max(15, 0.2 * seconds) && tone.ClearProminenceDb >= 3;
        if (turns && hasReadings && detection.Orders.Fans.Count == 0)
        {
            sources.Add(NoiseSource.UnspecifiedFan, SupportLevel.Weak, new LocalizedText("analysis.reason.movingPitch"));
            sources.Against(NoiseSource.UnspecifiedFan, new LocalizedText("analysis.against.fanNotMeasured"));
        }

        // 6. Did it stay the same although the PC did not?
        var unrelated = UnrelatedPower(feature);
        if (sources.IsEmpty && unrelated.Count > 0 && change is null)
        {
            sources.Add(NoiseSource.EnvironmentOrExternal, SupportLevel.Weak, new LocalizedText("analysis.reason.unrelated", Role(unrelated[0])));
            sources.Against(NoiseSource.EnvironmentOrExternal, new LocalizedText("analysis.against.constantSpeed"));
        }

        var best = sources.Best;
        var interpretation = best is null && change is { } d ? new LocalizedText("analysis.tone.changes", F(d.Db), d.Louder, d.Quieter)
            : best is null && turns ? new LocalizedText(hasReadings ? "analysis.tone.turns" : "analysis.tone.turnsSoundOnly")
            : best is null ? new LocalizedText((hasReadings ? "analysis.tone.unexplained." : "analysis.tone.soundOnly.") + (tone.Hz >= ElectronicToneHz ? "high" : "low"))
            : Equals(sources.ToList()) is { Count: > 1 } equal ? new LocalizedText("analysis.interpret.ambiguous", Either(equal))
            : Interpret(best.Value.Source, best.Value.Support);
        var summary = kind switch
        {
            _ when tone.IsFaint => new LocalizedText("analysis.tone.faint", hz),
            _ when kind is FindingKind.FanOrder or FindingKind.DriftingTone || detail?.Stability == ToneStability.Drifting && track.MaxHz / Math.Max(1, track.MinHz) >= 1.03 => new LocalizedText("analysis.tone.moving", Hz(track.MinHz), Hz(track.MaxHz), F0(tone.ClearProminenceDb)),
            _ when share < 0.7 => new LocalizedText("analysis.tone.intermittent", hz, F0(track.Duration * track.Coverage), F0(seconds)),
            _ => new LocalizedText("analysis.tone.sustained", hz, F0(tone.ClearProminenceDb)),
        };
        DropLonelyShare(sources);
        var support = sources.Level;
        // Electronics that sing with the load are heard sooner than their prominence says: the ear follows a sound that comes and goes. The same holds for hum, once a
        // reading has shown that it belongs to the power supply or the charger; hum alone may come from anywhere.
        var sings = !tone.IsFaint && support >= SupportLevel.Moderate && kind != FindingKind.FanOrder
            && (kind != FindingKind.MainsHum || sources.HasAnyFrom(SupportLevel.Moderate, NoiseSource.PowerSupplyElectronics, NoiseSource.ChargerOrAdapter));
        var state = Normality.OfTone(tone.Hz, tone.ClearProminenceDb, IsNoticeable(tone) || sings);
        return new Finding
        {
            Id = feature, Kind = kind, State = state,
            // How much it catches the ear, which decides what the report speaks of first. Whether it is unusual is another question.
            Severity = tone.IsFaint || (support < SupportLevel.Moderate || kind == FindingKind.FanOrder) && !IsNoticeable(tone) && !sings ? FindingSeverity.Info : detail?.Prominent == true || sings ? FindingSeverity.Attention : FindingSeverity.Notice,
            Title = new LocalizedText("analysis.tone.title." + Pitch.NameOf(tone.Hz), hz), Summary = summary, Interpretation = interpretation,
            FrequencyHz = track.MedianHz, StartTime = track.StartTime, DurationSeconds = track.Duration,
            Evidence = evidence, PossibleSources = sources.ToList(),
            Confidence = Confidence(support, track.Duration * track.Coverage >= 20),
            NotExcluded = NotExcluded(sources, tone.Hz), NextSteps = NextSteps(best?.Source, tone.Hz), ToneTrackIds = tone.TrackIds,
            Limitations = kind == FindingKind.FanOrder ? [] : [new LocalizedText("analysis.limit.toneLevel")],
            Metrics = new Dictionary<string, double>
            {
                ["frequency_hz"] = track.MedianHz, ["level_dbfs"] = track.MedianLevelDb, ["tone_to_noise_db"] = track.MedianProminenceDb,
                ["share_of_time"] = share, ["order"] = order?.Order ?? double.NaN, ["heard_db"] = tone.HeardDb,
            },
        };
    }

    /// <summary>
    /// Whether somebody who just listens would remark on the tone. One that is there for a moment only, or that is much softer to
    /// the ear than everything else, has to stand out clearly; soft tones of this kind can be found in any PC.
    /// </summary>
    private bool IsNoticeable(ToneCandidate tone)
    {
        // A whine that is switched with every load leaves a track of its own each time, all of them at about the same pitch.
        var audible = Math.Max(tone.TrackIds.Max(id => detection.ToneTracks.First(t => t.Id == id) is var t ? t.Duration * t.Coverage : 0),
            tone.Hz < 2 * ElectronicToneHz ? 0 : detection.ToneTracks.Where(t => Math.Abs(t.MedianHz / tone.Hz - 1) < 0.04 && t.MedianProminenceDb >= 3).Sum(t => t.Duration * t.Coverage));
        if (audible < Math.Min(3, 0.3 * seconds) || audible < 0.03 * seconds) return false;
        var brief = audible < 20 && audible < 0.1 * seconds;
        if (tone.ClearProminenceDb < (brief || tone.HeardDb < loudness - 15 ? 4 : 1)) return false;
        // A tone that makes up a good part of what is heard counts in any case.
        return tone.HeardDb >= loudness - 6 || ToneCandidate.StandsOut(tone.Hz, tone.ClearProminenceDb);
    }

    /// <summary>The clearest change of a tone between two situations: how much louder it is in which of them.</summary>
    private (double Db, LocalizedText Louder, LocalizedText Quieter)? ChangeBetweenSituations(double hz)
    {
        var (comparison, tone) = (comparisons ?? []).Where(c => c.ConsistentAcrossRepeats != false)
            .SelectMany(c => c.Tones.Where(t => Math.Abs(t.FrequencyHz / hz - 1) < 0.015 && float.IsFinite(t.DeltaDb)).Select(t => (c, t)))
            .OrderByDescending(p => Math.Abs(p.t.DeltaDb)).FirstOrDefault();
        if (tone is null || Math.Abs(tone.DeltaDb) < ConditionComparer.NotableDb) return null;
        return tone.DeltaDb > 0 ? (tone.DeltaDb, comparison.LabelB, comparison.LabelA) : (-tone.DeltaDb, comparison.LabelA, comparison.LabelB);
    }

    /// <summary>
    /// The sources that explain a finding equally well because their readings moved together. Naming only one of them would
    /// claim more than was measured. A single entry when there is one clear answer.
    /// </summary>
    public static IReadOnlyList<NoiseSource> Equals(IReadOnlyList<SourceHypothesis> sources)
    {
        if (sources.Count == 0 || sources[0].Support < SupportLevel.Moderate) return [];
        static bool Shared(SourceHypothesis s) => s.Against.Any(a => a.Key is "analysis.against.group" or "analysis.against.fansInStep");
        return Shared(sources[0]) ? [.. sources.Where(s => s.Support == sources[0].Support && Shared(s)).Select(s => s.Source)] : [sources[0].Source];
    }

    /// <summary>"A or B".</summary>
    public static LocalizedText Either(IReadOnlyList<NoiseSource> sources) =>
        sources.Count > 2 ? new LocalizedText("analysis.value.or3", Terms.Text(sources[0]), Terms.Text(sources[1]), Terms.Text(sources[2])) : new LocalizedText("analysis.value.or", Terms.Text(sources[0]), Terms.Text(sources[1]));

    private static LocalizedText Interpret(NoiseSource source, SupportLevel support) =>
        support >= SupportLevel.Moderate || source == NoiseSource.EnvironmentOrExternal ? new LocalizedText("analysis.interpret." + source) : new LocalizedText("analysis.interpret.weak", Terms.Text(source));

    /// <summary>
    /// Several tones that point to the same source are one noise to the user: the loudest one stays and names the others.
    /// Tones without a named source are never merged.
    /// </summary>
    public static IReadOnlyList<Finding> MergeSameSource(IReadOnlyList<Finding> tones)
    {
        var result = new List<Finding>();
        var also = new List<List<string>>();
        foreach (var tone in tones)
        {
            var source = tone.PossibleSources.Count > 0 ? tone.PossibleSources[0] : null;
            var at = source is null || source.Source is NoiseSource.EnvironmentOrExternal or NoiseSource.MainsHum ? -1
                : result.FindIndex(r => r.PossibleSources.Count > 0 && r.PossibleSources[0].Source == source.Source);
            if (at < 0) { result.Add(tone); also.Add([]); continue; }
            also[at].Add(Hz(tone.FrequencyHz ?? double.NaN));
            result[at] = result[at] with { ToneTrackIds = [.. result[at].ToneTrackIds, .. tone.ToneTrackIds] };
        }
        for (var i = 0; i < result.Count; i++)
            if (also[i].Count > 0) result[i] = result[i] with { Evidence = [.. result[i].Evidence, Item("analysis.ev.alsoAt", LocalizedText.Literal(string.Join(", ", also[i].Distinct().Take(4))))] };
        return result;
    }

    // ------------------------------------------------------------------ overall noise

    /// <summary>The overall level follows a fan or a load, independent of single tones. Null when nothing was shown.</summary>
    public Finding? OverallNoise()
    {
        var sources = new Sources();
        var evidence = new List<EvidenceItem>();
        var fans = detection.Orders.Fans.Where(f => f.FanLaw is { FollowsFanLaw: true }).ToList();
        foreach (var fan in fans)
        {
            // All fans get faster with the heat, so a level that rises once along with several of them singles out none.
            var pair = associations.PairsOf("level").FirstOrDefault(p => p.SensorId == fan.SensorId);
            var once = seconds < Stat.FamilyAnalysis.MinCorrelationSamples || (pair?.Events?.TransitionsSeen ?? 0) < 2 && !(pair?.Level >= Stat.EvidenceLevel.Weak);
            sources.Add(FanSource(fan.Role), once ? SupportLevel.Weak : SupportLevel.Moderate, new LocalizedText("analysis.reason.fanLaw", Role(fan.Role), F0(fan.MinRpm), F0(fan.MaxRpm)));
            if (once) sources.Against(FanSource(fan.Role), new LocalizedText("analysis.against.fewRepeats"));
            else if (fans.Count > 1 && !(pair?.Level >= Stat.EvidenceLevel.Moderate)) sources.Against(FanSource(fan.Role), new LocalizedText("analysis.against.fansInStep"));
            evidence.Add(Item("analysis.ev.fanLaw", new LocalizedText("analysis.value.dbPerDecade", F0(fan.FanLaw!.SlopeDbPerDecade)), SupportLevel.Moderate));
        }
        // One fan alone whose turns can be heard in the sound settles which of them it is.
        if (detection.Repetitions.Shafts.Where(s => s.Follows).ToList() is [var shaft] && associations.Sensor(shaft.SensorId) is var turning)
            sources.Add(FanSource(turning.Role), SupportLevel.Strong, new LocalizedText("analysis.reason.shaft", Role(turning.Role)));
        AddAssociations("level", null, sources, evidence, allowFans: true);
        // Voices, music and the sound of the game itself swell and fade within a second. They come with the load as well, so next to
        // them the level alone says little about a fan or a coil.
        if (restless)
        {
            foreach (var part in (NoiseSource[])[NoiseSource.UnspecifiedFan, NoiseSource.GpuFan, NoiseSource.CpuFan, NoiseSource.CaseFan, NoiseSource.Pump, NoiseSource.GpuElectronics, NoiseSource.CpuPowerDelivery, NoiseSource.PowerSupplyElectronics])
            {
                sources.Limit(part, SupportLevel.Weak);
                sources.Against(part, new LocalizedText("analysis.against.restless"));
            }
        }
        // Follows a reading, but nothing known behaves like that. Better said than passed off as a sound from the room.
        var open = sources.IsEmpty;
        if (open && !evidence.Any(e => e.Support >= SupportLevel.Moderate)) return null;
        DropLonelyShare(sources);
        // "Some fan speeds up with the load" is only needed when no measured fan explains the noise.
        if (sources.HasAny(NoiseSource.GpuFan, NoiseSource.CpuFan, NoiseSource.CaseFan, NoiseSource.Pump)) sources.Remove(NoiseSource.UnspecifiedFan);
        else sources.Against(NoiseSource.UnspecifiedFan, new LocalizedText("analysis.against.fanNotMeasured"));
        var best = sources.Best;
        var state = Normality.OfLevel(best is { Support: >= SupportLevel.Moderate } known ? known.Source : null, RangeOf("level"), DiskDb);
        var changes = detection.BroadbandChanges;
        if (changes.Count > 0) evidence.Add(Item("analysis.ev.levelChanges", new LocalizedText("analysis.value.changes", changes.Count, F0(changes.Max(c => Math.Abs(c.OverallDeltaDb))))));
        return new Finding
        {
            // Noise that swells by 6 dB is what a listener notices, more than a tone that just stands out of it. A little more rush under load is no news.
            Id = "level", Kind = FindingKind.BroadbandChange, State = state,
            Severity = RangeOf("level") is >= 6 && (open || sources.Level >= SupportLevel.Moderate) ? FindingSeverity.Attention : RangeOf("level") is < 5 && !sources.HasAnyFrom(SupportLevel.Moderate, NoiseSource.HardDisk, NoiseSource.GpuElectronics, NoiseSource.CpuPowerDelivery, NoiseSource.PowerSupplyElectronics, NoiseSource.ChargerOrAdapter) ? FindingSeverity.Info : FindingSeverity.Notice,
            Title = new LocalizedText("analysis.level.title"), Summary = new LocalizedText("analysis.level.summary"),
            Interpretation = best is not { } b ? new LocalizedText("analysis.level.unexplained") : Equals(sources.ToList()) is { Count: > 1 } equal ? new LocalizedText("analysis.interpret.ambiguous", Either(equal)) : Interpret(b.Source, b.Support),
            Evidence = evidence, PossibleSources = sources.ToList(), Confidence = Confidence(sources.Level, !open),
            NotExcluded = NotExcluded(sources, null), NextSteps = NextSteps(best?.Source, null),
            Metrics = new Dictionary<string, double> { ["range_db"] = RangeOf("level") },
        };
    }

    // ------------------------------------------------------------------ clicks

    public IEnumerable<Finding> Repetitions()
    {
        static RepetitionMatch? FanMatch(RepetitionTrain t) =>
            t.Matches.Where(m => m.Reference == RepetitionReference.ShaftRate && m.Outcome >= RelationOutcome.ConsistentUnconfirmed).OrderByDescending(m => m.Outcome).FirstOrDefault();

        // One fan ticking at changing speeds is one noise, however many stretches it was heard in.
        var noises = detection.Repetitions.PeriodicImpulses.GroupBy(t => FanMatch(t)?.SensorId ?? $"{t.RateHz:0.0}").Select(g => g.OrderByDescending(t => t.Strength).ToList());
        foreach (var trains in noises.OrderByDescending(g => g[0].Strength).Take(2))
        {
            var train = trains[0];
            var sources = new Sources();
            var match = trains.Select(FanMatch).Where(m => m is not null).OrderByDescending(m => m!.Outcome).FirstOrDefault();
            if (match?.SensorId is { } id && detection.Orders.Fans.FirstOrDefault(f => f.SensorId == id) is { } fan)
            {
                var sure = match.Outcome == RelationOutcome.Confirmed;
                sources.Add(FanSource(fan.Role), sure ? SupportLevel.Strong : SupportLevel.Weak, new LocalizedText(sure ? "analysis.reason.tickFollows" : "analysis.reason.tickSnapshot", Role(fan.Role)));
                sources.Add(NoiseSource.MechanicalContactOrResonance, sure ? SupportLevel.Moderate : SupportLevel.Weak, new LocalizedText("analysis.reason.contact"));
                if (!sure) sources.Against(FanSource(fan.Role), new LocalizedText("analysis.against.snapshot"));
            }
            var evidence = new List<EvidenceItem>
            {
                Item("analysis.ev.rate", trains.Count > 1
                    ? new LocalizedText("analysis.value.perSecondRange", F(trains.Min(t => t.MinRateHz)), F(trains.Max(t => t.MaxRateHz))) : new LocalizedText("analysis.value.perSecond", F(train.RateHz))),
                Item("analysis.ev.regularity", new LocalizedText(train.Regularity >= 0.85 ? "analysis.value.veryRegular" : "analysis.value.regular")),
            };
            if (double.IsFinite(train.PeakToTroughDb)) evidence.Add(Item("analysis.ev.clickHeight", new LocalizedText("analysis.value.db", F0(train.PeakToTroughDb))));
            var best = sources.Best;
            yield return new Finding
            {
                Id = $"repeat:{train.RateHz:0.0}", Kind = FindingKind.PeriodicImpulse, State = Normality.OfTicking(train.Regularity, sources.Level >= SupportLevel.Moderate), Severity = FindingSeverity.Attention,
                Title = new LocalizedText("analysis.repeat.title", F(train.RateHz)), Summary = new LocalizedText("analysis.repeat.summary", F(train.RateHz)),
                Interpretation = new LocalizedText(best is null ? "analysis.repeat.unexplained" : "analysis.repeat.fan"),
                StartTime = train.StartTime, DurationSeconds = train.EndTime - train.StartTime, Evidence = evidence, PossibleSources = sources.ToList(),
                Confidence = Confidence(sources.Level, train.Regularity >= 0.85),
                NotExcluded = [new LocalizedText("analysis.notExcluded.disk"), new LocalizedText("analysis.notExcluded.unmeasuredFan")],
                NextSteps = [new LocalizedText("analysis.next.cables"), new LocalizedText("analysis.next.listenClose")],
                Metrics = new Dictionary<string, double> { ["rate_hz"] = train.RateHz, ["strength"] = train.Strength, ["regularity"] = train.Regularity },
            };
        }
        // A fan that changes its speed all the time leaves no steady rhythm to find, but its own turns can be looked for.
        var ticking = detection.Repetitions.Shafts.Where(s => s.Ticks && !noises.Any(g => FanMatch(g[0])?.SensorId == s.SensorId)).ToList();
        if (ticking.Count > 0)
        {
            var sources = new Sources();
            foreach (var s in ticking)
            {
                var role = associations.Sensor(s.SensorId).Role;
                sources.Add(FanSource(role), ticking.Count == 1 ? SupportLevel.Strong : SupportLevel.Moderate, new LocalizedText("analysis.reason.shaft", Role(role)));
                if (ticking.Count > 1) sources.Against(FanSource(role), new LocalizedText("analysis.against.fansInStep"));
            }
            sources.Add(NoiseSource.MechanicalContactOrResonance, ticking.Count == 1 ? SupportLevel.Moderate : SupportLevel.Weak, new LocalizedText("analysis.reason.contact"));
            yield return new Finding
            {
                Id = "turns", Kind = FindingKind.PeriodicImpulse, State = SoundState.Unusual, Severity = FindingSeverity.Attention,
                Title = new LocalizedText("analysis.repeat.title", F(ticking[0].MedianHz)), Summary = new LocalizedText("analysis.repeat.turns"), Interpretation = new LocalizedText("analysis.repeat.fan"),
                Evidence = [Item("analysis.ev.rate", new LocalizedText("analysis.value.perSecond", F(ticking[0].MedianHz)))], PossibleSources = sources.ToList(),
                Confidence = Confidence(sources.Level, true), NotExcluded = [new LocalizedText("analysis.notExcluded.unmeasuredFan")],
                NextSteps = [new LocalizedText("analysis.next.cables"), new LocalizedText("analysis.next.listenClose")],
                Metrics = new Dictionary<string, double> { ["rate_hz"] = ticking[0].MedianHz, ["strength"] = ticking[0].Depth },
            };
        }
        // Single knocks at even intervals, with pauses or a clock too poor for the search above.
        if (detection.Bursts.Rhythm is { } rhythm && !detection.Repetitions.PeriodicImpulses.Any(t => Math.Abs(t.RateHz / rhythm.RateHz - 1) < 0.05))
        {
            var (sources, evidence) = Clicks;
            var disk = sources.SupportOf(NoiseSource.HardDisk) >= SupportLevel.Moderate;
            // One tick per second, exactly: there is a clock in the room.
            var clock = !disk && Math.Abs(rhythm.RateHz - 1) < 0.005;
            yield return new Finding
            {
                Id = $"rhythm:{rhythm.RateHz:0.0}", Kind = FindingKind.PeriodicImpulse, State = disk ? SoundState.Unusual : clock ? SoundState.SoundFound : SoundState.WorthWatching,
                Severity = clock ? FindingSeverity.Info : FindingSeverity.Attention,
                Title = new LocalizedText("analysis.repeat.title", F(rhythm.RateHz)), Summary = new LocalizedText("analysis.repeat.rhythm", rhythm.PeriodSeconds.ToString("0.00", CultureInfo.InvariantCulture)),
                Interpretation = new LocalizedText(disk ? "analysis.repeat.disk" : clock ? "analysis.repeat.clock" : "analysis.repeat.unexplained"),
                Evidence = [Item("analysis.ev.rate", new LocalizedText("analysis.value.perSecond", F(rhythm.RateHz))), Item("analysis.ev.clickHeight", new LocalizedText("analysis.value.db", F0(detection.Bursts.RhythmExcessDb))), .. evidence],
                PossibleSources = clock ? [new SourceHypothesis { Source = NoiseSource.EnvironmentOrExternal, Support = SupportLevel.Weak, Reasons = [new LocalizedText("analysis.repeat.clock")] }] : sources.ToList(),
                Confidence = Confidence(sources.Level, rhythm.Share >= 0.8), NotExcluded = disk ? [] : [new LocalizedText("analysis.notExcluded.disk"), new LocalizedText("analysis.notExcluded.unmeasuredFan")],
                NextSteps = disk ? [new LocalizedText("analysis.next.backup"), .. NextSteps(NoiseSource.HardDisk, null)] : [new LocalizedText("analysis.next.pcOff"), new LocalizedText("analysis.next.listenClose")],
                Metrics = new Dictionary<string, double> { ["rate_hz"] = rhythm.RateHz, ["strength"] = rhythm.Share },
            };
        }
        // Many small clicks run together into a rattle, in which no single one can be counted.
        if (Clicks.Sources.Best is { Support: >= SupportLevel.Moderate } rattle && detection.Bursts is not { Assessed: true, IsolatedCount: >= 3 })
        {
            var text = rattle.Source == NoiseSource.HardDisk ? "analysis.rattle." : "analysis.crackle.";
            yield return new Finding
            {
                Id = "clicks", Kind = FindingKind.Burst, State = Normality.OfClicks(rattle.Source, rattle.Support, DiskDb), Severity = FindingSeverity.Attention,
                Title = new LocalizedText(text + "title"), Summary = new LocalizedText(text + "summary"), Interpretation = Interpret(rattle.Source, rattle.Support),
                Evidence = Clicks.Evidence, PossibleSources = Clicks.Sources.ToList(), Confidence = Confidence(rattle.Support, true),
                NotExcluded = [new LocalizedText("analysis.notExcluded.external")], NextSteps = NextSteps(rattle.Source, null),
            };
        }
        if (detection.Bursts is { Assessed: true, IsolatedCount: >= 3 } bursts)
        {
            var sources = Clicks.Sources;
            List<EvidenceItem> evidence = [Item("analysis.ev.burstHeight", new LocalizedText("analysis.value.db", F0(bursts.MedianExcessDb))), .. Clicks.Evidence];
            if (sources.Best is { } disk)
            {
                yield return new Finding
                {
                    Id = "bursts", Kind = FindingKind.Burst, State = Normality.OfClicks(disk.Source, disk.Support, DiskDb), Severity = disk.Support >= SupportLevel.Moderate ? FindingSeverity.Attention : FindingSeverity.Info,
                    Title = new LocalizedText("analysis.burst.title", bursts.IsolatedCount), Summary = new LocalizedText("analysis.burst.summary", bursts.IsolatedCount, F0(seconds)),
                    Interpretation = Interpret(disk.Source, disk.Support), Evidence = evidence, PossibleSources = sources.ToList(), Confidence = Confidence(disk.Support, true),
                    NotExcluded = [new LocalizedText("analysis.notExcluded.external")], NextSteps = NextSteps(disk.Source, null),
                    Metrics = new Dictionary<string, double> { ["count"] = bursts.IsolatedCount, ["per_minute"] = bursts.IsolatedPerMinute },
                };
                yield break;
            }
            yield return new Finding
            {
                Id = "bursts", Kind = FindingKind.Burst, State = SoundState.SoundFound, Severity = FindingSeverity.Info,
                Title = new LocalizedText("analysis.burst.title", bursts.IsolatedCount), Summary = new LocalizedText("analysis.burst.summary", bursts.IsolatedCount, F0(seconds)),
                Interpretation = new LocalizedText("analysis.burst.meaning"),
                Evidence = evidence,
                PossibleSources = [new SourceHypothesis { Source = NoiseSource.EnvironmentOrExternal, Support = SupportLevel.Weak, Reasons = [new LocalizedText("analysis.reason.irregular")] }],
                Confidence = ConfidenceLevel.Low, NotExcluded = [new LocalizedText("analysis.notExcluded.disk")], NextSteps = [new LocalizedText("analysis.next.quietRoom")],
                Metrics = new Dictionary<string, double> { ["count"] = bursts.IsolatedCount, ["per_minute"] = bursts.IsolatedPerMinute },
            };
        }
    }

    /// <summary>
    /// Laptops work faster on mains power, so the charger and the load often come and go together. When the load could not be offered as the other
    /// explanation, naming the charger alone would hide that the recording cannot tell.
    /// </summary>
    private static void DropLonelyShare(Sources sources)
    {
        var list = sources.ToList();
        if (list.Any(s => s.Source == NoiseSource.ChargerOrAdapter && s.Against.Any(a => a.Key == "analysis.against.group")) && !list.Any(s => s.Source != NoiseSource.ChargerOrAdapter && s.Support >= SupportLevel.Moderate))
            sources.Limit(NoiseSource.ChargerOrAdapter, SupportLevel.Weak);
    }

    /// <summary>How much louder the PC is while the disk works, dB.</summary>
    private double DiskDb => associations.PairsOf("level").Where(p => associations.Sensor(p.SensorId).Role == SensorRole.DiskActivity)
        // Without clear switching the correlation has to do: the two states lie well inside the range of the level.
        .Select(p => p.Events is { Count: > 0 } e ? e.NetDelta : 0.7 * p.FeatureRange * Math.Abs(p.Correlation?.PeakSpearman ?? 0)).DefaultIfEmpty(0).Max();

    /// <summary>What the clicking and rattling follows. Without any audible clicks there is nothing that could follow.</summary>
    private (Sources Sources, List<EvidenceItem> Evidence) Clicks => _clicks ??= detection.Crackle.PerSecond >= 0.5 || detection.Bursts.TotalCount >= 3 ? CheckedAtRest(Follow("clicks", allowFans: false)) : (new Sources(), []);

    /// <summary>
    /// Whether the clicks stop when the disk rests is the strongest evidence there is, for and against it. The statistics above look at levels; here every single
    /// click is counted. A heating pipe that ticks at its own times fails this, however well its louder minutes happen to fit.
    /// </summary>
    private (Sources, List<EvidenceItem>) CheckedAtRest((Sources Sources, List<EvidenceItem> Evidence) clicks)
    {
        if (!clicks.Sources.Has(NoiseSource.HardDisk) || detection.Bursts is not { Assessed: true, IsolatedCount: >= 8 } bursts) return clicks;
        var times = bursts.Events.Where(e => !e.Periodic).Select(e => e.Time).ToArray();
        var (busy, resting) = associations.ClicksPerMinute(times);
        if (!double.IsFinite(busy) || !double.IsFinite(resting) || resting < 0.4 * busy) return clicks;
        clicks.Sources.Limit(NoiseSource.HardDisk, SupportLevel.Weak);
        clicks.Sources.Against(NoiseSource.HardDisk, new LocalizedText("analysis.against.alsoAtRest", F0(resting), F0(busy)));
        return clicks;
    }
    private (Sources, List<EvidenceItem>)? _clicks;

    /// <summary>The clicking or the noise as a whole follows the activity of a disk.</summary>
    private bool DiskHeard => _diskHeard ??= Clicks.Sources.SupportOf(NoiseSource.HardDisk) >= SupportLevel.Moderate || Follow("level", allowFans: true).Sources.SupportOf(NoiseSource.HardDisk) >= SupportLevel.Moderate;
    private bool? _diskHeard;

    private (Sources Sources, List<EvidenceItem> Evidence) Follow(string featureId, bool allowFans)
    {
        var sources = new Sources();
        var evidence = new List<EvidenceItem>();
        AddAssociations(featureId, null, sources, evidence, allowFans);
        return (sources, evidence);
    }

    // ------------------------------------------------------------------ shared rules

    private void AddAssociations(string featureId, double? hz, Sources sources, List<EvidenceItem> evidence, bool allowFans, bool isMains = false, bool wanders = false, bool faint = false)
    {
        var related = new List<(LocalizedText Name, SupportLevel Support)>();
        foreach (var pair in associations.PairsOf(featureId))
        {
            var sensor = associations.Sensor(pair.SensorId);
            var grouped = pair.GroupSensorIds.Count > 0;
            // Noise or clicking that moves by less than 3 dB is statistically visible but not worth a finding. The heads of a disk are the
            // exception: their short knocks are plainly heard and hardly raise the level, which is an average over time.
            var seeks = sensor.Role == SensorRole.DiskActivity && !grouped && pair.Level >= Stat.EvidenceLevel.Moderate;
            if (featureId is "level" or "clicks" && !(Math.Abs(pair.Events?.NetDelta ?? 0) >= (seeks ? 1.2 : ConditionComparer.NotableDb) || pair.Events is not { Count: > 0 } && pair.FeatureRange >= 2 * ConditionComparer.NotableDb)) continue;
            var level = grouped ? associations.GroupsOf(featureId).FirstOrDefault(g => g.SensorIds.Contains(pair.SensorId))?.Level ?? Stat.EvidenceLevel.Inconclusive : pair.Level;
            if (level < Stat.EvidenceLevel.Weak) continue;
            var support = (SupportLevel)(int)level;
            if (grouped && support > SupportLevel.Moderate) support = SupportLevel.Moderate;
            var name = Role(sensor.Role);
            var e = pair.Events;
            var reason = pair.Basis switch
            {
                Stat.EvidenceBasis.Profile when pair.Profile is { } profile => new LocalizedText("analysis.reason.loudestAt", name, F0(profile.PeakSensorValue), sensor.Unit),
                Stat.EvidenceBasis.Events or Stat.EvidenceBasis.GuidedTest when e is { Count: > 0 } =>
                    new LocalizedText(sensor.Role == SensorRole.AcOnline ? "analysis.reason.charger" : e.NetDelta >= 0 ? "analysis.reason.louder" : "analysis.reason.quieter",
                        name, F(Math.Abs(e.NetDelta)), e.Consistent, e.Count),
                _ => new LocalizedText((pair.Correlation?.PeakSpearman ?? 0) >= 0 ? "analysis.reason.together" : "analysis.reason.opposite", name),
            };
            related.Add((name, support));
            var (source, timing) = SourceFor(featureId, hz, sensor, pair.Basis == Stat.EvidenceBasis.Profile, isMains, wanders, allowFans);
            if (source is null) continue;
            var atOnce = associations.ResponseTo(featureId, sensor.Id) == Response.AtOnce;
            var rises = pair.Basis is Stat.EvidenceBasis.Events or Stat.EvidenceBasis.GuidedTest && e is { Count: > 0 } ? e.NetDelta >= 0 : (pair.Correlation?.PeakSpearman ?? 0) >= 0;
            if (!rises && pair.Basis != Stat.EvidenceBasis.Profile)
            {
                // A disk, a charger or a fan does not get louder by doing less. Electronics can: some coils sing while the part rests.
                // The change has to be large and immediate, though.
                if (source is not (NoiseSource.GpuElectronics or NoiseSource.CpuPowerDelivery) || !(Math.Abs(e?.NetDelta ?? 0) >= 2 * ConditionComparer.NotableDb)) continue;
                support = atOnce && Math.Abs(e!.NetDelta) >= 10 && support >= SupportLevel.Moderate ? SupportLevel.Moderate : SupportLevel.Weak;
            }
            // The load is a stand-in for the heat here, and the heat for a fan nobody measured.
            if (source == NoiseSource.UnspecifiedFan && support > SupportLevel.Moderate) support = SupportLevel.Moderate;
            // The pitch of a coil is given by its build, or by the frame rate. One that wanders without following the load at once is
            // more likely something that turns. And a trace of a tone that rises with everything else is a part of the noise.
            if ((wanders && !atOnce || faint && grouped) && source is NoiseSource.GpuElectronics or NoiseSource.CpuPowerDelivery) support = SupportLevel.Weak;
            // The heads of a disk make tones, too, and the processor works with every access.
            if (source is NoiseSource.GpuElectronics or NoiseSource.CpuPowerDelivery && support > SupportLevel.Weak && featureId != "level" && DiskHeard
                && associations.PairsOf(featureId).Any(p => associations.Sensor(p.SensorId).Role == SensorRole.DiskActivity && p.OwnLevel >= Stat.EvidenceLevel.Weak && p.OwnLevel >= pair.OwnLevel)) support = SupportLevel.Weak;
            // Processor and graphics card usually work at the same time. Without readings of one, the other cannot be singled out.
            var blind = source == NoiseSource.CpuPowerDelivery && !associations.Has(SensorRole.GpuPower, SensorRole.GpuLoad) ? SensorRole.GpuPower
                : source == NoiseSource.GpuElectronics && !associations.Has(SensorRole.CpuPower, SensorRole.CpuLoad) ? SensorRole.CpuPower : SensorRole.None;
            if (blind != SensorRole.None && support > SupportLevel.Weak) support = blind == SensorRole.GpuPower ? SupportLevel.Weak : SupportLevel.Moderate;
            sources.Add(source.Value, support, reason);
            if (timing is not null) sources.Add(source.Value, support, timing);
            if (source == NoiseSource.HardDisk && associations.SpinningDisk is null) sources.Against(NoiseSource.HardDisk, new LocalizedText("analysis.against.noDisk"));
            if (blind != SensorRole.None) sources.Against(source.Value, new LocalizedText("analysis.against.noReading", Role(blind)));
            if (grouped) sources.Against(source.Value, new LocalizedText("analysis.against.group", Role(associations.Sensor(pair.GroupSensorIds[0]).Role)));
            if (pair.Reason == Stat.EvidenceReason.SeenTooFewTimes) sources.Against(source.Value, new LocalizedText("analysis.against.fewRepeats"));
        }
        if (sources.HasAny(NoiseSource.GpuElectronics, NoiseSource.CpuPowerDelivery) && !isMains) TellApart(featureId, sources);
        // Graphics card and processor took turns, and the sound was there with both: only their sum shows the connection.
        if (hz >= ElectronicToneHz && !isMains && !faint && sources.Level < SupportLevel.Moderate && associations.AloneFor(featureId) == Alone.Either
            && associations.WithTotalPower(featureId) is { Level: >= Stat.EvidenceLevel.Moderate, Direction: > 0 } total)
        {
            related.Add((new LocalizedText("analysis.value.totalPower"), (SupportLevel)(int)total.Level));
            sources.Add(NoiseSource.PowerSupplyElectronics, SupportLevel.Moderate, new LocalizedText("analysis.reason.aloneEither"));
            sources.Limit(NoiseSource.GpuElectronics, SupportLevel.Weak);
            sources.Limit(NoiseSource.CpuPowerDelivery, SupportLevel.Weak);
        }
        if (related.Count == 0) return;
        var shown = related.OrderByDescending(r => r.Support).Take(3).ToList();
        evidence.Add(Item("analysis.ev.relation", shown.Skip(1).Aggregate(shown[0].Name, (all, next) => new LocalizedText("analysis.value.and", all, next.Name)), shown[0].Support));
    }

    /// <summary>
    /// Graphics card, processor supply or the power supply that feeds both: settled by the moments in which only one of them
    /// worked. Where there were none, all three stay possible.
    /// </summary>
    private void TellApart(string featureId, Sources sources)
    {
        switch (associations.AloneFor(featureId))
        {
            case Alone.First: Settle(NoiseSource.GpuElectronics, NoiseSource.CpuPowerDelivery, "analysis.reason.aloneGpu"); break;
            case Alone.Second: Settle(NoiseSource.CpuPowerDelivery, NoiseSource.GpuElectronics, "analysis.reason.aloneCpu"); break;
            case Alone.Either when Math.Max((int)sources.SupportOf(NoiseSource.GpuElectronics), (int)sources.SupportOf(NoiseSource.CpuPowerDelivery)) >= (int)SupportLevel.Moderate:
                sources.Add(NoiseSource.PowerSupplyElectronics, SupportLevel.Moderate, new LocalizedText("analysis.reason.aloneEither"));
                sources.Limit(NoiseSource.GpuElectronics, SupportLevel.Weak);
                sources.Limit(NoiseSource.CpuPowerDelivery, SupportLevel.Weak);
                break;
            // One sound cannot come from two coils. If it follows both parts equally well, the recording does not show which it is.
            case Alone.Unknown when sources.SupportOf(NoiseSource.GpuElectronics) == sources.SupportOf(NoiseSource.CpuPowerDelivery)
                && (sources.SupportOf(NoiseSource.GpuElectronics) >= SupportLevel.Moderate || sources.IsShared(NoiseSource.GpuElectronics) && sources.IsShared(NoiseSource.CpuPowerDelivery)):
                sources.Add(NoiseSource.PowerSupplyElectronics, sources.SupportOf(NoiseSource.GpuElectronics), new LocalizedText("analysis.reason.feedsBoth"));
                foreach (var source in (NoiseSource[])[NoiseSource.GpuElectronics, NoiseSource.PowerSupplyElectronics])
                    if (!sources.IsShared(source)) sources.Against(source, new LocalizedText("analysis.against.group", Role(source == NoiseSource.GpuElectronics ? SensorRole.CpuPower : SensorRole.GpuPower)));
                if (!sources.IsShared(NoiseSource.CpuPowerDelivery)) sources.Against(NoiseSource.CpuPowerDelivery, new LocalizedText("analysis.against.group", Role(SensorRole.GpuPower)));
                break;
        }

        void Settle(NoiseSource right, NoiseSource other, string reason)
        {
            if (sources.SupportOf(right) == SupportLevel.None) return;
            // The connection as such was shown for both together; now it is clear which of them carries it.
            sources.Unshare(right);
            sources.Add(right, sources.SupportOf(right), new LocalizedText(reason));
            sources.Remove(other);
        }
    }

    /// <summary>
    /// What a connection with a reading suggests, and what the timing adds to it. Null when it suggests nothing specific.
    /// </summary>
    private (NoiseSource? Source, LocalizedText? Timing) SourceFor(string featureId, double? hz, SensorDescriptor sensor, bool resonance, bool isMains, bool wanders, bool allowFans)
    {
        var role = sensor.Role;
        var response = associations.ResponseTo(featureId, sensor.Id);
        // The heads move in the moment of the access. What follows later is a fan that got busy with the same work.
        if (role == SensorRole.DiskActivity) return (response == Response.Delayed ? null : NoiseSource.HardDisk, null);
        // On mains power many laptops work faster and get warm; what comes later is their fan.
        if (role is SensorRole.AcOnline or SensorRole.BatteryRate) return (response == Response.Delayed ? null : NoiseSource.ChargerOrAdapter, null);
        // What the PC plays through its loudspeakers reaches the microphone, too. A single steady tone is no music and no game, though.
        if (role == SensorRole.PlaybackLevel) return (hz is not null || response == Response.Delayed ? null : NoiseSource.EnvironmentOrExternal, new LocalizedText("analysis.reason.playback"));
        if (featureId == "clicks") return (null, null);
        if (PowerRoles.Contains(role) || role == SensorRole.FrameRate)
        {
            // Hum that gets louder with the load comes from what supplies the load.
            if (isMains && role != SensorRole.FrameRate) return (NoiseSource.PowerSupplyElectronics, null);
            var electronics = role is SensorRole.CpuPower or SensorRole.CpuLoad ? NoiseSource.CpuPowerDelivery : NoiseSource.GpuElectronics;
            var atOnce = response == Response.AtOnce ? new LocalizedText("analysis.reason.atOnce") : null;
            var later = response == Response.Delayed ? new LocalizedText("analysis.reason.delayed") : null;
            // Fans follow the heat, and the heat follows the load; the frame rate only comes along with it.
            NoiseSource? fan = role == SensorRole.FrameRate ? null : NoiseSource.UnspecifiedFan;
            if (hz >= ElectronicToneHz) return response == Response.Delayed ? (fan, later) : (electronics, atOnce);
            if (hz is not null) return wanders || response == Response.Delayed ? (fan, later) : (null, null);
            if (!allowFans) return (null, null);
            var rise = associations.RiseHz(featureId, sensor.Id);
            if (response == Response.AtOnce) return rise >= ElectronicToneHz ? (electronics, atOnce) : (null, null);
            // What fans add lies mostly below 2 kHz, however late it comes.
            if (response == Response.Delayed) return rise >= 3500 ? (null, null) : (fan, later);
            // Without a clear jump the pitch has to decide: what fans add lies mostly below 2 kHz, what coils add above 3.5 kHz.
            return rise >= 3500 ? (electronics, new LocalizedText("analysis.reason.highPitched", Hz(rise))) : rise > 2000 ? (null, null) : (fan, null);
        }
        // The pitch of a fan tone must follow the speed; level alone does not make a tone a fan tone, but it can show a resonance.
        if (!IsFan(role)) return (null, null);
        return (resonance ? NoiseSource.MechanicalContactOrResonance : allowFans ? FanSource(role) : null, null);
    }

    /// <summary>How much a sound quantity changed during the recording, dB.</summary>
    private double RangeOf(string featureId) => associations.PairsOf(featureId).Select(p => p.FeatureRange).FirstOrDefault();

    /// <summary>Power readings that changed clearly while this sound did not.</summary>
    private List<SensorRole> UnrelatedPower(string featureId) =>
    [
        .. associations.PairsOf(featureId)
            .Where(p => p.Level == Stat.EvidenceLevel.None || (p.Level == Stat.EvidenceLevel.NotAssessable && p.Reason == Stat.EvidenceReason.FeatureDidNotVary && p.SensorRange >= p.RequiredSensorRange))
            .Select(p => associations.Sensor(p.SensorId).Role).Where(r => PowerRoles.Contains(r)),
    ];

    private static IReadOnlyList<LocalizedText> NotExcluded(Sources sources, double? hz)
    {
        var list = new List<LocalizedText>();
        if (sources.HasAny(NoiseSource.GpuElectronics, NoiseSource.CpuPowerDelivery))
        {
            // The same currents that make a coil sing get into the cable or the USB port of a microphone, just as quickly.
            list.Add(new LocalizedText("analysis.notExcluded.pickup"));
            if (!sources.Has(NoiseSource.PowerSupplyElectronics)) list.Add(new LocalizedText("analysis.notExcluded.psu"));
        }
        if (sources.IsEmpty) list.Add(new LocalizedText("analysis.notExcluded.external"));
        if (sources.Has(NoiseSource.EnvironmentOrExternal)) list.Add(new LocalizedText("analysis.notExcluded.constantSpeed"));
        if (hz < ElectronicToneHz || hz is null) list.Add(new LocalizedText("analysis.notExcluded.unmeasuredFan"));
        return list;
    }

    private static IReadOnlyList<LocalizedText> NextSteps(NoiseSource? source, double? hz) => source switch
    {
        NoiseSource.GpuElectronics => [new("analysis.next.moveMic"), new("analysis.next.frameLimit"), new("analysis.next.gpuTest"), new("analysis.next.map")],
        NoiseSource.CpuPowerDelivery => [new("analysis.next.moveMic"), new("analysis.next.cpuOnly"), new("analysis.next.map")],
        NoiseSource.ChargerOrAdapter => [new("analysis.next.otherCharger"), new("analysis.next.otherOutlet")],
        NoiseSource.MainsHum or NoiseSource.PowerSupplyElectronics => [new("analysis.next.otherOutlet"), new("analysis.next.map")],
        NoiseSource.GpuFan or NoiseSource.CpuFan or NoiseSource.CaseFan or NoiseSource.PowerSupplyFan or NoiseSource.UnspecifiedFan or NoiseSource.Pump or NoiseSource.MechanicalContactOrResonance
            => [new("analysis.next.cables"), new("analysis.next.fanCurve"), new("analysis.next.map")],
        NoiseSource.EnvironmentOrExternal => [new("analysis.next.pcOff"), new("analysis.next.otherDevices")],
        NoiseSource.HardDisk => [new("analysis.next.listenClose"), new("analysis.next.map")],
        _ => [new(hz >= ElectronicToneHz ? "analysis.next.electricalTest" : "analysis.next.fanTest"), new("analysis.next.map")],
    };

    /// <summary>Doubts about the recording itself lower every conclusion drawn from it.</summary>
    private ConfidenceLevel Confidence(SupportLevel support, bool wellMeasured)
    {
        if (detection.Quality.Issues.Any(i => i.Severity == QualitySeverity.Critical)) return ConfidenceLevel.Insufficient;
        var level = support switch
        {
            SupportLevel.Strong => 3,
            SupportLevel.Moderate => 2,
            SupportLevel.Weak => 1,
            _ => wellMeasured ? 2 : 1, // the sound itself is well measured; its source is stated as unknown
        };
        if (detection.Quality.Issues.Any(i => i.Severity == QualitySeverity.Major && i.Kind is not QualityIssueKind.TooShort)) level--;
        return (ConfidenceLevel)Math.Max(1, level);
    }

    internal static bool IsFan(SensorRole role) => role is SensorRole.GpuFanRpm or SensorRole.GpuFanPercent or SensorRole.CpuFanRpm or SensorRole.CaseFanRpm or SensorRole.PumpRpm;

    internal static NoiseSource FanSource(SensorRole role) => role switch
    {
        SensorRole.GpuFanRpm or SensorRole.GpuFanPercent => NoiseSource.GpuFan,
        SensorRole.CpuFanRpm => NoiseSource.CpuFan,
        SensorRole.CaseFanRpm => NoiseSource.CaseFan,
        SensorRole.PumpRpm => NoiseSource.Pump,
        _ => NoiseSource.UnspecifiedFan,
    };

    /// <summary>Localized name of a reading; the table belongs to the hardware module.</summary>
    internal static LocalizedText Role(SensorRole role) => new("hardware.role." + role);

    private static EvidenceItem Item(string key, LocalizedText value, SupportLevel? support = null) => new() { Label = new LocalizedText(key), Value = value, Support = support };
    internal static string Hz(double hz) => FrequencyBand.FormatHz(hz);
    internal static string F(double value) => double.IsFinite(value) ? value.ToString("0.0", CultureInfo.InvariantCulture) : "—";
    internal static string F0(double value) => double.IsFinite(value) ? value.ToString("0", CultureInfo.InvariantCulture) : "—";

    /// <summary>Collects reasons per source; the best reason decides the support.</summary>
    private sealed class Sources
    {
        private readonly List<(NoiseSource Source, SupportLevel Support, List<LocalizedText> Reasons, List<LocalizedText> Against)> _items = [];

        public bool IsEmpty => _items.Count == 0;
        public bool Has(NoiseSource source) => _items.Exists(i => i.Source == source);
        public bool HasAny(params NoiseSource[] sources) => _items.Exists(i => sources.Contains(i.Source));
        public void Remove(NoiseSource source) => _items.RemoveAll(i => i.Source == source);
        public (NoiseSource Source, SupportLevel Support)? Best => ToList() is [var first, ..] ? (first.Source, first.Support) : null;

        /// <summary>With equal support a specific part comes before "mains hum", which many devices produce.</summary>
        private static int Generality((NoiseSource Source, SupportLevel, List<LocalizedText>, List<LocalizedText>) item) => item.Source switch
        {
            NoiseSource.MainsHum => 2,
            NoiseSource.PowerSupplyElectronics or NoiseSource.CaptureArtifact => 1,
            _ => 0,
        };
        public bool HasAnyFrom(SupportLevel least, params NoiseSource[] sources) => _items.Exists(i => i.Support >= least && sources.Contains(i.Source));
        public SupportLevel SupportOf(NoiseSource source) => _items.Find(i => i.Source == source).Support;
        public SupportLevel Level => _items.Count == 0 ? SupportLevel.None : _items.Max(i => i.Support);

        public void Add(NoiseSource source, SupportLevel support, LocalizedText reason)
        {
            var at = _items.FindIndex(i => i.Source == source);
            if (at < 0) { _items.Add((source, support, [reason], [])); return; }
            var item = _items[at];
            if (!item.Reasons.Exists(r => r.ToString() == reason.ToString())) item.Reasons.Add(reason);
            _items[at] = item with { Support = (SupportLevel)Math.Max((int)item.Support, (int)support) };
        }

        public void Limit(NoiseSource source, SupportLevel most)
        {
            var at = _items.FindIndex(i => i.Source == source);
            if (at >= 0 && _items[at].Support > most) _items[at] = _items[at] with { Support = most };
        }

        /// <summary>Another source fits equally well because its reading moved together with this one.</summary>
        public bool IsShared(NoiseSource source) => _items.Find(i => i.Source == source).Against?.Exists(a => a.Key == "analysis.against.group") == true;
        public void Unshare(NoiseSource source) => _items.Find(i => i.Source == source).Against?.RemoveAll(a => a.Key == "analysis.against.group");

        public void Against(NoiseSource source, LocalizedText reason)
        {
            var item = _items.Find(i => i.Source == source);
            if (item.Against is { } list && !list.Exists(r => r.ToString() == reason.ToString())) list.Add(reason);
        }

        public IReadOnlyList<SourceHypothesis> ToList() =>
            // The last key makes the order independent of the order of the sensors.
            [.. _items.OrderByDescending(i => i.Support).ThenBy(Generality).ThenBy(i => i.Source).Select(i => new SourceHypothesis { Source = i.Source, Support = i.Support, Reasons = i.Reasons, Against = i.Against })];
    }
}
