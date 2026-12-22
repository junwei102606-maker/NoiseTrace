using System.Text.RegularExpressions;
using NoiseTrace.Core;
using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Localization;

namespace NoiseTrace.VerifyTool;

/// <summary>One result of one run.</summary>
internal sealed record Observation(StoredRun Run, CheckResult Check)
{
    public string Device => Run.Device;
}

/// <summary>So many of so many. Below <see cref="Fewest"/> cases there is no percentage: three of four is not "75 %".</summary>
/// <param name="Cases">Independent cases behind it, at most the number of devices.</param>
internal readonly record struct Share(int Part, int Whole, int Cases)
{
    public const int Fewest = 5;

    /// <summary>Whole percent, and only then 0 or 100 when it really is none or all of them.</summary>
    public int? Percent => Math.Min(Whole, Cases) < Fewest ? null : Part == 0 ? 0 : Part == Whole ? 100 : Math.Clamp((int)Math.Round(100.0 * Part / Whole), 1, 99);
}

/// <summary>
/// Results of devices. Every device counts once per check, however many packages came from it: with its newest result, of equally new ones the worst.
/// "Not run" is only taken when there is nothing else, and is never anything but "no result".
/// </summary>
internal sealed record Tally
{
    private readonly int[] _counts = new int[Enum.GetValues<CheckOutcome>().Length];

    public int Packages { get; private init; }
    public int Devices { get; private init; }
    public int this[CheckOutcome outcome] => _counts[(int)outcome];
    public int Results => _counts.Sum();
    /// <summary>The check came to an end and says something about NoiseTrace on this device.</summary>
    public int Ran => this[CheckOutcome.Passed] + this[CheckOutcome.Attention] + this[CheckOutcome.Failed];
    public int NoResult => Results - Ran;

    public Share Of(CheckOutcome outcome) => new(this[outcome], Ran, Devices);
    public Share WithoutResult => new(NoResult, Results, Devices);

    public static Tally From(IEnumerable<Observation> observations)
    {
        var all = observations.ToList();
        var result = new Tally { Packages = all.Select(o => o.Run.Fingerprint).Distinct().Count(), Devices = all.Select(o => o.Device).Distinct().Count() };
        foreach (var newest in Newest(all)) result._counts[(int)newest.Check.Outcome]++;
        return result;
    }

    public static IEnumerable<Observation> Newest(IEnumerable<Observation> observations) => observations.GroupBy(o => (o.Device, o.Check.Id)).Select(g =>
        g.OrderBy(o => o.Check.Outcome == CheckOutcome.NotRun).ThenByDescending(o => o.Run.Run.StartedUtc).ThenBy(o => Rank(o.Check.Outcome)).ThenBy(o => o.Run.Fingerprint, StringComparer.Ordinal).First());

    /// <summary>Worst first.</summary>
    private static int Rank(CheckOutcome outcome) => outcome switch
    {
        CheckOutcome.Failed => 0, CheckOutcome.PermissionDenied => 1, CheckOutcome.Attention => 2, CheckOutcome.NeedsConfirmation => 3, CheckOutcome.NotConnected => 4, CheckOutcome.NotSupported => 5, CheckOutcome.Passed => 6, _ => 7,
    };
}

internal readonly record struct Spread(int Count, double Median, double Lowest, double Highest)
{
    public static Spread Of(IEnumerable<double> values)
    {
        var v = values.Where(double.IsFinite).Order().ToArray();
        return v.Length == 0 ? new(0, double.NaN, double.NaN, double.NaN) : new(v.Length, v.Length % 2 == 1 ? v[v.Length / 2] : (v[v.Length / 2 - 1] + v[v.Length / 2]) / 2, v[0], v[^1]);
    }
}

internal sealed record CheckRow(string Check, CheckGroup Group, Tally Tally);
internal sealed record ClassRow(string Dimension, string Value, Tally Tally, IReadOnlyList<CheckRow> Checks);
internal sealed record VersionRow(string Check, string Version, Tally Tally);
/// <summary>Devices that ran a check with both versions.</summary>
internal sealed record ChangeRow(string Check, int Devices, int Better, int Same, int Worse);
/// <param name="Text">One of the sentences that were counted. Their numbers may differ.</param>
internal sealed record ProblemRow(IReadOnlyList<string> Checks, CheckOutcome Outcome, LocalizedText Text, int Packages, int Devices, IReadOnlyList<string> Versions);
internal sealed record ErrorRow(string Code, IReadOnlyList<string> Checks, int Packages, int Devices, IReadOnlyList<string> Versions);
internal sealed record SensorRow(SensorRole Role, Share Available, IReadOnlyList<(string Provider, int Devices)> Providers, IReadOnlyList<(UnavailableReason Reason, int Devices)> Reasons);
/// <param name="LostSound">Packages in which sound was lost, <paramref name="Interrupted"/>: in which the sound device reported interruptions.</param>
internal sealed record PerformanceRow(string Version, int Devices, int Packages, Spread Processor, Spread Memory, Share LostSound, Share Interrupted);
internal sealed record MeasureRow(string Version, string Check, string Measure, string Unit, Spread Values);

