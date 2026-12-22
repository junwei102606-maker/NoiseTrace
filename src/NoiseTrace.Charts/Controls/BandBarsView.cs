using Avalonia;
using NoiseTrace.Core.Signal;
using SkiaSharp;

namespace NoiseTrace.Charts;

/// <summary>What a <see cref="BandBarsView"/> shows.</summary>
public enum BandBarsMode
{
    /// <summary>Level of each band in dBFS; a second data set is drawn as outlined bars.</summary>
    Levels,

    /// <summary>First minus second data set in dB, around a zero line.</summary>
    Difference,
}

/// <summary>
/// Thread-safe hand-over of band levels (for example third-octave levels) with peak hold from the analysis thread to
/// a <see cref="BandBarsView"/>.
/// </summary>
public sealed class BandLevelStore : IBandLevelSource
{
    private const float DecayDbPerSecond = 20f;
    private readonly Lock _gate = new();
    private readonly double _holdSeconds;
    private float[] _levels = [];
    private float[] _peaks = [];
    private double[] _peakTimes = [];
    private double _time = double.NaN;
    private int _count;
    private long _version;

    /// <summary>Creates a store whose peaks are held for <paramref name="holdSeconds"/> and then fall by 20 dB per second.</summary>
    public BandLevelStore(double holdSeconds = 3) => _holdSeconds = holdSeconds;

    /// <inheritdoc/>
    public long Version => Interlocked.Read(ref _version);

    /// <summary>Publishes the level of every band in dBFS. One producer thread; allocates only when the band count changes.</summary>
    public void Publish(ReadOnlySpan<float> levelsDb, double time)
    {
        lock (_gate)
        {
            if (levelsDb.Length != _count || time < _time)
            {
                _count = levelsDb.Length;
                _levels = new float[_count];
                _peaks = new float[_count];
                _peakTimes = new double[_count];
                Array.Fill(_peaks, float.NaN);
                _time = time;
            }

            var fall = DecayDbPerSecond * (float)(time - _time);
            for (var i = 0; i < _count; i++)
            {
                var level = levelsDb[i];
                _levels[i] = level;
                if (float.IsNaN(_peaks[i]) || level >= _peaks[i])
                {
                    _peaks[i] = level;
                    _peakTimes[i] = time;
                }
                else if (time - _peakTimes[i] > _holdSeconds)
                {
                    _peaks[i] = MathF.Max(level, _peaks[i] - fall);
                }
            }

            _time = time;
            _version++;
        }
    }

    /// <summary>Forgets all levels.</summary>
    public void Clear()
    {
        lock (_gate)
        {
            _count = 0;
            _time = double.NaN;
            _version++;
        }
    }

    /// <inheritdoc/>
    public int Read(Span<float> levelsDb, Span<float> peaksDb)
    {
        lock (_gate)
        {
            var n = Math.Min(_count, Math.Min(levelsDb.Length, peaksDb.Length));
            _levels.AsSpan(0, n).CopyTo(levelsDb);
            _peaks.AsSpan(0, n).CopyTo(peaksDb);
            return n;
        }
    }
}

/// <summary>
/// Band levels as bars, with optional peak ticks, an optional second data set (outlined, violet) and a difference mode.
/// Data comes either live from <see cref="Source"/> or from the <see cref="Levels"/> array.
/// </summary>
public sealed class BandBarsView : InteractiveChart
{
    /// <summary>Defines the <see cref="Bands"/> property.</summary>
    public static readonly StyledProperty<IReadOnlyList<FrequencyBand>?> BandsProperty =
        AvaloniaProperty.Register<BandBarsView, IReadOnlyList<FrequencyBand>?>(nameof(Bands));

    /// <summary>Defines the <see cref="Source"/> property.</summary>
    public static readonly StyledProperty<IBandLevelSource?> SourceProperty =
        AvaloniaProperty.Register<BandBarsView, IBandLevelSource?>(nameof(Source));

    /// <summary>Defines the <see cref="Levels"/> property.</summary>
    public static readonly StyledProperty<float[]?> LevelsProperty =
        AvaloniaProperty.Register<BandBarsView, float[]?>(nameof(Levels));

    /// <summary>Defines the <see cref="CompareLevels"/> property.</summary>
    public static readonly StyledProperty<float[]?> CompareLevelsProperty =
        AvaloniaProperty.Register<BandBarsView, float[]?>(nameof(CompareLevels));

