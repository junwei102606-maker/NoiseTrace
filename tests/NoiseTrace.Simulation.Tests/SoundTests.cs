using NoiseTrace.Core;
using NoiseTrace.Core.Hardware;

namespace NoiseTrace.Simulation.Tests;

/// <summary>Checks the rendered sound against physics computed here, not against the numbers the simulator reports.</summary>
public class SoundTests
{
    private static readonly ScenarioDefinition Silent = new()
    {
        Id = "test",
        Phases = [new ScenarioPhase(60, Workload.Idle)],
        Sources = [],
        RoomDb = -120,
    };

    private static SimulatedRecording Render(ScenarioDefinition scenario, double seconds, SimulationControls? controls = null) =>
        ScenarioRenderer.Render(scenario, new RenderOptions { Seconds = seconds, Controls = controls ?? new() }, TestContext.Current.CancellationToken);

    private static int IndexOf(SimulatedRecording r, SensorRole role)
    {
        for (var i = 0; i < r.Sensors.Count; i++)
            if (r.Sensors[i].Role == role) return i;
        throw new InvalidOperationException($"No sensor with role {role}.");
    }

    [Fact]
    public void Coil_whine_is_proportional_to_gpu_power()
    {
        // Steady load without frames: no gating, so the level of the tone depends on power only.
        var r = Render(Silent with
        {
            Phases =
            [
                new(4, Workload.Idle),
                new(4, Workload.FullLoad) { IntensityStart = 0.4, IntensityEnd = 0.4 },
                new(4, Workload.FullLoad),
            ],
            Sources = [new CoilWhineSpec("w") { LevelDb = -30 }],
        }, 12);
        var power = IndexOf(r, SensorRole.GpuPower);
        double[] watts = [r.Telemetry[4].Values[power], r.Telemetry[8].Values[power], r.Telemetry[12].Values[power]];
        Assert.InRange(watts[0], 10, 20);
        Assert.InRange(watts[2], 240, 290);

        // The last second of each phase: the sensor averages exactly that second.
        for (var i = 0; i < 3; i++)
        {
            var measured = Measure.LineDb(Measure.Slice(r, 4 * i + 3, 4 * i + 4), r.SampleRate, 8200);
            Assert.Equal(-30 + 20 * Math.Log10(watts[i] / 285), measured, 0.5);
        }
    }

    [Fact]
    public void Coil_whine_follows_load_without_delay_while_the_fan_lags()
    {
        var r = Render(ScenarioCatalog.Get("gpu-coil-whine"), 26);
        // The game starts at 6 s.
        var before = Measure.LineDb(Measure.Slice(r, 5.5, 6.0), r.SampleRate, 8200);
        var after = Measure.LineDb(Measure.Slice(r, 6.2, 6.7), r.SampleRate, 8200);
        Assert.True(after - before > 15, $"{before:0.0} -> {after:0.0}");
        var fan = IndexOf(r, SensorRole.GpuFanRpm);
        Assert.Equal(0, r.Telemetry[7].Values[fan]);
        Assert.True(r.Telemetry[20].Values[fan] > 900);
    }

    [Fact]
    public void Coil_whine_is_gated_at_the_frame_rate()
    {
        var r = Render(Silent with { Phases = [new(20, Workload.Game) { FrameCap = true }], Sources = [new CoilWhineSpec("w") { LevelDb = -20 }] }, 8);
        var fps = r.Telemetry[8].Values[IndexOf(r, SensorRole.FrameRate)];
        Assert.Equal(60, fps);
        // Spectrum of the squared signal: the envelope of the whine.
        var part = Measure.Slice(r, 4, 8);
        var envelope = new float[part.Length];
        for (var i = 0; i < part.Length; i++) envelope[i] = part[i] * part[i] * 100;
        var line = Measure.LineDb(envelope, r.SampleRate, 60);
        var beside = Measure.LineDb(envelope, r.SampleRate, 73);
        Assert.True(line - beside > 20, $"{line:0.0} dB at 60 Hz, {beside:0.0} dB beside it");
        Assert.Equal(60, r.Truth.Source("w").RepetitionHz[^1]);
    }

