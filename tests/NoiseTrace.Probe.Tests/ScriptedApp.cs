using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Channels;
using NoiseTrace.Core;
using NoiseTrace.Core.Audio;

namespace NoiseTrace.Probe.Tests;

/// <summary>
/// The NoiseTrace app as far as a PC can tell: it pairs, sends sound in real time, keeps ten seconds, comes back after an interruption and takes part in
/// a validation. Its network can be made slow, uneven, narrow or dead, and it can be made to stop, to lie and to flood. Times are seconds of the
/// clock of the server under test, which may run faster than real time.
/// </summary>
internal sealed class ScriptedApp : IAsyncDisposable
{
    private const int Frames = 2048;

    private sealed class Chunk(uint epoch, long first, float[] samples, double endMs, bool gap)
    {
        public uint Epoch => epoch;
        public long First => first;
        public float[] Samples => samples;
        public double EndMs => endMs;
        public bool Gap { get; set; } = gap;
    }

    private readonly ServerUnderTest _sut;
    private readonly IClock _clock;
    private readonly double _speed;
    private readonly CancellationTokenSource _stop = new();
    private readonly Random _random = new(7);
    private readonly Lock _gate = new();
    private readonly double _started;
    private NativePhone? _native;
    private TestPhone? _page;
    private byte[] _pin = [];
    private Task _life = Task.CompletedTask, _capture = Task.CompletedTask;

    // Guarded by _gate.
    private readonly List<Chunk> _kept = [];
    private int _cursor;
    private TestPhone? _phone;
    private Channel<(double Arrives, Func<byte[]> Message, WebSocketMessageType Type)>? _wire;
    private double _wireFree, _lastArrival, _nextStall;
    private int _testLeft;
    private List<float>? _recording;
    private int _recordFrames;
    private byte[] _file = [];

    /// <param name="sut">The PC.</param>
    /// <param name="speed">How much faster than real time the clock of the PC runs.</param>
    public ScriptedApp(ServerUnderTest sut, double speed = 1)
    {
        (_sut, _clock, _speed) = (sut, sut.Clock, speed);
        _started = _clock.Now;
    }

    // ---------------------------------------------------------------- what it says about itself

    public string Maker { get; init; } = "Google";
    public string Model { get; init; } = "Pixel 9";
    public string Android { get; init; } = "17";
    public string Version { get; init; } = "0.12.0";
    public bool IsEmulator { get; init; }
    /// <summary>False for an app before 0.12, which knows nothing of validations.</summary>
    public bool TakesPart { get; init; } = true;
    /// <summary>The page in a browser instead of the app.</summary>
    public bool IsPage { get; init; }
    public string Source { get; init; } = "unprocessed";
    public string Battery { get; init; } = "optimised";
    public bool ProcessesSound { get; init; }
    /// <summary>Replaces the whole report, for a phone that sends nonsense.</summary>
    public object? Report { get; init; }

    // ---------------------------------------------------------------- its sound

    public int Rate { get; init; } = 48000;
    /// <summary>The rate at which it really delivers; the header still says <see cref="Rate"/>.</summary>
    public double RealRate { get; init; } = double.NaN;
    public double DriftPpm { get; init; }
    /// <summary>How much faster the clock of the phone runs than the one of the PC.</summary>
    public double SkewPpm { get; init; }
    /// <summary>One second that is repeated; null = quiet noise with a hum.</summary>
    public float[]? Sound { get; init; }
    /// <summary>Leaves this many frames out every <see cref="LossEvery"/> seconds, and says so in the frame counter.</summary>
    public int LostFrames { get; init; }
    public double LossEvery { get; init; } = 1;

    // ---------------------------------------------------------------- its network

    public double Delay { get; set; }
    public double Jitter { get; set; }
    /// <summary>A lost packet that is repeated: everything waits for it.</summary>
    public double StallSeconds { get; set; }
    public double StallEvery { get; set; } = 1;
    public double BytesPerSecond { get; set; } = double.PositiveInfinity;
    /// <summary>Time until it notices a loss and tries again.</summary>
    public double ReturnsAfter { get; set; } = 0.25;
    /// <summary>After the next interruption it does not come back.</summary>
    public bool StaysAway { get; set; }

    // ---------------------------------------------------------------- its habits

    /// <summary>The connection stays open, but nothing is sent or answered any more.</summary>
    public bool IsFrozen { get => _frozen; set => _frozen = value; }
    private volatile bool _frozen;
    /// <summary>Seconds after which the system stops the app when it is not visible.</summary>
    public double? HeldBackAfter { get; init; }
    /// <summary>How long recordings for a validation really are, compared with what was asked for.</summary>
    public double RecordingFactor { get; init; } = 1;
    public bool SendsRubbishAsFile { get; init; }
    /// <summary>Called for every step of a validation the PC shows.</summary>
    public Action<string>? OnStep { get; set; }

