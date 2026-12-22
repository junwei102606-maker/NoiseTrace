using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace NoiseTrace.Verification.Packages;

// verification.json, member by member as docs/VERIFY_FORMAT.md describes it. Only what is written down here can get into a package: a field that is
// added to VerificationRun later stays out until somebody decides otherwise. Values of lists are names and are read as text, so that a value a newer
// version has added does not make the whole file unreadable.

internal sealed record PackageDocument
{
    public const string FormatName = "ntverify";
    public const int Major = 1, Minor = 0;

    public string? Format { get; init; }
    public string? Version { get; init; }
    public string? Fingerprint { get; init; }
    public IncludedPart? Included { get; init; }
    public RunPart? Run { get; init; }

    public static JsonSerializerOptions Json { get; } = new()
    {
        WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, MaxDepth = 16, AllowDuplicateProperties = false,
    };

    public byte[] ToBytes() => JsonSerializer.SerializeToUtf8Bytes(this, Json);

    /// <summary>
    /// SHA-256 over what was measured, in the simple form docs/VERIFY_FORMAT.md describes. Names, notes and feedback do not count: the same run gives
    /// the same value whatever the user allowed, and also after he has changed his feedback.
    /// </summary>
    public static byte[] Hash(RunPart run)
    {
        var text = new StringBuilder("ntverify 1\n");
        void Line(params ReadOnlySpan<string?> parts) => text.Append(string.Join(' ', parts!)).Append('\n');
        Line(run.Mode, run.AppVersion, run.Origin, run.StartedUtc, N(run.Seconds));
        foreach (var check in run.Checks ?? [])
        {
            if (check.Id == "noise.feedback") continue;
            Line(check.Id, check.Outcome, check.Origin);
            foreach (var m in check.Measurements ?? []) Line(m.Id, m.Value is { } v ? N(v) : "-");
        }
        foreach (var point in run.Performance ?? []) Line([.. point.Select(N)]);
        foreach (var (condition, levels) in (run.Noise?.Diagnosis?.BandLevels ?? []).OrderBy(b => b.Key, StringComparer.Ordinal)) Line([condition, .. levels.Select(l => l is { } v ? N(v) : "-")]);
        return SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString()));

        static string N(double value) => value.ToString("R", CultureInfo.InvariantCulture);
    }
}

/// <summary>What the user allowed.</summary>
internal sealed record IncludedPart(bool HardwareNames, bool DeviceNames, bool Notes, bool Audio);

internal sealed record RunPart
{
    public string? Mode { get; init; }
    /// <summary>"2026-12-21T14Z": the hour, nothing more exact.</summary>
    public string? StartedUtc { get; init; }
    public double Seconds { get; init; }
    public string? AppVersion { get; init; }
    public string? Origin { get; init; }
    public bool Cancelled { get; init; }
    public bool Interrupted { get; init; }
    public string? Notes { get; init; }
    public SystemPart? System { get; init; }
    public List<CheckPart>? Checks { get; init; }
    /// <summary>Per point: seconds since the start, percent of a processor core, megabytes, lost blocks, interruptions.</summary>
    public List<double[]>? Performance { get; init; }
    public NoisePart? Noise { get; init; }
}

internal sealed record SystemPart
{
    public string? Os { get; init; }
    public string? Architecture { get; init; }
    public string? Runtime { get; init; }
    public string? Processor { get; init; }
    public List<string>? GraphicsCards { get; init; }
    public int LogicalProcessors { get; init; }
    public int? MemoryGigabytes { get; init; }
    public bool Battery { get; init; }
    public bool VirtualMachine { get; init; }
    public bool Administrator { get; init; }
    public bool Portable { get; init; }
    public List<MicrophonePart>? Microphones { get; init; }
    public List<SensorPart>? Sensors { get; init; }
}

internal sealed record MicrophonePart
{
    public string? Name { get; init; }
    public string? FormFactor { get; init; }
    public bool Default { get; init; }
    public bool Active { get; init; }
    public string? Format { get; init; }
    public List<int>? SampleRates { get; init; }
    public string? Raw { get; init; }
    public string? Effects { get; init; }
    public string? Origin { get; init; }
}

internal sealed record SensorPart
{
    public string? Role { get; init; }
    public string? Hardware { get; init; }
    public int Count { get; init; }
    public string? Provider { get; init; }
    public string? Missing { get; init; }
}

/// <summary>A sentence: its key in the tables of NoiseTrace, what is filled in, and how it reads in English.</summary>
internal sealed record TextPart
{
    public string? Key { get; init; }
    public List<string>? Args { get; init; }
    public string? En { get; init; }
}

internal sealed record CheckPart
{
    public string? Id { get; init; }
    public string? Group { get; init; }
    public string? Outcome { get; init; }
    public string? Origin { get; init; }
    public double Seconds { get; init; }
    public TextPart? Summary { get; init; }
    public List<TextPart>? Causes { get; init; }
    public List<TextPart>? Advice { get; init; }
    public List<MeasurementPart>? Measurements { get; init; }
    public Dictionary<string, string>? Facts { get; init; }
    public string? Error { get; init; }
}

/// <summary>Without a value when nothing could be measured.</summary>
internal sealed record MeasurementPart
{
    public string? Id { get; init; }
    public double? Value { get; init; }
    public string? Unit { get; init; }
}

internal sealed record NoisePart
{
    public string? Suspicion { get; init; }
    public string? CustomText { get; init; }
    public string? DiagnosedUtc { get; init; }
    public DiagnosisPart? Diagnosis { get; init; }
    public FeedbackPart? Feedback { get; init; }
}

internal sealed record DiagnosisPart
{
    public TextPart? Headline { get; init; }
    public string? State { get; init; }
    public string? Confidence { get; init; }
    public List<string>? Traits { get; init; }
    public List<SourcePart>? Sources { get; init; }
    public List<TonePart>? Tones { get; init; }
    public List<double>? BandCentersHz { get; init; }
    public Dictionary<string, double?[]>? BandLevels { get; init; }
}

internal sealed record SourcePart(string? Source, string? Support);

internal sealed record TonePart(double Hz, double LevelDb, double ProminenceDb, double ShareOfTime);

internal sealed record FeedbackPart
{
    public string? Verdict { get; init; }
    public string? ActualSource { get; init; }
    public string? ActualText { get; init; }
    public string? Evidence { get; init; }
    public string? EvidenceText { get; init; }
    public string? GivenUtc { get; init; }
}
