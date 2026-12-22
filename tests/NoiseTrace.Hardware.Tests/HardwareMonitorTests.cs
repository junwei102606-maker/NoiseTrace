using NoiseTrace.Core;
using NoiseTrace.Core.Hardware;

namespace NoiseTrace.Hardware.Tests;

public sealed class HardwareMonitorTests
{
    private static readonly TimeSpan Second = TimeSpan.FromSeconds(1);
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private static HardwareMonitorOptions Options(VirtualTime time) => new()
    {
        Clock = time,
        Waiter = time,
        InitializeTimeout = TimeSpan.FromSeconds(5),
        PollTimeout = TimeSpan.FromSeconds(5),
        DisposeTimeout = TimeSpan.FromSeconds(5),
    };

    // ------------------------------------------------------------------ timing

    [Fact]
    public async Task Cadence_does_not_drift_when_every_wake_up_is_late()
    {
        using var time = new VirtualTime { Lateness = 0.013 };
        // Each poll additionally takes 40 ms of clock time.
        var provider = new FakeProvider("A", Make.Sensor("a/1")) { OnPoll = values => { time.Advance(0.04); values[0] = 1; } };
        await using var monitor = new HardwareMonitor([provider], Options(time));
        var times = new List<double>();
        monitor.SampleAvailable += s => times.Add(s.Time);

        await monitor.StartAsync(TimeSpan.FromMilliseconds(250), Cancel);
        time.WaitParked();
        time.Step(400);

        Assert.Equal(401, times.Count);
        for (var n = 0; n < time.Deadlines.Count; n++) Assert.Equal(100 + (n + 1) * 0.25, time.Deadlines[n], 9);
        // Samples are stamped when the poll completes: schedule + lateness + poll duration, constant to the end.
        for (var n = 1; n < times.Count; n++) Assert.Equal(100 + n * 0.25 + 0.013 + 0.04, times[n], 9);
        Assert.Equal(0, monitor.MissedTicks);
        Assert.False(provider.Overlapped);
    }

    [Fact]
    public async Task Skipped_intervals_are_counted_and_the_grid_is_kept()
    {
        using var time = new VirtualTime();
        var polls = 0;
        var provider = new FakeProvider("A", Make.Sensor("a/1"));
        // The third poll takes 3.5 intervals of clock time.
        provider.OnPoll = values => { if (++polls == 3) time.Advance(3.5); values[0] = polls; };
        await using var monitor = new HardwareMonitor([provider], Options(time));

        await monitor.StartAsync(Second, Cancel);
        time.WaitParked();
        time.Step(2);

        // Poll 3 started at 102 and ended at 105.5: ticks 103 and 104 are lost, the one due at 105 runs at once
        // (poll 4), and the next deadline is on the original grid.
        Assert.Equal(4, polls);
        Assert.Equal(2, monitor.MissedTicks);
        Assert.Equal(106, time.Deadlines[^1], 9);
    }

    [Fact]
    public async Task Interval_can_change_while_running()
    {
        using var time = new VirtualTime();
        var provider = new FakeProvider("A", Make.Sensor("a/1"));
        await using var monitor = new HardwareMonitor([provider], Options(time));

        await monitor.StartAsync(Second, Cancel);
        time.WaitParked();
        time.Step(3);
        Assert.Equal(104, time.Deadlines[^1], 9);
        Assert.Equal(1.0, monitor.Sensors[0].AveragingWindowSeconds);

        await monitor.ChangeIntervalAsync(TimeSpan.FromMilliseconds(500), Cancel);
        time.WaitParked();
        Assert.Equal(103.5, time.Deadlines[^1], 9);
        time.Step(2);
        Assert.Equal(104.5, time.Deadlines[^1], 9);
        Assert.Equal(TimeSpan.FromMilliseconds(500), monitor.Interval);
        Assert.Equal(0.5, monitor.Sensors[0].AveragingWindowSeconds);
        Assert.Equal([Second, TimeSpan.FromMilliseconds(500)], provider.Intervals);
    }

