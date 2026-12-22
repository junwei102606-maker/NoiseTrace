using System.Diagnostics;
using System.Text.Json;
using NoiseTrace.Core;
using NoiseTrace.Core.Localization;
using NoiseTrace.Core.Signal;

namespace NoiseTrace.Core.Tests;

public class ClockTests
{
    [Fact]
    public void Monotonic_clock_never_goes_backwards()
    {
        var clock = new MonotonicClock();
        var last = clock.Now;
        for (var i = 0; i < 10_000; i++)
        {
            var now = clock.Now;
            Assert.True(now >= last);
            last = now;
        }
    }

    [Fact]
    public void Qpc_and_stopwatch_conversions_share_one_time_base()
    {
        var clock = new MonotonicClock();
        var ticks = Stopwatch.GetTimestamp();
        var hundredNs = (long)(ticks * (1e7 / Stopwatch.Frequency));
        // One 100 ns unit of rounding, plus double rounding on a large tick count.
        Assert.Equal(clock.FromStopwatchTicks(ticks), clock.FromQpcHundredNanoseconds(hundredNs), 5e-6);
    }

    [Fact]
    public void Manual_clock_keeps_wall_clock_in_step()
    {
        var clock = new ManualClock(10);
        var utc = clock.UtcNow;
        clock.Advance(1.5);
        clock.Set(20);
        Assert.Equal(20, clock.Now, 12);
        Assert.Equal(10, (clock.UtcNow - utc).TotalSeconds, 6);
    }
}

public class DbTests
{
    [Theory]
    [InlineData(1.0, 0)]
    [InlineData(0.5, -6.0206)]
    [InlineData(0.1, -20)]
    public void Amplitude_round_trips(double amplitude, double db)
    {
        Assert.Equal(db, Db.FromAmplitude(amplitude), 1e-3);
        Assert.Equal(amplitude, Db.ToAmplitude(db), 1e-4);
    }

    [Fact]
    public void Silence_is_clamped_to_the_floor()
    {
        Assert.Equal(Db.Floor, Db.FromAmplitude(0));
        Assert.Equal(Db.Floor, Db.FromPower(0));
    }
}

public class AnalysisConfigTests
{
    [Theory]
    [InlineData(44100, 16384)]
    [InlineData(48000, 16384)]
    [InlineData(96000, 32768)]
    [InlineData(192000, 65536)]
    public void Window_covers_about_a_third_of_a_second(int rate, int fft)
    {
        var config = AnalysisConfig.ForSampleRate(rate);
        Assert.Equal(fft, config.FftSize);
        Assert.Equal(fft / 4, config.HopSize);
        Assert.InRange(config.FftSize / (double)rate, 0.3, 0.6);
    }

    [Theory]
    [InlineData(44100)]
    [InlineData(48000)]
    [InlineData(96000)]
    public void Third_octave_bands_are_contiguous_and_below_nyquist(int rate)
    {
        var bands = AnalysisConfig.ForSampleRate(rate).Bands;
        Assert.InRange(bands[0].CenterHz, 24.5, 25.5);
        for (var i = 1; i < bands.Count; i++)
            Assert.Equal(bands[i - 1].HighHz, bands[i].LowHz, bands[i].LowHz * 1e-9);
        Assert.All(bands, b => Assert.True(b.LowHz < b.HighHz && b.HighHz <= rate / 2.0));
    }

    [Fact]
    public void Spectrogram_mapping_round_trips()
    {
        var s = new SpectrogramSeries { Bins = 256, MinHz = 20, MaxHz = 24000, FloorDb = -130, CeilingDb = -10 };
        for (var row = 0; row < 256; row++) Assert.Equal(row, s.HzToRow(s.RowToHz(row)), 1e-9);
        var step = 120f / 255f;
        for (var db = -130f; db <= -10f; db += 0.7f) Assert.Equal(db, s.ByteToDb(s.DbToByte(db)), step / 2 + 1e-3f);
        Assert.Equal(0, s.DbToByte(-200));
        Assert.Equal(255, s.DbToByte(0));
    }
}

public class LocalizationTests
{
    private static JsonLocalizer Create()
    {
        var l = new JsonLocalizer();
        l.RegisterTable("en", new Dictionary<string, string>
        {
            ["a"] = "Level {0:0.0} dB", ["only.en"] = "English", ["src"] = "graphics card", ["near"] = "near the {0}", ["bad"] = "x {5}",
        });
        l.RegisterTable("zh-CN", new Dictionary<string, string> { ["a"] = "电平 {0:0.0} dB", ["src"] = "显卡", ["near"] = "靠近{0}" });
        return l;
    }

    [Fact]
    public void Falls_back_to_english_then_to_the_key()
    {
        var l = Create();
        l.SetLanguage("zh-CN");
        Assert.Equal("English", l.Get("only.en"));
        Assert.Equal("missing.key", l.Get("missing.key"));
    }

    [Fact]
    public void Nested_keys_and_literals_resolve()
    {
        var l = Create();
        var text = new LocalizedText("near", new LocalizedText("src"));
        Assert.Equal("near the graphics card", l.Resolve(text));
        l.SetLanguage("zh-CN");
        Assert.Equal("靠近显卡", l.Resolve(text));
        Assert.Equal("my label", l.Resolve(LocalizedText.Literal("my label")));
    }

    [Fact]
    public void Nested_texts_keep_their_own_arguments()
    {
        var l = Create();
        l.RegisterTable("en", new Dictionary<string, string> { ["tone"] = "Tone at {0}", ["wrap"] = "{0}: follows {1}", ["outer"] = "<{0}>" });
        var tone = new LocalizedText("tone", "8.2 kHz");
        var wrapped = new LocalizedText("wrap", tone, new LocalizedText("src"));
        Assert.Equal("Tone at 8.2 kHz: follows graphics card", l.Resolve(wrapped));
        Assert.Equal("<Tone at 8.2 kHz: follows graphics card>", l.Resolve(new LocalizedText("outer", wrapped)));
        var copy = JsonSerializer.Deserialize<LocalizedText>(JsonSerializer.Serialize(wrapped))!;
        Assert.Equal("Tone at 8.2 kHz: follows graphics card", l.Resolve(copy));
        Assert.Null(LocalizedText.ParseArgument("plain"));
        Assert.Equal("<@home>", l.Resolve(new LocalizedText("outer", "@home")));
        Assert.Equal("<@home>", l.Resolve(new LocalizedText("outer", LocalizedText.Literal("@home"))));
    }

    [Fact]
    public void Malformed_templates_do_not_throw() => Assert.Equal("x {5}", Create().Format("bad", 1));

    [Fact]
    public void Language_change_is_raised_once_per_real_change()
    {
        var l = Create();
        var count = 0;
        l.LanguageChanged += () => count++;
        l.SetLanguage("zh-CN");
        l.SetLanguage("zh-CN");
        Assert.Equal(1, count);
    }

    [Fact]
    public void Localized_text_survives_json()
    {
        var original = new LocalizedText("near", new LocalizedText("src"), 12.5);
        var copy = JsonSerializer.Deserialize<LocalizedText>(JsonSerializer.Serialize(original))!;
        Assert.Equal(original.Key, copy.Key);
        Assert.Equal(original.Args, copy.Args);
    }
}
