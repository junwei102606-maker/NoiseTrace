using NoiseTrace.Core.Hardware;

namespace NoiseTrace.Simulation.Tests;

public class TelemetryTests
{
    private static ScenarioEngine Engine(ScenarioDefinition scenario) => new(scenario, 3, SimulationText.Names(null), new SimulationControls());

    private static int IndexOf(IReadOnlyList<SensorDescriptor> sensors, SensorRole role)
    {
        for (var i = 0; i < sensors.Count; i++)
            if (sensors[i].Role == role) return i;
        throw new InvalidOperationException($"No sensor with role {role}.");
    }

    private static SimulatedRecording Fast(string id, double seconds) => ScenarioRenderer.Render(id,
        new RenderOptions { Seconds = seconds, SampleRate = 8000, TelemetryIntervalSeconds = 0.1 }, TestContext.Current.CancellationToken);

    [Fact]
    public void Power_sensor_shows_the_average_of_the_last_second()
    {
        var scenario = ScenarioCatalog.Get("gpu-coil-whine");
        var engine = Engine(scenario);
        var power = IndexOf(engine.Sensors.Sensors, SensorRole.GpuPower);
        Assert.Equal(1.0, engine.Sensors.Sensors[power].AveragingWindowSeconds);
        var truth = new List<double>();
        var checkedValues = 0;
        var previous = engine.Sensors.Read()[power];
        var lastChange = 0;
        for (var tick = 1; tick <= 3000; tick++)
        {
            engine.Step(new SimulationControls());
            truth.Add(engine.State.GpuPower);
            var value = engine.Sensors.Read()[power];
            if (value == previous || tick < 101) continue;
            Assert.Equal(truth.Skip(tick - 100).Average(), value, 0.06); // rounded to 0.1 W
            Assert.True(tick - lastChange >= 50, "refreshed more often than every 0.5 s");
            (previous, lastChange) = (value, tick);
            checkedValues++;
        }

        Assert.True(checkedValues > 20);
    }

    [Fact]
    public void Tachometers_update_once_per_second_in_steps()
    {
        var r = Fast("fan-resonance", 40);
        var fan = IndexOf(r.Sensors, SensorRole.CaseFanRpm);
        var last = 0.0;
        var changes = 0;
        for (var i = 1; i < r.Telemetry.Count; i++)
        {
            Assert.Equal(0, r.Telemetry[i].Values[fan] % 10);
            if (r.Telemetry[i].Values[fan] == r.Telemetry[i - 1].Values[fan]) continue;
            if (changes++ > 0) Assert.True(r.Telemetry[i].Time - last > 0.95, $"{r.Telemetry[i].Time - last:0.00} s between updates");
            last = r.Telemetry[i].Time;
        }

        Assert.InRange(changes, 25, 40);
    }

    [Fact]
    public void Tachometer_lags_the_real_speed()
    {
        // During a steady ramp a one-second average refreshed once per second is 0.5 to 1.5 s behind.
        var engine = Engine(ScenarioCatalog.Get("fan-resonance"));
        var fan = IndexOf(engine.Sensors.Sensors, SensorRole.CaseFanRpm);
        var rpm = new List<double>();
        double lag = 0;
        var n = 0;
        for (var tick = 1; tick <= 4500; tick++)
        {
            engine.Step(new SimulationControls());
            rpm.Add(engine.State.CaseFanRpm);
            if (tick < 1500) continue;
            lag += rpm[^1] - engine.Sensors.Read()[fan];
            n++;
        }

        var slope = (rpm[^1] - rpm[1500]) / 30; // RPM per second
        Assert.InRange(lag / n / slope, 0.7, 1.3);
    }

    [Fact]
    public void Temperature_and_fan_follow_power_slowly()
    {
        var r = Fast("gpu-coil-whine", 26);
        var (power, temperature, fan) = (IndexOf(r.Sensors, SensorRole.GpuPower), IndexOf(r.Sensors, SensorRole.GpuTemperature), IndexOf(r.Sensors, SensorRole.GpuFanRpm));
        double Reached(int sensor)
        {
            var (start, end) = (r.Telemetry[59].Values[sensor], r.Telemetry[259].Values[sensor]);
            return r.Telemetry.First(t => t.Time > 6 && t.Values[sensor] >= start + (end - start) / 2).Time - 6;
        }

        Assert.InRange(Reached(power), 0.3, 1.6);
        Assert.InRange(Reached(temperature), 2, 10);
        Assert.InRange(Reached(fan), 5, 15);
    }

