using System.Globalization;

namespace NoiseTrace.AssetGen;

/// <summary>
/// Developer tool that regenerates NoiseTrace's brand assets and icon dictionary. It only writes inside the
/// repository (<c>assets/brand</c>, <c>src/NoiseTrace.App/Assets</c>, <c>src/NoiseTrace.App/Theme/Icons.axaml</c>).
/// </summary>
internal static class Program
{
    public static int Main(string[] args)
    {
        try
        {
            CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
            var command = args.Length > 0 && !args[0].StartsWith('-') ? args[0].ToLowerInvariant() : "all";
            var root = Option(args, "--root") ?? FindRepositoryRoot();
            var preview = Option(args, "--preview");

            switch (command)
            {
                case "all":
                    BrandAssets.Generate(root, preview);
                    LucideIcons.Generate(root);
                    break;
                case "brand":
                    BrandAssets.Generate(root, preview);
                    break;
                case "icons":
                    LucideIcons.Generate(root);
                    break;
                default:
                    Console.Error.WriteLine($"Unknown command '{command}'. Use: all | brand | icons [--root <repo>] [--preview <file.png>]");
                    return 2;
            }
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("AssetGen failed: " + ex);
            return 1;
        }
    }

    private static string? Option(string[] args, string name)
    {
        var index = Array.IndexOf(args, name);
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }

    private static string FindRepositoryRoot()
    {
        foreach (var start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            for (var dir = new DirectoryInfo(start); dir is not null; dir = dir.Parent)
                if (File.Exists(Path.Combine(dir.FullName, "NoiseTrace.slnx")))
                    return dir.FullName;
        }
        throw new InvalidOperationException("Could not find the repository root (NoiseTrace.slnx). Pass --root <dir>.");
    }

    /// <summary>Writes a file only when its content changed, so regenerating does not touch timestamps needlessly.</summary>
    public static void WriteIfChanged(string path, byte[] content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (File.Exists(path) && File.ReadAllBytes(path).AsSpan().SequenceEqual(content))
        {
            Console.WriteLine($"  unchanged  {path}");
            return;
        }
        File.WriteAllBytes(path, content);
        Console.WriteLine($"  wrote      {path} ({content.Length:N0} bytes)");
    }

    public static void WriteIfChanged(string path, string text) =>
        WriteIfChanged(path, new System.Text.UTF8Encoding(false).GetBytes(text.ReplaceLineEndings("\r\n")));

    public static string F(double value) => Math.Round(value, 3).ToString("0.###", CultureInfo.InvariantCulture);
}
