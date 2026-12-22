using System.Collections.Concurrent;
using System.Diagnostics;
using NoiseTrace.Audio;
using NoiseTrace.Core;
using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Hardware;

namespace NoiseTrace.Simulation.Tests;

/// <summary>The pair used by Demo Mode, running in real time.</summary>
public class LiveTests(ITestOutputHelper output)
{
    private sealed record Block(double Timestamp, double Arrival, long Index, AudioBlockFlags Flags, float[] Samples);

    private static readonly CancellationToken Token = TestContext.Current.CancellationToken;

    private static ConcurrentQueue<Block> Collect(IAudioSource source, IClock? clock = null)
    {
        var blocks = new ConcurrentQueue<Block>();
        source.BlockAvailable += (in AudioBlock b) =>
            blocks.Enqueue(new Block(b.Timestamp, (clock ?? MonotonicClock.Shared).Now, b.SampleIndex, b.Flags, b.Samples.ToArray()));
        return blocks;
    }

    private static float Value(SimulatedHardwareMonitor monitor, TelemetrySample sample, SensorRole role)
    {
        for (var i = 0; i < monitor.Sensors.Count; i++)
            if (monitor.Sensors[i].Role == role) return sample.Values[i];
        throw new InvalidOperationException($"No sensor with role {role}.");
    }

