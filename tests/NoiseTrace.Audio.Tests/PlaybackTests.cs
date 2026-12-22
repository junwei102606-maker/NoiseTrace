using System.Runtime.InteropServices;
using NoiseTrace.Audio.Wasapi;

namespace NoiseTrace.Audio.Tests;

/// <summary>The output meter of Windows as a reading: how loud the PC itself is playing.</summary>
public class PlaybackTests
{
    private sealed class Meter(Func<float> peak) : IPlaybackMeter
    {
        public bool Disposed;
        public float Peak() => peak();
        public void Dispose() => Disposed = true;
    }

    private static async Task<float> NextAsync(PlaybackTelemetryProvider provider, Func<float, bool> until)
    {
        var values = new float[1];
        for (var i = 0; i < 60; i++)
        {
            await Task.Delay(50, TestContext.Current.CancellationToken);
            provider.Poll(values);
            if (until(values[0])) return values[0];
        }
        return values[0];
    }

    [Fact]
    public async Task A_short_sound_between_two_polls_is_not_missed()
    {
        var reads = 0;
        using var provider = new PlaybackTelemetryProvider(() => new Meter(() => Interlocked.Increment(ref reads) == 2 ? 0.4f : 0));
        Assert.True(provider.Initialize().Available);
        await Task.Delay(500, TestContext.Current.CancellationToken); // the sound comes and goes long before anybody asks
        var values = new float[1];
        provider.Poll(values);
        Assert.Equal(40, values[0], 0.01);
        Assert.Equal(0, await NextAsync(provider, v => v == 0));
    }

    [Fact]
    public async Task Without_an_output_the_level_is_unknown_not_silent()
    {
        using var none = new PlaybackTelemetryProvider(() => null);
        none.Initialize();
        Assert.True(float.IsNaN(await NextAsync(none, float.IsNaN)));

        using var broken = new PlaybackTelemetryProvider(() => new Meter(() => throw new COMException("gone", unchecked((int)0x88890004))));
        broken.Initialize();
        Assert.True(float.IsNaN(await NextAsync(broken, float.IsNaN)));
    }

    [Fact]
    public async Task The_meter_is_closed_with_the_provider()
    {
        Meter? meter = null;
        var provider = new PlaybackTelemetryProvider(() => meter = new Meter(() => 0.1f));
        provider.Initialize();
        await NextAsync(provider, v => v > 0);
        provider.Dispose();
        Assert.True(meter!.Disposed);
        provider.Dispose();
    }

    /// <summary>Reads the meter only; nothing is played.</summary>
    [Fact, Trait("Category", "Hardware")]
    public async Task The_real_output_can_be_read()
    {
        using var provider = new PlaybackTelemetryProvider();
        Assert.True(provider.Initialize().Available);
        var value = await NextAsync(provider, float.IsFinite);
        Assert.True(float.IsNaN(value) || value is >= 0 and <= 100);
    }
}