    public ConcurrentQueue<JsonElement> Checks { get; } = new();
    public IEnumerable<string> Steps => Checks.Where(c => c.GetProperty("state").GetString() == "running").Select(c => c.GetProperty("step").GetString()!);
    public string? EndedBecause { get; private set; }
    public bool Screen { get; private set; } = true;
    public bool Visible { get; private set; } = true;
    private double _hiddenSince = double.NaN;
    public JsonElement? Map { get; private set; }

    // ---------------------------------------------------------------- connecting

    /// <summary>Scans the code the PC shows; the user compares the digits and confirms them. Then it goes on by itself.</summary>
    public async Task ScanAsync()
    {
        if (IsPage)
        {
            _page = _sut.NewPhone();
            await _page.PairAsync(_sut.Server.Pairing!.Url);
            await Eventually.TrueAsync(() => _sut.Server.PendingConfirmation is not null, "confirmation request");
            Assert.Equal(_page.Code, _sut.Server.PendingConfirmation!.Code);
            _sut.Server.PendingConfirmation.Confirm();
            await _page.ExpectAsync("confirmed");
            _life = Task.Run(() => LiveAsync(_page));
            return;
        }
        _native = new NativePhone { UserAgent = $"NoiseTraceProbe/{Version} (Android {Android}; {Model})", Name = Model };
        _pin = NativePhone.PinOf(_sut.Server.Pairing!.Url);
        var phone = await _native.PairAsync(_sut);
        _life = Task.Run(() => LiveAsync(phone));
    }

    private async Task LiveAsync(TestPhone? first)
    {
        var phone = first;
        while (!_stop.IsCancellationRequested)
        {
            if (phone is null)
            {
                await WaitAsync(ReturnsAfter);
                try
                {
                    phone = IsPage ? await ResumePageAsync() : await _native!.ReturnAsync(_sut, _pin);
                }
                catch (Exception e) when (e is WebSocketException or Xunit.Sdk.XunitException or OperationCanceledException or IOException)
                {
                    if (_sut.Server.Status.State is ProbeState.Off or ProbeState.Error) return;
                    continue;
                }
            }
            await using (phone)
            {
                phone.AnswerPings = false; // from here on through the simulated network
                Begin(phone);
                using var ended = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
                var sender = SendLoopAsync(phone, ended.Token);
                try
                {
                    await foreach (var message in phone.Inbox.ReadAllAsync(_stop.Token)) Handle(message);
                }
                catch (OperationCanceledException)
                {
                }
                await ended.CancelAsync();
                await sender;
                lock (_gate) (_phone, _wire, _testLeft) = (null, null, 0);
            }
            if (EndedBecause is not null || StaysAway) return;
            phone = null;
        }
    }

    private async Task<TestPhone> ResumePageAsync()
    {
        var next = _sut.NewPhone();
        next.ClockId = _page!.ClockId;
        await next.ResumeAsync(_page);
        return _page = next;
    }

    /// <summary>The connection is up: introduces itself and continues with what the PC does not have yet.</summary>
    private void Begin(TestPhone phone)
    {
        lock (_gate)
        {
            _phone = phone;
            _wire = Channel.CreateUnbounded<(double, Func<byte[]>, WebSocketMessageType)>();
            (_wireFree, _lastArrival) = (0, 0);
            if (phone.Welcome.TryGetProperty("nextFrame", out var next) && phone.Welcome.TryGetProperty("epoch", out var epoch))
            {
                var (e, n) = (epoch.GetUInt32(), next.GetInt64());
                _cursor = _kept.FindIndex(c => c.Epoch > e || c.Epoch == e && c.First + c.Samples.Length > n);
                if (_cursor < 0) _cursor = _kept.Count;
            }
            else
            {
                _kept.Clear();
                _cursor = 0;
            }
        }
        if (TakesPart && !IsPage && phone.Welcome.TryGetProperty("check", out _))
        {
            Say(Report ?? new
            {
                type = "device", check = 1, maker = Maker, model = Model, android = Android, api = 37, app = Version, emulator = IsEmulator, microphone = "allowed", inputs = new[] { "built-in" },
                sources = new object[] { new { source = "unprocessed", rates = new[] { 44100, 48000 } }, new { source = "voice-recognition", rates = new[] { 48000 } } }, bufferMs = 2000, battery = Battery, powerSave = false,
            });
            SayState();
        }
        if (!_capture.IsCompleted) Announce();
    }

    private void SayState() => Say(TakesPart && !IsPage
        ? new { type = "status", state = _capture.IsCompleted ? "idle" : "capturing", hidden = false, screen = Screen, visible = Visible }
        : new { type = "status", state = "capturing", hidden = false });

