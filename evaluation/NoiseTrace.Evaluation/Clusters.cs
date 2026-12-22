using System.Text.RegularExpressions;

namespace NoiseTrace.Evaluation;

/// <summary>
/// Which cases are not independent of each other: those made of the same recording, of recordings by the same person or of one data set, and
/// demonstration PCs that differ in the random seed only.
/// </summary>
internal static partial class Clusters
{
    public static IReadOnlyList<string> Of(IReadOnlyList<EvaluationCase> cases, Func<string, string?>? originOf = null)
    {
        originOf ??= Origins();
        var parent = new Dictionary<string, string>(StringComparer.Ordinal);
        string Root(string x)
        {
            if (!parent.TryGetValue(x, out var up) || up == x) return x;
            return parent[x] = Root(up);
        }
        void Join(string a, string b)
        {
            (a, b) = (Root(a), Root(b));
            // The smaller name wins, so that the result does not depend on the order of the cases.
            if (string.CompareOrdinal(a, b) > 0) (a, b) = (b, a);
            parent[a] = a;
            parent[b] = a;
        }
        var first = new string[cases.Count];
        for (var i = 0; i < cases.Count; i++)
        {
            string[] names = [.. Recordings(cases[i]).Select(r => "origin:" + (originOf(r) ?? r))];
            first[i] = names.Length > 0 ? names[0] : Alone(cases[i].Id);
            for (var k = 1; k < names.Length; k++) Join(names[0], names[k]);
        }
        return [.. first.Select(Root)];
    }

    /// <summary>"periodic-tick/late/42" is the same PC as "periodic-tick/late/43".</summary>
    private static string Alone(string id) => id.Count(c => c == '/') >= 1 && int.TryParse(id[(id.LastIndexOf('/') + 1)..], out _) ? id[..id.LastIndexOf('/')] : id;

    /// <summary>Older hybrid cases name their recordings at the end of the description only.</summary>
    private static IReadOnlyList<string> Recordings(EvaluationCase c) => c.Recordings.Count > 0 ? c.Recordings
        : c.Kind is EvidenceKind.Hybrid or EvidenceKind.ProcessedAudio && AtTheEnd().Match(c.Description) is { Success: true } m ? m.Groups[1].Value.Split(", ") : [];

    private static Func<string, string?> Origins()
    {
        var known = RealAudioLibrary.Open().Entries.ToDictionary(e => e.Id, e => e.Origin ?? e.Author, StringComparer.Ordinal);
        return id => known.GetValueOrDefault(id);
    }

    [GeneratedRegex(@"\[([a-z0-9-]+(?:, [a-z0-9-]+)*)\]$")]
    private static partial Regex AtTheEnd();
}
