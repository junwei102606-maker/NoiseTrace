using NoiseTrace.Core;
using NoiseTrace.Core.Audio;

namespace NoiseTrace.Probe.Tests;

/// <summary>
/// The real phone page in a real (desktop) Chromium browser: certificate warning, pairing, AudioWorklet, worker,
/// WebSocket, resume. The "microphone" is a WAV file with a known tone. Needs an installed Edge or Chrome, so it is
/// tagged like the other tests that depend on the machine. Set NOISETRACE_PROBE_SCREENSHOTS to a folder to keep pictures.
/// </summary>
[Trait("Category", "Hardware")]
[Trait("Category", "Browser")]
public class BrowserTests(ITestOutputHelper output)
{
    private const double ToneHz = 997;
    private const double ToneAmplitude = 0.25;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Longer than the test: when the browser loops the file it inserts about 200 silent samples.</summary>
    private static string WriteTone(string folder)
    {
        const int rate = 48000, frames = 40 * rate;
        var path = Path.Combine(folder, "tone.wav");
        using var writer = new BinaryWriter(File.Create(path));
        writer.Write("RIFF"u8);
        writer.Write(36 + frames * 2);
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)1);
        writer.Write(rate);
        writer.Write(rate * 2);
        writer.Write((short)2);
        writer.Write((short)16);
        writer.Write("data"u8);
        writer.Write(frames * 2);
        for (var i = 0; i < frames; i++) writer.Write((short)Math.Round(32767 * ToneAmplitude * Math.Sin(2 * Math.PI * ToneHz * i / rate)));
        return path;
    }

    /// <summary>Amplitude of the component at <paramref name="hz"/>, Hann window.</summary>
    private static double AmplitudeAt(float[] x, double hz, int rate)
    {
        double re = 0, im = 0, sum = 0;
        for (var i = 0; i < x.Length; i++)
        {
            var w = 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / x.Length);
            re += w * x[i] * Math.Cos(2 * Math.PI * hz * i / rate);
            im += w * x[i] * Math.Sin(2 * Math.PI * hz * i / rate);
            sum += w;
        }
        return 2 * Math.Sqrt(re * re + im * im) / sum;
    }

    [Theory]
    [InlineData("edge", "en")]
    [InlineData("chrome", "zh-CN")]
    public async Task The_page_pairs_streams_the_microphone_and_resumes(string name, string language)
    {
        var executable = HeadlessBrowser.Find(name);
        Assert.SkipWhen(executable is null, $"{name} is not installed.");
        using var scratch = new TempFolder();
        await using var sut = await ServerUnderTest.StartAsync();
        sut.Server.SetPositions(language == "en"
            ? [new("front", "Front panel"), new("gpu", "Next to the graphics card"), new("psu", "Behind the power supply")]
            : [new("front", "前面板"), new("gpu", "显卡旁"), new("psu", "电源后方")]);
        await using var source = sut.Server.CreateAudioSource();
        var recorder = new BlockRecorder(source);
        await source.StartAsync(Ct);

        await using var browser = await HeadlessBrowser.StartAsync(executable, WriteTone(scratch.Path));
        await browser.SendAsync("Emulation.setDeviceMetricsOverride", new { width = 360, height = 760, deviceScaleFactor = 2, mobile = true });
        await browser.SendAsync("Emulation.setTouchEmulationEnabled", new { enabled = true });

        // The certificate warning, dismissed the way a user does it. No flag switches certificate checks off.
        await browser.SendAsync("Page.navigate", new { url = sut.Server.Pairing!.Url });
        await browser.WaitForAsync("document.getElementById('details-button') && document.getElementById('proceed-link')");
        await PictureAsync(browser, name, "0-warning");
        await browser.EvaluateAsync("document.getElementById('details-button').click(); document.getElementById('proceed-link').click()");
        await browser.WaitForAsync("document.getElementById('start')?.innerText");
        await browser.EvaluateAsync($"document.documentElement.lang === '{language}' || document.getElementById('language').click()");
        await browser.WaitForAsync($"document.documentElement.lang === '{language}'");

        Assert.Equal("", (await browser.EvaluateAsync("location.hash")).GetString()); // the token left the address bar
        Assert.True((await browser.EvaluateAsync("isSecureContext")).GetBoolean());
        Assert.False((await browser.EvaluateAsync("document.getElementById('start').disabled")).GetBoolean());
        Assert.False((await browser.EvaluateAsync("document.documentElement.scrollWidth > innerWidth")).GetBoolean(), "horizontal scrolling at 360 px");
        await PictureAsync(browser, name, "1-ready");

        // Microphone refused: the page says what to do and the one-time token is not used up.
        await browser.EvaluateAsync("navigator.mediaDevices.getUserMedia = () => Promise.reject(new DOMException('Permission denied', 'NotAllowedError'))");
        await browser.EvaluateAsync("document.getElementById('start').click()");
        await browser.WaitForAsync("!document.getElementById('problem').hidden && !document.getElementById('start').disabled");
        Assert.Contains("NotAllowedError", await browser.TextAsync("problem-detail"));
        Assert.Equal(ProbeState.Listening, sut.Server.Status.State);
        await PictureAsync(browser, name, "1-refused");
        await browser.EvaluateAsync("delete navigator.mediaDevices.getUserMedia");

        await browser.EvaluateAsync("document.getElementById('start').click()");
        await Eventually.TrueAsync(() => sut.Server.PendingConfirmation is not null, "confirmation request", 15);
        await browser.WaitForAsync("!document.getElementById('code-panel').hidden");
        Assert.Equal(sut.Server.PendingConfirmation!.Code, await browser.TextAsync("code"));
        Assert.Equal(0, recorder.Count);
        await PictureAsync(browser, name, "2-code");

        sut.Server.PendingConfirmation.Confirm();
        await Eventually.TrueAsync(() => recorder.Blocks.Sum(b => b.Samples.Length) > 3 * 48000, "three seconds of audio", 20);
        await PictureAsync(browser, name, "3-streaming");

        var status = sut.Server.Status;
        output.WriteLine($"{name} {status.Client!.BrowserVersion}: {status.SampleRate} Hz {status.Format}, gaps {status.Gaps}, round trip {status.RoundTripMs:0.0} ms, " +
                         $"latency {status.LatencyMs:0} ms, offset bound {status.ClockOffsetUncertaintyMs:0.00} ms, reported input latency {status.Client.ReportedLatencyMs} ms");
        Assert.Equal((ProbeState.Streaming, ProbeSampleFormat.Float32, 0L), (status.State, status.Format, status.Gaps));
        Assert.Equal((Tristate.No, Tristate.No, Tristate.No), (status.Client.EchoCancellation, status.Client.NoiseSuppression, status.Client.AutoGainControl));
        CheckTone(recorder.Blocks, status.SampleRate);
        var age = MonotonicClock.Shared.Now - recorder.Blocks[^1].Timestamp;
        Assert.InRange(age, 0.04, 0.5);

        // The user announces a position.
        await browser.EvaluateAsync("document.querySelectorAll('#positions button')[1].click()");
        await Eventually.TrueAsync(() => sut.Server.Status.AnnouncedPositionId == "gpu", "announced position");
        await browser.WaitForAsync("document.querySelectorAll('#positions button')[1].getAttribute('aria-pressed') === 'true'");
        await PictureAsync(browser, name, "4-position");

        // Microphone off and on again: a new epoch, no new pairing.
        await browser.EvaluateAsync("document.getElementById('start').click()");
        await sut.StateAsync(ProbeState.Connected);
        Assert.Equal("", (await browser.EvaluateAsync("document.getElementById('problem').hidden ? '' : document.getElementById('problem').innerText")).GetString());
        var before = recorder.Count;
        await browser.EvaluateAsync("document.getElementById('start').click()");
        await Eventually.TrueAsync(() => recorder.Count > before + 10, "audio after the restart", 10);
        Assert.True(recorder.Blocks[before].Flags.HasFlag(AudioBlockFlags.Discontinuity));

        // Reloading the page keeps the session; only the microphone has to be started again.
        await browser.SendAsync("Page.reload");
        await Eventually.TrueAsync(() => sut.Server.Status.Reconnects == 1, "resume after the reload", 15);
        await sut.StateAsync(ProbeState.Connected);
        before = recorder.Count;
        await browser.WaitForAsync("document.getElementById('start')?.innerText");
        await browser.EvaluateAsync("document.getElementById('start').click()");
        await Eventually.TrueAsync(() => recorder.Count > before + 20, "audio after the reload", 10);
        Assert.Single(sut.Confirmations);
        CheckTone(recorder.Blocks[^12..], sut.Server.Status.SampleRate);

        sut.Server.Disconnect();
        await browser.WaitForAsync("document.getElementById('status').dataset.tone === 'attention' && document.getElementById('start').disabled");
        Assert.Equal("", (await browser.EvaluateAsync("sessionStorage.getItem('noisetrace.resume') ?? ''")).GetString());
        await PictureAsync(browser, name, "5-disconnected");
        await Eventually.TrueAsync(() => source.Status.State == AudioSourceState.Stopped, "source stopped");
        Assert.DoesNotContain(browser.Console, line => line.Contains("exceptionThrown") || line.Contains("Content Security Policy"));
    }

    /// <summary>Trouble on the way: Wi-Fi drops, the link is congested, a call takes the microphone.</summary>
    [Fact]
    public async Task Lost_connections_congestion_and_interruptions_are_handled_honestly()
    {
        var executable = HeadlessBrowser.Find("edge") ?? HeadlessBrowser.Find("chrome");
        Assert.SkipWhen(executable is null, "Neither Edge nor Chrome is installed.");
        using var scratch = new TempFolder();
        await using var sut = await ServerUnderTest.StartAsync();
        await using var source = sut.Server.CreateAudioSource();
        var recorder = new BlockRecorder(source);
        await source.StartAsync(Ct);
        await using var browser = await HeadlessBrowser.StartAsync(executable, WriteTone(scratch.Path));
        await browser.SendAsync("Page.navigate", new { url = sut.Server.Pairing!.Url });
        await browser.WaitForAsync("document.getElementById('details-button') && document.getElementById('proceed-link')");
        await browser.EvaluateAsync("document.getElementById('details-button').click(); document.getElementById('proceed-link').click()");
        await browser.WaitForAsync("document.getElementById('start')?.innerText");
        await browser.EvaluateAsync("document.getElementById('start').click()");
        await Eventually.TrueAsync(() => sut.Server.PendingConfirmation is not null, "confirmation request", 15);
        sut.Server.PendingConfirmation!.Confirm();
        await Eventually.TrueAsync(() => recorder.Count > 15, "audio", 10);

        // The connection is cut without a goodbye. The page comes back by itself and resends what got lost on the way.
        CutConnection(sut.Server);
        await Eventually.TrueAsync(() => sut.Server.Status.Reconnects == 1, "automatic resume", 10);
        var after = recorder.Count;
        await Eventually.TrueAsync(() => recorder.Count > after + 12, "audio after the resume", 10);
        Assert.DoesNotContain(recorder.Blocks, b => b.Flags.HasFlag(AudioBlockFlags.Discontinuity));
        Assert.Equal((0L, 0L), (sut.Server.Status.Gaps, sut.Server.Status.FramesLost));
        CheckTone(recorder.Blocks[^20..], 48000); // the window contains the cut
        CheckSpacing(recorder.Blocks);

        // The socket does not drain for 12 s. The buffer holds 10 s, so about 2 s have to go, oldest first.
        var before = recorder.Count;
        await browser.EvaluateInWorkerAsync("Object.defineProperty(socket, 'bufferedAmount', { configurable: true, get: () => 1e9 })");
        await Task.Delay(TimeSpan.FromSeconds(12), Ct);
        Assert.Equal(ProbeState.Connected, sut.Server.Status.State); // still answering pings, but no audio
        await browser.EvaluateInWorkerAsync("delete socket.bufferedAmount");
        await Eventually.TrueAsync(() => recorder.Count > before + 240, "the backlog", 10);
        var status = sut.Server.Status;
        output.WriteLine($"12 s of congestion: {status.Gaps} gap, {status.FramesLost / 48000.0:0.00} s lost, now {status.Format}");
        Assert.Equal((1L, ProbeSampleFormat.Int16), (status.Gaps, status.Format));
        Assert.InRange(status.FramesLost / 48000.0, 1.5, 3.0);
        var broken = recorder.Blocks.Select((b, i) => (b, i)).Where(x => x.b.Flags.HasFlag(AudioBlockFlags.Discontinuity)).Select(x => x.i).ToArray();
        var gap = Assert.Single(broken);
        Assert.Equal(status.FramesLost / 48000.0, recorder.Blocks[gap].Timestamp - recorder.Blocks[gap - 1].Timestamp - 2048 / 48000.0, 0.02);
        CheckTone(recorder.Blocks[(gap + 1)..(gap + 25)], 48000); // 16-bit with dither

        // A call mutes the microphone: a gap, not recorded silence.
        await browser.EvaluateInWorkerAsync("interrupted = true");
        before = recorder.Count;
        await sut.StateAsync(ProbeState.Connected);
        await browser.EvaluateInWorkerAsync("interrupted = false");
        await Eventually.TrueAsync(() => recorder.Count > before + 5, "audio after the interruption", 10);
        Assert.Equal(2, sut.Server.Status.Gaps);
        Assert.Equal(2, recorder.Blocks.Count(b => b.Flags.HasFlag(AudioBlockFlags.Discontinuity)));
        Assert.DoesNotContain(browser.Console, line => line.Contains("exceptionThrown"));
    }

    /// <summary>Cuts the TCP connection on the PC side, which the product never does by itself.</summary>
    private static void CutConnection(ProbeServer server)
    {
        const System.Reflection.BindingFlags any = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
        var session = typeof(ProbeServer).GetField("_session", any)!.GetValue(server)!;
        ((ProbeConnection)session.GetType().GetProperty("Connection", any)!.GetValue(session)!).Abort();
    }

    private static void CheckSpacing(BlockRecorder.Block[] blocks)
    {
        for (var i = 1; i < blocks.Length; i++)
            Assert.Equal(blocks[i - 1].Samples.Length / 48000.0, blocks[i].Timestamp - blocks[i - 1].Timestamp, 0.01);
    }

    private void CheckTone(BlockRecorder.Block[] blocks, int rate)
    {
        var samples = blocks.Where(b => b.Rate == rate).SelectMany(b => b.Samples).ToArray();
        var count = Math.Min(samples.Length, rate);
        samples = samples[^count..];

        // A sine obeys x[n] = 2 cos(w) x[n-1] - x[n-2]; a missing, repeated or zeroed sample anywhere breaks that.
        var recurrence = 2 * Math.Cos(2 * Math.PI * ToneHz / rate);
        var seam = Enumerable.Range(2, count - 2).Max(i => Math.Abs(samples[i] - (recurrence * samples[i - 1] - samples[i - 2])));
        Assert.True(seam < 0.002, $"the tone is interrupted (residual {seam:0.0000})");

        var step = rate / (double)count;
        double bestHz = 0, best = 0;
        for (var hz = ToneHz - 20; hz <= ToneHz + 20; hz += step / 8)
        {
            var amplitude = AmplitudeAt(samples, hz, rate);
            if (amplitude > best) (best, bestHz) = (amplitude, hz);
        }
        var rms = Math.Sqrt(samples.Average(s => (double)s * s));
        output.WriteLine($"tone at {bestHz:0.00} Hz, amplitude {best:0.0000}, rms {rms:0.0000} ({count} samples)");
        Assert.Equal(ToneHz, bestHz, step / 4);
        Assert.Equal(ToneAmplitude, best, 0.01);
        Assert.Equal(ToneAmplitude / Math.Sqrt(2), rms, 0.01); // nothing but the tone
    }

    private static async Task PictureAsync(HeadlessBrowser browser, string name, string step)
    {
        var folder = Environment.GetEnvironmentVariable("NOISETRACE_PROBE_SCREENSHOTS");
        if (string.IsNullOrEmpty(folder)) return;
        Directory.CreateDirectory(folder);
        await browser.ScreenshotAsync(Path.Combine(folder, $"{name}-{step}.png"));
    }
}