    /// <summary>Defines the <see cref="Label"/> property.</summary>
    public static readonly StyledProperty<string?> LabelProperty =
        AvaloniaProperty.Register<BandBarsView, string?>(nameof(Label));

    /// <summary>Defines the <see cref="CompareLabel"/> property.</summary>
    public static readonly StyledProperty<string?> CompareLabelProperty =
        AvaloniaProperty.Register<BandBarsView, string?>(nameof(CompareLabel));

    /// <summary>Defines the <see cref="Mode"/> property.</summary>
    public static readonly StyledProperty<BandBarsMode> ModeProperty =
        AvaloniaProperty.Register<BandBarsView, BandBarsMode>(nameof(Mode));

    /// <summary>Defines the <see cref="ShowPeaks"/> property.</summary>
    public static readonly StyledProperty<bool> ShowPeaksProperty =
        AvaloniaProperty.Register<BandBarsView, bool>(nameof(ShowPeaks), true);

    /// <summary>Defines the <see cref="FloorDb"/> property.</summary>
    public static readonly StyledProperty<double> FloorDbProperty =
        AvaloniaProperty.Register<BandBarsView, double>(nameof(FloorDb), -110.0);

    /// <summary>Defines the <see cref="CeilingDb"/> property.</summary>
    public static readonly StyledProperty<double> CeilingDbProperty =
        AvaloniaProperty.Register<BandBarsView, double>(nameof(CeilingDb), -10.0);

    /// <summary>Defines the <see cref="DifferenceRangeDb"/> property.</summary>
    public static readonly StyledProperty<double> DifferenceRangeDbProperty =
        AvaloniaProperty.Register<BandBarsView, double>(nameof(DifferenceRangeDb), double.NaN);

    private readonly BandBarsScene _scene = new();

    static BandBarsView() => AffectsRender<BandBarsView>(BandsProperty, LevelsProperty, CompareLevelsProperty,
        LabelProperty, CompareLabelProperty, ModeProperty, ShowPeaksProperty, FloorDbProperty, CeilingDbProperty,
        DifferenceRangeDbProperty);

    /// <summary>The bands, in ascending frequency (normally <c>AnalysisConfig.Bands</c>).</summary>
    public IReadOnlyList<FrequencyBand>? Bands
    {
        get => GetValue(BandsProperty);
        set => SetValue(BandsProperty, value);
    }

    /// <summary>Live levels. Takes precedence over <see cref="Levels"/>.</summary>
    public IBandLevelSource? Source
    {
        get => GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    /// <summary>Fixed levels in dBFS, one per band (NaN = not measured). Assign a new array to change them.</summary>
    public float[]? Levels
    {
        get => GetValue(LevelsProperty);
        set => SetValue(LevelsProperty, value);
    }

    /// <summary>Second data set in dBFS, one per band, or null.</summary>
    public float[]? CompareLevels
    {
        get => GetValue(CompareLevelsProperty);
        set => SetValue(CompareLevelsProperty, value);
    }

    /// <summary>Name of the first data set (already localised).</summary>
    public string? Label
    {
        get => GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    /// <summary>Name of the second data set (already localised).</summary>
    public string? CompareLabel
    {
        get => GetValue(CompareLabelProperty);
        set => SetValue(CompareLabelProperty, value);
    }

    /// <summary>Levels (default) or first minus second data set.</summary>
    public BandBarsMode Mode
    {
        get => GetValue(ModeProperty);
        set => SetValue(ModeProperty, value);
    }

    /// <summary>Draws the held peaks a live source supplies (default true).</summary>
    public bool ShowPeaks
    {
        get => GetValue(ShowPeaksProperty);
        set => SetValue(ShowPeaksProperty, value);
    }

    /// <summary>Bottom of the level axis in dBFS (default -110).</summary>
    public double FloorDb
    {
        get => GetValue(FloorDbProperty);
        set => SetValue(FloorDbProperty, value);
    }

    /// <summary>Top of the level axis in dBFS (default -10).</summary>
    public double CeilingDb
    {
        get => GetValue(CeilingDbProperty);
        set => SetValue(CeilingDbProperty, value);
    }

    /// <summary>Largest difference on the axis of the difference mode in dB; NaN (default) = adapt to the data, at least 6 dB.</summary>
    public double DifferenceRangeDb
    {
        get => GetValue(DifferenceRangeDbProperty);
        set => SetValue(DifferenceRangeDbProperty, value);
    }

    private protected override ChartScene SceneCore => _scene;

    private protected override bool HasLiveSource => Source is not null;

    private protected override long DataVersion => Source?.Version ?? 0;

    internal BandBarsScene Scene => _scene;

    /// <inheritdoc/>
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SourceProperty) OnSourceChanged();
    }

