using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;
using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Audio;

namespace NoiseTrace.Evaluation;

/// <summary>One entry of <c>evaluation/real-audio/catalogue.json</c> (only the fields used here).</summary>
public sealed record RealAudioEntry
{
    public required string Id { get; init; }
    public required string File { get; init; }
    public required string Category { get; init; }
    public required string Title { get; init; }
    public required string Author { get; init; }
    public required string Split { get; init; }
    public required string LabelReliability { get; init; }
    public string LabelReason { get; init; } = "";
    public string[] Character { get; init; } = [];
    public string[] AlsoAcceptable { get; init; } = [];
    public string[] Sources { get; init; } = [];
    public string? Description { get; init; }
    /// <summary>Circumstances for separate counting, see <see cref="EvaluationCase.Conditions"/>.</summary>
    public string[] Conditions { get; init; } = [];
    /// <summary>Uploader or data set. Recordings of the same origin are not independent of each other. Only entries since 0.11.0 have it.</summary>
    public string? Origin { get; init; }
    /// <summary>See <see cref="EvaluationCase.Unusual"/>.</summary>
    public bool? Unusual { get; init; }
}

/// <summary>
/// The library of real recordings on disk. The recordings are not part of the repository; without them there simply are no
/// cases that need them.
/// </summary>
public sealed class RealAudioLibrary
{
    private static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true };
    private readonly ConcurrentDictionary<string, WeakReference<Tuple<float[], int>>> _cache = new();
    private readonly string _folder;

    private RealAudioLibrary(string folder, IReadOnlyList<RealAudioEntry> entries)
    {
        _folder = folder;
        Entries = entries;
    }

    /// <summary>Entries whose sound file exists on this machine.</summary>
    public IReadOnlyList<RealAudioEntry> Entries { get; }

    private sealed record Catalogue
    {
        public RealAudioEntry[] Recordings { get; init; } = [];
    }

    public static RealAudioLibrary Open()
    {
        var folder = Find();
        if (folder is null) return new RealAudioLibrary("", []);
        var catalogue = JsonSerializer.Deserialize<Catalogue>(System.IO.File.ReadAllText(Path.Combine(folder, "catalogue.json")), Options);
        return new RealAudioLibrary(folder, [.. (catalogue?.Recordings ?? []).Where(e => System.IO.File.Exists(WavPath(folder, e)))]);
    }

    private static string? Find()
    {
        var set = Environment.GetEnvironmentVariable("NOISETRACE_REAL_AUDIO");
        if (!string.IsNullOrWhiteSpace(set)) return System.IO.File.Exists(Path.Combine(set, "catalogue.json")) ? set : null;
        for (var d = new DirectoryInfo(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? AppContext.BaseDirectory); d is not null; d = d.Parent)
        {
            var candidate = Path.Combine(d.FullName, "evaluation", "real-audio");
            if (System.IO.File.Exists(Path.Combine(candidate, "catalogue.json"))) return candidate;
        }
        return null;
    }

    /// <summary>Decoded mono copies made by <c>convert.py</c> from the downloaded originals.</summary>
    private static string WavPath(string folder, RealAudioEntry e) => Path.Combine(folder, "files", "wav", e.Id + ".wav");

    public RealAudioEntry? Get(string id) => Entries.FirstOrDefault(e => e.Id == id);

    /// <summary>The recording as mono samples. Do not modify the array.</summary>
    public (float[] Samples, int SampleRate) Load(string id)
    {
        if (_cache.TryGetValue(id, out var weak) && weak.TryGetTarget(out var hit)) return (hit.Item1, hit.Item2);
        using var reader = new WavReader(WavPath(_folder, Get(id) ?? throw new FileNotFoundException(id)));
        var loaded = Tuple.Create(reader.ReadToEnd(), reader.SampleRate);
        _cache[id] = new WeakReference<Tuple<float[], int>>(loaded);
        return (loaded.Item1, loaded.Item2);
    }
}

/// <summary>Real recordings as they are, without any sensor values.</summary>
public static class RealAudioCases
{
    /// <param name="part">Value of "split" in the catalogue: "dev", "former-test" (the locked set of 0.10.0) or "locked".</param>
    public static IEnumerable<EvaluationCase> All(RealAudioLibrary library, string part, DataSplit split)
    {
        foreach (var e in library.Entries.Where(e => e.Split == part))
        {
            var entry = e;
            yield return new EvaluationCase
            {
                Id = "real-" + e.Id, Kind = EvidenceKind.RealAudio, Split = split,
                Group = Group(e.Category),
                Description = $"{e.Title} ({e.Category})",
                // Without sensor values nobody can tell which part of which PC it was, whatever the title says.
                Expected = ExpectedAnswer.Undetermined,
                TrueSources = Parse<NoiseSource>(e.Sources),
                Character = Flags(e.Character), AlsoAcceptable = Flags(e.AlsoAcceptable),
                LabelReliability = $"{e.LabelReliability}: {e.LabelReason}", Conditions = e.Conditions,
                Recordings = [e.Id], Unusual = e.Unusual,
                Render = () =>
                {
                    var (samples, rate) = library.Load(entry.Id);
                    return new CaseRecording { Audio = (float[])samples.Clone(), SampleRate = rate };
                },
            };
        }
    }

    private static CaseGroup Group(string category) => category switch
    {
        "normal-pc" or "server-room" => CaseGroup.Normal,
        "environment" => CaseGroup.Environment,
        "other-electronics" => CaseGroup.UnknownSound,
        _ => CaseGroup.SingleSource,
    };

    private static T[] Parse<T>(string[] names) where T : struct, Enum => Array.ConvertAll(names, Enum.Parse<T>);

    private static SoundCharacter Flags(string[] names) => Parse<SoundCharacter>(names).Aggregate(SoundCharacter.None, (a, b) => a | b);
}
