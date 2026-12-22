using NAudio.Wave;
using NoiseTrace.Audio.Wasapi;
using NoiseTrace.Core.Audio;
using WavWriter = NoiseTrace.Core.Audio.WavWriter;

namespace NoiseTrace.Audio.Tests;

/// <summary>A test signal for the encoders: a tone per channel plus a little noise, 16 bit.</summary>
internal sealed class TestSound(int rate, double seconds, params double[] channelHz) : IWaveProvider
{
    public const double Amplitude = 0.25; // -12 dBFS
    private readonly long _length = (long)(rate * seconds);
    private readonly Random _random = new(1);
    private long _position;

    public WaveFormat WaveFormat { get; } = new(rate, 16, channelHz.Length);
    public double SilentSeconds { get; init; }

    public int Read(Span<byte> buffer)
    {
        var samples = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, short>(buffer);
        var i = 0;
        for (; i + channelHz.Length <= samples.Length && _position < _length; _position++)
            foreach (var hz in channelHz)
                samples[i++] = (short)Math.Round(_position < SilentSeconds * rate ? 0 : 32767 * (Amplitude * Math.Sin(2 * Math.PI * hz * _position / rate) + 0.001 * (_random.NextDouble() - 0.5)));
        return i * 2;
    }
}

/// <summary>
/// Reads files that Windows' own encoders have written. A codec that is not installed on the machine skips its test, so the
/// result says what was really checked.
/// </summary>
public sealed class MediaFileTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("noisetrace-media-").FullName;
    private readonly WindowsMediaDecoder _decoder = new();

    public void Dispose() => Directory.Delete(_folder, true);

    private string File(string name) => Path.Combine(_folder, name);

    private string Encode(string name, IWaveProvider sound)
    {
        var path = File(name);
        try
        {
            switch (Path.GetExtension(name))
            {
                case ".mp3": MediaFoundationEncoder.EncodeToMp3(sound, path, 192000); break;
                case ".flac": MediaFoundationEncoder.EncodeToFlac(sound, path); break;
                case ".wma": MediaFoundationEncoder.EncodeToWma(sound, path, 192000); break;
                default: MediaFoundationEncoder.EncodeToAac(sound, path, 192000); break;
            }
        }
        catch (Exception e) when (e is InvalidOperationException or DllNotFoundException or System.Runtime.InteropServices.COMException)
        {
            Assert.Skip($"Windows has no encoder for {name}: {e.Message}");
        }
        return path;
    }

    private (MediaFileInfo Info, float[] Samples, bool EndedEarly) ReadAll(string path)
    {
        using var reader = _decoder.Open(path);
        var channels = reader.Info.Channels;
        var samples = new List<float>();
        var buffer = new float[4801 * channels]; // not a multiple of any codec's frame
        for (int frames; (frames = reader.Read(buffer)) > 0;) samples.AddRange(buffer.AsSpan(0, frames * channels));
        return (reader.Info, [.. samples], reader.EndedEarly);
    }

    /// <summary>Amplitude of a frequency in one channel, from a second in the middle.</summary>
    private static double Amplitude(float[] samples, MediaFileInfo info, int channel, double hz)
    {
        var start = samples.Length / info.Channels / 2;
        double re = 0, im = 0;
        for (var i = 0; i < info.SampleRate; i++)
        {
            var (sin, cos) = Math.SinCos(2 * Math.PI * hz * i / info.SampleRate);
            var x = samples[(start + i) * info.Channels + channel];
            re += x * cos;
            im += x * sin;
        }
        return 2 * Math.Sqrt(re * re + im * im) / info.SampleRate;
    }

    private MediaFileProblem Problem(string path) => Assert.Throws<MediaFileException>(() => { using var _ = _decoder.Open(path); }).Problem;

    [Theory]
    [InlineData("a.mp3", "MP3", true, 48000)]
    [InlineData("a.mp3", "MP3", true, 44100)]
    [InlineData("a.mp3", "MP3", true, 32000)]
    [InlineData("a.m4a", "AAC", true, 48000)]
    [InlineData("a.m4a", "AAC", true, 44100)]
    [InlineData("a.mp4", "AAC", true, 48000)]
    [InlineData("a.flac", "FLAC", false, 44100)]
    [InlineData("a.flac", "FLAC", false, 48000)]
    [InlineData("a.wma", "WMA", true, 44100)]
    public void Encoded_files_keep_frequency_level_channels_and_length(string name, string codec, bool lossy, int rate)
    {
        var (info, samples, endedEarly) = ReadAll(Encode(name, new TestSound(rate, 6, 1000, 3000)));
        Assert.Equal((codec, lossy, rate, 2, false), (info.Codec, info.IsLossy, info.SampleRate, info.Channels, info.IsVideo));
        Assert.False(endedEarly);
        Assert.Equal(TestSound.Amplitude, Amplitude(samples, info, 0, 1000), 0.006);
        Assert.Equal(TestSound.Amplitude, Amplitude(samples, info, 1, 3000), 0.006);
        Assert.True(Amplitude(samples, info, 0, 3000) < 0.01, "The channels are mixed up");
        // Codecs work in blocks and start with a little silence: the length differs by some hundredths of a second.
        Assert.InRange(samples.Length / 2 / (double)rate, 5.99, 6.12);
        Assert.InRange(info.DurationSeconds, 5.9, 6.15);
        if (lossy) Assert.InRange(info.KilobitsPerSecond, 150, 200);
        else Assert.Equal(16, info.BitsPerSample);
    }

    [Theory]
    [InlineData("a.mp3")]
    [InlineData("a.m4a")]
    [InlineData("a.flac")]
    [InlineData("a.wma")]
    public void Sound_starts_where_it_did_before_encoding(string name)
    {
        // Half a second of silence, then the tone.
        var (info, samples, _) = ReadAll(Encode(name, new TestSound(48000, 2, 1000, 1000) { SilentSeconds = 0.5 }));
        var first = Array.FindIndex(samples, x => Math.Abs(x) > 0.1f) / info.Channels / 48000.0;
        TestContext.Current.TestOutputHelper?.WriteLine($"{name}: tone starts at {first:0.0000} s instead of 0.5000 s");
        Assert.InRange(first, 0.495, 0.56);
    }

    /// <summary>Recordings of 3 s made for this test, see Media/README.md: 1 kHz left, 3 kHz right.</summary>
    [Theory]
    [InlineData("video.mp4", "AAC", true)]
    [InlineData("video.webm", "Opus", true)]
    [InlineData("video.mkv", "Opus", true)]
    [InlineData("sound.ogg", "Vorbis", false)]
    [InlineData("sound.opus", "Opus", false)]
    public void Videos_and_messenger_formats_are_read(string name, string codec, bool video)
    {
        (MediaFileInfo Info, float[] Samples, bool EndedEarly) sound;
        try { sound = ReadAll(Media(name)); }
        catch (MediaFileException e) when (video && e.Problem is MediaFileProblem.UnknownFormat or MediaFileProblem.WindowsMediaMissing) { Assert.Skip($"This Windows cannot read {name}: {e.Message}"); return; }
        var (info, samples, endedEarly) = sound;
        Assert.Equal((codec, true, video, 48000, 2, false), (info.Codec, info.IsLossy, info.IsVideo, info.SampleRate, info.Channels, endedEarly));
        Assert.InRange(samples.Length / 2 / 48000.0, 2.7, 3.1);
        Assert.Equal(TestSound.Amplitude, Amplitude(samples, info, 0, 1000), 0.02);
        Assert.Equal(TestSound.Amplitude, Amplitude(samples, info, 1, 3000), 0.02);
        Assert.True(Amplitude(samples, info, 0, 3000) < 0.01, "The channels are mixed up");
    }

    [Fact]
    public void Ogg_files_keep_their_exact_length_and_start()
    {
        foreach (var name in new[] { "sound.ogg", "sound.opus" })
        {
            var (info, samples, _) = ReadAll(Media(name));
            Assert.Equal(3, samples.Length / 2 / 48000.0, 3);
            Assert.Equal(3, info.DurationSeconds, 2);
            // The tone starts with its first sample at zero and reaches half its height after a twelfth of a millisecond.
            Assert.InRange(Array.FindIndex(samples, x => x > 0.12f) / 2, 1, 20);
        }
    }

    [Fact]
    public void Video_without_sound_is_named_as_such() => Assert.Equal(MediaFileProblem.NoAudio, Problem(Media("silent-video.mp4")));

    private static string Media(string name) => Path.Combine(AppContext.BaseDirectory, "Media", name);

    [Fact]
    public void Content_decides_not_the_extension()
    {
        var mp3 = Encode("a.mp3", new TestSound(44100, 3, 1000, 1000));
        var m4a = Encode("a.m4a", new TestSound(44100, 3, 1000, 1000));
        foreach (var (source, name, codec) in new[] { (mp3, "x.m4a", "MP3"), (mp3, "x.wav", "MP3"), (mp3, "noextension", "MP3"), (mp3, "x.txt", "MP3"), (m4a, "x.mp3", "AAC"), (m4a, "y.flac", "AAC") })
        {
            System.IO.File.Copy(source, File(name), true);
            Assert.Equal((name, codec), (name, ReadAll(File(name)).Info.Codec));
        }
    }

    [Fact]
    public void Unusual_names_are_no_obstacle()
    {
        var source = Encode("a.mp3", new TestSound(44100, 2, 1000));
        foreach (var name in new[] { "电感啸叫 录音 #1 100%.mp3", "a b;c&d='e'.mp3", "%20.mp3", new string('n', 180) + ".mp3" })
        {
            System.IO.File.Copy(source, File(name));
            Assert.Equal("MP3", ReadAll(File(name)).Info.Codec);
        }
    }

    [Fact]
    public void Broken_files_are_refused_with_the_reason()
    {
        Assert.Equal(MediaFileProblem.Unreadable, Problem(File("missing.mp3")));
        System.IO.File.WriteAllBytes(File("empty.mp3"), []);
        Assert.Equal(MediaFileProblem.Empty, Problem(File("empty.mp3")));
        foreach (var name in new[] { "text.mp3", "text.mp4", "text.wav", "text.flac", "text.xyz" })
        {
            System.IO.File.WriteAllText(File(name), string.Concat(Enumerable.Repeat("This is not sound. ", 500)));
            Assert.True(Problem(File(name)) is MediaFileProblem.UnknownFormat or MediaFileProblem.Damaged or MediaFileProblem.TooShort, $"{name}: {Problem(File(name))}");
        }
        System.IO.File.WriteAllBytes(File("riff.wav"), [.. "RIFF"u8, 1, 2, 3, 4, .. "WAVE"u8, 9, 9]);
        Assert.True(Problem(File("riff.wav")) is MediaFileProblem.UnknownFormat or MediaFileProblem.Damaged);
        using (new FileStream(File("locked.mp3"), FileMode.Create, FileAccess.Write, FileShare.None))
            Assert.Equal(MediaFileProblem.Unreadable, Problem(File("locked.mp3")));
    }

    [Theory]
    [InlineData("a.mp3")]
    [InlineData("a.flac")]
    [InlineData("a.wma")]
    [InlineData("a.m4a")]
    [InlineData("sound.ogg")]
    [InlineData("sound.opus")]
    [InlineData("video.webm")]
    public void Truncated_and_scrambled_files_never_crash(string name)
    {
        var whole = System.IO.File.ReadAllBytes(name[0] != 'a' ? Media(name) : Encode(name, new TestSound(48000, 10, 1000, 1000)));
        var random = new Random(7);
        foreach (var (label, bytes) in new[] { ("half", whole[..(whole.Length / 2)]), ("start", whole[..200]), ("scrambled", Scramble(whole)), ("zeroed", Zero(whole)) })
        {
            var path = File(label + name);
            System.IO.File.WriteAllBytes(path, bytes);
            try
            {
                var (info, samples, endedEarly) = ReadAll(path);
                var seconds = samples.Length / info.Channels / (double)info.SampleRate;
                TestContext.Current.TestOutputHelper?.WriteLine($"{label}{name}: {seconds:0.00} s, ended early: {endedEarly}");
                Assert.InRange(seconds, 0, 10.2);
                if (label == "half" && name is not ("a.mp3" or "video.webm")) Assert.True(endedEarly, "The missing half went unnoticed");
            }
            catch (MediaFileException e)
            {
                TestContext.Current.TestOutputHelper?.WriteLine($"{label}{name}: {e.Problem}, {e.Message}");
            }
        }

        byte[] Scramble(byte[] source)
        {
            var copy = (byte[])source.Clone();
            for (var i = 0; i < 300; i++) copy[random.Next(copy.Length / 4, copy.Length)] = (byte)random.Next(256);
            return copy;
        }

        static byte[] Zero(byte[] source)
        {
            var copy = (byte[])source.Clone();
            Array.Clear(copy, copy.Length / 3, copy.Length / 3);
            return copy;
        }
    }

    [Fact]
    public void Wav_files_are_read_with_all_channels()
    {
        using (var writer = new WaveFileWriter(File("a.wav"), new WaveFormat(96000, 24, 3)))
        {
            for (var i = 0; i < 9600; i++) { writer.WriteSample(0.5f); writer.WriteSample(-0.25f); writer.WriteSample(i / 9600f); }
        }
        var (info, samples, endedEarly) = ReadAll(File("a.wav"));
        Assert.Equal(("WAV", false, 96000, 3, 24), (info.Codec, info.IsLossy, info.SampleRate, info.Channels, info.BitsPerSample));
        Assert.Equal((9600 * 3, false), (samples.Length, endedEarly));
        for (var i = 0; i < 9600; i += 777)
        {
            Assert.Equal(0.5f, samples[i * 3], 1e-6f);
            Assert.Equal(-0.25f, samples[i * 3 + 1], 1e-6f);
            Assert.Equal(i / 9600f, samples[i * 3 + 2], 1e-6f);
        }
    }

    [Fact]
    public void Compressed_sound_in_a_wav_file_is_left_to_windows()
    {
        using (var writer = new WaveFileWriter(File("mulaw.wav"), WaveFormat.CreateMuLawFormat(8000, 1)))
            for (var i = 0; i < 16000; i++) writer.WriteByte((byte)(i % 32 < 16 ? 0x10 : 0x90));
        var (info, samples, _) = ReadAll(File("mulaw.wav"));
        Assert.Equal(("µ-law", 8000), (info.Codec, info.SampleRate));
        Assert.Equal(16000, samples.Length);
    }
}
