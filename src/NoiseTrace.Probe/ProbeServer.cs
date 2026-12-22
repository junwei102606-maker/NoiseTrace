using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Net.Codecrete.QrCodeGenerator;
using NoiseTrace.Core;
using NoiseTrace.Core.Audio;

namespace NoiseTrace.Probe;

/// <summary>
/// The phone probe: an HTTPS listener on one LAN address, one phone session at a time, pairing by a one-time token
/// plus a code the desktop user confirms. Phones with the native app are remembered by their public key and may return
/// without a new code. See docs/PROBE_PROTOCOL.md for the protocol.
/// <para>Nothing listens before <see cref="StartAsync"/> or after <see cref="StopAsync"/>.</para>
/// <para>Locking: <c>_gate</c> protects the session state. While it is held, neither the stream processor, nor the
/// audio sources, nor event handlers are called; that keeps handlers free to call back into this class.</para>
/// </summary>
public sealed partial class ProbeServer : IProbeServer
{
    private const double StreamingWindowSeconds = 1.0;
    private const int TicksPerSecond = 4;
    private const int PingBurst = 10;
    private const int MaxPositions = 64;
    private const int MaxPositionIdLength = 64;
    private const int MaxPositionLabelLength = 80;
    private const double TextMessagesPerSecond = 20;
    private const double TextMessageBurst = 100;
    private static readonly TimeSpan PingBurstInterval = TimeSpan.FromMilliseconds(200);
    private static readonly TimeSpan NetworkSettleTime = TimeSpan.FromSeconds(2);

    private readonly IClock _clock;
    private readonly ILogger _log;
    private readonly ProbeSourceHub _hub = new();
    private readonly SemaphoreSlim _lifecycle = new(1, 1);
    private readonly Lock _gate = new();

    // Event pump: handlers run one at a time, in order, on the thread pool.
    private readonly Lock _eventGate = new();
    private readonly Queue<Action> _eventQueue = new();
    private bool _eventPumpActive;

    // Guarded by _gate.
    private ProbeState _state;
    private ProbeErrorReason _errorReason;
    private string? _errorDetail;
    private Listener? _listener;
    private PairingToken? _token;
    private Session? _session;
    private PendingConfirmation? _pending;
    private bool _lastSessionLost;
    private int _failedAttempts;
    private int _sessions;
    private int _rejectedConnections;
    private ProbeMap _map = new();
    private ProbeDeviceStore? _store;
    private bool _disposed;

    /// <param name="loggerFactory">Optional. Secrets (tokens, codes, the pairing URL) are never logged.</param>
    /// <param name="clock">Time base for block timestamps; defaults to <see cref="MonotonicClock.Shared"/>.</param>
    public ProbeServer(ILoggerFactory? loggerFactory = null, IClock? clock = null)
    {
        _clock = clock ?? MonotonicClock.Shared;
        _log = ProbeLog.Create(loggerFactory);
    }

    /// <inheritdoc />
    public event Action<ProbeStatus>? StatusChanged;

    /// <inheritdoc />
    public event Action<PendingConfirmation>? ConfirmationRequested;

    /// <inheritdoc />
    public event Action<ProbePositionAnnouncement>? PositionAnnounced;

    /// <inheritdoc />
    public event Action<PairingInfo?>? PairingChanged;

    /// <inheritdoc />
    public event Action<ProbeMeasurementRequest>? MeasurementRequested;

    /// <inheritdoc />
    public event Action<ProbeRecording>? RecordingReceived;

    /// <inheritdoc />
    public event Action? PairedDevicesChanged;

    /// <inheritdoc />
    public ProbeStatus Status
    {
        get
        {
            ProbeStatus status;
            Session? session;
            lock (_gate)
            {
                status = BuildStatusLocked();
                session = _session;
            }
            return AddStreamNumbers(status, session);
        }
    }

    /// <inheritdoc />
    public PairingInfo? Pairing
    {
        get { lock (_gate) return _token?.Info; }
    }

    /// <inheritdoc />
    public TimeSpan PairingRemaining
    {
        get
        {
            lock (_gate)
                return _token is null ? TimeSpan.Zero : TimeSpan.FromSeconds(Math.Max(0, _token.Info.ExpiresAt - _clock.Now));
        }
    }

    /// <inheritdoc />
    public PendingConfirmation? PendingConfirmation
    {
        get { lock (_gate) return _pending; }
    }

    /// <inheritdoc />
    public IAudioSource CreateAudioSource() => new ProbeAudioSource(_hub, _clock);

    /// <inheritdoc />
    public IReadOnlyList<LanInterfaceInfo> GetCandidateInterfaces() => LanInterfaces.GetCandidates();

    /// <inheritdoc />
    public IReadOnlyList<ProbeDevice> PairedDevices
    {
        get
        {
            ProbeDeviceStore? store;
            lock (_gate) store = _store;
            return store is null ? [] : [.. store.Devices.OrderByDescending(d => d.LastSeen)];
        }
    }

    /// <inheritdoc />
    public bool ForgetDevice(string id)
    {
        lock (_gate)
        {
            if (_store is null || !_store.Remove(id)) return false;
            if (_session?.DeviceId == id) EndSessionLocked(NativeByeReason.Revoked, lost: false);
            Post(() => PairedDevicesChanged?.Invoke());
        }
        SyncSources();
        return true;
    }

