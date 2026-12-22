using System.Diagnostics;
using System.Globalization;
using NoiseTrace.Analysis.Diagnosis;
using NoiseTrace.Core;
using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Localization;
using NoiseTrace.Core.Sessions;
using NoiseTrace.Core.Signal;
using NoiseTrace.Dsp;
using NoiseTrace.Evaluation;
using NoiseTrace.Evaluation.Blind;
using NoiseTrace.Evaluation.Everyday;
using NoiseTrace.Evaluation.Locked;
#if UNSEEN
using NoiseTrace.Evaluation.Unseen;
#endif
using NoiseTrace.Hardware;

// Measures the finished diagnosis on cases whose right answer is known. See evaluation/README.md.
//   regression   the built-in demonstration PCs, on which the thresholds were tuned: shows only that nothing broke
//   stress       the same PCs with missing, late or foreign readings and poor microphones
//   dev          independent development cases
//   former-test  the locked set of 0.10.0, development data since it was opened
//   first        the first locked set of 0.11.0, development data since 0.12.0
//   everyday     the second locked set of 0.11.0, development data since 0.12.0
//   opened       the simulated cases with odd numbers of the locked set of 0.12.0, development data since its first run
//   test         locked cases; to be run on a finished version only, and only with --unlock "<version and reason>"
//   check        no measurement: whether the development cases are consistent in themselves
//   compare <folder of the older version> <folder of the newer version> <set>   paired comparison of two --per-case folders
//   history <set> <file> <version>=<folder> ...   several versions side by side, and what the corrected rules of 0.12.0 change
//   --out <folder> (tables)  --per-case <folder> (every single answer)  --only <text in the id>  --details
//   --readings slow|late|noisy|few|twins   the same cases with worse readings: every 4 s, 3 s late, with noise, without fan speeds, with a second idle device of every kind
//   --cache <folder> (keeps the measured features between runs)
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
var name = args.FirstOrDefault() ?? "regression";
string? Option(string option) => Array.IndexOf(args, option) is >= 0 and var i && i + 1 < args.Length ? args[i + 1] : null;

if (name == "check")
{
    var problems = SelfCheck.Run();
    foreach (var p in problems) Console.WriteLine(p);
    Console.WriteLine($"{problems.Count} problems");
    return problems.Count == 0 ? 0 : 1;
}

if (name == "compare")
{
    Console.WriteLine(Comparison.Markdown(args[1], args[2], args[3]));
    return 0;
}

if (name == "history")
{
    // history <set> <file to write> 0.9.0=<folder> 0.10.0=<folder> ...
    File.WriteAllText(args[2], Comparison.History(args[1], [.. args.Skip(3).Select(a => a.Split('=', 2)).Select(a => (a[0], a[1]))]));
    Console.WriteLine($"Written: {args[2]}");
    return 0;
}

if (name.StartsWith("test", StringComparison.Ordinal))
{
    // Every look at the locked cases is on record, so that nobody has to take on trust how often they were used.
    if (Option("--unlock") is not { Length: > 0 } reason || args.Contains("--details")) throw new ArgumentException("The locked cases are for finished versions: --unlock \"<version and reason>\", without --details.");
    if (Option("--log") is { } log) File.AppendAllText(log, $"- {DateTime.UtcNow:yyyy-MM-dd HH:mm} UTC: {reason}\n");
}

IReadOnlyList<EvaluationCase> cases = name switch
{
    "regression" => RegressionCases.Load(),
    "stress" => StressCases.Load(),
    "dev" => BlindCases.Development(),
    "former-test" => BlindCases.FormerTest(),
    "first" => LockedCases.Load(),
    // Its author wrote group B and the disks as noises that a user would complain about.
    "everyday" => [.. EverydayCases.Load().Select(c => c with { Unusual = c.Expected switch { ExpectedAnswer.Nothing => false, ExpectedAnswer.Source or ExpectedAnswer.Undetermined => true, _ => null } })],
#if UNSEEN
    "opened" => [.. UnseenCases.Load().Where(Opened.Contains)],
#if LOCKED
    "test" => [.. UnseenCases.Load().Where(c => !Opened.Contains(c))],
#endif
#endif
    _ => throw new ArgumentException($"Unknown set '{name}'. Use regression, stress, dev, former-test, first, everyday, opened or test."),
};
if (Option("--only") is { } only) cases = [.. cases.Where(c => c.Id.Contains(only, StringComparison.OrdinalIgnoreCase))];
var texts = new JsonLocalizer().RegisterAssembly(typeof(Terms).Assembly).RegisterAssembly(typeof(SessionAnalyzer).Assembly).RegisterAssembly(typeof(HardwareText).Assembly);
// The locked cases are run once and not kept.
var cache = !name.StartsWith("test", StringComparison.Ordinal) && Option("--cache") is { } cacheFolder ? new SessionCache(cacheFolder) : null;
var watch = Stopwatch.StartNew();
var outcomes = cases.AsParallel().AsOrdered().WithDegreeOfParallelism(Math.Max(1, Environment.ProcessorCount * 3 / 4)).Select(Evaluate).ToList();
var report = ResultWriter.Markdown(name, outcomes);
Console.WriteLine(report);
Console.WriteLine($"Computed in {watch.Elapsed.TotalSeconds:0} s.");
if (args.Contains("--details"))
    foreach (var o in outcomes) Console.WriteLine(ResultWriter.Details(o));
