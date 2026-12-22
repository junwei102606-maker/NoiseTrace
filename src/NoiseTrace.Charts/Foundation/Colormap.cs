using SkiaSharp;

namespace NoiseTrace.Charts;

/// <summary>The built-in colour maps for spectrograms and heat maps.</summary>
public enum ColormapKind
{
    /// <summary>Near-black through purple and salmon to pale yellow. Default: zero blends into a dark plot background.</summary>
    Magma,

    /// <summary>Dark purple through blue-green to yellow.</summary>
    Viridis,

    /// <summary>Near-black through purple, red and orange to pale yellow.</summary>
    Inferno,

    /// <summary>High-contrast rainbow. Not perceptually uniform: its lightness rises and falls again.</summary>
    Turbo,

    /// <summary>Black through blue to white.</summary>
    Ice,

    /// <summary>Black to white.</summary>
    Grayscale,
}

/// <summary>An anchor of a colour map in the OKLCH colour space (lightness, chroma, hue).</summary>
/// <param name="Position">Where the anchor sits along the map, 0..1.</param>
/// <param name="Lightness">Perceptual lightness, 0 (black) .. 1 (white).</param>
/// <param name="Chroma">Colourfulness; 0 is grey, about 0.3 is the most saturated sRGB can show.</param>
/// <param name="HueDegrees">Hue angle in degrees; values may exceed 360 to steer which way round the hue circle to interpolate.</param>
public readonly record struct ColorStop(double Position, double Lightness, double Chroma, double HueDegrees);

/// <summary>
/// A 256-entry colour lookup table. Tables are generated at start-up from a handful of anchor colours that are
/// interpolated in a perceptual colour space (OKLCH) with a shape-preserving spline, then fitted into the sRGB
/// gamut by reducing chroma only, so the lightness of the sequential maps rises monotonically from the first entry
/// to the last. Entries are premultiplied BGRA (opaque), ready to be written into a Bgra8888 bitmap.
/// </summary>
public sealed class Colormap
{
    /// <summary>Number of entries in every table.</summary>
    public const int Size = 256;

    private static readonly Lazy<Colormap>[] BuiltIn =
    [
        new(() => Build(ColormapKind.Magma)),
        new(() => Build(ColormapKind.Viridis)),
        new(() => Build(ColormapKind.Inferno)),
        new(() => Build(ColormapKind.Turbo)),
        new(() => Build(ColormapKind.Ice)),
        new(() => Build(ColormapKind.Grayscale)),
    ];

    private readonly uint[] _table;

    private Colormap(string name, uint[] table, bool isSequential)
    {
        Name = name;
        _table = table;
        IsSequential = isSequential;
    }

    /// <summary>Lower-case name ("magma", "viridis" ...).</summary>
    public string Name { get; }

    /// <summary>True when lightness increases monotonically along the map (everything except <see cref="ColormapKind.Turbo"/>).</summary>
    public bool IsSequential { get; }

    /// <summary>
    /// The table: one <see cref="uint"/> per entry whose bytes in memory are B, G, R, A (little-endian 0xAARRGGBB),
    /// alpha always 255.
    /// </summary>
    public ReadOnlySpan<uint> Table => _table;

    /// <summary>Gets an entry as a packed premultiplied BGRA value.</summary>
    public uint this[int index] => _table[Math.Clamp(index, 0, Size - 1)];

    /// <summary>All built-in maps in <see cref="ColormapKind"/> order.</summary>
    public static IReadOnlyList<Colormap> All { get; } = new LazyList();

    /// <summary>Gets a built-in map (created on first use, then cached).</summary>
    public static Colormap Get(ColormapKind kind)
    {
        var index = (int)kind;
        if ((uint)index >= (uint)BuiltIn.Length) index = 0;
        return BuiltIn[index].Value;
    }

    /// <summary>Colour at a position 0..1 (clamped; NaN maps to the first entry).</summary>
    public SKColor ColorAt(double position)
    {
        var index = double.IsNaN(position) ? 0 : (int)Math.Round(Math.Clamp(position, 0, 1) * (Size - 1));
        var packed = _table[index];
        return new SKColor((byte)(packed >> 16), (byte)(packed >> 8), (byte)packed, 255);
    }

