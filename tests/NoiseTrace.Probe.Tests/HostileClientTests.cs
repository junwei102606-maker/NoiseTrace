using System.Diagnostics;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using NoiseTrace.Core;

namespace NoiseTrace.Probe.Tests;

/// <summary>Clients that do not play by the rules: strangers in the network and phones with a broken clock.</summary>
public sealed class HostileClientTests
{
    /// <summary>JSON may contain halves of characters. Reading such a string throws an exception of its own.</summary>
    [Theory]
    [InlineData("""{"type":"\ud800"}""")]
    [InlineData("""{"type":"hello","proto":1,"mode":"\udc00","nonce":"AAAAAAAAAAAAAAAAAAAAAA"}""")]
    [InlineData("""{"type":"hello","proto":1e999,"mode":"pair"}""")]
    [InlineData("""{"\ud800":1}""")]
    [InlineData("""{"type":["hello"]}""")]
    [InlineData("""[[[[[[[[[[[[[[[[]]]]]]]]]]]]]]]]""")]
    public async Task Broken_text_is_a_protocol_violation_and_counts(string text)
    {
        await using var sut = await ServerUnderTest.StartAsync();
        await using var stranger = sut.NewPhone();
        await stranger.ConnectAsync();
        await stranger.SendTextAsync(text);
        Assert.Equal("protocol", await stranger.ExpectByeAsync());
        await Eventually.TrueAsync(() => sut.Server.Status.FailedAttempts == 1, "failed attempt");
        await using var phone = await sut.PairAsync(); // the next one is served as usual
    }

    [Fact]
    public async Task Broken_text_ends_a_running_session_in_the_defined_way()
    {
        await using var sut = await ServerUnderTest.StartAsync();
        await using var phone = await sut.PairAsync();
        await phone.SendTextAsync("""{"type":"position","id":"\ud800"}""");
        await phone.SendTextAsync("""{"type":"\ud800"}""");
        Assert.Equal("protocol", await phone.ExpectByeAsync());
        await sut.StateAsync(ProbeState.Listening);
    }

    /// <summary>A phone whose clock jumps by hours. The sound belongs to now, whatever the phone claims.</summary>
    [Theory]
    [InlineData(-7200)]
    [InlineData(-1e6)]
    [InlineData(7200)]
    public async Task Sound_never_gets_a_time_that_cannot_be(double jump)
    {
        await using var sut = await ServerUnderTest.StartAsync();
        await using var phone = await sut.PairAsync(clockOffset: 2e6);
        await using var source = sut.Server.CreateAudioSource();
        var recorder = new BlockRecorder(source);
        await source.StartAsync(TestContext.Current.CancellationToken);
        await Eventually.TrueAsync(() => phone.PingsAnswered >= 3, "pings");
        var start = MonotonicClock.Shared.Now;
        var samples = new float[2048];
        Array.Fill(samples, 0.25f);
        var clock = Stopwatch.StartNew();
        for (var i = 0; i < 40; i++)
        {
            // From the middle on the phone has another idea of the time, first within the stream and then after a restart of its microphone.
            var claimed = MonotonicClock.Shared.Now + (i >= 10 ? jump : 0);
            await phone.SendChunkAsync(samples, i * 2048L, 48000, claimed, epoch: i < 25 ? 1u : 2u);
            var wait = (i + 1) * 2048 / 48.0 - clock.Elapsed.TotalMilliseconds; // as fast as sound is made
            if (wait > 0) await Task.Delay(TimeSpan.FromMilliseconds(wait), TestContext.Current.CancellationToken);
        }
        await Eventually.TrueAsync(() => recorder.Count >= 40, "blocks");
        var end = MonotonicClock.Shared.Now;
        Assert.All(recorder.Blocks, b => Assert.InRange(b.Timestamp, start - 125, end));
        // One break where the claims change and one where the microphone starts again, not one per message.
        Assert.InRange(recorder.Blocks.Count(b => b.Flags.HasFlag(NoiseTrace.Core.Audio.AudioBlockFlags.Discontinuity)), 0, 4);
    }

    /// <summary>Somebody in the network opens connections and says nothing. The phone gets through after the time limit at the latest.</summary>
    [Fact]
    public async Task Silent_connections_do_not_keep_the_phone_out_for_long()
    {
        await using var sut = await ServerUnderTest.StartAsync(o => o with { HandshakeTimeout = TimeSpan.FromSeconds(1) });
        var strangers = new List<TestPhone>();
        for (var i = 0; i < 12; i++)
        {
            var stranger = sut.NewPhone();
            strangers.Add(stranger);
            try { await stranger.ConnectAsync(); }
            catch (Exception e) when (e is WebSocketException or IOException) { break; } // the limit
        }
        Assert.InRange(strangers.Count, 2, 11);
        await Task.Delay(2500, TestContext.Current.CancellationToken);
        await using var phone = await sut.PairAsync();
        Assert.Equal(0, sut.Server.Status.FailedAttempts);
        foreach (var stranger in strangers) await stranger.DisposeAsync();
    }

    private const string Alphabet = " {}[]\":,\\u0129abetyphlo";

    [Fact]
    public async Task Random_messages_neither_get_in_nor_use_up_memory()
    {
        await using var sut = await ServerUnderTest.StartAsync(o => o with { MaxFailedAttempts = 100000 });
        var random = new Random(4711);
        var before = GC.GetTotalMemory(true);
        for (var round = 0; round < 150; round++)
        {
            await using var stranger = sut.NewPhone();
            stranger.SubProtocol = round % 2 == 0 ? ProbeProtocol.SubProtocol : ProbeProtocol.NativeSubProtocol;
            await stranger.ConnectAsync();
            try
            {
                for (var k = 0; k < 4; k++)
                {
                    var bytes = new byte[random.Next(1, 40000)];
                    random.NextBytes(bytes);
                    if (random.Next(3) > 0) for (var i = 0; i < bytes.Length; i++) bytes[i] = (byte)Alphabet[bytes[i] % Alphabet.Length];
                    await stranger.SendRawAsync(bytes, random.Next(2) == 0 ? WebSocketMessageType.Text : WebSocketMessageType.Binary);
                }
            }
            catch (Exception e) when (e is WebSocketException or IOException or ObjectDisposedException or InvalidOperationException or OperationCanceledException) { }
        }
        Assert.Equal(ProbeState.Listening, sut.Server.Status.State);
        Assert.Null(sut.Server.PendingConfirmation);
        await using var phone = await sut.PairAsync();
        Assert.InRange(GC.GetTotalMemory(true) - before, long.MinValue, 20_000_000);
    }

    /// <summary>The name stands in the question whether this phone may connect: it must not be able to rearrange that sentence.</summary>
    [Fact]
    public void Names_cannot_turn_the_direction_of_the_text_or_be_cut_in_the_middle_of_a_character()
    {
        using var document = JsonDocument.Parse(JsonSerializer.Serialize(new { name = "Pixel\u202E 9\u2066\u200F\r\n", emoji = new string('x', 59) + "\U0001F4F1", broken = "a" }));
        Assert.Equal("Pixel 9", ClientJson.GetPlainText(document.RootElement, "name", 60));
        Assert.Equal(new string('x', 59), ClientJson.GetPlainText(document.RootElement, "emoji", 60));
    }
}
