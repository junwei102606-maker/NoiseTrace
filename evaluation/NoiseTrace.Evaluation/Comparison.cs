using System.Text;

namespace NoiseTrace.Evaluation;

/// <summary>
/// Versions on the same cases. Every row shows both numbers with their denominators, the difference in percentage points with its interval, how many cases
/// could be compared, and how much the difference is worth. Improvements and setbacks are treated alike.
/// </summary>
internal static class Comparison
{
    internal sealed record Row(ResultWriter.Measure Measure, PairedResult Result, string OldRule);

    /// <summary>The measures file of one version. Files written before 0.12.0 have no column for the groups.</summary>
    internal sealed record Table(string[] Measures, IReadOnlyDictionary<string, (string Kind, string Cluster, string[] Cells)> Cases)
    {
        public static Table Read(string path)
        {
            var lines = File.ReadAllLines(path);
            var header = lines[0].Split(';');
            var start = header.Length > 2 && header[2] == "cluster" ? 3 : 2;
            return new Table(header[start..], lines.Skip(1).Where(l => l.Length > 0).Select(l => l.Split(';')).ToDictionary(r => r[0], r => (r[1], start == 3 ? r[2] : r[0], r[start..]), StringComparer.Ordinal));
        }
    }

    public static IReadOnlyList<(string Kind, IReadOnlyList<Row> Rows)> Compare(Table older, Table newer)
    {
        var measures = ResultWriter.AllMeasures().ToDictionary(m => ResultWriter.ColumnName(m));
        var result = new List<(string, IReadOnlyList<Row>)>();
        foreach (var kind in newer.Cases.Values.Select(c => c.Kind).Distinct())
        {
            var ids = newer.Cases.Where(c => c.Value.Kind == kind).Select(c => c.Key).Union(older.Cases.Where(c => c.Value.Kind == kind).Select(c => c.Key)).ToList();
            var rows = new List<(ResultWriter.Measure Measure, PairedResult Result, string OldRule)>();
            for (var now = 0; now < newer.Measures.Length; now++)
            {
                if (!measures.TryGetValue(newer.Measures[now], out var m) || Array.IndexOf(older.Measures, newer.Measures[now]) is not (>= 0 and var then)) continue;
                var pairs = ids.Select(id =>
                {
                    var (a, b) = (older.Cases.TryGetValue(id, out var x), newer.Cases.TryGetValue(id, out var y));
                    return new PairedCase(id, b ? y.Cluster : x.Cluster, a ? Share.Parse(x.Cells[then]) : null, b ? Share.Parse(y.Cells[now]) : null);
                }).ToList();
                if (pairs.All(p => p.Then is not { Applies: true } && p.Now is not { Applies: true })) continue;
                rows.Add((m, PairedStatistics.Compare(pairs, m.Good, m.DependsOnAnswer), OldRule(pairs, m.Good)));
            }
            // Whoever names more parts is more likely to have the right one among them. That is no improvement of the diagnosis by itself.
            if (rows.FindIndex(r => r.Measure.Name == ResultWriter.CoverageName) is >= 0 and var cover && rows.Find(r => r.Measure.Name == ResultWriter.CandidatesName).Result is { } many
                && many.Then.Applies && many.Now.Rate > 1.25 * many.Then.Rate && rows[cover].Result.Direction == Direction.Better)
                rows[cover] = rows[cover] with { Result = rows[cover].Result with { Reason = $"names {many.Now.Rate:0.0} instead of {many.Then.Rate:0.0} candidates per report, which raises this by itself" } };
            var corrected = PairedStatistics.Correct([.. rows.Select(r => r.Result)]);
            result.Add((kind, [.. rows.Select((r, i) => new Row(r.Measure, corrected[i], r.OldRule))]));
        }
        return result;
    }

    public static string Markdown(string older, string newer, string set)
    {
        var text = new StringBuilder();
        Write(text, Compare(Table.Read(Measures(older, set)), Table.Read(Measures(newer, set))));
        return text.ToString();
    }

