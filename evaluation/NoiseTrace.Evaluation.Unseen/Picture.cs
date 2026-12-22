using System.Buffers.Binary;
using System.IO.Compression;
using NoiseTrace.Core.Hardware;

namespace NoiseTrace.Evaluation.Unseen;

/// <summary>A spectrogram with the course of the most important readings under it, as a plain PNG. Only for looking at the cases by hand.</summary>
internal static class Picture
{
    private const int Width = 760, Sound = 300, Strip = 20;

    public static void Save(string path, CaseRecording c, string caption)
    {
        SensorRole[] shown = [SensorRole.CpuPower, SensorRole.GpuPower, SensorRole.CpuFanRpm, SensorRole.GpuFanRpm, SensorRole.CaseFanRpm, SensorRole.PumpRpm, SensorRole.DiskActivity, SensorRole.AcOnline, SensorRole.SystemPower];
        var rows = Enumerable.Range(0, c.Telemetry.Sensors.Count).Where(i => shown.Contains(c.Telemetry.Sensors[i].Role)).ToArray();
        var height = Sound + 6 + rows.Length * Strip;
        var pixels = new byte[Width * height * 3];
        const int n = 4096;
        var fft = new Fft(n);
        double seconds = c.Audio.Length / (double)c.SampleRate, top = Math.Min(20000, c.SampleRate / 2.0);
        var db = new double[Width, Sound];
        double[] re = new double[n], im = new double[n], sum = new double[n / 2 + 1];
        for (var x = 0; x < Width; x++)
        {
            Array.Clear(sum);
            for (var part = 0; part < 4; part++)
            {
                var start = (int)((x + part / 4.0) / Width * c.Audio.Length) - n / 2;
                for (var i = 0; i < n; i++)
                {
                    var at = start + i;
                    re[i] = at >= 0 && at < c.Audio.Length ? c.Audio[at] * (0.5 - 0.5 * Math.Cos(2 * Math.PI * i / n)) : 0;
                    im[i] = 0;
                }
                fft.Forward(re, im);
                for (var k = 0; k < sum.Length; k++) sum[k] += re[k] * re[k] + im[k] * im[k];
            }
            for (var y = 0; y < Sound; y++)
            {
                double low = 40 * Math.Pow(top / 40, (Sound - 1 - y) / (double)Sound), high = 40 * Math.Pow(top / 40, (Sound - y) / (double)Sound), p = 0;
                int a = Math.Max(1, (int)(low * n / c.SampleRate)), b = Math.Min(n / 2, Math.Max(a + 1, (int)Math.Ceiling(high * n / c.SampleRate)));
                for (var k = a; k < b; k++) p = Math.Max(p, sum[k]);
                db[x, y] = 10 * Math.Log10(p + 1e-14);
            }
        }
        var sorted = db.Cast<double>().Order().ToArray();
        double floor = sorted[sorted.Length / 12], ceiling = Math.Max(floor + 25, sorted[(int)(sorted.Length * 0.9985)]);
        void Set(int x, int y, double r, double g, double b)
        {
            var i = (y * Width + x) * 3;
            (pixels[i], pixels[i + 1], pixels[i + 2]) = ((byte)(255 * Math.Clamp(r, 0, 1)), (byte)(255 * Math.Clamp(g, 0, 1)), (byte)(255 * Math.Clamp(b, 0, 1)));
        }
        for (var x = 0; x < Width; x++)
            for (var y = 0; y < Sound; y++)
            {
                var v = Math.Clamp((db[x, y] - floor) / (ceiling - floor), 0, 1);
                Set(x, y, 1.6 * v - 0.25, v * v * 1.1, 0.25 + 0.9 * v * (1 - v) + (v > 0.8 ? (v - 0.8) * 3 : 0));
            }
        foreach (var hz in new[] { 100, 1000, 10000 })
        {
            var y = Sound - 1 - (int)(Math.Log(hz / 40.0) / Math.Log(top / 40) * Sound);
            if (y > 0) for (var x = 0; x < Width; x += 6) Set(x, y, 0.8, 0.8, 0.8);
        }
        foreach (var s in c.Segments) for (var y = 0; y < Sound; y += 3) { Set((int)Math.Clamp(s.Start / seconds * Width, 0, Width - 1), y, 1, 1, 1); Set((int)Math.Clamp(s.End / seconds * Width, 0, Width - 1), y, 0.5, 1, 0.5); }
        for (var row = 0; row < rows.Length; row++)
        {
            var values = c.Telemetry.Values[rows[row]];
            float low = values.Where(v => !float.IsNaN(v)).DefaultIfEmpty(0).Min(), high = values.Where(v => !float.IsNaN(v)).DefaultIfEmpty(1).Max();
            var j = 0;
            for (var x = 0; x < Width; x++)
            {
                while (j + 1 < values.Length && c.Telemetry.Time[j + 1] < x / (double)Width * seconds) j++;
                if (values.Length == 0 || float.IsNaN(values[j])) continue;
                var h = high - low < 1e-3 ? 0.5 : (values[j] - low) / Math.Max(high - low, 0.12 * Math.Abs(high));
                for (var y = 0; y < Strip - 2; y++) if (y <= h * (Strip - 3)) Set(x, Sound + 6 + (row + 1) * Strip - 2 - y, 0.35 + 0.1 * (row % 3), 0.75 - 0.15 * (row % 4), 0.5 + 0.2 * (row % 2));
            }
        }
        Write(path, pixels, height, caption + " rows: " + string.Join(", ", rows.Select(i => c.Telemetry.Sensors[i].Role)));
    }

    private static void Write(string path, byte[] rgb, int height, string text)
    {
        using var file = File.Create(path);
        file.Write([137, 80, 78, 71, 13, 10, 26, 10]);
        var head = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(head, Width);
        BinaryPrimitives.WriteInt32BigEndian(head.AsSpan(4), height);
        (head[8], head[9]) = (8, 2);
        Chunk(file, "IHDR", head);
        Chunk(file, "tEXt", System.Text.Encoding.ASCII.GetBytes("Comment\0" + text));
        using var packed = new MemoryStream();
        using (var z = new ZLibStream(packed, CompressionLevel.Optimal, true))
            for (var y = 0; y < height; y++) { z.WriteByte(0); z.Write(rgb, y * Width * 3, Width * 3); }
        Chunk(file, "IDAT", packed.ToArray());
        Chunk(file, "IEND", []);
    }

    private static void Chunk(Stream s, string type, byte[] data)
    {
        Span<byte> four = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(four, data.Length);
        s.Write(four);
        byte[] body = [.. System.Text.Encoding.ASCII.GetBytes(type), .. data];
        s.Write(body);
        var crc = uint.MaxValue;
        foreach (var b in body) { crc ^= b; for (var k = 0; k < 8; k++) crc = (crc & 1) != 0 ? crc >> 1 ^ 0xEDB88320 : crc >> 1; }
        BinaryPrimitives.WriteUInt32BigEndian(four, ~crc);
        s.Write(four);
    }
}
