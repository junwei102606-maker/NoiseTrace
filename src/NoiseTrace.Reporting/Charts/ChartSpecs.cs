using NoiseTrace.Core.Signal;

namespace NoiseTrace.Reporting.Charts;

/// <summary>
/// Everything a chart needs to be drawn: data plus already-resolved, already-redacted labels. Specs are plain
/// immutable data; build them with <see cref="SessionCharts"/> or by hand and render them with <see cref="ChartRenderer"/>.
/// </summary>
public abstract record ChartSpec
{
    /// <summary>Optional title drawn inside the image (reports put the caption outside instead).</summary>
    public string? Title { get; init; }

    /// <summary>
    /// Text of the origin tag drawn in the top-right corner ("SIMULATED DATA"). Must be set whenever the data are
    /// not a real measurement, so an exported image can never pass for one.
    /// </summary>
    public ChartOriginTag? OriginTag { get; init; }
}

/// <summary>Where the data of a chart come from, as printed on it. Violet is reserved for simulated data.</summary>
public sealed record ChartOriginTag(string Text, bool IsSimulated);

/// <summary>A vertical marker on a time axis (an event on the session timeline).</summary>
/// <param name="Time">Session seconds.</param>
/// <param name="Label">Short flag text, normally the event number used in the timeline table.</param>
public readonly record struct ChartMarker(double Time, string Label);

/// <summary>Recorded spectrogram: log-frequency axis, time axis, event markers and a colour scale in dBFS.</summary>
public sealed record SpectrogramChartSpec : ChartSpec
{
    public required SpectrogramSeries Data { get; init; }
    /// <summary>Visible time span in session seconds; NaN = the span of the data.</summary>
    public double StartTime { get; init; } = double.NaN;
    public double EndTime { get; init; } = double.NaN;
    /// <summary>Level mapped to the bottom / top of the colour scale; null = chosen from the data.</summary>
    public float? FloorDb { get; init; }
    public float? CeilingDb { get; init; }
    public IReadOnlyList<ChartMarker> Markers { get; init; } = [];
    public string TimeAxisTitle { get; init; } = "Time (min:s)";
    public string FrequencyAxisTitle { get; init; } = "Frequency (Hz)";
    /// <summary>Unit shown above the colour scale. Levels are relative to digital full scale, never dB SPL.</summary>
    public string LevelUnit { get; init; } = "dBFS";
    /// <summary>Legend text for stretches without data (shown only when there are any).</summary>
    public string NoDataLabel { get; init; } = "no data";
}

/// <summary>One line on a time axis. NaN values and long time gaps break the line.</summary>
public sealed record TimeSeriesSpec
{
    public required string Label { get; init; }
    public required double[] Time { get; init; }
    public required float[] Values { get; init; }
    /// <summary>Index into the theme's series palette.</summary>
    public int ColorIndex { get; init; }
    /// <summary>Draw the per-pixel minimum..maximum range as a band behind the line (useful for dense level data).</summary>
    public bool ShowRange { get; init; }
}

/// <summary>One stacked panel of the timeline chart; all its series share a unit and a value axis.</summary>
public sealed record TimelinePanelSpec
{
    /// <summary>Axis title including the unit, e.g. "Level (dBFS)" or "Power (W)".</summary>
    public required string AxisTitle { get; init; }
    public required IReadOnlyList<TimeSeriesSpec> Series { get; init; }
    /// <summary>Relative height of the panel.</summary>
    public double Weight { get; init; } = 1;
    /// <summary>
    /// Values at or below this are ignored when the axis range is chosen (they are still drawn, clipped at the
    /// frame). Used for level panels so that digital silence at -160 dBFS does not flatten everything else.
    /// </summary>
    public double? FloorValue { get; init; }
}

/// <summary>Overall level and band levels over time with telemetry panels on the same time axis.</summary>
public sealed record TimelineChartSpec : ChartSpec
{
    public required IReadOnlyList<TimelinePanelSpec> Panels { get; init; }
    public double StartTime { get; init; } = double.NaN;
    public double EndTime { get; init; } = double.NaN;
    public IReadOnlyList<ChartMarker> Markers { get; init; } = [];
    public string TimeAxisTitle { get; init; } = "Time (min:s)";
}

