using System.Globalization;

namespace NoiseTrace.Charts;

/// <summary>
/// Number formatting shared by every chart: frequencies, levels and times.
/// <para>Every formatter exists in two forms: a <c>Try…</c> method that writes into a caller-supplied buffer without
/// allocating (used on render paths) and a convenience method returning a string. Output is culture-invariant
/// (decimal point), uses the true minus sign U+2212 and shows an em dash for values that are not finite, so a
/// missing measurement is never printed as a number.</para>
/// </summary>
public static class ChartFormat
{
    /// <summary>The typographic minus sign used for negative numbers.</summary>
    public const char MinusSign = '\u2212';

    /// <summary>Placeholder printed for NaN / infinite values (an em dash).</summary>
    public const string NoValue = "\u2014";

    private static readonly string[] FixedFormats = ["F0", "F1", "F2", "F3", "F4", "F5", "F6"];

    /// <summary>Formats a plain number with a fixed number of decimals, e.g. <c>−41.3</c>.</summary>
    /// <param name="value">The value; NaN and infinities produce <see cref="NoValue"/>.</param>
    /// <param name="decimals">Digits after the decimal point (0..6).</param>
    /// <param name="destination">Receives the characters.</param>
    /// <param name="written">Number of characters written.</param>
    /// <param name="trimZeros">Remove trailing zeros (and a trailing decimal point).</param>
    /// <param name="forceSign">Prefix positive values with '+' (used for differences).</param>
    /// <returns><see langword="false"/> when <paramref name="destination"/> is too small.</returns>
    public static bool TryNumber(double value, int decimals, Span<char> destination, out int written,
        bool trimZeros = false, bool forceSign = false)
    {
        written = 0;
        if (!double.IsFinite(value)) return TryCopy(NoValue, destination, out written);
        decimals = Math.Clamp(decimals, 0, FixedFormats.Length - 1);
        Span<char> scratch = stackalloc char[40];
        if (!value.TryFormat(scratch, out var n, FixedFormats[decimals], CultureInfo.InvariantCulture)) return false;
        var digits = scratch[..n];
        var negative = digits.Length > 0 && digits[0] == '-';
        if (negative) digits = digits[1..];
        if (trimZeros && digits.Contains('.'))
        {
            digits = digits.TrimEnd('0');
            if (digits.Length > 0 && digits[^1] == '.') digits = digits[..^1];
        }

        // "-0.0" is printed as "0.0": a sign on zero would only be rounding noise.
        if (negative && digits.IndexOfAnyExcept('0', '.') < 0) negative = false;
        var signLength = negative || (forceSign && value > 0 && digits.IndexOfAnyExcept('0', '.') >= 0) ? 1 : 0;
        if (destination.Length < digits.Length + signLength) return false;
        if (signLength == 1) destination[0] = negative ? MinusSign : '+';
        digits.CopyTo(destination[signLength..]);
        written = digits.Length + signLength;
        return true;
    }

    /// <summary>Formats a plain number with a fixed number of decimals.</summary>
    public static string Number(double value, int decimals, bool trimZeros = false, bool forceSign = false)
    {
        Span<char> buffer = stackalloc char[48];
        return TryNumber(value, decimals, buffer, out var n, trimZeros, forceSign) ? new string(buffer[..n]) : NoValue;
    }

    /// <summary>
    /// Formats a frequency with its unit: <c>31.5 Hz</c>, <c>440 Hz</c>, <c>8.42 kHz</c>, <c>12.5 kHz</c>.
    /// </summary>
    /// <param name="hz">Frequency in hertz.</param>
    /// <param name="destination">Receives the characters.</param>
    /// <param name="written">Number of characters written.</param>
    /// <param name="significantDigits">Significant digits to show (3 for labels, 4-5 for exact read-outs).</param>
    /// <param name="trimZeros">Trim trailing zeros (<c>2 kHz</c> rather than <c>2.00 kHz</c>).</param>
    public static bool TryHertz(double hz, Span<char> destination, out int written, int significantDigits = 3,
        bool trimZeros = true)
    {
        written = 0;
        if (!double.IsFinite(hz)) return TryCopy(NoValue, destination, out written);
        var abs = Math.Abs(hz);
        var kilo = abs >= 999.5;
        var shown = kilo ? hz / 1000.0 : hz;
        var decimals = Math.Clamp(significantDigits - IntegerDigits(Math.Abs(shown)), 0, 4);
        if (!TryNumber(shown, decimals, destination, out written, trimZeros)) return false;
        return TryAppend(kilo ? " kHz" : " Hz", destination, ref written);
    }