    [Theory]
    [InlineData(40, 9)]
    [InlineData(70, 9)]
    [InlineData(100, 7)]
    public void Blade_pass_tone_is_blades_times_rpm_over_60(double duty, int blades)
    {
        var r = Render(Silent with
        {
            Phases = [new(60, Workload.Idle) { CaseFanStart = duty }],
            Sources = [new FanSpec("f", FanPosition.Case) { Blades = blades, BladeToneDb = -20, BroadbandDb = -50, ShaftToneDb = -40 }],
        }, 14);
        var rpm = Enumerable.Range(11, 4).Average(i => r.Telemetry[i].Values[IndexOf(r, SensorRole.CaseFanRpm)]);
        Assert.Equal(18 * duty, rpm, 18 * duty * 0.02);
        var measured = Measure.PeakHz(Measure.Slice(r, 10, 14), r.SampleRate, 50, 400);
        Assert.Equal(blades * rpm / 60, measured, 0.012 * measured);
    }

    [Fact]
    public void Fan_noise_grows_with_50_log_of_speed()
    {
        double Level(double duty, double blade, double air)
        {
            var r = Render(Silent with
            {
                Phases = [new(60, Workload.Idle) { CaseFanStart = duty }],
                Sources = [new FanSpec("f", FanPosition.Case) { BladeToneDb = blade, BroadbandDb = air, ShaftToneDb = -150 }],
            }, 10);
            return Measure.RmsDb(Measure.Slice(r, 2, 10));
        }

        // 50 log10(2) = 15.05 dB for twice the speed, for the air noise and for the tones alike.
        Assert.Equal(50 * Math.Log10(2), Level(100, -150, -10) - Level(50, -150, -10), 0.6);
        Assert.Equal(50 * Math.Log10(2), Level(100, -10, -150) - Level(50, -10, -150), 0.6);
        Assert.Equal(-10, Level(100, -150, -10), 0.6);
    }

    [Fact]
    public void Resonance_peaks_where_the_blade_tone_meets_it()
    {
        var r = Render(ScenarioCatalog.Get("fan-resonance"), 57);
        var rpm = IndexOf(r, SensorRole.CaseFanRpm);
        var levels = Enumerable.Range(8, 46).Select(t => (Rpm: r.Telemetry[t + 1].Values[rpm], Db: Measure.RmsDb(Measure.Slice(r, t, t + 1)))).ToList();
        var peak = levels.MaxBy(l => l.Db);
        Assert.InRange(peak.Rpm, 1220, 1320); // 190 Hz * 60 / 9 = 1267
        var above = levels.Where(l => l.Rpm is > 1400 and < 1480).Average(l => l.Db);
        Assert.True(peak.Db - above > 6, $"peak {peak.Db:0.0}, above the resonance {above:0.0}");
    }

    [Fact]
    public void Rubbing_fan_ticks_once_per_revolution()
    {
        var r = Render(Silent with
        {
            Phases = [new(60, Workload.Idle) { CaseFanStart = 60 }],
            Sources = [new FanSpec("f", FanPosition.Case) { BladeToneDb = -150, BroadbandDb = -150, ShaftToneDb = -150, TickDb = -10 }],
        }, 12);
        var rpm = Enumerable.Range(5, 8).Average(i => r.Telemetry[i].Values[IndexOf(r, SensorRole.CaseFanRpm)]);
        var ticks = CountBursts(Measure.Slice(r, 4, 12), r.SampleRate, 0.02f);
        Assert.Equal(8 * rpm / 60, ticks, 0.02 * 8 * rpm / 60 + 1);
        Assert.Equal(ticks, r.Truth.Source("f").EventTimes.Count(t => t is >= 4 and < 12), 1.0);
    }