/// <summary>What NoiseTrace named, compared with a source that was found out by other means.</summary>
internal enum Naming { First, Further, OtherOnly, Nothing }

/// <summary>A noise test to which the user gave an answer.</summary>
internal sealed record Answer(StoredRun Run, UserFeedback Feedback, DiagnosisFacts Diagnosis)
{
    /// <summary>Only what was tested, found by a technician or known beforehand. An opinion never gets here, however sure somebody is.</summary>
    public bool IsKnown => Feedback.IsReference;

    public Naming Naming
    {
        get
        {
            var at = Feedback.ActualSource is { } actual ? Diagnosis.Sources.ToList().FindIndex(s => Same(s.Source, actual)) : -1;
            return Diagnosis.Sources.All(s => s.Source == NoiseSource.Unknown) ? Naming.Nothing : at switch { 0 => Naming.First, > 0 => Naming.Further, _ => Naming.OtherOnly };
        }
    }

    /// <summary>"A fan" agrees with every fan: one of the two sides was less exact, not wrong.</summary>
    private static bool Same(NoiseSource a, NoiseSource b) => a == b || (a == NoiseSource.UnspecifiedFan && IsFan(b)) || (b == NoiseSource.UnspecifiedFan && IsFan(a));
    private static bool IsFan(NoiseSource s) => s is NoiseSource.GpuFan or NoiseSource.CpuFan or NoiseSource.CaseFan or NoiseSource.PowerSupplyFan or NoiseSource.UnspecifiedFan;
}

internal sealed record KnownRow(NoiseSource Actual, int Tests, int Devices, IReadOnlyDictionary<Naming, int> Counts)
{
    public Share Of(Naming naming) => new(Counts.GetValueOrDefault(naming), Tests, Devices);
}

internal sealed record DeviceRow(string Device, IReadOnlyList<StoredRun> Runs, IReadOnlyList<string> Versions);

/// <summary>Everything the reports show, counted once and without any words.</summary>
internal sealed partial class Statistics
{
    private const string FeedbackCheck = "noise.feedback";

    /// <summary>Numbers that show whether NoiseTrace itself became slower or larger.</summary>
    public static IReadOnlySet<string> SpeedMeasures { get; } = new HashSet<string> { "speed", "cpu_own", "memory_own", "memory_growth", "delay_max", "open_time", "lost_share", "store_time", "report_time" };

    /// <summary>All runs, also those that were not counted.</summary>
    public required Collection Collection { get; init; }
    public bool IncludesSimulated { get; private init; }
    /// <summary>The runs behind all numbers.</summary>
    public IReadOnlyList<StoredRun> Counted { get; private init; } = [];
    /// <summary>Everything that does not come from real hardware.</summary>
    public IReadOnlyList<StoredRun> Simulated { get; private init; } = [];
    /// <summary>Single results from simulated devices in packages of real PCs: a sensor that fails on purpose, for example.</summary>
    public IReadOnlyList<(string Check, int Packages)> SimulatedResults { get; private init; } = [];
    public IReadOnlyList<DeviceRow> Devices { get; private init; } = [];
    public int WithoutNames { get; private init; }
    /// <summary>Oldest first.</summary>
    public IReadOnlyList<string> Versions { get; private init; } = [];
    public IReadOnlyList<CheckRow> Checks { get; private init; } = [];
    public IReadOnlyList<ClassRow> Classes { get; private init; } = [];
    public IReadOnlyList<SensorRow> Sensors { get; private init; } = [];
    public IReadOnlyList<VersionRow> ByVersion { get; private init; } = [];
    /// <summary>The two newest versions of which packages are there; null when there is only one.</summary>
    public (string From, string To)? Compared { get; private init; }
    public IReadOnlyList<ChangeRow> Changes { get; private init; } = [];
    public IReadOnlyList<ProblemRow> Problems { get; private init; } = [];
    /// <summary>Why checks had no result. Not a fault of NoiseTrace in most cases, and therefore apart.</summary>
    public IReadOnlyList<ProblemRow> Hindrances { get; private init; } = [];
    public IReadOnlyList<ErrorRow> Errors { get; private init; } = [];
    public IReadOnlyList<PerformanceRow> Performance { get; private init; } = [];
    public IReadOnlyList<MeasureRow> Measures { get; private init; } = [];
    public int NoiseTests { get; private init; }
    /// <summary>Newest first.</summary>
    public IReadOnlyList<Answer> Answers { get; private init; } = [];
    public IReadOnlyList<KnownRow> Known { get; private init; } = [];