    private protected override void UpdateScene(bool pullData)
    {
        var scene = _scene;
        scene.Plot = scene.LayoutPlot();
        scene.Paused = IsPaused;
        scene.SetBands(Bands);
        var count = scene.Count;
        if (Source is { } source)
        {
            if (pullData)
            {
                var read = source.Read(scene.First.AsSpan(0, count), scene.Peaks.AsSpan(0, count));
                scene.First.AsSpan(read, count - read).Fill(float.NaN);
                scene.Peaks.AsSpan(read, count - read).Fill(float.NaN);
            }
        }
        else
        {
            Copy(Levels, scene.First, count);
            scene.Peaks.AsSpan(0, count).Fill(float.NaN);
        }

        Copy(CompareLevels, scene.Second, count);
        scene.HasSecond = CompareLevels is not null;
        scene.Difference = Mode == BandBarsMode.Difference;
        scene.ShowPeaks = ShowPeaks;
        scene.FirstLabel = Label ?? "";
        scene.SecondLabel = CompareLabel ?? "";
        if (scene.Difference)
        {
            var range = DifferenceRangeDb;
            if (!double.IsFinite(range) || range <= 0)
            {
                range = 5.5;
                for (var i = 0; i < count; i++)
                {
                    var d = Math.Abs(scene.First[i] - scene.Second[i]);
                    if (float.IsFinite(d)) range = Math.Max(range, d);
                }

                range = Math.Ceiling((range + 0.5) / 3) * 3;
            }

            scene.Axis = new DbAxis(-range, range);
        }
        else
        {
            scene.Axis = new DbAxis(FloorDb, CeilingDb);
        }

        UpdateHover();
    }

    private static void Copy(float[]? from, float[] to, int count)
    {
        var n = Math.Min(count, from?.Length ?? 0);
        if (n > 0) from.AsSpan(0, n).CopyTo(to);
        to.AsSpan(n, count - n).Fill(float.NaN);
    }

    private void UpdateHover()
    {
        var scene = _scene;
        var tag = scene.Tag;
        tag.Clear();
        scene.HoverBand = -1;
        if (!IsHovering || scene.Count == 0 || !scene.Plot.Contains(PointerPixel)) return;
        var band = Math.Clamp((int)((PointerPixel.X - scene.Plot.Left) / scene.Plot.Width * scene.Count), 0, scene.Count - 1);
        scene.HoverBand = band;
        scene.Hover = PointerPixel;
        tag.AddHertz(BandBarsScene.Nominal(scene.CenterOf(band)), 3, strong: true);
        if (scene.Difference)
        {
            tag.Add("  ");
            tag.AddDb(scene.First[band] - scene.Second[band], unit: "dB", forceSign: true);
        }

        AddLine(tag, scene.FirstLabel, scene.First[band]);
        if (scene.HasSecond) AddLine(tag, scene.SecondLabel, scene.Second[band]);
        if (!scene.Difference && ShowPeaks && float.IsFinite(scene.Peaks[band]))
            AddLine(tag, ChartStrings.Get(ChartStringKeys.PeakHold), scene.Peaks[band]);
    }

    private static void AddLine(TagText tag, string label, float level)
    {
        tag.NewLine();
        if (label.Length > 0)
        {
            tag.Add(label, TextTone.Secondary);
            tag.Add("  ");
        }

        if (float.IsNaN(level)) tag.Add(ChartStrings.Get(ChartStringKeys.NotMeasured), TextTone.Muted);
        else tag.AddDb(level);
    }
}

/// <summary>Drawing half of <see cref="BandBarsView"/>.</summary>
internal sealed class BandBarsScene : ChartScene
{
    private readonly TickList _levelTicks = new();
    private readonly TickList _bandTicks = new();
    private FrequencyBand[] _bands = [];
    private IReadOnlyList<FrequencyBand>? _source;