    private void Announce() => Say(new Dictionary<string, object>
    {
        ["type"] = "capture", ["sampleRate"] = Rate, ["channelCount"] = 1, ["echoCancellation"] = false, ["noiseSuppression"] = ProcessesSound, ["autoGainControl"] = false, [IsPage ? "unknown" : "source"] = Source,
    });

    // ---------------------------------------------------------------- the user of the phone

    public void StartMicrophone()
    {
        if (!_capture.IsCompleted) return;
        _capture = Task.Run(CaptureAsync);
        Announce();
        SayState();
    }

    /// <summary>The user switches the screen, or opens another app and comes back.</summary>
    public void Look(bool screen, bool visible)
    {
        (Screen, Visible) = (screen, visible);
        _hiddenSince = visible ? double.NaN : double.IsNaN(_hiddenSince) ? _clock.Now : _hiddenSince;
        SayState();
    }

    /// <summary>"Measure here" at the place the PC would like to have next.</summary>
    public void MeasureWanted()
    {
        if (Map?.GetProperty("wanted").GetString() is not { } id) return;
        if (IsPage) Say(new { type = "position", id });
        else Measure(id);
    }

    public void Measure(string id) => Say(new { type = "measure", start = true, id });
    public void Skip(string step, string reason = "user") => Say(new Dictionary<string, object> { ["type"] = "check-skip", ["step"] = step, ["reason"] = reason });

    /// <summary>The Wi-Fi is gone for a while: nobody says goodbye.</summary>
    public async Task LoseNetworkAsync(double seconds)
    {
        var (before, phone) = (ReturnsAfter, _phone);
        ReturnsAfter = seconds;
        if (phone is not null) await phone.DropAsync();
        await WaitAsync(seconds + 0.5);
        ReturnsAfter = before;
    }

    public void Say(object message) => Send(() => JsonSerializer.SerializeToUtf8Bytes(message), WebSocketMessageType.Text, 100);

    // ---------------------------------------------------------------- sound

    private bool IsHeldBack => HeldBackAfter is { } limit && !double.IsNaN(_hiddenSince) && _clock.Now - _hiddenSince > limit;

    private double PhoneMs(double at) => ((at - _started) * (1 + SkewPpm * 1e-6) + 5000) * 1000;

    private static float[] QuietNoise(int rate)
    {
        var random = new Random(3);
        var result = new float[rate];
        for (var i = 0; i < rate; i++) result[i] = (float)(0.004 * (random.NextDouble() - 0.5) + 0.004 * Math.Sin(2 * Math.PI * 200 * i / rate));
        return result;
    }

