using NoiseTrace.Analysis.Detection;
using NoiseTrace.Core;
using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Localization;
using NoiseTrace.Core.Sessions;

namespace NoiseTrace.Analysis.Diagnosis;

/// <summary>
/// The analysis engine: detection, statistics, comparisons and map, put into words as findings with their evidence. Stateless
/// and thread-safe; the same session and options always give the same report.
/// </summary>
public sealed class SessionAnalyzer : ISessionAnalyzer
{
    private const int MaxToneFindings = 5;

    public AnalysisReport Analyze(SessionData session, AnalysisOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(options);
        // A recording may begin with the room, measured away from the PC. That is a background to compare with, no part of what the PC does.
        var room = RoomBaseline.Of(session, options);
        var detection = SoundDetector.Detect(session, DetectionOptions.From(options) with { StartTime = room?.End ?? options.StartTime }, cancellationToken);
        var start = room?.End ?? options.StartTime ?? 0;
        var end = Math.Min(options.EndTime ?? double.MaxValue, Math.Max(detection.EndTime, start));
        var seconds = Math.Max(0, end - start);

        var tones = SoundFeatures.SelectTones(detection);
        var features = SoundFeatures.Build(session, tones, start, end);
        cancellationToken.ThrowIfCancellationRequested();
        var associations = Associations.Run(session, features, start, end, (ulong)options.Seed);
        cancellationToken.ThrowIfCancellationRequested();
        // Conditions are whole segments, so they are only compared when the whole session is analysed.
        var whole = options.StartTime is null && options.EndTime is null;
        var comparisons = whole ? ConditionComparer.CompareConditions(session) : [];
        var map = whole && session.Map is not null ? MapAnalyzer.Analyze(session, MapTargetFrom(options)) : null;

        var traits = SoundCharacter.Describe(detection, tones, session.Features, seconds, out var measures);
        var builder = new FindingBuilder(detection, associations, seconds, SoundFeatures.Loudness(session.Features), comparisons, session.Telemetry.Count > 0, SoundCharacter.IsSpeechLike(measures));
        var findings = new List<Finding>();
        if (QualityFinding(detection.Quality) is { } quality) findings.Add(quality);
        findings.AddRange(comparisons.Select(DifferenceFinding).OfType<Finding>());
        // Tones arrive loudest first. What can hardly be heard goes to the end of the report.
        // One that can hardly be heard and that nothing explains is no news to anybody; it stays in the list of tones.
        var heardTones = tones.Select(builder.Tone).Select(f => room?.Check(f) ?? f).ToList();
        findings.AddRange(FindingBuilder.MergeSameSource([.. heardTones.Where(f => f.Severity > FindingSeverity.Info || f.PossibleSources.Any(s => s.Support >= SupportLevel.Moderate))]).Take(MaxToneFindings));
        findings.AddRange(builder.Repetitions());
        var overall = builder.OverallNoise();
        if (overall is { } level)
        {
            var noticed = findings.Where(f => f.Severity >= FindingSeverity.Notice).SelectMany(f => f.PossibleSources).Where(s => s.Support >= SupportLevel.Moderate).Select(s => s.Source).ToHashSet();
            // "The noise follows the fan" adds nothing where a tone or a ticking of that fan has been described already.
            // Neither does "some fan speeds up with the load" next to a whine that follows the same load: its hiss does so as well.
            var known = level.PossibleSources.Count > 0 ? level.PossibleSources.Any(s => s.Support == level.PossibleSources[0].Support && noticed.Contains(s.Source)) || level.PossibleSources[0].Source == NoiseSource.UnspecifiedFan && (noticed.Contains(NoiseSource.GpuElectronics) || noticed.Contains(NoiseSource.CpuPowerDelivery))
                : noticed.Count > 0;
            if (!known)
            {
                // Traces of tones that come and go with this noise are a part of it, not sounds of their own.
                findings.RemoveAll(f => f.Severity == FindingSeverity.Info && f.FrequencyHz is not null);
                findings.Add(level);
            }
        }
        // Without readings the sound itself is the only subject; "nothing follows the hardware" would be a statement about nothing.
        var soundOnly = session.Telemetry.Count == 0 && comparisons.Count == 0 && map is null;
        if (soundOnly) findings.Insert(0, Character(traits, detection, seconds));
        // Nothing that catches the ear, or only what every healthy PC does: then the report says that instead of making a finding of it. As soon as one sound is
        // unusual, everything keeps its place, because the normal ones may be what somebody is looking for.
        else if (findings.All(f => f.Severity == FindingSeverity.Info || f.State == SoundState.Normal || f.Kind == FindingKind.DataQuality))
        {
            // The part that makes most of the normal sounds. Restless means that something changes that no reading explains.
            var explained = findings.Where(f => f.State == SoundState.Normal && (f.Severity >= FindingSeverity.Notice || f.Kind == FindingKind.BroadbandChange) && Explained(f)).OrderByDescending(f => f.Severity).ThenByDescending(f => f.Metrics.GetValueOrDefault("range_db", 0)).FirstOrDefault();
            // Knocks that nothing explains stay what they are next to the finest explanation of the rest.
            var knocks = findings.Exists(f => f is { Kind: FindingKind.Burst, State: SoundState.SoundFound }) && SoundCharacter.IsRestless(detection, default, seconds);
            findings = [.. findings.Select(f => f.State == SoundState.Normal ? f with { Severity = FindingSeverity.Info } : f)];
            findings.Insert(0, knocks || explained is null && SoundCharacter.IsRestless(detection, measures, seconds) ? Surroundings(traits)
                : NothingNotable(detection, seconds, traits, heardTones.Find(t => t.State == SoundState.Normal && t.Metrics["tone_to_noise_db"] >= 1), overall, explained));
        }
        static double Heard(Finding f) => f.Metrics.TryGetValue("heard_db", out var db) ? db : double.NegativeInfinity;
        var loudestOpen = findings.Where(f => f.Severity >= FindingSeverity.Notice && !(f.PossibleSources.Count > 0 && f.PossibleSources[0].Support >= SupportLevel.Moderate)).Select(Heard).DefaultIfEmpty(double.NegativeInfinity).Max();
        findings = [.. findings.OrderBy(f => f.Kind switch
        {
            FindingKind.DataQuality => 0,
            FindingKind.NothingNotable or FindingKind.SoundCharacter => 1,
            FindingKind.ConditionDifference when f.PossibleSources.Count > 0 && f.Severity > FindingSeverity.Info => 2, // the answer to the question a guided test asked
            _ => 10 - (int)f.Severity,
        })
        // Among equally noticeable sounds the one whose source was found comes first: it is what the user can act on. That fans can
        // be heard and get louder with the load is no news, though; they do not push aside an unexplained tone that is much louder.
        .ThenByDescending(f => Explained(f) && !(IsFan(f.PossibleSources[0].Source) && Heard(f) + 6 < loudestOpen))];

        // Nobody needs the advice to do what this recording is.
        var done = session.Map is not null ? "analysis.next.map" : session.Manifest.GuidedTestId switch
        {
            "electrical" => "analysis.next.electricalTest",
            "gpu" => "analysis.next.gpuTest",
            "fan" => "analysis.next.fanTest",
            _ => null,
        };
        if (done is not null) findings = [.. findings.Select(f => f with { NextSteps = [.. f.NextSteps.Where(s => s.Key != done)] })];

        var unusable = detection.Quality.Issues.Any(i => i.Severity == QualitySeverity.Critical);
        var limited = detection.Quality.Issues.Any(i => i.Severity >= QualitySeverity.Major && i.Kind is QualityIssueKind.LevelTooLow or QualityIssueKind.LimitedBandwidth or QualityIssueKind.DigitalSilence);
        var (headline, confidence, main) = soundOnly && !unusable ? (findings.First(f => f.Kind == FindingKind.SoundCharacter) is var c ? c.Title : new(), c.Confidence, c) : Headline(findings, comparisons, map, unusable, limited, tooQuiet: detection.Quality.Issues.Any(i => i.Severity >= QualitySeverity.Major && i.Kind is QualityIssueKind.LevelTooLow or QualityIssueKind.DigitalSilence));
        // "Changing" means voices, music and the like. A PC that gets louder with its load changes, too, but evenly and for a known reason.
        if (overall is { PossibleSources: [{ Support: >= SupportLevel.Moderate }, ..] } && !SoundCharacter.IsSpeechLike(measures)) traits &= ~SoundTraits.Varying;
        var state = map is not null ? SoundState.NotAssessed : Normality.Of(findings, unusable, limited && headline.Key == "analysis.headline.nothingLimited", soundOnly);
        return new AnalysisReport
        {
            GeneratedUtc = DateTimeOffset.UtcNow,
            AppVersion = AppInfo.Version,
            Origin = session.Manifest.Origin,
            AnalysedStart = start, AnalysedEnd = end, Options = options,
            Headline = headline,
            OverallConfidence = confidence,
            State = state, StateReason = state == SoundState.NotAssessed ? null : Normality.Reason(state, main, soundOnly),
            MainFindingId = main?.Id,
            Traits = traits,
            Findings = findings,
            ToneTracks = detection.ToneTracks,
            Associations = associations.ToResults(),
            Comparisons = comparisons,
            Map = map,
            DataQualityNotes = [.. detection.Quality.Issues.Select(Describe), .. Missing(session)],
            Limitations =
            [
                new LocalizedText("analysis.limit.connection"), new LocalizedText("analysis.limit.uncalibrated"),
                new LocalizedText("analysis.limit.position"), new LocalizedText("analysis.limit.sensors"),
            ],
        };
    }