if (Option("--out") is { } folder)
{
    Directory.CreateDirectory(folder);
    File.WriteAllText(Path.Combine(folder, name + ".md"), report);
}
if (Option("--per-case") is { } perCase)
{
    Directory.CreateDirectory(perCase);
    File.WriteAllText(Path.Combine(perCase, name + ".csv"), ResultWriter.Csv(outcomes));
    File.WriteAllText(Path.Combine(perCase, name + ".measures.csv"), ResultWriter.Paired(outcomes));
}
return 0;

static (SessionData Session, int SampleRate) Make(EvaluationCase c)
{
    var r = c.Render();
    var collector = FeatureCollector.Analyse(AnalysisConfig.ForSampleRate(r.SampleRate), r.Audio);
    return (SessionCache.Measured(c, r.Audio.Length / (double)r.SampleRate, r.GuidedTestId, collector.ToFeatureSeries(), collector.ToSpectrogram(), collector.ToEnvelope(), r.Telemetry, r.Segments), r.SampleRate);
}

Outcome Evaluate(EvaluationCase c)
{
    var (session, sampleRate) = cache is null ? Make(c) : cache.Get(c, Make);
    if (Option("--readings") is { } worse) session = Readings.Worsen(session, worse);
    var analysis = new SessionAnalyzer().Analyze(session, new AnalysisOptions());
    var details = new List<string>();
    foreach (var f in analysis.Findings)
    {
        details.Add($"[{f.Kind}, {f.Severity}, {f.Confidence}] {texts.Resolve(f.Title)}: {texts.Resolve(f.Summary)}" + (f.Metrics.TryGetValue("range_db", out var range) ? $" range {range:0.0} dB" : ""));
        details.AddRange(f.PossibleSources.Select(s => $"    {s.Source} {s.Support}: {string.Join(" | ", s.Reasons.Select(texts.Resolve))}{(s.Against.Count > 0 ? " // " + string.Join(" | ", s.Against.Select(texts.Resolve)) : "")}"));
    }
    details.AddRange(analysis.DataQualityNotes.Select(q => "  quality: " + texts.Resolve(q)));
    details.AddRange(analysis.Associations.Where(a => a.Strength != AssociationStrength.NotAssessable).Select(a =>
        $"  assoc {a.FeatureId} ~ {a.Role}: {a.Strength} rho {a.LagSpearman:0.00} lag {a.LagSeconds:0} p {a.AdjustedPValue:0.000} events {a.ConsistentTransitions}/{a.Transitions} {a.EventDelta:0.0} dB partial {a.PartialSpearman:0.00}{(a.GroupSensorIds.Count > 0 ? " group" : "")} {a.Reason}"));
#if CURRENT
    if (args.Contains("--why"))
    {
        var time = session.Telemetry.Time;
        details.Add($"  readings: {time.Length} from {(time.Length > 0 ? time[0] : double.NaN):0.0} to {(time.Length > 0 ? time[^1] : double.NaN):0.0} s; segments: " + string.Join(", ", session.Segments.Select(s => $"{s.Condition} {s.Start:0}-{s.End:0}")));
        details.AddRange(session.Telemetry.Sensors.Select((s, i) => { var v = session.Telemetry.Values[i].Where(float.IsFinite).Order().ToArray(); return $"  sensor {s.Role} {s.Id}: {v.Length} values {(v.Length > 0 ? $"{v[0]:0.0} .. {v[v.Length / 2]:0.0} .. {v[^1]:0.0}" : "")} spins {s.IsSpinningDisk}"; }));
        details.AddRange(analysis.Associations.Where(a => a.Strength == AssociationStrength.NotAssessable && a.FeatureId is "level" or "clicks").Select(a => $"  not assessable {a.FeatureId} ~ {a.Role}: {a.Reason}"));
    }
    if (args.Contains("--bands") && session.Features is { } fs)
        details.Add("  bands: " + string.Join(" ", fs.Config.Bands.Select((b, i) => { var v = fs.BandDb[i].Where(float.IsFinite).Order().ToArray(); return v.Length == 0 ? "" : $"{b.CenterHz:0}:{v[v.Length / 5] - 10 * Math.Log10(b.HighHz - b.LowHz):0}"; })));
    var found = NoiseTrace.Analysis.Detection.SoundDetector.Detect(session);
    var features = SoundFeatures.Build(session, SoundFeatures.SelectTones(found), 0, found.EndTime);
    var linked = Associations.Run(session, features, 0, found.EndTime, 1);
    foreach (var a in analysis.Associations.Where(a => a.Strength >= AssociationStrength.Weak || a.GroupSensorIds.Count > 0))
        details.Add($"  timing {a.FeatureId} ~ {a.Role}: {linked.ResponseTo(a.FeatureId, a.SensorId)} rise {linked.RiseHz(a.FeatureId, a.SensorId):0} Hz");
    var tonesFound = SoundFeatures.SelectTones(found);
    NoiseTrace.Analysis.Diagnosis.SoundCharacter.Describe(found, tonesFound, session.Features, session.Manifest.DurationSeconds, out var m);
    var all = 10 * Math.Log10(session.Features!.BandDb.Select((b, i) => b.Where(float.IsFinite).Order().ToArray() is { Length: > 0 } v ? Math.Pow(10, (v[v.Length / 2] + ToneCandidate.AWeighting(session.Features.Config.Bands[i].CenterHz)) / 10) : 0).Sum());
    foreach (var t in SoundFeatures.SelectTones(found))
        details.Add($"  tone; {t.Hz:0.0}; clear {t.ClearProminenceDb:0.0}; heard {t.HeardDb - all:0.0}; sec {t.Track.Duration * t.Track.Coverage:0}; share {t.Track.Duration * t.Track.Coverage / session.Manifest.DurationSeconds:0.00}; {t.Detail?.Stability}; lock {t.Detail?.FrequencyLocked}; range {t.Track.MinHz:0}-{t.Track.MaxHz:0}; family {t.Family?.Members.Count ?? 1}; expected {c.Expected}");
    static string Quantiles(IEnumerable<double> x) => x.Where(double.IsFinite).Order().ToArray() is { Length: > 0 } v ? string.Join("/", new[] { 0.1, 0.25, 0.5, 0.75, 0.9 }.Select(q => v[(int)(q * (v.Length - 1))].ToString("0.0"))) : "-";
    details.Add($"  low; {string.Join(" ", found.ToneTracks.Where(t => t.MedianHz < 700 && t.Duration * t.Coverage >= 3).OrderBy(t => t.MedianHz).Select(t => $"{t.MedianHz:0.0}({found.DetailOf(t.Id)?.Stability.ToString()[..1]}{(found.DetailOf(t.Id)?.FrequencyLocked == true ? "*" : "")},{new ToneCandidate(t, found.DetailOf(t.Id), null).ClearProminenceDb:0},{t.Duration * t.Coverage:0}s)"))}; mains {found.Mains.Evidence}/{found.Mains.GridHz}; {c.Character}; {c.AlsoAcceptable}; heard {(NoiseTrace.Evaluation.SoundCharacter)(int)analysis.Traits}");
    var crackle = NoiseTrace.Analysis.Detection.CrackleDetector.Detect(session.Envelope!);
    details.Add($"  crackle; {crackle.PerSecond:0.0}; {crackle.Irregularity:0.00}; {crackle.Share:0.00}; flicker {m.FlickerDb:0.0} spread {m.LevelSpreadDb:0.0}; {c.Character}; {c.AlsoAcceptable}; heard {(NoiseTrace.Evaluation.SoundCharacter)(int)analysis.Traits}");
    details.Add($"  clicks; peak {Quantiles(SoundFeatures.Clicks(session.Envelope!, 0, session.Manifest.DurationSeconds)?.Values ?? [])}; kurtosis {Quantiles(session.Features.Kurtosis.Select(k => (double)k))}; flux {Quantiles(session.Features.FluxDb.Select(k => (double)k))}; bursts {found.Bursts.TotalCount} isolated {found.Bursts.IsolatedCount} per minute {found.Bursts.IsolatedPerMinute:0}; sec {session.Manifest.DurationSeconds:0}; character {c.Character} also {c.AlsoAcceptable}");
    foreach (var s in found.Repetitions.Shafts) details.Add($"  shaft; {s.SensorId}; {s.Outcome}; {s.WindowsWithTicking}/{s.Windows}; span {s.SpanPercent:0}; {s.MedianHz:0.0} Hz; depth {s.Depth:0.000}; {c.Character}; {c.Expected} {string.Join("+", c.TrueSources)}");
    var rhythm = found.Bursts.Rhythm;
    details.Add($"  rhythm; {(rhythm is { } y ? $"rate {y.RateHz:0.00} share {y.Share:0.00} chance {y.ByChance:0.00} n {y.Count}" : "none")}; events {found.Bursts.Events.Count}; {c.Character}");
    details.Add($"  measures: spread {m.LevelSpreadDb:0.0} flicker {m.FlickerDb:0.0} tonal {m.TonalShare:0.00} level {m.LevelDb:0} bursts {found.Bursts.IsolatedCount}/{session.Manifest.DurationSeconds:0}s excess {found.Bursts.MedianExcessDb:0} periodic {found.Repetitions.PeriodicImpulses.Count} bandwidth {found.Quality.EffectiveBandwidthHz:0} rate {sampleRate} mains {found.Mains.Evidence}/{found.Mains.GridHz}");
#endif
    return Scoring.Judge(c, analysis, texts.Resolve(analysis.Headline), details);
}
