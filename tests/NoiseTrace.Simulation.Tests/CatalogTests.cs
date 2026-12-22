using NoiseTrace.Core;
using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Localization;
using NoiseTrace.Hardware;

namespace NoiseTrace.Simulation.Tests;

public class CatalogTests
{
    public static TheoryData<string> Ids => [.. ScenarioCatalog.All.Select(s => s.Id)];

    [Fact]
    public void Contains_the_documented_scenarios()
    {
        string[] expected =
        [
            "gpu-coil-whine", "laptop-charger-buzz", "fan-resonance", "idle-hum", "periodic-tick",
            "quiet-baseline", "confounded-load", "unrelated-tone", "external-noise",
        ];
        Assert.Equal(expected, ScenarioCatalog.All.Select(s => s.Id));
        Assert.Equal("gpu-coil-whine", ScenarioCatalog.DefaultId);
        foreach (var scenario in ScenarioCatalog.All) scenario.Validate();
        Assert.Null(ScenarioCatalog.Find("removed-scenario"));
        Assert.Throws<KeyNotFoundException>(() => ScenarioCatalog.Get("removed-scenario"));
    }

    [Fact]
    public void Every_text_exists_in_both_languages()
    {
        var localizer = new JsonLocalizer().RegisterAssembly(typeof(ScenarioCatalog).Assembly);
        Assert.Equal(localizer.Keys("en").Order(), localizer.Keys("zh-CN").Order());
        var used = ScenarioCatalog.All.SelectMany(s => new[] { s.Name, s.Description })
            .Concat(Enum.GetValues<Workload>().Select(SimulationText.Workload))
            .Concat(Enum.GetValues<MicrophoneProcessing>().Select(SimulationText.Processing))
            .Concat(Enum.GetValues<VirtualDevice>().Select(SimulationText.Device));
        foreach (var text in used)
        {
            Assert.True(localizer.HasKey(text.Key, "en"), text.Key);
            Assert.True(localizer.HasKey(text.Key, "zh-CN"), text.Key);
        }
    }

    [Fact]
    public void Device_names_follow_the_language_of_the_application()
    {
        var localizer = new JsonLocalizer("zh-CN").RegisterAssembly(typeof(ScenarioCatalog).Assembly);
        var pc = new SimulatedPc(localizer: localizer);
        Assert.Equal("演示麦克风（模拟）", pc.CreateAudioSource().Device.Name);
        Assert.Equal("模拟显卡", pc.CreateHardwareMonitor().Sensors.First(s => s.Role == SensorRole.GpuPower).HardwareName);
        Assert.Equal("Demo microphone (simulated)", new SimulatedPc().CreateAudioSource().Device.Name);
    }

    [Theory]
    [MemberData(nameof(Ids))]
    public void Renders_clean_audio_and_complete_telemetry(string id)
    {
        var r = ScenarioRenderer.Render(id, new RenderOptions { Seconds = 40, SampleRate = 48000 }, TestContext.Current.CancellationToken);

        Assert.Equal(40 * 48000, r.Audio.Length);
        Assert.DoesNotContain(r.Audio, v => !float.IsFinite(v));
        Assert.InRange(r.Audio.Max(Math.Abs), 0.0003f, 0.5f);

        Assert.Equal(41, r.Telemetry.Count);
        Assert.All(r.Telemetry, t => Assert.Equal(r.Sensors.Count, t.Values.Length));
        for (var s = 0; s < r.Sensors.Count; s++)
        {
            // Only the frame rate may be missing: outside a game there is none.
            if (r.Sensors[s].Role == SensorRole.FrameRate) continue;
            Assert.All(r.Telemetry, t => Assert.True(float.IsFinite(t.Values[s]), r.Sensors[s].Id));
        }

        Assert.Equal(40, r.Phases[^1].End, 6);
        for (var i = 1; i < r.Phases.Count; i++) Assert.Equal(r.Phases[i - 1].End, r.Phases[i].Start, 6);
    }