    private static bool Explained(Finding f) => f.PossibleSources.Count > 0 && f.PossibleSources[0].Support >= SupportLevel.Moderate;
    private static bool IsFan(NoiseSource s) => s is NoiseSource.GpuFan or NoiseSource.CpuFan or NoiseSource.CaseFan or NoiseSource.PowerSupplyFan or NoiseSource.UnspecifiedFan;

    private static MapTarget? MapTargetFrom(AnalysisOptions o) =>
        o.TargetHz is { } hz ? new MapTarget(hz) : o.BandLowHz is { } low && o.BandHighHz is { } high ? new MapTarget(LowHz: low, HighHz: high) : null;

    // ------------------------------------------------------------------ headline

    /// <summary>The one sentence that sums the report up, with the confidence of exactly that statement.</summary>
    private static (LocalizedText Text, ConfidenceLevel Confidence, Finding? Main) Headline(List<Finding> findings, IReadOnlyList<ConditionComparison> comparisons, MapResult? map, bool unusable, bool limited, bool tooQuiet)
    {
        if (unusable) return (new LocalizedText("analysis.headline.unusable"), ConfidenceLevel.Insufficient, null);
        if (map is not null)
            return (map.Confidence == ConfidenceLevel.Insufficient || map.Points.Count < 2 ? new LocalizedText("analysis.headline.mapNone") : new LocalizedText("analysis.headline.map", map.Points[0].Label), map.Confidence, null);
        // The findings are in the order of what a listener notices, so the first one speaks for the recording. Only a level
        // difference without a named source gives way to a sound that has one.
        var noticeable = findings.Where(f => f.Severity >= FindingSeverity.Notice && f.Kind != FindingKind.DataQuality).ToList();
        var first = noticeable.FirstOrDefault(f => f.Kind != FindingKind.ConditionDifference || Explained(f));
        // What healthy fans do between two situations is a detail of the report as well.
        var difference = comparisons.Where(c => IsNotable(c) && noticeable.Exists(f => f.Id == DifferenceId(c))).MaxBy(c => Math.Abs(c.BroadbandDeltaDb));
        if (first is not null && Explained(first))
            return (FindingBuilder.Equals(first.PossibleSources) is { Count: > 1 } equal ? new LocalizedText("analysis.headline.sources", first.Title, FindingBuilder.Either(equal))
                : new LocalizedText("analysis.headline.source", first.Title, Terms.Text(first.PossibleSources[0].Source)), first.Confidence, first);
        // A tone that comes or goes is the news then, not a fraction of a decibel.
        if (difference is not null && Math.Abs(difference.BroadbandDeltaDb) < ConditionComparer.NotableDb && noticeable.Find(f => f.Kind == FindingKind.ConditionDifference) is { } change)
            return (new LocalizedText("analysis.headline.unexplained", change.Title), change.Confidence, change);
        if (difference is not null)
            return (new LocalizedText(difference.BroadbandDeltaDb > 0 ? "analysis.headline.louder" : "analysis.headline.quieter", difference.LabelB, difference.LabelA, FindingBuilder.F(Math.Abs(difference.BroadbandDeltaDb))), difference.Confidence, noticeable.Find(f => f.Kind == FindingKind.ConditionDifference));
        if (first?.Kind == FindingKind.SoundCharacter) return (new LocalizedText("analysis.headline.scene"), first.Confidence, first);
        if (first is not null) return (new LocalizedText(first.PossibleSources.Any(s => s.Source == NoiseSource.EnvironmentOrExternal) ? "analysis.headline.unrelated" : "analysis.headline.unexplained", first.Title), first.Confidence, first);
        var nothing = findings.Find(f => f.Kind == FindingKind.NothingNotable);
        return comparisons.Count > 0 && nothing?.Title.Key != "analysis.normal.title" ? (new LocalizedText("analysis.headline.noDifference"), comparisons.Max(c => c.Confidence), nothing)
            : limited && (tooQuiet || nothing?.PossibleSources.Count is null or 0) ? (new LocalizedText("analysis.headline.nothingLimited"), ConfidenceLevel.Low, nothing)
            : nothing?.Title.Key == "analysis.normal.title" ? (new LocalizedText("analysis.headline.normal"), nothing.Confidence, nothing)
            : (new LocalizedText("analysis.headline.nothing"), nothing?.Confidence ?? ConfidenceLevel.Low, nothing);
    }