    [Fact]
    public void Charger_buzz_is_a_carrier_modulated_at_twice_the_mains_frequency()
    {
        var spec = new ChargerBuzzSpec("c") { MainsHz = 60, FrequencyHz = 5000, LevelDb = -20, ModulationDepth = 0.5, HumDb = -40 };
        var r = Render(Silent with { Device = VirtualDevice.Laptop, Sources = [spec] }, 4);
        var part = Measure.Slice(r, 1, 4);
        Assert.Equal(-20, Measure.LineDb(part, r.SampleRate, 5000), 0.1);
        // Side lines at half the modulation depth: 20 log10(0.5 / 2) = -12.04 dB.
        Assert.Equal(-32.04, Measure.LineDb(part, r.SampleRate, 4880), 0.1);
        Assert.Equal(-32.04, Measure.LineDb(part, r.SampleRate, 5120), 0.1);
        Assert.Equal(-40, Measure.LineDb(part, r.SampleRate, 120), 0.2);
        Assert.True(Measure.LineDb(part, r.SampleRate, 100) < -80);
    }

    [Fact]
    public void Buzz_and_charger_event_agree_within_one_block()
    {
        var r = Render(ScenarioCatalog.Get("laptop-charger-buzz"), 50);
        Assert.Equal([PowerEventKind.AcDisconnected, PowerEventKind.AcConnected, PowerEventKind.AcDisconnected], r.PowerEvents.Select(e => e.Kind));
        Assert.Equal([15.0, 30.0, 45.0], r.PowerEvents.Select(e => Math.Round(e.Time, 6)));
        foreach (var e in r.PowerEvents)
        {
            // 5 ms windows hold a whole number of carrier periods (6800 Hz); the modulation averages out over 10 ms.
            double Level(double from) => Measure.LineDb(Measure.Slice(r, from, from + 0.01), r.SampleRate, 6800);
            var (silent, loud) = e.Kind == PowerEventKind.AcConnected ? (e.Time - 0.02, e.Time) : (e.Time, e.Time - 0.02);
            Assert.True(Level(loud) - Level(silent) > 15, $"{e.Kind} at {e.Time}: {Level(silent):0.0} / {Level(loud):0.0}");
        }

        var ac = IndexOf(r, SensorRole.AcOnline);
        Assert.Equal(1, r.Telemetry[14].Values[ac]);
        Assert.Equal(0, r.Telemetry[16].Values[ac]);
        Assert.Equal(1, r.Telemetry[31].Values[ac]);
    }

    [Fact]
    public void Pump_disk_and_hum_tones_are_where_they_belong()
    {
        var r = Render(ScenarioCatalog.Get("idle-hum") with { RoomDb = -100 }, 10);
        var part = Measure.Slice(r, 2, 10);
        var pump = r.Telemetry[6].Values[IndexOf(r, SensorRole.PumpRpm)];
        Assert.Equal(pump / 60 * 6, Measure.PeakHz(part, r.SampleRate, 255, 285), 2.0);
        Assert.Equal(120, Measure.PeakHz(part, r.SampleRate, 115, 125), 0.05);       // 7200 RPM
        Assert.Equal(-60, Measure.LineDb(part, r.SampleRate, 120), 0.3);
        Assert.Equal(100, Measure.PeakHz(part, r.SampleRate, 95, 105), 0.05);        // 2 x 50 Hz
    }

    [Fact]
    public void Decoy_tone_ignores_the_hardware()
    {
        var r = Render(ScenarioCatalog.Get("unrelated-tone"), 40);
        for (var t = 1; t < 39; t += 6) Assert.Equal(-50, Measure.LineDb(Measure.Slice(r, t, t + 1), r.SampleRate, 2400), 0.3);
        var power = r.Telemetry.Select(t => t.Values[IndexOf(r, SensorRole.GpuPower)]).ToList();
        Assert.True(power.Max() > 10 * power.Min());
        Assert.DoesNotContain(r.Truth.Links, l => l.SourceId == "other-device");
    }

