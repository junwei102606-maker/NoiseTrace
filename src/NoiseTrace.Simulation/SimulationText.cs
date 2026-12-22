using NoiseTrace.Core.Localization;

namespace NoiseTrace.Simulation;

/// <summary>Localisation keys of this module (tables <c>Strings/simulation.*.json</c>).</summary>
public static class SimulationText
{
    private static readonly Lazy<ILocalizer> English = new(() => new JsonLocalizer().RegisterAssembly(typeof(SimulationText).Assembly));

    /// <summary>Name of a workload, for the Demo Mode controls.</summary>
    public static LocalizedText Workload(Workload workload) => new("simulation.workload." + workload);

    /// <summary>Name of a kind of microphone processing.</summary>
    public static LocalizedText Processing(MicrophoneProcessing processing) => new("simulation.processing." + processing);

    /// <summary>Name of a kind of virtual PC.</summary>
    public static LocalizedText Device(VirtualDevice device) => new("simulation.device." + device);

    internal static DeviceNames Names(ILocalizer? localizer)
    {
        string Get(string key) => localizer is not null && localizer.HasKey(key) ? localizer.Get(key) : English.Value.Get(key);
        return new DeviceNames(
            Get("simulation.hardware.microphone"), Get("simulation.hardware.cpu"), Get("simulation.hardware.gpu"),
            Get("simulation.hardware.board"), Get("simulation.hardware.memory"), Get("simulation.hardware.disk"),
            Get("simulation.hardware.battery"), Get("simulation.hardware.system"));
    }
}
