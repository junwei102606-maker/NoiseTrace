using System.Net;
using Microsoft.Extensions.Logging;
using NoiseTrace.Core;
using NoiseTrace.Core.Audio;

namespace NoiseTrace.Probe;

/// <summary>State of the phone probe as a whole (listener plus the single phone session).</summary>
public enum ProbeState
{
    /// <summary>Nothing is listening. The initial state and the state after <see cref="IProbeServer.StopAsync"/>.</summary>
    Off,
    /// <summary>The HTTPS listener is up and waiting for a phone to pair (see <see cref="IProbeServer.Pairing"/>).</summary>
    Listening,
    /// <summary>A phone proved knowledge of the pairing token; the desktop user must confirm the code.</summary>
    AwaitingConfirmation,
    /// <summary>A confirmed phone is connected but is not sending audio right now.</summary>
    Connected,
    /// <summary>Audio chunks are arriving.</summary>
    Streaming,
    /// <summary>The connection dropped; the phone may resume without re-pairing until the grace period ends.</summary>
    Reconnecting,
    /// <summary>The listener is not running because of <see cref="ProbeStatus.ErrorReason"/>.</summary>
    Error,
}

/// <summary>Why the probe is in <see cref="ProbeState.Error"/>.</summary>
public enum ProbeErrorReason
{
    None,
    /// <summary>No usable IPv4 LAN interface was found.</summary>
    NoLanInterface,
    /// <summary>The chosen address could not be bound (it is not assigned to this PC, or access was denied).</summary>
    AddressUnavailable,
    /// <summary>The configured port is already in use.</summary>
    PortInUse,
    /// <summary>The certificate could not be created or loaded.</summary>
    CertificateFailure,
    /// <summary>Too many failed pairing attempts; the listener was stopped and must be re-enabled by the user.</summary>
    TooManyFailedAttempts,
    /// <summary>The bound address disappeared (Wi-Fi changed, cable unplugged).</summary>
    NetworkChanged,
    /// <summary>Unexpected failure; see <see cref="ProbeStatus.ErrorDetail"/>.</summary>
    Internal,
}

/// <summary>Coarse browser identification from the User-Agent of the WebSocket request.</summary>
public enum ProbeBrowserFamily
{
    Unknown,
    Chrome,
    Firefox,
    SamsungInternet,
    Edge,
    Opera,
    Safari,
    /// <summary>A client that does not look like a browser.</summary>
    Other,
    /// <summary>The native NoiseTrace app.</summary>
    NativeApp,
}

/// <summary>Which microphone path the native app got from the phone.</summary>
public enum ProbeCaptureSource
{
    /// <summary>Not reported (every browser).</summary>
    Unknown,
    /// <summary>The phone supports unprocessed capture and the app uses it.</summary>
    Unprocessed,
    /// <summary>The path meant for speech recognition: by the Android rules without noise suppression and automatic gain.</summary>
    VoiceRecognition,
    /// <summary>Any other path; the phone may process the sound.</summary>
    Other,
    /// <summary>Not a microphone: the artificial test signal of a debug build. Shown as simulated data.</summary>
    TestSignal,
}

/// <summary>What is known about the connected phone. Everything here was reported by the phone and is not verified.</summary>
public sealed record ProbeClientInfo
{
    /// <summary>True for the native app, which authenticated this PC by its key and has a key of its own.</summary>
    public bool IsNativeApp => Browser == ProbeBrowserFamily.NativeApp;
    /// <summary>Name the native app gave the phone (its model); empty for browsers.</summary>
    public string DeviceName { get; init; } = "";
    /// <summary><see cref="ProbeDevice.Id"/> of a phone with the native app, or null.</summary>
    public string? DeviceId { get; init; }
    /// <summary>Microphone path the native app uses.</summary>
    public ProbeCaptureSource CaptureSource { get; init; }
    public ProbeBrowserFamily Browser { get; init; }
    /// <summary>Major browser version, or the version of the native app; null when it could not be parsed.</summary>
    public string? BrowserVersion { get; init; }
    /// <summary>"Android", "iOS", "Windows", "macOS", "Linux" or "Other".</summary>
    public string Platform { get; init; } = "Other";
    /// <summary>User-Agent header (truncated to 256 characters).</summary>
    public string UserAgent { get; init; } = "";
    /// <summary>Remote IP address of the phone.</summary>
    public string RemoteAddress { get; init; } = "";
    /// <summary>Sample rate of the phone's AudioContext in Hz; 0 until the phone reported its capture settings.</summary>
    public int SampleRate { get; init; }
    /// <summary>Channel count of the capture track as reported by getSettings(); 0 when not reported.</summary>
    public int ChannelCount { get; init; }
    /// <summary>The browser's view of echo cancellation. "No" is not proof of unprocessed audio (OEM processing may remain).</summary>
    public Tristate EchoCancellation { get; init; }
    /// <summary>The browser's view of noise suppression.</summary>
    public Tristate NoiseSuppression { get; init; }
    /// <summary>The browser's view of automatic gain control.</summary>
    public Tristate AutoGainControl { get; init; }
    /// <summary>Input latency reported by the capture track in milliseconds, or null when the browser does not report it.</summary>
    public double? ReportedLatencyMs { get; init; }
    /// <summary>More about the phone, for validations; null for browsers and for apps before 0.12.</summary>
    public ProbePhoneReport? Report { get; init; }
    /// <summary>True once the phone has reported its capture settings at least once.</summary>
    public bool SettingsReported { get; init; }
}

