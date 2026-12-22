using System.Text;
using System.Text.Json;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Sessions;
using NoiseTrace.Core.Signal;

namespace NoiseTrace.Storage.Tests;

/// <summary>
/// Builds the files from the text of docs/SESSION_FORMAT.md, without the module's own code, and compares them with what the
/// recorder writes. If this fails, sessions people already have can no longer be read: raise the format version.
/// </summary>
public sealed class FormatTests
{
    /// <summary>CRC-32C written out bit by bit from its definition.</summary>
    private static uint Checksum(byte[] data)
    {
        var crc = 0xFFFFFFFF;
        foreach (var b in data)
        {
            crc ^= b;
            for (var bit = 0; bit < 8; bit++) crc = (crc & 1) != 0 ? (crc >> 1) ^ 0x82F63B78 : crc >> 1; // 0x1EDC6F41 reflected
        }
        return crc ^ 0xFFFFFFFF;
    }

    private static byte[] Sealed(Action<BinaryWriter> write)
    {
        var memory = new MemoryStream();
        var writer = new BinaryWriter(memory);
        write(writer);
        writer.Flush();
        writer.Write(Checksum(memory.ToArray()));
        return memory.ToArray();
    }

    private static byte[] File(string kind, int layoutSize, int recordSize, Action<BinaryWriter> layout, params byte[][] records) =>
    [
        .. Sealed(w =>
        {
            w.Write(Encoding.ASCII.GetBytes("NTRS" + kind));
            w.Write((ushort)1);
            w.Write((ushort)0);
            w.Write((uint)(24 + layoutSize));
            w.Write((uint)recordSize);
            layout(w);
        }),
        .. records.SelectMany(r => r),
    ];

    [Fact]
    public async Task Files_match_the_published_specification()
    {
        var config = new AnalysisConfig
        {
            SampleRate = 48000, FftSize = 16384, HopSize = 4096, Window = WindowKind.Hann, MaxTones = 3, EnvelopeRate = 250, SpectrogramBins = 4, SpectrogramMinHz = 20,
            SpectrogramFloorDb = -130, SpectrogramCeilingDb = -10, Bands = [new FrequencyBand(90, 110, 100), new FrequencyBand(900, 1100, 1000)],
        };
        using var library = new TempLibrary();
        await using var recorder = library.Store.BeginSession(Sample.Manifest(), config, Sample.Sensors(2), new RecordingOptions());
        recorder.AppendFeature(new FeatureFrame
        {
            Time = 1.5, RmsDb = -40, PeakDb = -30, ClipFraction = 0.25f, NoiseFloorDb = -100, CentroidHz = 2000, Flatness = 0.5f, FluxDb = 3, Kurtosis = float.NaN,
            BandDb = [-50, -60], Discontinuity = true, Tones = [new TonalPeak(1000, -45, 12)],
        });
        recorder.AppendSpectrogramColumn(1.5, [-130, -10, -70, -200]);
        recorder.AppendEnvelope(0.5, [0.1f, 0.2f], [0.01f, 0.02f]);
        recorder.AppendEnvelope(9, [0.3f], [0.03f]);
        recorder.AppendTelemetry(new TelemetrySample(2, [float.NaN, 75.5f]));
        recorder.AddEvent(new TimelineEvent { Id = new Guid("00112233-4455-6677-8899-aabbccddeeff"), Time = 3, Kind = EventKind.LoadStarted });
        var manifest = await recorder.CompleteAsync();
        byte[] Stored(string name) => System.IO.File.ReadAllBytes(library.FileOf(manifest.Id, name));

        Assert.Equal(File("FEAT", 48 + 24 * 2, 48 + 4 * 2 + 12 * 3, w =>
        {
            foreach (var value in new[] { 48000, 16384, 4096, 1, 3, 250, 4 }) w.Write(value);
            w.Write(20.0);
            w.Write(-130f);
            w.Write(-10f);
            w.Write(2);
            foreach (var value in new[] { 90.0, 110, 100, 900, 1100, 1000 }) w.Write(value);
        }, Sealed(w =>
        {
            w.Write(1.5);
            foreach (var value in new[] { -40f, -30, 0.25f, -100, 2000, 0.5f, 3, float.NaN }) w.Write(value);
            w.Write((byte)1);
            w.Write((byte)1);
            w.Write((ushort)0);
            foreach (var value in new[] { -50f, -60, 1000, -45, 12, 0, 0, 0, 0, 0, 0 }) w.Write(value);
        })), Stored("features.bin"));

        Assert.Equal(File("SPEC", 28, 12 + 4, w =>
        {
            w.Write(4);
            w.Write(20.0);
            w.Write(24000.0);
            w.Write(-130f);
            w.Write(-10f);
        }, Sealed(w =>
        {
            w.Write(1.5);
            w.Write((byte[])[0, 255, 128, 0]);
        })), Stored("spectrogram.bin"));

        byte[] Envelope(double time, float[] broad, float[] high) => Sealed(w =>
        {
            w.Write(time);
            w.Write((ushort)broad.Length);
            w.Write((ushort)0);
            for (var i = 0; i < 64; i++) w.Write(i < broad.Length ? broad[i] : 0f);
            for (var i = 0; i < 64; i++) w.Write(i < high.Length ? high[i] : 0f);
        });
        Assert.Equal(File("ENVL", 12, 16 + 8 * 64, w =>
        {
            w.Write(250.0);
            w.Write(64);
        }, Envelope(0.5, [0.1f, 0.2f], [0.01f, 0.02f]), Envelope(9, [0.3f], [0.03f])), Stored("envelope.bin"));

        Assert.Equal(File("TELE", 4, 12 + 4 * 2, w => w.Write(2), Sealed(w =>
        {
            w.Write(2.0);
            w.Write(float.NaN);
            w.Write(75.5f);
        })), Stored("telemetry.bin"));

        var events = JsonDocument.Parse(Stored("events.json")).RootElement;
        Assert.Equal("""{"version":1,"events":[{"id":"00112233-4455-6677-8899-aabbccddeeff","time":3,"kind":"LoadStarted","origin":"User"}]}""", JsonSerializer.Serialize(events));
        var json = JsonDocument.Parse(Stored("manifest.json")).RootElement;
        Assert.Equal(1, json.GetProperty("formatVersion").GetInt32());
        Assert.Equal("Complete", json.GetProperty("state").GetString());
        Assert.Equal("Simulated", json.GetProperty("origin").GetString());
        Assert.False(json.TryGetProperty("guidedTestId", out _)); // no value, no member
        Assert.Equal("test/device0/power", JsonDocument.Parse(Stored("sensors.json")).RootElement.GetProperty("sensors")[0].GetProperty("id").GetString());
    }
}
