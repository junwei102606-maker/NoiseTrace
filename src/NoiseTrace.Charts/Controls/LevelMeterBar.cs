using Avalonia;
using Avalonia.Input;
using Avalonia.Layout;
using SkiaSharp;

namespace NoiseTrace.Charts;

/// <summary>
/// Thread-safe hand-over of level readings from the analysis thread to one or more <see cref="LevelMeterBar"/>s.
/// A peak or a clipped block stays readable for a tenth of a second, so a meter that repaints less often than
/// readings arrive does not miss it.
/// </summary>
public sealed class LevelStore : ILevelSource
{
    private const double KeepSeconds = 0.1;
    private readonly Lock _gate = new();
    private LevelReading _latest = new(float.NaN, float.NaN, false, double.NaN);
    private double _peakTime = double.NegativeInfinity;
    private double _clipTime = double.NegativeInfinity;
    private long _version;

    /// <inheritdoc/>
    public long Version => Interlocked.Read(ref _version);

    /// <summary>Publishes a reading. Call from one producer thread; never allocates.</summary>
    /// <param name="rmsDb">RMS level in dBFS.</param>
    /// <param name="peakDb">Sample peak in dBFS.</param>
    /// <param name="clipped">Whether samples reached full scale.</param>
    /// <param name="time">Time of the reading in seconds.</param>
    public void Publish(float rmsDb, float peakDb, bool clipped, double time)
    {
        lock (_gate)
        {
            if (clipped) _clipTime = time;
            if (_latest.PeakDb > peakDb && time >= _peakTime && time - _peakTime < KeepSeconds) peakDb = _latest.PeakDb;
            else _peakTime = time;
            clipped = clipped || (time >= _clipTime && time - _clipTime < KeepSeconds);
            _latest = new LevelReading(rmsDb, peakDb, clipped, time);
            _version++;
        }
    }

    /// <summary>Forgets the last reading; meters show their empty state.</summary>
    public void Clear()
    {
        lock (_gate)
        {
            _latest = new LevelReading(float.NaN, float.NaN, false, double.NaN);
            _peakTime = _clipTime = double.NegativeInfinity;
            _version++;
        }
    }

    /// <inheritdoc/>
    public LevelReading Read()
    {
        lock (_gate) return _latest;
    }
}

/// <summary>
/// Level meter in dBFS: RMS as a solid bar, the sample peak as a lighter extension, a held peak line and a clip lamp.
/// Click to reset the held peak and the lamp.
/// </summary>
public sealed class LevelMeterBar : InteractiveChart
{
    /// <summary>Defines the <see cref="Source"/> property.</summary>
    public static readonly StyledProperty<ILevelSource?> SourceProperty =
        AvaloniaProperty.Register<LevelMeterBar, ILevelSource?>(nameof(Source));

    /// <summary>Defines the <see cref="Orientation"/> property.</summary>
    public static readonly StyledProperty<Orientation> OrientationProperty =
        AvaloniaProperty.Register<LevelMeterBar, Orientation>(nameof(Orientation));

    /// <summary>Defines the <see cref="ShowScale"/> property.</summary>
    public static readonly StyledProperty<bool> ShowScaleProperty =
        AvaloniaProperty.Register<LevelMeterBar, bool>(nameof(ShowScale), true);

    /// <summary>Defines the <see cref="FloorDb"/> property.</summary>
    public static readonly StyledProperty<double> FloorDbProperty =
        AvaloniaProperty.Register<LevelMeterBar, double>(nameof(FloorDb), -90.0);

    /// <summary>Defines the <see cref="PeakHoldSeconds"/> property.</summary>
    public static readonly StyledProperty<double> PeakHoldSecondsProperty =
        AvaloniaProperty.Register<LevelMeterBar, double>(nameof(PeakHoldSeconds), 1.5);

    /// <summary>Defines the <see cref="ClipHoldSeconds"/> property.</summary>
    public static readonly StyledProperty<double> ClipHoldSecondsProperty =
        AvaloniaProperty.Register<LevelMeterBar, double>(nameof(ClipHoldSeconds), 3.0);

