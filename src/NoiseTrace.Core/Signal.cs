namespace NoiseTrace.Core.Signal;

public enum WindowKind
{
    Rectangular,
    Hann,
    Hamming,
    Blackman,
    BlackmanHarris,
    FlatTop,
}

public enum FrequencyScale { Logarithmic, Linear }

/// <summary>One frequency band (FFT bins are summed on a power basis between <see cref="LowHz"/> and <see cref="HighHz"/>).</summary>
public readonly record struct FrequencyBand(double LowHz, double HighHz, double CenterHz)
{
    public bool Contains(double hz) => hz >= LowHz && hz < HighHz;

    /// <summary>Short neutral label such as "31.5 Hz" or "12.5 kHz".</summary>
    public string Label => FormatHz(CenterHz);

    public static string FormatHz(double hz) =>
        hz >= 1000
            ? (hz / 1000).ToString(hz >= 10000 ? "0.#" : "0.##", System.Globalization.CultureInfo.InvariantCulture) + " kHz"
            : hz.ToString(hz >= 100 ? "0" : "0.#", System.Globalization.CultureInfo.InvariantCulture) + " Hz";
}

/// <summary>
/// Fixed parameters of the *recorded* analysis stream. They are chosen from the sample rate once, stored with the
/// session, and are independent of whatever FFT size the user picks for the live display.
/// </summary>
public sealed record AnalysisConfig
{
    public required int SampleRate { get; init; }
    /// <summary>
    /// FFT length for feature extraction (power of two, about 0.34 s of audio at any sample rate: 16384 at 44.1/48 kHz,
    /// i.e. 2.9 Hz bins). Fine frequency resolution matters more than time resolution here: tones, hum and fan orders
    /// are narrow; fast events are captured by the 250 Hz envelope stream instead.
    /// </summary>
    public required int FftSize { get; init; }
    /// <summary>Hop between feature frames in samples (FftSize / 4 by default, about 11.7 frames per second).</summary>
    public required int HopSize { get; init; }
    public WindowKind Window { get; init; } = WindowKind.Hann;
    /// <summary>Bands whose levels are stored per frame (third-octave from 25 Hz to Nyquist by default).</summary>
    public required IReadOnlyList<FrequencyBand> Bands { get; init; }
    /// <summary>Maximum number of tonal peaks stored per frame.</summary>
    public int MaxTones { get; init; } = 8;
    /// <summary>Rate of the fine-grained level envelope used for periodicity analysis (Hz).</summary>
    public int EnvelopeRate { get; init; } = 250;
    /// <summary>Number of log-spaced frequency rows stored per spectrogram column.</summary>
    public int SpectrogramBins { get; init; } = 256;
    public double SpectrogramMinHz { get; init; } = 20;
    /// <summary>dB range mapped onto the 8-bit stored spectrogram.</summary>
    public float SpectrogramFloorDb { get; init; } = -130f;
    public float SpectrogramCeilingDb { get; init; } = -10f;

    public double FrameRate => SampleRate / (double)HopSize;
    public double BinHz => SampleRate / (double)FftSize;
    public double NyquistHz => SampleRate / 2.0;

    /// <summary>The standard configuration for a sample rate.</summary>
    public static AnalysisConfig ForSampleRate(int sampleRate)
    {
        if (sampleRate < 8000) throw new ArgumentOutOfRangeException(nameof(sampleRate));
        var fft = 1024;
        while (fft < sampleRate * 0.3) fft <<= 1; // 16384 at 44.1/48 kHz, 32768 at 88.2/96 kHz, 65536 at 176.4/192 kHz
        return new AnalysisConfig
        {
            SampleRate = sampleRate,
            FftSize = fft,
            HopSize = fft / 4,
            Bands = ThirdOctaveBands(25, sampleRate / 2.0),
        };
    }

