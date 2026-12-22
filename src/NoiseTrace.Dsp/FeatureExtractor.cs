using NoiseTrace.Core;
using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Signal;
using NoiseTrace.Dsp.Internal;

namespace NoiseTrace.Dsp;

/// <summary>Receives the output of a <see cref="FeatureExtractor"/>, on the thread that feeds it.</summary>
public interface IFeatureSink
{
    /// <summary>One analysis window is complete.</summary>
    /// <param name="frame">A new object owned by the receiver.</param>
    /// <param name="spectrogramDb">
    /// The spectrogram column of the same window: <see cref="AnalysisConfig.SpectrogramBins"/> dBFS values, log-spaced
    /// from <see cref="AnalysisConfig.SpectrogramMinHz"/> to Nyquist, row 0 lowest. Only valid during the call.
    /// </param>
    void OnFrame(FeatureFrame frame, ReadOnlySpan<float> spectrogramDb);

    /// <summary>One envelope block is complete (<see cref="AnalysisConfig.EnvelopeRate"/> per second).</summary>
    /// <param name="time">Centre time of the block. Consecutive blocks are adjacent except after lost samples.</param>
    /// <param name="broadband">Linear RMS over the full band.</param>
    /// <param name="highBand">Linear RMS above about 2 kHz.</param>
    void OnEnvelope(double time, float broadband, float highBand);
}

/// <summary>
/// Turns a stream of audio into the recorded analysis stream: feature frames, spectrogram columns and the level
/// envelope, exactly as documented on <see cref="FeatureFrame"/>. The result does not depend on how the stream is cut
/// into blocks.
/// <para>Not thread-safe: feed it from one thread (the analysis thread). Per hop it allocates only the
/// <see cref="FeatureFrame"/> it hands over.</para>
/// </summary>
public sealed class FeatureExtractor
{
    /// <summary>Corner of the high-pass used for the high band of the envelope (fourth-order Butterworth).</summary>
    public const double HighBandHz = 2000;

    /// <summary>Samples at or beyond this magnitude (-0.1 dBFS) count towards <see cref="FeatureFrame.ClipFraction"/>.</summary>
    public const float ClipThreshold = ClipDetector.HardThreshold;

    private const double MinDescriptorHz = 20;
    private const double MinFlatnessHz = 100;
    private const double MaxFlatnessHz = 8000;
    private const int FlatnessGroup = 8;
    private const double MaxGapForAveraging = 1.0;

    private readonly IFeatureSink _sink;
    private readonly int _size;
    private readonly int _hop;
    private readonly PowerSpectrum _spectrum;
    private readonly LogSpectrumMapper _mapper;
    private readonly ToneFinder _tones;
    private readonly BandSum[] _bands;
    private readonly BandSum[] _fluxBands;

    private readonly SampleHistory _raw;
    private readonly SampleHistory _conditioned;
    private readonly SampleTimeline _timeline;
    private readonly DcBlocker _dc;
    private readonly BiquadFilter _highPass;

    private readonly float[] _conditionedBlock = new float[4096];
    private readonly float[] _samples;
    private readonly float[] _rawHop;
    private readonly float[] _power;
    private readonly float[] _scratch;
    private readonly float[] _spectrogram;
    private readonly float[] _fluxLevels;
    private readonly float[] _previousFluxLevels;

    private long _segmentStart;
    private long _nextFrameEnd;
    private bool _pendingDiscontinuity;
    private bool _openGap;
    private bool _hasPrevious;
    private double _expectedTime = double.NaN;

    private long _envelopeIndex;
    private long _envelopeStart;
    private long _envelopeEnd;
    private double _envelopeSum;
    private double _envelopeHighSum;

    /// <summary>Creates an extractor.</summary>
    /// <param name="config">Analysis parameters; the audio must have <see cref="AnalysisConfig.SampleRate"/>.</param>
    /// <param name="sink">Receiver of the results.</param>
    public FeatureExtractor(AnalysisConfig config, IFeatureSink sink)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(sink);
        if (config.SampleRate < 8000) throw new ArgumentException("The sample rate must be at least 8 kHz.", nameof(config));
        if (!Fft.IsSupportedSize(config.FftSize) || config.FftSize < 1024)
            throw new ArgumentException("The FFT size must be a power of two of at least 1024.", nameof(config));
        if (config.HopSize < 1 || config.HopSize > config.FftSize)
            throw new ArgumentException("The hop must lie between 1 and the FFT size.", nameof(config));
        if (config.EnvelopeRate < 1 || config.EnvelopeRate > config.SampleRate / 8)
            throw new ArgumentException("The envelope rate is out of range.", nameof(config));
        if (config.SpectrogramBins < 1 || !(config.SpectrogramMinHz > 0 && config.SpectrogramMinHz < config.NyquistHz))
            throw new ArgumentException("The spectrogram axis is invalid.", nameof(config));
        if (config.MaxTones < 0) throw new ArgumentException("MaxTones must not be negative.", nameof(config));

