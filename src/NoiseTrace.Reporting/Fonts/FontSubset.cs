using System.Buffers.Binary;
using SkiaSharp;

namespace NoiseTrace.Reporting.Fonts;

/// <summary>
/// Cuts a TrueType font down to the characters a document uses. SkiaSharp embeds the complete font file in a PDF,
/// which is about 20 MB for a Chinese system font; with this step it is a few dozen kilobytes.
/// <para>Glyph numbers stay the same: outlines and widths of unused glyphs are emptied, so every other table keeps
/// its meaning. Written from the OpenType specification (tables head, hhea, hmtx, maxp, loca, glyf, cmap).</para>
/// </summary>
internal static class FontSubset
{
    private const ushort NoSubsetting = 0x0100; // OS/2 fsType: the licence asks for complete embedding

    /// <summary>
    /// A typeface with only the given characters, or null when the font cannot be reduced (not TrueType outlines, a
    /// variable font, subsetting not permitted, damaged tables). The caller then uses the original typeface.
    /// </summary>
    public static SKTypeface? Create(SKTypeface source, IReadOnlyCollection<int> codePoints)
    {
        try
        {
            if (Build(source, codePoints) is not { } bytes) return null;
            using var data = SKData.CreateCopy(bytes);
            var subset = SKTypeface.FromData(data);
            if (subset is null) return null;
            foreach (var codePoint in codePoints)
            {
                if (subset.GetGlyph(codePoint) == source.GetGlyph(codePoint)) continue;
                subset.Dispose();
                return null;
            }
            return subset;
        }
        catch (Exception e) when (e is ArgumentException or IndexOutOfRangeException or OverflowException)
        {
            return null; // a table is shorter than it claims to be
        }
    }

    internal static byte[]? Build(SKTypeface source, IReadOnlyCollection<int> codePoints)
    {
        byte[]? Table(string tag) => source.TryGetTableData(Tag(tag), out var data) && data.Length > 0 ? data : null;

        if (Table("fvar") is not null) return null;
        if (Table("head") is not { } head || Table("hhea") is not { } hhea || Table("maxp") is not { } maxp || Table("hmtx") is not { } hmtx ||
            Table("loca") is not { } loca || Table("glyf") is not { } glyf) return null;
        var os2 = Table("OS/2");
        if (os2 is not null && (U16(os2, 8) & NoSubsetting) != 0) return null;

        var glyphCount = U16(maxp, 4);
        var longOffsets = U16(head, 50) != 0;
        int Offset(int glyph) => longOffsets ? checked((int)U32(loca, glyph * 4)) : U16(loca, glyph * 2) * 2;

        // Characters, and the parts of composite glyphs.
        var mapping = new SortedDictionary<int, ushort>();
        var used = new SortedSet<int> { 0 };
        var pending = new Stack<int>();
        foreach (var codePoint in codePoints)
        {
            var glyph = source.GetGlyph(codePoint);
            if (glyph == 0 || glyph >= glyphCount) continue;
            mapping[codePoint] = glyph;
            if (used.Add(glyph)) pending.Push(glyph);
        }
        pending.Push(0);
        while (pending.TryPop(out var glyph))
        {
            var start = Offset(glyph);
            var end = Offset(glyph + 1);
            if (end - start < 10 || (short)U16(glyf, start) >= 0) continue;
            foreach (var part in Components(glyf, start + 10))
                if (part < glyphCount && used.Add(part)) pending.Push(part);
        }

        var newGlyf = new MemoryStream();
        var newLoca = new byte[(glyphCount + 1) * 4];
        for (var glyph = 0; glyph < glyphCount; glyph++)
        {
            WriteU32(newLoca, glyph * 4, (uint)newGlyf.Length);
            if (!used.Contains(glyph)) continue;
            newGlyf.Write(glyf, Offset(glyph), Offset(glyph + 1) - Offset(glyph));
            while (newGlyf.Length % 4 != 0) newGlyf.WriteByte(0);
        }
        WriteU32(newLoca, glyphCount * 4, (uint)newGlyf.Length);

        // Widths: the last full entry also applies to all glyphs after it and therefore stays.
        var fullEntries = U16(hhea, 34);
        var newHmtx = (byte[])hmtx.Clone();
        for (var glyph = 0; glyph < glyphCount; glyph++)
        {
            if (used.Contains(glyph) || glyph == fullEntries - 1) continue;
            if (glyph < fullEntries) newHmtx.AsSpan(glyph * 4, 4).Clear();
            else newHmtx.AsSpan(fullEntries * 4 + (glyph - fullEntries) * 2, 2).Clear();
        }

        var newHead = (byte[])head.Clone();
        newHead[50] = 0;
        newHead[51] = 1; // 32-bit offsets in loca
        WriteU32(newHead, 8, 0); // checkSumAdjustment, filled in by Assemble

        var tables = new SortedDictionary<string, byte[]>(StringComparer.Ordinal)
        {
            ["cmap"] = CharacterMap(mapping), ["glyf"] = newGlyf.ToArray(), ["head"] = newHead, ["hhea"] = hhea, ["hmtx"] = newHmtx,
            ["loca"] = newLoca, ["maxp"] = maxp,
        };
        if (Table("post") is { Length: >= 32 } post)
        {
            var shortPost = post[..32];
            WriteU32(shortPost, 0, 0x00030000); // version 3: no glyph names
            tables["post"] = shortPost;
        }
        if (os2 is not null) tables["OS/2"] = os2;
        foreach (var tag in (string[])["name", "cvt ", "fpgm", "prep"])
            if (Table(tag) is { } data) tables[tag] = data;
        return Assemble(tables);
    }