/// <summary>A probe position the phone user can announce. <paramref name="Label"/> is shown on the phone as is.</summary>
public sealed record ProbePosition(string Id, string Label)
{
    /// <summary>Place on the device drawing, 0..1 with y downwards; NaN when there is none.</summary>
    public double X { get; init; } = double.NaN;
    public double Y { get; init; } = double.NaN;
    /// <summary>A measurement for this position exists.</summary>
    public bool IsMeasured { get; init; }
}

/// <summary>Whether and how the phone may measure positions of the acoustic map.</summary>
public enum ProbeMeasurementState
{
    /// <summary>Not now, for example because the acoustic map is not open on the PC.</summary>
    Unavailable,
    /// <summary>The phone may start a measurement.</summary>
    Ready,
    /// <summary>Waiting until handling noise has died away.</summary>
    Settling,
    /// <summary>Measuring; the phone must lie still.</summary>
    Measuring,
}

/// <summary>What the native app shows of the acoustic map. The browser page only uses the positions.</summary>
public sealed record ProbeMap
{
    /// <summary>Id of the device drawing (<c>tower</c>, <c>sff</c>, <c>laptop</c>, <c>custom</c>), which the app has as well; null = no drawing.</summary>
    public string? LayoutId { get; init; }
    public IReadOnlyList<ProbePosition> Positions { get; init; } = [];
    /// <summary>The position the PC would like to have next, or null.</summary>
    public string? WantedPositionId { get; init; }
    public ProbeMeasurementState Measurement { get; init; }
    /// <summary>The position being measured, while <see cref="Measurement"/> is Settling or Measuring.</summary>
    public string? MeasuredPositionId { get; init; }
    /// <summary>Length of the current phase in seconds; the phone counts down by itself.</summary>
    public double PhaseSeconds { get; init; }
}

/// <summary>The user of the native app tapped "measure here" or "cancel".</summary>
/// <param name="Start">True to start, false to cancel the running measurement.</param>
/// <param name="PositionId">The position to measure; null when cancelling.</param>
public sealed record ProbeMeasurementRequest(bool Start, string? PositionId);

/// <summary>The phone user tapped a position ("I am now at ..."), or cleared it (<see cref="PositionId"/> null).</summary>
/// <param name="PositionId">Id from the list set with <see cref="IProbeServer.SetPositions"/>, or null for "not at a listed position".</param>
/// <param name="Label">Label of that position at the time of the announcement.</param>
/// <param name="Timestamp">Seconds on the server's clock (<see cref="MonotonicClock.Shared"/> by default) when the message arrived.</param>
/// <param name="StartsMeasurement">True for the browser page, where the tap means "measure here". The native app has its own button
/// for that (<see cref="IProbeServer.MeasurementRequested"/>), so there a tap only says where the phone is.</param>
public sealed record ProbePositionAnnouncement(string? PositionId, string? Label, double Timestamp, bool StartsMeasurement = true);

