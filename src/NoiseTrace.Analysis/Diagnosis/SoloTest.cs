using NoiseTrace.Analysis.Common;

namespace NoiseTrace.Analysis.Diagnosis;

/// <summary>Whose work alone is enough for a sound to be there.</summary>
internal enum Alone
{
    /// <summary>The two parts were never busy separately, or the difference is not clear.</summary>
    Unknown,
    First,
    Second,
    /// <summary>Either of them is enough: one source behind both, such as the power supply.</summary>
    Either,
}

/// <summary>
/// Graphics card and processor mostly get busy together, and then statistics alone cannot tell them apart. But nearly every
/// recording has moments in which only one of them works. If the sound is there then, and missing while only the other works,
/// the question is settled in a way anybody can follow.
/// </summary>
internal static class SoloTest
{
    /// <summary>Seconds of each situation that are needed, and seconds left out around every change.</summary>
    private const double Needed = 8, Settle = 3;
    private const double ClearDb = 6;

    public static Alone Of(SoundFeature sound, double[] sensorTimes, float[] first, float[] second)
    {
        if (sound.Times.Length < 2 || States(first) is not { } a || States(second) is not { } b) return Alone.Unknown;
        // Every reading is one moment; the sound belongs to the reading that follows it, because readings describe the past.
        var levels = new List<double>[3];
        var time = new double[3];
        for (var s = 0; s < 3; s++) levels[s] = [];
        var lastChange = double.NegativeInfinity;
        for (var i = 1; i < sensorTimes.Length; i++)
        {
            if (a[i] != a[i - 1] || b[i] != b[i - 1]) lastChange = sensorTimes[i];
            var next = i + 1;
            while (next < sensorTimes.Length && a[next] == a[i] && b[next] == b[i]) next++;
            var changesAt = next < sensorTimes.Length ? sensorTimes[next] : double.PositiveInfinity;
            var (from, to) = (Math.Max(sensorTimes[i - 1], lastChange + Settle), Math.Min(sensorTimes[i], changesAt - Settle));
            var state = (a[i], b[i]) switch { (-1, -1) => 0, (1, -1) => 1, (-1, 1) => 2, _ => -1 };
            if (state < 0 || !(to > from)) continue;
            var (start, end) = SeriesMath.IndexRange(sound.Times, from, to);
            for (var k = start; k < end; k++) if (double.IsFinite(sound.Values[k])) levels[state].Add(sound.Values[k]);
            time[state] += to - from;
        }
        if (time.Any(t => t < Needed) || levels.Any(l => l.Count < 8)) return Alone.Unknown;
        var quiet = RobustStats.Median([.. levels[0]]);
        var (byFirst, bySecond) = (RobustStats.Median([.. levels[1]]) - quiet, RobustStats.Median([.. levels[2]]) - quiet);
        // One source behind both answers about equally; a small rise can be the hiss of a fan that got into the band.
        if (Math.Min(byFirst, bySecond) >= ClearDb && Math.Min(byFirst, bySecond) >= 0.5 * Math.Max(byFirst, bySecond)) return Alone.Either;
        if (byFirst >= ClearDb && bySecond < byFirst / 3) return Alone.First;
        return bySecond >= ClearDb && byFirst < bySecond / 3 ? Alone.Second : Alone.Unknown;
    }

    /// <summary>1 = clearly busy, -1 = clearly at rest, 0 = in between, per reading. Null when the reading hardly changed.</summary>
    private static int[]? States(float[] values)
    {
        var sorted = Array.FindAll(values, float.IsFinite);
        if (sorted.Length < 10) return null;
        Array.Sort(sorted);
        double low = sorted[(int)(0.05 * (sorted.Length - 1))], high = sorted[(int)(0.95 * (sorted.Length - 1))], range = high - low;
        if (!(range >= 10)) return null; // watts or percent: less is no change of work
        return Array.ConvertAll(values, v => v >= low + 0.6 * range ? 1 : v <= low + 0.25 * range ? -1 : 0);
    }
}