    private static IEnumerable<int> Components(byte[] glyf, int position)
    {
        while (true)
        {
            var flags = U16(glyf, position);
            yield return U16(glyf, position + 2);
            position += 4 + ((flags & 0x0001) != 0 ? 4 : 2);                                             // words or bytes as arguments
            position += (flags & 0x0008) != 0 ? 2 : (flags & 0x0040) != 0 ? 4 : (flags & 0x0080) != 0 ? 8 : 0; // scale, x and y scale, 2 x 2
            if ((flags & 0x0020) == 0) yield break;                                                       // no more components
        }
    }

    /// <summary>Format 4 for the basic plane and format 12 for everything.</summary>
    private static byte[] CharacterMap(SortedDictionary<int, ushort> mapping)
    {
        static List<(int First, int Last, int Glyph)> Runs(IEnumerable<KeyValuePair<int, ushort>> pairs)
        {
            var runs = new List<(int First, int Last, int Glyph)>();
            foreach (var (codePoint, glyph) in pairs)
            {
                if (runs.Count > 0 && runs[^1].Last == codePoint - 1 && runs[^1].Glyph + codePoint - runs[^1].First == glyph)
                    runs[^1] = runs[^1] with { Last = codePoint };
                else runs.Add((codePoint, codePoint, glyph));
            }
            return runs;
        }

        var basic = Runs(mapping.Where(m => m.Key < 0xFFFF));
        basic.Add((0xFFFF, 0xFFFF, 0)); // required final segment
        var all = Runs(mapping);

        var segments = basic.Count;
        var format4 = new byte[16 + segments * 8];
        WriteU16(format4, 0, 4);
        WriteU16(format4, 2, format4.Length);
        WriteU16(format4, 6, segments * 2);
        var power = (int)Math.Log2(segments);
        WriteU16(format4, 8, 2 << power);
        WriteU16(format4, 10, power);
        WriteU16(format4, 12, segments * 2 - (2 << power));
        for (var i = 0; i < segments; i++)
        {
            WriteU16(format4, 14 + i * 2, basic[i].Last);
            WriteU16(format4, 16 + segments * 2 + i * 2, basic[i].First);
            WriteU16(format4, 16 + segments * 4 + i * 2, (basic[i].Glyph - basic[i].First) & 0xFFFF);
        }

        var format12 = new byte[16 + all.Count * 12];
        WriteU16(format12, 0, 12);
        WriteU32(format12, 4, (uint)format12.Length);
        WriteU32(format12, 12, (uint)all.Count);
        for (var i = 0; i < all.Count; i++)
        {
            WriteU32(format12, 16 + i * 12, (uint)all[i].First);
            WriteU32(format12, 20 + i * 12, (uint)all[i].Last);
            WriteU32(format12, 24 + i * 12, (uint)all[i].Glyph);
        }

        var header = new byte[20];
        WriteU16(header, 2, 2);
        WriteU16(header, 4, 3); // Windows, basic plane
        WriteU16(header, 6, 1);
        WriteU32(header, 8, 20);
        WriteU16(header, 12, 3); // Windows, all planes
        WriteU16(header, 14, 10);
        WriteU32(header, 16, (uint)(20 + format4.Length));
        return [.. header, .. format4, .. format12];
    }

    private static byte[] Assemble(SortedDictionary<string, byte[]> tables)
    {
        var count = tables.Count;
        var size = 12 + count * 16 + tables.Values.Sum(t => Padded(t.Length));
        var font = new byte[size];
        var power = (int)Math.Log2(count);
        WriteU32(font, 0, 0x00010000);
        WriteU16(font, 4, count);
        WriteU16(font, 6, 16 << power);
        WriteU16(font, 8, power);
        WriteU16(font, 10, count * 16 - (16 << power));

        var position = 12 + count * 16;
        var entry = 12;
        var headPosition = 0;
        foreach (var (tag, data) in tables)
        {
            if (tag == "head") headPosition = position;
            data.CopyTo(font, position);
            WriteU32(font, entry, Tag(tag));
            WriteU32(font, entry + 4, Checksum(font.AsSpan(position, Padded(data.Length))));
            WriteU32(font, entry + 8, (uint)position);
            WriteU32(font, entry + 12, (uint)data.Length);
            position += Padded(data.Length);
            entry += 16;
        }
        WriteU32(font, headPosition + 8, unchecked(0xB1B0AFBA - Checksum(font)));
        return font;
    }

    private static int Padded(int length) => (length + 3) & ~3;

    private static uint Checksum(ReadOnlySpan<byte> data)
    {
        uint sum = 0;
        for (var i = 0; i + 4 <= data.Length; i += 4) sum = unchecked(sum + BinaryPrimitives.ReadUInt32BigEndian(data[i..]));
        return sum;
    }

    private static uint Tag(string tag) => (uint)((tag[0] << 24) | (tag[1] << 16) | (tag[2] << 8) | tag[3]);

    private static ushort U16(byte[] data, int offset) => BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(offset));

    private static uint U32(byte[] data, int offset) => BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(offset));

    private static void WriteU16(byte[] data, int offset, int value) => BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(offset), (ushort)value);

    private static void WriteU32(byte[] data, int offset, uint value) => BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(offset), value);
}
