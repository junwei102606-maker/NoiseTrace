using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using NoiseTrace.Core;
using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Localization;
using NoiseTrace.Core.Sessions;
using NoiseTrace.Reporting.Text;

namespace NoiseTrace.Reporting;

/// <summary>
/// Facts about the machine the export runs on that have to be scrubbed from free text. Tests (and callers exporting
/// data recorded by someone else) supply their own; <see cref="Current"/> reads the running process.
/// </summary>
public sealed record RedactionEnvironment
{
    /// <summary>Account name of the current user.</summary>
    public string? UserName { get; init; }
    /// <summary>Network name of the computer (machine identity).</summary>
    public string? MachineName { get; init; }
    /// <summary>Absolute path of the user's profile folder.</summary>
    public string? UserProfilePath { get; init; }
    /// <summary>Further personal strings to remove wherever they occur (a display name, an e-mail address ...).</summary>
    public IReadOnlyList<string> AdditionalUserTerms { get; init; } = [];

    /// <summary>Nothing known about the machine: only what the session itself reveals is scrubbed.</summary>
    public static RedactionEnvironment Empty { get; } = new();

    /// <summary>User name, machine name and profile folder of the running process. Never throws.</summary>
    public static RedactionEnvironment Current
    {
        get
        {
            string? user = null, machine = null, profile = null;
            try { user = Environment.UserName; } catch (Exception) { /* unavailable on this platform */ }
            try { machine = Environment.MachineName; } catch (Exception) { /* unavailable on this platform */ }
            try { profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile); } catch (Exception) { /* unavailable */ }
            return new RedactionEnvironment { UserName = user, MachineName = machine, UserProfilePath = profile };
        }
    }
}

/// <summary>
/// Produces redacted copies of session data according to <see cref="RedactionOptions"/>. The input is never
/// modified. Text is scrubbed everywhere it can occur: manifest, sensor descriptors, event and segment labels, map
/// labels and every piece of analysis text including literal keys and arguments of <see cref="LocalizedText"/>.
/// <para>Thread-safe: a redactor holds no per-session state.</para>
/// </summary>
/// <remarks>
/// What each option does:
/// <list type="bullet">
/// <item><c>HideHardwareNames</c>: CPU / GPU / board and every other hardware model name becomes a generic label
/// ("CPU", "GPU 1", "Storage 2"); sensor ids are replaced by neutral ids ("gpu1/power/1"); the names are also
/// removed from all free text.</item>
/// <item><c>HideDeviceNames</c>: the capture device name becomes "Microphone" / "Phone" / "Audio file".</item>
/// <item><c>HideSystemIdentity</c>: system manufacturer, model and OS description are removed (and the board name
/// on battery-powered machines, where it identifies the model); the computer name is scrubbed from text.</item>
/// <item><c>HideUserNames</c>: the user-name part of profile paths, the account name and names harvested from
/// such paths are replaced by "[user]"; the absolute audio path is dropped.</item>
/// <item><c>HideNotes</c>: the session notes are removed.</item>
/// </list>
/// Limits: besides the recorded names only their usual shorter forms (<see cref="NameVariants"/>: "RTX 4070") are found.
/// Nicknames and a bare number ("my 4070") are not recognised; use <c>HideNotes</c> for that.
/// </remarks>
public sealed partial class Redactor
{
    private readonly ReportText _text;
    private readonly RedactionEnvironment _environment;

    /// <param name="options">What to hide.</param>
    /// <param name="localizer">Source of the generic labels; null = built-in English / the language given.</param>
    /// <param name="language">Language of the generic labels; null = the localizer's language.</param>
    /// <param name="environment">Machine facts to scrub; null = <see cref="RedactionEnvironment.Current"/>.</param>
    public Redactor(RedactionOptions options, ILocalizer? localizer = null, string? language = null,
        RedactionEnvironment? environment = null)
        : this(options, new ReportText(localizer, language), environment)
    {
    }

    internal Redactor(RedactionOptions options, ReportText text, RedactionEnvironment? environment)
    {
        ArgumentNullException.ThrowIfNull(options);
        Options = options;
        _text = text;
        _environment = environment ?? RedactionEnvironment.Current;
    }

    public RedactionOptions Options { get; }

    /// <summary>True when at least one option is switched on.</summary>
    public bool IsActive =>
        Options.HideHardwareNames || Options.HideDeviceNames || Options.HideSystemIdentity || Options.HideUserNames || Options.HideNotes;

