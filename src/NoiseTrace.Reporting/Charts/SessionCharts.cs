using System.Globalization;
using NoiseTrace.Core;
using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Localization;
using NoiseTrace.Core.Sessions;
using NoiseTrace.Core.Signal;
using NoiseTrace.Reporting.Text;

namespace NoiseTrace.Reporting.Charts;

/// <summary>The charts NoiseTrace can draw from a session.</summary>
public enum SessionChartKind
{
    /// <summary>Recorded spectrogram with event markers.</summary>
    Spectrogram,
    /// <summary>Overall and band levels over time with telemetry panels.</summary>
    LevelTimeline,
    /// <summary>Average third-octave spectrum of the whole recording.</summary>
    AverageSpectrum,
    /// <summary>Tone tracks, frequency against time.</summary>
    ToneTracks,
    /// <summary>Scatter of one association (see <see cref="SessionChartOptions.Index"/>).</summary>
    Association,
    /// <summary>Third-octave spectra of two conditions with their difference (see <see cref="SessionChartOptions.Index"/>).</summary>
    Comparison,
    /// <summary>Acoustic map with interpolated field.</summary>
    AcousticMap,
}

/// <summary>Options for building a chart straight from a session.</summary>
public sealed record SessionChartOptions
{
    /// <summary>Language of labels; null = the localizer's current language.</summary>
    public string? Language { get; init; }
    /// <summary>Which association / comparison of the analysis report to draw (0-based).</summary>
    public int Index { get; init; }
    /// <summary>Draw a title inside the image (useful for a stand-alone PNG).</summary>
    public bool IncludeTitle { get; init; } = true;
    /// <summary>Machine facts to scrub; null = the running process.</summary>
    public RedactionEnvironment? Environment { get; init; }
}

/// <summary>Outcome of a chart export. When <see cref="Png"/> is null, <see cref="Reason"/> says (localised) what was missing.</summary>
public sealed record ChartExportResult(byte[]? Png, string? Reason)
{
    public bool IsAvailable => Png is not null;
}

/// <summary>
/// Builds chart specifications from session data. The public methods redact first, then resolve labels in the
/// requested language; nothing here touches the caller's session object. Thread-safe.
/// </summary>
public static class SessionCharts
{
    private const int MaxToneTracks = 8;
    private const int MaxTelemetrySeries = 6;
    private const int MaxTelemetryPanels = 3;
    private const int MaxBandSeries = 3;

    /// <summary>
    /// Builds the chart specification, or returns null with a localised <paramref name="reason"/> when the session
    /// does not contain what the chart needs (no spectrogram, no analysis, no such association ...).
    /// </summary>
    public static ChartSpec? Build(SessionChartKind kind, SessionData session, ILocalizer localizer, RedactionOptions redaction,
        out string? reason, SessionChartOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(redaction);
        options ??= new SessionChartOptions();
        var text = new ReportText(localizer, options.Language);
        var redacted = new Redactor(redaction, text, options.Environment).Redact(session);
        return Build(kind, redacted, text, options.Index, options.IncludeTitle, out reason);
    }

    /// <summary>Builds and renders one chart as a PNG of the requested pixel size.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The requested size is outside 64..8192 pixels.</exception>
    public static ChartExportResult ExportPng(SessionChartKind kind, SessionData session, ILocalizer localizer, RedactionOptions redaction,
        ChartRenderOptions render, SessionChartOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(render);
        var spec = Build(kind, session, localizer, redaction, out var reason, options);
        return spec is null ? new ChartExportResult(null, reason) : new ChartExportResult(ChartRenderer.RenderPng(spec, render), null);
    }