    [Fact]
    public void Room_noise_is_pink_and_has_the_stated_level()
    {
        var r = Render(Silent with { RoomDb = -30 }, 20);
        double[] octaves = [.. new[] { 125, 250, 500, 1000, 2000, 4000, 8000 }.Select(f => Measure.BandDb(Measure.Slice(r, 0, 6), r.SampleRate, f / Math.Sqrt(2), f * Math.Sqrt(2)))];
        Assert.True(octaves.Max() - octaves.Min() < 1.8, string.Join(" ", octaves.Select(o => o.ToString("0.0"))));
        Assert.InRange(Measure.RmsDb(r.Audio), -32, -29.8); // a little below -30: the microphone cuts the lowest octaves
    }

    [Fact]
    public void Ground_truth_matches_what_can_be_measured()
    {
        // The expected total level of each scenario (sources, room, self-noise) against the rendered audio.
        foreach (var scenario in ScenarioCatalog.All.Where(s => !s.Sources.Any(x => x is ExternalEventsSpec or HardDiskSpec)))
        {
            var r = Render(scenario, 20);
            for (var second = 1; second < 20; second += 3)
            {
                double power = Math.Pow(10, scenario.RoomDb / 10) * 0.78 + Math.Pow(10, -8.4);
                foreach (var source in r.Truth.Sources)
                {
                    double mean = 0;
                    for (var i = 0; i < 10; i++) mean += Math.Pow(10, source.LevelDb[second * 10 + i] / 10) / 10;
                    power += mean;
                }

                Assert.Equal(10 * Math.Log10(power), Measure.RmsDb(Measure.Slice(r, second, second + 1)), 1.3);
            }
        }
    }

    [Fact]
    public void Level_falls_with_the_distance_to_the_probe()
    {
        var source = new PumpSpec("p") { X = 0.2, Y = 0.3 };
        var gains = new[] { 0.0, 0.1, 0.2, 0.4, 0.6, 0.8 }.Select(d => SoundModel.ProbeGain(source, new ProbePosition(0.2 + d, 0.3))).ToArray();
        for (var i = 1; i < gains.Length; i++) Assert.True(gains[i] < gains[i - 1]);
        Assert.Equal(1, SoundModel.ProbeGain(source, null));
        // Far away from the softened centre the level falls by almost 6 dB per doubling of the distance.
        Assert.Equal(6, 20 * Math.Log10(gains[3] / gains[5]), 0.7);
        Assert.Equal(1, SoundModel.ProbeGain(source with { IsExternal = true }, new ProbePosition(1, 1)));

        // The same in rendered audio: the GPU whine is strongest with the probe on the graphics card.
        var scenario = Silent with { Phases = [new(60, Workload.FullLoad)], Sources = [new CoilWhineSpec("w") { X = 0.5, Y = 0.6 }] };
        double Heard(double x, double y) => Measure.LineDb(Measure.Slice(Render(scenario, 3, new SimulationControls { Probe = new(x, y) }), 1, 3), 48000, 8200);
        var (near, middle, far) = (Heard(0.5, 0.6), Heard(0.5, 0.2), Heard(0, 0));
        Assert.True(near > middle + 6 && middle > far, $"{near:0.0} {middle:0.0} {far:0.0}");
    }

    [Fact]
    public void Microphone_effects_are_recognisable()
    {
        var hum = Silent with { RoomDb = -64, Sources = [new PumpSpec("p") { VaneToneDb = -40 }] };
        var clean = Render(hum, 10);
        var suppressed = Render(hum, 10, new() { Processing = MicrophoneProcessing.NoiseSuppression });
        var levelled = Render(hum, 10, new() { Processing = MicrophoneProcessing.AutomaticGain });
        // Noise suppression removes a steady sound within seconds.
        Assert.True(Measure.RmsDb(Measure.Slice(suppressed, 0, 0.3)) > Measure.RmsDb(Measure.Slice(clean, 0, 0.3)) - 3);
        Assert.True(Measure.RmsDb(Measure.Slice(suppressed, 6, 9)) < Measure.RmsDb(Measure.Slice(clean, 6, 9)) - 20);
        // Gain control lifts it towards the target.
        Assert.True(Measure.RmsDb(Measure.Slice(levelled, 6, 9)) > Measure.RmsDb(Measure.Slice(clean, 6, 9)) + 4);

        var clipped = Render(hum, 2, new() { MicrophoneGainDb = 60 });
        Assert.Equal(1f, clipped.Audio.Max());
        Assert.True(clipped.Audio.Count(v => Math.Abs(v) >= 1) > clipped.Audio.Length / 10);
        Assert.True(clean.Audio.Max(Math.Abs) < 0.1f);
    }