    /// <summary>
    /// Returns a redacted copy. Descriptive objects are copied; the large numeric arrays (features, spectrogram,
    /// envelope, telemetry values, tone trajectories) carry no names and are shared with the input by reference.
    /// </summary>
    public SessionData Redact(SessionData session)
    {
        ArgumentNullException.ThrowIfNull(session);
        var plan = BuildPlan(session);
        var manifest = RedactManifest(session.Manifest, plan);

        return new SessionData
        {
            Manifest = manifest,
            Features = session.Features,
            Spectrogram = session.Spectrogram,
            Envelope = session.Envelope,
            Telemetry = RedactTelemetry(session.Telemetry, plan),
            Events = [.. session.Events.Select(e => e with { Label = e.Label is null ? null : plan.Scrub(e.Label) })],
            Segments = [.. session.Segments.Select(s => s with { Label = plan.Scrub(s.Label), Condition = plan.Scrub(s.Condition) })],
            Map = session.Map is null
                ? null
                : session.Map with
                {
                    Positions = [.. session.Map.Positions.Select(p => p with { Label = plan.Scrub(p.Label) })],
                    DistanceNote = session.Map.DistanceNote is null ? null : plan.Scrub(session.Map.DistanceNote),
                },
            Analysis = session.Analysis is null ? null : RedactAnalysis(session.Analysis, plan),
            AudioPath = Options.HideUserNames ? null : session.AudioPath,
        };
    }

    /// <summary>
    /// Scrubs one piece of free text with the rules that <see cref="Redact"/> would apply for the given session
    /// (pass null to use only the environment: user name, profile path, computer name).
    /// </summary>
    public string RedactText(string text, SessionData? context = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        var plan = BuildPlan(context);
        return plan.Scrub(text);
    }

    // ------------------------------------------------------------------------------------------------------------

    private SessionManifest RedactManifest(SessionManifest manifest, Plan plan)
    {
        var audio = manifest.Audio with
        {
            DeviceName = Options.HideDeviceNames && !string.IsNullOrEmpty(manifest.Audio.DeviceName)
                ? DeviceLabel(manifest.Audio.Kind)
                : plan.Scrub(manifest.Audio.DeviceName),
            Format = plan.Scrub(manifest.Audio.Format),
        };

        MachineInfo? machine = null;
        if (manifest.Machine is { } m)
        {
            var hideBoardAsIdentity = Options.HideSystemIdentity && m.HasBattery;
            machine = m with
            {
                CpuName = m.CpuName is null ? null : plan.HardwareLabel(HardwareKind.Cpu, m.CpuName),
                GpuNames = [.. m.GpuNames.Select(g => plan.HardwareLabel(HardwareKind.Gpu, g))],
                MotherboardName = m.MotherboardName is null || hideBoardAsIdentity
                    ? null
                    : plan.HardwareLabel(HardwareKind.Motherboard, m.MotherboardName),
                SystemManufacturer = Options.HideSystemIdentity ? null : NullableScrub(m.SystemManufacturer, plan),
                SystemModel = Options.HideSystemIdentity ? null : NullableScrub(m.SystemModel, plan),
                OsDescription = Options.HideSystemIdentity ? null : NullableScrub(m.OsDescription, plan),
            };
        }

        return manifest with
        {
            Name = plan.Scrub(manifest.Name),
            Notes = Options.HideNotes ? "" : plan.Scrub(manifest.Notes),
            Audio = audio,
            Machine = machine,
            Headline = manifest.Headline is null ? null : plan.Scrub(manifest.Headline),
            Tags = [.. manifest.Tags.Select(plan.Scrub)],
            Remarks = plan.Scrub(manifest.Remarks),
        };
    }

    private static string? NullableScrub(string? value, Plan plan) => value is null ? null : plan.Scrub(value);

    private static TelemetrySeries RedactTelemetry(TelemetrySeries telemetry, Plan plan)
    {
        var sensors = new SensorDescriptor[telemetry.Sensors.Count];
        for (var i = 0; i < sensors.Length; i++)
        {
            var s = telemetry.Sensors[i];
            sensors[i] = s with
            {
                Id = plan.SensorId(s.Id),
                HardwareName = plan.HardwareLabel(s.Hardware, s.HardwareName),
                Name = plan.Scrub(s.Name),
            };
        }
        return new TelemetrySeries { Sensors = sensors, Time = telemetry.Time, Values = telemetry.Values };
    }

    private static AnalysisReport RedactAnalysis(AnalysisReport report, Plan plan)
    {
        var blades = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (id, count) in report.Options.FanBladeCounts) blades[plan.SensorId(id)] = count;

