using System.Globalization;
using System.Text.RegularExpressions;
using NoiseTrace.Core;
using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Localization;

namespace NoiseTrace.Verification.Packages;

/// <summary>
/// Builds the document of a package field by field from what is allowed. Nothing is copied as a whole and thinned out afterwards. Every text passes
/// the <see cref="PrivacyFilter"/>, every number is checked, every list has a limit.
/// </summary>
internal sealed partial class PackageWriter
{
    /// <summary>
    /// Technical facts that may go into a package. A check that writes a new one has to be entered here after somebody has made sure that it can
    /// never carry a name, a path or a number of a device; until then it is left out, and the preview says so. The three keys of
    /// <see cref="CheckResult.SensitiveFacts"/> depend on <see cref="PackageOptions.DeviceNames"/>.
    /// </summary>
    public static IReadOnlySet<string> AllowedFacts { get; } = new HashSet<string>
    {
        // sound
        "access", "effects", "form_factor", "format", "headphones", "microphone_format", "microphone_state", "rates_failing", "rates_working", "raw_mode", "sample_rates", "speaker_rate",
        // PC and sensors
        "administrator", "battery", "delay_seen_in", "estimated_times", "found", "missing", "noticed", "os_architecture", "process_architecture", "reacted", "silent_sources", "source", "sources", "window_hidden",
        // storage
        "different_part", "files_bad", "files_ok", "test_data",
        // phone: versions, kinds and states from fixed lists; its model is a device name and goes in only with those
        "capture_source", "emulator", "interruption", "phone_android", "phone_api", "phone_app", "phone_battery", "phone_buffer", "phone_client", "phone_input_delay", "phone_inputs", "phone_maker", "phone_paths",
        "phone_power_saving", "phone_state",
    };

    public const int MaxChecks = 200, MaxPerformance = 400, MaxMicrophones = 40, MaxSensors = 200, MaxTexts = 12, MaxMeasurements = 100, MaxBands = 64, MaxTones = 24;

    private readonly VerificationRun _run;
    private readonly PackageOptions _options;
    private readonly ILocalizer? _english;
    private readonly PrivacyFilter _filter;

    public PackageWriter(VerificationRun run, PackageOptions options, PrivateNames names, ILocalizer? english)
    {
        (_run, _options, _english) = (run, options, english);
        var hidden = new List<(string, string)>();
        if (!options.DeviceNames)
        {
            foreach (var microphone in run.System.Microphones)
                if (!string.IsNullOrWhiteSpace(microphone.Name)) hidden.AddRange(NameVariants.OfDevice(microphone.Name).Select(n => (n, "[device]")));
            foreach (var (key, value) in run.Checks.SelectMany(c => c.Facts))
                if (CheckResult.SensitiveFacts.Contains(key) && !string.IsNullOrWhiteSpace(value)) hidden.AddRange(NameVariants.OfDevice(value).Concat(NameVariants.OfProduct(value)).Select(n => (n, "[device]")));
        }
        if (!options.HardwareNames)
        {
            if (!string.IsNullOrWhiteSpace(run.System.CpuName)) hidden.AddRange(NameVariants.OfProduct(run.System.CpuName).Select(n => (n, "[processor]")));
            foreach (var name in run.System.GpuNames.Where(n => !string.IsNullOrWhiteSpace(n))) hidden.AddRange(NameVariants.OfProduct(name).Select(n => (n, "[graphics card]")));
        }
        _filter = new PrivacyFilter(names, hidden);
    }

    /// <summary>Facts that were left out because nobody has declared them harmless.</summary>
    public SortedSet<string> UnknownFacts { get; } = new(StringComparer.Ordinal);

    public PackageDocument Build(bool withAudio)
    {
        var run = new RunPart
        {
            Mode = _run.Mode.ToString(), StartedUtc = Hour(_run.StartedUtc), Seconds = Number(_run.Seconds, 1), AppVersion = VersionPattern().Match(_run.AppVersion).Value, Origin = _run.Origin.ToString(),
            Cancelled = _run.Cancelled, Interrupted = _run.Interrupted, Notes = _options.Notes ? Written(_run.Notes) : null, System = System(_run.System),
            Checks = [.. _run.Checks.Where(c => IdPattern().IsMatch(c.Id)).Take(MaxChecks).Select(Check)],
            Performance = [.. Thin(_run.Performance, MaxPerformance).Select(p => new[] { Number(p.Time, 1), Number(p.CpuPercent, 1), Number(p.MemoryMegabytes, 1), Number(p.DroppedBlocks), Number(p.Glitches) })],
            Noise = _run.Noise is { } noise ? Noise(noise) : null,
        };
        return new PackageDocument
        {
            Format = PackageDocument.FormatName, Version = $"{PackageDocument.Major}.{PackageDocument.Minor}", Fingerprint = "sha256:" + Convert.ToHexStringLower(PackageDocument.Hash(run)),
            Included = new IncludedPart(_options.HardwareNames, _options.DeviceNames, _options.Notes, withAudio), Run = run,
        };
    }

