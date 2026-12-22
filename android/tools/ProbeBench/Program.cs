using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Text.Json;
using NoiseTrace.Core;
using NoiseTrace.Core.Audio;
using NoiseTrace.Probe;

// Usage: ProbeBench <data folder> <probe port> <control port>
// Listens on 127.0.0.1 only. A client connects to the control port, sends one command per line and gets one line back.
// Emulators and phones on a cable reach both ports with "adb reverse".
var folder = Path.GetFullPath(args[0]);
var (probePort, controlPort) = (int.Parse(args[1]), int.Parse(args[2]));

await using var server = new ProbeServer();
var options = new ProbeServerOptions
{
    CertificateDirectory = Path.Combine(folder, "identity"), RecordingsDirectory = Path.Combine(folder, "recordings"),
    Address = IPAddress.Loopback, Port = probePort,
};
var validation = new BenchValidation(server, options, folder);
var recordings = new ConcurrentQueue<ProbeRecording>();
var requests = new ConcurrentQueue<string>();
(string Id, string Label, double X, double Y)[] places =
[
    ("front", "Front", 0.04, 0.45), ("top", "Top", 0.5, 0.03), ("rear", "Back", 0.96, 0.23), ("gpu", "Outside, at the graphics card", 0.6, 0.6),
    ("psu", "Outside, at the power supply", 0.8, 0.9), ("custom-1", "Position 1", 0.3, 0.8),
];
var measured = new HashSet<string>();
server.RecordingReceived += recordings.Enqueue;
server.PositionAnnounced += p => requests.Enqueue($"position {p.PositionId}");
server.MeasurementRequested += r =>
{
    requests.Enqueue(r.Start ? $"measure {r.PositionId}" : "cancel");
    if (r.Start) _ = MeasureAsync(r.PositionId!);
    else Show(ProbeMeasurementState.Ready);
};
Show(ProbeMeasurementState.Unavailable);

var audio = new List<float>();
var (breaks, rate, origin) = (0, 0, "");
IAudioSource? source = null;
await server.StartAsync(options);
source = await ListenAsync();

