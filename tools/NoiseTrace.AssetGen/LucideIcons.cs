using System.Globalization;
using System.Text;

namespace NoiseTrace.AssetGen;

/// <summary>
/// Converts <c>lucide-icons.txt</c> (SVG primitives on the 24 px Lucide grid) into the App's
/// <c>Theme/Icons.axaml</c> resource dictionary: one <c>StreamGeometry</c> per icon, keyed <c>Icon.&lt;name&gt;</c>.
/// Circles, rounded rectangles and lines are rewritten as path data so each icon is a single geometry.
/// </summary>
internal static class LucideIcons
{
    public static void Generate(string repositoryRoot)
    {
        var source = Path.Combine(repositoryRoot, "tools", "NoiseTrace.AssetGen", "lucide-icons.txt");
        var target = Path.Combine(repositoryRoot, "src", "NoiseTrace.App", "Theme", "Icons.axaml");
        Console.WriteLine("Icons:");

        var names = new HashSet<string>(StringComparer.Ordinal);
        var xaml = new StringBuilder();
        xaml.AppendLine("<ResourceDictionary xmlns=\"https://github.com/avaloniaui\"");
        xaml.AppendLine("                    xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\">");
        xaml.AppendLine("  <!--");
        xaml.AppendLine("    GENERATED FILE. Do not edit by hand: edit tools/NoiseTrace.AssetGen/lucide-icons.txt and run the");
        xaml.AppendLine("    AssetGen tool (command \"icons\").");
        xaml.AppendLine();
        xaml.AppendLine("    Icon geometry: Lucide (https://lucide.dev), ISC licence; see Assets/Licenses/Lucide-LICENSE.txt.");
        xaml.AppendLine("    All geometries live on a 24 x 24 grid and are meant to be stroked (round caps and joins), not filled.");
        xaml.AppendLine("    Use them through the Icon control:  <c:Icon Data=\"{StaticResource Icon.play}\" />");
        xaml.AppendLine("  -->");

        var lineNumber = 0;
        foreach (var raw in File.ReadLines(source))
        {
            lineNumber++;
            var line = raw.Trim();
            if (line.Length == 0) continue;
            if (line.StartsWith('#'))
            {
                if (line.StartsWith("# ---", StringComparison.Ordinal))
                    xaml.AppendLine().AppendLine($"  <!-- {line.Trim('#', ' ', '-')} -->");
                continue;
            }

            var parts = line.Split('|');
            if (parts.Length != 3) throw new FormatException($"lucide-icons.txt line {lineNumber}: expected 'name | lucide name | elements'.");
            var name = parts[0].Trim();
            if (!names.Add(name)) throw new FormatException($"lucide-icons.txt line {lineNumber}: duplicate icon '{name}'.");

            var data = new StringBuilder();
            foreach (var element in parts[2].Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (data.Length > 0) data.Append(' ');
                data.Append(ToPathData(element, lineNumber));
            }
            xaml.AppendLine($"  <StreamGeometry x:Key=\"Icon.{name}\">{data}</StreamGeometry>");
        }

        xaml.AppendLine("</ResourceDictionary>");
        Program.WriteIfChanged(target, xaml.ToString());
        Console.WriteLine($"  {names.Count} icons");
    }

    private static string ToPathData(string element, int lineNumber)
    {
        var kind = element[0];
        var body = element[1..].Trim();
        switch (kind)
        {
            case 'p':
                // In a path of its own the first "m" is absolute; joined to others it would continue where the last one ended.
                return System.Text.RegularExpressions.Regex.Replace(body, @"^m\s*(-?[\d.]+)[\s,]*(-?[\d.]+)\s*(?=([-\d.])?)",
                    m => $"M{m.Groups[1].Value} {m.Groups[2].Value}{(m.Groups[3].Success ? "l" : "")}");
            case 'c':
            {
                var v = Numbers(body, 3, lineNumber);
                double cx = v[0], cy = v[1], r = v[2];
                return $"M{F(cx - r)} {F(cy)}a{F(r)} {F(r)} 0 1 0 {F(2 * r)} 0a{F(r)} {F(r)} 0 1 0 {F(-2 * r)} 0z";
            }
            case 'r':
            {
                var v = Numbers(body, 5, lineNumber);
                double x = v[0], y = v[1], w = v[2], h = v[3], rx = Math.Min(v[4], Math.Min(v[2], v[3]) / 2);
                if (rx <= 0) return $"M{F(x)} {F(y)}h{F(w)}v{F(h)}h{F(-w)}z";
                var arc = $"a{F(rx)} {F(rx)} 0 0 1 ";
                return $"M{F(x + rx)} {F(y)}h{F(w - 2 * rx)}{arc}{F(rx)} {F(rx)}v{F(h - 2 * rx)}{arc}{F(-rx)} {F(rx)}" +
                       $"h{F(-(w - 2 * rx))}{arc}{F(-rx)} {F(-rx)}v{F(-(h - 2 * rx))}{arc}{F(rx)} {F(-rx)}z";
            }
            case 'l':
            {
                var v = Numbers(body, 4, lineNumber);
                return $"M{F(v[0])} {F(v[1])}L{F(v[2])} {F(v[3])}";
            }
            default:
                throw new FormatException($"lucide-icons.txt line {lineNumber}: unknown element kind '{kind}'.");
        }
    }

    private static double[] Numbers(string text, int count, int lineNumber)
    {
        var tokens = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length != count)
            throw new FormatException($"lucide-icons.txt line {lineNumber}: expected {count} numbers, found {tokens.Length}.");
        return Array.ConvertAll(tokens, t => double.Parse(t, CultureInfo.InvariantCulture));
    }

    private static string F(double value) => Program.F(value);
}
