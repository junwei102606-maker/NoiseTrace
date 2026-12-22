using NoiseTrace.Core;
using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Signal;
using NoiseTrace.Dsp.Internal;

namespace NoiseTrace.Dsp;

/// <summary>Display settings of a <see cref="SpectrumAnalyzer"/>.</summary>
public sealed record SpectrumAnalyzerOptions
{
    /// <summary>FFT length: a power of two from 1024 to 65536.</summary>
    public int FftSize { get; init; } = 4096;

    /// <summary>Window function.</summary>
    public WindowKind Window { get; init; } = WindowKind.Hann;

    /// <summary>Spectra published per second (1 to 200).</summary>
    public double UpdatesPerSecond { get; init; } = 30;

    /// <summary>Time constant of the exponential averaging of power, in seconds. 0 switches averaging off.</summary>
    public double AveragingSeconds { get; init; } = 0.15;

    /// <summary>How long a peak is held before it starts to fall. May be infinite.</summary>
    public double PeakHoldSeconds { get; init; } = 5;

    /// <summary>How fast an expired peak falls.</summary>
    public double PeakDecayDbPerSecond { get; init; } = 20;

    internal void Validate()
    {
        if (!Fft.IsSupportedSize(FftSize) || FftSize is < SpectrumAnalyzer.MinFftSize or > SpectrumAnalyzer.MaxFftSize)
            throw new ArgumentOutOfRangeException(nameof(FftSize), FftSize, "Expected a power of two from 1024 to 65536.");
        if (!Enum.IsDefined(Window)) throw new ArgumentOutOfRangeException(nameof(Window), Window, null);
        if (!(UpdatesPerSecond is >= 1 and <= 200))
            throw new ArgumentOutOfRangeException(nameof(UpdatesPerSecond), UpdatesPerSecond, "Expected 1 to 200.");
        if (!(AveragingSeconds is >= 0 and <= 600))
            throw new ArgumentOutOfRangeException(nameof(AveragingSeconds), AveragingSeconds, "Expected 0 to 600 s.");
        if (!(PeakHoldSeconds >= 0))
            throw new ArgumentOutOfRangeException(nameof(PeakHoldSeconds), PeakHoldSeconds, "Must not be negative.");
        if (!(PeakDecayDbPerSecond > 0))
            throw new ArgumentOutOfRangeException(nameof(PeakDecayDbPerSecond), PeakDecayDbPerSecond, "Must be positive.");
    }
}

/// <summary>
/// Streaming spectrum for the live display. Feed it audio blocks; read the averaged spectrum and the peak-hold trace
/// either by polling <see cref="TryGetLatest"/> or from the <see cref="SpectrumReady"/> callback.
/// <para>Every sample contributes: when the update interval is longer than half a window, several transforms are
/// power-averaged per published spectrum, so short sounds are never skipped.</para>
/// <para>Threading: <see cref="Process(in AudioBlock)"/> is called by one thread at a time (the analysis thread). All
/// other members may be used from any thread at any time.</para>
/// </summary>
public sealed class SpectrumAnalyzer
{
    /// <summary>Smallest FFT length accepted by <see cref="SpectrumAnalyzerOptions.FftSize"/>.</summary>
    public const int MinFftSize = 1024;

    /// <summary>Largest FFT length accepted by <see cref="SpectrumAnalyzerOptions.FftSize"/>.</summary>
    public const int MaxFftSize = 65536;

    private readonly Lock _gate = new();

    // Shared state, guarded by _gate.
    private SpectrumAnalyzerOptions _options;
    private long _resetCount;
    private long _peakResetCount;
    private long _version;
    private bool _hasSpectrum;
    private float[] _publishedDb = [];
    private float[] _publishedPeakDb = [];
    private double _publishedTime;
    private int _publishedSampleRate;
    private int _publishedFftSize;