    public SKRect Plot;
    public DbAxis Axis = new(-110, -10);
    public float[] First = [];
    public float[] Second = [];
    public float[] Peaks = [];
    public bool HasSecond;
    public bool Difference;
    public bool ShowPeaks;
    public bool Paused;
    public int HoverBand = -1;
    public SKPoint Hover;
    public string FirstLabel = "";
    public string SecondLabel = "";

    public int Count => _bands.Length;

    public TagText Tag { get; } = new();

    public SKRect LayoutPlot() => PlotRect();

    public double CenterOf(int band) => _bands[band].CenterHz;

    public void SetBands(IReadOnlyList<FrequencyBand>? bands)
    {
        if (ReferenceEquals(bands, _source) && (bands?.Count ?? 0) == _bands.Length) return;
        _source = bands;
        _bands = bands is null ? [] : [.. bands];
        First = new float[_bands.Length];
        Second = new float[_bands.Length];
        Peaks = new float[_bands.Length];
        Array.Fill(First, float.NaN);
        Array.Fill(Peaks, float.NaN);
        _bandTicks.Clear();
        Span<char> text = stackalloc char[24];
        for (var i = 0; i < _bands.Length; i++)
        {
            // Nominal octave centres (31.5, 63, 125 ... 16k) keep their label longest, every third band is an octave.
            var centre = _bands[i].CenterHz;
            var octave = Math.Log2(centre / 1000);
            var index = _bandTicks.Add(centre, (i + 0.5) / _bands.Length, false,
                Math.Abs(octave - Math.Round(octave)) < 0.04 ? (byte)2 : (byte)1);
            if (ChartFormat.TryHertzTick(Nominal(centre), text, out var n)) _bandTicks.SetLabel(index, text[..n]);
        }
    }

    protected override void OnDraw(SKCanvas canvas)
    {
        DrawPlotBackground(canvas, Plot);
        Axis.GetTicks(_levelTicks, Plot.Height / Scale, 28, forceSign: Difference);
        DrawGridHorizontal(canvas, Plot, _levelTicks);
        var hasData = false;
        var slot = Plot.Width / Math.Max(1, Count);
        var gap = MathF.Max(1, MathF.Round(MathF.Min(Dip(4), slot * 0.2f)));
        if (HoverBand >= 0)
            FillRect(canvas, Plot.Left + HoverBand * slot, Plot.Top, Plot.Left + (HoverBand + 1) * slot, Plot.Bottom,
                WithOpacity(Theme.TextSecondary, 0.10f));
        for (var i = 0; i < Count; i++)
        {
            var left = MathF.Round(Plot.Left + i * slot + gap / 2);
            var right = MathF.Max(left + 1, MathF.Round(Plot.Left + (i + 1) * slot - gap / 2));
            hasData |= Difference ? DrawDifference(canvas, i, left, right) : DrawLevels(canvas, i, left, right);
        }

        if (Difference) HLine(canvas, Plot.Left, Plot.Right, YOf(0), Theme.BorderStrong);
        if (!hasData) DrawEmptyState(canvas, Plot, ChartStrings.Get(ChartStringKeys.NoData));
        Text.Draw(canvas, Difference ? "dB" : "dBFS", Plot.Left + Dip(6), Text.BaselineForTop(TextStyle.Caption, Plot.Top + Dip(4)),
            TextStyle.Caption, Theme.TextMuted);
        DrawLegend(canvas);
        if (Paused) DrawBadge(canvas, Plot, ChartStrings.Get(ChartStringKeys.Paused), Theme.Attention, pauseGlyph: true);
        if (HoverBand >= 0) DrawTag(canvas, Plot, Hover.X, Hover.Y, Tag);
        DrawFocusFrame(canvas, Plot);
        DrawLabelsSide(canvas, Plot, _levelTicks, Theme.TextMuted, left: true);
        DrawLabelsBottom(canvas, Plot, _bandTicks, Theme.TextMuted);
    }

    private float YOf(double db) => MathF.Round((float)Math.Clamp(Plot.Bottom - Axis.ToUnit(db) * Plot.Height, Plot.Top, Plot.Bottom));