    [Fact]
    public void Frame_cap_lowers_load_and_power_together()
    {
        var capped = ScenarioRenderer.Render("gpu-coil-whine", new RenderOptions
        {
            Seconds = 20, SampleRate = 8000, Controls = new() { Workload = Workload.Game, FrameCap = true },
        }, TestContext.Current.CancellationToken);
        var free = ScenarioRenderer.Render("gpu-coil-whine", new RenderOptions
        {
            Seconds = 20, SampleRate = 8000, Controls = new() { Workload = Workload.Game, FrameCap = false },
        }, TestContext.Current.CancellationToken);
        double Mean(SimulatedRecording r, SensorRole role) => r.Telemetry.Skip(5).Average(t => t.Values[IndexOf(r.Sensors, role)]);
        Assert.Equal(60, Mean(capped, SensorRole.FrameRate), 0.5);
        Assert.True(Mean(free, SensorRole.FrameRate) > 110);
        Assert.InRange(Mean(capped, SensorRole.GpuLoad) / Mean(free, SensorRole.GpuLoad), 0.35, 0.6);
        Assert.InRange(Mean(capped, SensorRole.GpuPower) / Mean(free, SensorRole.GpuPower), 0.35, 0.7);
    }

    [Fact]
    public void Frame_rate_is_missing_outside_a_game()
    {
        var r = Fast("gpu-coil-whine", 10);
        var fps = IndexOf(r.Sensors, SensorRole.FrameRate);
        Assert.All(r.Telemetry.Where(t => t.Time < 5.95), t => Assert.True(float.IsNaN(t.Values[fps])));
        Assert.All(r.Telemetry.Where(t => t.Time > 6.05), t => Assert.InRange(t.Values[fps], 100, 260));
    }

    [Fact]
    public void Battery_discharges_without_the_charger()
    {
        var r = Fast("laptop-charger-buzz", 29);
        var rate = IndexOf(r.Sensors, SensorRole.BatteryRate);
        Assert.True(r.Telemetry[100].Values[rate] > 10);
        Assert.True(r.Telemetry[220].Values[rate] < -10);
        Assert.True(r.Machine.HasBattery);
        Assert.DoesNotContain(r.Sensors, s => s.Role == SensorRole.CpuFanRpm);
        Assert.Contains(r.Unavailable, u => u is { Role: SensorRole.CpuFanRpm, Reason: UnavailableReason.NotExposedByFirmware });
    }

    [Fact]
    public void Confounded_scenario_moves_everything_together()
    {
        var r = Fast("confounded-load", 75);
        double[] Series(SensorRole role) => [.. r.Telemetry.Select(t => (double)t.Values[IndexOf(r.Sensors, role)])];
        var power = Series(SensorRole.GpuPower);
        Assert.True(Correlation(power, Series(SensorRole.CpuLoad)) > 0.95);
        Assert.True(Correlation(power, Series(SensorRole.CaseFanRpm)) > 0.95);
    }

    [Fact]
    public void Columnar_series_equals_the_samples()
    {
        var r = Fast("idle-hum", 3);
        var series = r.ToTelemetrySeries();
        Assert.Equal(r.Telemetry.Count, series.Count);
        for (var s = 0; s < r.Sensors.Count; s++)
            for (var i = 0; i < series.Count; i++) Assert.Equal(r.Telemetry[i].Values[s], series.Values[s][i]);
    }

    private static double Correlation(double[] x, double[] y)
    {
        var (mx, my) = (x.Average(), y.Average());
        double xy = 0, xx = 0, yy = 0;
        for (var i = 0; i < x.Length; i++)
        {
            xy += (x[i] - mx) * (y[i] - my);
            xx += (x[i] - mx) * (x[i] - mx);
            yy += (y[i] - my) * (y[i] - my);
        }

        return xy / Math.Sqrt(xx * yy);
    }
}
