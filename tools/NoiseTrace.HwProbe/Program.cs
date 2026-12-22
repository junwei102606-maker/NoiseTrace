using System.Diagnostics;
using System.Globalization;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Localization;
using NoiseTrace.Hardware;
using NoiseTrace.Hardware.Windows;

[assembly: SupportedOSPlatform("windows")]

namespace NoiseTrace.HwProbe;

/// <summary>
/// Usage: NoiseTrace.HwProbe [--polls N] [--interval MS] [--watch] [--json] [--lang en|zh-CN]
/// Default: 5 polls at 1000 ms. --watch polls until Ctrl+C. Read-only, like everything in the hardware layer.
/// </summary>
internal static class Program
{
    private sealed record Options(int Polls, TimeSpan Interval, bool Watch, bool Json, string Language);

    private static async Task<int> Main(string[] args)
    {
        Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        if (Parse(args) is not { } options)
        {
            Console.Error.WriteLine("Usage: NoiseTrace.HwProbe [--polls N] [--interval MS] [--watch] [--json] [--lang en|zh-CN]");
            return 2;
        }

        var text = new JsonLocalizer(options.Language)
            .RegisterAssembly(typeof(HardwareMonitor).Assembly)
            .RegisterAssembly(typeof(WindowsHardware).Assembly);

        using var cancel = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            cancel.Cancel();
        };

        await using var monitor = WindowsHardware.CreateMonitor();
        var timer = Stopwatch.StartNew();
        await monitor.InitializeAsync(cancel.Token);
        var discovery = timer.Elapsed;

        var samples = new List<TelemetrySample>();
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        monitor.SampleAvailable += sample =>
        {
            lock (samples)
            {
                if (!options.Watch && samples.Count >= options.Polls) return;
                samples.Add(sample);
                if (options.Watch)
                {
                    PrintLive(monitor, sample);
                    samples.Clear();
                }
                else if (samples.Count == options.Polls)
                {
                    done.TrySetResult();
                }
            }
        };
        monitor.PowerEventOccurred += e =>
        {
            if (!options.Json) Console.WriteLine($"[{e.Time,8:0.00} s] power event: {e.Kind}");
        };

        if (!options.Json) PrintOverview(monitor, text, discovery);
        var cpuBefore = Process.GetCurrentProcess().TotalProcessorTime;
        timer.Restart();
        await monitor.StartAsync(options.Interval, cancel.Token);
        try
        {
            await (options.Watch ? Task.Delay(Timeout.Infinite, cancel.Token) : done.Task.WaitAsync(cancel.Token));
        }
        catch (OperationCanceledException)
        {
            // Ctrl+C: stop cleanly and print what was collected.
        }
        await monitor.StopAsync();
        var cpuShare = (Process.GetCurrentProcess().TotalProcessorTime - cpuBefore).TotalSeconds / timer.Elapsed.TotalSeconds * 100;

