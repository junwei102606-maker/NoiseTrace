using System.Text.Json;
using NoiseTrace.Core.Audio;

namespace NoiseTrace.Probe;

/// <summary>A way of the phone to the microphone that the native app could open, with the sample rates it accepted there.</summary>
public sealed record ProbeCapturePath(ProbeCaptureSource Source, IReadOnlyList<int> SampleRates);

/// <summary>How freely Android lets the app work while the screen is off.</summary>
public enum ProbeBatteryState
{
    Unknown,
    /// <summary>Excluded from battery optimisation.</summary>
    Unrestricted,
    /// <summary>The normal setting. Enough on most phones, because sending sound is a visible foreground service.</summary>
    Optimised,
    /// <summary>The user or the maker has forbidden work in the background.</summary>
    Restricted,
}

/// <summary>
/// What the native app says about its phone, from version 0.12 on. Reported by the phone and not verified; texts have been cleaned for display.
/// It contains no serial number, Android id, address or name of a network or a person, and nothing of the kind is accepted.
/// </summary>
public sealed record ProbePhoneReport
{
    /// <summary>Version of the validation messages the app knows (docs/PROBE_PROTOCOL.md, section 10).</summary>
    public int CheckVersion { get; init; }
    public string Maker { get; init; } = "";
    public string Model { get; init; } = "";
    /// <summary>"17"; empty when the phone sent something else than a version.</summary>
    public string AndroidVersion { get; init; } = "";
    /// <summary>0 when not reported.</summary>
    public int ApiLevel { get; init; }
    public string AppVersion { get; init; } = "";
    /// <summary>The app believes that it runs on an emulator.</summary>
    public bool IsEmulator { get; init; }
    public Tristate MicrophoneAllowed { get; init; }
    /// <summary>Kinds of connected microphones: <c>built-in</c>, <c>usb</c>, <c>wired</c>, <c>bluetooth</c>, <c>other</c>. Never their names.</summary>
    public IReadOnlyList<string> Inputs { get; init; } = [];
    public IReadOnlyList<ProbeCapturePath> Paths { get; init; } = [];
    /// <summary>Length of the audio buffer in milliseconds, or null while the microphone is off.</summary>
    public int? BufferMs { get; init; }
    public ProbeBatteryState Battery { get; init; }
    public Tristate PowerSaving { get; init; }

    private static readonly string[] InputKinds = ["built-in", "usb", "wired", "bluetooth", "other"];
    private const int MaxPaths = 8, MaxRates = 16;

    internal static ProbePhoneReport Parse(JsonElement message)
    {
        ClientJson.TryGetInt(message, "check", out var version);
        ClientJson.TryGetInt(message, "api", out var api);
        return new ProbePhoneReport
        {
            CheckVersion = Math.Clamp(version, 0, 1000),
            Maker = ClientJson.GetPlainText(message, "maker", 40),
            Model = ClientJson.GetPlainText(message, "model", 60),
            AndroidVersion = Version(message, "android"),
            ApiLevel = api is > 0 and < 1000 ? api : 0,
            AppVersion = Version(message, "app"),
            IsEmulator = ClientJson.GetBool(message, "emulator") ?? false,
            MicrophoneAllowed = ClientJson.GetString(message, "microphone", 16) switch { "allowed" => Tristate.Yes, "denied" => Tristate.No, _ => Tristate.Unknown },
            Inputs = [.. Strings(message, "inputs").Where(k => InputKinds.Contains(k)).Distinct()],
            Paths = [.. Objects(message, "sources").Take(MaxPaths).Select(s => new ProbeCapturePath(ClientJson.GetCaptureSource(s), Rates(s))).Where(p => p.Source != ProbeCaptureSource.Unknown)],
            BufferMs = ClientJson.TryGetInt(message, "bufferMs", out var buffer) && buffer is > 0 and <= 60_000 ? buffer : null,
            Battery = ClientJson.GetString(message, "battery", 16) switch
            {
                "unrestricted" => ProbeBatteryState.Unrestricted, "optimised" => ProbeBatteryState.Optimised, "restricted" => ProbeBatteryState.Restricted, _ => ProbeBatteryState.Unknown,
            },
            PowerSaving = ClientJson.GetBool(message, "powerSave") switch { true => Tristate.Yes, false => Tristate.No, _ => Tristate.Unknown },
        };
    }