    // ------------------------------------------------------------------ findings without a sound of their own

    private static bool IsNotable(ConditionComparison c) =>
        double.IsFinite(c.BroadbandDeltaDb) && c.ConsistentAcrossRepeats != false
        && (Math.Abs(c.BroadbandDeltaDb) >= ConditionComparer.NotableDb && !(c.BroadbandDeltaLowDb <= 0 && c.BroadbandDeltaHighDb >= 0)
            || c.Tones.Any(t => t.OnlyInA || t.OnlyInB));

    private static Finding? DifferenceFinding(ConditionComparison c)
    {
        if (!IsNotable(c)) return null;
        var louder = c.BroadbandDeltaDb > 0;
        var big = Math.Abs(c.BroadbandDeltaDb) >= ConditionComparer.NotableDb;
        var tone = c.Tones.FirstOrDefault(t => t.OnlyInB) ?? c.Tones.FirstOrDefault(t => t.OnlyInA);
        var support = c.Confidence switch { ConfidenceLevel.High => SupportLevel.Strong, ConfidenceLevel.Moderate => SupportLevel.Moderate, ConfidenceLevel.Low => SupportLevel.Weak, _ => SupportLevel.None };
        var sources = new List<SourceHypothesis>();
        // Only where the two situations differ in one thing does the difference point to a source.
        if (c is { ConditionA: "ac-off", ConditionB: "ac-on" } && (louder || tone is { OnlyInB: true }))
            sources.Add(new SourceHypothesis { Source = NoiseSource.ChargerOrAdapter, Support = support, Reasons = [new LocalizedText("analysis.reason.chargerTest")] });
        if (c is { ConditionA: "uncapped", ConditionB: "capped" } && (!louder || tone is { OnlyInA: true }))
            sources.Add(new SourceHypothesis
            {
                Source = NoiseSource.GpuElectronics, Support = support, Reasons = [new LocalizedText("analysis.reason.capTest")], Against = [new LocalizedText("analysis.against.capFans")],
            });
        var evidence = new List<EvidenceItem>
        {
            Item("analysis.ev.levelChange", new LocalizedText("analysis.value.interval", ConditionComparer.Signed(c.BroadbandDeltaDb), ConditionComparer.Signed(c.BroadbandDeltaLowDb), ConditionComparer.Signed(c.BroadbandDeltaHighDb)), support),
            Item("analysis.ev.repeats", new LocalizedText("analysis.value.repeats", c.RepeatsA, c.RepeatsB)),
        };
        if (c.Bands.Where(b => b.Notable).OrderByDescending(b => Math.Abs(b.DeltaDb)).FirstOrDefault() is { Notable: true } band)
            evidence.Add(Item("analysis.ev.strongestBand", new LocalizedText("analysis.value.bandChange", FindingBuilder.Hz(band.CenterHz), ConditionComparer.Signed(band.DeltaDb))));
        if (tone is not null) evidence.Add(Item(tone.OnlyInB ? "analysis.ev.newTone" : "analysis.ev.goneTone", LocalizedText.Literal(FindingBuilder.Hz(tone.FrequencyHz))));
        // A charger or the electronics of a graphics card should not be heard at all; fans may, as long as it is not twice as loud. A tone is judged as a tone.
        var state = sources.Count > 0 ? Math.Abs(c.BroadbandDeltaDb) >= Normality.LoudElectronicsDb || tone is not null ? SoundState.Unusual : SoundState.WorthWatching
            : tone is not null || Math.Abs(c.BroadbandDeltaDb) >= Normality.TwiceAsLoudDb ? SoundState.WorthWatching : SoundState.Normal;
        return new Finding
        {
            Id = DifferenceId(c), Kind = FindingKind.ConditionDifference, State = state, Severity = support >= SupportLevel.Moderate ? FindingSeverity.Attention : FindingSeverity.Notice,
            Title = big ? new LocalizedText(louder ? "analysis.diff.louder" : "analysis.diff.quieter", c.LabelB, c.LabelA, FindingBuilder.F(Math.Abs(c.BroadbandDeltaDb)))
                : new LocalizedText(tone!.OnlyInB ? "analysis.diff.newTone" : "analysis.diff.goneTone", c.LabelB, FindingBuilder.Hz(tone.FrequencyHz)),
            Summary = new LocalizedText(c.ConsistentAcrossRepeats == true ? "analysis.diff.consistent" : "analysis.diff.once", c.RepeatsB),
            Interpretation = sources.Count > 0 ? new LocalizedText("analysis.interpret." + sources[0].Source) : new LocalizedText("analysis.diff.manyCauses"),
            FrequencyHz = tone?.FrequencyHz, Evidence = evidence, PossibleSources = sources, Confidence = c.Confidence,
            NextSteps = c.ConsistentAcrossRepeats == true ? [] : [new LocalizedText("analysis.next.moreRounds")],
            Limitations = [.. c.Notes],
            Metrics = new Dictionary<string, double> { ["delta_db"] = c.BroadbandDeltaDb, ["delta_low_db"] = c.BroadbandDeltaLowDb, ["delta_high_db"] = c.BroadbandDeltaHighDb },
        };
    }