    /// <summary>
    /// Builds a colour map from anchors. Positions must start at 0, end at 1 and increase strictly. When
    /// <paramref name="sequential"/> is set the anchor lightness values must not decrease.
    /// </summary>
    public static Colormap FromStops(string name, ReadOnlySpan<ColorStop> stops, bool sequential)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        if (stops.Length < 2) throw new ArgumentException("At least two colour stops are required.", nameof(stops));
        if (Math.Abs(stops[0].Position) > 1e-9 || Math.Abs(stops[^1].Position - 1) > 1e-9)
            throw new ArgumentException("Colour stops must start at position 0 and end at position 1.", nameof(stops));

        var n = stops.Length;
        var x = new double[n];
        var lightness = new double[n];
        var chroma = new double[n];
        var hue = new double[n];
        for (var i = 0; i < n; i++)
        {
            if (i > 0 && !(stops[i].Position > stops[i - 1].Position))
                throw new ArgumentException("Colour stop positions must increase strictly.", nameof(stops));
            if (sequential && i > 0 && stops[i].Lightness < stops[i - 1].Lightness)
                throw new ArgumentException("A sequential map needs non-decreasing lightness.", nameof(stops));
            x[i] = stops[i].Position;
            lightness[i] = Math.Clamp(stops[i].Lightness, 0, 1);
            chroma[i] = Math.Max(0, stops[i].Chroma);
            hue[i] = stops[i].HueDegrees;
        }

        var slopeL = MonotoneSlopes(x, lightness);
        var slopeC = MonotoneSlopes(x, chroma);
        var slopeH = MonotoneSlopes(x, hue);
        var table = new uint[Size];
        var previousLightness = -1.0;
        for (var i = 0; i < Size; i++)
        {
            var t = i / (double)(Size - 1);
            var l = Math.Clamp(Hermite(x, lightness, slopeL, t), 0, 1);
            var c = Math.Max(0, Hermite(x, chroma, slopeC, t));
            var h = Hermite(x, hue, slopeH, t) * Math.PI / 180.0;
            var (r, g, b) = OklchToSrgb8(l, c, h);
            if (sequential)
            {
                // Rounding to 8 bits can push the lightness a hair below the previous entry; nudge it back up.
                var guard = 0;
                while (OklabLightness(r, g, b) < previousLightness && guard++ < 8)
                {
                    l = Math.Min(1, l + 0.0015);
                    (r, g, b) = OklchToSrgb8(l, c, h);
                }

                previousLightness = OklabLightness(r, g, b);
            }

            table[i] = 0xFF000000u | ((uint)r << 16) | ((uint)g << 8) | b;
        }