    /// <summary>Only digits and dots pass, so that nothing else can travel in a field that is shown and exported as a version.</summary>
    private static string Version(JsonElement message, string name) =>
        ClientJson.GetString(message, name, 16) is { Length: > 0 } text && text.All(c => char.IsAsciiDigit(c) || c == '.') && char.IsAsciiDigit(text[0]) ? text : "";

    private static IEnumerable<string> Strings(JsonElement message, string name) =>
        message.TryGetProperty(name, out var list) && list.ValueKind == JsonValueKind.Array ? list.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Take(32).Select(e => e.GetString()!) : [];

    private static IEnumerable<JsonElement> Objects(JsonElement message, string name) =>
        message.TryGetProperty(name, out var list) && list.ValueKind == JsonValueKind.Array ? list.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.Object) : [];

    private static int[] Rates(JsonElement source) =>
        source.TryGetProperty("rates", out var list) && list.ValueKind == JsonValueKind.Array
            ? [.. list.EnumerateArray().Take(MaxRates).Select(e => e.ValueKind == JsonValueKind.Number && e.TryGetInt32(out var rate) ? rate : 0)
                .Where(r => r is >= ProbeProtocol.MinSampleRate and <= ProbeProtocol.MaxSampleRate).Distinct().Order()]
            : [];
}

public enum ProbeCheckState { Running, Done, Cancelled }

/// <summary>
/// What the phone shows of a validation that is running on this PC. The phone has its own words for every step, so nothing here is text; a step
/// it does not know is shown as "running".
/// </summary>
public sealed record ProbeCheckStep
{
    public ProbeCheckState State { get; init; }
    /// <summary>One of the ids in docs/PROBE_PROTOCOL.md, section 10; at most 32 characters.</summary>
    public string Step { get; init; } = "";
    /// <summary>Counted from 1.</summary>
    public int Number { get; init; }
    public int Count { get; init; }
    /// <summary>Length of the step; the phone counts by itself. 0 = nobody knows.</summary>
    public double Seconds { get; init; }

    // For the last message: how many checks ended how.
    public int Passed { get; init; }
    public int Attention { get; init; }
    public int Failed { get; init; }
    /// <summary>Not run, not supported, not connected, no permission.</summary>
    public int Open { get; init; }
}

/// <summary>The phone will not do a step.</summary>
/// <param name="Step">Id of the step.</param>
/// <param name="Reason">
/// <c>user</c> (has skipped it), <c>denied</c> (Android refuses the microphone), <c>microphone</c> (it is off or taken) or <c>storage</c>; anything else as <c>other</c>.
/// </param>
public sealed record ProbeCheckSkip(string Step, string Reason);

/// <summary>One question to the phone and how long the answer took.</summary>
/// <param name="SentAt">Clock seconds.</param>
/// <param name="Seconds">
/// From sending to the answer, measured on this PC alone; what the phone says about its own share is not subtracted, because it could say anything. NaN
/// while there is no answer.
/// </param>
public readonly record struct ProbePing(double SentAt, double Seconds)
{
    public bool IsAnswered => !double.IsNaN(Seconds);
}

/// <param name="Bytes">Received test data.</param>
/// <param name="Seconds">From the first piece to the last.</param>
public sealed record ProbeThroughput(long Bytes, double Seconds)
{
    public double BytesPerSecond => Seconds > 0 ? Bytes / Seconds : double.NaN;
}

/// <summary>
/// What the validation centre needs from the phone beyond ordinary use. Everything works on the one confirmed phone; without one, or with the
/// browser page or an older app, the methods do nothing and say so. Threading as documented on <see cref="IProbeServer"/>.
/// </summary>
public interface IProbeValidation
{
    /// <summary>
    /// The phone takes part in a validation: the native app, from version 0.12 on. False as well until its report has arrived, moments after it
    /// connected.
    /// </summary>
    bool PhoneTakesPart { get; }

    /// <summary>The last questions of the current session, oldest first, across interruptions.</summary>
    IReadOnlyList<ProbePing> Pings { get; }

    /// <summary>Asks more often than normal, for a finer measurement; null = as normal. Every phone answers these questions.</summary>
    void SetPingInterval(TimeSpan? interval);

