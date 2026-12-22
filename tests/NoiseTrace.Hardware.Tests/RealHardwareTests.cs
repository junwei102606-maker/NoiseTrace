using System.Diagnostics;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Hardware.Windows;

namespace NoiseTrace.Hardware.Tests;

/// <summary>Runs against the PC the tests are executed on. Makes no assumption about which sensors exist.</summary>
[Trait("Category", "Hardware")]
public sealed class RealHardwareTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);

    [Fact]
    public async Task Real_monitor_is_internally_consistent()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only.");
        await using var monitor = WindowsHardware.CreateMonitor();
        var samples = new List<TelemetrySample>();
        using var done = new SemaphoreSlim(0);
        monitor.SampleAvailable += s => { lock (samples) { samples.Add(s); if (samples.Count == 4) done.Release(); } };
        await monitor.StartAsync(TimeSpan.FromMilliseconds(1000), Cancel);
        Assert.True(await done.WaitAsync(TimeSpan.FromSeconds(30), Cancel), "No samples arrived.");
        await monitor.StopAsync();

        var sensors = monitor.Sensors;
        Assert.NotEmpty(sensors);
        Assert.Equal(sensors.Count, sensors.Select(s => s.Id).Distinct().Count());
        Assert.All(sensors, s => Assert.True(SensorRoles.IsConsistent(s), s.Id));
        Assert.All(sensors, s => Assert.Equal(NoiseTrace.Core.DataOrigin.Real, s.Origin));
        Assert.All(monitor.GetDiagnostics(), d => Assert.Equal((0L, 0L), (d.FailureCount, d.TimeoutCount)));
        Assert.False(string.IsNullOrWhiteSpace(monitor.Machine.CpuName));

        for (var k = 0; k < samples.Count; k++)
        {
            Assert.Equal(sensors.Count, samples[k].Values.Length);
            if (k > 0) Assert.InRange(samples[k].Time - samples[k - 1].Time, 0.5, 1.5);
            for (var i = 0; i < sensors.Count; i++)
            {
                var value = samples[k].Values[i];
                Assert.False(float.IsInfinity(value), sensors[i].Id);
                if (float.IsNaN(value)) continue;
                var (low, high) = sensors[i].Kind switch
                {
                    SensorKind.Load or SensorKind.Level or SensorKind.FanPercent => (0f, 100f),
                    SensorKind.State => (0f, 1f),
                    SensorKind.Temperature => (-30f, 125f),
                    SensorKind.Power => (-500f, 3000f),
                    _ => (0f, float.MaxValue),
                };
                Assert.InRange(value, low, high);
            }
        }

        // Everything a user might look for is either measured or explained, never silently absent. What the PC plays is measured by the audio part, which
        // the app adds to this monitor (tested there).
        var delivered = sensors.Select(s => s.Role).Concat(monitor.Unavailable.Select(u => u.Role)).ToHashSet();
        foreach (var role in Enum.GetValues<SensorRole>())
            if (role is not (SensorRole.None or SensorRole.GpuMemoryLoad or SensorRole.PlaybackLevel)) Assert.Contains(role, delivered);
        Assert.DoesNotContain(monitor.Unavailable, u => sensors.Any(s => s.Role == u.Role));

        var cpu = sensors.ToList().FindIndex(s => s.Role == SensorRole.CpuLoad);
        if (cpu >= 0) Assert.Contains(samples.Skip(1), s => float.IsFinite(s.Values[cpu]));
    }

    /// <summary>Checks the CPU load counter against an independent calculation from kernel32's idle time.</summary>
    [Fact]
    public void Cpu_load_agrees_with_the_system_idle_time()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only.");
        Assert.SkipWhen(Environment.ProcessorCount > 64, "GetSystemTimes covers a single processor group.");
        using var provider = new PdhTelemetryProvider();
        provider.Initialize();
        var index = provider.Sensors.ToList().FindIndex(s => s.Role == SensorRole.CpuLoad);
        Assert.SkipWhen(index < 0, "This Windows installation has no processor counters.");
        provider.SetPollInterval(TimeSpan.FromSeconds(2));
        var values = new float[provider.Sensors.Count];

        provider.Poll(values);
        GetSystemTimes(out var idle0, out var kernel0, out var user0);
        Thread.Sleep(2000);
        provider.Poll(values);
        GetSystemTimes(out var idle1, out var kernel1, out var user1);

        // Kernel time includes idle time.
        var total = kernel1 - kernel0 + (user1 - user0);
        var expected = 100.0 * (total - (idle1 - idle0)) / total;
        Assert.InRange(values[index], expected - 5, expected + 5);
    }

    [Fact]
    public void Rates_without_a_representative_time_span_are_NaN()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only.");
        using var provider = new PdhTelemetryProvider();
        provider.Initialize();
        var index = provider.Sensors.ToList().FindIndex(s => s.Role == SensorRole.CpuLoad);
        Assert.SkipWhen(index < 0, "This Windows installation has no processor counters.");
        var values = new float[provider.Sensors.Count];
        Thread.Sleep(150);
        provider.Poll(values);
        Assert.True(float.IsFinite(values[index]));
        provider.Poll(values); // immediately again: a few microseconds are not a load measurement
        Assert.True(float.IsNaN(values[index]));
    }

    [Fact]
    public void Power_event_source_subscribes_and_unsubscribes()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only.");
        using var source = new WindowsPowerEventSource();
        var events = 0;
        source.PowerEventReceived += _ => Interlocked.Increment(ref events);
        for (var i = 0; i < 3; i++)
        {
            source.Start();
            source.Start();
            Assert.True(source.IsRunning);
            Assert.False(source.IsPolling);
            Assert.True(SpinWait.SpinUntil(() => source.HasBaseline, 3000), "Windows did not call back with the current power source.");
            Thread.Sleep(50);
            source.Stop();
            Assert.False(source.IsRunning);
        }
        // Windows reports the current state on every subscription; that is not a change.
        Assert.Equal(0, events);
    }

    /// <summary>RTSS itself is usually not installed on a test PC, so this test plays its part with a real named mapping.</summary>
    [Fact]
    public void Rtss_provider_reads_a_real_mapping_and_notices_the_shutdown()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only.");
        using var provider = new RtssTelemetryProvider();
        Assert.SkipWhen(provider.Initialize().Available, "RTSS is running on this PC.");
        Assert.Equal(UnavailableReason.ExternalAppNotRunning, Assert.Single(provider.Unavailable).Reason);

        var now = (uint)Environment.TickCount;
        var content = WindowsMappingTests.Rtss(0x00020015, (4, now - 1500, now - 500, 144));
        using var mapping = MemoryMappedFile.CreateNew(RtssSharedMemory.MappingName, content.Length);
        using var view = mapping.CreateViewAccessor();
        view.WriteArray(0, content, 0, content.Length);

        Assert.True(provider.Initialize().Available);
        Assert.Equal(SensorRole.FrameRate, Assert.Single(provider.Sensors).Role);
        Assert.Empty(provider.Unavailable);
        var values = new float[1];
        provider.Poll(values);
        Assert.Equal(144f, values[0]);

        view.Write(0, 0xDEADu);
        provider.Poll(values);
        Assert.Equal(float.NaN, values[0]);
    }

    [Fact]
    public void Machine_description_is_read_quickly()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only.");
        var timer = Stopwatch.StartNew();
        var machine = MachineInfoReader.Read();
        Assert.True(timer.Elapsed < TimeSpan.FromSeconds(5), timer.Elapsed.ToString());
        Assert.StartsWith("Windows", machine.OsDescription);
        Assert.True(machine.TotalMemoryMegabytes > 512);
    }
}