    internal static ChartSpec? Build(SessionChartKind kind, SessionData redacted, ReportText text, int index, bool includeTitle, out string? reason)
    {
        reason = null;
        var markers = Markers(redacted);
        ChartSpec? spec;
        switch (kind)
        {
            case SessionChartKind.Spectrogram:
                spec = Spectrogram(redacted, text, markers);
                reason = spec is null ? text.Get("report.missing.spectrogram") : null;
                break;
            case SessionChartKind.LevelTimeline:
                spec = Timeline(redacted, text, markers);
                reason = spec is null ? text.Get("report.missing.features") : null;
                break;
            case SessionChartKind.AverageSpectrum:
                spec = AverageSpectrum(redacted, text);
                reason = spec is null ? text.Get("report.missing.features") : null;
                break;
            case SessionChartKind.ToneTracks:
                spec = ToneTracks(redacted, text, markers, out _);
                reason = spec is null ? text.Get(redacted.Analysis is null ? "report.missing.analysis" : "report.missing.tones") : null;
                break;
            case SessionChartKind.Association:
                var associations = redacted.Analysis?.Associations ?? [];
                spec = index >= 0 && index < associations.Count ? Association(redacted, associations[index], text) : null;
                reason = spec is null ? text.Get("report.missing.association_chart") : null;
                break;
            case SessionChartKind.Comparison:
                var comparisons = redacted.Analysis?.Comparisons ?? [];
                spec = index >= 0 && index < comparisons.Count ? Comparison(redacted, comparisons[index], text) : null;
                reason = spec is null ? text.Get("report.missing.comparison_chart") : null;
                break;
            case SessionChartKind.AcousticMap:
                spec = Map(redacted, text);
                reason = spec is null ? text.Get("report.missing.map") : null;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(kind), kind, null);
        }
        if (spec is null) return null;
        return includeTitle ? spec with { Title = Title(kind, redacted, text, index) } : spec;
    }

    internal static string Title(SessionChartKind kind, SessionData session, ReportText text, int index)
    {
        switch (kind)
        {
            case SessionChartKind.Association when session.Analysis is { } analysis && index >= 0 && index < analysis.Associations.Count:
                var a = analysis.Associations[index];
                return text.Format("report.chart.title.association", text.Resolve(a.FeatureLabel), new SensorLabels(session.Telemetry, text).Of(a));
            case SessionChartKind.Comparison when session.Analysis is { } analysis && index >= 0 && index < analysis.Comparisons.Count:
                var c = analysis.Comparisons[index];
                return text.Format("report.chart.title.comparison", text.Resolve(c.LabelA), text.Resolve(c.LabelB));
            default:
                return text.Get("report.chart.title." + kind);
        }
    }

    /// <summary>"SIMULATED DATA" / "FROM A FILE"; null for a real measurement.</summary>
    internal static ChartOriginTag? OriginTag(DataOrigin origin, ReportText text) => origin switch
    {
        DataOrigin.Simulated => new ChartOriginTag(text.Get("report.chart.tag.simulated"), true),
        DataOrigin.Imported => new ChartOriginTag(text.Get("report.chart.tag.imported"), false),
        _ => null,
    };

    /// <summary>Events in time order, numbered from 1; the same numbers appear in the report's timeline table.</summary>
    internal static IReadOnlyList<ChartMarker> Markers(SessionData session)
    {
        if (session.Events.Count == 0) return [];
        var ordered = OrderedEvents(session);
        var markers = new ChartMarker[ordered.Count];
        for (var i = 0; i < markers.Length; i++)
            markers[i] = new ChartMarker(ordered[i].Time, (i + 1).ToString(CultureInfo.InvariantCulture));
        return markers;
    }

    internal static List<TimelineEvent> OrderedEvents(SessionData session) =>
        [.. session.Events.Where(e => double.IsFinite(e.Time)).OrderBy(e => e.Time)];

    internal static string WithUnit(string label, string unit) => string.IsNullOrWhiteSpace(unit) ? label : label + " (" + unit + ")";

    // ---- spectrogram ---------------------------------------------------------------------------------------

    internal static SpectrogramChartSpec? Spectrogram(SessionData session, ReportText text, IReadOnlyList<ChartMarker> markers)
    {
        var data = session.Spectrogram;
        if (data is null || data.Bins <= 0 || data.Columns == 0 || data.Data.Length < data.Bins) return null;
        return new SpectrogramChartSpec
        {
            Data = data,
            Markers = markers,
            OriginTag = OriginTag(SessionFacts.Origin(session), text),
            TimeAxisTitle = text.Get("report.chart.axis.time"),
            FrequencyAxisTitle = text.Get("report.chart.axis.frequency"),
            LevelUnit = text.Get("report.unit.dbfs"),
            NoDataLabel = text.Get("report.chart.no_data"),
        };
    }

    // ---- level timeline ------------------------------------------------------------------------------------

    internal static TimelineChartSpec? Timeline(SessionData session, ReportText text, IReadOnlyList<ChartMarker> markers)
    {
        var panels = new List<TimelinePanelSpec>();
        var features = session.Features;
        var color = 0;
        if (features is not null && features.Count > 0)
        {
            var series = new List<TimeSeriesSpec>
            {
                new() { Label = text.Get("report.chart.series.overall"), Time = features.Time, Values = features.RmsDb, ColorIndex = color++, ShowRange = true },
            };
            foreach (var band in SelectBands(session, features))
            {
                series.Add(new TimeSeriesSpec
                {
                    Label = text.Format("report.chart.series.band", ReportText.Hz(SpectrumBarsChart.NominalCentre(features.Config.Bands[band].CenterHz))),
                    Time = features.Time,
                    Values = features.BandDb[band],
                    ColorIndex = color++,
                });
            }
            panels.Add(new TimelinePanelSpec
            {
                AxisTitle = WithUnit(text.Get("report.chart.axis.level"), text.Get("report.unit.dbfs")),
                Series = series,
                Weight = 1.7,
                FloorValue = Db.Floor + 10,
            });
        }

        var telemetry = session.Telemetry;
        var labels = new SensorLabels(telemetry, text);
        var groups = new List<(SensorKind Kind, string Unit, List<int> Sensors)>();
        foreach (var index in SelectSensors(session))
        {
            var sensor = telemetry.Sensors[index];
            var group = groups.FindIndex(g => g.Kind == sensor.Kind && g.Unit == sensor.Unit);
            if (group < 0)
            {
                if (groups.Count >= MaxTelemetryPanels) continue;
                groups.Add((sensor.Kind, sensor.Unit, [index]));
            }
            else if (groups[group].Sensors.Count < 3)
            {
                groups[group].Sensors.Add(index);
            }
        }
        foreach (var (kind, unit, sensors) in groups)
        {
            panels.Add(new TimelinePanelSpec
            {
                AxisTitle = text.SensorKindName(kind) is { } name ? WithUnit(name, unit) : string.IsNullOrWhiteSpace(unit) ? kind.ToString() : unit,
                Series =
                [
                    .. sensors.Select(i => new TimeSeriesSpec
                    {
                        Label = labels.Of(i),
                        Time = telemetry.Time,
                        Values = telemetry.Values[i],
                        ColorIndex = color++,
                    }),
                ],
            });
        }

        if (panels.Count == 0) return null;
        return new TimelineChartSpec
        {
            Panels = panels,
            Markers = markers,
            OriginTag = OriginTag(SessionFacts.Origin(session), text),
            TimeAxisTitle = text.Get("report.chart.axis.time"),
        };
    }

    /// <summary>Bands worth a line of their own: those holding the findings' frequencies, then the most variable ones.</summary>
    private static List<int> SelectBands(SessionData session, FeatureSeries features)
    {
        var bands = features.Config.Bands;
        var count = Math.Min(bands.Count, features.BandDb.Length);
        var selected = new List<int>();
        if (count == 0) return selected;

        if (session.Analysis is { } analysis)
        {
            foreach (var finding in analysis.Findings)
            {
                if (finding.FrequencyHz is not { } hz || !(hz > 0)) continue;
                for (var b = 0; b < count; b++)
                {
                    if (!bands[b].Contains(hz) || selected.Contains(b)) continue;
                    selected.Add(b);
                    break;
                }
                if (selected.Count >= MaxBandSeries) return selected;
            }
        }

        var spread = new List<(int Band, double Deviation)>();
        for (var b = 0; b < count; b++)
        {
            if (selected.Contains(b)) continue;
            var values = features.BandDb[b];
            double sum = 0, squares = 0;
            var n = 0;
            foreach (var v in values)
            {
                if (!float.IsFinite(v) || v <= Db.Floor + 10) continue;
                sum += v;
                squares += (double)v * v;
                n++;
            }
            if (n < 8) continue;
            var mean = sum / n;
            spread.Add((b, Math.Sqrt(Math.Max(0, squares / n - mean * mean))));
        }
        foreach (var (band, _) in spread.OrderByDescending(x => x.Deviation).ThenBy(x => x.Band))
        {
            if (selected.Count >= MaxBandSeries) break;
            selected.Add(band);
        }
        selected.Sort();
        return selected;
    }

    private static readonly SensorRole[] RolePriority =
    [
        SensorRole.GpuPower, SensorRole.CpuPower, SensorRole.GpuFanRpm, SensorRole.CpuFanRpm, SensorRole.CaseFanRpm, SensorRole.PumpRpm,
        SensorRole.GpuLoad, SensorRole.CpuLoad, SensorRole.GpuTemperature, SensorRole.CpuTemperature, SensorRole.FrameRate,
        SensorRole.BatteryRate, SensorRole.AcOnline, SensorRole.SystemPower, SensorRole.GpuCoreClock, SensorRole.CpuClock,
    ];

    /// <summary>Sensors for the telemetry panels: those the analysis found associated first, a changing charger state, then by well-known role.</summary>
    private static List<int> SelectSensors(SessionData session)
    {
        var telemetry = session.Telemetry;
        var usable = Math.Min(telemetry.Sensors.Count, telemetry.Values.Length);
        var selected = new List<int>();
        if (usable == 0 || telemetry.Count == 0) return selected;

        bool HasData(int index)
        {
            foreach (var v in telemetry.Values[index])
                if (float.IsFinite(v)) return true;
            return false;
        }

        void Add(int index)
        {
            if (index < 0 || index >= usable || selected.Count >= MaxTelemetrySeries || selected.Contains(index) || !HasData(index)) return;
            selected.Add(index);
        }

        if (session.Analysis is { } analysis)
        {
            foreach (var association in analysis.Associations
                         .Where(a => a.Strength >= AssociationStrength.Weak)
                         .OrderByDescending(a => a.Strength)
                         .ThenByDescending(a => double.IsFinite(a.LagSpearman) ? Math.Abs(a.LagSpearman) : 0))
                Add(telemetry.IndexOf(association.SensorId));
        }
        // A charger that was plugged in or out during the recording explains more than any level.
        foreach (var i in telemetry.IndicesWithRole(SensorRole.AcOnline))
            if (i < usable && telemetry.Values[i].Contains(0f) && telemetry.Values[i].Contains(1f)) Add(i);
        foreach (var role in RolePriority)
            for (var i = 0; i < usable; i++)
                if (telemetry.Sensors[i].Role == role) Add(i);
        for (var i = 0; i < usable && selected.Count < Math.Min(MaxTelemetrySeries, 3); i++) Add(i);
        return selected;
    }

    // ---- spectra -------------------------------------------------------------------------------------------

    /// <summary>Power-average level per band over the recording; NaN for a band without data.</summary>
    internal static float[] AverageBandLevels(FeatureSeries features)
    {
        var count = Math.Min(features.Config.Bands.Count, features.BandDb.Length);
        var result = new float[count];
        for (var b = 0; b < count; b++)
        {
            double power = 0;
            var n = 0;
            foreach (var v in features.BandDb[b])
            {
                if (!float.IsFinite(v)) continue;
                power += Db.ToPower(v);
                n++;
            }
            result[b] = n == 0 ? float.NaN : Db.FromPower(power / n);
        }
        return result;
    }

    internal static SpectrumBarsChartSpec? AverageSpectrum(SessionData session, ReportText text)
    {
        var features = session.Features;
        if (features is null || features.Count == 0) return null;
        var levels = AverageBandLevels(features);
        if (levels.Length == 0 || !levels.Any(float.IsFinite)) return null;
        return new SpectrumBarsChartSpec
        {
            CenterHz = [.. features.Config.Bands.Take(levels.Length).Select(b => b.CenterHz)],
            LevelsA = levels,
            LabelA = text.Get("report.chart.series.average"),
            OriginTag = OriginTag(SessionFacts.Origin(session), text),
            FrequencyAxisTitle = text.Get("report.chart.axis.band"),
            LevelAxisTitle = WithUnit(text.Get("report.chart.axis.level"), text.Get("report.unit.dbfs")),
        };
    }

    internal static SpectrumBarsChartSpec? Comparison(SessionData session, ConditionComparison comparison, ReportText text)
    {
        if (comparison.Bands.Count == 0) return null;
        var bands = comparison.Bands;
        return new SpectrumBarsChartSpec
        {
            CenterHz = [.. bands.Select(b => b.CenterHz)],
            LevelsA = [.. bands.Select(b => b.LevelADb)],
            LevelsB = [.. bands.Select(b => b.LevelBDb)],
            Notable = [.. bands.Select(b => b.Notable)],
            LabelA = text.Format("report.chart.series.condition_a", text.Resolve(comparison.LabelA)),
            LabelB = text.Format("report.chart.series.condition_b", text.Resolve(comparison.LabelB)),
            OriginTag = OriginTag(SessionFacts.Origin(session), text),
            FrequencyAxisTitle = text.Get("report.chart.axis.band"),
            LevelAxisTitle = WithUnit(text.Get("report.chart.axis.level"), text.Get("report.unit.dbfs")),
            DifferenceAxisTitle = WithUnit(text.Get("report.chart.axis.difference"), text.Get("report.unit.db")),
            NotableLabel = text.Get("report.chart.series.notable"),
        };
    }

    // ---- tone tracks ---------------------------------------------------------------------------------------

    internal static ToneTracksChartSpec? ToneTracks(SessionData session, ReportText text, IReadOnlyList<ChartMarker> markers, out int omitted)
    {
        omitted = 0;
        var tracks = session.Analysis?.ToneTracks;
        if (tracks is null || tracks.Count == 0) return null;

        var usable = tracks.Where(t => Math.Min(t.Times.Length, t.Hz.Length) > 0).ToList();
        if (usable.Count == 0) return null;
        // Tones the findings are about, then the most prominent and longest-lived; ties are resolved by id so the
        // choice is reproducible. Short pieces beside a tone that is already drawn would only add clutter.
        var cited = session.Analysis!.Findings.SelectMany(f => f.ToneTrackIds).ToHashSet();
        var chosen = new List<ToneTrack>();
        foreach (var track in usable
                     .OrderByDescending(t => cited.Contains(t.Id))
                     .ThenByDescending(t => Math.Max(0, (double)t.MedianProminenceDb) * Math.Sqrt(Math.Max(0.1, t.Duration)))
                     .ThenBy(t => t.Id))
        {
            if (chosen.Count >= MaxToneTracks) break;
            if (cited.Contains(track.Id) || !chosen.Exists(c => IsPieceBeside(track, c))) chosen.Add(track);
        }
        chosen.Sort((a, b) => a.MedianHz.CompareTo(b.MedianHz));
        omitted = usable.Count - chosen.Count;

        var groupColors = new Dictionary<int, int>();
        var next = 0;
        var lines = new List<ToneTrackLineSpec>(chosen.Count);
        foreach (var track in chosen)
        {
            int color;
            if (track.HarmonicGroup >= 0)
            {
                if (!groupColors.TryGetValue(track.HarmonicGroup, out color)) groupColors[track.HarmonicGroup] = color = next++;
            }
            else
            {
                color = next++;
            }
            lines.Add(new ToneTrackLineSpec { Label = ReportText.Hz(track.MedianHz), Times = track.Times, Hz = track.Hz, ColorIndex = color });
        }

        var duration = session.Manifest.DurationSeconds;
        return new ToneTracksChartSpec
        {
            Tracks = lines,
            Markers = markers,
            StartTime = 0,
            EndTime = duration > 0 ? Math.Max(duration, chosen.Max(t => t.EndTime)) : double.NaN,
            OriginTag = OriginTag(SessionFacts.Origin(session), text),
            TimeAxisTitle = text.Get("report.chart.axis.time"),
            FrequencyAxisTitle = text.Get("report.chart.axis.frequency"),
        };
    }

    private static bool IsPieceBeside(ToneTrack track, ToneTrack other)
    {
        var shared = Math.Min(track.EndTime, other.EndTime) - Math.Max(track.StartTime, other.StartTime);
        return Math.Abs(Math.Log(track.MedianHz / other.MedianHz)) < 0.05 && shared > track.Duration / 2;
    }

    // ---- association ---------------------------------------------------------------------------------------

    internal static AssociationChartSpec? Association(SessionData session, AssociationResult association, ReportText text)
    {
        if (association.Strength == AssociationStrength.NotAssessable) return null;
        var telemetry = session.Telemetry;
        var sensorIndex = telemetry.IndexOf(association.SensorId);
        if (sensorIndex < 0 || sensorIndex >= telemetry.Values.Length || telemetry.Count < 3) return null;
        if (!TryFeatureSeries(session, association.FeatureId, out var featureTime, out var featureValues, out var isFrequency)) return null;

        var sensorValues = telemetry.Values[sensorIndex];
        var count = Math.Min(telemetry.Time.Length, sensorValues.Length);
        var halfWindow = Math.Max(0.25, MedianStep(telemetry.Time, count) / 2);
        var lag = double.IsFinite(association.LagSeconds) ? association.LagSeconds : 0;

        var xs = new List<double>(count);
        var ys = new List<double>(count);
        var cursor = 0;
        for (var k = 0; k < count; k++)
        {
            var x = sensorValues[k];
            if (!float.IsFinite(x)) continue;
            // The sound is compared with the sensor value "lag" seconds earlier (positive lag = sound follows sensor).
            var centre = telemetry.Time[k] + lag;
            while (cursor < featureTime.Length && featureTime[cursor] < centre - halfWindow) cursor++;
            double sum = 0;
            var n = 0;
            for (var i = cursor; i < featureTime.Length && featureTime[i] <= centre + halfWindow; i++)
            {
                if (!float.IsFinite(featureValues[i])) continue;
                sum += featureValues[i];
                n++;
            }
            if (n == 0) continue;
            xs.Add(x);
            ys.Add(sum / n);
        }
        if (xs.Count < 3) return null;

        var slope = association.Slope;
        var fromAnalysis = double.IsFinite(slope);
        if (!fromAnalysis) slope = TheilSenSlope(xs, ys);
        var intercept = double.NaN;
        if (double.IsFinite(slope))
        {
            var residuals = new double[xs.Count];
            for (var i = 0; i < residuals.Length; i++) residuals[i] = ys[i] - slope * xs[i];
            Array.Sort(residuals);
            intercept = residuals[residuals.Length / 2];
        }

        var featureUnit = text.Get(isFrequency ? "report.unit.hz" : "report.unit.dbfs");
        var slopeUnit = text.Get(isFrequency ? "report.unit.hz" : "report.unit.db");
        var sensorUnit = string.IsNullOrWhiteSpace(association.SensorUnit) ? telemetry.Sensors[sensorIndex].Unit : association.SensorUnit;
        var notes = new List<string>
        {
            text.Format("report.chart.assoc.strength", text.Term(association.Strength)),
            text.Format("report.chart.assoc.spearman", ReportText.Signed(association.LagSpearman is var ls && double.IsFinite(ls) ? ls : association.Spearman, "0.00")),
            text.Format("report.chart.assoc.lag", ReportText.Signed(lag, "0.0")),
            text.Format("report.chart.assoc.samples", xs.Count.ToString(CultureInfo.InvariantCulture), ReportText.Number(association.EffectiveSampleCount, "0")),
        };
        if (double.IsFinite(association.AdjustedPValue))
            notes.Add(text.Format("report.chart.assoc.pvalue", FormatP(association.AdjustedPValue)));

        return new AssociationChartSpec
        {
            X = [.. xs],
            Y = [.. ys],
            XAxisTitle = WithUnit(new SensorLabels(telemetry, text).Of(association), sensorUnit),
            YAxisTitle = WithUnit(text.Resolve(association.FeatureLabel), featureUnit),
            TrendSlope = slope,
            TrendIntercept = intercept,
            TrendLabel = double.IsFinite(slope) ? TrendLabel(slope, slopeUnit, sensorUnit, text) : "",
            PointsLabel = text.Get("report.chart.assoc.points"),
            Notes = notes,
            OriginTag = OriginTag(SessionFacts.Origin(session), text),
        };
    }

    internal static string FormatP(double p)
    {
        if (!double.IsFinite(p)) return ReportText.Missing;
        return p < 0.001 ? "< 0.001" : p.ToString(p < 0.1 ? "0.000" : "0.00", CultureInfo.InvariantCulture);
    }

    /// <summary>"Trend: +2.1 dB per 100 RPM": the step of the reading is chosen so that the change is a readable number.</summary>
    private static string TrendLabel(double slope, string unit, string sensorUnit, ReportText text)
    {
        var step = 1;
        while (step < 100_000 && Math.Abs(slope) * step < 0.5) step *= 10;
        if (Math.Abs(slope) * step < 0.05) step = 1; // practically flat at any step
        var change = ReportText.Signed(slope * step, Math.Abs(slope) * step >= 10 ? "0" : "0.0");
        var reading = string.IsNullOrWhiteSpace(sensorUnit) ? text.Get("report.chart.assoc.unit_step") : sensorUnit;
        return text.Format("report.chart.assoc.trend", change, unit, step == 1 ? reading : step.ToString(CultureInfo.InvariantCulture) + " " + reading);
    }

    /// <summary>
    /// The time series behind an association's feature id: "level", "band:LOW-HIGH", "tone:HZ" (level of that tone)
    /// or "tonefreq:HZ" (its frequency). False when the id is not understood or the session lacks the data.
    /// </summary>
    internal static bool TryFeatureSeries(SessionData session, string featureId, out double[] time, out float[] values, out bool isFrequency)
    {
        time = [];
        values = [];
        isFrequency = false;
        if (string.IsNullOrEmpty(featureId)) return false;
        var features = session.Features;

        if (featureId.Equals("level", StringComparison.OrdinalIgnoreCase))
        {
            if (features is null || features.Count == 0) return false;
            time = features.Time;
            values = features.RmsDb;
            return true;
        }

        var colon = featureId.IndexOf(':');
        if (colon <= 0) return false;
        var kind = featureId[..colon].ToLowerInvariant();
        var argument = featureId[(colon + 1)..];

        if (kind == "band")
        {
            if (features is null || features.Count == 0) return false;
            var dash = argument.IndexOf('-', 1);
            if (dash <= 0 ||
                !double.TryParse(argument[..dash], NumberStyles.Float, CultureInfo.InvariantCulture, out var low) ||
                !double.TryParse(argument[(dash + 1)..], NumberStyles.Float, CultureInfo.InvariantCulture, out var high) || !(high > low))
                return false;

            var bands = features.Config.Bands;
            var usable = Math.Min(bands.Count, features.BandDb.Length);
            var members = new List<int>();
            for (var b = 0; b < usable; b++)
                if (bands[b].CenterHz >= low * 0.999 && bands[b].CenterHz <= high * 1.001) members.Add(b);
            if (members.Count == 0)
                for (var b = 0; b < usable; b++)
                    if (bands[b].HighHz > low && bands[b].LowHz < high) members.Add(b);
            if (members.Count == 0) return false;

            time = features.Time;
            if (members.Count == 1)
            {
                values = features.BandDb[members[0]];
                return true;
            }
            values = new float[features.Count];
            for (var i = 0; i < values.Length; i++)
            {
                double power = 0;
                var any = false;
                foreach (var b in members)
                {
                    var v = features.BandDb[b][i];
                    if (!float.IsFinite(v)) continue;
                    power += Db.ToPower(v);
                    any = true;
                }
                values[i] = any ? Db.FromPower(power) : float.NaN;
            }
            return true;
        }

        if (kind is "tone" or "tonefreq")
        {
            if (!double.TryParse(argument, NumberStyles.Float, CultureInfo.InvariantCulture, out var hz) || !(hz > 0)) return false;
            isFrequency = kind == "tonefreq";

            // Prefer the tracked tone (it follows drift); fall back to the per-frame peaks near the frequency.
            var track = session.Analysis?.ToneTracks
                .Where(t => t.Times.Length > 0 && Math.Abs(Math.Log(t.MedianHz / hz)) < 0.03)
                .OrderBy(t => Math.Abs(Math.Log(t.MedianHz / hz)))
                .ThenByDescending(t => t.Duration)
                .FirstOrDefault();
            if (track is not null)
            {
                var source = isFrequency ? track.Hz : track.LevelDb;
                if (source.Length >= track.Times.Length)
                {
                    time = track.Times;
                    values = source;
                    return true;
                }
            }

            if (features is null || features.Count == 0 || features.Tones.Length < features.Count) return false;
            time = features.Time;
            values = new float[features.Count];
            for (var i = 0; i < values.Length; i++)
            {
                values[i] = float.NaN;
                var best = 0.02; // within 2 % of the frequency
                foreach (var peak in features.Tones[i] ?? [])
                {
                    if (!(peak.FrequencyHz > 0)) continue;
                    var distance = Math.Abs(Math.Log(peak.FrequencyHz / hz));
                    if (distance >= best) continue;
                    best = distance;
                    values[i] = isFrequency ? peak.FrequencyHz : peak.LevelDb;
                }
            }
            return true;
        }

        return false;
    }

    private static double MedianStep(double[] time, int count)
    {
        if (count < 2) return 1;
        var steps = new List<double>(Math.Min(count - 1, 2000));
        var stride = Math.Max(1, (count - 1) / 2000);
        for (var i = stride; i < count; i += stride)
        {
            var d = time[i] - time[i - 1];
            if (d > 0 && double.IsFinite(d)) steps.Add(d);
        }
        if (steps.Count == 0) return 1;
        steps.Sort();
        return steps[steps.Count / 2];
    }

    /// <summary>Median of pairwise slopes (robust to outliers), on an even subsample of at most 300 points.</summary>
    private static double TheilSenSlope(List<double> xs, List<double> ys)
    {
        var stride = Math.Max(1, xs.Count / 300);
        var slopes = new List<double>();
        for (var i = 0; i < xs.Count; i += stride)
        {
            for (var j = i + stride; j < xs.Count; j += stride)
            {
                var dx = xs[j] - xs[i];
                if (Math.Abs(dx) < 1e-12) continue;
                slopes.Add((ys[j] - ys[i]) / dx);
            }
        }
        if (slopes.Count == 0) return double.NaN;
        slopes.Sort();
        return slopes[slopes.Count / 2];
    }

    // ---- acoustic map --------------------------------------------------------------------------------------

    internal static AcousticMapChartSpec? Map(SessionData session, ReportText text)
    {
        var result = session.Analysis?.Map;
        if (result is not null && result.Points.Count > 0)
        {
            var points = result.Points.Select(p => new MapPointSpec(
                p.X, p.Y, text.Resolve(p.Label), float.IsFinite(p.RelativeDb) ? p.RelativeDb : double.NaN,
                float.IsFinite(p.RelativeDb) ? text.DeltaDb(p.RelativeDb) : ReportText.Missing, p.Rank)).ToList();
            var measured = points.Count(p => double.IsFinite(p.Value));
            return new AcousticMapChartSpec
            {
                LayoutId = result.LayoutId,
                Points = points,
                ScaleTitle = text.Get("report.chart.map.scale"),
                FieldCaption = text.Format("report.chart.map.field_caption", measured),
                NoFieldCaption = text.Format("report.chart.map.no_field_caption", measured),
                OriginTag = OriginTag(SessionFacts.Origin(session), text),
            };
        }

        // Positions were captured but never analysed: show where they are, with no values and no field.
        if (session.Map is { Positions.Count: > 0 } info)
        {
            return new AcousticMapChartSpec
            {
                LayoutId = info.LayoutId,
                Points = [.. info.Positions.Select(p => new MapPointSpec(p.X, p.Y, text.Resolve(p.Label), double.NaN, ReportText.Missing, 0))],
                ScaleTitle = text.Get("report.chart.map.scale"),
                NoFieldCaption = text.Get("report.chart.map.not_analysed"),
                ShowField = false,
                OriginTag = OriginTag(SessionFacts.Origin(session), text),
            };
        }
        return null;
    }
}
