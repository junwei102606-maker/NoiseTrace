using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NoiseTrace.Core.Hardware;

namespace NoiseTrace.Hardware.Windows;

/// <summary>Entry point: builds the hardware monitor for this PC.</summary>
public static class WindowsHardware
{
    /// <summary>
    /// Creates a monitor with all Windows providers. Cheap: nothing is opened before
    /// <see cref="IHardwareMonitor.InitializeAsync"/>. Dispose the monitor when done.
    /// </summary>
    /// <param name="loggerFactory">Optional logging.</param>
    /// <param name="options">
    /// Optional timing settings. Elevation, machine description and power events are filled in here unless the
    /// caller provides its own.
    /// </param>
    /// <param name="more">Providers of other modules, for example the output meter of Windows.</param>
    public static HardwareMonitor CreateMonitor(ILoggerFactory? loggerFactory = null, HardwareMonitorOptions? options = null, IReadOnlyList<ITelemetryProvider>? more = null)
    {
        var factory = loggerFactory ?? NullLoggerFactory.Instance;
        options ??= new HardwareMonitorOptions();
        options = options with
        {
            IsElevated = ElevationInfo.IsElevated,
            MachineInfoFactory = options.MachineInfoFactory ?? MachineInfoReader.Read,
            PowerEventSource = options.PowerEventSource ?? new WindowsPowerEventSource(factory.CreateLogger<WindowsPowerEventSource>()),
        };

        // Order is priority: the vendor interfaces come before the vendor-neutral Windows counters.
        ITelemetryProvider[] providers =
        [
            new LhmTelemetryProvider(factory.CreateLogger<LhmTelemetryProvider>()),
            new NvmlTelemetryProvider(),
            new PdhTelemetryProvider(factory.CreateLogger<PdhTelemetryProvider>()),
            new MemoryTelemetryProvider(),
            new PowerTelemetryProvider(),
            new RtssTelemetryProvider(),
            .. more ?? [],
        ];
        return new HardwareMonitor(providers, options, factory.CreateLogger<HardwareMonitor>());
    }
}