    private static async Task Until(Func<bool> condition, double seconds = 10)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(watch.Elapsed.TotalSeconds < seconds, "The expected state was not reached in time.");
            await Task.Delay(5, Token);
        }
    }

    [Fact]
    public async Task Audio_is_paced_in_real_time_with_exact_timestamps()
    {
        var pc = new SimulatedPc();
        await using var source = pc.CreateAudioSource();
        var blocks = Collect(source);
        await source.StartAsync(Token);
        Assert.Equal(AudioSourceState.Running, source.Status.State);
        Assert.Equal(48000, source.SampleRate);
        await Task.Delay(2000, Token);
        await source.StopAsync();
        Assert.Equal(AudioSourceState.Stopped, source.Status.State);
        var count = blocks.Count;
        await Task.Delay(50, Token);
        Assert.Equal(count, blocks.Count);

        var list = blocks.ToArray();
        Assert.InRange(list.Length, 150, 210);
        for (var i = 0; i < list.Length; i++)
        {
            Assert.Equal(480, list[i].Samples.Length);
            Assert.Equal(480L * i, list[i].Index);
            // Never before the last sample has happened.
            Assert.True(list[i].Arrival >= list[i].Timestamp + 0.01 - 1e-6);
            Assert.False(list[i].Flags.HasFlag(AudioBlockFlags.TimestampEstimated));
            if (i > 0 && !list[i].Flags.HasFlag(AudioBlockFlags.Discontinuity)) Assert.Equal(0.01, list[i].Timestamp - list[i - 1].Timestamp, 7);
        }

        var lateness = list.Select(b => b.Arrival - b.Timestamp - 0.01).Order().ToArray();
        output.WriteLine($"blocks {list.Length}, lateness median {lateness[lateness.Length / 2] * 1000:0.0} ms, max {lateness[^1] * 1000:0.0} ms, glitches {source.Status.Glitches}");
        Assert.True(lateness[lateness.Length / 2] < 0.03);
    }

    [Fact]
    public async Task Samples_arrive_at_the_interval_and_power_events_at_once()
    {
        var pc = new SimulatedPc("laptop-charger-buzz");
        pc.Controls = pc.Controls with { ChargerConnected = true };
        await using var monitor = pc.CreateHardwareMonitor();
        await monitor.InitializeAsync(Token);
        var samples = new ConcurrentQueue<TelemetrySample>();
        var events = new ConcurrentQueue<(PowerEvent Event, double Arrival)>();
        monitor.SampleAvailable += samples.Enqueue;
        monitor.PowerEventOccurred += e => events.Enqueue((e, MonotonicClock.Shared.Now));
        await monitor.StartAsync(TimeSpan.FromMilliseconds(100), Token);
        Assert.Equal(TimeSpan.FromMilliseconds(250), monitor.Interval); // clamped
        Assert.True(monitor.IsRunning);
        await Until(() => samples.Count >= 2);

        var unplugged = MonotonicClock.Shared.Now;
        pc.Controls = pc.Controls with { ChargerConnected = false };
        await Until(() => !events.IsEmpty, 5);
        Assert.True(events.TryPeek(out var first));
        Assert.Equal(PowerEventKind.AcDisconnected, first.Event.Kind);
        Assert.InRange(first.Event.Time - unplugged, -0.001, 0.2);
        Assert.False(pc.GetStatus().ChargerConnected);
        Assert.True(pc.GetStatus().HasCharger);

        await Until(() => samples.Count >= 7);
        await monitor.StopAsync();
        Assert.False(monitor.IsRunning);
        var count = samples.Count;
        await Task.Delay(300, Token);
        Assert.Equal(count, samples.Count);

        var list = samples.ToArray();
        Assert.InRange((list[^1].Time - list[0].Time) / (list.Length - 1), 0.24, 0.30);
        Assert.Equal(0, Value(monitor, list[^1], SensorRole.AcOnline));
        Assert.Same(list[^1], monitor.Latest);
    }

    [Fact]
    public async Task Sound_and_telemetry_share_one_clock()
    {
        var pc = new SimulatedPc("laptop-charger-buzz");
        pc.Controls = pc.Controls with { ChargerConnected = true };
        await using var source = pc.CreateAudioSource();
        await using var monitor = pc.CreateHardwareMonitor();
        var blocks = Collect(source);
        var events = new ConcurrentQueue<PowerEvent>();
        monitor.PowerEventOccurred += events.Enqueue;
        await monitor.StartAsync(TimeSpan.FromSeconds(1), Token);
        await source.StartAsync(Token);
        await Until(() => blocks.Count > 30);
        pc.Controls = pc.Controls with { ChargerConnected = false };
        await Until(() => events.Count == 1);
        await Task.Delay(200, Token);
        pc.Controls = pc.Controls with { ChargerConnected = true };
        await Until(() => events.Count == 2);
        await Task.Delay(200, Token);
        await source.StopAsync();

        var off = events.ToArray()[0].Time;
        var on = events.ToArray()[1].Time;
        // One block holds a whole period of the 100 Hz modulation, so its carrier level is meaningful by itself.
        foreach (var block in blocks)
        {
            var db = Measure.LineDb(block.Samples, 48000, 6800);
            var plugged = block.Timestamp + 0.01 < off - 0.0105 || block.Timestamp > on + 0.0005;
            var unplugged = block.Timestamp > off - 0.0005 && block.Timestamp + 0.01 < on - 0.0105;
            if (plugged) Assert.True(db > -54, $"{db:0.0} dB at {block.Timestamp - off:0.000} s");
            if (unplugged) Assert.True(db < -65, $"{db:0.0} dB at {block.Timestamp - off:0.000} s");
        }
    }

    [Fact]
    public async Task Scenario_can_be_changed_while_running()
    {
        var pc = new SimulatedPc("unrelated-tone");
        await using var source = pc.CreateAudioSource();
        await using var monitor = pc.CreateHardwareMonitor();
        var blocks = Collect(source);
        var samples = new ConcurrentQueue<(TelemetrySample Sample, IReadOnlyList<SensorDescriptor> Sensors)>();
        var lists = 0;
        monitor.SampleAvailable += s => samples.Enqueue((s, monitor.Sensors));
        monitor.SensorsChanged += () => lists++;
        await monitor.StartAsync(TimeSpan.FromMilliseconds(250), Token);
        await source.StartAsync(Token);
        await Until(() => blocks.Count > 30);
        Assert.True(Measure.LineDb(blocks.Last().Samples, 48000, 2400) > -52);

        // Another desktop scenario: same sensors, other sound.
        pc.Controls = pc.Controls with { Workload = Workload.Game, Processing = MicrophoneProcessing.AutomaticGain };
        var towerSensors = monitor.Sensors;
        pc.SelectScenario("quiet-baseline");
        Assert.Equal("quiet-baseline", pc.Scenario.Id);
        Assert.Null(pc.Controls.Workload);
        Assert.Equal(MicrophoneProcessing.AutomaticGain, pc.Controls.Processing);
        await Until(() => source.Status.SystemEffectsEnabled == Tristate.Yes);
        pc.Controls = new SimulationControls();
        await Until(() => source.Status.SystemEffectsEnabled == Tristate.No);
        var seen = blocks.Count;
        await Until(() => blocks.Count > seen + 10);
        Assert.True(Measure.LineDb(blocks.Last().Samples, 48000, 2400) < -70);
        Assert.Same(towerSensors, monitor.Sensors);
        Assert.Equal(0, lists);

        // A laptop: the sensor list is replaced, and every sample matches the list that was valid in its handler.
        pc.SelectScenario("laptop-charger-buzz");
        await Until(() => lists == 1);
        await Until(() => samples.Last().Sensors.Any(s => s.Role == SensorRole.BatteryLevel));
        Assert.True(monitor.Machine.HasBattery);
        Assert.All(samples, s => Assert.Equal(s.Sensors.Count, s.Sample.Values.Length));
        seen = blocks.Count;
        await Until(() => blocks.Count > seen + 10);
        Assert.True(Measure.LineDb(blocks.Last().Samples, 48000, 6800) > -54);
        Assert.Equal(0, source.SubscriberFaults);
        Assert.Equal(0, monitor.HandlerFaults);

        // No clicks: the switches are cross-faded, so nothing exceeds what the scenarios themselves produce.
        Assert.InRange(blocks.Max(b => b.Samples.Max(Math.Abs)), 0.001, 0.1);
    }

    [Fact]
    public async Task Restart_dispose_and_stop_inside_a_handler_are_safe()
    {
        var pc = new SimulatedPc();
        var source = pc.CreateAudioSource(16000);
        var blocks = Collect(source);
        for (var i = 0; i < 3; i++)
        {
            await source.StartAsync(Token);
            var before = blocks.Count;
            await Until(() => blocks.Count > before + 2);
            await source.StopAsync();
        }

        await source.DisposeAsync();
        await source.DisposeAsync();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => source.StartAsync(Token));

        var monitor = pc.CreateHardwareMonitor();
        var count = 0;
        monitor.SampleAvailable += _ =>
        {
            count++;
            monitor.StopAsync().GetAwaiter().GetResult();
        };
        monitor.SampleAvailable += _ => throw new InvalidOperationException("faulty subscriber");
        for (var i = 1; i <= 3; i++)
        {
            await monitor.StartAsync(TimeSpan.FromSeconds(1), Token);
            var expected = i;
            await Until(() => count == expected && monitor.HandlerFaults == expected);
            Assert.False(monitor.IsRunning);
        }

        await monitor.DisposeAsync();
        await monitor.DisposeAsync();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => monitor.StartAsync(TimeSpan.FromSeconds(1), Token));
    }

    [Fact]
    public void Scenario_pauses_while_nobody_is_listening()
    {
        var clock = new ManualClock(100);
        var pc = new SimulatedPc(clock: clock);
        Assert.Equal(0, pc.CurrentTick());
        clock.Advance(1.005);
        Assert.Equal(100, pc.CurrentTick());
        Assert.Equal(1, pc.GetStatus().ScenarioSeconds, 6);
        clock.Advance(3600);
        Assert.Equal(100, pc.CurrentTick());                     // paused, not replayed
        Assert.Equal(clock.Now, pc.ClockOf(100), 0.0101);        // and lined up with the present again
        clock.Advance(0.5);
        Assert.Equal(150, pc.CurrentTick());
    }

    [Fact]
    public async Task A_long_interruption_is_skipped_and_flagged()
    {
        var clock = new ManualClock(50);
        var pc = new SimulatedPc(clock: clock);
        await using var source = pc.CreateAudioSource(8000);
        var blocks = Collect(source, clock);
        await source.StartAsync(Token);
        // The render thread picks its first block when it gets going, so step the clock until blocks arrive.
        while (blocks.Count < 9)
        {
            clock.Advance(0.01);
            await Task.Delay(5, Token);
        }

        clock.Advance(600); // the PC slept
        await Task.Delay(150, Token);
        var before = blocks.Count;
        Assert.InRange(before, 9, 60);
        clock.Advance(0.1);
        await Until(() => blocks.Count >= before + 9);
        await source.StopAsync();

        var flagged = blocks.Where(b => b.Flags.HasFlag(AudioBlockFlags.Discontinuity)).ToArray();
        Assert.Single(flagged);
        Assert.True(flagged[0].Timestamp > 649.9);
        Assert.Equal(1, source.Status.Glitches);
        Assert.True(pc.GetStatus().ScenarioSeconds < 1); // paused meanwhile
    }

    [Fact]
    public void A_change_never_reaches_back_in_time()
    {
        var clock = new ManualClock();
        var pc = new SimulatedPc("laptop-charger-buzz", clock: clock);
        pc.CurrentTick();
        clock.Advance(0.5); // nobody has asked for the state during this half second
        var cursor = pc.EventCount;
        pc.Controls = pc.Controls with { ChargerConnected = false };
        clock.Advance(0.1);
        var change = pc.NextEvent(ref cursor);
        Assert.NotNull(change);
        Assert.Equal(PowerEventKind.AcDisconnected, change.Kind);
        Assert.InRange(change.Time, 0.5, 0.5101);
    }

    [Fact]
    public void Script_drives_the_live_pc_and_the_user_overrides_it()
    {
        var clock = new ManualClock();
        var pc = new SimulatedPc(clock: clock);
        void Run(double seconds)
        {
            for (var t = 0.0; t < seconds; t += 0.1)
            {
                clock.Advance(0.1);
                pc.CurrentTick();
            }
        }

        pc.CurrentTick();
        Run(3);
        Assert.Equal(Workload.Idle, pc.GetStatus().Workload);
        Run(5);
        Assert.Equal(Workload.Game, pc.GetStatus().Workload);
        pc.Controls = pc.Controls with { Workload = Workload.CpuWork };
        Run(1);
        Assert.Equal(Workload.CpuWork, pc.GetStatus().Workload);
        pc.Controls = pc.Controls with { Workload = null };
        Run(pc.Scenario.LoopSeconds - 4);                        // 5 s into the second pass of the loop
        Assert.Equal(0, pc.GetStatus().PhaseIndex);
        Assert.Equal(Workload.Idle, pc.GetStatus().Workload);
    }

    [Fact]
    public void Live_hardware_takes_the_same_course_as_the_offline_rendering()
    {
        // Offline rendering and Demo Mode share one engine.
        var offline = ScenarioRenderer.Render("gpu-coil-whine", new RenderOptions { Seconds = 9, SampleRate = 8000 }, Token);
        var clock = new ManualClock();
        var pc = new SimulatedPc(clock: clock);
        pc.CurrentTick();
        for (var i = 0; i < 9; i++)
        {
            Assert.Equal(offline.Telemetry[i].Values, pc.ReadSensors().Values);
            clock.Advance(1);
        }
    }

    [Fact]
    public void Rendering_is_much_faster_than_real_time_and_cheap_live()
    {
        var scenario = ScenarioCatalog.Get("gpu-coil-whine");
        ScenarioRenderer.Render(scenario, new RenderOptions { Seconds = 5 }, Token); // warm up
        var watch = Stopwatch.StartNew();
        var r = ScenarioRenderer.Render(scenario, new RenderOptions { Seconds = 60 }, Token);
        var speed = r.Seconds / watch.Elapsed.TotalSeconds;
        output.WriteLine($"offline: {speed:0} x real time at 48 kHz, so about {100 / speed:0.00} % of one core live");
        Assert.True(speed > 10, $"{speed:0.0} x real time");

        // The audio thread must not allocate per block.
        var pc = new SimulatedPc(clock: new ManualClock());
        pc.CurrentTick();
        var model = new SoundModel(scenario, 48000, 1);
        var block = new float[480];
        var controls = new SimulationControls();
        Assert.True(pc.TryGetFrame(0, out var frame));
        model.Render(in frame.State, controls, 0, block);
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 100; i++) model.Render(in frame.State, controls, 0, block);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }
}