/// <summary>The pairing offer currently on display: URL (with the one-time token in the fragment) and its QR code.</summary>
public sealed record PairingInfo
{
    /// <summary>
    /// https://&lt;ip&gt;:&lt;port&gt;/#&lt;token&gt;.2.&lt;key pin&gt;. One link for both clients: a browser opens the page, the native app
    /// reads the token and the pin. Contains a secret: show it, never log or persist it.
    /// </summary>
    public required string Url { get; init; }
    /// <summary>
    /// QR code modules, indexed [row, column] from the top-left corner; true = dark. The quiet zone is NOT included:
    /// draw at least 4 light modules around it.
    /// </summary>
    public required bool[,] QrModules { get; init; }
    /// <summary>Clock seconds when the token was issued.</summary>
    public double CreatedAt { get; init; }
    /// <summary>Clock seconds after which the token is refused.</summary>
    public double ExpiresAt { get; init; }
}

/// <summary>Immutable snapshot of the probe for the UI. Unknown numbers are NaN, never 0.</summary>
public sealed record ProbeStatus
{
    public ProbeState State { get; init; }
    public ProbeErrorReason ErrorReason { get; init; }
    /// <summary>Technical detail for the "Details" expander (exception message). Not localised.</summary>
    public string? ErrorDetail { get; init; }

    /// <summary>The bound LAN address, or null when nothing is listening.</summary>
    public IPAddress? Address { get; init; }
    /// <summary>The bound TCP port, or 0 when nothing is listening.</summary>
    public int Port { get; init; }
    /// <summary>https://&lt;ip&gt;:&lt;port&gt; (no token), or null when nothing is listening.</summary>
    public string? Origin { get; init; }
    /// <summary>SHA-256 fingerprint of the TLS certificate as colon-separated upper-case hex, for the expert check.</summary>
    public string? CertificateSha256 { get; init; }
    /// <summary>Expiry of the TLS certificate.</summary>
    public DateTimeOffset? CertificateNotAfter { get; init; }
    /// <summary>True when the certificate was loaded from disk rather than created for this run.</summary>
    public bool CertificateReused { get; init; }

    /// <summary>Seconds until the pairing token expires; 0 when expired; NaN when no token is on offer.</summary>
    public double PairingSecondsRemaining { get; init; } = double.NaN;
    /// <summary>Failed pairing attempts since the listener started or the last successful pairing.</summary>
    public int FailedAttempts { get; init; }
    /// <summary>Connections refused because a session was already active.</summary>
    public int RejectedConnections { get; init; }

    /// <summary>The four-digit code of the current session (also shown on the phone), or null.</summary>
    public string? ConfirmCode { get; init; }
    /// <summary>The paired phone, or null.</summary>
    public ProbeClientInfo? Client { get; init; }
    /// <summary>Counts the sessions of this server from 1; 0 without one. All numbers of the stream start again with a new session.</summary>
    public int Session { get; init; }

    /// <summary>Latest network round-trip time in milliseconds.</summary>
    public double RoundTripMs { get; init; } = double.NaN;
    /// <summary>Estimated (phone monotonic clock - PC clock) in seconds. Only differences over time are meaningful.</summary>
    public double ClockOffsetSeconds { get; init; } = double.NaN;
    /// <summary>Error bound of <see cref="ClockOffsetSeconds"/> in milliseconds (half the round trip of the best exchange).</summary>
    public double ClockOffsetUncertaintyMs { get; init; } = double.NaN;
    /// <summary>
    /// Rate error of the phone's sample clock relative to the PC clock in parts per million (positive = the phone delivers
    /// more samples per second than its nominal rate). NaN until about 20 s of audio have been received.
    /// </summary>
    public double DriftPpm { get; init; } = double.NaN;
    /// <summary>Age of the first sample of a chunk when it reaches the PC, smoothed, in milliseconds.</summary>
    public double LatencyMs { get; init; } = double.NaN;

