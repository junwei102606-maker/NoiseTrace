using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace NoiseTrace.Evaluation.Locked.Check;

/// <summary>Writes a rendered case to disk, for listening and for measuring it with other programs.</summary>
internal static class WaveFile
{
    public static void Write(string path, float[] x, int rate)
    {
        var head = new byte[44];
        "RIFF"u8.CopyTo(head);
        "WAVEfmt "u8.CopyTo(head.AsSpan(8));
        "data"u8.CopyTo(head.AsSpan(36));
        void Number(int at, int value) => BinaryPrimitives.WriteInt32LittleEndian(head.AsSpan(at), value);
        Number(4, 36 + 2 * x.Length);
        Number(16, 16);
        Number(20, 1 | 1 << 16);
        Number(24, rate);
        Number(28, 2 * rate);
        Number(32, 2 | 16 << 16);
        Number(40, 2 * x.Length);
        using var file = File.Create(path);
        file.Write(head);
        file.Write(MemoryMarshal.AsBytes<short>(Array.ConvertAll(x, v => (short)Math.Clamp(Math.Round(v * 32767), -32768, 32767))));
    }
}
