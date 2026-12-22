using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Localization;
using NoiseTrace.Core.Sessions;
using NoiseTrace.Core.Signal;

namespace NoiseTrace.Analysis.Diagnosis;

/// <summary>What to rank positions by: one frequency, a band, or (nothing set) the overall level.</summary>
public sealed record MapTarget(double? Hz = null, double? LowHz = null, double? HighHz = null)
{
    public static MapTarget Overall { get; } = new();
}

/// <summary>Everything measured during one stay at a position, reduced to medians over time.</summary>
public sealed record MapMeasurement
{
    public required string PositionId { get; init; }
    public double Seconds { get; init; }
    public float RmsDb { get; init; } = float.NaN;
    /// <summary>Median spectrum, rows as in <see cref="SpectrogramSeries"/>.</summary>
    public required float[] SpectrumDb { get; init; }
    public required float[] BandDb { get; init; }
    /// <summary>Tones present in most frames.</summary>
    public IReadOnlyList<TonalPeak> Tones { get; init; } = [];
    public double ClippedFrames { get; init; }
    /// <summary>Spread (5th to 95th percentile) of the level during the stay, dB.</summary>
    public double LevelSpreadDb { get; init; }
}

/// <summary>
/// Compares the same sound at several positions. The result is a ranking of measured points, not a localisation: level
/// differences depend on distance, reflections and the microphone's direction, which is why small differences are never
/// ranked as meaningful.
/// <para>A tone's level is read from the recorded spectrogram (median over time of the strongest row within 3 % of the
/// target), so it also works where the tone is too weak to be detected. Thresholds are engineering choices: a steady PC
/// repeats within 2 dB at one position, and moving a hand-held microphone by a few centimetres changes a level by about 3 dB.</para>
/// </summary>
public static class MapAnalyzer
{
    public const double MinSeconds = 5;
    public const double MeaninglessSpreadDb = 3;
    public const double ClearSpreadDb = 6;
    private const double RepeatToleranceDb = 2;
    private const double ToneTolerance = 0.03;

    /// <summary>Reduces the frames of one stay. Returns null when there are none.</summary>
    /// <param name="positionId">The position.</param>
    /// <param name="config">Configuration of the frames.</param>
    /// <param name="frames">Feature frames and their spectrogram columns (dBFS).</param>
    public static MapMeasurement? Measure(string positionId, AnalysisConfig config, IReadOnlyList<(FeatureFrame Frame, float[] Column)> frames)
    {
        if (frames.Count == 0) return null;
        var rows = config.SpectrogramBins;
        var spectrum = new float[rows];
        var buffer = new float[frames.Count];
        for (var r = 0; r < rows; r++)
        {
            for (var i = 0; i < frames.Count; i++) buffer[i] = frames[i].Column[r];
            spectrum[r] = Median(buffer);
        }
        var bands = new float[config.Bands.Count];
        for (var b = 0; b < bands.Length; b++)
        {
            for (var i = 0; i < frames.Count; i++) buffer[i] = b < frames[i].Frame.BandDb.Length ? frames[i].Frame.BandDb[b] : float.NaN;
            bands[b] = Median(buffer);
        }
        for (var i = 0; i < frames.Count; i++) buffer[i] = frames[i].Frame.RmsDb;
        var rms = Median(buffer); // sorts the buffer
        return new MapMeasurement
        {
            PositionId = positionId,
            Seconds = frames.Count / config.FrameRate,
            RmsDb = rms,
            SpectrumDb = spectrum,
            BandDb = bands,
            Tones = PersistentTones([.. frames.Select(f => f.Frame.Tones)]),
            ClippedFrames = frames.Count(f => f.Frame.ClipFraction > 0.001) / (double)frames.Count,
            LevelSpreadDb = buffer[(int)(0.95 * (buffer.Length - 1))] - buffer[(int)(0.05 * (buffer.Length - 1))],
        };
    }

    /// <summary>Takes the measurements out of a recorded map session, in recording order.</summary>
    public static IReadOnlyList<MapMeasurement> Measure(SessionData session)
    {
        if (session.Features is not { Count: > 0 } f || session.Spectrogram is not { Columns: > 0 } s) return [];
        var result = new List<MapMeasurement>();
        foreach (var segment in session.Segments.Where(x => x.PositionId is not null).OrderBy(x => x.Start))
        {
            var frames = new List<(FeatureFrame, float[])>();
            for (var i = 0; i < Math.Min(f.Count, s.Columns); i++)
            {
                if (f.Time[i] < segment.Start || f.Time[i] > segment.End) continue;
                var column = new float[s.Bins];
                for (var r = 0; r < column.Length; r++) column[r] = s.ByteToDb(s.Data[i * s.Bins + r]);
                frames.Add((new FeatureFrame
                {
                    Time = f.Time[i], RmsDb = f.RmsDb[i], ClipFraction = f.ClipFraction[i], Tones = f.Tones[i], BandDb = [.. f.BandDb.Select(b => b[i])],
                }, column));
            }
            if (Measure(segment.PositionId!, f.Config, frames) is { } m) result.Add(m);
        }
        return result;
    }

