using SkiaSharp;

namespace NoiseTrace.Reporting.Charts;

/// <summary>
/// A 256-step colour scale generated from a handful of anchor colours. The anchors below are NoiseTrace's own
/// choices; steps between them are interpolated in the OKLab colour space so lightness changes evenly and the
/// scale reads the same in print as on screen.
/// </summary>
internal sealed class ColorMap
{
    private readonly SKColor[] _lut = new SKColor[256];

    private ColorMap(string name, ReadOnlySpan<SKColor> anchors)
    {
        Name = name;
        Span<(float L, float A, float B)> lab = stackalloc (float, float, float)[anchors.Length];
        for (var i = 0; i < anchors.Length; i++) lab[i] = ToOklab(anchors[i]);

        for (var i = 0; i < 256; i++)
        {
            var position = i / 255f * (anchors.Length - 1);
            var index = Math.Min((int)position, anchors.Length - 2);
            var t = position - index;
            var a = lab[index];
            var b = lab[index + 1];
            _lut[i] = FromOklab(a.L + (b.L - a.L) * t, a.A + (b.A - a.A) * t, a.B + (b.B - a.B) * t);
        }
    }

    public string Name { get; }

    /// <summary>Colour at a position 0..1 (clamped).</summary>
    public SKColor At(double t) => _lut[double.IsNaN(t) ? 0 : (int)Math.Clamp(Math.Round(t * 255), 0, 255)];

    public ReadOnlySpan<SKColor> Table => _lut;

    /// <summary>Spectrogram scale for dark charts: silence is near black, loud is pale yellow.</summary>
    public static ColorMap Ember { get; } = new("ember",
    [
        new SKColor(0x06, 0x07, 0x0B), new SKColor(0x1C, 0x13, 0x45), new SKColor(0x4B, 0x1D, 0x73),
        new SKColor(0x8C, 0x2A, 0x7B), new SKColor(0xCB, 0x43, 0x6A), new SKColor(0xF1, 0x78, 0x4B),
        new SKColor(0xF9, 0xB6, 0x5C), new SKColor(0xFC, 0xF2, 0xC4),
    ]);

    /// <summary>Spectrogram scale for print: silence is paper white (no ink), loud is deep indigo.</summary>
    public static ColorMap Paper { get; } = new("paper",
    [
        new SKColor(0xFF, 0xFF, 0xFF), new SKColor(0xFB, 0xEE, 0xD2), new SKColor(0xF6, 0xC9, 0x8C),
        new SKColor(0xEE, 0x92, 0x6E), new SKColor(0xD1, 0x5A, 0x80), new SKColor(0x92, 0x3F, 0x98),
        new SKColor(0x4D, 0x2C, 0x82), new SKColor(0x1B, 0x15, 0x42),
    ]);

    /// <summary>Acoustic-map field on a light background: quiet is nearly paper, loud is deep teal.</summary>
    public static ColorMap FieldLight { get; } = new("field-light",
    [
        new SKColor(0xF4, 0xF7, 0xF8), new SKColor(0xC9, 0xEB, 0xE4), new SKColor(0x7C, 0xD0, 0xC1),
        new SKColor(0x26, 0xA8, 0x95), new SKColor(0x08, 0x75, 0x67), new SKColor(0x06, 0x48, 0x40),
    ]);

    /// <summary>Acoustic-map field on a dark background: quiet is the surface colour, loud is bright mint.</summary>
    public static ColorMap FieldDark { get; } = new("field-dark",
    [
        new SKColor(0x10, 0x15, 0x19), new SKColor(0x12, 0x35, 0x32), new SKColor(0x17, 0x66, 0x5B),
        new SKColor(0x24, 0x9E, 0x8C), new SKColor(0x3F, 0xD9, 0xC1), new SKColor(0xD8, 0xFF, 0xF7),
    ]);

    /// <summary>Perceptual lightness (OKLab L, 0..1) of a colour. Used by tests to check monotonic scales.</summary>
    public static float Lightness(SKColor color) => ToOklab(color).L;

    // OKLab conversion (Björn Ottosson, public domain): sRGB -> linear -> LMS -> Lab and back.

    private static (float L, float A, float B) ToOklab(SKColor color)
    {
        var r = SrgbToLinear(color.Red / 255f);
        var g = SrgbToLinear(color.Green / 255f);
        var b = SrgbToLinear(color.Blue / 255f);

        var l = MathF.Cbrt(0.4122214708f * r + 0.5363325363f * g + 0.0514459929f * b);
        var m = MathF.Cbrt(0.2119034982f * r + 0.6806995451f * g + 0.1073969566f * b);
        var s = MathF.Cbrt(0.0883024619f * r + 0.2817188376f * g + 0.6299787005f * b);

        return (0.2104542553f * l + 0.7936177850f * m - 0.0040720468f * s,
                1.9779984951f * l - 2.4285922050f * m + 0.4505937099f * s,
                0.0259040371f * l + 0.7827717662f * m - 0.8086757660f * s);
    }

    private static SKColor FromOklab(float lightness, float a, float b)
    {
        var l = lightness + 0.3963377774f * a + 0.2158037573f * b;
        var m = lightness - 0.1055613458f * a - 0.0638541728f * b;
        var s = lightness - 0.0894841775f * a - 1.2914855480f * b;
        l = l * l * l;
        m = m * m * m;
        s = s * s * s;

        var red = 4.0767416621f * l - 3.3077115913f * m + 0.2309699292f * s;
        var green = -1.2684380046f * l + 2.6097574011f * m - 0.3413193965f * s;
        var blue = -0.0041960863f * l - 0.7034186147f * m + 1.7076147010f * s;
        return new SKColor(ToByte(LinearToSrgb(red)), ToByte(LinearToSrgb(green)), ToByte(LinearToSrgb(blue)));
    }

    private static float SrgbToLinear(float c) => c <= 0.04045f ? c / 12.92f : MathF.Pow((c + 0.055f) / 1.055f, 2.4f);

    private static float LinearToSrgb(float c)
    {
        c = Math.Clamp(c, 0f, 1f);
        return c <= 0.0031308f ? c * 12.92f : 1.055f * MathF.Pow(c, 1 / 2.4f) - 0.055f;
    }

    private static byte ToByte(float c) => (byte)Math.Clamp((int)MathF.Round(c * 255f), 0, 255);
}