    private static string DifferenceId(ConditionComparison c) => $"difference:{c.ConditionA}:{c.ConditionB}";

    /// <summary>What the recording sounds like, and what kinds of things sound like that.</summary>
    private static Finding Character(SoundTraits traits, DetectionResult detection, double seconds)
    {
        var heard = Enum.GetValues<SoundTraits>().Where(t => t != SoundTraits.None && traits.HasFlag(t)).ToList();
        return new Finding
        {
            Id = "character", Kind = FindingKind.SoundCharacter, State = SoundState.SoundFound, Severity = FindingSeverity.Notice,
            Title = heard.Count == 0 ? new LocalizedText("analysis.character.none") : new LocalizedText("analysis.character.title", List(heard)),
            Summary = new LocalizedText("analysis.character.summary"), Interpretation = new LocalizedText("analysis.character.scope"),
            Evidence = [.. heard.Select(t => Item("term.SoundTraits." + t, new LocalizedText("analysis.character.typical." + t)))],
            Confidence = seconds >= 10 && !detection.Quality.Issues.Any(i => i.Severity >= QualitySeverity.Major && i.Kind != QualityIssueKind.TooShort) ? ConfidenceLevel.Moderate : ConfidenceLevel.Low,
            NextSteps = [new LocalizedText("analysis.next.withReadings"), new LocalizedText("analysis.next.pcOff")],
        };
    }