        Config = config;
        _sink = sink;
        _size = config.FftSize;
        _hop = config.HopSize;
        _spectrum = new PowerSpectrum(_size, config.Window);
        var bins = _spectrum.BinCount;
        _mapper = new LogSpectrumMapper(bins, config.BinHz, config.SpectrogramBins, config.SpectrogramMinHz, config.NyquistHz);
        _tones = new ToneFinder(bins, config.BinHz, _spectrum.Window, _hop, config.MaxTones);
        _bands = [.. config.Bands.Select(b => new BandSum(b.LowHz, b.HighHz, config.BinHz, bins))];
        _fluxBands = CreateFluxBands(config.BinHz, bins);
        _fluxLevels = new float[_fluxBands.Length];
        _previousFluxLevels = new float[_fluxBands.Length];

        _raw = new SampleHistory(_size);
        _conditioned = new SampleHistory(_size);
        _timeline = new SampleTimeline(config.SampleRate, _size);
        _dc = new DcBlocker(config.SampleRate);
        _highPass = BiquadFilter.HighPass4(config.SampleRate, Math.Min(HighBandHz, config.SampleRate * 0.4));
        _samples = new float[_size];
        _rawHop = new float[_hop];
        _power = new float[bins];
        _scratch = new float[bins];
        _spectrogram = new float[config.SpectrogramBins];
        StartSegment();
    }

    /// <summary>The analysis parameters in use.</summary>
    public AnalysisConfig Config { get; }

    /// <summary>Feeds one block of audio.</summary>
    /// <exception cref="ArgumentException">The block has another sample rate than <see cref="Config"/>.</exception>
    public void Process(in AudioBlock block)
    {
        if (block.SampleRate != Config.SampleRate)
            throw new ArgumentException(
                $"The block has {block.SampleRate} Hz but the analysis was configured for {Config.SampleRate} Hz.", nameof(block));
        Process(block.Samples.Span, block.Timestamp, block.Flags);
    }

    /// <summary>Feeds samples at <see cref="AnalysisConfig.SampleRate"/>.</summary>
    /// <param name="samples">Mono samples, full scale = ±1. Any length.</param>
    /// <param name="timestamp">Clock time of the first sample.</param>
    /// <param name="flags">
    /// <see cref="AudioBlockFlags.Discontinuity"/> restarts the analysis window and marks the next frame. NaN and
    /// infinite samples have the same effect.
    /// </param>
    public void Process(ReadOnlySpan<float> samples, double timestamp, AudioBlockFlags flags = AudioBlockFlags.None)
    {
        if ((flags & AudioBlockFlags.Discontinuity) != 0) OnLoss(timestamp);
        foreach (var run in new UsableRuns(samples))
        {
            var time = timestamp + run.Offset / (double)Config.SampleRate;
            if (run.AfterGap || _openGap) OnLoss(time);
            _openGap = false;
            Append(samples.Slice(run.Offset, run.Length), time);
            _expectedTime = time + run.Length / (double)Config.SampleRate;
        }
        _openGap |= UsableRuns.EndsInGap(samples);
    }

    /// <summary>Forgets everything, as if newly constructed. Samples of an incomplete window are discarded.</summary>
    public void Reset()
    {
        _dc.Reset();
        _tones.Reset();
        _pendingDiscontinuity = false;
        _expectedTime = double.NaN;
        _openGap = false;
        StartSegment();
    }

    private void OnLoss(double timestamp)
    {
        if (double.IsNaN(_expectedTime)) return; // nothing came before, so nothing was lost
        _pendingDiscontinuity = true;

        // Averages used for tone detection survive a glitch but not a long interruption.
        if (!(Math.Abs(timestamp - _expectedTime) <= MaxGapForAveraging)) _tones.Reset();
        StartSegment();
    }

    private void StartSegment()
    {
        _segmentStart = _raw.End;
        _nextFrameEnd = _segmentStart + _size;
        _timeline.Clear();
        _hasPrevious = false;
        _highPass.Reset();
        _envelopeIndex = 0;
        _envelopeStart = _segmentStart;
        _envelopeEnd = EnvelopeBoundary(1);
        _envelopeSum = _envelopeHighSum = 0;
    }

    /// <summary>End of the n-th envelope block; blocks alternate in length when the rate is not a divisor.</summary>
    private long EnvelopeBoundary(long n) => _segmentStart + n * Config.SampleRate / Config.EnvelopeRate;

    private void Append(ReadOnlySpan<float> samples, double timestamp)
    {
        _timeline.Append(_raw.End, samples.Length, timestamp);
        while (!samples.IsEmpty)
        {
            var take = (int)Math.Min(Math.Min(samples.Length, _conditionedBlock.Length),
                Math.Min(_nextFrameEnd, _envelopeEnd) - _raw.End);
            var part = samples[..take];
            var conditioned = _conditionedBlock.AsSpan(0, take);
            for (var i = 0; i < part.Length; i++)
            {
                var y = _dc.Process((double)part[i]);
                var high = _highPass.Process(y);
                _envelopeSum += y * y;
                _envelopeHighSum += high * high;
                conditioned[i] = (float)y;
            }

            _raw.Write(part);
            _conditioned.Write(conditioned);
            samples = samples[take..];
            if (_raw.End == _envelopeEnd) FinishEnvelopeBlock();
            if (_raw.End == _nextFrameEnd)
            {
                FinishFrame();
                _nextFrameEnd += _hop;
            }
        }
    }

    private void FinishEnvelopeBlock()
    {
        var count = _envelopeEnd - _envelopeStart;

        // The first block after a (re)start contains the settling of the high-pass, which would look like a click.
        if (_envelopeIndex > 0)
            _sink.OnEnvelope(_timeline.CentreTime(_envelopeStart, _envelopeEnd),
                (float)Math.Sqrt(_envelopeSum / count), (float)Math.Sqrt(_envelopeHighSum / count));
        _envelopeIndex++;
        _envelopeStart = _envelopeEnd;
        _envelopeEnd = EnvelopeBoundary(_envelopeIndex + 1);
        _envelopeSum = _envelopeHighSum = 0;
    }

    private void FinishFrame()
    {
        var start = _raw.End - _size;
        _conditioned.Read(start, _samples);
        var frame = new FeatureFrame
        {
            Time = _timeline.CentreTime(start, start + _size),
            Discontinuity = _pendingDiscontinuity,
        };
        _pendingDiscontinuity = false;

        // Sample statistics use the hop-sized middle of the window: consecutive frames then cover the stream without
        // gap or overlap, and every value belongs to the time stamp of the frame.
        var offset = (_size - _hop) / 2;
        DescribeSamples(frame, _samples.AsSpan(offset, _hop), start + offset);

        _spectrum.Compute(_samples, _power);
        frame.BandDb = new float[_bands.Length];
        for (var b = 0; b < _bands.Length; b++)
            frame.BandDb[b] = Db.FromPower(_bands[b].Sum(_power) / _spectrum.NoiseBandwidthBins);
        DescribeSpectrum(frame);
        frame.FluxDb = Flux();
        frame.Tones = _tones.Find(_power);
        var firstBin = Math.Max(1, (int)Math.Ceiling(MinDescriptorHz / Config.BinHz));
        var floor = _scratch.AsSpan(0, _power.Length - firstBin);
        _tones.CurrentFloor[firstBin..].CopyTo(floor);
        frame.NoiseFloorDb = Db.FromPower(OrderStatistics.Median(floor));

        PowerSpectrum.ToDb(_power, _scratch);
        _mapper.Map(_scratch, _spectrogram);
        _sink.OnFrame(frame, _spectrogram);
    }

    private void DescribeSamples(FeatureFrame frame, ReadOnlySpan<float> hop, long rawStart)
    {
        _raw.Read(rawStart, _rawHop);
        var peak = 0f;
        var clipped = 0;
        foreach (var x in _rawHop)
        {
            var magnitude = MathF.Abs(x);
            peak = MathF.Max(peak, magnitude);
            if (magnitude >= ClipThreshold) clipped++;
        }

        double mean = 0, meanSquare = 0;
        foreach (var x in hop)
        {
            mean += x;
            meanSquare += (double)x * x;
        }

        mean /= hop.Length;
        meanSquare /= hop.Length;
        double second = 0, fourth = 0;
        foreach (var x in hop)
        {
            var d = x - mean;
            var d2 = d * d;
            second += d2;
            fourth += d2 * d2;
        }

        second /= hop.Length;
        fourth /= hop.Length;
        frame.PeakDb = Db.FromAmplitude(peak);
        frame.ClipFraction = clipped / (float)_rawHop.Length;
        frame.RmsDb = Db.FromPower(2 * meanSquare);
        frame.Kurtosis = frame.RmsDb > Db.Floor && second > 0 ? (float)(fourth / (second * second) - 3) : 0;
    }

    private void DescribeSpectrum(FeatureFrame frame)
    {
        double total = 0, weighted = 0;
        for (var k = Math.Max(1, (int)Math.Ceiling(MinDescriptorHz / Config.BinHz)); k < _power.Length; k++)
        {
            total += _power[k];
            weighted += (double)_power[k] * k;
        }

        if (frame.RmsDb <= Db.Floor || total <= 0) return; // digital silence: centroid and flatness stay 0
        frame.CentroidHz = (float)(weighted / total * Config.BinHz);

        // Groups of neighbouring bins are averaged first. Without that, the random scatter of single bins would pull
        // the geometric mean of even perfectly white noise down to 0.56.
        double sum = 0, sumOfLogs = 0;
        var groups = 0;
        var last = Math.Min(MaxFlatnessHz, Config.NyquistHz * 0.9) / Config.BinHz;
        for (var k = (int)Math.Ceiling(MinFlatnessHz / Config.BinHz); k + FlatnessGroup <= last; k += FlatnessGroup)
        {
            double power = 1e-16;
            for (var i = k; i < k + FlatnessGroup; i++) power += _power[i];
            sum += power;
            sumOfLogs += Math.Log(power);
            groups++;
        }

        if (groups > 0) frame.Flatness = (float)Math.Min(1, Math.Exp(sumOfLogs / groups) / (sum / groups));
    }

    /// <summary>Mean rise of the sub-band levels since the previous frame; 0 when there is no previous frame.</summary>
    private float Flux()
    {
        double rise = 0;
        for (var b = 0; b < _fluxBands.Length; b++)
        {
            _fluxLevels[b] = Db.FromPower(_fluxBands[b].Sum(_power) / _spectrum.NoiseBandwidthBins);
            if (_hasPrevious) rise += Math.Max(0, _fluxLevels[b] - _previousFluxLevels[b]);
        }

        _fluxLevels.CopyTo(_previousFluxLevels, 0);
        _hasPrevious = true;
        return (float)(rise / _fluxBands.Length);
    }

    /// <summary>Sixth-octave bands from 50 Hz, at least 8 bins wide so that their levels are statistically steady.</summary>
    private static BandSum[] CreateFluxBands(double binHz, int bins)
    {
        var bands = new List<BandSum>();
        var nyquist = (bins - 1) * binHz;
        for (var low = 50.0; low < nyquist;)
        {
            var high = Math.Max(low * Math.Pow(2, 1 / 6.0), low + 8 * binHz);
            if (high + 8 * binHz > nyquist) high = nyquist;
            bands.Add(new BandSum(low, high, binHz, bins));
            low = high;
        }

        return [.. bands];
    }

    /// <summary>Sum of power over a frequency range; bins on the edges count by their overlap with the range.</summary>
    private readonly struct BandSum
    {
        private readonly int _first;
        private readonly int _last;
        private readonly double _firstWeight;
        private readonly double _lastWeight;

        public BandSum(double lowHz, double highHz, double binHz, int bins)
        {
            // Bin k stands for the range [k - 0.5, k + 0.5] * binHz.
            var low = Math.Clamp(lowHz / binHz + 0.5, 0.5, bins);
            var high = Math.Clamp(highHz / binHz + 0.5, low, bins);
            _first = Math.Min((int)low, bins - 1);
            _last = Math.Min((int)high, bins - 1);
            if (_first == _last)
            {
                _firstWeight = Math.Min(high - low, 1);
                _lastWeight = 0;
            }
            else
            {
                _firstWeight = _first + 1 - low;
                _lastWeight = Math.Min(high - _last, 1);
            }
        }

        public double Sum(ReadOnlySpan<float> power)
        {
            var sum = power[_first] * _firstWeight;
            if (_last == _first) return sum;
            for (var k = _first + 1; k < _last; k++) sum += power[k];
            return sum + power[_last] * _lastWeight;
        }
    }
}
