using System.Globalization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NoiseTrace.Audio;
using NoiseTrace.Core;
using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Localization;
using NoiseTrace.Core.Sessions;
using NoiseTrace.Core.Signal;
using NoiseTrace.Dsp;

namespace NoiseTrace.Engine;

/// <summary>What is known about a file besides its content, for example because the phone app sent it along.</summary>
public sealed record FileImportDetails
{
    public string? Name { get; init; }
    public string? DeviceName { get; init; }
    public string Notes { get; init; } = "";
    public DateTimeOffset? RecordedAt { get; init; }
    /// <summary>Stretches without a working microphone, seconds. They are silent in the file but are not silence.</summary>
    public IReadOnlyList<(double Start, double Duration)> Gaps { get; init; } = [];
    /// <summary>An artificial signal, not a recording.</summary>
    public bool IsSimulated { get; init; }
}

/// <summary>
/// Turns the sound of a file into a session of the library, measured exactly like a live recording but without hardware
/// readings.
/// <para>The file is read twice. The first pass finds the louder channel and everything a reader has to know (damage,
/// invalid values, real length), so a file that cannot be used never gets as far as the library. The second pass measures.
/// Both work on short blocks: the memory needed does not depend on the length of the file.</para>
/// </summary>
public sealed class FileImport(ISessionStore store, IMediaFileDecoder decoder, ILogger<FileImport>? log = null)
{
    /// <summary>The rest of longer files is left out: a session is loaded into memory as a whole.</summary>
    public const double LongestSeconds = 6 * 3600;
    public const double ShortestSeconds = 1;

    private const double BlockSeconds = 0.25;
    private const double SurveyShare = 0.3; // of the progress bar; decoding is faster than measuring
    /// <summary>+24 dBFS. No recording gets there: such values are damaged data or a file with an unusual scale.</summary>
    private const float Implausible = 16;

    private readonly ILogger _log = log ?? NullLogger<FileImport>.Instance;

    /// <param name="path">The sound or video file. It is only read.</param>
    /// <param name="keepAudio">Store the analysed channel as WAV with the session, for playback.</param>
    /// <param name="progress">Receives 0 to 1.</param>
    /// <param name="details">Name, time and interruptions, when known.</param>
    /// <param name="cancellationToken">Cancelling leaves nothing behind.</param>
    /// <exception cref="MediaFileException">The file cannot be analysed.</exception>
    /// <exception cref="IOException">The library cannot be written.</exception>
    public Task<SessionManifest> ImportAsync(string path, bool keepAudio, IProgress<double>? progress = null, FileImportDetails? details = null, CancellationToken cancellationToken = default) =>
        Task.Factory.StartNew(() => Import(path, keepAudio, progress, details ?? new FileImportDetails(), cancellationToken), cancellationToken, TaskCreationOptions.LongRunning, TaskScheduler.Default).Unwrap();