        return report with
        {
            Options = report.Options with { FanBladeCounts = blades },
            Headline = plan.Scrub(report.Headline),
            Findings = [.. report.Findings.Select(f => RedactFinding(f, plan))],
            Associations =
            [
                .. report.Associations.Select(a => a with
                {
                    FeatureLabel = plan.Scrub(a.FeatureLabel),
                    SensorId = plan.SensorId(a.SensorId),
                    SensorName = plan.Scrub(a.SensorName),
                    ConfoundedWithSensorId = a.ConfoundedWithSensorId is null ? null : plan.SensorId(a.ConfoundedWithSensorId),
                    GroupSensorIds = [.. a.GroupSensorIds.Select(plan.SensorId)],
                }),
            ],
            Comparisons =
            [
                .. report.Comparisons.Select(c => c with
                {
                    ConditionA = plan.Scrub(c.ConditionA),
                    ConditionB = plan.Scrub(c.ConditionB),
                    LabelA = plan.Scrub(c.LabelA),
                    LabelB = plan.Scrub(c.LabelB),
                    Notes = plan.Scrub(c.Notes),
                }),
            ],
            Map = report.Map is null
                ? null
                : report.Map with
                {
                    Points = [.. report.Map.Points.Select(p => p with { Label = plan.Scrub(p.Label), Notes = plan.Scrub(p.Notes) })],
                    Warnings = plan.Scrub(report.Map.Warnings),
                },
            DataQualityNotes = plan.Scrub(report.DataQualityNotes),
            Limitations = plan.Scrub(report.Limitations),
        };
    }

    private static Finding RedactFinding(Finding f, Plan plan) => f with
    {
        Title = plan.Scrub(f.Title),
        Summary = plan.Scrub(f.Summary),
        Interpretation = f.Interpretation is null ? null : plan.Scrub(f.Interpretation),
        Evidence = [.. f.Evidence.Select(e => e with { Label = plan.Scrub(e.Label), Value = plan.Scrub(e.Value) })],
        PossibleSources = [.. f.PossibleSources.Select(s => s with { Reasons = plan.Scrub(s.Reasons), Against = plan.Scrub(s.Against) })],
        NotExcluded = plan.Scrub(f.NotExcluded),
        NextSteps = plan.Scrub(f.NextSteps),
        Limitations = plan.Scrub(f.Limitations),
    };

    private string DeviceLabel(AudioSourceKind kind) => _text.Get(kind switch
    {
        AudioSourceKind.PhoneProbe => "report.redact.device.phone",
        AudioSourceKind.Simulator => "report.redact.device.simulator",
        AudioSourceKind.File => "report.redact.device.file",
        _ => "report.redact.device.microphone",
    });

    private string HardwareKindLabel(HardwareKind kind) => _text.Get("report.redact.hardware." + kind);

    // ------------------------------------------------------------------------------------------------------------
    // Plan: everything decided once per session (labels, id map, the scrub expression), then applied uniformly.

    private Plan BuildPlan(SessionData? session)
    {
        var plan = new Plan(Options);
        var terms = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        if (session is not null && Options.HideHardwareNames) PlanHardware(session, plan, terms);

        if (session is not null && Options.HideDeviceNames)
        {
            var device = session.Manifest.Audio.DeviceName;
            if (IsUsableTerm(device, 3)) AddAll(terms, NameVariants.OfDevice(device), DeviceLabel(session.Manifest.Audio.Kind));
        }

        if (Options.HideSystemIdentity)
        {
            var systemLabel = _text.Get("report.redact.system");
            if (session?.Manifest.Machine is { } machine)
            {
                if (IsUsableTerm(machine.SystemModel, 3)) AddAll(terms, NameVariants.OfProduct(machine.SystemModel!), systemLabel);
                if (IsUsableTerm(machine.SystemManufacturer, 3)) AddAll(terms, NameVariants.OfCompany(machine.SystemManufacturer!), systemLabel);
                if (IsUsableTerm(machine.OsDescription, 6)) AddTerm(terms, machine.OsDescription!, systemLabel);
                if (machine.HasBattery && IsUsableTerm(machine.MotherboardName, 3) && !terms.ContainsKey(machine.MotherboardName!.Trim()))
                    AddTerm(terms, machine.MotherboardName!, systemLabel);
            }
            if (IsUsableTerm(_environment.MachineName, 3))
                AddTerm(terms, _environment.MachineName!, _text.Get("report.redact.computer"));
        }

        if (Options.HideUserNames)
        {
            var userLabel = _text.Get("report.redact.user");
            plan.UserLabel = userLabel;
            if (IsUsableTerm(_environment.UserProfilePath, 4))
                AddTerm(terms, _environment.UserProfilePath!, ProfilePlaceholder(_environment.UserProfilePath!, userLabel));
            if (IsUsableTerm(_environment.UserName, 3)) AddTerm(terms, _environment.UserName!, userLabel);
            // The folder keeps its first name when the account is renamed, and with a Microsoft account it is a part of the address.
            var folder = Path.GetFileName(_environment.UserProfilePath?.TrimEnd('\\', '/'));
            if (IsUsableTerm(folder, 3)) AddTerm(terms, folder!, userLabel);
            foreach (var extra in _environment.AdditionalUserTerms)
                if (IsUsableTerm(extra, 3)) AddTerm(terms, extra, userLabel);

            // Names that only show up inside profile paths stored with the session (recorded on another account).
            if (session is not null)
            {
                foreach (var text in EnumerateStrings(session))
                {
                    foreach (Match match in ProfilePathRegex().Matches(text))
                    {
                        var name = match.Groups["name"].Value.Trim();
                        if (IsUsableTerm(name, 3) && !IsWellKnownProfile(name)) AddTerm(terms, name, userLabel);
                    }
                }
            }
        }

        plan.SetTerms(terms);
        return plan;
    }

    private void PlanHardware(SessionData session, Plan plan, Dictionary<string, string> terms)
    {
        // One registry of devices per hardware kind, machine summary first so that "GPU 1" means the same device
        // in the machine summary, the sensor list and the text.
        var devices = new Dictionary<HardwareKind, List<string>>();

        void Register(HardwareKind kind, string? name)
        {
            if (string.IsNullOrWhiteSpace(name)) return;
            if (!devices.TryGetValue(kind, out var list)) devices[kind] = list = [];
            if (!list.Exists(n => string.Equals(n, name.Trim(), StringComparison.OrdinalIgnoreCase))) list.Add(name.Trim());
        }

        if (session.Manifest.Machine is { } machine)
        {
            Register(HardwareKind.Cpu, machine.CpuName);
            foreach (var gpu in machine.GpuNames) Register(HardwareKind.Gpu, gpu);
            Register(HardwareKind.Motherboard, machine.MotherboardName);
        }
        foreach (var sensor in session.Telemetry.Sensors.OrderBy(s => s.HardwareIndex))
            Register(sensor.Hardware, sensor.HardwareName);

        foreach (var (kind, names) in devices)
        {
            var kindLabel = HardwareKindLabel(kind);
            // GPUs are always numbered ("GPU 1"); other kinds only when there are several of them.
            var numbered = kind == HardwareKind.Gpu || names.Count > 1;
            for (var i = 0; i < names.Count; i++)
            {
                var label = numbered ? kindLabel + " " + (i + 1).ToString(CultureInfo.InvariantCulture) : kindLabel;
                plan.SetHardwareLabel(kind, names[i], label);
                if (!IsUsableTerm(names[i], 3)) continue;
                AddAll(terms, NameVariants.OfProduct(names[i]), label);
            }
        }

        // Neutral sensor ids: provider ids can embed chip, vendor or device names.
        var counters = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var sensor in session.Telemetry.Sensors)
        {
            if (plan.HasSensorId(sensor.Id)) continue;
            var device = Slug(plan.HardwareLabel(sensor.Hardware, sensor.HardwareName), sensor.Hardware);
            var prefix = device + "/" + sensor.Kind.ToString().ToLowerInvariant();
            counters[prefix] = counters.TryGetValue(prefix, out var n) ? n + 1 : 1;
            plan.SetSensorId(sensor.Id, prefix + "/" + counters[prefix].ToString(CultureInfo.InvariantCulture));
        }
        var unknown = 0;
        if (session.Analysis is { } analysis)
        {
            foreach (var id in analysis.Associations.SelectMany(a => a.GroupSensorIds.Append(a.SensorId).Append(a.ConfoundedWithSensorId ?? ""))
                         .Concat(analysis.Options.FanBladeCounts.Keys))
            {
                if (string.IsNullOrEmpty(id) || plan.HasSensorId(id)) continue;
                unknown++;
                plan.SetSensorId(id, "sensor/" + unknown.ToString(CultureInfo.InvariantCulture));
            }
        }
        foreach (var (original, neutral) in plan.SensorIds)
            if (original.Length >= 4) AddTerm(terms, original, neutral);
    }

    private static string Slug(string label, HardwareKind kind)
    {
        var digits = new string([.. label.Where(char.IsAsciiDigit)]);
        return kind.ToString().ToLowerInvariant() + digits;
    }

    /// <summary>Shorter names are too likely to be part of ordinary text, but two characters are a complete and common name in Chinese.</summary>
    private static bool IsUsableTerm(string? term, int minimumLength) =>
        term?.Trim() is { Length: >= 2 } name && (name.Length >= minimumLength || name.All(c => c >= '\u2E80'));

    private static void AddAll(Dictionary<string, string> terms, IEnumerable<string> variants, string replacement)
    {
        foreach (var variant in variants)
            if (IsUsableTerm(variant, 3)) AddTerm(terms, variant, replacement);
    }

    private static bool IsWellKnownProfile(string name) =>
        name.Equals("Public", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("Default", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("All Users", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("Shared", StringComparison.OrdinalIgnoreCase);

    private static void AddTerm(Dictionary<string, string> terms, string term, string replacement)
    {
        var key = term.Trim();
        if (key.Length == 0) return;
        terms.TryAdd(key, replacement);
    }

    /// <summary>"C:\Users\name" becomes "C:\Users\[user]" so the shape of a path stays readable.</summary>
    private static string ProfilePlaceholder(string profilePath, string userLabel)
    {
        var trimmed = profilePath.TrimEnd('\\', '/');
        var cut = trimmed.LastIndexOfAny(['\\', '/']);
        return cut < 0 ? userLabel : trimmed[..(cut + 1)] + userLabel;
    }

    private static IEnumerable<string> EnumerateStrings(SessionData session)
    {
        var manifest = session.Manifest;
        yield return manifest.Name;
        yield return manifest.Notes;
        yield return manifest.Audio.DeviceName;
        foreach (var tag in manifest.Tags) yield return tag;
        if (session.AudioPath is not null) yield return session.AudioPath;
        if (session.Map?.DistanceNote is { } note) yield return note;
        foreach (var e in session.Events)
            if (e.Label is not null) yield return e.Label;
        foreach (var s in session.Segments)
            foreach (var part in Parts(s.Label)) yield return part;
        foreach (var s in session.Telemetry.Sensors)
        {
            yield return s.Id;
            yield return s.Name;
            yield return s.HardwareName;
        }
        if (manifest.Headline is not null)
            foreach (var part in Parts(manifest.Headline)) yield return part;
        if (session.Analysis is not { } analysis) yield break;

        foreach (var text in AnalysisTexts(analysis))
            foreach (var part in Parts(text)) yield return part;
    }

    private static IEnumerable<string> Parts(LocalizedText? text)
    {
        if (text is null) yield break;
        if (text.IsLiteral) yield return text.Key[1..];
        foreach (var arg in text.Args)
        {
            if (LocalizedText.ParseArgument(arg) is not { } nested) yield return arg;
            else
                foreach (var part in Parts(nested)) yield return part;
        }
    }

    private static IEnumerable<LocalizedText?> AnalysisTexts(AnalysisReport analysis)
    {
        yield return analysis.Headline;
        foreach (var t in analysis.DataQualityNotes) yield return t;
        foreach (var t in analysis.Limitations) yield return t;
        foreach (var f in analysis.Findings)
        {
            yield return f.Title;
            yield return f.Summary;
            yield return f.Interpretation;
            foreach (var e in f.Evidence)
            {
                yield return e.Label;
                yield return e.Value;
            }
            foreach (var s in f.PossibleSources)
            {
                foreach (var t in s.Reasons) yield return t;
                foreach (var t in s.Against) yield return t;
            }
            foreach (var t in f.NotExcluded) yield return t;
            foreach (var t in f.NextSteps) yield return t;
            foreach (var t in f.Limitations) yield return t;
        }
        foreach (var a in analysis.Associations) yield return a.FeatureLabel;
        foreach (var c in analysis.Comparisons)
        {
            yield return c.LabelA;
            yield return c.LabelB;
            foreach (var t in c.Notes) yield return t;
        }
        if (analysis.Map is not { } map) yield break;
        foreach (var t in map.Warnings) yield return t;
        foreach (var p in map.Points)
        {
            yield return p.Label;
            foreach (var t in p.Notes) yield return t;
        }
    }

    [GeneratedRegex(@"(?:[A-Za-z]:[\\/]+(?:Users|Documents and Settings)[\\/]+|/(?:home|Users)/)(?<name>[^\\/:*?""<>|\r\n\t]+)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ProfilePathRegex();

    /// <summary>The decisions for one session.</summary>
    private sealed class Plan(RedactionOptions options)
    {
        private readonly Dictionary<(HardwareKind Kind, string Name), string> _hardware = new(HardwareKeyComparer.Instance);
        private readonly Dictionary<string, string> _sensorIds = new(StringComparer.Ordinal);
        private Dictionary<string, string> _terms = new(StringComparer.OrdinalIgnoreCase);
        private Regex? _termRegex;

        public string UserLabel { get; set; } = "[user]";

        public IReadOnlyDictionary<string, string> SensorIds => _sensorIds;

        public void SetHardwareLabel(HardwareKind kind, string name, string label) => _hardware[(kind, name.Trim())] = label;

        public bool HasSensorId(string id) => _sensorIds.ContainsKey(id);

        public void SetSensorId(string id, string neutral) => _sensorIds[id] = neutral;

        public string SensorId(string id) =>
            options.HideHardwareNames && _sensorIds.TryGetValue(id, out var neutral) ? neutral : Scrub(id);

        /// <summary>Generic label of a device when hardware names are hidden; the scrubbed name otherwise.</summary>
        public string HardwareLabel(HardwareKind kind, string name)
        {
            if (options.HideHardwareNames && _hardware.TryGetValue((kind, name.Trim()), out var label)) return label;
            return Scrub(name);
        }

        public void SetTerms(Dictionary<string, string> terms)
        {
            _terms = terms;
            if (terms.Count == 0)
            {
                _termRegex = null;
                return;
            }

            // Longest first so that "C:\Users\name" wins over "name" and a full model name over its prefix.
            var pattern = new StringBuilder();
            foreach (var term in terms.Keys.OrderByDescending(t => t.Length).ThenBy(t => t, StringComparer.Ordinal))
            {
                if (pattern.Length > 0) pattern.Append('|');
                // Word boundaries only on ASCII edges: CJK text has no spaces, so "用户name的" must still match.
                if (char.IsAsciiLetterOrDigit(term[0])) pattern.Append("(?<![A-Za-z0-9])");
                pattern.Append(Regex.Escape(term));
                if (char.IsAsciiLetterOrDigit(term[^1])) pattern.Append("(?![A-Za-z0-9])");
            }
            _termRegex = new Regex(pattern.ToString(), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        public string Scrub(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            var result = text;
            if (_termRegex is not null)
                result = _termRegex.Replace(result, m => _terms.TryGetValue(m.Value, out var replacement) ? replacement : m.Value);
            if (options.HideUserNames)
            {
                var label = UserLabel;
                result = ProfilePathRegex().Replace(result, m =>
                {
                    var name = m.Groups["name"];
                    if (IsWellKnownProfile(name.Value.Trim())) return m.Value;
                    return string.Concat(m.Value.AsSpan(0, name.Index - m.Index), label);
                });
            }
            return result;
        }

        public LocalizedText Scrub(LocalizedText text)
        {
            if (text.IsEmpty) return text;
            var key = text.IsLiteral ? "=" + Scrub(text.Key[1..]) : text.Key;
            if (text.Args.Count == 0) return ReferenceEquals(key, text.Key) || key == text.Key ? text : text with { Key = key };
            // The constructor encodes nested texts again, so their own arguments stay attached to them.
            return new LocalizedText(key, [.. text.Args.Select(arg => LocalizedText.ParseArgument(arg) is { } nested ? (object)Scrub(nested) : Scrub(arg))]);
        }

        public IReadOnlyList<LocalizedText> Scrub(IReadOnlyList<LocalizedText> texts)
        {
            if (texts.Count == 0) return texts;
            var result = new LocalizedText[texts.Count];
            for (var i = 0; i < result.Length; i++) result[i] = Scrub(texts[i]);
            return result;
        }
    }

    private sealed class HardwareKeyComparer : IEqualityComparer<(HardwareKind Kind, string Name)>
    {
        public static HardwareKeyComparer Instance { get; } = new();

        public bool Equals((HardwareKind Kind, string Name) x, (HardwareKind Kind, string Name) y) =>
            x.Kind == y.Kind && string.Equals(x.Name, y.Name, StringComparison.OrdinalIgnoreCase);

        public int GetHashCode((HardwareKind Kind, string Name) obj) =>
            HashCode.Combine(obj.Kind, StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Name));
    }
}
