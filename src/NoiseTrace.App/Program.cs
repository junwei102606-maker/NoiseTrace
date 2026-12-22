using Avalonia;

namespace NoiseTrace.App;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // Developer option: render every page to PNG files without opening a window.
        var index = Array.IndexOf(args, "--screenshots");
        if (index >= 0 && index + 1 < args.Length) return DeveloperMode.Screenshots(args[index + 1], listen: args.Contains("--listen"),
                file: Array.IndexOf(args, "--play") is var play and >= 0 && play + 1 < args.Length ? args[play + 1] : null,
                demo: Array.IndexOf(args, "--demo") is var demo and >= 0 && demo + 1 < args.Length ? args[demo + 1] : null, tour: args.Contains("--tour"), frames: args.Contains("--frames"), validation: args.Contains("--validation"),
                import: Array.IndexOf(args, "--import") is var import and >= 0 ? [.. args.Skip(import + 1).TakeWhile(a => !a.StartsWith("--", StringComparison.Ordinal))] : []);

        // Developer option: long run with simulated data, printing resource use.
        index = Array.IndexOf(args, "--soak");
        if (index >= 0 && index + 2 < args.Length) return DeveloperMode.Soak(double.Parse(args[index + 1], System.Globalization.CultureInfo.InvariantCulture), args[index + 2]);

        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    private static readonly string[] OptionsWithValue = ["--demo", "--stats"];

    /// <summary>Existing files among the arguments that do not belong to an option.</summary>
    internal static IReadOnlyList<string> Files(string[] args) =>
        [.. args.Where((a, i) => !a.StartsWith('-') && (i == 0 || !OptionsWithValue.Contains(args[i - 1])) && File.Exists(a)).Select(Path.GetFullPath)];

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
