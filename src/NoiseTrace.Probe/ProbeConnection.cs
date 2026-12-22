using System.Net.WebSockets;
using System.Threading.Channels;
using NoiseTrace.Core;

namespace NoiseTrace.Probe;

/// <summary>The phone broke the protocol; the connection is closed with <c>bye protocol</c>.</summary>
internal sealed class ProbeProtocolViolationException(string message) : Exception(message);

/// <summary>
/// One WebSocket. Sending is queued and done by a single task, so any thread may send; receiving is done by the one
/// task that calls <see cref="ReceiveAsync"/>. Pings are stamped immediately before they are written to the socket.
/// </summary>
internal sealed class ProbeConnection : IAsyncDisposable
{
    private const int MaxQueuedMessages = 256;
    private const int PingSlots = 64;
    private static readonly TimeSpan CloseTimeout = TimeSpan.FromSeconds(1);

    private readonly WebSocket _socket;
    private readonly IClock _clock;
    private readonly byte[] _buffer = new byte[ProbeProtocol.MaxMessageBytes];
    private readonly CancellationTokenSource _abort;
    private readonly Channel<byte[]> _outgoing = Channel.CreateBounded<byte[]>(
        new BoundedChannelOptions(MaxQueuedMessages) { SingleReader = true, FullMode = BoundedChannelFullMode.Wait });
    private readonly Task _sender;
    private readonly Lock _pingGate = new();
    private readonly double[] _pingSentAt = new double[PingSlots];
    private readonly int[] _pingIds = new int[PingSlots];
    private readonly long[] _pingEntries = new long[PingSlots];
    private static readonly byte[] PingMarker = [];
    private int _nextPing;
    private int _length;
    private double _lastReceiveAt;
    private volatile bool _closing;

    /// <param name="socket">The accepted socket; disposed by the caller.</param>
    /// <param name="stopping">Aborts the connection when the host stops.</param>
    /// <param name="clock">Time base of <see cref="LastReceiveAt"/> and of the pings.</param>
    public ProbeConnection(WebSocket socket, IClock clock, CancellationToken stopping)
    {
        _socket = socket;
        _clock = clock;
        _lastReceiveAt = clock.Now;
        _abort = CancellationTokenSource.CreateLinkedTokenSource(stopping);
        _sender = Task.Run(SendLoopAsync);
    }

    /// <summary>Cancelled when the connection must end now.</summary>
    public CancellationToken Aborted => _abort.Token;

    /// <summary>Clock seconds when the last message arrived.</summary>
    public double LastReceiveAt => Volatile.Read(ref _lastReceiveAt);

    /// <summary>True once <see cref="Close"/> was called; incoming messages are to be ignored from then on.</summary>
    public bool IsClosing => _closing;

    /// <summary>Where questions and answers are written down; belongs to the session, which may outlive this connection.</summary>
    public PingLog? Pings { get; set; }

    /// <summary>The message read by the last <see cref="ReceiveAsync"/>. Valid until the next call.</summary>
    public ReadOnlyMemory<byte> Message => _buffer.AsMemory(0, _length);

    /// <summary>Reads one complete message. Allocation-free while audio is streaming.</summary>
    public async ValueTask<WebSocketMessageType> ReceiveAsync(CancellationToken cancellationToken)
    {
        _length = 0;
        while (true)
        {
            if (_length == _buffer.Length) throw new ProbeProtocolViolationException("message too large");
            var result = await _socket.ReceiveAsync(_buffer.AsMemory(_length), cancellationToken).ConfigureAwait(false);
            if (result.MessageType == WebSocketMessageType.Close) return WebSocketMessageType.Close;
            _length += result.Count;
            if (!result.EndOfMessage) continue;
            Volatile.Write(ref _lastReceiveAt, _clock.Now);
            return result.MessageType;
        }
    }

    /// <summary>Queues a JSON message. A phone that does not read its messages is disconnected.</summary>
    public void Send(byte[] message)
    {
        if (!_outgoing.Writer.TryWrite(message) && !_closing) Abort();
    }

    /// <summary>Queues a time-sync ping.</summary>
    public void SendPing() => Send(PingMarker);

    /// <summary>Looks up when a ping was sent. Each ping can be answered once.</summary>
    public bool TryTakePing(int id, out double sentAt)
    {
        lock (_pingGate)
        {
            var slot = (id & int.MaxValue) % PingSlots;
            sentAt = _pingSentAt[slot];
            if (id <= 0 || _pingIds[slot] != id) return false;
            _pingIds[slot] = 0;
            Pings?.Answered(_pingEntries[slot], LastReceiveAt - sentAt);
            return true;
        }
    }

    /// <summary>Sends <paramref name="farewell"/>, closes the socket and drops it when the phone does not answer in time.</summary>
    public void Close(byte[]? farewell)
    {
        if (_closing) return;
        _closing = true;
        if (farewell is not null) _outgoing.Writer.TryWrite(farewell);
        _outgoing.Writer.TryComplete();
        try
        {
            _abort.CancelAfter(CloseTimeout);
        }
        catch (ObjectDisposedException)
        {
        }
    }

    public void Abort()
    {
        try
        {
            _abort.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    /// <summary>Finishes sending (bounded) and releases everything except the socket.</summary>
    public async ValueTask DisposeAsync()
    {
        Close(null);
        await _sender.ConfigureAwait(false);
        _abort.Dispose();
    }

    private async Task SendLoopAsync()
    {
        try
        {
            await foreach (var message in _outgoing.Reader.ReadAllAsync(_abort.Token).ConfigureAwait(false))
            {
                var payload = ReferenceEquals(message, PingMarker) ? StampPing() : message;
                await _socket.SendAsync(payload, WebSocketMessageType.Text, true, _abort.Token).ConfigureAwait(false);
            }
            if (_socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
                await _socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, _abort.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is OperationCanceledException or WebSocketException or IOException
                                       or ObjectDisposedException or InvalidOperationException)
        {
            Abort(); // the receive side ends as well
        }
    }

    private byte[] StampPing()
    {
        var id = ++_nextPing;
        var message = ServerMessages.Ping(id);
        lock (_pingGate)
        {
            _pingIds[id % PingSlots] = id;
            var now = _pingSentAt[id % PingSlots] = _clock.Now;
            _pingEntries[id % PingSlots] = Pings?.Sent(now) ?? -1;
        }
        return message;
    }
}