    /// <inheritdoc />
    public async Task StartAsync(ProbeServerOptions options, CancellationToken cancellationToken = default)
    {
        Validate(options);
        await _lifecycle.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_listener is not null) throw new InvalidOperationException("The phone probe is already running.");
            try
            {
                await StartCoreAsync(options, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                var failure = ex as ProbeServerException ??
                              new ProbeServerException(ProbeErrorReason.Internal, ex.Message, ex);
                _log.LogWarning(ex, "Phone probe could not start: {Reason}", failure.Reason);
                SetStopped(ProbeState.Error, failure.Reason, failure.Message);
                throw failure;
            }
        }
        finally
        {
            _lifecycle.Release();
        }
    }

    /// <inheritdoc />
    public Task StopAsync() => StopAsync(null, ProbeState.Off, ProbeErrorReason.None, null);

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        _disposed = true;
        await StopAsync().ConfigureAwait(false);
    }

    /// <inheritdoc />
    public PairingInfo? RegeneratePairing()
    {
        lock (_gate)
        {
            if (_state != ProbeState.Listening || _listener is null) return null;
            IssueTokenLocked(_listener);
            PublishStatusLocked();
            return _token!.Info;
        }
    }

    /// <inheritdoc />
    public void Disconnect()
    {
        lock (_gate)
        {
            if (_session is null) return;
            EndSessionLocked(ByeReason.Disconnected, lost: false);
        }
        SyncSources();
    }

    /// <inheritdoc />
    public void SetPositions(IReadOnlyList<ProbePosition> positions)
    {
        ProbeMap map;
        lock (_gate) map = _map;
        SetMap(map with { Positions = positions });
    }

    /// <inheritdoc />
    public void SetMap(ProbeMap map)
    {
        Validate(map);
        lock (_gate)
        {
            _map = map with { Positions = [.. map.Positions] };
            if (_checkMap is null) ShareMapLocked(); // while a validation shows positions of its own, this one waits
        }
    }

    private static void Validate(ProbeMap map)
    {
        ArgumentNullException.ThrowIfNull(map);
        var positions = map.Positions;
        ArgumentNullException.ThrowIfNull(positions);
        if (positions.Count > MaxPositions)
            throw new ArgumentException($"At most {MaxPositions} positions are supported.", nameof(map));
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var position in positions)
        {
            if (string.IsNullOrEmpty(position.Id) || position.Id.Length > MaxPositionIdLength || !ids.Add(position.Id))
                throw new ArgumentException($"Position ids must be unique and 1 to {MaxPositionIdLength} characters long.", nameof(map));
            if (string.IsNullOrWhiteSpace(position.Label) || position.Label.Length > MaxPositionLabelLength)
                throw new ArgumentException($"Position labels must be 1 to {MaxPositionLabelLength} characters long.", nameof(map));
        }

    }

    // ---------------------------------------------------------------- lifecycle

    private static void Validate(ProbeServerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.CertificateDirectory);
        ArgumentOutOfRangeException.ThrowIfNegative(options.Port);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(options.Port, IPEndPoint.MaxPort);
        ArgumentOutOfRangeException.ThrowIfLessThan(options.MaxFailedAttempts, 1);
        if (options.Address is { } address &&
            (address.AddressFamily != AddressFamily.InterNetwork || address.Equals(IPAddress.Any) || address.Equals(IPAddress.Broadcast)))
            throw new ArgumentException("The probe listens on one specific IPv4 address.", nameof(options));
    }

    private async Task StartCoreAsync(ProbeServerOptions options, CancellationToken cancellationToken)
    {
        // A public address is only used when the user picks it explicitly.
        var address = options.Address ?? LanInterfaces.GetCandidates()
            .FirstOrDefault(c => c.IsPrivateRange || c.IsLinkLocal)?.Address;
        if (address is null)
            throw new ProbeServerException(ProbeErrorReason.NoLanInterface, "No network adapter with a private IPv4 address is up.");
        if (!LanInterfaces.IsAssigned(address))
            throw new ProbeServerException(ProbeErrorReason.AddressUnavailable, $"{address} is not assigned to this PC.");

        ProbeCertificate certificate;
        try
        {
            certificate = await Task.Run(() => ProbeCertificates.LoadOrCreate(options.CertificateDirectory, address,
                _clock.UtcNow, options.ForceNewCertificate, options.SecretProtector), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is CryptographicException or PlatformNotSupportedException)
        {
            throw new ProbeServerException(ProbeErrorReason.CertificateFailure, ex.Message, ex);
        }
        if (certificate.PersistenceWarning is { } warning) _log.LogInformation("Probe certificate: {Detail}", warning);

        ProbeHost host;
        ProbeDeviceStore store;
        try
        {
            store = new ProbeDeviceStore(options.CertificateDirectory, certificate.PublicKeyPin, options.SecretProtector);
            if (store.Warning is { } storeWarning) _log.LogWarning("{Detail}", storeWarning);
            host = await StartHostAsync(address, options.Port, store.Port, certificate, cancellationToken).ConfigureAwait(false);
            store.Port = host.Port;
        }
        catch
        {
            certificate.Dispose();
            throw;
        }

        var listener = new Listener(options, address, certificate, host);
        lock (_gate)
        {
            _listener = listener;
            _store = store;
            Post(() => PairedDevicesChanged?.Invoke());
            _errorReason = ProbeErrorReason.None;
            _errorDetail = null;
            _failedAttempts = 0;
            _rejectedConnections = 0;
            _lastSessionLost = false;
            _state = ProbeState.Listening;
            IssueTokenLocked(listener);
            PublishStatusLocked();
        }
        SyncSources();
        listener.Ticker = Task.Run(() => TickLoopAsync(listener), CancellationToken.None);
        if (options.MonitorNetworkChanges)
        {
            listener.NetworkHandler = (_, _) => _ = CheckAddressAsync(listener);
            NetworkChange.NetworkAddressChanged += listener.NetworkHandler;
        }
        _log.LogInformation("Phone probe listening on {Address}:{Port}", address, host.Port);
    }

    /// <summary>Paired phones look for this PC on the port of the last time, so that one is tried first when no port was chosen.</summary>
    private async Task<ProbeHost> StartHostAsync(IPAddress address, int port, int lastPort, ProbeCertificate certificate, CancellationToken cancellationToken)
    {
        if (port == 0 && lastPort != 0)
        {
            try
            {
                return await ProbeHost.StartAsync(address, lastPort, certificate.Certificate, RunConnectionAsync, cancellationToken).ConfigureAwait(false);
            }
            catch (ProbeServerException ex) when (ex.Reason == ProbeErrorReason.PortInUse)
            {
                _log.LogInformation("The last phone probe port is in use; paired phones need the new code once");
            }
        }
        return await ProbeHost.StartAsync(address, port, certificate.Certificate, RunConnectionAsync, cancellationToken).ConfigureAwait(false);
    }

    /// <param name="only">Stop only when this listener is still the current one; null stops whatever is running.</param>
    private async Task StopAsync(Listener? only, ProbeState finalState, ProbeErrorReason reason, string? detail)
    {
        await _lifecycle.WaitAsync().ConfigureAwait(false);
        try
        {
            Listener? listener;
            List<ProbeConnection> connections;
            lock (_gate)
            {
                listener = _listener;
                if (only is not null && !ReferenceEquals(only, listener)) return;
                connections = listener is null ? [] : [.. listener.Connections];
            }
            if (listener is null)
            {
                SetStopped(finalState, reason, detail);
                return;
            }

            if (listener.NetworkHandler is not null) NetworkChange.NetworkAddressChanged -= listener.NetworkHandler;
            listener.Stopping.Cancel();
            foreach (var connection in connections)
                connection.Close(ServerMessages.Bye(reason == ProbeErrorReason.TooManyFailedAttempts ? ByeReason.Locked : ByeReason.Stopping));
            SetStopped(finalState, reason, detail);

            await listener.WaitForConnectionsAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            await listener.Ticker.ConfigureAwait(false);
            await listener.Host.DisposeAsync().ConfigureAwait(false);
            listener.Certificate.Dispose();
            listener.Stopping.Dispose();
            _log.LogInformation("Phone probe stopped: {State} {Reason}", finalState, reason);
        }
        finally
        {
            _lifecycle.Release();
        }
    }

    private void SetStopped(ProbeState state, ProbeErrorReason reason, string? detail)
    {
        lock (_gate)
        {
            var changed = _state != state || _errorReason != reason;
            _listener = null;
            _session = null;
            _pending = null;
            _lastSessionLost = false;
            _state = state;
            _errorReason = reason;
            _errorDetail = detail;
            if (_token is not null)
            {
                _token = null;
                Post(() => PairingChanged?.Invoke(null));
            }
            if (changed) PublishStatusLocked();
        }
        SyncSources();
    }

    private async Task CheckAddressAsync(Listener listener)
    {
        // Adapters often drop and regain the address within moments (Wi-Fi roaming, DHCP renewal).
        try
        {
            await Task.Delay(NetworkSettleTime, listener.Stopping.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException)
        {
            return;
        }
        if (LanInterfaces.IsAssigned(listener.Address)) return;
        await StopAsync(listener, ProbeState.Error, ProbeErrorReason.NetworkChanged,
            $"{listener.Address} is no longer assigned to this PC.").ConfigureAwait(false);
    }

    private async Task TickLoopAsync(Listener listener)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1.0 / TicksPerSecond));
        var count = 0;
        try
        {
            while (await timer.WaitForNextTickAsync(listener.Stopping.Token).ConfigureAwait(false))
            {
                try
                {
                    Tick(listener, ++count % TicksPerSecond == 0);
                }
                catch (Exception ex)
                {
                    _log.LogError(ex, "Phone probe housekeeping failed");
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void Tick(Listener listener, bool wholeSecond)
    {
        Session? session;
        lock (_gate) session = _session;
        var lastAudio = session?.Stream.LastAudioAt ?? double.NegativeInfinity; // outside _gate, see the class remarks

        lock (_gate)
        {
            var now = _clock.Now;
            if (!ReferenceEquals(session, _session) || !ReferenceEquals(listener, _listener)) return;

            if (session is null)
            {
                if (_token is { ExpiryPublished: false } token && now >= token.Info.ExpiresAt)
                {
                    token.ExpiryPublished = true;
                    PublishStatusLocked();
                }
                return;
            }

            if (!session.Confirmed && now >= session.ConfirmBy)
            {
                EndSessionLocked(ByeReason.Timeout, lost: false);
            }
            else if (session.Connection is null)
            {
                if (now >= session.GraceUntil) EndSessionLocked(ByeReason.Expired, lost: true);
            }
            else if (now - session.Connection.LastReceiveAt > listener.Options.IdleTimeout.TotalSeconds)
            {
                session.Connection.Abort(); // the receive loop ends and reports the loss
            }
            else if (_state == ProbeState.Streaming && now - lastAudio > StreamingWindowSeconds)
            {
                session.IsStreaming = false;
                _state = ProbeState.Connected;
                PublishStatusLocked();
            }

            if (wholeSecond && ReferenceEquals(session, _session))
            {
                var bytes = Interlocked.Read(ref session.BytesReceived);
                var elapsed = now - session.RateMeasuredAt;
                if (elapsed > 0) session.BytesPerSecond = (bytes - session.RateMeasuredBytes) / elapsed;
                session.RateMeasuredAt = now;
                session.RateMeasuredBytes = bytes;
                PublishStatusLocked();
            }
        }
        SyncSources();
    }

    // ---------------------------------------------------------------- connection

    private async Task RunConnectionAsync(WebSocket socket, ProbeClientInfo client, int version, CancellationToken hostStopping)
    {
        await using var connection = new ProbeConnection(socket, _clock, hostStopping);
        Listener? listener;
        lock (_gate)
        {
            listener = _listener;
            if (listener is null || listener.Stopping.IsCancellationRequested) return;
            listener.Connections.Add(connection);
        }

        Session? session = null;
        var ended = false; // the phone said goodbye or broke the protocol: no resume
        using var files = new ProbeFileReceiver(listener.Options.RecordingsDirectory, () => _checkDirectory, () => _clock.UtcNow);
        try
        {
            session = await HandshakeAsync(listener, connection, client, version).ConfigureAwait(false);
            if (session is not null)
            {
                connection.Pings = session.Pings;
                _ = PingLoopAsync(listener, connection);
                ended = await ReceiveLoopAsync(session, connection, files).ConfigureAwait(false);
            }
            else
            {
                await DrainAsync(connection).ConfigureAwait(false);
            }
        }
        catch (ProbeProtocolViolationException ex)
        {
            _log.LogInformation("Phone connection closed, protocol violation: {Detail}", ex.Message);
            connection.Close(ServerMessages.Bye(ByeReason.Protocol));
            ended = true;
            if (session is null) RegisterFailedAttempt(listener);
            await DrainAsync(connection).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is OperationCanceledException or WebSocketException or IOException or ObjectDisposedException)
        {
            // The connection is gone; whether the session survives is decided below.
        }
        finally
        {
            lock (_gate)
            {
                if (session is not null && ReferenceEquals(session, _session) && ReferenceEquals(session.Connection, connection))
                {
                    session.Connection = null;
                    if (ended || !session.Confirmed)
                    {
                        EndSessionLocked(null, lost: !ended);
                    }
                    else
                    {
                        session.IsStreaming = false;
                        session.GraceUntil = _clock.Now + listener.Options.ReconnectGracePeriod.TotalSeconds;
                        _state = ProbeState.Reconnecting;
                        PublishStatusLocked();
                    }
                }
            }
            SyncSources();
            await connection.DisposeAsync().ConfigureAwait(false);
            lock (_gate) listener.Remove(connection);
        }
    }

    /// <summary>Reads and ignores whatever still arrives until the phone closes or the close timeout ends the connection.</summary>
    private static async Task DrainAsync(ProbeConnection connection)
    {
        try
        {
            while (await connection.ReceiveAsync(connection.Aborted).ConfigureAwait(false) != WebSocketMessageType.Close)
            {
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or WebSocketException or IOException
                                       or ObjectDisposedException or ProbeProtocolViolationException)
        {
        }
    }

    private async Task PingLoopAsync(Listener listener, ProbeConnection connection)
    {
        try
        {
            var token = connection.Aborted;
            for (var i = 0; !connection.IsClosing; i++)
            {
                connection.SendPing();
                TimeSpan? wanted;
                Task changed;
                lock (_gate) (wanted, changed) = (_pingInterval, _pingIntervalChanged.Task);
                await Task.WhenAny(Task.Delay(wanted ?? (i < PingBurst ? PingBurstInterval : listener.Options.PingInterval), token), changed).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException)
        {
        }
    }

    /// <summary>hello, challenge, auth, welcome. Returns null when the phone was refused (it has been told why).</summary>
    private async Task<Session?> HandshakeAsync(Listener listener, ProbeConnection connection, ProbeClientInfo client, int version)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(connection.Aborted);
        timeout.CancelAfter(listener.Options.HandshakeTimeout);

        string mode, clientNonceText, sessionId, clockId, deviceId;
        using (var hello = await ReceiveJsonAsync(connection, "hello", timeout.Token).ConfigureAwait(false))
        {
            var root = hello.RootElement;
            if (!ClientJson.TryGetInt(root, "proto", out var proto)) throw new ProbeProtocolViolationException("hello without proto");
            if (proto != version) return Refuse(connection, ByeReason.Unsupported);
            mode = ClientJson.GetString(root, "mode", 16) ?? "";
            clientNonceText = ClientJson.GetString(root, "nonce", 64) ?? "";
            sessionId = ClientJson.GetString(root, "session", 64) ?? "";
            clockId = ClientJson.GetString(root, "clock", 64) ?? "";
            deviceId = ClientJson.GetString(root, "device", 64) ?? "";
        }
        if (!PairingCrypto.TryFromBase64Url(clientNonceText, ProbeProtocol.NonceBytes, out var clientNonce))
            throw new ProbeProtocolViolationException("bad client nonce");
        if (version == ProbeProtocol.NativeVersion)
            return await AuthenticateNativeAsync(listener, connection, client, mode, clientNonce, deviceId, clockId, timeout.Token).ConfigureAwait(false);
        if (mode is not ("pair" or "resume")) throw new ProbeProtocolViolationException("unknown mode");
        var pairing = mode == "pair";

        // Refuse early what cannot succeed. None of these count as a failed attempt: they happen to honest users.
        byte[] key;
        lock (_gate)
        {
            if (pairing)
            {
                if (_session is not null)
                {
                    _rejectedConnections++;
                    PublishStatusLocked();
                    return Refuse(connection, ByeReason.Busy);
                }
                if (_token is null || _clock.Now >= _token.Info.ExpiresAt) return Refuse(connection, ByeReason.Expired);
                key = _token.Secret;
            }
            else
            {
                if (_session is null || _session.Id != sessionId) return Refuse(connection, ByeReason.Expired);
                key = _session.ResumeSecret;
            }
        }

        var serverNonce = PairingCrypto.RandomBytes(ProbeProtocol.NonceBytes);
        connection.Send(ServerMessages.Challenge(serverNonce, version));

        byte[] mac;
        using (var auth = await ReceiveJsonAsync(connection, "auth", timeout.Token).ConfigureAwait(false))
        {
            if (!PairingCrypto.TryFromBase64Url(ClientJson.GetString(auth.RootElement, "mac", 64), HMACSHA256.HashSizeInBytes, out mac))
                throw new ProbeProtocolViolationException("bad mac encoding");
        }
        var expected = PairingCrypto.ComputeMac(key, pairing ? ProbeProtocol.LabelPair : ProbeProtocol.LabelResume, serverNonce, clientNonce);
        if (!PairingCrypto.MacEquals(expected, mac))
        {
            connection.Close(ServerMessages.Bye(ByeReason.AuthFailed));
            RegisterFailedAttempt(listener);
            return null;
        }

        var proof = PairingCrypto.ToBase64Url(PairingCrypto.ComputeMac(key, ProbeProtocol.LabelServer, serverNonce, clientNonce));
        var session = pairing
            ? AdmitNew(listener, connection, client, key, clockId, proof, PairingCrypto.ConfirmCode(key, serverNonce, clientNonce), null)
            : AdmitResumed(listener, connection, sessionId, clockId, proof);
        SyncSources();
        return session;
    }

    /// <summary>
    /// Version 2. The phone has checked this PC's key against the QR code during the TLS handshake. It proves itself with its own
    /// key, and when pairing also with the one-time token; both cover the pin of the certificate it sees.
    /// </summary>
    private async Task<Session?> AuthenticateNativeAsync(Listener listener, ProbeConnection connection, ProbeClientInfo client,
        string mode, byte[] clientNonce, string deviceId, string clockId, CancellationToken timeout)
    {
        if (mode is not ("pair" or "device")) throw new ProbeProtocolViolationException("unknown mode");
        var pairing = mode == "pair";
        byte[]? token = null, publicKey = null;
        lock (_gate)
        {
            if (!pairing)
            {
                publicKey = _store?.KeyOf(deviceId);
                if (publicKey is null) return Refuse(connection, NativeByeReason.UnknownDevice);
            }
            if (_session is not null && (pairing || _session.DeviceId != deviceId))
            {
                _rejectedConnections++;
                PublishStatusLocked();
                return Refuse(connection, ByeReason.Busy);
            }
            if (pairing)
            {
                if (_token is null || _clock.Now >= _token.Info.ExpiresAt) return Refuse(connection, ByeReason.Expired);
                token = _token.Secret;
            }
        }

        var serverNonce = PairingCrypto.RandomBytes(ProbeProtocol.NonceBytes);
        connection.Send(ServerMessages.Challenge(serverNonce, ProbeProtocol.NativeVersion));

        byte[] signature, mac = [];
        string name;
        using (var auth = await ReceiveJsonAsync(connection, "auth", timeout).ConfigureAwait(false))
        {
            var root = auth.RootElement;
            if (!PairingCrypto.TryFromBase64Url(ClientJson.GetString(root, "sig", 128), out signature) ||
                (pairing && (!PairingCrypto.TryFromBase64Url(ClientJson.GetString(root, "mac", 64), HMACSHA256.HashSizeInBytes, out mac) ||
                             !PairingCrypto.TryFromBase64Url(ClientJson.GetString(root, "key", 256), out publicKey))))
                throw new ProbeProtocolViolationException("bad auth encoding");
            name = ClientJson.GetPlainText(root, "name", 60);
        }

        var keyHash = SHA256.HashData(publicKey!);
        byte[] Transcript(string label) =>
            PairingCrypto.NativeTranscript(label, serverNonce, clientNonce, listener.Certificate.PublicKeyPin, keyHash);
        var macValid = !pairing || PairingCrypto.MacEquals(HMACSHA256.HashData(token!, Transcript(ProbeProtocol.NativeLabelPair)), mac);
        if (!macValid || !PairingCrypto.VerifySignature(publicKey!, Transcript(ProbeProtocol.NativeLabelDevice), signature))
        {
            connection.Close(ServerMessages.Bye(ByeReason.AuthFailed));
            RegisterFailedAttempt(listener);
            return null;
        }

        Session? session;
        if (pairing)
        {
            deviceId = PairingCrypto.ToBase64Url(keyHash);
            client = client with { DeviceId = deviceId, DeviceName = name };
            var proof = PairingCrypto.ToBase64Url(HMACSHA256.HashData(token!, Transcript(ProbeProtocol.NativeLabelServer)));
            var code = PairingCrypto.ConfirmCode(HMACSHA256.HashData(token!, Transcript(ProbeProtocol.NativeLabelConfirm)));
            session = AdmitNew(listener, connection, client, token!, clockId, proof, code, publicKey);
        }
        else
        {
            string? existing;
            lock (_gate) existing = _session?.DeviceId == deviceId ? _session.Id : null;
            session = existing is not null
                ? AdmitResumed(listener, connection, existing, clockId, null)
                : AdmitKnown(listener, connection, client, deviceId, clockId);
        }
        SyncSources();
        return session;
    }

    /// <summary>A paired phone returns while no session exists: accepted without asking, because the user confirmed it once.</summary>
    private Session? AdmitKnown(Listener listener, ProbeConnection connection, ProbeClientInfo client, string deviceId, string clockId)
    {
        lock (_gate)
        {
            if (!ReferenceEquals(listener, _listener)) return Refuse(connection, ByeReason.Stopping);
            if (_session is not null) return Refuse(connection, ByeReason.Busy);
            // It may have been forgotten while it was answering.
            if (_store!.Devices.FirstOrDefault(d => d.Id == deviceId) is not { } device) return Refuse(connection, NativeByeReason.UnknownDevice);

            _store.Seen(deviceId, _clock.UtcNow);
            var session = NewSession(connection, client with { DeviceId = deviceId, DeviceName = device.Name }, clockId, code: null);
            session.Confirmed = true;
            _session = session;
            _state = ProbeState.Connected;
            _failedAttempts = 0;
            if (_token is not null)
            {
                _token = null;
                Post(() => PairingChanged?.Invoke(null));
            }
            connection.Send(ServerMessages.Welcome(ProbeProtocol.NativeVersion, null, session.Id, null, confirmed: true,
                listener.Options.ReconnectGracePeriod.TotalSeconds, 0, 0, hasStream: false, AcceptsFiles(listener), ShownMap, null));
            Post(() => PairedDevicesChanged?.Invoke());
            PublishStatusLocked();
            _log.LogInformation("Paired phone connected");
            return session;
        }
    }

    private static bool AcceptsFiles(Listener listener) => listener.Options.RecordingsDirectory is not null;

    /// <summary>Call with _gate held.</summary>
    private Session NewSession(ProbeConnection connection, ProbeClientInfo client, string clockId, string? code) => new()
    {
        Id = PairingCrypto.ToBase64Url(PairingCrypto.RandomBytes(ProbeProtocol.SessionIdBytes)),
        Number = ++_sessions,
        ResumeSecret = PairingCrypto.RandomBytes(ProbeProtocol.ResumeSecretBytes),
        Code = code,
        Client = client,
        ClockId = clockId,
        RateMeasuredAt = _clock.Now,
        Stream = new ProbeStreamProcessor(_hub),
        Connection = connection,
    };

    private static Session? Refuse(ProbeConnection connection, string reason)
    {
        connection.Close(ServerMessages.Bye(reason));
        return null;
    }

    /// <param name="devicePublicKey">Key of a phone with the native app, remembered once the user confirms; null for browsers.</param>
    private Session? AdmitNew(Listener listener, ProbeConnection connection, ProbeClientInfo client, byte[] key,
        string clockId, string proof, string code, byte[]? devicePublicKey)
    {
        lock (_gate)
        {
            // The token may have been used, replaced or expired while the phone was answering.
            if (!ReferenceEquals(listener, _listener)) return Refuse(connection, ByeReason.Stopping);
            if (_session is not null) return Refuse(connection, ByeReason.Busy);
            if (_token is null || !ReferenceEquals(_token.Secret, key) || _clock.Now >= _token.Info.ExpiresAt)
                return Refuse(connection, ByeReason.Expired);

            _token = null;
            _failedAttempts = 0;
            var session = NewSession(connection, client, clockId, code);
            session.ConfirmBy = _clock.Now + listener.Options.ConfirmationTimeout.TotalSeconds;
            session.DevicePublicKey = devicePublicKey;
            _session = session;
            _state = ProbeState.AwaitingConfirmation;
            var pending = new PendingConfirmation(code, client, session.ConfirmBy, (p, accept) => Resolve(session, p, accept));
            _pending = pending;
            var native = devicePublicKey is not null;
            connection.Send(ServerMessages.Welcome(native ? ProbeProtocol.NativeVersion : ProbeProtocol.Version, proof, session.Id,
                native ? null : PairingCrypto.ToBase64Url(session.ResumeSecret), confirmed: false,
                listener.Options.ReconnectGracePeriod.TotalSeconds, 0, 0, hasStream: false, AcceptsFiles(listener), ShownMap, null));
            Post(() => PairingChanged?.Invoke(null));
            PublishStatusLocked();
            Post(() => ConfirmationRequested?.Invoke(pending));
            _log.LogInformation("Phone paired ({Browser} on {Platform}); waiting for confirmation", client.Browser, client.Platform);
            return session;
        }
    }

    private Session? AdmitResumed(Listener listener, ProbeConnection connection, string sessionId, string clockId, string? proof)
    {
        Session? session;
        lock (_gate) session = _session;
        if (session is null || session.Id != sessionId) return Refuse(connection, ByeReason.Expired);
        var stream = session.Stream.Snapshot(_clock.Now);

        lock (_gate)
        {
            if (!ReferenceEquals(session, _session) || !ReferenceEquals(listener, _listener))
                return Refuse(connection, ByeReason.Expired);
            // The old connection may only look alive (the phone changed networks); the phone holding the secret wins.
            session.Connection?.Close(ServerMessages.Bye(ByeReason.Superseded));
            session.Connection = connection;
            session.Reconnects++;
            session.HasReported = false; // it introduces itself again, and then gets the step of a running validation again
            session.IsStreaming = false;
            if (session.Confirmed) _state = ProbeState.Connected;
            connection.Send(ServerMessages.Welcome(session.DeviceId is null ? ProbeProtocol.Version : ProbeProtocol.NativeVersion,
                proof, session.Id, null, session.Confirmed, listener.Options.ReconnectGracePeriod.TotalSeconds,
                stream.Epoch, stream.NextFrame, stream.HasStream, AcceptsFiles(listener), ShownMap, session.PositionId));
            PublishStatusLocked();
        }
        if (clockId.Length == 0 || clockId != session.ClockId)
        {
            session.ClockId = clockId;
            session.Stream.ResetPhoneClock();
        }
        _log.LogInformation("Phone resumed its session");
        return session;
    }

    private bool Resolve(Session session, PendingConfirmation pending, bool accept)
    {
        lock (_gate)
        {
            if (!ReferenceEquals(pending, _pending) || !ReferenceEquals(session, _session)) return false;
            _pending = null;
            if (accept)
            {
                session.Confirmed = true;
                if (session is { DeviceId: { } deviceId, DevicePublicKey: { } publicKey })
                {
                    _store!.Add(deviceId, session.Client.DeviceName, publicKey, _clock.UtcNow);
                    if (_store.Warning is { } warning) _log.LogWarning("{Detail}", warning);
                    Post(() => PairedDevicesChanged?.Invoke());
                }
                _state = ProbeState.Connected;
                session.Connection?.Send(ServerMessages.Confirmed());
                PublishStatusLocked();
            }
            else
            {
                EndSessionLocked(ByeReason.Rejected, lost: false);
            }
        }
        SyncSources();
        return true;
    }

    /// <summary>
    /// Counts a failed pairing. Only while a token is on offer: during a session a stranger on the network must not
    /// be able to shut a running measurement down with garbage.
    /// </summary>
    private void RegisterFailedAttempt(Listener listener)
    {
        lock (_gate)
        {
            if (!ReferenceEquals(listener, _listener)) return;
            if (_session is not null)
            {
                _rejectedConnections++;
                PublishStatusLocked();
                return;
            }
            _failedAttempts++;
            PublishStatusLocked();
            if (_failedAttempts < listener.Options.MaxFailedAttempts) return;
            _token = null; // no further attempt can succeed while the listener shuts down
            Post(() => PairingChanged?.Invoke(null));
        }
        _log.LogWarning("Phone probe locked after {Count} failed pairing attempts", listener.Options.MaxFailedAttempts);
        _ = Task.Run(() => StopAsync(listener, ProbeState.Error, ProbeErrorReason.TooManyFailedAttempts, null));
    }

    private static async Task<JsonDocument> ReceiveJsonAsync(ProbeConnection connection, string type, CancellationToken cancellationToken)
    {
        var kind = await connection.ReceiveAsync(cancellationToken).ConfigureAwait(false);
        if (kind == WebSocketMessageType.Close) throw new OperationCanceledException();
        if (kind != WebSocketMessageType.Text || connection.Message.Length > ProbeProtocol.MaxTextMessageBytes ||
            !ClientJson.TryParse(connection.Message, out var document))
            throw new ProbeProtocolViolationException($"expected {type}");
        if (ClientJson.GetString(document!.RootElement, "type", 32) == type) return document;
        document.Dispose();
        throw new ProbeProtocolViolationException($"expected {type}");
    }

    /// <returns>True when the phone ended the session on purpose, false when the connection was lost.</returns>
    private async Task<bool> ReceiveLoopAsync(Session session, ProbeConnection connection, ProbeFileReceiver files)
    {
        var tokens = TextMessageBurst;
        var refilledAt = _clock.Now;
        while (true)
        {
            var kind = await connection.ReceiveAsync(connection.Aborted).ConfigureAwait(false);
            if (kind == WebSocketMessageType.Close) return false; // a page that is reloaded closes without "bye"
            if (connection.IsClosing) continue;

            if (kind == WebSocketMessageType.Binary)
            {
                if (session.DeviceId is not null && connection.Message.Length > 0 && connection.Message.Span[0] == ProbeProtocol.ChunkTypeFile)
                {
                    var (answer, recording) = await files.WriteAsync(connection.Message, connection.Aborted).ConfigureAwait(false);
                    if (recording is not null) Post(() => (recording.IsForCheck ? CheckRecordingReceived : RecordingReceived)?.Invoke(recording));
                    if (answer is not null) connection.Send(answer);
                }
                else if (session.DeviceId is not null && connection.Message.Length > 0 && connection.Message.Span[0] == ProbeProtocol.ChunkTypeTest)
                {
                    ReceiveTestData(session, connection);
                }
                else
                {
                    HandleAudio(session, connection);
                }
                continue;
            }

            var now = _clock.Now;
            tokens = Math.Min(TextMessageBurst, tokens + (now - refilledAt) * TextMessagesPerSecond);
            refilledAt = now;
            if (--tokens < 0) throw new ProbeProtocolViolationException("too many messages");
            if (connection.Message.Length > ProbeProtocol.MaxTextMessageBytes) throw new ProbeProtocolViolationException("text message too large");
            if (!ClientJson.TryParse(connection.Message, out var document)) throw new ProbeProtocolViolationException("invalid JSON");
            using (document)
            {
                if (!HandleText(session, connection, files, document!.RootElement)) return true;
            }
        }
    }

    private void HandleAudio(Session session, ProbeConnection connection)
    {
        if (!session.Confirmed) throw new ProbeProtocolViolationException("audio before confirmation");
        var message = connection.Message.Span;
        Interlocked.Add(ref session.BytesReceived, message.Length);
        var outcome = session.Stream.Process(message, connection.LastReceiveAt, out var violation);
        if (outcome == ChunkOutcome.Violation) throw new ProbeProtocolViolationException(violation ?? "bad audio chunk");
        session.PageHidden = (message[3] & ProbeProtocol.FlagHidden) != 0;
        if (session.IsStreaming || outcome != ChunkOutcome.Accepted) return;

        lock (_gate)
        {
            if (!ReferenceEquals(session, _session) || !ReferenceEquals(session.Connection, connection)) return;
            session.IsStreaming = true;
            _state = ProbeState.Streaming;
            PublishStatusLocked();
        }
        SyncSources();
    }

    /// <returns>False when the phone said goodbye.</returns>
    private bool HandleText(Session session, ProbeConnection connection, ProbeFileReceiver files, JsonElement message)
    {
        switch (ClientJson.GetString(message, "type", 32))
        {
            case "pong":
                if (ClientJson.TryGetInt(message, "id", out var id) &&
                    ClientJson.TryGetFiniteDouble(message, "t2", out var t2) &&
                    ClientJson.TryGetFiniteDouble(message, "t3", out var t3) &&
                    connection.TryTakePing(id, out var t1))
                    session.Stream.AddTimeSample(t1, t2 / 1000, t3 / 1000, connection.LastReceiveAt);
                return true;

            case "capture":
                ReportCapture(session, message);
                return true;

            case "status":
                session.PageHidden = ClientJson.GetBool(message, "hidden") ?? false;
                session.ScreenOn = ToTristate(ClientJson.GetBool(message, "screen"));
                session.AppVisible = ToTristate(ClientJson.GetBool(message, "visible"));
                return true;

            case "gap":
                session.Stream.NoteGapAnnounced();
                return true;

            case "position":
                AnnouncePosition(session, connection, ClientJson.GetString(message, "id", MaxPositionIdLength));
                return true;

            case "measure" when session is { DeviceId: not null, Confirmed: true }:
                RequestMeasurement(session, connection, ClientJson.GetBool(message, "start") ?? false, ClientJson.GetString(message, "id", MaxPositionIdLength));
                return true;

            case "file-offer" when session is { DeviceId: not null, Confirmed: true }:
                connection.Send(files.Offer(message, session.Client.DeviceName));
                return true;

            case "device" when session is { DeviceId: not null, Confirmed: true }:
                AcceptReport(session, message);
                return true;

            case "check-skip" when session is { DeviceId: not null, Confirmed: true }:
                SkipStep(message);
                return true;

            case "file-cancel":
                files.Cancel();
                return true;

            case "bye":
                connection.Close(null);
                return false;

            case null:
                throw new ProbeProtocolViolationException("message without type");

            default:
                return true; // unknown messages of a newer client are ignored
        }
    }

    private void ReportCapture(Session session, JsonElement message)
    {
        if (!ClientJson.TryGetInt(message, "sampleRate", out var rate) ||
            rate is < ProbeProtocol.MinSampleRate or > ProbeProtocol.MaxSampleRate)
            throw new ProbeProtocolViolationException("capture settings with a bad sample rate");
        double? latencyMs = ClientJson.TryGetFiniteDouble(message, "latencyMs", out var latency) && latency is >= 0 and < 10_000
            ? latency
            : null;
        session.Stream.SetReportedInputLatency(latencyMs / 1000);
        lock (_gate)
        {
            session.Client = session.Client with
            {
                SampleRate = rate,
                ChannelCount = ClientJson.TryGetInt(message, "channelCount", out var channels) && channels is > 0 and <= 64 ? channels : 0,
                EchoCancellation = ToTristate(ClientJson.GetBool(message, "echoCancellation")),
                NoiseSuppression = ToTristate(ClientJson.GetBool(message, "noiseSuppression")),
                AutoGainControl = ToTristate(ClientJson.GetBool(message, "autoGainControl")),
                ReportedLatencyMs = latencyMs,
                CaptureSource = session.DeviceId is null ? ProbeCaptureSource.Unknown : ClientJson.GetCaptureSource(message),
                SettingsReported = true,
            };
            if (ReferenceEquals(session, _session)) PublishStatusLocked();
        }
        SyncSources();
    }

    private void AnnouncePosition(Session session, ProbeConnection connection, string? id)
    {
        lock (_gate)
        {
            if (!ReferenceEquals(session, _session)) return;
            string? label = null;
            if (id is not null)
            {
                label = ShownMap.Positions.FirstOrDefault(p => p.Id == id)?.Label;
                if (label is null)
                {
                    // The list changed while the user was tapping: show the current one.
                    connection.Send(ServerMessages.Positions(ShownMap, session.PositionId));
                    return;
                }
            }
            session.PositionId = id;
            connection.Send(ServerMessages.PositionAck(id));
            PublishStatusLocked();
            if (_checkMap is not null)
            {
                if (id is not null && session.DeviceId is null) Post(() => CheckMeasurementRequested?.Invoke(new ProbeMeasurementRequest(true, id)));
                return;
            }
            var announcement = new ProbePositionAnnouncement(id, label, connection.LastReceiveAt, StartsMeasurement: session.DeviceId is null);
            Post(() => PositionAnnounced?.Invoke(announcement));
        }
    }

    private void RequestMeasurement(Session session, ProbeConnection connection, bool start, string? id)
    {
        lock (_gate)
        {
            if (!ReferenceEquals(session, _session)) return;
            var map = ShownMap;
            var possible = start
                ? map.Measurement == ProbeMeasurementState.Ready && map.Positions.Any(p => p.Id == id)
                : map.Measurement is ProbeMeasurementState.Settling or ProbeMeasurementState.Measuring;
            if (!possible)
            {
                connection.Send(ServerMessages.Positions(map, session.PositionId)); // the phone was not up to date
                return;
            }
            if (start) session.PositionId = id;
            var request = new ProbeMeasurementRequest(start, start ? id : null);
            var check = _checkMap is not null;
            Post(() => (check ? CheckMeasurementRequested : MeasurementRequested)?.Invoke(request));
        }
    }

    // ---------------------------------------------------------------- state (call with _gate held)

    private void EndSessionLocked(string? farewell, bool lost)
    {
        var session = _session!;
        _session = null;
        _pending = null;
        _lastSessionLost = lost && session.Confirmed;
        session.Connection?.Close(farewell is null ? null : ServerMessages.Bye(farewell));
        session.Connection = null;
        if (_listener is null || _listener.Stopping.IsCancellationRequested) return; // StopAsync sets the final state
        _state = ProbeState.Listening;
        IssueTokenLocked(_listener);
        PublishStatusLocked();
        _log.LogInformation("Phone session ended ({Reason})", farewell ?? (lost ? "connection lost" : "by the phone"));
    }

    private void IssueTokenLocked(Listener listener)
    {
        var secret = PairingCrypto.RandomBytes(ProbeProtocol.TokenBytes);
        var url = $"{listener.Host.Origin}/#{PairingCrypto.ToBase64Url(secret)}.{ProbeProtocol.NativeVersion}." +
                  PairingCrypto.ToBase64Url(listener.Certificate.PublicKeyPin);
        var qr = QrCode.EncodeText(url, QrCode.Ecc.Medium);
        var modules = new bool[qr.Size, qr.Size];
        for (var row = 0; row < qr.Size; row++)
        {
            for (var column = 0; column < qr.Size; column++) modules[row, column] = qr.GetModule(column, row);
        }
        var now = _clock.Now;
        var info = new PairingInfo
        {
            Url = url,
            QrModules = modules,
            CreatedAt = now,
            ExpiresAt = now + listener.Options.PairingTokenLifetime.TotalSeconds,
        };
        _token = new PairingToken(secret, info);
        Post(() => PairingChanged?.Invoke(info));
    }

    private ProbeStatus BuildStatusLocked()
    {
        var now = _clock.Now;
        var session = _session;
        return new ProbeStatus
        {
            State = _state,
            ErrorReason = _errorReason,
            ErrorDetail = _errorDetail,
            Address = _listener?.Address,
            Port = _listener?.Host.Port ?? 0,
            Origin = _listener?.Host.Origin,
            CertificateSha256 = _listener?.Certificate.Sha256Fingerprint,
            CertificateNotAfter = _listener?.Certificate.NotAfter,
            CertificateReused = _listener?.Certificate.WasReused ?? false,
            PairingSecondsRemaining = _token is null ? double.NaN : Math.Max(0, _token.Info.ExpiresAt - now),
            FailedAttempts = _failedAttempts,
            RejectedConnections = _rejectedConnections,
            ConfirmCode = session?.Code,
            Client = session?.Client,
            Session = session?.Number ?? 0,
            BytesPerSecond = session?.BytesPerSecond ?? 0,
            PageHidden = session?.PageHidden ?? false,
            ScreenOn = session?.ScreenOn ?? Tristate.Unknown,
            AppVisible = session?.AppVisible ?? Tristate.Unknown,
            Reconnects = session?.Reconnects ?? 0,
            ReconnectSecondsRemaining = _state == ProbeState.Reconnecting && session is not null
                ? Math.Max(0, session.GraceUntil - now)
                : double.NaN,
            AnnouncedPositionId = session?.PositionId,
        };
    }

    private void PublishStatusLocked()
    {
        var status = BuildStatusLocked();
        var session = _session;
        Post(() => StatusChanged?.Invoke(AddStreamNumbers(status, session)));
    }

    /// <summary>Must not be called with _gate held: the stream processor has its own lock.</summary>
    private ProbeStatus AddStreamNumbers(ProbeStatus status, Session? session)
    {
        if (session is null) return status;
        var s = session.Stream.Snapshot(_clock.Now);
        return status with
        {
            RoundTripMs = s.RoundTripMs,
            ClockOffsetSeconds = s.ClockOffsetSeconds,
            ClockOffsetUncertaintyMs = s.ClockOffsetUncertaintyMs,
            DriftPpm = s.DriftPpm,
            LatencyMs = s.LatencyMs,
            SampleRate = s.SampleRate,
            Format = s.Format,
            SecondsReceived = s.SecondsReceived,
            Gaps = s.Gaps,
            FramesLost = s.FramesLost,
            FramesResent = s.FramesResent,
            LastAudioAt = double.IsFinite(s.LastAudioAt) ? s.LastAudioAt : double.NaN,
        };
    }

    private void SyncSources() => _hub.Sync(ReadLink);

    private ProbeLink ReadLink()
    {
        lock (_gate)
        {
            var client = _session is { Confirmed: true } ? _session.Client : null;
            return _state switch
            {
                ProbeState.Streaming => new ProbeLink(ProbeLinkState.Streaming, client, false),
                ProbeState.Connected => new ProbeLink(ProbeLinkState.Idle, client, false),
                ProbeState.Reconnecting => new ProbeLink(ProbeLinkState.Lost, client, false),
                _ => new ProbeLink(ProbeLinkState.NoPhone, null, _lastSessionLost),
            };
        }
    }

    private void Post(Action raise)
    {
        lock (_eventGate)
        {
            _eventQueue.Enqueue(raise);
            if (_eventPumpActive) return;
            _eventPumpActive = true;
        }
        ThreadPool.UnsafeQueueUserWorkItem(static self => self.DrainEvents(), this, preferLocal: false);
    }

    private void DrainEvents()
    {
        while (true)
        {
            Action raise;
            lock (_eventGate)
            {
                if (_eventQueue.Count == 0)
                {
                    _eventPumpActive = false;
                    return;
                }
                raise = _eventQueue.Dequeue();
            }
            try
            {
                raise();
            }
            catch (Exception ex)
            {
                _log.LogError(ex, "A phone probe event handler failed");
            }
        }
    }

    // ---------------------------------------------------------------- nested types

    private sealed class PairingToken(byte[] secret, PairingInfo info)
    {
        public byte[] Secret { get; } = secret;
        public PairingInfo Info { get; } = info;
        public bool ExpiryPublished { get; set; }
    }

    private sealed class Session
    {
        public required string Id { get; init; }
        public required int Number { get; init; }
        public required byte[] ResumeSecret { get; init; }
        /// <summary>Null for a returning phone: nothing to compare.</summary>
        public required string? Code { get; init; }
        public required ProbeClientInfo Client { get; set; }
        public required string ClockId { get; set; }
        public string? DeviceId => Client.DeviceId;
        /// <summary>Set while a phone with the native app is being paired; stored when the user confirms.</summary>
        public byte[]? DevicePublicKey { get; set; }
        public double ConfirmBy { get; set; }
        public required ProbeStreamProcessor Stream { get; init; }
        public required ProbeConnection? Connection { get; set; }
        public double GraceUntil { get; set; }
        public int Reconnects { get; set; }
        public string? PositionId { get; set; }
        public double RateMeasuredAt { get; set; }
        public long RateMeasuredBytes { get; set; }
        public double BytesPerSecond { get; set; }
        public long BytesReceived;
        public volatile bool Confirmed;
        public volatile bool IsStreaming;
        public volatile bool PageHidden;
        public volatile Tristate ScreenOn, AppVisible;

        // For validations.
        public PingLog Pings { get; } = new();
        /// <summary>The phone has introduced itself on the current connection.</summary>
        public bool HasReported { get; set; }
        public volatile DataTest? Test;    }

    /// <summary>Everything that exists only while the probe is switched on.</summary>
    private sealed class Listener(ProbeServerOptions options, IPAddress address, ProbeCertificate certificate, ProbeHost host)
    {
        private TaskCompletionSource? _drained;

        public ProbeServerOptions Options { get; } = options;
        public IPAddress Address { get; } = address;
        public ProbeCertificate Certificate { get; } = certificate;
        public ProbeHost Host { get; } = host;
        public CancellationTokenSource Stopping { get; } = new();
        public Task Ticker { get; set; } = Task.CompletedTask;
        public NetworkAddressChangedEventHandler? NetworkHandler { get; set; }
        /// <summary>Open WebSockets, including those still in the handshake. Guarded by the server's gate.</summary>
        public List<ProbeConnection> Connections { get; } = [];

        public void Remove(ProbeConnection connection)
        {
            Connections.Remove(connection);
            if (Connections.Count == 0) Volatile.Read(ref _drained)?.TrySetResult();
        }

        public async Task WaitForConnectionsAsync(TimeSpan timeout)
        {
            var drained = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Volatile.Write(ref _drained, drained);
            if (Connections.Count == 0) return;
            try
            {
                await drained.Task.WaitAsync(timeout).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                // Kestrel aborts what is left.
            }
        }
    }
}