    private async Task CaptureAsync()
    {
        var sound = Sound ?? QuietNoise(Rate);
        var rate = (double.IsNaN(RealRate) ? Rate : RealRate) * (1 + DriftPpm * 1e-6);
        var origin = _clock.Now;
        long frame = 0, delivered = 0;
        var gap = false;
        var nextLoss = LossEvery;
        try
        {
            while (true)
            {
                var due = origin + (delivered + Frames) / rate;
                await WaitAsync(due - _clock.Now);
                delivered += Frames;
                if (IsHeldBack)
                {
                    gap = true; // the system has taken the microphone away; what it would have heard is counted and missing
                    frame += Frames;
                    continue;
                }
                if (LostFrames > 0 && due - origin > nextLoss)
                {
                    nextLoss += LossEvery;
                    frame += LostFrames;
                    delivered += LostFrames;
                    gap = true;
                }
                var samples = new float[Frames];
                for (var i = 0; i < Frames; i++) samples[i] = sound[(frame + i) % sound.Length];
                lock (_gate)
                {
                    _kept.Add(new Chunk(1, frame, samples, PhoneMs(origin + delivered / rate), gap));
                    while (_kept.Count * Frames > 10 * Rate)
                    {
                        _kept.RemoveAt(0);
                        if (_cursor > 0) _cursor--;
                        else _kept[0].Gap = true;
                    }
                    Record(samples);
                }
                gap = false;
                frame += Frames;
                SendSound();
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>Hands everything unsent to the wire.</summary>
    private void SendSound()
    {
        lock (_gate)
        {
            while (_wire is not null && !IsFrozen && _cursor < _kept.Count)
            {
                var c = _kept[_cursor++];
                Send(() => TestPhone.Chunk(c.Samples, c.First, Rate, c.EndMs, ProbeSampleFormat.Float32, c.Epoch, (byte)(c.Gap ? 1 : 0)), WebSocketMessageType.Binary, 32 + 4 * Frames);
            }
        }
    }

    // ---------------------------------------------------------------- the network

    private void Send(Func<byte[]> message, WebSocketMessageType type, int bytes)
    {
        lock (_gate)
        {
            if (_wire is not { } wire || IsFrozen) return;
            var now = _clock.Now;
            _wireFree = Math.Max(_wireFree, now) + bytes / BytesPerSecond;
            var arrives = _wireFree + Delay + Jitter * _random.NextDouble();
            if (StallSeconds > 0 && now >= _nextStall)
            {
                _nextStall = now + StallEvery;
                arrives += StallSeconds;
            }
            _lastArrival = Math.Max(_lastArrival, arrives); // one connection: nothing overtakes
            wire.Writer.TryWrite((_lastArrival, message, type));
        }
    }

    private async Task SendLoopAsync(TestPhone phone, CancellationToken cancellationToken)
    {
        try
        {
            var reader = _wire!.Reader;
            SendSound();
            while (true)
            {
                if (!reader.TryRead(out var next))
                {
                    if (Volatile.Read(ref _testLeft) > 0 && !IsFrozen)
                    {
                        SendTestData();
                        continue;
                    }
                    using var brief = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    brief.CancelAfter(20);
                    try { await reader.WaitToReadAsync(brief.Token); }
                    catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { }
                    continue;
                }
                await WaitAsync(next.Arrives - _clock.Now);
                cancellationToken.ThrowIfCancellationRequested();
                await phone.SendRawAsync(next.Message(), next.Type);
            }
        }
        catch (Exception e) when (e is OperationCanceledException or WebSocketException or ObjectDisposedException or IOException or InvalidOperationException)
        {
        }
    }

    /// <summary>Several pieces at once, as the send buffer of a connection takes them.</summary>
    private void SendTestData()
    {
        lock (_gate)
        for (var i = 0; i < 8 && _testLeft > 0; i++)
        {
            var count = Math.Min(_testLeft, 32 * 1024);
            _testLeft -= count;
            Send(() =>
            {
                var message = new byte[16 + count];
                message[0] = 3;
                return message;
            }, WebSocketMessageType.Binary, count);
        }
    }

    private Task WaitAsync(double seconds) => seconds <= 0 ? Task.CompletedTask : Task.Delay(TimeSpan.FromSeconds(seconds / _speed), _stop.Token);

    // ---------------------------------------------------------------- messages of the PC

    private void Handle(JsonElement message)
    {
        if (IsFrozen) return;
        switch (message.GetProperty("type").GetString())
        {
            case "ping":
                var id = message.GetProperty("id").GetInt32();
                var received = PhoneMs(_clock.Now);
                Say(new { type = "pong", id, t2 = received, t3 = received });
                break;
            case "check" when TakesPart:
                Checks.Enqueue(message);
                if (message.GetProperty("state").GetString() != "running") break;
                var step = message.GetProperty("step").GetString()!;
                if (step == "recording")
                    lock (_gate) (_recording, _recordFrames) = ([], (int)(message.GetProperty("seconds").GetDouble() * RecordingFactor * Rate));
                OnStep?.Invoke(step);
                break;
            case "check-data" when TakesPart:
                Volatile.Write(ref _testLeft, message.GetProperty("bytes").GetInt32());
                break;
            case "positions":
                Map = message;
                break;
            case "file-accept":
                for (var at = 0; at < _file.Length; at += ProbeProtocol.MaxFileChunkBytes)
                {
                    var part = new byte[16 + Math.Min(ProbeProtocol.MaxFileChunkBytes, _file.Length - at)];
                    part[0] = 2;
                    BinaryPrimitives.WriteInt64LittleEndian(part.AsSpan(8), at);
                    _file.AsSpan(at, part.Length - 16).CopyTo(part.AsSpan(16));
                    Send(() => part, WebSocketMessageType.Binary, part.Length);
                }
                break;
            case "bye":
                EndedBecause = message.GetProperty("reason").GetString();
                break;
        }
    }

    /// <summary>Collects a recording for a validation; the lock is held.</summary>
    private void Record(float[] samples)
    {
        if (_recording is null) return;
        _recording.AddRange(samples);
        if (_recording.Count < _recordFrames) return;
        var stream = new MemoryStream();
        using (var wav = new WavWriter(stream, Rate, 24, leaveOpen: true)) wav.Write(_recording.ToArray());
        _file = SendsRubbishAsFile ? [.. "RIFF    WAVE"u8, .. new byte[5000]] : stream.ToArray();
        var seconds = _recording.Count / (double)Rate;
        _recording = null;
        Say(new Dictionary<string, object>
        {
            ["type"] = "file-offer", ["id"] = "check", ["bytes"] = _file.Length, ["sha256"] = PairingCrypto.ToBase64Url(SHA256.HashData(_file)), ["name"] = "", ["seconds"] = seconds, ["source"] = Source, ["check"] = true,
        });
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        await ((Task)Task.WhenAll(_life, _capture)).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        _native?.Dispose();
        _stop.Dispose();
    }
}