    [Theory]
    [InlineData(10, 250)]
    [InlineData(1000, 1000)]
    [InlineData(60_000, 5000)]
    public async Task Interval_is_clamped_to_the_allowed_range(int requested, int effective)
    {
        using var time = new VirtualTime();
        await using var monitor = new HardwareMonitor([new FakeProvider("A", Make.Sensor("a/1"))], Options(time));
        await monitor.StartAsync(TimeSpan.FromMilliseconds(requested), Cancel);
        Assert.Equal(TimeSpan.FromMilliseconds(effective), monitor.Interval);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => monitor.StartAsync(TimeSpan.Zero, Cancel));
    }

    [Fact]
    public async Task Default_waiter_keeps_the_schedule_in_real_time()
    {
        var provider = new FakeProvider("A", Make.Sensor("a/1")) { OnPoll = values => { Thread.Sleep(5); values[0] = 1; } };
        await using var monitor = new HardwareMonitor([provider], new HardwareMonitorOptions { MinInterval = TimeSpan.FromMilliseconds(10) });
        var times = new List<double>();
        using var done = new SemaphoreSlim(0);
        monitor.SampleAvailable += s => { times.Add(s.Time); if (times.Count == 31) done.Release(); };
        await monitor.StartAsync(TimeSpan.FromMilliseconds(50), Cancel);
        Assert.True(await done.WaitAsync(TimeSpan.FromSeconds(20), Cancel));
        await monitor.StopAsync();

        // The smallest lateness in the second half shows accumulated drift; single hiccups of a busy PC do not matter.
        // Without drift compensation 30 polls of 5 ms each would end up at least 150 ms behind.
        Assert.SkipWhen(monitor.MissedTicks > 0, "The PC was too busy for a timing measurement.");
        var lateness = times.Select((t, n) => t - times[0] - n * 0.05).Skip(15).Min();
        Assert.InRange(lateness, -0.03, 0.06);
    }

    // ------------------------------------------------------------------ alignment and merging

    [Fact]
    public async Task Values_stay_aligned_with_the_sensor_list_after_sorting_and_suppression()
    {
        using var time = new VirtualTime();
        var vendor = new FakeProvider("Vendor",
            Make.Sensor("v/power", kind: SensorKind.Power, role: SensorRole.GpuPower),
            Make.Sensor("v/load", kind: SensorKind.Load, role: SensorRole.GpuLoad))
        { OnPoll = v => { v[0] = 100; v[1] = 50; } };
        var fallback = new FakeProvider("Fallback",
            Make.Sensor("f/load", kind: SensorKind.Load, role: SensorRole.GpuLoad),
            Make.Sensor("f/cpu", HardwareKind.Cpu, SensorKind.Load, SensorRole.CpuLoad),
            Make.Sensor("f/load-gpu1", kind: SensorKind.Load, role: SensorRole.GpuLoad, index: 1))
        { OnPoll = v => { v[0] = 51; v[1] = 7; v[2] = 99; } };
        await using var monitor = new HardwareMonitor([vendor, fallback], Options(time));
        await monitor.StartAsync(Second, Cancel);
        time.WaitParked();

        var values = monitor.Sensors.Select((s, i) => (s.Id, monitor.Latest!.Values[i])).ToArray();
        Assert.Equal([("f/cpu", 7f), ("v/load", 50f), ("v/power", 100f), ("f/load-gpu1", 99f)], values);
        Assert.Equal([2, 2], monitor.Providers.Select(p => p.SensorCount));
    }

    [Fact]
    public async Task Missing_and_impossible_values_become_NaN()
    {
        using var time = new VirtualTime();
        var provider = new FakeProvider("A", Make.Sensor("a/1"), Make.Sensor("a/2"), Make.Sensor("a/3"), Make.Sensor("a/4"));
        var polls = 0;
        provider.OnPoll = v =>
        {
            if (++polls == 1) { v[0] = 1; v[1] = 2; v[2] = 3; v[3] = 4; return; }
            v[0] = float.PositiveInfinity;
            v[1] = float.NaN;
            v[2] = 0;
            // v[3] not written: the value of the previous poll must not survive.
        };
        await using var monitor = new HardwareMonitor([provider], Options(time));
        await monitor.StartAsync(Second, Cancel);
        time.WaitParked();
        Assert.Equal([1f, 2f, 3f, 4f], monitor.Latest!.Values);
        time.Step();
        Assert.Equal([float.NaN, float.NaN, 0f, float.NaN], monitor.Latest!.Values);
    }

    [Fact]
    public async Task Unavailable_lists_are_merged_and_delivered_roles_are_dropped()
    {
        using var time = new VirtualTime();
        var first = new FakeProvider("A", Make.Sensor("a/power", HardwareKind.Cpu, SensorKind.Power, SensorRole.CpuPower))
        {
            Unavailable = [new(SensorRole.CpuTemperature, HardwareKind.Cpu, UnavailableReason.ProviderError, "x")],
        };
        var second = new FakeProvider("B")
        {
            Unavailable =
            [
                new(SensorRole.CpuPower, HardwareKind.Cpu, UnavailableReason.NeedsDriver),
                new(SensorRole.CpuTemperature, HardwareKind.Cpu, UnavailableReason.NeedsDriver, "driver"),
            ],
        };
        await using var monitor = new HardwareMonitor([first, second], Options(time));
        await monitor.InitializeAsync(Cancel);
        var entry = Assert.Single(monitor.Unavailable);
        Assert.Equal(new UnavailableSensor(SensorRole.CpuTemperature, HardwareKind.Cpu, UnavailableReason.NeedsDriver, "driver"), entry);
    }

    [Fact]
    public async Task Origin_is_simulated_as_soon_as_one_sensor_is()
    {
        using var time = new VirtualTime();
        await using var real = new HardwareMonitor([new FakeProvider("A", Make.Sensor("a/1"))], Options(time));
        await real.InitializeAsync(Cancel);
        Assert.Equal(DataOrigin.Real, real.Origin);
        await using var mixed = new HardwareMonitor(
            [new FakeProvider("A", Make.Sensor("a/1"), Make.Sensor("a/2", origin: DataOrigin.Simulated))], Options(time));
        await mixed.InitializeAsync(Cancel);
        Assert.Equal(DataOrigin.Simulated, mixed.Origin);
    }

    // ------------------------------------------------------------------ faults

    [Fact]
    public async Task A_throwing_provider_yields_NaN_is_retried_with_backoff_and_recovers()
    {
        using var time = new VirtualTime();
        var broken = true;
        var bad = new FakeProvider("Bad", Make.Sensor("bad/1"))
        {
            OnPoll = v => { if (Volatile.Read(ref broken)) throw new InvalidOperationException("sensor gone"); v[0] = 42; },
        };
        var good = new FakeProvider("Good", Make.Sensor("good/1")) { OnPoll = v => v[0] = 7 };
        await using var monitor = new HardwareMonitor([bad, good], Options(time) with { RetryBackoffBase = TimeSpan.FromSeconds(2) });
        await monitor.StartAsync(Second, Cancel);
        time.WaitParked();

        Assert.Equal([float.NaN, 7f], monitor.Latest!.Values);
        var status = monitor.Providers[0];
        Assert.False(status.Available);
        Assert.Equal(HardwareText.PollFailed, DetailCode.KeyOf(status.Detail));
        Assert.Contains("sensor gone", status.Detail);
        Assert.Equal(ProviderState.Faulted, monitor.GetDiagnostics()[0].State);

        // Failures at 100, then retries after 2 s (102), 4 s (106), 8 s (114).
        time.Step(13);
        Assert.Equal(3, bad.PollCount);
        Assert.Equal(14, good.PollCount);
        Assert.Equal(7f, monitor.Latest.Values[1]);

        Volatile.Write(ref broken, false);
        time.Step();
        Assert.Equal([42f, 7f], monitor.Latest.Values);
        Assert.True(monitor.Providers[0].Available);
        Assert.Null(monitor.Providers[0].Detail);
    }

    [Fact]
    public async Task A_hanging_provider_does_not_stall_the_others()
    {
        using var time = new VirtualTime();
        using var release = new ManualResetEventSlim();
        var hang = true;
        var stuck = new FakeProvider("Stuck", Make.Sensor("stuck/1"))
        {
            OnPoll = v => { if (Volatile.Read(ref hang)) release.Wait(); v[0] = 5; },
        };
        var good = new FakeProvider("Good", Make.Sensor("good/1")) { OnPoll = v => v[0] = 7 };
        await using var monitor = new HardwareMonitor([good, stuck], Options(time) with { PollTimeout = TimeSpan.FromMilliseconds(100) });
        await monitor.StartAsync(Second, Cancel);
        time.WaitParked();
        time.Step(5);

        Assert.Equal(6, good.PollCount);
        Assert.Equal(1, stuck.PollCount);
        Assert.Equal([7f, float.NaN], monitor.Latest!.Values);
        Assert.Equal(HardwareText.PollTimedOut, DetailCode.KeyOf(monitor.Providers[1].Detail));
        Assert.Equal(1, monitor.GetDiagnostics()[1].TimeoutCount);

        Volatile.Write(ref hang, false);
        release.Set();
        // The stale result of the stuck call is dropped; a fresh poll follows after the back-off.
        for (var i = 0; i < 50 && !(monitor.Latest.Values[1] == 5); i++)
        {
            Thread.Sleep(2);
            time.Step();
        }
        Assert.Equal([7f, 5f], monitor.Latest.Values);
        Assert.False(stuck.Overlapped);
    }

    [Fact]
    public async Task Discovery_survives_failing_and_hanging_providers()
    {
        using var time = new VirtualTime();
        using var release = new ManualResetEventSlim();
        var failing = new FakeProvider("Failing", Make.Sensor("f/1")) { OnInitialize = () => throw new InvalidOperationException("no access") };
        var hanging = new FakeProvider("Hanging", Make.Sensor("h/1")) { OnInitialize = release.Wait };
        var good = new FakeProvider("Good", Make.Sensor("g/1"));
        var monitor = new HardwareMonitor([failing, hanging, good], Options(time) with { InitializeTimeout = TimeSpan.FromMilliseconds(300) });
        await monitor.InitializeAsync(Cancel);

        Assert.Equal("g/1", Assert.Single(monitor.Sensors).Id);
        Assert.Equal([false, false, true], monitor.Providers.Select(p => p.Available));
        Assert.Equal(HardwareText.InitializeFailed, DetailCode.KeyOf(monitor.Providers[0].Detail));
        Assert.Equal(HardwareText.InitializeTimedOut, DetailCode.KeyOf(monitor.Providers[1].Detail));

        release.Set();
        await monitor.DisposeAsync();
        Assert.Equal([1, 1, 1], new[] { failing, hanging, good }.Select(p => p.DisposeCount));
    }

    [Fact]
    public async Task A_throwing_handler_does_not_affect_other_handlers_or_the_loop()
    {
        using var time = new VirtualTime();
        await using var monitor = new HardwareMonitor([new FakeProvider("A", Make.Sensor("a/1"))], Options(time));
        var seen = 0;
        monitor.SampleAvailable += _ => throw new InvalidOperationException("handler");
        monitor.SampleAvailable += _ => seen++;
        await monitor.StartAsync(Second, Cancel);
        time.WaitParked();
        time.Step(3);
        Assert.Equal(4, seen);
    }

    // ------------------------------------------------------------------ life cycle

    [Fact]
    public async Task Initialize_runs_once_and_stop_is_final()
    {
        using var time = new VirtualTime();
        var provider = new FakeProvider("A", Make.Sensor("a/1"));
        var monitor = new HardwareMonitor([provider], Options(time) with { MachineInfoFactory = () => new MachineInfo { CpuName = "CPU X" } });
        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => monitor.InitializeAsync(Cancel)));
        Assert.Equal(1, provider.InitializeCount);
        Assert.Equal("CPU X", monitor.Machine.CpuName);
        Assert.False(monitor.IsRunning);

        await monitor.StartAsync(Second, Cancel);
        time.WaitParked();
        Assert.True(monitor.IsRunning);
        await monitor.StopAsync();
        Assert.False(monitor.IsRunning);
        var polls = provider.PollCount;
        await Task.Delay(50, Cancel);
        Assert.Equal(polls, provider.PollCount);

        // Restart works and starts with a fresh sample.
        await monitor.StartAsync(Second, Cancel);
        time.WaitParked();
        Assert.Equal(polls + 1, provider.PollCount);
        await monitor.DisposeAsync();
        await monitor.DisposeAsync();
        Assert.Equal(1, provider.DisposeCount);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => monitor.StartAsync(Second, Cancel));
        await monitor.StopAsync();
    }

    [Fact]
    public async Task Rediscovery_picks_up_new_sensors_but_not_while_running()
    {
        using var time = new VirtualTime();
        var provider = new FakeProvider("A", Make.Sensor("a/1"));
        await using var monitor = new HardwareMonitor([provider], Options(time));
        await monitor.StartAsync(Second, Cancel);
        await Assert.ThrowsAsync<InvalidOperationException>(() => monitor.RediscoverAsync(Cancel));
        await monitor.StopAsync();
        provider.Sensors = [Make.Sensor("a/1"), Make.Sensor("a/2")];
        await monitor.RediscoverAsync(Cancel);
        Assert.Equal(["a/1", "a/2"], monitor.Sensors.Select(s => s.Id));
        Assert.Null(monitor.Latest);
    }

    [Fact]
    public async Task Concurrent_start_stop_and_dispose_neither_deadlock_nor_throw()
    {
        var random = new Random(4711);
        for (var round = 0; round < 10; round++)
        {
            var provider = new FakeProvider("A", Make.Sensor("a/1")) { OnPoll = v => { Thread.Sleep(1); v[0] = 1; } };
            var monitor = new HardwareMonitor([provider], new HardwareMonitorOptions { MinInterval = TimeSpan.FromMilliseconds(5) });
            var afterDispose = 0;
            var disposed = false;
            monitor.SampleAvailable += _ => { if (Volatile.Read(ref disposed)) Interlocked.Increment(ref afterDispose); };
            var delays = Enumerable.Range(0, 24).Select(_ => random.Next(0, 30)).ToArray();
            var calls = delays.Select((delay, i) => Task.Run(async () =>
            {
                await Task.Delay(delay, Cancel);
                try
                {
                    if (i % 3 == 0) await monitor.StopAsync();
                    else await monitor.StartAsync(TimeSpan.FromMilliseconds(5 + i), Cancel);
                }
                catch (ObjectDisposedException)
                {
                    // Expected once the disposal below has won the race.
                }
            }, Cancel)).ToList();
            calls.Add(Task.Run(async () =>
            {
                await Task.Delay(15 + round, Cancel);
                await monitor.DisposeAsync();
                Volatile.Write(ref disposed, true);
            }, Cancel));
            await Task.WhenAll(calls).WaitAsync(TimeSpan.FromSeconds(20), Cancel);
            Assert.False(monitor.IsRunning);
            Assert.Equal(1, provider.DisposeCount);
            Assert.False(provider.Overlapped);
            Assert.Equal(0, afterDispose);
        }
    }

    // ------------------------------------------------------------------ power events

    [Fact]
    public async Task Power_events_are_stamped_and_forwarded_while_running()
    {
        using var time = new VirtualTime();
        var source = new FakePowerSource();
        var monitor = new HardwareMonitor([new FakeProvider("A", Make.Sensor("a/1"))], Options(time) with { PowerEventSource = source });
        var events = new List<PowerEvent>();
        monitor.PowerEventOccurred += _ => throw new InvalidOperationException("handler");
        monitor.PowerEventOccurred += events.Add;
        await monitor.InitializeAsync(Cancel);
        Assert.False(source.IsRunning);

        await monitor.StartAsync(Second, Cancel);
        time.WaitParked();
        Assert.True(source.IsRunning);
        source.Raise(PowerEventKind.AcDisconnected);
        time.Advance(0.25);
        source.Raise(PowerEventKind.AcConnected);
        Assert.Equal([new PowerEvent(100, PowerEventKind.AcDisconnected), new PowerEvent(100.25, PowerEventKind.AcConnected)], events);

        await monitor.StopAsync();
        Assert.False(source.IsRunning);
        await monitor.DisposeAsync();
        Assert.True(source.IsDisposed);
        source.Raise(PowerEventKind.Resumed);
        Assert.Equal(2, events.Count);
    }
}