    /// <summary>Sample rate of the incoming stream in Hz, 0 before the first chunk.</summary>
    public int SampleRate { get; init; }
    /// <summary>Encoding of the most recent chunk.</summary>
    public ProbeSampleFormat Format { get; init; }
    /// <summary>Seconds of audio accepted in this session.</summary>
    public double SecondsReceived { get; init; }
    /// <summary>Discontinuities in the received audio (dropped chunks, stalls, invalid chunks).</summary>
    public long Gaps { get; init; }
    /// <summary>Frames known to be missing (from the frame-index timeline).</summary>
    public long FramesLost { get; init; }
    /// <summary>Received payload rate over the last second.</summary>
    public double BytesPerSecond { get; init; }
    /// <summary>The phone reports that the page is hidden or the screen is locked.</summary>
    public bool PageHidden { get; init; }
    /// <summary>Whether the screen of the phone is on. Unknown for browsers and for apps before 0.12.</summary>
    public Tristate ScreenOn { get; init; }
    /// <summary>Whether the app is the one the user sees. Unknown for browsers and for apps before 0.12.</summary>
    public Tristate AppVisible { get; init; }
    /// <summary>Frames that arrived again after an interruption and were left out, so that nothing is heard twice.</summary>
    public long FramesResent { get; init; }
    /// <summary>Clock seconds at which the last sound arrived; NaN before the first.</summary>
    public double LastAudioAt { get; init; } = double.NaN;
    /// <summary>Automatic resumes in this session.</summary>
    public int Reconnects { get; init; }
    /// <summary>Seconds left for the phone to resume while <see cref="State"/> is Reconnecting; NaN otherwise.</summary>
    public double ReconnectSecondsRemaining { get; init; } = double.NaN;
    /// <summary>The position the phone user last announced, or null.</summary>
    public string? AnnouncedPositionId { get; init; }
}

/// <summary>Options for <see cref="IProbeServer.StartAsync"/>.</summary>
public sealed record ProbeServerOptions
{
    /// <summary>
    /// Folder for the persisted certificate (for example %LOCALAPPDATA%\NoiseTrace\probe). Created when missing.
    /// </summary>
    public required string CertificateDirectory { get; init; }

    /// <summary>The IPv4 address to bind. Null selects the first entry of <see cref="LanInterfaces.GetCandidates"/>.</summary>
    public IPAddress? Address { get; init; }

    /// <summary>
    /// TCP port; 0 (default) lets the OS pick a random free port from the dynamic range (49152-65535). Once a phone with the
    /// native app is paired, the last port is used again if it is free, because that is where the phone looks for this PC.
    /// </summary>
    public int Port { get; init; }

    /// <summary>Discard the stored certificate and key ("Reset probe certificate"). Forgets every paired phone.</summary>
    public bool ForceNewCertificate { get; init; }

    /// <summary>
    /// Protects the certificate file at rest. Null uses Windows DPAPI (CurrentUser); on other systems a null value
    /// means the certificate is kept in memory only.
    /// </summary>
    public ISecretProtector? SecretProtector { get; init; }

    /// <summary>
    /// Folder for recordings that a phone with the native app sends (<see cref="IProbeServer.RecordingReceived"/>). Null (default)
    /// refuses them.
    /// </summary>
    public string? RecordingsDirectory { get; init; }

    /// <summary>Lifetime of a pairing token.</summary>
    public TimeSpan PairingTokenLifetime { get; init; } = TimeSpan.FromSeconds(300);

