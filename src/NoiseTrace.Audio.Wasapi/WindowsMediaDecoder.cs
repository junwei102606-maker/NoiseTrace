using NoiseTrace.Audio.Wasapi.Interop;

namespace NoiseTrace.Audio.Wasapi;

/// <summary>
/// Reads the sound of files: uncompressed WAV and Ogg without help, everything else with the decoders that are part of
/// Windows (Media Foundation), so NoiseTrace ships no patented codec. What Windows can decode depends on its version and
/// installed extensions; see docs/research/media-decoding.md.
/// </summary>
public sealed class WindowsMediaDecoder : IMediaFileDecoder
{
    /// <summary>Extensions offered in the file dialog. Any other file is tried as well when it is dropped into the window.</summary>
    public static IReadOnlyList<string> Extensions { get; } =
        [".wav", ".mp3", ".flac", ".m4a", ".aac", ".mp4", ".m4v", ".mov", ".3gp", ".wma", ".wmv", ".avi", ".mkv", ".webm", ".ogg", ".oga", ".opus", ".amr", ".m4b", ".mp2"];

    public IMediaFileReader Open(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        path = Path.GetFullPath(path);
        Span<byte> head = stackalloc byte[12];
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (file.Length == 0) throw new MediaFileException(MediaFileProblem.Empty, "The file has no content.");
            head = head[..file.ReadAtLeast(head, head.Length, throwOnEndOfStream: false)];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            throw new MediaFileException(MediaFileProblem.Unreadable, e.Message, e);
        }
        if (head.StartsWith("RIFF"u8) && head[8..].SequenceEqual("WAVE"u8))
        {
            try
            {
                return new WavMediaReader(path);
            }
            catch (InvalidDataException)
            {
                // Compressed sound inside a WAV file, or a damaged header: Windows may know more.
            }
        }
        if (head.StartsWith(OggFiles.Signature)) return OggFiles.Open(path);
        try
        {
            return new MediaFoundationReader(path);
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            throw new MediaFileException(MediaFileProblem.WindowsMediaMissing, e.Message, e);
        }
    }
}

/// <summary>One file decoded by Media Foundation to 32-bit float at its own sample rate and with all its channels.</summary>
internal sealed class MediaFoundationReader : IMediaFileReader
{
    private nint _reader;
    private float[] _samples = [];
    private int _position;
    private int _count;
    private bool _ended;
    private long _framesRead;