    /// <summary>Formats a frequency with its unit, e.g. <c>12.5 kHz</c>.</summary>
    public static string Hertz(double hz, int significantDigits = 3, bool trimZeros = true)
    {
        Span<char> buffer = stackalloc char[48];
        return TryHertz(hz, buffer, out var n, significantDigits, trimZeros) ? new string(buffer[..n]) : NoValue;
    }

    /// <summary>Formats a frequency as a compact axis tick: <c>20</c>, <c>500</c>, <c>1k</c>, <c>12.5k</c>.</summary>
    public static bool TryHertzTick(double hz, Span<char> destination, out int written)
    {
        written = 0;
        if (!double.IsFinite(hz)) return TryCopy(NoValue, destination, out written);
        var kilo = Math.Abs(hz) >= 999.5;
        var shown = kilo ? hz / 1000.0 : hz;
        var decimals = Math.Clamp(4 - IntegerDigits(Math.Abs(shown)), 0, 3);
        if (!TryNumber(shown, decimals, destination, out written, trimZeros: true)) return false;
        return !kilo || TryAppend("k", destination, ref written);
    }

    /// <summary>Formats a frequency as a compact axis tick, e.g. <c>2k</c>.</summary>
    public static string HertzTick(double hz)
    {
        Span<char> buffer = stackalloc char[32];
        return TryHertzTick(hz, buffer, out var n) ? new string(buffer[..n]) : NoValue;
    }

    /// <summary>
    /// Formats a level: <c>−41.3 dBFS</c>. Levels in NoiseTrace are relative to digital full scale; the unit is never
    /// "dB SPL" because the microphone is not calibrated.
    /// </summary>
    /// <param name="db">Level in decibels.</param>
    /// <param name="destination">Receives the characters.</param>
    /// <param name="written">Number of characters written.</param>
    /// <param name="decimals">Digits after the decimal point.</param>
    /// <param name="unit">Unit suffix; pass an empty span for none, <c>"dB"</c> for differences.</param>
    /// <param name="forceSign">Prefix positive values with '+' (differences).</param>
    public static bool TryDecibels(double db, Span<char> destination, out int written, int decimals = 1,
        ReadOnlySpan<char> unit = default, bool forceSign = false)
    {
        if (!TryNumber(db, decimals, destination, out written, forceSign: forceSign)) return false;
        if (!double.IsFinite(db) || unit.IsEmpty) return true;
        if (destination.Length < written + 1 + unit.Length) return false;
        destination[written++] = ' ';
        unit.CopyTo(destination[written..]);
        written += unit.Length;
        return true;
    }

    /// <summary>Formats a level with the dBFS unit, e.g. <c>−41.3 dBFS</c>.</summary>
    public static string Decibels(double db, int decimals = 1, string unit = "dBFS", bool forceSign = false)
    {
        Span<char> buffer = stackalloc char[48];
        return TryDecibels(db, buffer, out var n, decimals, unit, forceSign) ? new string(buffer[..n]) : NoValue;
    }

    /// <summary>Formats seconds with a unit: <c>0.25 s</c>, <c>12.5 s</c>.</summary>
    public static bool TrySeconds(double seconds, Span<char> destination, out int written, int decimals = 1,
        bool trimZeros = true)
    {
        if (!TryNumber(seconds, decimals, destination, out written, trimZeros)) return false;
        return !double.IsFinite(seconds) || TryAppend(" s", destination, ref written);
    }

    /// <summary>Formats seconds with a unit, e.g. <c>12.5 s</c>.</summary>
    public static string Seconds(double seconds, int decimals = 1, bool trimZeros = true)
    {
        Span<char> buffer = stackalloc char[48];
        return TrySeconds(seconds, buffer, out var n, decimals, trimZeros) ? new string(buffer[..n]) : NoValue;
    }

    /// <summary>
    /// Formats a duration or position as <c>m:ss</c>, <c>m:ss.f</c> or <c>h:mm:ss</c> (hours appear once needed).
    /// Negative values get a minus sign.
    /// </summary>
    /// <param name="seconds">Duration in seconds.</param>
    /// <param name="destination">Receives the characters.</param>
    /// <param name="written">Number of characters written.</param>
    /// <param name="decimals">Fractional digits of the seconds field (0..3).</param>
    public static bool TryDuration(double seconds, Span<char> destination, out int written, int decimals = 0)
    {
        written = 0;
        if (!double.IsFinite(seconds)) return TryCopy(NoValue, destination, out written);
        decimals = Math.Clamp(decimals, 0, 3);
        var scale = decimals switch { 0 => 1L, 1 => 10L, 2 => 100L, _ => 1000L };
        var total = (long)Math.Round(Math.Abs(seconds) * scale, MidpointRounding.AwayFromZero);
        var negative = seconds < 0 && total != 0;
        var fraction = total % scale;
        var whole = total / scale;
        var s = whole % 60;
        var m = whole / 60 % 60;
        var h = whole / 3600;

        Span<char> scratch = stackalloc char[40];
        var n = 0;
        if (negative) scratch[n++] = MinusSign;
        if (h > 0)
        {
            n += WriteInteger(h, scratch[n..], 1);
            scratch[n++] = ':';
            n += WriteInteger(m, scratch[n..], 2);
        }
        else
        {
            n += WriteInteger(m, scratch[n..], 1);
        }

        scratch[n++] = ':';
        n += WriteInteger(s, scratch[n..], 2);
        if (decimals > 0)
        {
            scratch[n++] = '.';
            n += WriteInteger(fraction, scratch[n..], decimals);
        }

        if (destination.Length < n) return false;
        scratch[..n].CopyTo(destination);
        written = n;
        return true;
    }

