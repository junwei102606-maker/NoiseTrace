using System.Text.Json;
using System.Text.Json.Serialization;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Sessions;
using NoiseTrace.Core.Signal;

namespace NoiseTrace.Evaluation;

/// <summary>
/// Keeps the measured features of a case on disk. Making the sound and measuring it takes far longer than the diagnosis, and
/// neither changes while the diagnosis is worked on. New builds of the cases or of the measurement get new files.
/// </summary>
internal sealed class SessionCache(string folder)
{
    private static readonly JsonSerializerOptions Json = new() { NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals, IncludeFields = true };
    /// <summary>
    /// Fingerprint of the sources that make the sound and measure it. The identity of the compiled modules is no use here: it
    /// changes with every commit and with every new type in a shared library.
    /// </summary>
    private static readonly Lazy<string> Sources = new(() =>
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "NoiseTrace.slnx"))) root = root.Parent;
        if (root is null) return Guid.NewGuid().ToString("N")[..12];
        using var hash = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
        string[] parts = ["evaluation/NoiseTrace.Evaluation.Cases", "evaluation/NoiseTrace.Evaluation.Blind", "evaluation/NoiseTrace.Evaluation.Locked", "evaluation/NoiseTrace.Evaluation.Everyday", "src/NoiseTrace.Dsp", "src/NoiseTrace.Simulation"];
        foreach (var file in parts.Select(p => Path.Combine(root.FullName, p)).Where(Directory.Exists).SelectMany(p => Directory.EnumerateFiles(p, "*.cs", SearchOption.AllDirectories))
                     .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")).Append(Path.Combine(root.FullName, "src/NoiseTrace.Core/Signal.cs")).Order(StringComparer.Ordinal))
            hash.AppendData(File.ReadAllBytes(file));
        return Convert.ToHexString(hash.GetHashAndReset())[..12];
    });

    private sealed record Entry(double Seconds, string? GuidedTestId, int SampleRate, FeatureSeries Features, SpectrogramSeries Spectrogram, EnvelopeSeries Envelope, TelemetrySeries Telemetry, IReadOnlyList<SessionSegment> Segments);

    public (SessionData Session, int SampleRate) Get(EvaluationCase c, Func<EvaluationCase, (SessionData Session, int SampleRate)> make)
    {
        var own = Path.Combine(folder, Sources.Value);
        var path = Path.Combine(own, string.Concat(c.Id.Select(x => char.IsLetterOrDigit(x) ? x : '_')) + ".json");
        if (File.Exists(path))
        {
            using var stream = File.OpenRead(path);
            var e = JsonSerializer.Deserialize<Entry>(stream, Json)!;
            var session = Measured(c, e.Seconds, e.GuidedTestId, e.Features, e.Spectrogram, e.Envelope, e.Telemetry, e.Segments);
            return (session, e.SampleRate);
        }
        var (made, rate) = make(c);
        Directory.CreateDirectory(own);
        // Several runs may need the same case at once.
        var part = $"{path}.{Environment.ProcessId}.tmp";
        using (var stream = File.Create(part))
            JsonSerializer.Serialize(stream, new Entry(made.Manifest.DurationSeconds, made.Manifest.GuidedTestId, rate, made.Features!, made.Spectrogram!, made.Envelope!, made.Telemetry, made.Segments), Json);
        try { File.Move(part, path, true); }
        catch (IOException) { File.Delete(part); } // another run was quicker
        return (made, rate);
    }

    /// <summary>The session as the diagnosis sees it. Nothing here may give the answer away: no case id, no description.</summary>
    public static SessionData Measured(EvaluationCase c, double seconds, string? guidedTestId, FeatureSeries features, SpectrogramSeries spectrogram, EnvelopeSeries envelope, TelemetrySeries telemetry, IReadOnlyList<SessionSegment> segments) => new()
    {
        Manifest = new SessionManifest
        {
            Id = Guid.NewGuid(), Name = "case", DurationSeconds = seconds, GuidedTestId = guidedTestId,
            Kind = c.IsSoundOnly ? SessionKind.ImportedAudio : segments.Count > 0 ? SessionKind.GuidedTest : SessionKind.FreeRecording,
            Origin = c.IsSoundOnly ? Core.DataOrigin.Imported : Core.DataOrigin.Simulated,
        },
        Features = features, Spectrogram = spectrogram, Envelope = envelope, Telemetry = telemetry, Segments = segments,
    };
}