    public MediaFoundationReader(string path)
    {
        try
        {
            Check(MediaFoundation.Start(), "MFStartup");
            Check(MediaFoundation.MFCreateSourceReaderFromURL(path, 0, out _reader), "MFCreateSourceReaderFromURL");
            Check(MediaFoundation.SetStreamSelection(_reader, MediaFoundation.AllStreams, false), "SetStreamSelection");
            Check(MediaFoundation.SetStreamSelection(_reader, MediaFoundation.FirstAudioStream, true), "SetStreamSelection(audio)");
            Info = Describe();
            RequestFloat();
            ReadFormat();
            // Some decoders know their real output format only after the first piece of data.
            Fill();
            if (_count == 0) throw new MediaFileException(EndedEarly ? MediaFileProblem.Damaged : MediaFileProblem.TooShort, "The file contains no decodable sound.");
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public MediaFileInfo Info { get; private set; }
    public bool EndedEarly { get; private set; }

    public int Read(Span<float> interleaved)
    {
        var channels = Info.Channels;
        var wanted = interleaved.Length / channels * channels;
        var total = 0;
        while (total < wanted)
        {
            if (_position == _count && !Fill()) break;
            var n = Math.Min(wanted - total, _count - _position);
            _samples.AsSpan(_position, n).CopyTo(interleaved[total..]);
            _position += n;
            total += n;
        }
        _framesRead += total / channels;
        return total / channels;
    }

    public void Dispose()
    {
        MediaFoundation.Release(_reader);
        _reader = 0;
        _ended = true;
    }

    /// <summary>Decodes the next piece; false at the end.</summary>
    private bool Fill()
    {
        _position = _count = 0;
        while (!_ended)
        {
            var result = MediaFoundation.ReadSample(_reader, MediaFoundation.FirstAudioStream, out var flags, out var sample);
            try
            {
                if (result < 0 || flags.HasFlag(MediaFoundation.ReadFlags.Error)) { _ended = EndedEarly = true; break; }
                if (flags.HasFlag(MediaFoundation.ReadFlags.CurrentTypeChanged))
                {
                    var before = (Info.SampleRate, Info.Channels);
                    ReadFormat();
                    // One recording has one sample rate: what follows a change in the middle cannot be put into the same analysis.
                    if (_framesRead > 0 && before != (Info.SampleRate, Info.Channels)) { _ended = EndedEarly = true; break; }
                }
                if (sample != 0) _count = MediaFoundation.CopySamples(sample, ref _samples);
                if (flags.HasFlag(MediaFoundation.ReadFlags.EndOfStream))
                {
                    _ended = true;
                    // MP3 files only estimate their length; all others know it.
                    var decoded = _framesRead + _count / Info.Channels;
                    if (Info.Codec is not ("MP3" or "MP2") && Info.DurationSeconds - decoded / (double)Info.SampleRate > Math.Max(1, 0.02 * Info.DurationSeconds)) EndedEarly = true;
                }
                if (_count > 0) return true;
            }
            finally
            {
                MediaFoundation.Release(sample);
            }
        }
        return false;
    }

    private MediaFileInfo Describe()
    {
        Check(MediaFoundation.GetNativeMediaType(_reader, MediaFoundation.FirstAudioStream, out var type), "GetNativeMediaType");
        try
        {
            if (MediaFoundation.GetGuid(type, MediaFoundation.MajorType) == MediaFoundation.ProtectedType)
                throw new MediaFileException(MediaFileProblem.Protected, "The sound track is copy protected.");
            var (codec, lossless) = Codec(MediaFoundation.GetGuid(type, MediaFoundation.SubType));
            var video = MediaFoundation.GetNativeMediaType(_reader, MediaFoundation.FirstVideoStream, out var picture) >= 0;
            MediaFoundation.Release(picture);
            return new MediaFileInfo
            {
                Codec = codec, IsLossy = !lossless, IsVideo = video,
                SampleRate = 0, Channels = 0, // the decoder knows better, see ReadFormat
                BitsPerSample = lossless ? MediaFoundation.GetInt32(type, MediaFoundation.BitsPerSample) : 0,
                KilobitsPerSecond = (int)Math.Round(MediaFoundation.GetInt32(type, MediaFoundation.BytesPerSecond) * 8 / 1000.0),
                DurationSeconds = MediaFoundation.GetDuration(_reader) is > 0 and var seconds ? seconds : double.NaN, // live recordings say 0
            };
        }
        finally
        {
            MediaFoundation.Release(type);
        }
    }

    private void RequestFloat()
    {
        Check(MediaFoundation.MFCreateMediaType(out var type), "MFCreateMediaType");
        try
        {
            Check(MediaFoundation.SetGuid(type, MediaFoundation.MajorType, MediaFoundation.AudioType), "SetGUID");
            Check(MediaFoundation.SetGuid(type, MediaFoundation.SubType, MediaFoundation.Float), "SetGUID");
            Check(MediaFoundation.SetCurrentMediaType(_reader, MediaFoundation.FirstAudioStream, type), $"SetCurrentMediaType ({Info.Codec})");
        }
        finally
        {
            MediaFoundation.Release(type);
        }
    }

    private void ReadFormat()
    {
        Check(MediaFoundation.GetCurrentMediaType(_reader, MediaFoundation.FirstAudioStream, out var type), "GetCurrentMediaType");
        try
        {
            Info = Info with { SampleRate = MediaFoundation.GetInt32(type, MediaFoundation.SamplesPerSecond), Channels = MediaFoundation.GetInt32(type, MediaFoundation.ChannelCount) };
            if (MediaFoundation.GetGuid(type, MediaFoundation.SubType) != MediaFoundation.Float || Info.SampleRate <= 0 || Info.Channels <= 0)
                throw new MediaFileException(MediaFileProblem.UnknownFormat, "The decoder does not deliver usable samples.");
        }
        finally
        {
            MediaFoundation.Release(type);
        }
    }

    /// <summary>Name of an audio subtype. Nearly all of them are a WAVE format tag in the first four bytes of a fixed GUID.</summary>
    private static (string Name, bool Lossless) Codec(Guid subtype)
    {
        if (subtype == MediaFoundation.Vorbis) return ("Vorbis", false);
        var tag = BitConverter.ToUInt32(subtype.ToByteArray());
        return tag switch
        {
            0x0001 or 0x0003 => ("PCM", true),
            0x0002 or 0x0011 => ("ADPCM", false),
            0x0006 => ("A-law", false),
            0x0007 => ("µ-law", false),
            0x0050 => ("MP2", false),
            0x0055 => ("MP3", false),
            0x0161 or 0x0162 or 0x000A => ("WMA", false),
            0x0163 => ("WMA lossless", true),
            0x1600 or 0x1610 or 0x00FF => ("AAC", false),
            0x2000 => ("AC-3", false),
            0x7361 or 0x7362 => ("AMR", false),
            0x704F => ("Opus", false),
            0x6C61 => ("ALAC", true),
            0xF1AC => ("FLAC", true),
            _ => ($"0x{tag:X4}", false),
        };
    }

    private static void Check(int result, string call)
    {
        if (result >= 0) return;
        var problem = result switch
        {
            MediaFoundation.MF_E_INVALIDSTREAMNUMBER => MediaFileProblem.NoAudio,
            MediaFoundation.MF_E_DRM_UNSUPPORTED => MediaFileProblem.Protected,
            MediaFoundation.MF_E_UNSUPPORTED_BYTESTREAM_TYPE or MediaFoundation.MF_E_TOPO_CODEC_NOT_FOUND or MediaFoundation.MF_E_INVALIDMEDIATYPE => MediaFileProblem.UnknownFormat,
            HResults.E_ACCESSDENIED => MediaFileProblem.Unreadable,
            _ => MediaFileProblem.Damaged,
        };
        throw new MediaFileException(problem, $"{call}: 0x{(uint)result:X8}");
    }
}