    /// <summary>Several versions side by side, then the newest against each of the others, then what the corrected rules changed.</summary>
    public static string History(string set, IReadOnlyList<(string Version, string Folder)> versions)
    {
        var tables = versions.Select(v => (v.Version, Table: Table.Read(Measures(v.Folder, set)))).ToList();
        var text = new StringBuilder();
        text.AppendLine($"# Versions {string.Join(", ", versions.Select(v => v.Version))} on the set \"{set}\"").AppendLine();
        text.AppendLine(HowToRead).AppendLine();
        var measures = ResultWriter.AllMeasures().ToList();
        foreach (var kind in tables[^1].Table.Cases.Values.Select(c => c.Kind).Distinct())
        {
            text.AppendLine($"## {Kind(kind)}: all versions").AppendLine().AppendLine($"| Measure | {string.Join(" | ", versions.Select(v => v.Version))} |").AppendLine("|---|" + string.Concat(versions.Select(_ => "---|")));
            foreach (var m in measures)
            {
                var totals = tables.Select(t => Array.IndexOf(t.Table.Measures, ResultWriter.ColumnName(m)) is >= 0 and var c
                    ? t.Table.Cases.Values.Where(x => x.Kind == kind).Select(x => Share.Parse(x.Cells[c])).Aggregate(default(Share), (a, b) => a + b) : default).ToList();
                if (totals.TrueForAll(t => !t.Applies)) continue;
                text.AppendLine($"| {m.Name}{(m.DependsOnAnswer ? " ¹" : "")} | {string.Join(" | ", totals.Select(t => Amount(t, m)))} |");
            }
            text.AppendLine();
        }
        var changes = new StringBuilder();
        foreach (var (version, table) in tables.SkipLast(1))
        {
            var compared = Compare(table, tables[^1].Table);
            text.AppendLine($"# {version} → {versions[^1].Version}").AppendLine();
            Write(text, compared);
            Effect(changes, $"{version} → {versions[^1].Version}", compared);
        }
        if (tables.Count > 2) Effect(changes, $"{tables[^3].Version} → {tables[^2].Version}", Compare(tables[^3].Table, tables[^2].Table));
        text.AppendLine("# What the corrected rules change").AppendLine().AppendLine(
            "The numbers of each version are the same under both rules. What differs is the word in the last column of the comparison. The old rule counted a case to which a measure does not apply as a miss and called any "
            + "difference in the number of cases an improvement or a setback.").AppendLine();
        text.Append(changes.Length == 0 ? "No row changes." : changes.ToString());
        return text.ToString();
    }

    private const string HowToRead = """
        ¹ The answers decide which cases count ("of all headlines that name a part"), so the versions have different denominators.

        - **Change** is the difference of the two rates in percentage points with its 95 % interval, whatever the number of cases below them.
        - **Compared** says to how many cases the measure applies in both versions, and in only one of them. Cases that one version was not run on are left out.
        - **p** comes from swapping the two versions case by case (paired randomisation test; the exact sign test where the denominators are fixed). For ¹ the cases are
          also drawn anew, and the larger value counts. Cases made of the same recording, or of recordings by the same person, stay together and count as one observation.
        - **supported**: unlikely by chance also after allowing for all rows of the table (share of false finds below 5 %). **hint**: unlikely by chance only when
          looked at alone. **observed**: a difference in these cases that chance produces easily. **too few**: fewer than ten cases in one version. **not
          comparable**: the numbers do not describe the same thing.
        """;

    private static void Write(StringBuilder text, IReadOnlyList<(string Kind, IReadOnlyList<Row> Rows)> tables)
    {
        foreach (var (kind, rows) in tables)
        {
            var any = rows.Count > 0 ? rows[0].Result : null;
            text.AppendLine($"### {Kind(kind)}").AppendLine();
            if (any is { MissingThen: > 0 } or { MissingNow: > 0 }) text.AppendLine($"{any.Common} cases were run with both versions; {any.MissingThen} are missing in the older one and {any.MissingNow} in the newer one.").AppendLine();
            text.AppendLine("| Measure | Older | Newer | Change | Compared | p | Result |").AppendLine("|---|---|---|---|---|---|---|");
            foreach (var row in rows)
                text.AppendLine($"| {row.Measure.Name}{(row.Measure.DependsOnAnswer ? " ¹" : "")} | {Amount(row.Result.Then, row.Measure)} | {Amount(row.Result.Now, row.Measure)} | {Change(row)} | {Compared(row)} | {Chance(row.Result.P)} | {Words(row)} |");
            text.AppendLine();
        }
    }