    /// <summary>How long a confirmed phone may be gone before the session is dropped.</summary>
    public TimeSpan ReconnectGracePeriod { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>How long the desktop user has to confirm or reject the code.</summary>
    public TimeSpan ConfirmationTimeout { get; init; } = TimeSpan.FromSeconds(120);

    /// <summary>
    /// Time allowed for the hello/challenge/auth exchange after the WebSocket upgrade. A slow phone needs a few seconds: its
    /// signature is made in secure hardware.
    /// </summary>
    public TimeSpan HandshakeTimeout { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>A connection that sent nothing for this long is dropped.</summary>
    public TimeSpan IdleTimeout { get; init; } = TimeSpan.FromSeconds(15);

    /// <summary>Failed pairing attempts after which the listener stops (<see cref="ProbeErrorReason.TooManyFailedAttempts"/>).</summary>
    public int MaxFailedAttempts { get; init; } = 5;

    /// <summary>Interval of the time-sync pings after the initial burst.</summary>
    public TimeSpan PingInterval { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>Stop with <see cref="ProbeErrorReason.NetworkChanged"/> when the bound address disappears.</summary>
    public bool MonitorNetworkChanges { get; init; } = true;
}

/// <summary>Thrown by <see cref="IProbeServer.StartAsync"/> when the listener could not be started.</summary>
public sealed class ProbeServerException : Exception
{
    public ProbeServerException(ProbeErrorReason reason, string message, Exception? inner = null)
        : base(message, inner)
    {
        Reason = reason;
    }

    /// <summary>The same reason that <see cref="ProbeStatus.ErrorReason"/> reports.</summary>
    public ProbeErrorReason Reason { get; }
}

/// <summary>
/// A phone that passed the token challenge and waits for the desktop user to compare the code.
/// Thread-safe; <see cref="Confirm"/> and <see cref="Reject"/> may be called from any thread, once.
/// </summary>
public sealed class PendingConfirmation
{
    private readonly Func<PendingConfirmation, bool, bool> _resolve;

    internal PendingConfirmation(string code, ProbeClientInfo client, double expiresAt,
        Func<PendingConfirmation, bool, bool> resolve)
    {
        Code = code;
        Client = client;
        ExpiresAt = expiresAt;
        _resolve = resolve;
    }

    /// <summary>The four digits that the phone shows as well.</summary>
    public string Code { get; }

    /// <summary>Browser and address of the phone that is asking.</summary>
    public ProbeClientInfo Client { get; }

    /// <summary>Clock seconds after which the request is rejected automatically.</summary>
    public double ExpiresAt { get; }

    /// <summary>Accepts the phone. Returns false when the request is no longer pending (timed out, phone left).</summary>
    public bool Confirm() => _resolve(this, true);

    /// <summary>Refuses the phone and issues a fresh pairing token. Returns false when the request is no longer pending.</summary>
    public bool Reject() => _resolve(this, false);
}

/// <summary>
/// The desktop application's only entry point to the phone probe.
/// <para>Threading: every member is thread-safe. Events are raised one at a time, in order, on a background
/// thread (never the caller's thread and never while internal locks are held); marshal to the UI thread yourself.</para>
/// </summary>
public interface IProbeServer : IAsyncDisposable
{
    /// <summary>A fresh snapshot. Cheap enough to poll from a render tick.</summary>
    ProbeStatus Status { get; }

    /// <summary>Raised on every state change, and about once per second while a phone session exists.</summary>
    event Action<ProbeStatus>? StatusChanged;

    /// <summary>Raised when a phone passed the token challenge. Show the code and call Confirm() or Reject().</summary>
    event Action<PendingConfirmation>? ConfirmationRequested;

    /// <summary>Raised when the phone user announces a position.</summary>
    event Action<ProbePositionAnnouncement>? PositionAnnounced;

    /// <summary>Raised when the pairing offer changes (new token, or null when no pairing is possible right now).</summary>
    event Action<PairingInfo?>? PairingChanged;

    /// <summary>The current pairing offer, or null (not listening, or a session is active).</summary>
    PairingInfo? Pairing { get; }

    /// <summary>Time until the current pairing token expires; zero when expired or when there is none.</summary>
    TimeSpan PairingRemaining { get; }

    /// <summary>The request waiting for the desktop user, or null.</summary>
    PendingConfirmation? PendingConfirmation { get; }

    /// <summary>
    /// Creates an <see cref="IAudioSource"/> that delivers the phone's audio (<see cref="AudioSourceKind.PhoneProbe"/>,
    /// real data). May be called before a phone is connected. The caller owns and disposes the source; disposing it
    /// does not end the phone session. See <see cref="ProbeAudioSource"/> for its states.
    /// </summary>
    IAudioSource CreateAudioSource();

    /// <summary>Candidate LAN interfaces, best first, for an interface picker.</summary>
    IReadOnlyList<LanInterfaceInfo> GetCandidateInterfaces();

    /// <summary>
    /// Creates or loads the certificate, binds the HTTPS listener to one IPv4 address and issues a pairing token.
    /// Throws <see cref="ProbeServerException"/> (and enters <see cref="ProbeState.Error"/>) when that fails,
    /// <see cref="InvalidOperationException"/> when already started.
    /// </summary>
    Task StartAsync(ProbeServerOptions options, CancellationToken cancellationToken = default);

    /// <summary>Ends the session, closes the listener and releases the port. Safe to call in any state.</summary>
    Task StopAsync();

    /// <summary>Replaces the pairing token (new URL, new QR, full lifetime). Returns null unless the state is Listening.</summary>
    PairingInfo? RegeneratePairing();

    /// <summary>Ends the phone session (the phone is told) and returns to Listening with a fresh token.</summary>
    void Disconnect();

    /// <summary>
    /// Sets the positions offered on the phone (at most 64; ids up to 64 and labels up to 80 characters).
    /// Labels are shown as given, so pass them in the language the user reads. Pushed immediately when connected.
    /// </summary>
    void SetPositions(IReadOnlyList<ProbePosition> positions);

    // The members below serve the native app. They have empty defaults so that test doubles need not care.

    /// <summary>
    /// Sets everything the phone shows of the acoustic map: like <see cref="SetPositions"/>, plus the drawing, the wanted
    /// position and the state of a measurement. Call it whenever one of these changes.
    /// </summary>
    void SetMap(ProbeMap map) => SetPositions(map.Positions);

    /// <summary>Raised when the phone user asks to start or cancel a measurement. Only raised in a fitting <see cref="ProbeMap.Measurement"/> state.</summary>
    event Action<ProbeMeasurementRequest>? MeasurementRequested { add { } remove { } }

    /// <summary>Raised when a recording has arrived completely.</summary>
    event Action<ProbeRecording>? RecordingReceived { add { } remove { } }

    /// <summary>What a validation needs, or null when this implementation has none of it.</summary>
    IProbeValidation? Validation => this as IProbeValidation;

    /// <summary>Phones that may connect without a new code, latest first. Known after the first start.</summary>
    IReadOnlyList<ProbeDevice> PairedDevices => [];

    /// <summary>Raised when <see cref="PairedDevices"/> changed.</summary>
    event Action? PairedDevicesChanged { add { } remove { } }

    /// <summary>Removes a phone from the list and ends its session. It has to scan a new code to come back. False when it is not on the list.</summary>
    bool ForgetDevice(string id) => false;
}

/// <summary>Protects a secret at rest. The default implementation is Windows DPAPI for the current user.</summary>
public interface ISecretProtector
{
    /// <summary>Returns an opaque protected blob.</summary>
    byte[] Protect(ReadOnlySpan<byte> plaintext);

    /// <summary>Reverses <see cref="Protect"/>. Throws <see cref="System.Security.Cryptography.CryptographicException"/> on failure.</summary>
    byte[] Unprotect(ReadOnlySpan<byte> protectedData);
}

/// <summary>Localisation keys (Strings\probe.*.json) for the enums of this module.</summary>
public static class ProbeText
{
    /// <summary>Key of the short state label, e.g. "probe.state.listening".</summary>
    public static string StateKey(ProbeState state) => state switch
    {
        ProbeState.Off => "probe.state.off",
        ProbeState.Listening => "probe.state.listening",
        ProbeState.AwaitingConfirmation => "probe.state.awaitingConfirmation",
        ProbeState.Connected => "probe.state.connected",
        ProbeState.Streaming => "probe.state.streaming",
        ProbeState.Reconnecting => "probe.state.reconnecting",
        _ => "probe.state.error",
    };

    /// <summary>Key of the sentence explaining an error, e.g. "probe.error.portInUse".</summary>
    public static string ErrorKey(ProbeErrorReason reason) => reason switch
    {
        ProbeErrorReason.None => "probe.error.none",
        ProbeErrorReason.NoLanInterface => "probe.error.noLanInterface",
        ProbeErrorReason.AddressUnavailable => "probe.error.addressUnavailable",
        ProbeErrorReason.PortInUse => "probe.error.portInUse",
        ProbeErrorReason.CertificateFailure => "probe.error.certificateFailure",
        ProbeErrorReason.TooManyFailedAttempts => "probe.error.tooManyFailedAttempts",
        ProbeErrorReason.NetworkChanged => "probe.error.networkChanged",
        _ => "probe.error.internal",
    };

    /// <summary>Key of the browser name, e.g. "probe.browser.chrome".</summary>
    public static string BrowserKey(ProbeBrowserFamily browser) => browser switch
    {
        ProbeBrowserFamily.Chrome => "probe.browser.chrome",
        ProbeBrowserFamily.Firefox => "probe.browser.firefox",
        ProbeBrowserFamily.SamsungInternet => "probe.browser.samsungInternet",
        ProbeBrowserFamily.Edge => "probe.browser.edge",
        ProbeBrowserFamily.Opera => "probe.browser.opera",
        ProbeBrowserFamily.Safari => "probe.browser.safari",
        ProbeBrowserFamily.Other => "probe.browser.other",
        ProbeBrowserFamily.NativeApp => "probe.browser.nativeApp",
        _ => "probe.browser.unknown",
    };

    /// <summary>Key of the display name of the phone audio source.</summary>
    public const string SourceNameKey = "probe.source.name";
}

internal static class ProbeLog
{
    public static ILogger Create(ILoggerFactory? factory) =>
        factory?.CreateLogger("NoiseTrace.Probe") ?? Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;
}