    /// <summary>The PC is not conspicuous, but the room is: voices, traffic, typing. That is not "nothing".</summary>
    private static Finding Surroundings(SoundTraits traits)
    {
        var heard = new[] { SoundTraits.Varying, SoundTraits.IrregularClicks, SoundTraits.RegularClicks }.Where(t => traits.HasFlag(t)).ToList();
        return new Finding
        {
            Id = "surroundings", Kind = FindingKind.SoundCharacter, State = SoundState.SoundFound, Severity = FindingSeverity.Notice,
            Title = new LocalizedText("analysis.surroundings.title"),
            Summary = heard.Count == 0 ? new LocalizedText("analysis.surroundings.summary") : new LocalizedText("analysis.surroundings.heard", List(heard)), Interpretation = new LocalizedText("analysis.surroundings.meaning"),
            PossibleSources = [new SourceHypothesis { Source = NoiseSource.EnvironmentOrExternal, Support = SupportLevel.Weak, Reasons = [new LocalizedText("analysis.reason.irregular")] }],
            Confidence = ConfidenceLevel.Low, NotExcluded = [new LocalizedText("analysis.notExcluded.quiet")], NextSteps = [new LocalizedText("analysis.next.quietRoom")],
        };
    }

    /// <summary>Texts can be nested one level deep only, so a list needs a pattern for each length.</summary>
    private static LocalizedText List(IReadOnlyList<SoundTraits> traits) => traits.Count == 1 ? Terms.Text(traits[0]) : new LocalizedText("analysis.list." + traits.Count, [.. traits.Select(t => (object)Terms.Text(t))]);

