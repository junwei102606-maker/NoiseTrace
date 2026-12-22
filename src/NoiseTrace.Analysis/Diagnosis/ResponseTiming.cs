using NoiseTrace.Analysis.Common;
using Stat = NoiseTrace.Statistics;

namespace NoiseTrace.Analysis.Diagnosis;

/// <summary>How quickly a sound answers when a reading jumps.</summary>
internal enum Response
{
    /// <summary>Too few clear jumps, or something in between.</summary>
    Unknown,
    /// <summary>Within about two seconds: currents and magnetic fields change at once.</summary>
    AtOnce,
    /// <summary>Only after a while: parts have to warm up before a fan turns faster.</summary>
    Delayed,
}

/// <summary>
/// Tells electrical noise from fan noise. Both get louder with the load, but the whine of a coil is there in the moment the
/// current flows, while a fan waits for the heat. Which of the two it is decides what the user should look at.
/// </summary>
internal static class ResponseTiming
{
    private const double MinChangeDb = 3;
    private const double AtOnceShare = 0.75;
    private const double DelayedShare = 0.5;

    /// <param name="feature">Level of the sound, dB.</param>
    /// <param name="grid">Time grid the changes refer to.</param>
    /// <param name="events">Changes of the reading.</param>
    /// <param name="interval">Time between two readings plus the time they average over, seconds.</param>
    public static Response Of(SoundFeature feature, Stat.TimeGrid grid, Stat.EventTestResult? events, double interval)
    {
        if (events is not { Count: > 0 } || interval > 6) return Response.Unknown;
        var shares = new List<double>();
        foreach (var change in events.Changes)
        {
            // The window is free of other jumps on both sides.
            double room = change.Window + events.Guard;
            var at = grid.Start + change.Cell * grid.CellSeconds;
            if (room < 9) continue;
            var before = Level(at - room, at - interval - 0.5);
            var early = Level(at + 0.3, at + 2.5);
            var late = Level(at + Math.Max(6, room - 8), at + room);
            if (double.IsNaN(before) || double.IsNaN(early) || double.IsNaN(late)) continue;
            // A whine may even fade while the parts warm up, so the larger of both changes is the whole one.
            var whole = Math.Abs(late - before) >= Math.Abs(early - before) ? late - before : early - before;
            if (Math.Abs(whole) >= MinChangeDb) shares.Add((early - before) / whole);
        }
        if (shares.Count < 2) return Response.Unknown;
        var typical = RobustStats.Median([.. shares]);
        return typical >= AtOnceShare && shares.Count(s => s >= AtOnceShare) * 3 >= shares.Count * 2 ? Response.AtOnce
            : typical <= DelayedShare && shares.Count(s => s <= DelayedShare) * 3 >= shares.Count * 2 ? Response.Delayed : Response.Unknown;

        double Level(double from, double to)
        {
            var (a, b) = SeriesMath.IndexRange(feature.Times, from, to);
            var values = feature.Values.AsSpan(a, Math.Max(0, b - a)).ToArray().Where(double.IsFinite).ToArray();
            return values.Length < 4 ? double.NaN : RobustStats.Median(values);
        }
    }

    /// <summary>
    /// Centre of the part of the spectrum that gets louder with the reading, Hz: whine lies above about 1 kHz, the rush and
    /// drone of fans reaches far below. NaN when nothing clear was seen.
    /// </summary>
    public static double RiseHz(Core.Signal.FeatureSeries features, Stat.TimeGrid grid, Stat.EventTestResult? events)
    {
        if (events is not { Count: > 0 }) return double.NaN;
        var bands = features.Config.Bands;
        double sum = 0, weighted = 0;
        for (var b = 0; b < bands.Count; b++)
        {
            var weight = Math.Pow(10, ToneCandidate.AWeighting(bands[b].CenterHz) / 10);
            double low = 0, high = 0;
            foreach (var change in events.Changes)
            {
                double at = grid.Start + change.Cell * grid.CellSeconds, room = change.Window + events.Guard;
                var before = Power(b, at - room, at - events.Guard);
                var after = Power(b, at + events.Guard, at + room);
                low += change.Direction > 0 ? before : after;
                high += change.Direction > 0 ? after : before;
            }
            var rise = weight * Math.Abs(high - low);
            if (!double.IsFinite(rise)) continue;
            sum += rise;
            weighted += rise * Math.Log(bands[b].CenterHz);
        }
        return sum > 0 ? Math.Exp(weighted / sum) : double.NaN;

        double Power(int band, double from, double to)
        {
            var a = Array.FindIndex(features.Time, t => t >= from);
            if (a < 0) return 0;
            double total = 0;
            var n = 0;
            for (var i = a; i < features.Count && features.Time[i] < to; i++)
                if (float.IsFinite(features.BandDb[band][i])) { total += Math.Pow(10, features.BandDb[band][i] / 10); n++; }
            return n == 0 ? 0 : total / n;
        }
    }
}