    private async Task<SessionManifest> Import(string path, bool keepAudio, IProgress<double>? progress, FileImportDetails details, CancellationToken cancellationToken)
    {
        var survey = Examine(path, f => progress?.Report(f * SurveyShare), cancellationToken);
        var info = survey.Info;
        if (survey.Seconds < ShortestSeconds) throw new MediaFileException(MediaFileProblem.TooShort, string.Create(CultureInfo.InvariantCulture, $"{survey.Seconds:0.00} s of sound."));
        var converter = RateConverter.IsNeeded(info.SampleRate) ? new RateConverter(info.SampleRate) : null;
        var config = AnalysisConfig.ForSampleRate(converter?.Rate ?? info.SampleRate);
        var name = details.Name is { Length: > 0 } given ? given : Path.GetFileName(path);
        var manifest = new SessionManifest
        {
            Id = Guid.NewGuid(), Name = name, Notes = details.Notes, CreatedUtc = details.RecordedAt ?? DateTimeOffset.UtcNow, Kind = SessionKind.ImportedAudio,
            Origin = details.IsSimulated ? DataOrigin.Simulated : DataOrigin.Imported,
            State = SessionState.Recording, AppVersion = AppInfo.Version, HasAudio = keepAudio, Remarks = Remarks(survey, config.SampleRate),
            Audio = new AudioCaptureSummary { DeviceName = details.DeviceName is { Length: > 0 } device ? device : name, Kind = AudioSourceKind.File, SampleRate = config.SampleRate, Format = info.ToString() },
        };

        await using var recorder = store.BeginSession(manifest, config, [], new RecordingOptions { SaveAudio = keepAudio });
        try
        {
            var sink = new RecorderSink(recorder);
            Measure(path, survey, details.Gaps, converter, new FeatureExtractor(config, sink), recorder, f => progress?.Report(SurveyShare + f * (1 - SurveyShare)), cancellationToken);
            if (sink.Frames == 0) throw new MediaFileException(MediaFileProblem.Damaged, "The file contains no usable samples.");
            var done = await recorder.CompleteAsync().ConfigureAwait(false);
            if (recorder.Fault is { } fault) throw new IOException(fault.Message, fault);
            _log.LogInformation("Sound file analysed: {Seconds:0.0} s, {Format}", done.DurationSeconds, info);
            return done;
        }
        catch
        {
            try
            {
                // A session that was completed without an error is deleted like any other, one in progress is discarded.
                if (store.GetManifest(manifest.Id)?.State == SessionState.Recording) await recorder.DiscardAsync().ConfigureAwait(false);
                else store.Delete(manifest.Id);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                _log.LogWarning(e, "The unfinished session could not be removed; the next start does it");
            }
            throw;
        }
    }

    /// <summary>What the first pass found.</summary>
    private sealed record Survey(MediaFileInfo Info, int Channel, bool ChannelsDiffer, double Seconds, long Frames, long InvalidFrames, bool EndedEarly, bool IsCut);

    private Survey Examine(string path, Action<double> progress, CancellationToken cancellationToken)
    {
        using var reader = decoder.Open(path);
        var info = reader.Info;
        var channels = info.Channels;
        var sum = new double[channels];
        var power = new double[channels];
        var difference = new double[channels]; // to the first channel
        long frames = 0, invalid = 0;
        var limit = (long)(LongestSeconds * info.SampleRate);
        foreach (var (block, count) in Blocks(reader, limit, cancellationToken))
        {
            for (var f = 0; f < count; f++)
            {
                var frame = block.AsSpan(f * channels, channels);
                var isValid = true;
                foreach (var x in frame) isValid &= IsPlausible(x);
                if (!isValid) { invalid++; continue; }
                for (var c = 0; c < channels; c++)
                {
                    double x = frame[c], d = x - frame[0];
                    sum[c] += x;
                    power[c] += x * x;
                    difference[c] += d * d;
                }
            }
            frames += count;
            progress(double.IsNaN(info.DurationSeconds) ? 0.5 : Math.Clamp(frames / (double)info.SampleRate / info.DurationSeconds, 0, 1));
        }
        var valid = Math.Max(1, frames - invalid);
        // Without the constant offset some sound cards add: it is no sound.
        double Loudness(int c) => power[c] / valid - sum[c] / valid * (sum[c] / valid);
        var channel = Enumerable.Range(0, channels).MaxBy(Loudness);
        var differ = Enumerable.Range(0, channels).Any(c => difference[c] / valid > 1e-6 * Loudness(channel));
        return new Survey(info, channel, differ, frames / (double)info.SampleRate, frames, invalid, reader.EndedEarly, frames >= limit);
    }

