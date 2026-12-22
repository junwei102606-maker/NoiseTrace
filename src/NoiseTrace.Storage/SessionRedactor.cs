using System.Globalization;
using System.Text.Json;
using NoiseTrace.Core;
using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Localization;
using NoiseTrace.Core.Sessions;

namespace NoiseTrace.Storage;

/// <summary>
/// The identity of "this user on this machine" that <see cref="RedactionOptions.HideUserNames"/> and
/// <see cref="RedactionOptions.HideSystemIdentity"/> remove from free text, plus the language of the generic labels.
/// </summary>
public sealed record RedactionContext
{
    /// <summary>Account names to remove (matched as whole words, case-insensitively; names under 3 characters only inside profile paths).</summary>
    public IReadOnlyList<string> UserNames { get; init; } = [];

    /// <summary>Profile folders to replace by <c>%USERPROFILE%</c> (either slash direction is recognised).</summary>
    public IReadOnlyList<string> ProfilePaths { get; init; } = [];

    /// <summary>Computer (host) names to remove.</summary>
    public IReadOnlyList<string> MachineNames { get; init; } = [];

    /// <summary>Supplies the generic labels ("GPU 1", "Microphone", "[user]"). Null = English.</summary>
    public ILocalizer? Localizer { get; init; }

    /// <summary>The current Windows account, its profile folder and the computer name.</summary>
    public static RedactionContext FromEnvironment(ILocalizer? localizer = null)
    {
        var users = new List<string>();
        var profiles = new List<string>();
        var machines = new List<string>();
        Add(users, Environment.UserName);
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        Add(profiles, profile);
        if (!string.IsNullOrEmpty(profile)) Add(users, Path.GetFileName(Path.TrimEndingDirectorySeparator(profile)));
        Add(machines, Environment.MachineName);
        return new RedactionContext { UserNames = users, ProfilePaths = profiles, MachineNames = machines, Localizer = localizer };

        static void Add(List<string> list, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value) && !list.Contains(value, StringComparer.OrdinalIgnoreCase)) list.Add(value);
        }
    }
}

/// <summary>
/// Produces redacted copies of session data for export and reports. Pure: inputs are never modified; the big
/// numeric arrays of a <see cref="SessionData"/> are shared with the copy, everything that carries text is rebuilt.
/// <para>Create one redactor per session (it fixes the mapping from real names to generic labels, e.g. which GPU
/// is "GPU 1") and use it for every part of that session so the parts stay consistent with each other.</para>
/// <para>What each option does:
/// <see cref="RedactionOptions.HideHardwareNames"/> turns <see cref="SensorDescriptor.HardwareName"/> and the CPU,
/// GPU and motherboard names of <see cref="MachineInfo"/> into labels such as "CPU", "GPU 1";
/// <see cref="RedactionOptions.HideDeviceNames"/> replaces the audio device name;
/// <see cref="RedactionOptions.HideSystemIdentity"/> removes system manufacturer, model, motherboard and the OS
/// build (only the OS family is kept) and the computer name;
/// <see cref="RedactionOptions.HideUserNames"/> removes the account name and profile paths;
/// <see cref="RedactionOptions.HideNotes"/> empties the notes.
/// Every name that is hidden in its own field is also replaced wherever else it occurs as text (session name,
/// notes, tags, event labels, sensor ids and names, findings and their arguments ...), in full and in the shorter
/// forms people use ("RTX 4080", "13700K"). Nicknames and descriptions in free text cannot be recognised.</para>
/// </summary>
public sealed class SessionRedactor
{
    private readonly ILocalizer _localizer;
    private readonly Dictionary<string, string> _hardwareLabels = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<(HardwareKind Kind, string Name, string Label)> _hardwareNames = [];
    private readonly TextScrubber _scrubber;

    private SessionRedactor(SessionManifest manifest, IReadOnlyList<SensorDescriptor> sensors, RedactionOptions options,
        RedactionContext context)
    {
        Options = options;
        _localizer = context.Localizer ?? StorageText.English;
        AssignHardwareLabels(manifest.Machine, sensors);
        _scrubber = BuildScrubber(manifest, context);
    }

    /// <summary>The options this redactor applies.</summary>
    public RedactionOptions Options { get; }