    private SystemPart System(SystemFacts s) => new()
    {
        Os = Text(s.OsVersion), Architecture = Text(s.Architecture), Runtime = Text(s.Runtime),
        Processor = _options.HardwareNames ? Text(s.CpuName) : null,
        GraphicsCards = _options.HardwareNames && s.GpuNames.Count > 0 ? [.. s.GpuNames.Take(8).Select(n => Text(n) ?? "")] : null,
        LogicalProcessors = Math.Clamp(s.LogicalProcessors, 0, 4096), MemoryGigabytes = s.MemoryMegabytes is > 0 and var megabytes ? (int)Math.Clamp((megabytes + 512) / 1024, 1, 1 << 20) : null,
        Battery = s.HasBattery, VirtualMachine = s.IsVirtualMachine, Administrator = s.IsElevated, Portable = s.IsPortable,
        Microphones = [.. s.Microphones.Take(MaxMicrophones).Select(m => new MicrophonePart
        {
            Name = _options.DeviceNames ? Text(m.Name) : null, FormFactor = Text(m.FormFactor), Default = m.IsDefault, Active = m.IsActive, Format = Text(m.MixFormat),
            SampleRates = [.. m.SampleRates.Where(r => r is > 0 and <= 1_000_000).Take(24)], Raw = m.Raw.ToString(), Effects = m.Effects.ToString(), Origin = m.Origin.ToString(),
        })],
        Sensors = [.. s.Sensors.Take(MaxSensors).Select(x => new SensorPart { Role = x.Role.ToString(), Hardware = x.Hardware.ToString(), Count = Math.Clamp(x.Count, 0, 10000), Provider = Text(x.Provider), Missing = x.Missing?.ToString() })],
    };

    private CheckPart Check(CheckResult c)
    {
        var facts = new Dictionary<string, string>();
        foreach (var (key, value) in c.Facts.OrderBy(f => f.Key, StringComparer.Ordinal))
        {
            if (CheckResult.SensitiveFacts.Contains(key) ? !_options.DeviceNames : !AllowedFacts.Contains(key))
            {
                if (!CheckResult.SensitiveFacts.Contains(key)) UnknownFacts.Add(key);
                continue;
            }
            if (Text(value) is { } text) facts[key] = text;
        }
        return new CheckPart
        {
            Id = c.Id, Group = c.Group.ToString(), Outcome = c.Outcome.ToString(), Origin = c.Origin.ToString(), Seconds = Number(c.Seconds, 1), Summary = Sentence(c.Summary),
            Causes = Sentences(c.Causes), Advice = Sentences(c.Advice), Facts = facts.Count > 0 ? facts : null, Error = c.Error is { } e ? Text(ErrorPattern().Match(e).Value) : null,
            Measurements = [.. c.Measurements.Where(m => IdPattern().IsMatch(m.Id)).Take(MaxMeasurements).Select(m => new MeasurementPart { Id = m.Id, Value = Finite(m.Value, 4), Unit = Text(m.Unit) })],
        };
    }

    private NoisePart Noise(NoiseObservation n) => new()
    {
        Suspicion = n.Suspicion.ToString(), CustomText = _options.Notes ? Written(n.CustomText) : null, DiagnosedUtc = n.DiagnosedUtc is { } at ? Hour(at) : null,
        Diagnosis = n.Diagnosis is not { } d ? null : new DiagnosisPart
        {
            Headline = Sentence(d.Headline), State = d.State.ToString(), Confidence = d.Confidence.ToString(),
            Traits = [.. Enum.GetValues<SoundTraits>().Where(t => t != SoundTraits.None && d.Traits.HasFlag(t)).Select(t => t.ToString())],
            Sources = [.. d.Sources.Take(10).Select(s => new SourcePart(s.Source.ToString(), s.Support.ToString()))],
            Tones = [.. d.Tones.Where(t => double.IsFinite(t.Hz + t.LevelDb + t.ProminenceDb + t.ShareOfTime)).Take(MaxTones).Select(t => new TonePart(Number(t.Hz, 1), Number(t.LevelDb, 1), Number(t.ProminenceDb, 1), Number(t.ShareOfTime, 3)))],
            BandCentersHz = [.. d.BandCentersHz.Take(MaxBands).Select(b => Number(b, 1))],
            BandLevels = d.BandLevels.Where(b => IdPattern().IsMatch(b.Key)).Take(12).ToDictionary(b => b.Key, b => b.Value.Take(MaxBands).Select(l => Finite(l, 1)).ToArray()),
        },
        Feedback = n.Feedback is not { } f ? null : new FeedbackPart
        {
            Verdict = f.Verdict.ToString(), ActualSource = f.ActualSource?.ToString(), Evidence = f.Evidence.ToString(), GivenUtc = Hour(f.GivenUtc),
            ActualText = _options.Notes ? Written(f.ActualText) : null, EvidenceText = _options.Notes ? Written(f.EvidenceText) : null,
        },
    };