    private bool DrawLevels(SKCanvas canvas, int i, float left, float right)
    {
        var any = false;
        if (!float.IsNaN(First[i]))
        {
            any = true;
            var y = YOf(First[i]);
            FillRect(canvas, left, y, right, Plot.Bottom, WithOpacity(Theme.Accent, Theme.IsDark ? 0.5f : 0.55f));
            if (y < Plot.Bottom) HLine(canvas, left, right, y, Theme.Accent, MathF.Max(1, Dip(1.5f)));
        }

        if (HasSecond && !float.IsNaN(Second[i]))
        {
            any = true;
            var y = YOf(Second[i]);
            if (y < Plot.Bottom)
                FrameRect(canvas, new SKRect(left, y, right, Plot.Bottom), Theme.Violet, MathF.Max(1, MathF.Round(1.25f * Scale)));
        }

        if (ShowPeaks && float.IsFinite(Peaks[i]) && Peaks[i] > Axis.MinDb)
            HLine(canvas, left, right, YOf(Peaks[i]), Mix(Theme.PlotBackground, Theme.TextSecondary, 0.8f));
        return any;
    }

    private bool DrawDifference(SKCanvas canvas, int i, float left, float right)
    {
        var difference = First[i] - Second[i];
        if (!float.IsFinite(difference)) return false;
        float zero = YOf(0), y = YOf(difference);
        // Louder than the comparison = accent above the line, quieter = violet below it: direction and colour agree.
        var color = difference >= 0 ? Theme.Accent : Theme.Violet;
        FillRect(canvas, left, MathF.Min(zero, y), right, MathF.Max(zero, y), WithOpacity(color, 0.6f));
        HLine(canvas, left, right, difference >= 0 ? y : y - Hairline, color);
        return true;
    }

    private void DrawLegend(SKCanvas canvas)
    {
        if (!HasSecond || FirstLabel.Length == 0 || SecondLabel.Length == 0) return;
        var y = Plot.Top + Dip(14);
        var right = Plot.Right - Dip(10);
        if (Difference)
        {
            // "A minus B"
            var width = Text.Measure(FirstLabel, TextStyle.Small) + Text.Measure(" \u2212 ", TextStyle.Small) + Text.Measure(SecondLabel, TextStyle.Small);
            if (width > Plot.Width - Dip(60)) return;
            var baseline = Text.BaselineForCenter(TextStyle.Small, y);
            var pen = right - width;
            pen += Text.Draw(canvas, FirstLabel, pen, baseline, TextStyle.Small, Theme.TextSecondary);
            pen += Text.Draw(canvas, " \u2212 ", pen, baseline, TextStyle.Small, Theme.TextMuted);
            Text.Draw(canvas, SecondLabel, pen, baseline, TextStyle.Small, Theme.TextSecondary);
            return;
        }

        right = LegendItem(canvas, right, y, SecondLabel, Theme.Violet, outlined: true);
        LegendItem(canvas, right, y, FirstLabel, Theme.Accent, outlined: false);
    }

    private float LegendItem(SKCanvas canvas, float right, float y, string label, SKColor color, bool outlined)
    {
        var width = MathF.Min(Text.Measure(label, TextStyle.Small), Dip(160));
        var left = right - width - Dip(16);
        if (left < Plot.Left + Dip(50)) return right;
        var box = new SKRect(left, y - Dip(5), left + Dip(10), y + Dip(5));
        if (outlined) FrameRect(canvas, box, color, MathF.Max(1, MathF.Round(1.25f * Scale)));
        else FillRect(canvas, box.Left, box.Top, box.Right, box.Bottom, color);
        Text.DrawEllipsized(canvas, label, left + Dip(16), Text.BaselineForCenter(TextStyle.Small, y), TextStyle.Small,
            Theme.TextSecondary, width + 1);
        return left - Dip(14);
    }

    /// <summary>The usual rounded name of an exact base-10 band centre: 1258.9 Hz is called 1.25k, 31.62 Hz 31.5.</summary>
    internal static double Nominal(double hz)
    {
        ReadOnlySpan<double> names = [1, 1.25, 1.6, 2, 2.5, 3.15, 4, 5, 6.3, 8, 10];
        var decade = Math.Pow(10, Math.Floor(Math.Log10(hz) + 1e-9));
        var mantissa = hz / decade;
        var best = mantissa;
        foreach (var name in names)
            if (Math.Abs(mantissa / name - 1) < 0.02) best = name;
        return best * decade;
    }
}
