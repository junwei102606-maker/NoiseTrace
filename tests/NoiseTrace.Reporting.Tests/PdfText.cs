using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace NoiseTrace.Reporting.Tests;

/// <summary>
/// Reads the text of a finished PDF the way a viewer's search does: content streams are decompressed and glyph numbers
/// are translated through the fonts' ToUnicode tables. Covers what SkiaSharp writes, nothing more.
/// </summary>
internal sealed partial class PdfText
{
    private readonly Dictionary<int, (string Dictionary, byte[] Stream)> _objects = [];

    public PdfText(byte[] pdf)
    {
        // Latin-1 keeps every byte as one character, so positions in the string are positions in the file.
        var raw = Encoding.Latin1.GetString(pdf);
        Raw = raw;
        foreach (Match match in ObjectRegex().Matches(raw))
        {
            var start = match.Index + match.Length;
            var stream = raw.IndexOf("stream", start, StringComparison.Ordinal);
            var end = raw.IndexOf("endobj", start, StringComparison.Ordinal);
            if (stream >= 0 && stream < end)
            {
                var dictionary = raw[start..stream];
                var from = stream + (raw[stream + 6] == '\r' ? 8 : 7);
                var data = pdf.AsSpan(from, int.Parse(LengthRegex().Match(dictionary).Groups[1].Value, CultureInfo.InvariantCulture)).ToArray();
                if (dictionary.Contains("/FlateDecode") && !dictionary.Contains("/Subtype /Image")) data = Inflate(data);
                _objects[int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture)] = (dictionary, data);
            }
            else
            {
                _objects[int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture)] = (raw[start..end], []);
            }
        }

        foreach (var (_, (dictionary, _)) in _objects.OrderBy(o => o.Key))
        {
            if (!PageRegex().IsMatch(dictionary)) continue;
            Pages.Add(ReadPage(dictionary));
        }
    }

    public string Raw { get; }

    /// <summary>Text of each page, runs separated by line feeds.</summary>
    public List<string> Pages { get; } = [];

    public string All => string.Join('\n', Pages);

    /// <summary>Title, subject and other document information, decoded.</summary>
    public string Information
    {
        get
        {
            var text = new StringBuilder();
            foreach (Match match in HexStringRegex().Matches(Raw))
            {
                var bytes = Convert.FromHexString(match.Groups[1].Value);
                text.Append(bytes.Length > 2 && bytes[0] == 0xFE ? Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2) : Encoding.Latin1.GetString(bytes)).Append('\n');
            }
            foreach (Match match in LiteralStringRegex().Matches(Raw)) text.Append(match.Groups[1].Value).Append('\n');
            return text.ToString();
        }
    }

    public int EmbeddedFonts => _objects.Values.Count(o => o.Dictionary.Contains("/FontFile2"));

    private string ReadPage(string page)
    {
        var resources = page;
        if (ResourcesReferenceRegex().Match(page) is { Success: true } reference) resources = _objects[Number(reference)].Dictionary;
        var fonts = new Dictionary<string, Dictionary<int, string>>();
        foreach (Match match in FontRegex().Matches(resources))
        {
            var font = _objects[int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture)].Dictionary;
            if (ToUnicodeRegex().Match(font) is { Success: true } map) fonts[match.Groups[1].Value] = ReadMap(Encoding.Latin1.GetString(_objects[Number(map)].Stream));
        }

        var content = Encoding.Latin1.GetString(_objects[Number(ContentsRegex().Match(page))].Stream);
        var text = new StringBuilder();
        var current = new Dictionary<int, string>();
        foreach (Match match in OperatorRegex().Matches(content))
        {
            if (match.Groups["font"].Success)
            {
                current = fonts.GetValueOrDefault(match.Groups["font"].Value) ?? [];
                continue;
            }
            var hex = match.Groups["hex"].Value;
            for (var i = 0; i + 4 <= hex.Length; i += 4)
                text.Append(current.GetValueOrDefault(int.Parse(hex.AsSpan(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture), "\uFFFD"));
            text.Append('\n');
        }
        return text.ToString();
    }

    private static Dictionary<int, string> ReadMap(string cmap)
    {
        static int Hex(string value) => int.Parse(value, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        static string Unicode(string hex) => Encoding.BigEndianUnicode.GetString(Convert.FromHexString(hex));
        var map = new Dictionary<int, string>();
        foreach (Match block in CharBlockRegex().Matches(cmap))
            foreach (Match pair in PairRegex().Matches(block.Groups[1].Value)) map[Hex(pair.Groups[1].Value)] = Unicode(pair.Groups[2].Value);
        foreach (Match block in RangeBlockRegex().Matches(cmap))
            foreach (Match range in TripleRegex().Matches(block.Groups[1].Value))
                for (int glyph = Hex(range.Groups[1].Value), i = 0; glyph + i <= Hex(range.Groups[2].Value); i++)
                    map[glyph + i] = char.ConvertFromUtf32(Hex(range.Groups[3].Value) + i);
        return map;
    }

    private static int Number(Match match) => int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);

    private static byte[] Inflate(byte[] data)
    {
        using var zlib = new ZLibStream(new MemoryStream(data), CompressionMode.Decompress);
        using var result = new MemoryStream();
        zlib.CopyTo(result);
        return result.ToArray();
    }

    [GeneratedRegex(@"(?<![0-9])([0-9]+) 0 obj\b")] private static partial Regex ObjectRegex();
    [GeneratedRegex(@"/Length ([0-9]+)")] private static partial Regex LengthRegex();
    [GeneratedRegex(@"/Type /Page\b(?!s)")] private static partial Regex PageRegex();
    [GeneratedRegex(@"/Resources ([0-9]+) 0 R")] private static partial Regex ResourcesReferenceRegex();
    [GeneratedRegex(@"/Contents ([0-9]+) 0 R")] private static partial Regex ContentsRegex();
    [GeneratedRegex(@"/(F[0-9]+) ([0-9]+) 0 R")] private static partial Regex FontRegex();
    [GeneratedRegex(@"/ToUnicode ([0-9]+) 0 R")] private static partial Regex ToUnicodeRegex();
    [GeneratedRegex(@"/(?<font>F[0-9]+) [0-9.]+ Tf|<(?<hex>[0-9A-Fa-f]+)>")] private static partial Regex OperatorRegex();
    [GeneratedRegex(@"beginbfchar(.*?)endbfchar", RegexOptions.Singleline)] private static partial Regex CharBlockRegex();
    [GeneratedRegex(@"beginbfrange(.*?)endbfrange", RegexOptions.Singleline)] private static partial Regex RangeBlockRegex();
    [GeneratedRegex(@"<([0-9A-Fa-f]+)> <([0-9A-Fa-f]+)>")] private static partial Regex PairRegex();
    [GeneratedRegex(@"<([0-9A-Fa-f]+)> <([0-9A-Fa-f]+)> <([0-9A-Fa-f]+)>")] private static partial Regex TripleRegex();
    [GeneratedRegex(@"/(?:Title|Subject|Creator|Producer|Author|Keywords) ?<([0-9A-Fa-f\s]+)>")] private static partial Regex HexStringRegex();
    [GeneratedRegex(@"/(?:Title|Subject|Creator|Producer|Author|Keywords) ?\(((?:[^()\\]|\\.)*)\)")] private static partial Regex LiteralStringRegex();
}
