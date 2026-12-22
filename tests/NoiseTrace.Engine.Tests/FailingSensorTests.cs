using NoiseTrace.Analysis.Diagnosis;
using NoiseTrace.Audio;
using NoiseTrace.Core;
using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Sessions;
using NoiseTrace.Engine;
using NoiseTrace.Hardware;
using NoiseTrace.Storage;

namespace NoiseTrace.Engine.Tests;

/// <summary>A driver that fails in every way while a recording runs, next to one that works.</summary>
public sealed class FailingSensorTests
{
    private enum Mood { Fine, Throws, Hangs, NotANumber, Infinite, Absurd }

    private sealed class Driver(string id, SensorRole role, Func<Mood> mood) : ITelemetryProvider
    {
        public string Name => id;
        public ProviderStatus Initialize() => new(id, true, 1);
        public IReadOnlyList<SensorDescriptor> Sensors { get; } =
            [new() { Id = id, Hardware = HardwareKind.Gpu, HardwareName = "GPU", Kind = role == SensorRole.GpuPower ? SensorKind.Power : SensorKind.FanRpm, Role = role, Name = id, Unit = "", Provider = id }];
        public IReadOnlyList<UnavailableSensor> Unavailable => [];
        public void Poll(Span<float> values)
        {
            var now = mood();
            if (now == Mood.Throws) throw new InvalidOperationException("driver");
            if (now == Mood.Hangs) Thread.Sleep(3000);
            values[0] = now switch { Mood.NotANumber => float.NaN, Mood.Infinite => float.PositiveInfinity, Mood.Absurd => float.MaxValue, _ => 1200 };
        }
        public void Dispose() { }
    }

    [Fact]
    public async Task A_failing_driver_disturbs_neither_the_sound_nor_the_other_readings()
    {
        var cancellation = TestContext.Current.CancellationToken;
        var folder = Directory.CreateTempSubdirectory("noisetrace-sensors-").FullName;
        var mood = Mood.Fine;
        await using (var monitor = new AudioMonitor())
        await using (var hardware = new HardwareMonitor([new Driver("good", SensorRole.GpuPower, () => Mood.Fine), new Driver("bad", SensorRole.GpuFanRpm, () => mood)]))
        using (var store = new SessionStore(folder))
        {
            var source = new ManualAudioSource(new AudioDeviceInfo { Id = "m", Name = "m" }, 48000);
            await monitor.StartAsync(() => source, cancellation);
            await hardware.StartAsync(TimeSpan.FromMilliseconds(250), cancellation);
            await using var recording = new SessionRecording(store, monitor, () => hardware);
            recording.Start(new RecordingRequest());
            var start = MonotonicClock.Shared.Now;
            var sent = 0L;
            var changes = new Dictionary<Mood, double>();
            async Task RunAsync(Mood next, double seconds)
            {
                mood = next;
                var from = sent / 48000.0;
                changes[next] = from;
                var block = new float[4800];
                while (sent / 48000.0 < from + seconds)
                {
                    for (var i = 0; i < block.Length; i++, sent++) block[i] = 0.05f * MathF.Sin(2 * MathF.PI * 1000 * (sent % 48000) / 48000);
                    Assert.True(source.Write(block, start + (sent - block.Length) / 48000.0));
                    var wait = start + sent / 48000.0 - MonotonicClock.Shared.Now;
                    if (wait > 0) await Task.Delay(TimeSpan.FromSeconds(wait), cancellation);
                }
            }
            await RunAsync(Mood.Fine, 1.5);
            await RunAsync(Mood.NotANumber, 1);
            await RunAsync(Mood.Infinite, 1);
            await RunAsync(Mood.Hangs, 4);
            await RunAsync(Mood.Throws, 3);
            await RunAsync(Mood.Absurd, 3);
            var manifest = await recording.StopAsync();

            var data = store.Load(manifest!.Id);
            Assert.DoesNotContain(data.Events, e => e.Kind == EventKind.DataGap);
            for (var i = 1; i < data.Features!.Count; i++) Assert.InRange(data.Features.Time[i] - data.Features.Time[i - 1], 0.08, 0.09);
            var (time, good, bad) = (data.Telemetry.Time, data.Telemetry.Values[data.Telemetry.IndexOf("good")], data.Telemetry.Values[data.Telemetry.IndexOf("bad")]);
            Assert.All(good, v => Assert.Equal(1200, v));
            for (var i = 1; i < time.Length; i++) Assert.True(time[i] - time[i - 1] < 1.6, $"no readings between {time[i - 1]:0.0} and {time[i]:0.0} s");
            // From the first failure on there is no number at all, least of all an old one.
            Assert.All(Enumerable.Range(0, time.Length).Where(i => time[i] > changes[Mood.NotANumber] + 0.3 && time[i] < changes[Mood.Absurd]), i => Assert.True(float.IsNaN(bad[i]), $"{bad[i]} at {time[i]:0.0} s"));

            var report = new SessionAnalyzer().Analyze(data, new AnalysisOptions(), cancellation);
            Assert.NotNull(report.Headline);
        }
        Directory.Delete(folder, true);
    }
}