    private readonly LevelMeterScene _scene = new();
    private double _holdTime = double.NaN;
    private double _clipTime = double.NegativeInfinity;

    static LevelMeterBar()
    {
        AffectsRender<LevelMeterBar>(OrientationProperty, ShowScaleProperty, FloorDbProperty, PeakHoldSecondsProperty,
            ClipHoldSecondsProperty);
        AffectsMeasure<LevelMeterBar>(OrientationProperty, ShowScaleProperty);
        FocusableProperty.OverrideDefaultValue<LevelMeterBar>(false);
    }

    /// <summary>The readings to show, normally a <see cref="LevelStore"/>.</summary>
    public ILevelSource? Source
    {
        get => GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    /// <summary>Horizontal (default) or vertical.</summary>
    public Orientation Orientation
    {
        get => GetValue(OrientationProperty);
        set => SetValue(OrientationProperty, value);
    }

    /// <summary>Shows tick labels beside the bar (default true). Turn it off for the mini meter in a toolbar.</summary>
    public bool ShowScale
    {
        get => GetValue(ShowScaleProperty);
        set => SetValue(ShowScaleProperty, value);
    }

    /// <summary>Level at the empty end of the bar in dBFS (default -90). The full end is always 0 dBFS.</summary>
    public double FloorDb
    {
        get => GetValue(FloorDbProperty);
        set => SetValue(FloorDbProperty, value);
    }

    /// <summary>How long the highest peak stays marked before it falls by 20 dB per second (default 1.5).</summary>
    public double PeakHoldSeconds
    {
        get => GetValue(PeakHoldSecondsProperty);
        set => SetValue(PeakHoldSecondsProperty, value);
    }

    /// <summary>How long the clip lamp stays lit (default 3; infinity = until clicked).</summary>
    public double ClipHoldSeconds
    {
        get => GetValue(ClipHoldSecondsProperty);
        set => SetValue(ClipHoldSecondsProperty, value);
    }

    private protected override ChartScene SceneCore => _scene;

    private protected override bool HasLiveSource => Source is not null;

    private protected override long DataVersion => Source?.Version ?? 0;

    internal LevelMeterScene Scene => _scene;

    /// <summary>Resets the held peak and the clip lamp.</summary>
    public void ResetHold()
    {
        _scene.HoldDb = float.NaN;
        _scene.ClipLamp = false;
        _holdTime = double.NaN;
        _clipTime = double.NegativeInfinity;
        InvalidateVisual();
    }

    /// <inheritdoc/>
    protected override Size MeasureOverride(Size availableSize)
    {
        double thickness = ShowScale ? Orientation == Orientation.Horizontal ? 28 : 40 : 8;
        return Orientation == Orientation.Horizontal ? new Size(0, thickness) : new Size(thickness, 0);
    }

    /// <inheritdoc/>
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != SourceProperty) return;
        ResetHold();
        OnSourceChanged();
    }

    private protected override void OnClick(SKPoint point, KeyModifiers modifiers) => ResetHold();

    private protected override void UpdateScene(bool pullData)
    {
        var scene = _scene;
        scene.Vertical = Orientation == Orientation.Vertical;
        scene.ShowScale = ShowScale;
        scene.Levels = new DbAxis(Math.Min(FloorDb, -6), 0);
        if (!pullData) return;
        var reading = Source?.Read() ?? new LevelReading(float.NaN, float.NaN, false, double.NaN);
        var elapsed = double.IsNaN(_holdTime) ? 0 : Math.Max(0, reading.Time - _holdTime);
        if (float.IsNaN(reading.PeakDb))
        {
            scene.HoldDb = float.NaN;
        }
        else if (!(scene.HoldDb > reading.PeakDb))
        {
            scene.HoldDb = reading.PeakDb;
            _holdTime = reading.Time;
        }
        else if (elapsed > PeakHoldSeconds)
        {
            scene.HoldDb = MathF.Max(reading.PeakDb, scene.HoldDb - 20 * (float)(reading.Time - scene.LastTime));
        }

        if (reading.Clipped) _clipTime = reading.Time;
        scene.ClipLamp = reading.Time - _clipTime < ClipHoldSeconds;
        scene.RmsDb = reading.RmsDb;
        scene.PeakDb = reading.PeakDb;
        scene.LastTime = reading.Time;
    }
}