    public static Statistics Of(Collection collection, bool includeSimulated)
    {
        var runs = collection.Runs.Where(r => includeSimulated || r.IsReal).ToList();
        var single = runs.Where(r => r.IsReal).SelectMany(r => r.Run.Checks.Where(c => c.Origin != DataOrigin.Real).Select(c => (c.Id, r.Fingerprint))).Distinct();
        // "Passed" of the feedback says that a user agrees with a diagnosis, not that a part of NoiseTrace works. It has a section of its own.
        var all = runs.SelectMany(r => r.Run.Checks.Where(c => c.Id != FeedbackCheck && (includeSimulated || c.Origin == DataOrigin.Real)).Select(c => new Observation(r, c))).ToList();
        var versions = runs.Select(r => r.Version).Distinct().Order(VersionOrder).ToList();
        (string, string)? compared = versions.Count > 1 ? (versions[^2], versions[^1]) : null;
        var answers = runs.Where(r => r.Run.Noise is { Feedback: not null, Diagnosis: not null }).Select(r => new Answer(r, r.Run.Noise!.Feedback!, r.Run.Noise.Diagnosis!)).ToList();
        return new Statistics
        {
            Collection = collection, IncludesSimulated = includeSimulated && runs.Any(r => !r.IsReal || r.Run.Checks.Any(c => c.Origin != DataOrigin.Real)), Counted = runs, Simulated = [.. collection.Runs.Where(r => !r.IsReal)],
            SimulatedResults = [.. single.GroupBy(s => s.Id).Select(g => (g.Key, g.Count())).OrderByDescending(s => s.Item2).ThenBy(s => s.Key, StringComparer.Ordinal)],
            Devices = [.. runs.GroupBy(r => r.Device).Select(g => new DeviceRow(g.Key, [.. g], Ordered(g))).OrderByDescending(d => d.Runs.Count).ThenBy(d => d.Device, StringComparer.Ordinal)],
            WithoutNames = runs.Count(r => !VerifyTool.Devices.HasNames(r.Run.System)), Versions = versions,
            Checks = Rows(all), Classes = [.. DeviceClasses.All.SelectMany(d => ClassRows(d.Id, d.Groups, all))], Sensors = SensorRows(runs),
            ByVersion = [.. Rows(all).SelectMany(c => all.Where(o => o.Check.Id == c.Check).GroupBy(o => o.Run.Version).OrderBy(g => g.Key, VersionOrder).Select(g => new VersionRow(c.Check, g.Key, Tally.From(g))))],
            Compared = compared, Changes = compared is { } pair ? ChangeRows(all, pair.Item1, pair.Item2) : [],
            Problems = ProblemRows(all.Where(o => o.Check.Outcome is CheckOutcome.Attention or CheckOutcome.Failed), perCheck: true),
            Hindrances = ProblemRows(all.Where(o => o.Check.Outcome is CheckOutcome.PermissionDenied or CheckOutcome.NotConnected or CheckOutcome.NotSupported or CheckOutcome.NotRun), perCheck: false),
            Errors = [.. all.Where(o => o.Check.Error is not null).GroupBy(o => Words.Line(o.Check.Error, 160)).Where(g => g.Key.Length > 0)
                .Select(g => new ErrorRow(g.Key, CheckIds(g), Packages(g), DeviceCount(g), Ordered(g.Select(o => o.Run)))).OrderByDescending(e => e.Devices).ThenByDescending(e => e.Packages).ThenBy(e => e.Code, StringComparer.Ordinal)],
            Performance = [.. runs.Where(r => r.Run.Performance.Count > 0).GroupBy(r => r.Version).OrderBy(g => g.Key, VersionOrder).Select(PerformanceOf)],
            Measures = MeasureRows(all), NoiseTests = runs.Count(r => r.Run.Noise?.Diagnosis is not null), Answers = answers,
            Known = [.. answers.Where(a => a.IsKnown).GroupBy(a => a.Feedback.ActualSource!.Value).Select(g => new KnownRow(g.Key, g.Count(), g.Select(a => a.Run.Device).Distinct().Count(), g.CountBy(a => a.Naming).ToDictionary()))
                .OrderByDescending(k => k.Tests).ThenBy(k => k.Actual)],
        };
    }