        if (options.Json) PrintJson(monitor, text, samples, discovery);
        else PrintResults(monitor, samples, cpuShare);
        return 0;
    }

    private static Options? Parse(string[] args)
    {
        var options = new Options(5, HardwareMonitorOptions.StandardInterval, false, false, "en");
        for (var i = 0; i < args.Length; i++)
        {
            var value = i + 1 < args.Length ? args[i + 1] : "";
            switch (args[i])
            {
                case "--watch":
                    options = options with { Watch = true };
                    break;
                case "--json":
                    options = options with { Json = true };
                    break;
                case "--polls" when int.TryParse(value, out var polls) && polls > 0:
                    options = options with { Polls = polls };
                    i++;
                    break;
                case "--interval" when int.TryParse(value, out var ms) && ms > 0:
                    options = options with { Interval = TimeSpan.FromMilliseconds(ms) };
                    i++;
                    break;
                case "--lang" when value.Length > 0:
                    options = options with { Language = value };
                    i++;
                    break;
                default:
                    return null;
            }
        }
        return options is { Watch: true, Json: true } ? null : options;
    }

    private static void PrintOverview(HardwareMonitor monitor, ILocalizer text, TimeSpan discovery)
    {
        var machine = monitor.Machine;
        var driver = PawnIoDetector.Detect();
        Console.WriteLine("MACHINE");
        Line("CPU", machine.CpuName);
        Line("GPU", string.Join(", ", machine.GpuNames));
        Line("Motherboard", machine.MotherboardName);
        Line("System", $"{machine.SystemManufacturer ?? "?"} / {machine.SystemModel ?? "?"}");
        Line("OS", machine.OsDescription);
        Line("Memory", machine.TotalMemoryMegabytes is { } mb ? $"{mb} MB" : null);
        Line("Battery", machine.HasBattery ? "yes" : "no");
        Line("Virtual machine", machine.IsVirtualMachine ? "yes" : "no");
        Line("Elevated", monitor.IsElevated ? "yes" : "no");
        Line("PawnIO", driver.State + (driver.Version is null ? "" : $" ({driver.Version}, error {driver.Win32Error})"));
        Line("Discovery", $"{discovery.TotalMilliseconds:0} ms");

        Console.WriteLine();
        Console.WriteLine("PROVIDERS");
        Table(
            ["provider", "available", "sensors", "init ms", "detail"],
            monitor.Providers.Zip(monitor.GetDiagnostics(), (status, diagnostics) => (string[])
            [
                status.Provider, status.Available ? "yes" : "no", $"{diagnostics.PublishedSensorCount} of {diagnostics.SensorCount}",
                diagnostics.InitializeMilliseconds.ToString("0"), text.Resolve(HardwareText.Detail(status.Detail)),
            ]));

        Console.WriteLine();
        Console.WriteLine($"NOT AVAILABLE ({monitor.Unavailable.Count})");
        Table(
            ["reading", "reason", "detail"],
            monitor.Unavailable.Select(u => (string[])
            [
                text.Resolve(HardwareText.Role(u.Role)), text.Resolve(HardwareText.Reason(u.Reason)), text.Resolve(HardwareText.Detail(u.Detail)),
            ]));
        Console.WriteLine();

        static void Line(string label, string? value) => Console.WriteLine($"  {label,-16} {value ?? "unknown"}");
    }

    private static void PrintResults(HardwareMonitor monitor, List<TelemetrySample> samples, double cpuShare)
    {
        var sensors = monitor.Sensors;
        Console.WriteLine($"READINGS ({sensors.Count} sensors, {samples.Count} polls at {monitor.Interval.TotalMilliseconds:0} ms; '-' = no reading)");
        var header = new List<string> { "id", "role", "unit", "avg s" };
        header.AddRange(samples.Select(s => $"t={s.Time - samples[0].Time:0.00}"));
        Table([.. header], sensors.Select((sensor, i) =>
        {
            var row = new List<string>
            {
                sensor.Id, sensor.Role == SensorRole.None ? "" : sensor.Role.ToString(), sensor.Unit,
                sensor.AveragingWindowSeconds?.ToString("0.##") ?? "",
            };
            row.AddRange(samples.Select(s => Number(s.Values[i])));
            return row.ToArray();
        }));

        Console.WriteLine();
        Console.WriteLine("TIMING");
        Table(["provider", "state", "polls", "last ms", "max ms", "failures", "timeouts"], monitor.GetDiagnostics().Select(d => (string[])
        [
            d.Provider, d.State.ToString(), d.PollCount.ToString(), d.LastPollMilliseconds.ToString("0.0"), d.MaxPollMilliseconds.ToString("0.0"),
            d.FailureCount.ToString(), d.TimeoutCount.ToString(),
        ]));
        Console.WriteLine($"  missed ticks: {monitor.MissedTicks}; CPU time used by this process while polling: {cpuShare:0.0} % of one core");
    }

    private static void PrintLive(HardwareMonitor monitor, TelemetrySample sample)
    {
        var parts = monitor.Sensors.Select((s, i) => (Sensor: s, Value: sample.Values[i]))
            .Where(p => p.Sensor.Role != SensorRole.None && p.Sensor.Kind != SensorKind.State)
            .Select(p => $"{p.Sensor.Role}={Number(p.Value)}{p.Sensor.Unit}");
        Console.WriteLine($"[{sample.Time,8:0.00} s] {string.Join("  ", parts)}");
    }

    private static void PrintJson(HardwareMonitor monitor, ILocalizer text, List<TelemetrySample> samples, TimeSpan discovery)
    {
        var json = new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            Converters = { new JsonStringEnumConverter() },
            NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
        };
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            monitor.Machine,
            monitor.IsElevated,
            PawnIo = PawnIoDetector.Detect(),
            DiscoveryMilliseconds = Math.Round(discovery.TotalMilliseconds),
            monitor.Providers,
            Diagnostics = monitor.GetDiagnostics(),
            Unavailable = monitor.Unavailable.Select(u => new { u.Role, u.Hardware, u.Reason, Text = text.Resolve(HardwareText.Detail(u.Detail)) }),
            monitor.Sensors,
            // JSON has no NaN; a missing reading is null.
            Samples = samples.Select(s => new { s.Time, Values = s.Values.Select(v => float.IsNaN(v) ? (float?)null : v) }),
        }, json));
    }

    private static string Number(float value) =>
        float.IsNaN(value) ? "-" : Math.Abs(value) >= 1000 ? value.ToString("0") : value.ToString("0.0#");

    /// <summary>Prints rows with aligned columns; a column that holds only numbers is right-aligned.</summary>
    private static void Table(string[] header, IEnumerable<string[]> rows)
    {
        var all = new List<string[]> { header };
        all.AddRange(rows);
        var widths = header.Select((name, c) => all.Max(r => Width(r[c]))).ToArray();
        var numeric = header.Select((name, c) => all.Skip(1).All(r => r[c].Length == 0 || r[c] == "-" || double.TryParse(r[c], NumberStyles.Float, CultureInfo.InvariantCulture, out _))).ToArray();
        for (var r = 0; r < all.Count; r++)
        {
            var cells = all[r].Select((cell, c) =>
            {
                var padding = new string(' ', widths[c] - Width(cell));
                return numeric[c] ? padding + cell : cell + padding;
            });
            Console.WriteLine(("  " + string.Join("  ", cells)).TrimEnd());
            if (r == 0) Console.WriteLine("  " + string.Join("  ", widths.Select(w => new string('-', Math.Min(w, 60)))));
        }
    }
    /// <summary>Console width: CJK characters take two cells.</summary>
    private static int Width(string text) => text.Sum(c => c >= 0x2E80 && c <= 0xFFEF ? 2 : 1);
}