    // ------------------------------------------------------------------ single values

    private string? Text(string? value) => _filter.Machine(value) is { Length: > 0 } text ? text : null;
    private string? Written(string? value) => _filter.Written(value) is { Length: > 0 } text ? text : null;

    private List<TextPart>? Sentences(IReadOnlyList<LocalizedText> texts) => texts.Count == 0 ? null : [.. texts.Take(MaxTexts).Select(Sentence).OfType<TextPart>()];

    /// <summary>The key says what kind of sentence it is; what was filled in may contain anything and is filtered.</summary>
    private TextPart? Sentence(LocalizedText text)
    {
        if (text.IsEmpty) return null;
        if (text.IsLiteral) return new TextPart { Key = "=", En = Text(text.Key[1..]) };
        if (!KeyPattern().IsMatch(text.Key)) return null;
        var clean = new LocalizedText { Key = text.Key, Args = [.. text.Args.Take(MaxTexts).Select(Argument)] };
        return new TextPart { Key = clean.Key, Args = clean.Args.Count > 0 ? [.. clean.Args] : null, En = _english is null ? null : English(clean) };
    }

    private string English(LocalizedText text) => _filter.Machine(_english!.Resolve(text), 1000);

    /// <summary>An argument is a value, or another sentence with values of its own.</summary>
    private string Argument(string argument)
    {
        if (LocalizedText.ParseArgument(argument) is not { } nested) return _filter.Machine(argument);
        if (nested.IsLiteral) return _filter.Machine(nested.Key[1..]);
        if (!KeyPattern().IsMatch(nested.Key)) return "";
        return new LocalizedText("x", new LocalizedText { Key = nested.Key, Args = [.. nested.Args.Take(MaxTexts).Select(Argument)] }).Args[0];
    }

    /// <summary>The date with the hour, in universal time: enough to tell versions of Windows and drivers apart, too little to look for in a log.</summary>
    internal static string Hour(DateTimeOffset time) => time.UtcDateTime.ToString("yyyy-MM-dd'T'HH'Z'", CultureInfo.InvariantCulture);

    private static double? Finite(double value, int digits) => double.IsFinite(value) && Math.Abs(value) <= PackageReader.LargestNumber ? Math.Round(value, digits) + 0.0 : null;
    private static double Number(double value, int digits = 0) => Finite(value, digits) ?? 0;

    /// <summary>Evenly thinned, with the first and the last one.</summary>
    private static IEnumerable<T> Thin<T>(IReadOnlyList<T> values, int most) =>
        values.Count <= most ? values : Enumerable.Range(0, most).Select(i => values[(int)((long)i * (values.Count - 1) / (most - 1))]);

    [GeneratedRegex(@"\A[a-z0-9][a-z0-9_.\-]{0,79}\z")]
    internal static partial Regex IdPattern();

    [GeneratedRegex(@"\A[A-Za-z][A-Za-z0-9_\-]*(?:\.[A-Za-z0-9_\-]+){1,10}\z")]
    internal static partial Regex KeyPattern();

    [GeneratedRegex(@"\A\d{1,4}(?:\.\d{1,5}){1,3}(?:-[A-Za-z0-9.]{1,20})?")]
    private static partial Regex VersionPattern();

    /// <summary>"IOException 0x80070070", several with " / " between them, or "AudioIssue DeviceUnplugged". Whatever follows is a message and stays out.</summary>
    [GeneratedRegex(@"\A(?:AudioIssue [A-Za-z]{1,40}\b|[A-Za-z][A-Za-z0-9]{0,80}(?:Exception|Error)\b(?: 0x[0-9A-Fa-f]{1,8}\b)?(?: / [A-Za-z][A-Za-z0-9]{0,80}(?:Exception|Error)\b(?: 0x[0-9A-Fa-f]{1,8}\b)?){0,4})")]
    private static partial Regex ErrorPattern();
}