    /// <summary>Formats a duration or position, e.g. <c>1:05</c> or <c>1:02:03</c>.</summary>
    public static string Duration(double seconds, int decimals = 0)
    {
        Span<char> buffer = stackalloc char[48];
        return TryDuration(seconds, buffer, out var n, decimals) ? new string(buffer[..n]) : NoValue;
    }

    /// <summary>Formats a time of day given as seconds since midnight: <c>14:03:20</c> (wraps at 24 h).</summary>
    /// <param name="secondsOfDay">Seconds since local midnight; any finite value is wrapped into one day.</param>
    /// <param name="destination">Receives the characters.</param>
    /// <param name="written">Number of characters written.</param>
    /// <param name="decimals">Fractional digits of the seconds field (0..3).</param>
    public static bool TryClock(double secondsOfDay, Span<char> destination, out int written, int decimals = 0)
    {
        written = 0;
        if (!double.IsFinite(secondsOfDay)) return TryCopy(NoValue, destination, out written);
        decimals = Math.Clamp(decimals, 0, 3);
        var scale = decimals switch { 0 => 1L, 1 => 10L, 2 => 100L, _ => 1000L };
        var day = 86400L * scale;
        var total = (long)Math.Floor(secondsOfDay * scale + 1e-6) % day;
        if (total < 0) total += day;
        var fraction = total % scale;
        var whole = total / scale;

        Span<char> scratch = stackalloc char[24];
        var n = WriteInteger(whole / 3600, scratch, 2);
        scratch[n++] = ':';
        n += WriteInteger(whole / 60 % 60, scratch[n..], 2);
        scratch[n++] = ':';
        n += WriteInteger(whole % 60, scratch[n..], 2);
        if (decimals > 0)
        {
            scratch[n++] = '.';
            n += WriteInteger(fraction, scratch[n..], decimals);
        }

        if (destination.Length < n) return false;
        scratch[..n].CopyTo(destination);
        written = n;
        return true;
    }

    /// <summary>Formats a time of day given as seconds since midnight, e.g. <c>14:03:20</c>.</summary>
    public static string Clock(double secondsOfDay, int decimals = 0)
    {
        Span<char> buffer = stackalloc char[32];
        return TryClock(secondsOfDay, buffer, out var n, decimals) ? new string(buffer[..n]) : NoValue;
    }

    /// <summary>Number of decimals needed to print multiples of <paramref name="step"/> exactly (0..6).</summary>
    public static int DecimalsForStep(double step)
    {
        if (!(step > 0) || !double.IsFinite(step)) return 0;
        var decimals = 0;
        var scaled = step;
        while (decimals < 6 && Math.Abs(scaled - Math.Round(scaled)) > 1e-9 * Math.Max(1, Math.Abs(scaled)))
        {
            scaled *= 10;
            decimals++;
        }

        return decimals;
    }

    internal static bool TryAppend(ReadOnlySpan<char> text, Span<char> destination, ref int written)
    {
        if (destination.Length < written + text.Length) return false;
        text.CopyTo(destination[written..]);
        written += text.Length;
        return true;
    }

    internal static bool TryCopy(ReadOnlySpan<char> text, Span<char> destination, out int written)
    {
        written = 0;
        if (destination.Length < text.Length) return false;
        text.CopyTo(destination);
        written = text.Length;
        return true;
    }

    private static int IntegerDigits(double abs) =>
        abs < 9.9995 ? 1 : abs < 99.995 ? 2 : abs < 999.95 ? 3 : abs < 9999.5 ? 4 : 5;

    private static int WriteInteger(long value, Span<char> destination, int minDigits)
    {
        Span<char> digits = stackalloc char[20];
        var n = 0;
        do
        {
            digits[n++] = (char)('0' + value % 10);
            value /= 10;
        }
        while (value > 0);

        while (n < minDigits) digits[n++] = '0';
        for (var i = 0; i < n; i++) destination[i] = digits[n - 1 - i];
        return n;
    }
}