    /// <summary>Cuts the connection without a goodbye, as a dead spot of the Wi-Fi would. The phone comes back by itself. False when none is connected.</summary>
    bool Interrupt();

    /// <summary>
    /// Shows a step on the phone, now and again after every interruption, until the next one. Null forgets it without telling the phone.
    /// </summary>
    void Show(ProbeCheckStep? step);

    /// <summary>The phone will not do the step that was shown.</summary>
    event Action<ProbeCheckSkip>? StepSkipped;

    /// <summary>
    /// Lets the phone send meaningless data as fast as it can, next to the sound, which goes first. Returns what arrived until
    /// <paramref name="bytes"/> or the time limit was reached or the connection was lost; null when the phone cannot do it.
    /// </summary>
    /// <param name="bytes">At most <see cref="ProbeProtocol.MaxTestBytes"/>.</param>
    /// <param name="limit">Time limit.</param>
    /// <param name="cancellationToken">Stops the phone.</param>
    Task<ProbeThroughput?> MeasureThroughputAsync(int bytes, TimeSpan limit, CancellationToken cancellationToken);

    /// <summary>
    /// Folder for recordings the phone makes for a validation (step <c>recording</c>). They never reach
    /// <see cref="IProbeServer.RecordingReceived"/>. Null (default) refuses them.
    /// </summary>
    void SetCheckRecordings(string? directory);

    /// <summary>A recording for a validation has arrived completely. The receiver owns the file.</summary>
    event Action<ProbeRecording>? CheckRecordingReceived;

    /// <summary>
    /// Shows positions of its own on the phone instead of those of the acoustic map; null returns to them. Meanwhile taps on the phone are raised
    /// as <see cref="CheckMeasurementRequested"/> only, so the acoustic map is not disturbed.
    /// </summary>
    void SetCheckMap(ProbeMap? map);

    /// <summary>"Measure here" on the phone, for a position of <see cref="SetCheckMap"/>. Also raised for a tap on the browser page.</summary>
    event Action<ProbeMeasurementRequest>? CheckMeasurementRequested;
}

/// <summary>The questions of one session. Thread-safe.</summary>
internal sealed class PingLog
{
    private const int Capacity = 2048; // three minutes at the fastest rate

    private readonly Lock _gate = new();
    private readonly ProbePing[] _entries = new ProbePing[Capacity];
    private long _count;

    /// <summary>Returns the handle for <see cref="Answered"/>.</summary>
    public long Sent(double at)
    {
        lock (_gate)
        {
            _entries[_count % Capacity] = new ProbePing(at, double.NaN);
            return _count++;
        }
    }

    public void Answered(long handle, double seconds)
    {
        lock (_gate)
            if (handle >= 0 && handle >= _count - Capacity && handle < _count) _entries[handle % Capacity] = _entries[handle % Capacity] with { Seconds = Math.Max(0, seconds) };
    }

    public ProbePing[] Read()
    {
        lock (_gate)
        {
            var length = (int)Math.Min(_count, Capacity);
            var result = new ProbePing[length];
            for (var i = 0; i < length; i++) result[i] = _entries[(_count - length + i) % Capacity];
            return result;
        }
    }
}

/// <summary>One measurement of the speed of the connection. Owned by the session; the receive loop adds, the caller waits.</summary>
internal sealed class DataTest(int wanted)
{
    private readonly Lock _gate = new();
    private readonly TaskCompletionSource _done = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private double _first = double.NaN, _last;
    private int _firstBytes, _received;

    public Task Done => _done.Task;

    /// <summary>False when the phone sends more than it was asked for.</summary>
    public bool Add(int bytes, double now)
    {
        lock (_gate)
        {
            if (bytes > wanted - _received) return false;
            if (double.IsNaN(_first)) (_first, _firstBytes) = (now, bytes);
            _last = now;
            _received += bytes;
            if (_received == wanted) _done.TrySetResult();
            return true;
        }
    }

    public void Stop() => _done.TrySetResult();

    /// <summary>The first piece only starts the watch: how long it was under way is not known.</summary>
    public ProbeThroughput Result
    {
        get { lock (_gate) return double.IsNaN(_first) ? new(0, 0) : new(_received - _firstBytes, _last - _first); }
    }
}