var control = new TcpListener(IPAddress.Loopback, controlPort);
control.Start();
Console.WriteLine($"ready, probe {probePort}, control {controlPort}");
while (true)
{
    var client = await control.AcceptTcpClientAsync();
    _ = Task.Run(async () =>
    {
        using (client)
        {
            using var reader = new StreamReader(client.GetStream(), Encoding.UTF8);
            await using var writer = new StreamWriter(client.GetStream(), new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
            while (await reader.ReadLineAsync() is { } line)
            {
                try
                {
                    await writer.WriteLineAsync(await RunAsync(line.Trim()));
                }
                catch (Exception e)
                {
                    await writer.WriteLineAsync("error " + e.Message.ReplaceLineEndings(" "));
                }
            }
        }
    });
}

async Task<string> RunAsync(string command)
{
    var parts = command.Split(' ', 2);
    switch (parts[0])
    {
        case "link":
            if (server.Status.State != ProbeState.Listening) server.Disconnect();
            return server.RegeneratePairing()?.Url ?? "none";
        case "qr": // writes the code as the desktop application shows it, for the camera of an emulator (-virtualscene-poster)
            if (server.Pairing is not { } offer) return "none";
            File.WriteAllBytes(parts[1], Bitmap(offer.QrModules));
            return "ok";
        case "status":
            var s = server.Status;
            return JsonSerializer.Serialize(new
            {
                state = s.State.ToString(), code = s.ConfirmCode, device = s.Client?.DeviceName, source = s.Client?.CaptureSource.ToString(), rate = s.SampleRate,
                seconds = s.SecondsReceived, gaps = s.Gaps, lost = s.FramesLost, reconnects = s.Reconnects, failed = s.FailedAttempts, position = s.AnnouncedPositionId,
                format = s.Format.ToString(), paired = server.PairedDevices.Count, roundTrip = Finite(s.RoundTripMs), latency = Finite(s.LatencyMs), drift = Finite(s.DriftPpm), origin,
            });
        case "confirm":
            for (var i = 0; i < 500 && server.PendingConfirmation is null; i++) await Task.Delay(10);
            return server.PendingConfirmation is { } pending && pending.Confirm() ? pending.Code : "none";
        case "reject":
            return server.PendingConfirmation?.Reject() == true ? "ok" : "none";
        case "disconnect":
            server.Disconnect();
            return "ok";
        case "forget":
            return server.PairedDevices.Count(d => server.ForgetDevice(d.Id)).ToString();
        case "drop": // the TCP connection dies without a goodbye, which the product never does by itself
            const BindingFlags any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
            var session = typeof(ProbeServer).GetField("_session", any)!.GetValue(server);
            var connection = session?.GetType().GetProperty("Connection", any)!.GetValue(session);
            connection?.GetType().GetMethod("Abort")!.Invoke(connection, null);
            return connection is null ? "none" : "ok";
        case "restart": // "restart new": with another identity, as if another PC had taken over the address
            await server.StopAsync();
            await server.StartAsync(options with { ForceNewCertificate = parts.Length > 1 });
            source = await ListenAsync();
            return "ok";
        case "map":
            if (parts[1] == "reset") measured.Clear();
            Show(parts[1] == "off" ? ProbeMeasurementState.Unavailable : ProbeMeasurementState.Ready);
            return "ok";
        case "requests":
            return JsonSerializer.Serialize(requests);
        case "recordings":
            return JsonSerializer.Serialize(recordings.Select(r => new
            {
                file = Path.GetFileName(r.Path), r.Bytes, r.Name, r.DeviceName, r.DurationSeconds, r.PositionId, r.LayoutId, source = r.CaptureSource.ToString(), gaps = r.Gaps.Count,
            }));
        case "tone": // frequency and amplitude of the sine in the last second, and how well it fits: a seam anywhere shows
            return JsonSerializer.Serialize(Tone());
        case "validate": // the checks of the validation centre; "validate short" takes about two minutes
            return validation.Start(parts.Length > 1);
        case "validation":
            return validation.Describe();
        case "cancel":
            return validation.Cancel();
        case "clear":
            lock (audio) { audio.Clear(); breaks = 0; }
            return "ok";
        case "quit":
            await server.StopAsync();
            Environment.Exit(0);
            return "";
        default:
            return "unknown command";
    }
}

// 24-bit BMP, 16 pixels per module, with the quiet zone of 4 modules.
static byte[] Bitmap(bool[,] modules)
{
    const int scale = 16, quiet = 4;
    var size = (modules.GetLength(0) + 2 * quiet) * scale; // a multiple of 4, so rows need no padding
    var file = new byte[54 + size * size * 3];
    file.AsSpan(54).Fill(255);
    "BM"u8.CopyTo(file);
    BitConverter.TryWriteBytes(file.AsSpan(2), file.Length);
    BitConverter.TryWriteBytes(file.AsSpan(10), 54);
    BitConverter.TryWriteBytes(file.AsSpan(14), 40);
    BitConverter.TryWriteBytes(file.AsSpan(18), size);
    BitConverter.TryWriteBytes(file.AsSpan(22), -size); // top row first
    BitConverter.TryWriteBytes(file.AsSpan(26), (short)1);
    BitConverter.TryWriteBytes(file.AsSpan(28), (short)24);
    for (var y = 0; y < size; y++)
    {
        for (var x = 0; x < size; x++)
        {
            var (row, column) = (y / scale - quiet, x / scale - quiet);
            if (row < 0 || column < 0 || row >= modules.GetLength(0) || column >= modules.GetLength(0) || !modules[row, column]) continue;
            file.AsSpan(54 + (y * size + x) * 3, 3).Clear();
        }
    }
    return file;
}

static double? Finite(double x) => double.IsFinite(x) ? x : null;

async Task<IAudioSource> ListenAsync()
{
    if (source is not null) await source.DisposeAsync();
    var next = server.CreateAudioSource();
    next.BlockAvailable += (in AudioBlock b) =>
    {
        lock (audio)
        {
            rate = b.SampleRate;
            if (b.Flags.HasFlag(AudioBlockFlags.Discontinuity)) breaks++;
            audio.AddRange(b.Samples.Span);
            if (audio.Count > 60 * rate) audio.RemoveRange(0, audio.Count - 60 * rate);
        }
        origin = next.Device.Origin.ToString();
    };
    next.StatusChanged += status => { if (status.State == AudioSourceState.Stopped) _ = next.StartAsync(); }; // wait for the next phone
    await next.StartAsync();
    return next;
}

object Tone()
{
    float[] x;
    int fs, broken;
    lock (audio)
    {
        (fs, broken) = (rate, breaks);
        if (fs == 0 || audio.Count < fs) return new { hz = 0.0, seconds = 0.0 };
        x = [.. audio];
    }
    var last = x[^fs..];
    double bestHz = 0, best = 0;
    for (var step = 50.0; step > 0.01; step /= 10)
    {
        var (low, high) = best == 0 ? (50.0, 20000.0) : (bestHz - 10 * step, bestHz + 10 * step);
        if (best == 0) step = 2;
        for (var hz = low; hz <= high; hz += step)
        {
            double re = 0, im = 0;
            for (var i = 0; i < last.Length; i++)
            {
                var w = 1 - Math.Cos(2 * Math.PI * i / last.Length);
                re += w * last[i] * Math.Cos(2 * Math.PI * hz * i / fs);
                im += w * last[i] * Math.Sin(2 * Math.PI * hz * i / fs);
            }
            var amplitude = 2 * Math.Sqrt(re * re + im * im) / last.Length;
            if (amplitude > best) (best, bestHz) = (amplitude, hz);
        }
    }
    // A sine obeys x[n] = 2 cos(w) x[n-1] - x[n-2]; a missing, repeated or zeroed sample anywhere breaks that.
    var c = 2 * Math.Cos(2 * Math.PI * bestHz / fs);
    var seams = 0;
    for (var i = 2; i < x.Length; i++) if (Math.Abs(x[i] - (c * x[i - 1] - x[i - 2])) > 0.02 * best + 1e-4) seams++;
    return new { hz = bestHz, amplitude = best, seconds = x.Length / (double)fs, breaks = broken, seams };
}

void Show(ProbeMeasurementState state, string? id = null, double seconds = 0) => server.SetMap(new ProbeMap
{
    LayoutId = "tower", Measurement = state, MeasuredPositionId = id, PhaseSeconds = seconds,
    WantedPositionId = places.Select(p => p.Id).FirstOrDefault(p => !measured.Contains(p)),
    Positions = [.. places.Select(p => new ProbePosition(p.Id, p.Label) { X = p.X, Y = p.Y, IsMeasured = measured.Contains(p.Id) })],
});

async Task MeasureAsync(string id)
{
    Show(ProbeMeasurementState.Settling, id, 1.5);
    await Task.Delay(1500);
    if (requests.Last() == "cancel") return;
    Show(ProbeMeasurementState.Measuring, id, 4);
    await Task.Delay(4000);
    if (requests.Last() == "cancel") return;
    measured.Add(id);
    Show(ProbeMeasurementState.Ready);
}