/// <summary>
/// Average spectrum as third-octave bars. With <see cref="LevelsB"/> the two conditions are drawn side by side and a
/// second panel shows the difference B - A.
/// </summary>
public sealed record SpectrumBarsChartSpec : ChartSpec
{
    public required double[] CenterHz { get; init; }
    /// <summary>Level per band in dBFS; NaN = no data for the band (no bar is drawn).</summary>
    public required float[] LevelsA { get; init; }
    public float[]? LevelsB { get; init; }
    public string LabelA { get; init; } = "";
    public string LabelB { get; init; } = "";
    /// <summary>Bands whose difference is notable (highlighted in the difference panel); aligned with the bands.</summary>
    public bool[]? Notable { get; init; }
    public string FrequencyAxisTitle { get; init; } = "Third-octave band (Hz)";
    public string LevelAxisTitle { get; init; } = "Level (dBFS)";
    public string DifferenceAxisTitle { get; init; } = "B - A (dB)";
    public string NotableLabel { get; init; } = "notable difference";
}

/// <summary>Trajectory of one tone track.</summary>
public sealed record ToneTrackLineSpec
{
    /// <summary>Label drawn at the end of the line, e.g. "12.4 kHz".</summary>
    public required string Label { get; init; }
    public required double[] Times { get; init; }
    public required float[] Hz { get; init; }
    /// <summary>Tracks of one harmonic series share a colour index.</summary>
    public int ColorIndex { get; init; }
}

/// <summary>Tone tracks: frequency (log axis) against time.</summary>
public sealed record ToneTracksChartSpec : ChartSpec
{
    public required IReadOnlyList<ToneTrackLineSpec> Tracks { get; init; }
    public double StartTime { get; init; } = double.NaN;
    public double EndTime { get; init; } = double.NaN;
    public IReadOnlyList<ChartMarker> Markers { get; init; } = [];
    public string TimeAxisTitle { get; init; } = "Time (min:s)";
    public string FrequencyAxisTitle { get; init; } = "Frequency (Hz)";
}

/// <summary>Sound feature against sensor value as a scatter plot with a trend line.</summary>
public sealed record AssociationChartSpec : ChartSpec
{
    /// <summary>Sensor values.</summary>
    public required double[] X { get; init; }
    /// <summary>Feature values, aligned with <see cref="X"/>.</summary>
    public required double[] Y { get; init; }
    public required string XAxisTitle { get; init; }
    public required string YAxisTitle { get; init; }
    /// <summary>Trend line y = slope * x + intercept; NaN = no line.</summary>
    public double TrendSlope { get; init; } = double.NaN;
    public double TrendIntercept { get; init; } = double.NaN;
    public string TrendLabel { get; init; } = "";
    public string PointsLabel { get; init; } = "";
    /// <summary>Statistic lines listed next to the plot ("Spearman 0.82", "Lag +1.5 s" ...).</summary>
    public IReadOnlyList<string> Notes { get; init; } = [];
}

/// <summary>A probe position on the acoustic map.</summary>
/// <param name="X">Normalised 0..1, left to right on the schematic.</param>
/// <param name="Y">Normalised 0..1, top to bottom on the schematic.</param>
/// <param name="Label">Position name.</param>
/// <param name="Value">Level relative to the quietest position in dB; NaN when not measured.</param>
/// <param name="ValueText">The value as text ("+6.2 dB").</param>
/// <param name="Rank">1 = loudest.</param>
public readonly record struct MapPointSpec(double X, double Y, string Label, double Value, string ValueText, int Rank);

/// <summary>
/// Acoustic map: device outline, sample points with their values and, from three points up, an interpolated field.
/// The field is an estimate between sample points and is always captioned as such.
/// </summary>
public sealed record AcousticMapChartSpec : ChartSpec
{
    /// <summary>"tower", "sff", "laptop" or "custom".</summary>
    public required string LayoutId { get; init; }
    public required IReadOnlyList<MapPointSpec> Points { get; init; }
    /// <summary>Title of the colour scale, e.g. "dB relative to the quietest position".</summary>
    public string ScaleTitle { get; init; } = "dB relative to the quietest position";
    /// <summary>Caption drawn under the map whenever a field is shown ("Estimate interpolated from 6 sample points ...").</summary>
    public string FieldCaption { get; init; } = "";
    /// <summary>Caption drawn instead when there are too few points for a field.</summary>
    public string NoFieldCaption { get; init; } = "";
    public bool ShowField { get; init; } = true;
}
