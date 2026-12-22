using NoiseTrace.Core.Signal;

namespace NoiseTrace.Dsp;

/// <summary>
/// Keeps the output of a <see cref="FeatureExtractor"/> in memory and converts it to the Core session series. Meant for
/// offline analysis of files and for tests; a live recording writes to storage through its own
/// <see cref="IFeatureSink"/>. Not thread-safe.
/// </summary>
public sealed class FeatureCollector : IFeatureSink
{
    private readonly AnalysisConfig _config;
    private readonly List<FeatureFrame> _frames = [];
    private readonly List<byte> _spectrogram = [];
    private readonly List<double> _envelopeTimes = [];
    private readonly List<float> _broadband = [];
    private readonly List<float> _highBand = [];
    private readonly SpectrogramSeries _quantiser;

    /// <summary>Creates a collector for the configuration of the extractor.</summary>
    public FeatureCollector(AnalysisConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        _config = config;
        _quantiser = CreateSpectrogram([], []);
    }

    /// <summary>The frames received so far.</summary>
    public IReadOnlyList<FeatureFrame> Frames => _frames;

    /// <summary>Analyses a complete signal.</summary>
    /// <param name="config">Analysis parameters.</param>
    /// <param name="samples">Mono samples at the configured rate.</param>
    /// <param name="startTime">Time of the first sample.</param>
    public static FeatureCollector Analyse(AnalysisConfig config, ReadOnlySpan<float> samples, double startTime = 0)
    {
        var collector = new FeatureCollector(config);
        new FeatureExtractor(config, collector).Process(samples, startTime);
        return collector;
    }

    /// <inheritdoc/>
    public void OnFrame(FeatureFrame frame, ReadOnlySpan<float> spectrogramDb)
    {
        _frames.Add(frame);
        foreach (var db in spectrogramDb) _spectrogram.Add(_quantiser.DbToByte(db));
    }

    /// <inheritdoc/>
    public void OnEnvelope(double time, float broadband, float highBand)
    {
        _envelopeTimes.Add(time);
        _broadband.Add(broadband);
        _highBand.Add(highBand);
    }

    /// <summary>The feature frames as columns.</summary>
    public FeatureSeries ToFeatureSeries() => FeatureSeries.FromFrames(_config, _frames);

    /// <summary>The quantised spectrogram.</summary>
    public SpectrogramSeries ToSpectrogram() =>
        CreateSpectrogram([.. _frames.Select(f => f.Time)], [.. _spectrogram]);

    /// <summary>
    /// The envelope on a uniform time grid. Where samples were lost the grid holds NaN, so later values stay at their
    /// true time.
    /// </summary>
    public EnvelopeSeries ToEnvelope()
    {
        var rate = (double)_config.EnvelopeRate;
        if (_envelopeTimes.Count == 0) return new EnvelopeSeries { Rate = rate };
        var start = _envelopeTimes[0];
        var count = checked((int)Math.Round((_envelopeTimes[^1] - start) * rate) + 1);
        var broadband = new float[count];
        var highBand = new float[count];
        Array.Fill(broadband, float.NaN);
        Array.Fill(highBand, float.NaN);
        for (var i = 0; i < _envelopeTimes.Count; i++)
        {
            var slot = (int)Math.Round((_envelopeTimes[i] - start) * rate);
            if (slot < 0 || slot >= count) continue;
            broadband[slot] = _broadband[i];
            highBand[slot] = _highBand[i];
        }

        return new EnvelopeSeries { Rate = rate, StartTime = start, Broadband = broadband, HighBand = highBand };
    }

    private SpectrogramSeries CreateSpectrogram(double[] time, byte[] data) => new()
    {
        Bins = _config.SpectrogramBins,
        MinHz = _config.SpectrogramMinHz,
        MaxHz = _config.NyquistHz,
        FloorDb = _config.SpectrogramFloorDb,
        CeilingDb = _config.SpectrogramCeilingDb,
        Time = time,
        Data = data,
    };
}