    /// <summary>Tones worth mapping: audible at one position at least, strongest first.</summary>
    public static IReadOnlyList<double> SuggestTargets(IReadOnlyList<MapMeasurement> measurements, int count = 6)
    {
        var clusters = new List<(double Hz, float Prominence)>();
        foreach (var tone in measurements.SelectMany(m => m.Tones).OrderByDescending(t => t.ProminenceDb))
        {
            if (clusters.Exists(c => Math.Abs(c.Hz / tone.FrequencyHz - 1) < 0.015)) continue;
            clusters.Add((tone.FrequencyHz, tone.ProminenceDb));
        }
        return [.. clusters.Take(count).Select(c => c.Hz)];
    }

    /// <param name="layoutId">Layout the positions belong to.</param>
    /// <param name="positions">All positions, measured or not.</param>
    /// <param name="measurements">Measurements; several per position are averaged.</param>
    /// <param name="config">Configuration of the measurements.</param>
    /// <param name="target">What to rank by.</param>
    /// <param name="load">Hardware load per measurement (for example GPU plus CPU power), aligned with the measurements; NaN = unknown.</param>
    public static MapResult Analyze(string layoutId, IReadOnlyList<MapPosition> positions, IReadOnlyList<MapMeasurement> measurements,
        AnalysisConfig config, MapTarget target, IReadOnlyList<double>? load = null)
    {
        var warnings = new List<LocalizedText>();
        var points = new List<MapPointResult>();
        var repeatSpread = 0.0;
        var allRepeated = true;
        foreach (var position in positions)
        {
            var own = measurements.Where(m => m.PositionId == position.Id).ToList();
            if (own.Count == 0) continue;
            var levels = own.Select(m => (double)TargetLevel(m, config, target)).ToList();
            var level = MeanDb(levels);
            if (own.Count > 1) repeatSpread = Math.Max(repeatSpread, levels.Max() - levels.Min());
            else allRepeated = false;
            var notes = new List<LocalizedText>();
            if (own.Sum(m => m.Seconds) < MinSeconds) notes.Add(new LocalizedText("analysis.map.note.short"));
            if (own.Any(m => m.ClippedFrames > 0.02)) notes.Add(new LocalizedText("analysis.map.note.clipped"));
            if (own.Any(m => m.LevelSpreadDb > 8)) notes.Add(new LocalizedText("analysis.map.note.unsteady"));
            var bands = new float[config.Bands.Count];
            for (var b = 0; b < bands.Length; b++) bands[b] = (float)MeanDb([.. own.Select(m => (double)m.BandDb[b])]);
            points.Add(new MapPointResult
            {
                PositionId = position.Id, Label = position.Label, X = position.X, Y = position.Y,
                TargetLevelDb = (float)level, BroadbandDb = (float)MeanDb([.. own.Select(m => (double)m.RmsDb)]),
                Seconds = own.Sum(m => m.Seconds), BandDb = bands, Notes = notes,
            });
        }

        var valid = points.Where(p => float.IsFinite(p.TargetLevelDb)).ToList();
        var spread = valid.Count < 2 ? 0 : valid.Max(p => p.TargetLevelDb) - valid.Min(p => p.TargetLevelDb);
        var lowest = valid.Count == 0 ? 0 : valid.Min(p => p.TargetLevelDb);
        var ranked = valid.OrderByDescending(p => p.TargetLevelDb).Select((p, i) => (p.PositionId, Rank: i + 1)).ToDictionary(x => x.PositionId, x => x.Rank);
        points = [.. points.Select(p => p with { RelativeDb = p.TargetLevelDb - lowest, Rank = ranked.GetValueOrDefault(p.PositionId) }).OrderBy(p => p.Rank == 0 ? int.MaxValue : p.Rank)];

        if (valid.Count < 3) warnings.Add(new LocalizedText("analysis.map.warning.fewPoints"));
        if (valid.Count >= 2 && spread < MeaninglessSpreadDb) warnings.Add(new LocalizedText("analysis.map.warning.smallSpread", Round(spread)));
        if (repeatSpread > RepeatToleranceDb) warnings.Add(new LocalizedText("analysis.map.warning.repeats", Round(repeatSpread)));
        if (points.Any(p => p.Notes.Count > 0)) warnings.Add(new LocalizedText("analysis.map.warning.pointNotes"));
        if (load is not null)
        {
            var known = load.Where(double.IsFinite).ToList();
            if (known.Count >= 2 && known.Max() - known.Min() > Math.Max(15, 0.25 * known.Max()))
                warnings.Add(new LocalizedText("analysis.map.warning.load", Math.Round(known.Min()), Math.Round(known.Max())));
        }

        // Positions are compared once each, by hand, in a reflecting room: never more than moderate confidence.
        var confidence = valid.Count < 2 || spread < MeaninglessSpreadDb ? ConfidenceLevel.Insufficient
            : spread >= ClearSpreadDb && allRepeated && repeatSpread <= RepeatToleranceDb && valid.Count >= 3 ? ConfidenceLevel.Moderate
            : ConfidenceLevel.Low;
        return new MapResult
        {
            LayoutId = layoutId, TargetHz = target.Hz, TargetLowHz = target.LowHz, TargetHighHz = target.HighHz,
            Points = points, SpreadDb = spread, Confidence = confidence, Warnings = warnings,
        };
    }