        return new Colormap(name, table, sequential);
    }

    /// <summary>Perceptual (OKLab) lightness of a colour: 0 for black, 1 for white. Useful to pick readable overlay colours.</summary>
    public static double PerceptualLightness(SKColor color) => OklabLightness(color.Red, color.Green, color.Blue);

    /// <summary>Perceptual (OKLab) lightness of a packed table entry.</summary>
    public static double PerceptualLightness(uint packedBgra) =>
        OklabLightness((byte)(packedBgra >> 16), (byte)(packedBgra >> 8), (byte)packedBgra);

    /// <summary>Scales the perceptual lightness of a colour, keeping hue and chroma where the gamut allows.</summary>
    internal static SKColor ScaleLightness(SKColor color, double factor)
    {
        var (l, a, b) = SrgbToOklab(color.Red, color.Green, color.Blue);
        var c = Math.Sqrt(a * a + b * b);
        var h = Math.Atan2(b, a);
        var (r, g, bl) = OklchToSrgb8(Math.Clamp(l * factor, 0, 1), c, h);
        return new SKColor(r, g, bl, color.Alpha);
    }

    // The anchor colours below were chosen for NoiseTrace (hue path, chroma and lightness ramp per map); the tables
    // are computed from them and are not copies of any published colour-map data.
    private static Colormap Build(ColormapKind kind) => kind switch
    {
        ColormapKind.Magma => FromStops("magma",
        [
            new(0.00, 0.060, 0.012, 285),
            new(0.20, 0.250, 0.105, 300),
            new(0.42, 0.455, 0.185, 338),
            new(0.62, 0.640, 0.200, 372),
            new(0.80, 0.800, 0.140, 410),
            new(1.00, 0.975, 0.060, 462),
        ], sequential: true),
        ColormapKind.Viridis => FromStops("viridis",
        [
            new(0.00, 0.270, 0.115, 322),
            new(0.25, 0.430, 0.105, 268),
            new(0.50, 0.595, 0.100, 198),
            new(0.75, 0.770, 0.165, 148),
            new(1.00, 0.935, 0.190, 106),
        ], sequential: true),
        ColormapKind.Inferno => FromStops("inferno",
        [
            new(0.00, 0.050, 0.010, 280),
            new(0.22, 0.270, 0.135, 318),
            new(0.45, 0.480, 0.195, 375),
            new(0.65, 0.660, 0.195, 408),
            new(0.84, 0.820, 0.170, 440),
            new(1.00, 0.985, 0.085, 468),
        ], sequential: true),
        ColormapKind.Turbo => FromStops("turbo",
        [
            new(0.00, 0.300, 0.150, 285),
            new(0.14, 0.560, 0.190, 258),
            new(0.30, 0.800, 0.150, 205),
            new(0.46, 0.870, 0.230, 148),
            new(0.62, 0.910, 0.200, 108),
            new(0.76, 0.770, 0.190, 58),
            new(0.90, 0.590, 0.225, 32),
            new(1.00, 0.390, 0.150, 28),
        ], sequential: false),
        ColormapKind.Ice => FromStops("ice",
        [
            new(0.00, 0.050, 0.010, 255),
            new(0.30, 0.330, 0.140, 264),
            new(0.58, 0.600, 0.150, 248),
            new(0.82, 0.840, 0.080, 228),
            new(1.00, 0.995, 0.000, 220),
        ], sequential: true),
        _ => FromStops("grayscale",
        [
            new(0.00, 0.045, 0.000, 0),
            new(1.00, 1.000, 0.000, 0),
        ], sequential: true),
    };

    /// <summary>Tangents of a monotonicity-preserving cubic Hermite interpolant (Fritsch-Carlson).</summary>
    private static double[] MonotoneSlopes(double[] x, double[] y)
    {
        var n = x.Length;
        var slopes = new double[n];
        if (n == 2)
        {
            slopes[0] = slopes[1] = (y[1] - y[0]) / (x[1] - x[0]);
            return slopes;
        }

        var secant = new double[n - 1];
        for (var i = 0; i < n - 1; i++) secant[i] = (y[i + 1] - y[i]) / (x[i + 1] - x[i]);
        slopes[0] = secant[0];
        slopes[n - 1] = secant[n - 2];
        for (var i = 1; i < n - 1; i++)
        {
            if (secant[i - 1] * secant[i] <= 0)
            {
                slopes[i] = 0;
            }
            else
            {
                var h0 = x[i] - x[i - 1];
                var h1 = x[i + 1] - x[i];
                var w0 = 2 * h1 + h0;
                var w1 = h1 + 2 * h0;
                slopes[i] = (w0 + w1) / (w0 / secant[i - 1] + w1 / secant[i]);
            }
        }

        // End slopes are one-sided; limit them so the first and last segments stay monotone as well.
        for (var i = 0; i < n - 1; i++)
        {
            if (secant[i] == 0)
            {
                slopes[i] = slopes[i + 1] = 0;
                continue;
            }

            var a = slopes[i] / secant[i];
            var b = slopes[i + 1] / secant[i];
            if (a < 0) slopes[i] = 0;
            if (b < 0) slopes[i + 1] = 0;
            var s = a * a + b * b;
            if (s > 9)
            {
                var tau = 3 / Math.Sqrt(s);
                slopes[i] = tau * a * secant[i];
                slopes[i + 1] = tau * b * secant[i];
            }
        }

        return slopes;
    }

    private static double Hermite(double[] x, double[] y, double[] slopes, double t)
    {
        var i = 0;
        while (i < x.Length - 2 && t > x[i + 1]) i++;
        var h = x[i + 1] - x[i];
        var u = Math.Clamp((t - x[i]) / h, 0, 1);
        var u2 = u * u;
        var u3 = u2 * u;
        return (2 * u3 - 3 * u2 + 1) * y[i] + (u3 - 2 * u2 + u) * h * slopes[i] +
               (-2 * u3 + 3 * u2) * y[i + 1] + (u3 - u2) * h * slopes[i + 1];
    }

    private static (byte R, byte G, byte B) OklchToSrgb8(double lightness, double chroma, double hueRadians)
    {
        var cos = Math.Cos(hueRadians);
        var sin = Math.Sin(hueRadians);
        // Reduce chroma (never lightness or hue) until the colour fits into sRGB.
        if (!InGamut(lightness, chroma * cos, chroma * sin))
        {
            double lo = 0, hi = chroma;
            for (var i = 0; i < 24; i++)
            {
                var mid = (lo + hi) / 2;
                if (InGamut(lightness, mid * cos, mid * sin)) lo = mid;
                else hi = mid;
            }

            chroma = lo;
        }

        var (r, g, b) = OklabToLinear(lightness, chroma * cos, chroma * sin);
        return (ToByte(r), ToByte(g), ToByte(b));
    }

    private static bool InGamut(double l, double a, double b)
    {
        const double Epsilon = 1e-4;
        var (r, g, bl) = OklabToLinear(l, a, b);
        return r >= -Epsilon && r <= 1 + Epsilon && g >= -Epsilon && g <= 1 + Epsilon && bl >= -Epsilon &&
               bl <= 1 + Epsilon;
    }

    private static (double R, double G, double B) OklabToLinear(double l, double a, double b)
    {
        var l1 = l + 0.3963377774 * a + 0.2158037573 * b;
        var m1 = l - 0.1055613458 * a - 0.0638541728 * b;
        var s1 = l - 0.0894841775 * a - 1.2914855480 * b;
        var l3 = l1 * l1 * l1;
        var m3 = m1 * m1 * m1;
        var s3 = s1 * s1 * s1;
        return (
            4.0767416621 * l3 - 3.3077115913 * m3 + 0.2309699292 * s3,
            -1.2684380046 * l3 + 2.6097574011 * m3 - 0.3413193965 * s3,
            -0.0041960863 * l3 - 0.7034186147 * m3 + 1.7076147010 * s3);
    }

    private static (double L, double A, double B) SrgbToOklab(byte red, byte green, byte blue)
    {
        var r = ToLinear(red);
        var g = ToLinear(green);
        var b = ToLinear(blue);
        var l = Math.Cbrt(0.4122214708 * r + 0.5363325363 * g + 0.0514459929 * b);
        var m = Math.Cbrt(0.2119034982 * r + 0.6806995451 * g + 0.1073969566 * b);
        var s = Math.Cbrt(0.0883024619 * r + 0.2817188376 * g + 0.6299787005 * b);
        return (
            0.2104542553 * l + 0.7936177850 * m - 0.0040720468 * s,
            1.9779984951 * l - 2.4285922050 * m + 0.4505937099 * s,
            0.0259040371 * l + 0.7827717662 * m - 0.8086757660 * s);
    }

    private static double OklabLightness(byte red, byte green, byte blue) => SrgbToOklab(red, green, blue).L;

    private static double ToLinear(byte value)
    {
        var c = value / 255.0;
        return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
    }

    private static byte ToByte(double linear)
    {
        linear = Math.Clamp(linear, 0, 1);
        var encoded = linear <= 0.0031308 ? linear * 12.92 : 1.055 * Math.Pow(linear, 1 / 2.4) - 0.055;
        return (byte)Math.Clamp((int)Math.Round(encoded * 255.0), 0, 255);
    }

    private sealed class LazyList : IReadOnlyList<Colormap>
    {
        public int Count => BuiltIn.Length;

        public Colormap this[int index] => BuiltIn[index].Value;

        public IEnumerator<Colormap> GetEnumerator()
        {
            for (var i = 0; i < BuiltIn.Length; i++) yield return BuiltIn[i].Value;
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