    [Fact]
    public void External_events_happen_at_the_recorded_times()
    {
        var r = Render(ScenarioCatalog.Get("external-noise"), 60);
        var events = r.Truth.Source("room-events").EventTimes;
        Assert.InRange(events.Length, 4, 20);
        Assert.DoesNotContain(r.Truth.Links, l => l.SourceId == "room-events");
        var quiet = Measure.RmsDb(Measure.Slice(r, 0.5, 1.5));
        var loud = events.Count(t => t < 58 && Enumerable.Range(0, 20).Max(i => Measure.RmsDb(Measure.Slice(r, t + i * 0.1, t + i * 0.1 + 0.05))) > quiet + 6);
        Assert.True(loud >= events.Count(t => t < 58) - 1);
    }

    [Fact]
    public void Truth_of_gated_tones_matches_the_spectrum()
    {
        // With a cap the card pauses in every frame, without one hardly at all: two very different duty cycles.
        foreach (var cap in new[] { true, false })
        {
            var r = Render(Silent with { Phases = [new(20, Workload.Game) { FrameCap = cap }], Sources = [new CoilWhineSpec("w") { LevelDb = -20, NoiseDb = -60 }] }, 10);
            var tone = r.Truth.Source("w").Tone("resonance");
            Assert.Equal(8200, tone.FrequencyHz[50]);
            for (var i = 20; i < 95; i += 5)
            {
                // Skip moments at which the scene changes within the measured 0.1 s.
                if (Math.Abs(tone.LevelDb[i] - tone.LevelDb[i - 1]) > 0.3) continue;
                var measured = Measure.LineDb(Measure.Slice(r, i * 0.1, i * 0.1 + 0.1), r.SampleRate, 8200);
                Assert.Equal(tone.LevelDb[i], measured, 1.0);
            }
        }
    }

    [Fact]
    public void Links_name_only_sensors_that_exist()
    {
        var desktop = Render(ScenarioCatalog.Get("gpu-coil-whine"), 0.1).Truth.Links;
        Assert.Contains(new TrueLink("gpu-coils", SensorRole.GpuPower, TrueLinkKind.Level), desktop);
        Assert.Contains(new TrueLink("gpu-coils", SensorRole.FrameRate, TrueLinkKind.Repetition), desktop);
        Assert.Contains(new TrueLink("gpu-fan", SensorRole.GpuFanRpm, TrueLinkKind.Frequency), desktop);
        Assert.Contains(new TrueLink("cpu-fan", SensorRole.CpuFanRpm, TrueLinkKind.Repetition), Render(ScenarioCatalog.Get("periodic-tick"), 0.1).Truth.Links);
        // The laptop does not report its fan speed, so the fan is audible without a matching sensor.
        Assert.Equal([new TrueLink("charger", SensorRole.AcOnline, TrueLinkKind.Level)], Render(ScenarioCatalog.Get("laptop-charger-buzz"), 0.1).Truth.Links);
    }

    /// <summary>Counts excursions above a threshold that are separated by at least 10 ms.</summary>
    private static int CountBursts(ReadOnlySpan<float> x, int sampleRate, float threshold)
    {
        var count = 0;
        var last = -sampleRate;
        for (var i = 0; i < x.Length; i++)
        {
            if (Math.Abs(x[i]) < threshold) continue;
            if (i - last > sampleRate / 100) count++;
            last = i;
        }

        return count;
    }
}