    /// <summary>Nothing stands out. What can be heard all the same is said, so that nobody believes the recording was silent.</summary>
    private static Finding NothingNotable(DetectionResult detection, double seconds, SoundTraits traits, Finding? softTone, Finding? level, Finding? explained) => new()
    {
        State = SoundState.Normal, PossibleSources = explained?.PossibleSources ?? [],
        Metrics = explained?.Metrics ?? new Dictionary<string, double>(),
        // A steady rush is what most people mean by "my PC is loud". How loud it is cannot be told without calibration.
        Evidence = [.. softTone is null ? [] : (EvidenceItem[])[Item("analysis.ev.softTone", LocalizedText.Literal(FindingBuilder.Hz(softTone.FrequencyHz ?? 0)))],
            .. level is null ? [] : (EvidenceItem[])[Item("analysis.ev.softLevel", new LocalizedText("analysis.value.db", FindingBuilder.F(level.Metrics["range_db"])))],
            .. Enum.GetValues<SoundTraits>().Where(t => t != SoundTraits.None && traits.HasFlag(t)).Select(t => Item("term.SoundTraits." + t, new LocalizedText("analysis.character.typical." + t)))],
        Id = "nothing", Kind = FindingKind.NothingNotable, Severity = FindingSeverity.Info,
        Title = new LocalizedText(softTone is not null || level is not null || explained is not null ? "analysis.normal.title" : "analysis.nothing.title"),
        Summary = explained is not null && FindingBuilder.Equals(explained.PossibleSources) is { Count: > 0 } parts ? new LocalizedText("analysis.normal.mainly", parts.Count > 1 ? FindingBuilder.Either(parts) : Terms.Text(parts[0]))
            : new LocalizedText(softTone is not null || level is not null ? "analysis.nothing.usual" : traits.HasFlag(SoundTraits.Airflow) ? "analysis.nothing.air" : "analysis.nothing.summary"), Interpretation = new LocalizedText("analysis.nothing.meaning"),
        Confidence = seconds >= 60 && !detection.Quality.Issues.Any(i => i.Severity >= QualitySeverity.Major) ? ConfidenceLevel.Moderate : ConfidenceLevel.Low,
        NotExcluded = [new LocalizedText("analysis.notExcluded.quiet")],
        NextSteps = [new LocalizedText("analysis.next.whileAudible"), new LocalizedText("analysis.next.closer"), .. softTone is not null || level is not null ? (LocalizedText[])[new LocalizedText("analysis.next.fanTest")] : []],
    };

    private static Finding? QualityFinding(RecordingQuality quality)
    {
        var worst = quality.Issues.FirstOrDefault(i => i.Severity == QualitySeverity.Critical);
        if (worst is null) return null;
        return new Finding
        {
            Id = "quality", Kind = FindingKind.DataQuality, State = SoundState.NotEnoughEvidence, Severity = FindingSeverity.Severe,
            Title = new LocalizedText("analysis.quality.title"), Summary = Describe(worst), Interpretation = new LocalizedText("analysis.quality.meaning"),
            Confidence = ConfidenceLevel.High, NextSteps = [new LocalizedText(worst.Kind == QualityIssueKind.Clipping ? "analysis.next.lowerVolume" : "analysis.next.closer")],
        };
    }

    private static LocalizedText Describe(QualityIssue issue) => issue.Kind switch
    {
        QualityIssueKind.Clipping => new LocalizedText("analysis.quality.clipping"),
        QualityIssueKind.LevelTooLow => new LocalizedText("analysis.quality.low", FindingBuilder.F0(issue.Value)),
        QualityIssueKind.DigitalSilence => new LocalizedText("analysis.quality.silence"),
        QualityIssueKind.AutomaticGainControl => new LocalizedText("analysis.quality.agc"),
        QualityIssueKind.LimitedBandwidth => new LocalizedText("analysis.quality.bandwidth", FindingBuilder.Hz(issue.Value)),
        QualityIssueKind.DataGaps => new LocalizedText("analysis.quality.gaps", FindingBuilder.F0(issue.Value)),
        _ => new LocalizedText("analysis.quality.short." + (issue.Analysis ?? AnalysisTask.SensorAssociation)),
    };

    private static IEnumerable<LocalizedText> Missing(SessionData session)
    {
        if (session.Telemetry.Count == 0) yield return new LocalizedText("analysis.quality.noTelemetry");
    }

    private static EvidenceItem Item(string key, LocalizedText value, SupportLevel? support = null) => new() { Label = new LocalizedText(key), Value = value, Support = support };
}