    /// <summary>Analyses a recorded map session. Without an explicit target the strongest tone is used, else the overall level.</summary>
    public static MapResult? Analyze(SessionData session, MapTarget? target = null)
    {
        if (session.Map is not { } map || session.Features is not { } features) return null;
        var measurements = Measure(session);
        if (measurements.Count == 0) return null;
        if (target is null) target = SuggestTargets(measurements) is [var hz, ..] ? new MapTarget(hz) : MapTarget.Overall;
        var segments = session.Segments.Where(x => x.PositionId is not null).OrderBy(x => x.Start).ToList();
        return Analyze(map.LayoutId, map.Positions, measurements, features.Config, target, [.. segments.Select(s => LoadIn(session.Telemetry, s.Start, s.End))]);
    }

    /// <summary>Level of the target in one measurement, dBFS.</summary>
    public static float TargetLevel(MapMeasurement m, AnalysisConfig config, MapTarget target)
    {
        if (target.Hz is { } hz)
        {
            var best = float.NegativeInfinity;
            var ratio = config.NyquistHz / config.SpectrogramMinHz;
            double Row(double f) => Math.Log(f / config.SpectrogramMinHz) / Math.Log(ratio) * config.SpectrogramBins - 0.5;
            var low = Math.Clamp((int)Math.Round(Row(hz * (1 - ToneTolerance))), 0, m.SpectrumDb.Length - 1);
            var high = Math.Clamp((int)Math.Round(Row(hz * (1 + ToneTolerance))), 0, m.SpectrumDb.Length - 1);
            for (var r = low; r <= high; r++) best = Math.Max(best, m.SpectrumDb[r]);
            return float.IsFinite(best) ? best : float.NaN;
        }
        if (target.LowHz is { } lowHz && target.HighHz is { } highHz)
        {
            var power = 0.0;
            for (var b = 0; b < config.Bands.Count; b++)
                if (config.Bands[b].CenterHz >= lowHz && config.Bands[b].CenterHz <= highHz && float.IsFinite(m.BandDb[b])) power += Math.Pow(10, m.BandDb[b] / 10);
            return power > 0 ? (float)(10 * Math.Log10(power)) : float.NaN;
        }
        return m.RmsDb;
    }

    /// <summary>Mean of GPU plus CPU power in a time range, NaN without data.</summary>
    private static double LoadIn(TelemetrySeries t, double start, double end)
    {
        var sum = 0.0;
        var any = false;
        foreach (var i in t.IndicesWithRole(SensorRole.GpuPower).Take(1).Concat(t.IndicesWithRole(SensorRole.CpuPower).Take(1)))
        {
            var values = new List<float>();
            for (var k = 0; k < t.Count; k++)
                if (t.Time[k] >= start && t.Time[k] <= end && float.IsFinite(t.Values[i][k])) values.Add(t.Values[i][k]);
            if (values.Count == 0) continue;
            sum += values.Average();
            any = true;
        }
        return any ? sum : double.NaN;
    }

    private static IReadOnlyList<TonalPeak> PersistentTones(IReadOnlyList<TonalPeak[]> frames)
    {
        var clusters = new List<List<TonalPeak>>();
        foreach (var tone in frames.SelectMany(f => f))
        {
            var home = clusters.Find(c => Math.Abs(c[0].FrequencyHz / tone.FrequencyHz - 1) < 0.01);
            if (home is null) clusters.Add([tone]);
            else home.Add(tone);
        }
        return
        [
            .. clusters.Where(c => c.Count >= 0.5 * frames.Count)
                .Select(c => new TonalPeak(Median([.. c.Select(t => t.FrequencyHz)]), Median([.. c.Select(t => t.LevelDb)]), Median([.. c.Select(t => t.ProminenceDb)])))
                .OrderByDescending(t => t.ProminenceDb),
        ];
    }

    private static double MeanDb(IReadOnlyCollection<double> levels)
    {
        var finite = levels.Where(double.IsFinite).ToList();
        return finite.Count == 0 ? double.NaN : 10 * Math.Log10(finite.Average(l => Math.Pow(10, l / 10)));
    }

    /// <summary>Median of the finite values; sorts the array.</summary>
    private static float Median(float[] values)
    {
        Array.Sort(values);
        var first = 0;
        while (first < values.Length && !float.IsFinite(values[first])) first++;
        var n = values.Length - first;
        if (n == 0) return float.NaN;
        return n % 2 == 1 ? values[first + n / 2] : (values[first + n / 2 - 1] + values[first + n / 2]) / 2;
    }

    private static string Round(double value) => value.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
}