    private static void Effect(StringBuilder text, string title, IReadOnlyList<(string Kind, IReadOnlyList<Row> Rows)> tables)
    {
        var rows = tables.SelectMany(t => t.Rows.Select(r => (t.Kind, Row: r))).Where(r => r.Row.OldRule != Bare(r.Row.Result)).ToList();
        if (rows.Count == 0) return;
        text.AppendLine($"## {title}").AppendLine().AppendLine("| Cases | Measure | Older | Newer | Old rule said | Now |").AppendLine("|---|---|---|---|---|---|");
        foreach (var (kind, row) in rows) text.AppendLine($"| {Kind(kind)} | {row.Measure.Name}{(row.Measure.DependsOnAnswer ? " ¹" : "")} | {Amount(row.Result.Then, row.Measure)} | {Amount(row.Result.Now, row.Measure)} | {row.OldRule} | {Words(row)} |");
        text.AppendLine();
    }

    /// <summary>The comparison of 0.10.0 and 0.11.0, kept to show what its mistake did: whatever is not a hit counts as a miss.</summary>
    private static string OldRule(IReadOnlyList<PairedCase> pairs, bool? good)
    {
        var common = pairs.Where(p => p.Then is not null && p.Now is not null).ToList();
        static bool Hit(Share? s) => s is { Applies: true, Rate: >= 1 };
        var gained = common.Count(p => !Hit(p.Then) && Hit(p.Now));
        var lost = common.Count(p => Hit(p.Then) && !Hit(p.Now));
        return gained == lost ? "none" : good is null ? "–" : gained > lost == good ? "better" : "worse";
    }

    private static string Bare(PairedResult r) => r.Backing == Backing.NotComparable ? "not comparable" : r.Direction switch { Direction.Better => "better", Direction.Worse => "worse", Direction.None => "none", _ => "–" };

    private static string Words(Row row)
    {
        var r = row.Result;
        if (r.Backing == Backing.NotComparable) return $"not comparable: {r.Reason}";
        var way = r.Direction switch { Direction.Better => "better", Direction.Worse => "worse", Direction.Higher => "higher", Direction.Lower => "lower", _ => "no difference" };
        var text = r.Backing switch
        {
            Backing.Supported => $"**{way}**, supported", Backing.Hint => $"{way}, hint", Backing.Observed => $"{way}, observed", Backing.TooFew => r.Direction == Direction.None ? "too few cases" : $"too few cases ({way} here)", _ => way,
        };
        if (r.CountGoesTheOtherWay) text += r.Direction == Direction.Better ? "; the rate is better although there are more of them in number" : "; the rate is worse although there are fewer of them in number";
        return r.Reason is null ? text : $"{text} ({r.Reason})";
    }

    private static string Change(Row row)
    {
        var r = row.Result;
        if (!double.IsFinite(r.Difference)) return "–";
        var (scale, format) = row.Measure.IsAverage ? (1.0, "+0.0;−0.0;0") : (100.0, "+0;−0;0");
        string F(double v) => (v * scale).ToString(format);
        return $"{F(r.Difference)}{(double.IsFinite(r.Low) ? $" ({F(r.Low)} to {F(r.High)})" : "")}";
    }

    private static string Compared(Row row)
    {
        var r = row.Result;
        var cases = row.Measure.DependsOnAnswer ? $"{r.InBoth} in both, {r.OnlyThen} only older, {r.OnlyNow} only newer" : $"{r.InBoth}: {r.Gained} gained, {r.Lost} lost";
        return r.Clusters < r.InBoth + r.OnlyThen + r.OnlyNow ? $"{cases}; {r.Clusters} independent" : cases;
    }

    private static string Chance(double p) => !double.IsFinite(p) ? "" : p < 0.001 ? "< 0.001" : p.ToString("0.000");
    private static string Amount(Share s, ResultWriter.Measure m) => !s.Applies ? "–" : m.IsAverage ? $"{s.Rate:0.0} ({s.Of:0} cases)" : $"{s.Hits:0} of {s.Of:0} ({100 * s.Rate:0} %)";
    private static string Kind(string kind) => kind switch
    {
        nameof(EvidenceKind.Simulated) => "Simulated sound and sensors", nameof(EvidenceKind.Hybrid) => "Real recordings with invented sensor values",
        nameof(EvidenceKind.ProcessedAudio) => "Real recordings made harder", _ => "Real recordings without sensor values",
    };
    private static string Measures(string folder, string set) => Path.Combine(folder, set + ".measures.csv");
}
