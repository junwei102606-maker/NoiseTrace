namespace NoiseTrace.Dsp;

/// <summary>
/// Critical-band formulas of ECMA-418-1 (3rd edition) used for the tone-to-noise ratio. The standard covers
/// 89.1 Hz to 11.2 kHz; outside that range the same formulas are extrapolated, which is our own extension.
/// </summary>
public static class CriticalBand
{
    /// <summary>Width of the critical band centred on a tone, in hertz (162 Hz at 1 kHz).</summary>
    public static double WidthHz(double toneHz)
    {
        var khz = toneHz / 1000;
        return 25 + 75 * Math.Pow(1 + 1.4 * khz * khz, 0.69);
    }

    /// <summary>Lower and upper edge of the critical band: arithmetic around the tone up to 500 Hz, geometric above.</summary>
    public static (double LowHz, double HighHz) Edges(double toneHz)
    {
        var width = WidthHz(toneHz);
        var low = toneHz <= 500
            ? toneHz - width / 2
            : (Math.Sqrt(width * width + 4 * toneHz * toneHz) - width) / 2;
        return (low, low + width);
    }

    /// <summary>
    /// Two tones closer than this are perceived as one and their levels are combined. From 1 kHz on, all tones within
    /// one critical band count as close, so the result is infinite.
    /// </summary>
    public static double ProximityHz(double toneHz) => toneHz >= 1000
        ? double.PositiveInfinity
        : 21 * Math.Pow(10, 1.2 * Math.Pow(Math.Abs(Math.Log10(toneHz / 212)), 1.8));

    /// <summary>Tone-to-noise ratio from which the standard calls a tone "prominent" (8 dB from 1 kHz, more below).</summary>
    public static double ProminentToneToNoiseDb(double toneHz) =>
        toneHz >= 1000 ? 8 : 8 + 8.33 * Math.Log10(1000 / toneHz);
}
