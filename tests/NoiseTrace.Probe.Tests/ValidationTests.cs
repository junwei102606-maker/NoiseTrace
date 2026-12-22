using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text.Json;
using NoiseTrace.Core;
using NoiseTrace.Core.Audio;

namespace NoiseTrace.Probe.Tests;

/// <summary>The messages for a validation (docs/PROBE_PROTOCOL.md, section 10): old and new on either side, and a phone that cannot be trusted.</summary>
public class ValidationTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static object Device(string model = "Pixel 9") => new
    {
        type = "device", check = 1, maker = "Google", model, android = "17", api = 37, app = "0.12.0", emulator = false, microphone = "allowed", inputs = new[] { "built-in", "usb" },
        sources = new object[] { new { source = "unprocessed", rates = new[] { 48000, 44100 } }, new { source = "mic", rates = new[] { 48000 } } }, bufferMs = 2000, battery = "optimised", powerSave = true,
    };

    private static async Task<TestPhone> TakePartAsync(ServerUnderTest sut, NativePhone native)
    {
        var phone = await native.PairAsync(sut);
        Assert.Equal(ProbeProtocol.CheckVersion, phone.Welcome.GetProperty("check").GetInt32());
        await phone.SendAsync(Device());
        await Eventually.TrueAsync(() => sut.Server.PhoneTakesPart, "the report");
        return phone;
    }

    [Fact]
    public async Task The_phone_introduces_itself_and_shows_the_steps_also_after_an_interruption()
    {
        await using var sut = await ServerUnderTest.StartAsync();
        IProbeValidation server = sut.Server;
        using var native = new NativePhone();
        var pin = NativePhone.PinOf(sut.Server.Pairing!.Url);
        server.Show(new ProbeCheckStep { Step = "connect", Number = 1, Count = 11 });
        var phone = await TakePartAsync(sut, native);

        var report = sut.Server.Status.Client!.Report!;
        Assert.Equal(("Google", "Pixel 9", "17", 37, "0.12.0", false), (report.Maker, report.Model, report.AndroidVersion, report.ApiLevel, report.AppVersion, report.IsEmulator));
        Assert.Equal(["built-in", "usb"], report.Inputs);
        Assert.Equal([ProbeCaptureSource.Unprocessed, ProbeCaptureSource.Other], report.Paths.Select(p => p.Source));
        Assert.Equal([44100, 48000], report.Paths[0].SampleRates);
        Assert.Equal((2000, ProbeBatteryState.Optimised, Tristate.Yes, Tristate.Yes), (report.BufferMs, report.Battery, report.PowerSaving, report.MicrophoneAllowed));

        // What had been going on before the phone came is shown as soon as it has introduced itself.
        var step = await phone.ExpectAsync("check");
        Assert.Equal(("running", "connect", 1, 11), (step.GetProperty("state").GetString(), step.GetProperty("step").GetString(), step.GetProperty("number").GetInt32(), step.GetProperty("count").GetInt32()));
        server.Show(new ProbeCheckStep { Step = "network", Number = 4, Count = 11, Seconds = 12 });
        Assert.Equal(12, (await phone.ExpectAsync("check")).GetProperty("seconds").GetDouble());

        await phone.SendAsync(new { type = "status", state = "capturing", hidden = false, screen = false, visible = false });
        await Eventually.TrueAsync(() => sut.Server.Status is { ScreenOn: Tristate.No, AppVisible: Tristate.No }, "the screen");

        Assert.True(server.Interrupt());
        await sut.StateAsync(ProbeState.Reconnecting);
        Assert.False(server.Interrupt());
        await phone.DisposeAsync();
        await using var back = await native.ReturnAsync(sut, pin);
        await back.SendAsync(Device());
        Assert.Equal("network", (await back.ExpectAsync("check")).GetProperty("step").GetString());
        Assert.Equal(1, sut.Server.Status.Reconnects);

        var skips = new ConcurrentQueue<ProbeCheckSkip>();
        server.StepSkipped += skips.Enqueue;
        await back.SendAsync(new { type = "check-skip", step = "network", reason = "user" });
        await back.SendAsync(new { type = "check-skip", step = "network", reason = "<b>something else</b>" });
        await Eventually.TrueAsync(() => skips.Count == 2, "both skips");
        Assert.Equal([new("network", "user"), new("network", "other")], skips);

        server.Show(new ProbeCheckStep { State = ProbeCheckState.Done, Passed = 7, Attention = 2, Failed = 1, Open = 1 });
        var done = await back.ExpectAsync("check");
        Assert.Equal(("done", 7, 2, 1, 1), (done.GetProperty("state").GetString(), done.GetProperty("passed").GetInt32(), done.GetProperty("attention").GetInt32(), done.GetProperty("failed").GetInt32(), done.GetProperty("open").GetInt32()));
        server.Show(null); // says nothing to the phone
        server.Show(new ProbeCheckStep { State = ProbeCheckState.Cancelled });
        Assert.Equal("cancelled", (await back.ExpectAsync("check")).GetProperty("state").GetString());
    }

    [Fact]
    public async Task Older_apps_and_the_browser_page_are_not_bothered()
    {
        using var folder = new TempFolder();
        await using var sut = await ServerUnderTest.StartAsync();
        IProbeValidation server = sut.Server;
        using var native = new NativePhone();
        await using (var old = await native.PairAsync(sut)) // never says "device"
        {
            Assert.False(server.PhoneTakesPart);
            server.Show(new ProbeCheckStep { Step = "network", Number = 1, Count = 2 });
            Assert.Null(await server.MeasureThroughputAsync(1000, TimeSpan.FromSeconds(1), Ct));
            sut.Server.SetPositions([new ProbePosition("a", "A")]);
            await old.ExpectAsync("positions"); // the next message it gets; "check" would have come before
            Assert.Null(sut.Server.Status.Client!.Report);
            Assert.Equal((Tristate.Unknown, Tristate.Unknown), (sut.Server.Status.ScreenOn, sut.Server.Status.AppVisible));
            // Pings and interruptions work with every phone.
            server.SetPingInterval(ProbeProtocol.ShortestPingInterval);
            await Eventually.TrueAsync(() => server.Pings.Count(p => p.IsAnswered) > 15, "answers");
            Assert.All(server.Pings.Where(p => p.IsAnswered), p => Assert.InRange(p.Seconds, 0, 5));
            await old.SendAsync(new { type = "bye" });
            await sut.StateAsync(ProbeState.Listening);
        }
        Assert.Empty(server.Pings);

        await using var page = await sut.PairAsync();
        Assert.False(page.Welcome.TryGetProperty("check", out _));
        await page.SendAsync(Device());
        await page.SendAsync(new { type = "check-skip", step = "network" });
        await page.SendAsync(new { type = "position", id = "a" });
        await page.ExpectAsync("position");
        Assert.False(server.PhoneTakesPart);
        Assert.Null(sut.Server.Status.Client!.Report);
        await page.SendRawAsync([3, .. new byte[100]], WebSocketMessageType.Binary);
        Assert.Equal("protocol", await page.ExpectByeAsync());
    }

    [Fact]
    public async Task Nothing_is_accepted_before_the_user_has_agreed()
    {
        await using var sut = await ServerUnderTest.StartAsync();
        IProbeValidation server = sut.Server;
        var skips = new ConcurrentQueue<ProbeCheckSkip>();
        server.StepSkipped += skips.Enqueue;
        using var native = new NativePhone();
        var url = sut.Server.Pairing!.Url;
        await using var phone = await native.AuthenticateAsync(sut, TestPhone.TokenOf(url), NativePhone.PinOf(url));
        await phone.ExpectAsync("welcome");
        server.Show(new ProbeCheckStep { Step = "network", Number = 1, Count = 2 });
        await phone.SendAsync(Device());
        await phone.SendAsync(new { type = "check-skip", step = "network", reason = "user" });
        await phone.SendAsync(new { type = "status", state = "idle", hidden = true });
        await Eventually.TrueAsync(() => sut.Server.Status.PageHidden, "the last message");
        Assert.Null(sut.Server.Status.Client!.Report);
        Assert.Empty(skips);
        Assert.False(server.Interrupt());
        Assert.Null(await server.MeasureThroughputAsync(1000, TimeSpan.FromSeconds(1), Ct));
        await phone.SendRawAsync([3, .. new byte[100]], WebSocketMessageType.Binary);
        Assert.Equal("protocol", await phone.ExpectByeAsync());
    }

    /// <summary>Everything in the report is somebody else's text: cut, cleaned, or left out.</summary>
    [Fact]
    public async Task A_report_full_of_nonsense_does_no_harm()
    {
        await using var sut = await ServerUnderTest.StartAsync();
        using var native = new NativePhone();
        await using var phone = await native.PairAsync(sut);
        await phone.SendAsync(new
        {
            type = "device", check = 99999999, maker = "Evil\u202Emaker" + new string('x', 500), model = 12, android = "17; serial=ABC123", api = -5, app = "192.168.1.17:8080", emulator = "maybe",
            inputs = new object[] { "Ivy's headset", "usb", 7, "usb" }, bufferMs = 1e9, battery = new { a = 1 }, powerSave = "x",
            sources = Enumerable.Range(0, 200).Select(i => (object)new { source = i % 2 == 0 ? "unprocessed" : null, rates = Enumerable.Range(0, 5).Select(r => 1 + r * 40000).ToArray() }).Take(40).ToArray(),
        });
        await Eventually.TrueAsync(() => sut.Server.Status.Client?.Report is not null, "the report");
        var report = sut.Server.Status.Client!.Report!;
        Assert.Equal((1000, 40, "", "", 0, ""), (report.CheckVersion, report.Maker.Length, report.Model, report.AndroidVersion, report.ApiLevel, report.AppVersion));
        Assert.DoesNotContain('\u202E', report.Maker);
        Assert.Equal(["usb"], report.Inputs);
        Assert.InRange(report.Paths.Count, 1, 8);
        Assert.All(report.Paths, p => Assert.Equal([40001, 80001, 120001, 160001], p.SampleRates));
        Assert.Equal((null, ProbeBatteryState.Unknown, Tristate.Unknown, false), (report.BufferMs, report.Battery, report.PowerSaving, report.IsEmulator));
        Assert.Equal(ProbeState.Connected, sut.Server.Status.State);

        // Repeating it all the time is a flood like any other.
        try
        {
            for (var i = 0; i < 200; i++) await phone.SendAsync(Device());
        }
        catch (Exception e) when (e is WebSocketException or IOException)
        {
            // The PC has hung up already.
        }
        await sut.StateAsync(ProbeState.Listening);
        Assert.Equal("protocol", await phone.ExpectByeAsync());
    }

    [Fact]
    public async Task Test_data_is_counted_only_when_and_as_far_as_it_was_asked_for()
    {
        await using var sut = await ServerUnderTest.StartAsync();
        IProbeValidation server = sut.Server;
        using var native = new NativePhone();
        await using var phone = await TakePartAsync(sut, native);
        byte[] Piece(int size) => [3, .. new byte[15 + size]];

        var measuring = server.MeasureThroughputAsync(100_000, TimeSpan.FromSeconds(10), Ct);
        Assert.Equal(100_000, (await phone.ExpectAsync("check-data")).GetProperty("bytes").GetInt32());
        Assert.Null(await server.MeasureThroughputAsync(1000, TimeSpan.FromSeconds(1), Ct)); // one at a time
        for (var i = 0; i < 4; i++) await phone.SendRawAsync(Piece(25_000), WebSocketMessageType.Binary);
        var result = (await measuring)!;
        Assert.Equal(75_000, result.Bytes); // the first piece only starts the watch
        Assert.True(result.BytesPerSecond > 0);
        Assert.Equal(0, (await phone.ExpectAsync("check-data")).GetProperty("bytes").GetInt32());

        // A slow phone: what has arrived until the limit counts, and the rest of it is still allowed to arrive.
        measuring = server.MeasureThroughputAsync(90_000, TimeSpan.FromMilliseconds(400), Ct);
        await phone.ExpectAsync("check-data");
        await phone.SendRawAsync(Piece(30_000), WebSocketMessageType.Binary);
        await Task.Delay(50, Ct);
        await phone.SendRawAsync(Piece(30_000), WebSocketMessageType.Binary);
        Assert.Equal(30_000, (await measuring)!.Bytes);
        await phone.ExpectAsync("check-data");
        await phone.SendRawAsync(Piece(30_000), WebSocketMessageType.Binary);
        await phone.SendAsync(new { type = "status", state = "idle", hidden = true });
        await Eventually.TrueAsync(() => sut.Server.Status.PageHidden, "still connected");
        await phone.SendRawAsync(Piece(1), WebSocketMessageType.Binary);
        Assert.Equal("protocol", await phone.ExpectByeAsync());
        Assert.Throws<ArgumentOutOfRangeException>(() => server.SetPingInterval(TimeSpan.FromMilliseconds(1)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => server.MeasureThroughputAsync(ProbeProtocol.MaxTestBytes + 1, TimeSpan.FromSeconds(1), Ct));
    }

    [Fact]
    public async Task Positions_and_recordings_of_a_validation_stay_apart_from_those_of_the_user()
    {
        using var folder = new TempFolder();
        await using var sut = await ServerUnderTest.StartAsync();
        IProbeValidation server = sut.Server;
        var (own, check) = (new ConcurrentQueue<ProbeMeasurementRequest>(), new ConcurrentQueue<ProbeMeasurementRequest>());
        sut.Server.MeasurementRequested += own.Enqueue;
        server.CheckMeasurementRequested += check.Enqueue;
        var (files, checkFiles) = (new ConcurrentQueue<ProbeRecording>(), new ConcurrentQueue<ProbeRecording>());
        sut.Server.RecordingReceived += files.Enqueue;
        server.CheckRecordingReceived += checkFiles.Enqueue;

        await using var app = new ScriptedApp(sut);
        sut.Server.SetMap(new ProbeMap { LayoutId = "sff", Positions = [new("own", "Mine")] });
        await app.ScanAsync();
        await Eventually.TrueAsync(() => server.PhoneTakesPart, "the report");
        server.SetCheckMap(new ProbeMap { LayoutId = "tower", Positions = [new("front", "Front")], Measurement = ProbeMeasurementState.Ready });
        await Eventually.TrueAsync(() => app.Map?.GetProperty("layout").GetString() == "tower", "the places of the validation");
        sut.Server.SetMap(new ProbeMap { LayoutId = "laptop", Positions = [new("own", "Mine")] }); // the acoustic map page does this whenever something changes
        app.Measure("own"); // not on offer now
        app.Measure("front");
        await Eventually.TrueAsync(() => check.Count == 1, "the request");
        Assert.Equal(("front", 0), (check.Single().PositionId, own.Count));
        server.SetCheckMap(null);
        await Eventually.TrueAsync(() => app.Map?.GetProperty("layout").GetString() == "laptop", "the places of the user");

        // Without a folder recordings are refused; the one of the user stays off as well.
        server.SetCheckRecordings(folder.Path);
        app.StartMicrophone();
        await Eventually.TrueAsync(() => sut.Server.Status.State == ProbeState.Streaming, "sound");
        server.Show(new ProbeCheckStep { Step = "recording", Number = 1, Count = 1, Seconds = 0.5 });
        await Eventually.TrueAsync(() => checkFiles.Count == 1, "the recording");
        var recording = checkFiles.Single();
        Assert.True(recording.IsForCheck);
        Assert.Equal(folder.Path, Path.GetDirectoryName(recording.Path));
        Assert.Empty(files);
        server.SetCheckRecordings(null);
        server.Show(new ProbeCheckStep { Step = "recording", Number = 1, Count = 1, Seconds = 0.2 });
        await Task.Delay(700, Ct);
        Assert.Single(checkFiles);
        Assert.Single(Directory.GetFiles(folder.Path));
    }
}