    /// <summary>Base-10 third-octave bands (IEC 61260-1 nominal centres) whose centre lies in [minHz, maxHz * 0.9].</summary>
    public static IReadOnlyList<FrequencyBand> ThirdOctaveBands(double minHz, double maxHz)
    {
        var bands = new List<FrequencyBand>();
        for (var n = -20; n <= 16; n++) // 10 Hz .. 40 kHz
        {
            var centre = 1000.0 * Math.Pow(10, n / 10.0);
            if (centre < minHz * 0.99) continue;
            var low = centre * Math.Pow(10, -1 / 20.0);
            var high = centre * Math.Pow(10, 1 / 20.0);
            if (low >= maxHz) break;
            bands.Add(new FrequencyBand(low, Math.Min(high, maxHz), centre));
        }
        return bands;
    }
}

/// <summary>A narrow-band (tonal) component found in one analysis frame.</summary>
public readonly record struct TonalPeak(float FrequencyHz, float LevelDb, float ProminenceDb)
{
    /// <summary>Interpolated frequency of the peak.</summary>
    public float FrequencyHz { get; init; } = FrequencyHz;
    /// <summary>Level of the tone in dBFS (0 dBFS = full-scale sine), corrected for window gain.</summary>
    public float LevelDb { get; init; } = LevelDb;
    /// <summary>
    /// Tone-to-noise ratio in dB following ECMA-418-1: the level of the tone minus the level of the masking noise
    /// in the critical band centred on it (tone excluded). Being a ratio inside one critical band it needs no
    /// microphone calibration. Roughly: below 0 dB hardly noticeable, above 8 dB (13 dB below ~1 kHz) "prominent".
    /// </summary>
    public float ProminenceDb { get; init; } = ProminenceDb;
}

/// <summary>
/// Compact description of one analysis window (about a third of a second, advancing by one hop). This is what gets
/// recorded for every session and what the analysis engine reasons about; the raw audio is optional.
/// </summary>
public sealed class FeatureFrame
{
    /// <summary>Centre time of the analysis window (clock seconds live; session seconds once recorded).</summary>
    public double Time;
    /// <summary>RMS level over the hop in dBFS (full-scale sine = 0 dBFS, i.e. AES17 convention).</summary>
    public float RmsDb;
    /// <summary>Absolute sample peak over the hop in dBFS (peak convention: |x| = 1 is 0 dBFS).</summary>
    public float PeakDb;
    /// <summary>Fraction (0..1) of samples in the hop at or beyond the clipping threshold.</summary>
    public float ClipFraction;
    /// <summary>Median of the spectrum's noise-floor estimate in dBFS per bin (broadband floor indicator).</summary>
    public float NoiseFloorDb;
    /// <summary>Power-weighted mean frequency of the spectrum, Hz.</summary>
    public float CentroidHz;
    /// <summary>Spectral flatness 0..1 (geometric mean / arithmetic mean of power): ~1 noise-like, ~0 tonal.</summary>
    public float Flatness;
    /// <summary>Half-wave rectified spectral flux versus the previous frame, in dB (onset strength).</summary>
    public float FluxDb;
    /// <summary>Excess kurtosis of the hop's samples: large for clicks/ticks, ~0 for noise, -1.5 for a sine.</summary>
    public float Kurtosis;
    /// <summary>Per-band level in dBFS, aligned with <see cref="AnalysisConfig.Bands"/>.</summary>
    public float[] BandDb = [];
    /// <summary>Tonal peaks, strongest prominence first. Length ≤ <see cref="AnalysisConfig.MaxTones"/>.</summary>
    public TonalPeak[] Tones = [];
    /// <summary>True when samples were lost immediately before this frame.</summary>
    public bool Discontinuity;
}

/// <summary>A full-resolution spectrum for display.</summary>
public sealed class SpectrumFrame
{
    public double Time;
    public int SampleRate;
    public int FftSize;
    /// <summary>Magnitude per bin in dBFS (bins 0..FftSize/2 inclusive), window-gain corrected for sinusoids.</summary>
    public float[] MagnitudeDb = [];
    public double BinHz => SampleRate / (double)FftSize;
}