    /// <summary>True when the options hide nothing, so every Redact call returns its argument unchanged.</summary>
    public bool IsNoOp =>
        !Options.HideHardwareNames && !Options.HideDeviceNames && !Options.HideSystemIdentity &&
        !Options.HideUserNames && !Options.HideNotes;

    /// <summary>Prepares a redactor for one session.</summary>
    /// <param name="manifest">The session's manifest (source of the machine and device names).</param>
    /// <param name="sensors">The session's sensors (source of the hardware names).</param>
    /// <param name="options">What to hide.</param>
    /// <param name="context">User, profile and computer names and the label language; null = <see cref="RedactionContext.FromEnvironment"/>.</param>
    public static SessionRedactor Create(SessionManifest manifest, IReadOnlyList<SensorDescriptor> sensors,
        RedactionOptions options, RedactionContext? context = null)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(sensors);
        ArgumentNullException.ThrowIfNull(options);
        return new SessionRedactor(manifest, sensors, options, context ?? RedactionContext.FromEnvironment());
    }

    /// <summary>Returns a redacted copy of a whole loaded session (see the class remarks for what is shared).</summary>
    public static SessionData Redact(SessionData session, RedactionOptions options, RedactionContext? context = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        return Create(session.Manifest, session.Telemetry.Sensors, options, context).Redact(session);
    }

    /// <summary>
    /// Redacted copy of a loaded session. <see cref="SessionData.AudioPath"/> is kept: it is a local file handle
    /// for playback, not part of the data that leaves the machine.
    /// </summary>
    public SessionData Redact(SessionData session)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (IsNoOp) return session;
        return new SessionData
        {
            Manifest = Redact(session.Manifest),
            Features = session.Features,
            Spectrogram = session.Spectrogram,
            Envelope = session.Envelope,
            Telemetry = new TelemetrySeries
            {
                Sensors = Redact(session.Telemetry.Sensors),
                Time = session.Telemetry.Time,
                Values = session.Telemetry.Values,
            },
            Events = Redact(session.Events),
            Segments = Redact(session.Segments),
            Map = session.Map is null ? null : Redact(session.Map),
            Analysis = session.Analysis is null ? null : Redact(session.Analysis),
            AudioPath = session.AudioPath,
        };
    }

    public SessionManifest Redact(SessionManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        return IsNoOp ? manifest : RoundTrip(Prepare(manifest));
    }

    public IReadOnlyList<SensorDescriptor> Redact(IReadOnlyList<SensorDescriptor> sensors)
    {
        ArgumentNullException.ThrowIfNull(sensors);
        return IsNoOp ? sensors : RoundTrip(Prepare(sensors));
    }

    public IReadOnlyList<TimelineEvent> Redact(IReadOnlyList<TimelineEvent> events)
    {
        ArgumentNullException.ThrowIfNull(events);
        return IsNoOp ? events : RoundTrip(events);
    }

    public IReadOnlyList<SessionSegment> Redact(IReadOnlyList<SessionSegment> segments)
    {
        ArgumentNullException.ThrowIfNull(segments);
        return IsNoOp ? segments : RoundTrip(segments);
    }

    public AcousticMapInfo Redact(AcousticMapInfo map)
    {
        ArgumentNullException.ThrowIfNull(map);
        return IsNoOp ? map : RoundTrip(map);
    }

    public AnalysisReport Redact(AnalysisReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        return IsNoOp ? report : RoundTrip(report);
    }

    /// <summary>Redacts a piece of free text (a file name, a chart caption) with the same rules as the session parts.</summary>
    public string RedactText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return _scrubber.Apply(text);
    }

    /// <summary>The generic label a hardware name is replaced by, e.g. "GPU 1" (whether or not the options hide it).</summary>
    public string GetHardwareLabel(HardwareKind kind, string hardwareName)
    {
        ArgumentNullException.ThrowIfNull(hardwareName);
        return _hardwareLabels.TryGetValue(LabelKey(kind, hardwareName), out var label) ? label : KindLabel(kind);
    }

    // ---- export support (the store serialises redacted JSON directly instead of building typed copies) ----

    internal byte[] ToJson(SessionManifest manifest) => RedactionJson.Serialize(Prepare(manifest), _scrubber, indented: true);

    internal byte[] ToJson(SensorsDocument document) =>
        RedactionJson.Serialize(document with { Sensors = Prepare(document.Sensors) }, _scrubber, indented: true);

    internal byte[] ToJson<T>(T value, bool indented) => RedactionJson.Serialize(value, _scrubber, indented);

    // ---- field-specific rules ----

    private T RoundTrip<T>(T value)
    {
        var json = RedactionJson.Serialize(value, _scrubber, indented: false);
        return JsonSerializer.Deserialize<T>(json, SessionJson.CompactOptions)
               ?? throw new InvalidOperationException("Redaction produced an empty document.");
    }

    private SessionManifest Prepare(SessionManifest manifest) => manifest with
    {
        Notes = Options.HideNotes ? "" : manifest.Notes,
        Audio = Options.HideDeviceNames && !string.IsNullOrEmpty(manifest.Audio.DeviceName)
            ? manifest.Audio with { DeviceName = DeviceLabel(manifest.Audio.Kind) }
            : manifest.Audio,
        Machine = manifest.Machine is null ? null : Prepare(manifest.Machine),
    };

    private MachineInfo Prepare(MachineInfo machine)
    {
        var result = machine;
        if (Options.HideHardwareNames)
        {
            result = result with
            {
                CpuName = machine.CpuName is null ? null : GetHardwareLabel(HardwareKind.Cpu, machine.CpuName),
                GpuNames = [.. machine.GpuNames.Select(name => GetHardwareLabel(HardwareKind.Gpu, name))],
                MotherboardName = machine.MotherboardName is null ? null : GetHardwareLabel(HardwareKind.Motherboard, machine.MotherboardName),
            };
        }
        if (Options.HideSystemIdentity)
        {
            result = result with
            {
                SystemManufacturer = null,
                SystemModel = null,
                MotherboardName = null,
                OsDescription = OsFamily(machine.OsDescription),
            };
        }
        return result;
    }

    private IReadOnlyList<SensorDescriptor> Prepare(IReadOnlyList<SensorDescriptor> sensors)
    {
        var result = new SensorDescriptor[sensors.Count];
        for (var i = 0; i < result.Length; i++)
        {
            var sensor = sensors[i];
            result[i] = HidesHardwareOf(sensor.Hardware) && !string.IsNullOrEmpty(sensor.HardwareName)
                ? sensor with { HardwareName = GetHardwareLabel(sensor.Hardware, sensor.HardwareName) }
                : sensor;
        }
        return result;
    }

    /// <summary>Board and whole-system names identify the machine, so "hide system identity" covers them too.</summary>
    private bool HidesHardwareOf(HardwareKind kind) =>
        Options.HideHardwareNames ||
        (Options.HideSystemIdentity && kind is HardwareKind.Motherboard or HardwareKind.System);

    private void AssignHardwareLabels(MachineInfo? machine, IReadOnlyList<SensorDescriptor> sensors)
    {
        // Distinct names per kind in a stable order: the machine summary first, then sensors by device index.
        // Several spellings of one part (Windows and the sensor library disagree about them) share an entry.
        var names = new Dictionary<HardwareKind, List<List<string>>>();
        void Note(HardwareKind kind, string? name)
        {
            if (string.IsNullOrWhiteSpace(name)) return;
            if (!names.TryGetValue(kind, out var parts)) names[kind] = parts = [];
            var normalized = Normalize(name);
            var part = parts.Find(p => p.Any(known => NameVariants.IsSamePart(kind, known, normalized)));
            if (part is null) parts.Add([normalized]);
            else if (!part.Contains(normalized, StringComparer.OrdinalIgnoreCase)) part.Add(normalized);
        }

        if (machine is not null)
        {
            Note(HardwareKind.Cpu, machine.CpuName);
            foreach (var gpu in machine.GpuNames) Note(HardwareKind.Gpu, gpu);
            Note(HardwareKind.Motherboard, machine.MotherboardName);
        }
        foreach (var sensor in sensors.OrderBy(s => s.HardwareIndex)) Note(sensor.Hardware, sensor.HardwareName);

        foreach (var (kind, list) in names)
        {
            // GPUs are always numbered (several are common and "GPU 1" reads naturally); other kinds only when
            // the session really contains more than one device of that kind.
            var numbered = list.Count > 1 || kind == HardwareKind.Gpu;
            for (var i = 0; i < list.Count; i++)
            {
                var label = numbered
                    ? _localizer.Format("storage.redacted.hardware.numbered", KindLabel(kind), (i + 1).ToString(CultureInfo.InvariantCulture))
                    : KindLabel(kind);
                foreach (var name in list[i])
                {
                    _hardwareLabels[LabelKey(kind, name)] = label;
                    _hardwareNames.Add((kind, name, label));
                }
            }
        }
    }

    private TextScrubber BuildScrubber(SessionManifest manifest, RedactionContext context)
    {
        var rules = new List<(string Original, string Replacement)>();
        var machine = manifest.Machine;

        if (Options.HideUserNames)
        {
            foreach (var path in context.ProfilePaths)
            {
                if (string.IsNullOrWhiteSpace(path)) continue;
                var trimmed = Path.TrimEndingDirectorySeparator(path.Trim());
                rules.Add((trimmed, TextScrubber.ProfileToken));
                rules.Add((trimmed.Replace('\\', '/'), TextScrubber.ProfileToken));
                rules.Add((trimmed.Replace('/', '\\'), TextScrubber.ProfileToken));
            }
            foreach (var user in context.UserNames) rules.Add((user, _localizer.Get("storage.redacted.user")));
        }

        if (Options.HideSystemIdentity)
        {
            foreach (var name in context.MachineNames) rules.Add((name, _localizer.Get("storage.redacted.computer")));
            if (machine is not null)
            {
                if (machine.SystemModel is { } model) AddAll(NameVariants.OfProduct(model), _localizer.Get("storage.redacted.model"));
                if (machine.SystemManufacturer is { } maker) AddAll(NameVariants.OfCompany(maker), _localizer.Get("storage.redacted.manufacturer"));
                if (machine.OsDescription is { } os) rules.Add((os, OsFamily(os) ?? ""));
            }
        }

        foreach (var (kind, name, label) in _hardwareNames)
            if (HidesHardwareOf(kind)) AddAll(NameVariants.OfProduct(name), label);

        if (Options.HideDeviceNames && !string.IsNullOrWhiteSpace(manifest.Audio.DeviceName))
            AddAll(NameVariants.OfDevice(manifest.Audio.DeviceName), DeviceLabel(manifest.Audio.Kind));

        return new TextScrubber(rules, scrubProfilePaths: Options.HideUserNames, _localizer.Get("storage.redacted.user"));

        void AddAll(IEnumerable<string> variants, string replacement)
        {
            foreach (var variant in variants) rules.Add((variant, replacement));
        }
    }

    private string KindLabel(HardwareKind kind) => _localizer.Get(kind switch
    {
        HardwareKind.Cpu => "storage.redacted.hardware.cpu",
        HardwareKind.Gpu => "storage.redacted.hardware.gpu",
        HardwareKind.Motherboard => "storage.redacted.hardware.motherboard",
        HardwareKind.Memory => "storage.redacted.hardware.memory",
        HardwareKind.Storage => "storage.redacted.hardware.storage",
        HardwareKind.Battery => "storage.redacted.hardware.battery",
        HardwareKind.PowerSupply => "storage.redacted.hardware.powerSupply",
        HardwareKind.Cooling => "storage.redacted.hardware.cooling",
        HardwareKind.Network => "storage.redacted.hardware.network",
        _ => "storage.redacted.hardware.system",
    });

    private string DeviceLabel(AudioSourceKind kind) => _localizer.Get(kind switch
    {
        AudioSourceKind.PhoneProbe => "storage.redacted.device.phoneProbe",
        AudioSourceKind.Simulator => "storage.redacted.device.simulator",
        AudioSourceKind.File => "storage.redacted.device.file",
        _ => "storage.redacted.device.microphone",
    });

    /// <summary>Keeps only the operating system family: the build number can single out a machine.</summary>
    private static string? OsFamily(string? description)
    {
        if (string.IsNullOrWhiteSpace(description)) return null;
        if (description.Contains("Windows", StringComparison.OrdinalIgnoreCase)) return "Windows";
        if (description.Contains("mac", StringComparison.OrdinalIgnoreCase) ||
            description.Contains("Darwin", StringComparison.OrdinalIgnoreCase)) return "macOS";
        if (description.Contains("Linux", StringComparison.OrdinalIgnoreCase)) return "Linux";
        return null;
    }

    private static string Normalize(string name) => name.Trim();

    private static string LabelKey(HardwareKind kind, string name) =>
        string.Create(CultureInfo.InvariantCulture, $"{(int)kind}|{Normalize(name)}");
}
