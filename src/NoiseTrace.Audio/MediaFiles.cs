using System.Globalization;
using NoiseTrace.Core.Audio;

namespace NoiseTrace.Audio;

/// <summary>Why the sound of a file cannot be read.</summary>
public enum MediaFileProblem
{
    /// <summary>The file is missing, locked or not readable.</summary>
    Unreadable,
    Empty,
    /// <summary>Neither this program nor Windows has a decoder for it, or it is no sound or video file at all.</summary>
    UnknownFormat,
    /// <summary>A video without a sound track.</summary>
    NoAudio,
    /// <summary>Copy protection.</summary>
    Protected,
    /// <summary>Windows itself lacks its media components ("N" editions).</summary>
    WindowsMediaMissing,
    Damaged,
    /// <summary>Not enough sound for even one measurement.</summary>
    TooShort,
}

/// <summary>A file could not be read. The message is technical and in English; the user sees <see cref="AudioText.MediaProblemKey"/>.</summary>
public sealed class MediaFileException(MediaFileProblem problem, string message, Exception? inner = null) : Exception(message, inner)
{
    public MediaFileProblem Problem { get; } = problem;
}

/// <summary>What a file says about its sound.</summary>
public sealed record MediaFileInfo
{
    /// <summary>Short name, e.g. "MP3" or "FLAC".</summary>
    public required string Codec { get; init; }
    public required int SampleRate { get; init; }
    public required int Channels { get; init; }
    /// <summary>0 when the codec has no fixed sample size.</summary>
    public int BitsPerSample { get; init; }
    /// <summary>0 when unknown or meaningless.</summary>
    public int KilobitsPerSecond { get; init; }
    /// <summary>The codec drops what people hardly hear, such as quiet or very high sounds.</summary>
    public bool IsLossy { get; init; }
    public bool IsVideo { get; init; }
    /// <summary>Length according to the file header; NaN when it does not say.</summary>
    public double DurationSeconds { get; init; } = double.NaN;

    /// <summary>"AAC, 128 kbit/s, 48000 Hz, 2 ch".</summary>
    public override string ToString() => string.Join(", ", ((string?[])
    [
        Codec, IsLossy && KilobitsPerSecond > 0 ? string.Create(CultureInfo.InvariantCulture, $"{KilobitsPerSecond} kbit/s") : null,
        BitsPerSample > 0 && !IsLossy ? string.Create(CultureInfo.InvariantCulture, $"{BitsPerSample}-bit") : null,
        string.Create(CultureInfo.InvariantCulture, $"{SampleRate} Hz"), string.Create(CultureInfo.InvariantCulture, $"{Channels} ch"),
    ]).Where(p => p is not null));
}

/// <summary>The decoded sound of one open file, read once from start to end. Not thread-safe.</summary>
public interface IMediaFileReader : IDisposable
{
    MediaFileInfo Info { get; }

    /// <summary>Fills the span with whole interleaved frames and returns their number; 0 at the end.</summary>
    /// <exception cref="MediaFileException">Nothing at all could be decoded.</exception>
    int Read(Span<float> interleaved);

    /// <summary>True when the sound stopped before the end of the file, because the rest is missing or damaged.</summary>
    bool EndedEarly { get; }
}

/// <summary>Opens sound and video files.</summary>
public interface IMediaFileDecoder
{
    /// <exception cref="MediaFileException">The file cannot be used; <see cref="MediaFileException.Problem"/> says why.</exception>
    IMediaFileReader Open(string path);
}

/// <summary>Uncompressed WAV files, read without any help from the operating system.</summary>
public sealed class WavMediaReader : IMediaFileReader
{
    private readonly WavReader _reader;

    /// <exception cref="InvalidDataException">Not a WAV file, or one with compressed sound.</exception>
    public WavMediaReader(string path)
    {
        _reader = new WavReader(path);
        var f = _reader.Format;
        Info = new MediaFileInfo { Codec = "WAV", SampleRate = f.SampleRate, Channels = f.Channels, BitsPerSample = f.BitsPerSample, DurationSeconds = _reader.DurationSeconds };
    }

    public MediaFileInfo Info { get; }
    public bool EndedEarly { get; private set; }

    public int Read(Span<float> interleaved)
    {
        var frames = _reader.ReadInterleaved(interleaved);
        if (frames == 0 && _reader.Position < _reader.Length) EndedEarly = true; // the file shrank or the drive is gone
        return frames;
    }

    public void Dispose() => _reader.Dispose();
}