/// <summary>Columnar storage of recorded feature frames (one array element per frame).</summary>
public sealed class FeatureSeries
{
    public required AnalysisConfig Config { get; init; }
    public int Count => Time.Length;
    public double[] Time { get; init; } = [];
    public float[] RmsDb { get; init; } = [];
    public float[] PeakDb { get; init; } = [];
    public float[] ClipFraction { get; init; } = [];
    public float[] NoiseFloorDb { get; init; } = [];
    public float[] CentroidHz { get; init; } = [];
    public float[] Flatness { get; init; } = [];
    public float[] FluxDb { get; init; } = [];
    public float[] Kurtosis { get; init; } = [];
    public bool[] Discontinuity { get; init; } = [];
    /// <summary>[band][frame]</summary>
    public float[][] BandDb { get; init; } = [];
    /// <summary>[frame][tone]</summary>
    public TonalPeak[][] Tones { get; init; } = [];

    public static FeatureSeries FromFrames(AnalysisConfig config, IReadOnlyList<FeatureFrame> frames)
    {
        var n = frames.Count;
        var bands = config.Bands.Count;
        var series = new FeatureSeries
        {
            Config = config,
            Time = new double[n],
            RmsDb = new float[n],
            PeakDb = new float[n],
            ClipFraction = new float[n],
            NoiseFloorDb = new float[n],
            CentroidHz = new float[n],
            Flatness = new float[n],
            FluxDb = new float[n],
            Kurtosis = new float[n],
            Discontinuity = new bool[n],
            BandDb = new float[bands][],
            Tones = new TonalPeak[n][],
        };
        for (var b = 0; b < bands; b++) series.BandDb[b] = new float[n];
        for (var i = 0; i < n; i++)
        {
            var f = frames[i];
            series.Time[i] = f.Time;
            series.RmsDb[i] = f.RmsDb;
            series.PeakDb[i] = f.PeakDb;
            series.ClipFraction[i] = f.ClipFraction;
            series.NoiseFloorDb[i] = f.NoiseFloorDb;
            series.CentroidHz[i] = f.CentroidHz;
            series.Flatness[i] = f.Flatness;
            series.FluxDb[i] = f.FluxDb;
            series.Kurtosis[i] = f.Kurtosis;
            series.Discontinuity[i] = f.Discontinuity;
            for (var b = 0; b < bands; b++)
                series.BandDb[b][i] = b < f.BandDb.Length ? f.BandDb[b] : float.NaN;
            series.Tones[i] = f.Tones;
        }
        return series;
    }
}

/// <summary>Recorded spectrogram: log-frequency rows quantised to 8 bits, one column per feature frame.</summary>
public sealed class SpectrogramSeries
{
    public required int Bins { get; init; }
    public required double MinHz { get; init; }
    public required double MaxHz { get; init; }
    public required float FloorDb { get; init; }
    public required float CeilingDb { get; init; }
    public double[] Time { get; init; } = [];
    /// <summary>Column-major: column c occupies [c * Bins, (c + 1) * Bins). Row 0 is the lowest frequency.</summary>
    public byte[] Data { get; init; } = [];
    public int Columns => Time.Length;

    /// <summary>Centre frequency of a row (log-spaced between MinHz and MaxHz).</summary>
    public double RowToHz(double row) => MinHz * Math.Pow(MaxHz / MinHz, (row + 0.5) / Bins);

    public double HzToRow(double hz) => Math.Log(hz / MinHz) / Math.Log(MaxHz / MinHz) * Bins - 0.5;

    public float ByteToDb(byte value) => FloorDb + (CeilingDb - FloorDb) * (value / 255f);

    public byte DbToByte(float db)
    {
        var t = (db - FloorDb) / (CeilingDb - FloorDb);
        return (byte)Math.Clamp((int)MathF.Round(t * 255f), 0, 255);
    }
}

/// <summary>Fine-grained broadband level envelope (linear RMS per block) used to find repeating ticks/knocks.</summary>
public sealed class EnvelopeSeries
{
    /// <summary>Envelope sample rate in Hz.</summary>
    public required double Rate { get; init; }
    /// <summary>Session time of the first envelope value.</summary>
    public double StartTime { get; init; }
    /// <summary>Linear RMS of each block over the full band.</summary>
    public float[] Broadband { get; init; } = [];
    /// <summary>Linear RMS of each block after a ~2 kHz high-pass (emphasises clicks and scraping).</summary>
    public float[] HighBand { get; init; } = [];
    public int Count => Broadband.Length;
}
