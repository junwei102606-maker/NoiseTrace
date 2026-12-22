using System.Globalization;
using System.Runtime.Versioning;
using NoiseTrace.Audio.Wasapi;
using NoiseTrace.Core.Audio;
using NoiseTrace.MicProbe;

[assembly: SupportedOSPlatform("windows")]

CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
Console.OutputEncoding = System.Text.Encoding.UTF8;

switch (args.FirstOrDefault())
{
    case "list":
        return List();
    case "capture":
        if (CaptureArguments.TryParse(args.AsSpan(1), out var arguments, out var error)) return await CaptureCommand.RunAsync(arguments);
        Console.Error.WriteLine(error);
        return Usage();
    default:
        return Usage();
}

static int Usage()
{
    Console.Error.WriteLine("""
        micprobe list
            Shows every capture endpoint. Does not open any microphone.
        micprobe capture [--device <id>] [--seconds <n>] [--exclusive] [--rate <hz>] [--no-raw] [--channel <n>] [--wav <path>]
            Captures (default: 3 s from the default device) and prints format, level and timing statistics.
            Audio is written to disk only when --wav is given.
        micprobe capture --loopback [--seconds <n>]
            Checks the capture path without a microphone: records the default playback device while playing an inaudible
            tone and prints the same statistics. Nothing is stored.
        """);
    return 2;
}

static int List()
{
    using var service = new WasapiDeviceService();
    var clock = System.Diagnostics.Stopwatch.StartNew();
    var devices = service.GetDevices();
    Console.WriteLine($"Microphone access for desktop apps: {service.MicrophoneAccessAllowed}");
    Console.WriteLine($"{devices.Count} capture endpoint(s), enumerated in {clock.ElapsedMilliseconds} ms");
    foreach (var d in devices)
    {
        Console.WriteLine();
        Console.WriteLine(d.Name);
        Print("Id", d.Id);
        Print("Kind / origin", $"{d.Kind} / {d.Origin}");
        Print("Active", d.IsActive);
        Print("Default", $"{d.IsDefault} (communications: {d.IsDefaultCommunications})");
        Print("Mix format", d.MixFormat?.ToString() ?? "unknown");
        Print("Sample rates", d.SupportedSampleRates.Count == 0 ? "not probed" : string.Join(", ", d.SupportedSampleRates) + " Hz");
        Print("RAW supported", d.SupportsRawMode);
        Print("System effects", d.SystemEffectsEnabled);
        Print("Form factor", d.FormFactor ?? "unknown");
        Print("Interface", d.InterfaceName ?? "unknown");
    }

    return 0;

    static void Print(string label, object value) => Console.WriteLine($"  {label,-15}{value}");
}