    [Theory]
    [MemberData(nameof(Ids))]
    public async Task Everything_is_marked_as_simulated(string id)
    {
        var r = ScenarioRenderer.Render(id, new RenderOptions { Seconds = 1 }, TestContext.Current.CancellationToken);
        Assert.Equal(DataOrigin.Simulated, r.Origin);
        Assert.All(r.Sensors, s => Assert.Equal(DataOrigin.Simulated, s.Origin));
        Assert.Equal(r.Sensors.Count, r.Sensors.Select(s => s.Id).Distinct().Count());

        var pc = new SimulatedPc(id);
        await using var monitor = pc.CreateHardwareMonitor();
        Assert.Equal(DataOrigin.Simulated, monitor.Origin);
        Assert.All(monitor.Sensors, s => Assert.Equal(DataOrigin.Simulated, s.Origin));
        await using var source = pc.CreateAudioSource();
        Assert.Equal(DataOrigin.Simulated, source.Device.Origin);
        Assert.Equal(AudioSourceKind.Simulator, source.Device.Kind);
    }

    [Theory]
    [MemberData(nameof(Ids))]
    public void Same_seed_gives_identical_output(string id)
    {
        var options = new RenderOptions { Seconds = 12, Seed = 7 };
        var a = ScenarioRenderer.Render(id, options, TestContext.Current.CancellationToken);
        var b = ScenarioRenderer.Render(id, options, TestContext.Current.CancellationToken);
        Assert.True(a.Audio.AsSpan().SequenceEqual(b.Audio));
        for (var i = 0; i < a.Telemetry.Count; i++) Assert.Equal(a.Telemetry[i].Values, b.Telemetry[i].Values);
        Assert.Equal(a.PowerEvents, b.PowerEvents);

        var other = ScenarioRenderer.Render(id, options with { Seed = 8 }, TestContext.Current.CancellationToken);
        Assert.False(a.Audio.AsSpan().SequenceEqual(other.Audio));
    }

    [Theory]
    [InlineData(8000)]
    [InlineData(16000)]
    [InlineData(44100)]
    [InlineData(96000)]
    public void Other_sample_rates_work(int sampleRate)
    {
        foreach (var scenario in ScenarioCatalog.All)
        {
            var r = ScenarioRenderer.Render(scenario, new RenderOptions { Seconds = 2, SampleRate = sampleRate }, TestContext.Current.CancellationToken);
            Assert.Equal(2 * sampleRate, r.Audio.Length);
            Assert.DoesNotContain(r.Audio, v => !float.IsFinite(v));
        }
    }

    [Fact]
    public void Invalid_requests_are_refused()
    {
        var token = TestContext.Current.CancellationToken;
        Assert.Throws<ArgumentOutOfRangeException>(() => ScenarioRenderer.Render("idle-hum", new RenderOptions { SampleRate = 22050 }, token));
        Assert.Throws<ArgumentOutOfRangeException>(() => ScenarioRenderer.Render("idle-hum", new RenderOptions { Seconds = 0 }, token));
        Assert.Throws<ArgumentOutOfRangeException>(() => new SimulatedPc().CreateAudioSource(4000));
        var twice = ScenarioCatalog.Get("idle-hum");
        Assert.Throws<ArgumentException>(() => ScenarioRenderer.Render(twice with { Sources = [twice.Sources[0], twice.Sources[0]] }, null, token));
    }

    [Fact]
    public void Scenarios_of_one_kind_of_pc_share_their_sensor_list()
    {
        foreach (var group in ScenarioCatalog.All.GroupBy(s => s.Device))
        {
            var lists = group.Select(s => new SimulatedPc(s.Id).CreateHardwareMonitor().Sensors).ToList();
            Assert.All(lists, l => Assert.Equal(lists[0], l));
        }
    }

    [Fact]
    public void Sensor_names_resolve_to_text()
    {
        var localizer = new JsonLocalizer("zh-CN").RegisterAssembly(typeof(HardwareText).Assembly);
        var power = new SimulatedPc().CreateHardwareMonitor().Sensors.First(s => s.Role == SensorRole.GpuPower);
        Assert.Equal("功耗", localizer.Resolve(HardwareText.SensorName(power)));
    }
}