    private void Measure(string path, Survey survey, IReadOnlyList<(double Start, double Duration)> gaps, RateConverter? converter, FeatureExtractor extractor, ISessionRecorder recorder, Action<double> progress,
        CancellationToken cancellationToken)
    {
        using var reader = decoder.Open(path);
        var channels = survey.Info.Channels;
        if (reader.Info.SampleRate != survey.Info.SampleRate || reader.Info.Channels != channels) throw new MediaFileException(MediaFileProblem.Unreadable, "The file changed while it was read.");
        long read = 0, written = 0;
        var missing = gaps.Select(g => ((long)(g.Start * survey.Info.SampleRate), (long)((g.Start + g.Duration) * survey.Info.SampleRate))).ToArray();
        foreach (var (block, count) in Blocks(reader, survey.Frames, cancellationToken))
        {
            for (var f = 0; f < count; f++)
            {
                var x = block[f * channels + survey.Channel];
                block[f] = IsPlausible(x) ? x : float.NaN; // the analysis treats NaN as missing sound
            }
            foreach (var (from, to) in missing)
                for (var f = Math.Max(0, from - read); f < Math.Min(count, to - read); f++) block[f] = float.NaN;
            Append(converter is null ? block.AsSpan(0, count) : converter.Process(block.AsSpan(0, count)));
            read += count;
            progress(read / (double)survey.Frames);
        }
        if (converter is not null) Append(converter.Process([], isLast: true));

        void Append(Span<float> samples)
        {
            if (recorder.QueueFill > 0.6) recorder.WaitForDrain(TimeSpan.FromSeconds(30));
            if (recorder.Fault is { } fault) throw new IOException(fault.Message, fault);
            extractor.Process(samples, written / (double)extractor.Config.SampleRate);
            foreach (ref var x in samples) if (float.IsNaN(x)) x = 0;
            recorder.AppendAudio(samples);
            written += samples.Length;
        }
    }

    /// <summary>Reads up to a number of frames in blocks. The array is reused.</summary>
    private static IEnumerable<(float[] Samples, int Frames)> Blocks(IMediaFileReader reader, long limit, CancellationToken cancellationToken)
    {
        var channels = reader.Info.Channels;
        var frames = Math.Max(1, (int)(reader.Info.SampleRate * BlockSeconds));
        var block = new float[frames * channels];
        while (limit > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var count = reader.Read(block.AsSpan(0, (int)Math.Min(frames, limit) * channels));
            if (count == 0) yield break;
            limit -= count;
            yield return (block, count);
        }
    }

    private static bool IsPlausible(float x) => MathF.Abs(x) <= Implausible; // false for NaN, too

    /// <summary>What limits the conclusions from this file, in the order of importance.</summary>
    private static IReadOnlyList<LocalizedText> Remarks(Survey survey, int analysedRate)
    {
        var info = survey.Info;
        var remarks = new List<LocalizedText>();
        void Add(string key, params object?[] args) => remarks.Add(new LocalizedText("audio.file." + key, args));

        if (survey.EndedEarly) Add("endedEarly", TimeText(survey.Seconds));
        if (survey.IsCut) Add("tooLong", LongestSeconds / 3600);
        if (survey.InvalidFrames > 0) Add("invalid", (100.0 * survey.InvalidFrames / survey.Frames).ToString("0.###", CultureInfo.InvariantCulture));
        if (info.IsVideo) Add("video", info.Codec);
        else if (info.IsLossy) Add("lossy", info.Codec);
        if (info.SampleRate < 32000) Add("lowRate", (info.SampleRate / 2000.0).ToString("0.#", CultureInfo.InvariantCulture));
        if (analysedRate < info.SampleRate) Add("thinned", (info.SampleRate / 1000.0).ToString("0.#", CultureInfo.InvariantCulture), (analysedRate / 1000.0).ToString("0.#", CultureInfo.InvariantCulture));
        if (survey.ChannelsDiffer) Add(info.Channels == 2 ? survey.Channel == 0 ? "leftChannel" : "rightChannel" : "loudestChannel", survey.Channel + 1, info.Channels);
        return remarks;
    }

    private static string TimeText(double seconds)
    {
        var t = TimeSpan.FromSeconds(seconds);
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";
    }

    private sealed class RecorderSink(ISessionRecorder recorder) : IFeatureSink
    {
        private readonly float[] _broadband = new float[1];
        private readonly float[] _highBand = new float[1];
        public int Frames { get; private set; }

        public void OnFrame(FeatureFrame frame, ReadOnlySpan<float> spectrogramDb)
        {
            Frames++;
            recorder.AppendFeature(frame);
            recorder.AppendSpectrogramColumn(frame.Time, spectrogramDb);
        }

        public void OnEnvelope(double time, float broadband, float highBand)
        {
            (_broadband[0], _highBand[0]) = (broadband, highBand);
            recorder.AppendEnvelope(time, _broadband, _highBand);
        }
    }
}
