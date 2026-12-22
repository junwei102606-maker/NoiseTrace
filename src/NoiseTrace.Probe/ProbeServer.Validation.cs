using System.Text.Json;
using NoiseTrace.Core.Audio;

namespace NoiseTrace.Probe;

/// <summary>What only a validation uses. None of it exists before the user of this PC has accepted the phone.</summary>
public sealed partial class ProbeServer : IProbeValidation
{
    private const int MaxStepLength = 32;

    // Guarded by _gate.
    private ProbeCheckStep? _step;
    private ProbeMap? _checkMap;
    private TimeSpan? _pingInterval;
    private TaskCompletionSource _pingIntervalChanged = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private volatile string? _checkDirectory;

    /// <inheritdoc />
    public event Action<ProbeCheckSkip>? StepSkipped;

    /// <inheritdoc />
    public event Action<ProbeRecording>? CheckRecordingReceived;

    /// <inheritdoc />
    public event Action<ProbeMeasurementRequest>? CheckMeasurementRequested;

    /// <inheritdoc />
    public bool PhoneTakesPart
    {
        get { lock (_gate) return TakesPart(_session); }
    }

    /// <inheritdoc />
    public IReadOnlyList<ProbePing> Pings
    {
        get
        {
            PingLog? log;
            lock (_gate) log = _session?.Pings;
            return log?.Read() ?? [];
        }
    }

    /// <inheritdoc />
    public void SetPingInterval(TimeSpan? interval)
    {
        if (interval is { } i) ArgumentOutOfRangeException.ThrowIfLessThan(i, ProbeProtocol.ShortestPingInterval);
        lock (_gate)
        {
            if (_pingInterval == interval) return;
            _pingInterval = interval;
            _pingIntervalChanged.SetResult(); // the loop may be in the middle of a long pause
            _pingIntervalChanged = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }
    }

    /// <inheritdoc />
    public bool Interrupt()
    {
        lock (_gate)
        {
            if (_session is not { Confirmed: true, Connection: { } connection }) return false;
            connection.Abort(); // the receive loop ends and reports the loss, as with a real one
            return true;
        }
    }

    /// <inheritdoc />
    public void Show(ProbeCheckStep? step)
    {
        if (step is not null) ArgumentOutOfRangeException.ThrowIfGreaterThan(step.Step.Length, MaxStepLength);
        lock (_gate)
        {
            _step = step;
            SendStepLocked(_session);
        }
    }

    /// <inheritdoc />
    public void SetCheckRecordings(string? directory) => _checkDirectory = directory;

    /// <inheritdoc />
    public void SetCheckMap(ProbeMap? map)
    {
        if (map is not null) Validate(map);
        lock (_gate)
        {
            if (map is null && _checkMap is null) return;
            _checkMap = map is null ? null : map with { Positions = [.. map.Positions] };
            ShareMapLocked();
        }
    }

    /// <inheritdoc />
    public async Task<ProbeThroughput?> MeasureThroughputAsync(int bytes, TimeSpan limit, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(bytes);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(bytes, ProbeProtocol.MaxTestBytes);
        var test = new DataTest(bytes);
        Session? session;
        lock (_gate)
        {
            session = _session;
            if (!TakesPart(session) || session!.Connection is not { } connection || session.Test is { Done.IsCompleted: false }) return null;
            session.Test = test;
            connection.Send(ServerMessages.CheckData(bytes));
        }
        try
        {
            await test.Done.WaitAsync(limit, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
        }
        finally
        {
            test.Stop();
            // Pieces that are under way still count as asked for: the test stays with the session until the next one.
            lock (_gate) session.Connection?.Send(ServerMessages.CheckData(0));
        }
        return test.Result;
    }

    private static bool TakesPart(Session? session) => session is { Confirmed: true, DeviceId: not null, Client.Report.CheckVersion: >= 1 };

    private void SendStepLocked(Session? session)
    {
        if (_step is { } step && TakesPart(session)) session!.Connection?.Send(ServerMessages.Check(step));
    }

    private void ShareMapLocked()
    {
        if (_session is not { } session) return;
        if (session.PositionId is { } id && !ShownMap.Positions.Any(p => p.Id == id)) session.PositionId = null;
        session.Connection?.Send(ServerMessages.Positions(ShownMap, session.PositionId));
    }

    /// <summary>What the phone shows at the moment. Call with _gate held.</summary>
    private ProbeMap ShownMap => _checkMap ?? _map;

    /// <summary>The phone introduces itself after every connection and when something about it has changed.</summary>
    private void AcceptReport(Session session, JsonElement message)
    {
        var report = ProbePhoneReport.Parse(message);
        lock (_gate)
        {
            if (!ReferenceEquals(session, _session)) return;
            var first = !session.HasReported;
            session.HasReported = true;
            session.Client = session.Client with { Report = report };
            if (first) SendStepLocked(session);
            PublishStatusLocked();
        }
        SyncSources();
    }

    private void SkipStep(JsonElement message)
    {
        if (ClientJson.GetString(message, "step", MaxStepLength) is not { } step) return;
        var reason = ClientJson.GetString(message, "reason", 16) is "user" or "denied" or "microphone" or "storage" ? message.GetProperty("reason").GetString()! : "other";
        Post(() => StepSkipped?.Invoke(new ProbeCheckSkip(step, reason)));
    }

    private static void ReceiveTestData(Session session, ProbeConnection connection)
    {
        var bytes = connection.Message.Length - ProbeProtocol.FileHeaderBytes;
        if (session.Test is not { } test || bytes is <= 0 or > ProbeProtocol.MaxFileChunkBytes || !test.Add(bytes, connection.LastReceiveAt))
            throw new ProbeProtocolViolationException("test data nobody asked for");
    }

    private static Tristate ToTristate(bool? value) => value switch { true => Tristate.Yes, false => Tristate.No, _ => Tristate.Unknown };
}