    // Owned by the processing thread.
    private readonly SampleHistory _history = new(MaxFftSize);
    private SpectrumAnalyzerOptions? _active;
    private long _seenReset;
    private long _seenPeakReset;
    private int _sampleRate;
    private SampleTimeline? _timeline;
    private PowerSpectrum? _spectrum;
    private float[] _samples = [];
    private float[] _power = [];
    private float[] _intervalPower = [];
    private float[] _averagePower = [];
    private float[] _peakAge = [];
    private SpectrumFrame _live = new();
    private SpectrumFrame _peak = new();
    private long _segmentStart;     // first sample after the last loss
    private long _nextTransform;    // absolute index at which the next window ends
    private int _hop;
    private int _transformsPerUpdate;
    private int _transforms;
    private bool _averageValid;
    private bool _peakValid;
    private double _lastTime = double.NegativeInfinity;

    /// <summary>Creates an analyser with the given (or default) options.</summary>
    public SpectrumAnalyzer(SpectrumAnalyzerOptions? options = null)
    {
        _options = options ?? new SpectrumAnalyzerOptions();
        _options.Validate();
    }

    /// <summary>
    /// Display settings. May be replaced while running; the change takes effect with the next block. Changing the FFT
    /// size or window restarts averaging and peak hold but reuses the audio already received, so the display updates
    /// at once.
    /// </summary>
    public SpectrumAnalyzerOptions Options
    {
        get
        {
            lock (_gate) return _options;
        }
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            value.Validate();
            lock (_gate) _options = value;
        }
    }

    /// <summary>Increases whenever a new spectrum is published or the analyser is reset.</summary>
    public long Version => Interlocked.Read(ref _version);

    /// <summary>
    /// Raised on the processing thread for every published spectrum: the averaged spectrum and the peak-hold trace.
    /// Both frames are reused; copy what you need before returning.
    /// </summary>
    public event Action<SpectrumFrame, SpectrumFrame>? SpectrumReady;

    /// <summary>
    /// Copies the latest spectrum when it is newer than <paramref name="version"/> and updates
    /// <paramref name="version"/>. Start with 0. The arrays inside the destination frames are reused when their length
    /// fits, so polling with the same frames does not allocate.
    /// </summary>
    /// <param name="version">Version of the spectrum the caller already has.</param>
    /// <param name="destination">Receives the averaged spectrum.</param>
    /// <param name="peakHold">Receives the peak-hold trace when not null.</param>
    /// <returns>False when there is nothing newer or no spectrum at all (see <see cref="HasSpectrum"/>).</returns>
    public bool TryGetLatest(ref long version, SpectrumFrame destination, SpectrumFrame? peakHold = null)
    {
        ArgumentNullException.ThrowIfNull(destination);
        if (Version == version) return false;
        lock (_gate)
        {
            version = _version;
            if (!_hasSpectrum) return false;
            CopyTo(destination, _publishedDb);
            if (peakHold is not null) CopyTo(peakHold, _publishedPeakDb);
            return true;
        }
    }

    /// <summary>Whether a spectrum is available (false before the first full window and after <see cref="Reset"/>).</summary>
    public bool HasSpectrum
    {
        get
        {
            lock (_gate) return _hasSpectrum;
        }
    }

    /// <summary>Forgets all audio, averages and peaks, and withdraws the published spectrum.</summary>
    public void Reset()
    {
        lock (_gate)
        {
            _resetCount++;
            _hasSpectrum = false;
            _version++;
        }
    }

    /// <summary>Restarts the peak-hold trace from the next spectrum.</summary>
    public void ResetPeakHold()
    {
        lock (_gate) _peakResetCount++;
    }

    /// <summary>Feeds one block of audio.</summary>
    public void Process(in AudioBlock block) =>
        Process(block.Samples.Span, block.SampleRate, block.Timestamp, block.Flags);

    /// <summary>Feeds audio samples.</summary>
    /// <param name="samples">Mono samples, full scale = ±1.</param>
    /// <param name="sampleRate">Sample rate; a change restarts the analyser.</param>
    /// <param name="timestamp">Clock time of the first sample.</param>
    /// <param name="flags"><see cref="AudioBlockFlags.Discontinuity"/> restarts the analysis window.</param>
    public void Process(ReadOnlySpan<float> samples, int sampleRate, double timestamp,
        AudioBlockFlags flags = AudioBlockFlags.None)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(sampleRate, 1);
        ApplyChanges(sampleRate);
        if ((flags & AudioBlockFlags.Discontinuity) != 0) RestartWindow();
        foreach (var run in new UsableRuns(samples))
        {
            if (run.AfterGap || _openGap) RestartWindow();
            _openGap = false;
            Append(samples.Slice(run.Offset, run.Length), timestamp + run.Offset / (double)sampleRate);
        }
        _openGap |= UsableRuns.EndsInGap(samples);
    }

    private bool _openGap;

    private void ApplyChanges(int sampleRate)
    {
        SpectrumAnalyzerOptions options;
        long reset, peakReset;
        lock (_gate)
        {
            options = _options;
            reset = _resetCount;
            peakReset = _peakResetCount;
        }

        if (sampleRate != _sampleRate)
        {
            _sampleRate = sampleRate;
            _timeline = new SampleTimeline(sampleRate, MaxFftSize);
            _active = null;
            _segmentStart = _history.End;
            _averageValid = _peakValid = false;
            _lastTime = double.NegativeInfinity;
        }

        if (reset != _seenReset)
        {
            _seenReset = reset;
            _averageValid = _peakValid = false;
            _lastTime = double.NegativeInfinity;
            RestartWindow();
        }

        if (peakReset != _seenPeakReset)
        {
            _seenPeakReset = peakReset;
            _peakValid = false;
        }

        if (!ReferenceEquals(options, _active)) Configure(options);
    }

    private void Configure(SpectrumAnalyzerOptions options)
    {
        _active = options;
        if (_spectrum is null || _spectrum.FftSize != options.FftSize || _spectrum.Window.Kind != options.Window)
        {
            _spectrum = new PowerSpectrum(options.FftSize, options.Window);
            var bins = _spectrum.BinCount;
            _samples = new float[options.FftSize];
            _power = new float[bins];
            _intervalPower = new float[bins];
            _averagePower = new float[bins];
            _peakAge = new float[bins];
            _live = new SpectrumFrame { MagnitudeDb = new float[bins] };
            _peak = new SpectrumFrame { MagnitudeDb = new float[bins] };
            _averageValid = _peakValid = false;
        }

        _live.SampleRate = _peak.SampleRate = _sampleRate;
        _live.FftSize = _peak.FftSize = options.FftSize;

        var interval = Math.Max(1, (int)Math.Round(_sampleRate / options.UpdatesPerSecond));
        _transformsPerUpdate = (interval + options.FftSize / 2 - 1) / (options.FftSize / 2);
        _hop = Math.Max(1, (int)Math.Round(interval / (double)_transformsPerUpdate));
        ScheduleFirstTransform();
    }

    /// <summary>Samples were lost: windows must not span the gap. Averages and peaks carry on.</summary>
    private void RestartWindow()
    {
        _segmentStart = _history.End;
        _timeline?.Clear();
        ScheduleFirstTransform();
    }

    private void ScheduleFirstTransform()
    {
        if (_active is null) return;
        var start = Math.Max(_segmentStart, _history.End - _history.Capacity);
        _nextTransform = Math.Max(start + _active.FftSize, _history.End + 1);
        _transforms = 0;
        Array.Clear(_intervalPower);
    }

    private void Append(ReadOnlySpan<float> samples, double timestamp)
    {
        _timeline!.Append(_history.End, samples.Length, timestamp);
        while (!samples.IsEmpty)
        {
            var take = (int)Math.Min(samples.Length, _nextTransform - _history.End);
            take = Math.Min(take, _history.Capacity);
            _history.Write(samples[..take]);
            samples = samples[take..];
            if (_history.End != _nextTransform) continue;
            _nextTransform += _hop;
            Transform();
        }
    }

    private void Transform()
    {
        var spectrum = _spectrum!;
        var start = _history.End - spectrum.FftSize;
        _history.Read(start, _samples);
        spectrum.Compute(_samples, _power);
        VectorMath.AddScaled(_power, 1, _intervalPower);
        if (++_transforms < _transformsPerUpdate) return;

        var options = _active!;
        var dt = _hop * _transforms / (double)_sampleRate;
        var scale = 1f / _transforms;
        if (!_averageValid || options.AveragingSeconds <= 0)
        {
            for (var i = 0; i < _averagePower.Length; i++) _averagePower[i] = _intervalPower[i] * scale;
            _averageValid = true;
        }
        else
        {
            var weight = (float)(1 - Math.Exp(-dt / options.AveragingSeconds));
            for (var i = 0; i < _averagePower.Length; i++)
                _averagePower[i] += weight * (_intervalPower[i] * scale - _averagePower[i]);
        }

        Array.Clear(_intervalPower);
        _transforms = 0;

        PowerSpectrum.ToDb(_averagePower, _live.MagnitudeDb);
        UpdatePeaks((float)dt, options);
        Publish(start);
    }

    private void UpdatePeaks(float dt, SpectrumAnalyzerOptions options)
    {
        var live = _live.MagnitudeDb;
        var peak = _peak.MagnitudeDb;
        if (!_peakValid)
        {
            live.CopyTo(peak, 0);
            Array.Clear(_peakAge);
            _peakValid = true;
            return;
        }

        var hold = options.PeakHoldSeconds;
        var fall = (float)(options.PeakDecayDbPerSecond * dt);
        for (var i = 0; i < live.Length; i++)
        {
            if (live[i] >= peak[i])
            {
                peak[i] = live[i];
                _peakAge[i] = 0;
                continue;
            }

            _peakAge[i] += dt;
            if (_peakAge[i] > hold) peak[i] = MathF.Max(peak[i] - fall, live[i]);
        }
    }

    private void Publish(long windowStart)
    {
        var time = _timeline!.CentreTime(windowStart, windowStart + _active!.FftSize);

        // Switching to a longer FFT moves the window centre back; wait until time advances again so that readers can
        // rely on non-decreasing times. A jump of more than a few seconds is a different clock and is accepted.
        if (time <= _lastTime && time > _lastTime - 5) return;
        _lastTime = time;
        _live.Time = _peak.Time = time;

        lock (_gate)
        {
            if (_resetCount != _seenReset) return; // reset while this block was being processed
            if (_publishedDb.Length != _live.MagnitudeDb.Length)
            {
                _publishedDb = new float[_live.MagnitudeDb.Length];
                _publishedPeakDb = new float[_live.MagnitudeDb.Length];
            }

            _live.MagnitudeDb.CopyTo(_publishedDb, 0);
            _peak.MagnitudeDb.CopyTo(_publishedPeakDb, 0);
            _publishedTime = time;
            _publishedSampleRate = _sampleRate;
            _publishedFftSize = _active.FftSize;
            _hasSpectrum = true;
            _version++;
        }

        SpectrumReady?.Invoke(_live, _peak);
    }

    private void CopyTo(SpectrumFrame frame, float[] source)
    {
        if (frame.MagnitudeDb.Length != source.Length) frame.MagnitudeDb = new float[source.Length];
        source.CopyTo(frame.MagnitudeDb, 0);
        frame.Time = _publishedTime;
        frame.SampleRate = _publishedSampleRate;
        frame.FftSize = _publishedFftSize;
    }
}