    private static List<CheckRow> Rows(IEnumerable<Observation> observations) =>
        [.. observations.GroupBy(o => o.Check.Id).Select(g => new CheckRow(g.Key, g.First().Check.Group, Tally.From(g))).OrderBy(r => r.Group).ThenBy(r => r.Check, StringComparer.Ordinal)];

    private static IEnumerable<ClassRow> ClassRows(string dimension, IReadOnlyList<CheckGroup> groups, List<Observation> all) =>
        all.Where(o => groups.Count == 0 || groups.Contains(o.Check.Group)).SelectMany(o => DeviceClasses.Of(dimension, o.Run.Run).Select(value => (value, o))).GroupBy(x => x.value, x => x.o, StringComparer.OrdinalIgnoreCase)
            .Select(g => new ClassRow(dimension, g.Key, Tally.From(g), Rows(g))).OrderBy(r => r.Value == DeviceClasses.NotStated).ThenByDescending(r => r.Tally.Devices).ThenBy(r => r.Value, StringComparer.OrdinalIgnoreCase);

    private static List<ChangeRow> ChangeRows(List<Observation> all, string from, string to)
    {
        static int Value(Observation o) => o.Check.Outcome switch { CheckOutcome.Passed => 2, CheckOutcome.Attention => 1, _ => 0 };
        Dictionary<(string, string), Observation> With(string version) =>
            Tally.Newest(all.Where(o => o.Run.Version == version && o.Check.Outcome is CheckOutcome.Passed or CheckOutcome.Attention or CheckOutcome.Failed)).ToDictionary(o => (o.Device, o.Check.Id));
        var (before, after) = (With(from), With(to));
        return [.. before.Where(b => after.ContainsKey(b.Key)).Select(b => (b.Value.Check, Change: Value(after[b.Key]) - Value(b.Value))).GroupBy(x => x.Check.Id).OrderBy(g => g.First().Check.Group).ThenBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new ChangeRow(g.Key, g.Count(), g.Count(x => x.Change > 0), g.Count(x => x.Change == 0), g.Count(x => x.Change < 0)))];
    }

    /// <summary>The same sentence counts as the same problem, whatever numbers were filled in.</summary>
    private static List<ProblemRow> ProblemRows(IEnumerable<Observation> observations, bool perCheck) =>
        [.. observations.GroupBy(o => (Check: perCheck ? o.Check.Id : "", o.Check.Outcome, Text: Words.Line(o.Check.Summary.Key, 160)))
            .Select(g => new ProblemRow(CheckIds(g), g.Key.Outcome, g.First().Check.Summary, Packages(g), DeviceCount(g), Ordered(g.Select(o => o.Run))))
            .OrderByDescending(p => p.Devices).ThenByDescending(p => p.Packages).ThenBy(p => p.Outcome != CheckOutcome.Failed).ThenBy(p => p.Checks[0], StringComparer.Ordinal).ThenBy(p => p.Text.Key, StringComparer.Ordinal)];

    /// <summary>From the newest package of each device that has a list of readings.</summary>
    private static List<SensorRow> SensorRows(List<StoredRun> runs)
    {
        var lists = runs.Where(r => r.Run.System.Sensors.Count > 0).GroupBy(r => r.Device).Select(g => g.OrderByDescending(r => r.Run.StartedUtc).ThenBy(r => r.Fingerprint, StringComparer.Ordinal).First().Run.System.Sensors).ToList();
        static bool Works(SensorFacts s) => s is { Missing: null, Count: > 0 };
        return [.. Enum.GetValues<SensorRole>().Where(r => r != SensorRole.None).Select(role =>
        {
            // A list that does not mention a reading at all says nothing about it.
            var stated = lists.Select(l => l.Where(s => s.Role == role).ToList()).Where(l => l.Count > 0).ToList();
            var works = stated.Where(l => l.Exists(Works)).ToList();
            return new SensorRow(role, new Share(works.Count, stated.Count, stated.Count),
                [.. works.SelectMany(l => l.Where(s => Works(s) && s.Provider is not null).Select(s => Words.Line(s.Provider, 40)).Distinct()).CountBy(p => p).Select(p => (p.Key, p.Value)).OrderByDescending(p => p.Value).ThenBy(p => p.Key, StringComparer.Ordinal)],
                [.. stated.Where(l => !l.Exists(Works)).SelectMany(l => l.Select(s => s.Missing).OfType<UnavailableReason>().Distinct()).CountBy(r => r).Select(r => (r.Key, r.Value)).OrderByDescending(r => r.Value).ThenBy(r => r.Key)]);
        }).Where(r => r.Available.Whole > 0)];
    }

    private static PerformanceRow PerformanceOf(IGrouping<string, StoredRun> version)
    {
        var devices = version.GroupBy(r => r.Device).Select(g => g.OrderByDescending(r => r.Run.StartedUtc).ThenBy(r => r.Fingerprint, StringComparer.Ordinal).First().Run.Performance).ToList();
        var (packages, count) = (version.Count(), devices.Count);
        return new PerformanceRow(version.Key, count, packages, Spread.Of(devices.Select(p => p.Average(x => x.CpuPercent))), Spread.Of(devices.Select(p => p.Max(x => x.MemoryMegabytes))),
            new Share(version.Count(r => r.Run.Performance.Any(p => p.DroppedBlocks > 0)), packages, count), new Share(version.Count(r => r.Run.Performance.Any(p => p.Glitches > 0)), packages, count));
    }

    private static List<MeasureRow> MeasureRows(List<Observation> all) =>
        [.. all.GroupBy(o => o.Run.Version).SelectMany(v => Tally.Newest(v.Where(o => o.Check.Measurements.Count > 0)).SelectMany(o => o.Check.Measurements.Select(m => (o.Check, m)))
                .GroupBy(x => (x.Check.Group, x.Check.Id, Measure: x.m.Id, Unit: Words.Line(x.m.Unit, 12))).Select(g => (g.Key.Group, Row: new MeasureRow(v.Key, g.Key.Id, g.Key.Measure, g.Key.Unit, Spread.Of(g.Select(x => x.m.Value))))))
            .Where(m => m.Row.Values.Count > 0).OrderBy(m => m.Group).ThenBy(m => m.Row.Check, StringComparer.Ordinal).ThenBy(m => m.Row.Measure, StringComparer.Ordinal).ThenBy(m => m.Row.Version, VersionOrder).Select(m => m.Row)];

    private static int Packages(IEnumerable<Observation> o) => o.Select(x => x.Run.Fingerprint).Distinct().Count();
    private static int DeviceCount(IEnumerable<Observation> o) => o.Select(x => x.Device).Distinct().Count();
    private static List<string> CheckIds(IEnumerable<Observation> o) => [.. o.GroupBy(x => x.Check.Id).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).Select(g => g.Key)];
    private static List<string> Ordered(IEnumerable<StoredRun> runs) => [.. runs.Select(r => r.Version).Distinct().Order(VersionOrder)];

    /// <summary>0.9.0 before 0.12.0, and 0.13.0-beta before 0.13.0. What is no version comes first.</summary>
    public static IComparer<string> VersionOrder { get; } = Comparer<string>.Create((a, b) =>
    {
        var (x, y) = (VersionPattern().Match(a), VersionPattern().Match(b));
        if (!x.Success || !y.Success) return x.Success != y.Success ? x.Success ? 1 : -1 : string.CompareOrdinal(a, b);
        var (p, q) = (x.Groups[1].Value.Split('.').Select(int.Parse).ToArray(), y.Groups[1].Value.Split('.').Select(int.Parse).ToArray());
        for (var i = 0; i < Math.Max(p.Length, q.Length); i++)
            if ((i < p.Length ? p[i] : 0).CompareTo(i < q.Length ? q[i] : 0) is not 0 and var order) return order;
        var (s, t) = (x.Groups[2].Value, y.Groups[2].Value);
        return s.Length == 0 || t.Length == 0 ? t.Length.CompareTo(s.Length) : string.CompareOrdinal(s, t);
    });

    [GeneratedRegex(@"\A(\d{1,6}(?:\.\d{1,6}){1,3})(.*)\z")]
    private static partial Regex VersionPattern();
}