/// <summary>Drawing half of <see cref="LevelMeterBar"/>.</summary>
internal sealed class LevelMeterScene : ChartScene
{
    private const double HotDb = -6;
    private readonly TickList _ticks = new();

    public DbAxis Levels = new(-90, 0);
    public bool Vertical;
    public bool ShowScale = true;
    public float RmsDb = float.NaN;
    public float PeakDb = float.NaN;
    public float HoldDb = float.NaN;
    public bool ClipLamp;
    public double LastTime;

    /// <summary>The groove in scene pixels, without the clip lamp.</summary>
    public SKRect Groove { get; private set; }

    protected override void OnDraw(SKCanvas canvas)
    {
        var lamp = Dip(10);
        var gap = Dip(3);
        var inset = ShowScale ? Dip(8) : 0;
        var thickness = ShowScale ? Dip(10) : Vertical ? Width : Height;
        Groove = Vertical
            ? new SKRect(0, lamp + gap, thickness, Height - inset)
            : new SKRect(inset, 0, Width - lamp - gap, thickness);
        if (Groove.Width < 2 || Groove.Height < 2) return;
        var lampRect = Vertical ? new SKRect(0, 0, thickness, lamp) : new SKRect(Width - lamp, 0, Width, thickness);

        FillRect(canvas, Groove.Left, Groove.Top, Groove.Right, Groove.Bottom, Theme.PlotBackground);
        if (float.IsFinite(PeakDb))
        {
            Segment(canvas, Levels.MinDb, Math.Min(PeakDb, HotDb), WithOpacity(Theme.Accent, 0.4f));
            Segment(canvas, HotDb, PeakDb, WithOpacity(Theme.Attention, 0.5f));
        }

        if (float.IsFinite(RmsDb))
        {
            Segment(canvas, Levels.MinDb, Math.Min(RmsDb, HotDb), Theme.Accent);
            Segment(canvas, HotDb, RmsDb, Theme.Attention);
        }

        if (float.IsFinite(HoldDb) && HoldDb > Levels.MinDb)
        {
            var at = Position(HoldDb);
            var width = MathF.Max(2, Dip(2));
            var color = HoldDb > HotDb ? Theme.Attention : Theme.TextPrimary;
            if (Vertical) FillRect(canvas, Groove.Left, at, Groove.Right, at + width, color);
            else FillRect(canvas, at - width, Groove.Top, at, Groove.Bottom, color);
        }

        FrameRect(canvas, Groove, Theme.Border);
        FillRect(canvas, lampRect.Left, lampRect.Top, lampRect.Right, lampRect.Bottom, ClipLamp ? Theme.Critical : Theme.PlotBackground);
        FrameRect(canvas, lampRect, ClipLamp ? Theme.Critical : Theme.Border);
        if (!ShowScale) return;

        Levels.GetTicks(_ticks, (Vertical ? Groove.Height : Groove.Width) / Scale, Vertical ? 26 : 44);
        if (Vertical) DrawLabelsSide(canvas, Groove, _ticks, Theme.TextMuted, left: false);
        else DrawLabelsBottom(canvas, Groove, _ticks, Theme.TextMuted);
    }

    private float Position(double db)
    {
        var unit = (float)Math.Clamp(Levels.ToUnit(db), 0, 1);
        return MathF.Round(Vertical ? Groove.Bottom - unit * Groove.Height : Groove.Left + unit * Groove.Width);
    }

    private void Segment(SKCanvas canvas, double from, double to, SKColor color)
    {
        if (to <= from) return;
        if (Vertical) FillRect(canvas, Groove.Left, Position(to), Groove.Right, Position(from), color);
        else FillRect(canvas, Position(from), Groove.Top, Position(to), Groove.Bottom, color);
    }
}
