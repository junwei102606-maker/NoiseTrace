using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Logging;
using Avalonia.Media;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using Avalonia.Threading;
using SkiaSharp;

namespace NoiseTrace.Charts;

/// <summary>
/// Base class of all NoiseTrace charts.
/// <para><b>Data flow (pull model).</b> A chart never receives pushed data. It has one or more source properties
/// (small interfaces with a <c>Version</c> counter, or plain arrays). The shared <see cref="ChartClock"/> asks each
/// visible live chart once per tick whether its source version changed and, only then, invalidates it. During the
/// following render pass the chart copies what it needs from the source (on the UI thread; sources must answer
/// quickly and without blocking) and draws.</para>
/// <para><b>Threading.</b> Properties, events and all source calls happen on the UI thread. Drawing happens on
/// Avalonia's render thread through a Skia custom draw operation. The two halves share one scene object guarded by
/// a per-control lock: the UI thread updates it while recording the frame, the render thread only reads it.
/// Producers may publish into the supplied source classes from any thread.</para>
/// <para><b>Pixels.</b> Charts lay out and draw in device pixels, so rules are exactly one device pixel wide and
/// text sits on the pixel grid at any display scaling.</para>
/// </summary>
public abstract class ChartControl : Control
{
    /// <summary>Defines the <see cref="IsPaused"/> property.</summary>
    public static readonly StyledProperty<bool> IsPausedProperty =
        AvaloniaProperty.Register<ChartControl, bool>(nameof(IsPaused));

    /// <summary>Defines the <see cref="ChartTheme"/> property.</summary>
    public static readonly StyledProperty<ChartTheme?> ChartThemeProperty =
        AvaloniaProperty.Register<ChartControl, ChartTheme?>(nameof(ChartTheme));

    /// <summary>Defines the <see cref="PlotMarginLeft"/> property.</summary>
    public static readonly StyledProperty<double> PlotMarginLeftProperty =
        AvaloniaProperty.Register<ChartControl, double>(nameof(PlotMarginLeft), double.NaN);

    /// <summary>Defines the <see cref="PlotMarginRight"/> property.</summary>
    public static readonly StyledProperty<double> PlotMarginRightProperty =
        AvaloniaProperty.Register<ChartControl, double>(nameof(PlotMarginRight), double.NaN);

    private readonly Lock _gate = new();
    private DrawOperation? _drawOperation;
    private ChartTheme? _resolvedTheme;
    private TopLevel? _root;
    private bool _attached;
    private long _renderedVersion = long.MinValue;
    private float _scale = 1f;
    private string? _lastRenderError;
    private Rect? _viewport;

    static ChartControl()
    {
        ClipToBoundsProperty.OverrideDefaultValue<ChartControl>(true);
        AffectsRender<ChartControl>(IsPausedProperty, ChartThemeProperty, PlotMarginLeftProperty, PlotMarginRightProperty);
    }

    private protected ChartControl()
    {
        ActualThemeVariantChanged += (_, _) => InvalidateTheme();
        ResourcesChanged += (_, _) => InvalidateTheme();
        EffectiveViewportChanged += OnViewportChanged;
    }

    /// <summary>
    /// Freezes a live chart: it stops taking new data from its source and shows a "Paused" badge. Zooming, panning
    /// and hover read-outs keep working on the frozen picture. Charts of recorded data ignore it.
    /// </summary>
    public bool IsPaused
    {
        get => GetValue(IsPausedProperty);
        set => SetValue(IsPausedProperty, value);
    }

    /// <summary>
    /// Explicit colours. When <see langword="null"/> (default) the chart reads the <c>Nt*</c> theme resources visible
    /// to it and follows theme changes, falling back to the built-in dark/light themes.
    /// </summary>
    public ChartTheme? ChartTheme
    {
        get => GetValue(ChartThemeProperty);
        set => SetValue(ChartThemeProperty, value);
    }

    /// <summary>
    /// Width of the gutter left of the plot in DIPs (axis labels). NaN (default) = the chart's own default, which is the
    /// same for all time-based charts; set equal values on stacked charts to line their plots up exactly.
    /// </summary>
    public double PlotMarginLeft
    {
        get => GetValue(PlotMarginLeftProperty);
        set => SetValue(PlotMarginLeftProperty, value);
    }

    /// <summary>Width of the gutter right of the plot in DIPs. NaN (default) = the chart's own default.</summary>
    public double PlotMarginRight
    {
        get => GetValue(PlotMarginRightProperty);
        set => SetValue(PlotMarginRightProperty, value);
    }

    /// <summary>Message of the last exception thrown while drawing, or <see langword="null"/>. Drawing errors never crash the render thread.</summary>
    public string? LastRenderError => Volatile.Read(ref _lastRenderError);

    /// <summary>Number of times this chart recorded a frame since it was created. For diagnostics and tests.</summary>
    public long FramesRecorded { get; private set; }

    internal object? ClockLoop { get; set; }

    /// <summary>True while the chart needs ticks from the <see cref="ChartClock"/>.</summary>
    internal bool WantsFrames => _attached && IsEffectivelyVisible && IsInViewport && HasLiveSource && !IsPaused;

    /// <summary>False while the chart is scrolled out of view.</summary>
    private bool IsInViewport => _viewport is not { } viewport || viewport.Intersects(new Rect(Bounds.Size));

    private protected Lock Gate => _gate;

    /// <summary>Device pixels per DIP used by the last recorded frame.</summary>
    private protected float DeviceScale => _scale;

    /// <summary>The scene this control fills and draws.</summary>
    private protected abstract ChartScene SceneCore { get; }

    /// <summary>Whether a live source is assigned (a source that can change without a property change).</summary>
    private protected abstract bool HasLiveSource { get; }

    /// <summary>Combined version of all live sources; compared on every clock tick.</summary>
    private protected abstract long DataVersion { get; }

    /// <summary>
    /// Brings the scene up to date. Called on the UI thread with the gate held, after the scene's size, scale and
    /// theme were set. <paramref name="pullData"/> is false while paused.
    /// </summary>
    private protected abstract void UpdateScene(bool pullData);

    /// <summary>
    /// Draws the chart on any Skia canvas at the given size in device pixels (PNG export, tests, benchmarks). The
    /// chart does not need to be attached to a window. Must be called on the thread that owns the control.
    /// </summary>
    /// <param name="canvas">Target canvas; the chart draws into (0, 0)-(<paramref name="widthPixels"/>, <paramref name="heightPixels"/>).</param>
    /// <param name="widthPixels">Width in device pixels.</param>
    /// <param name="heightPixels">Height in device pixels.</param>
    /// <param name="scale">Device pixels per DIP (1 = 96 dpi); text and strokes scale with it.</param>
    /// <param name="theme">Colours; defaults to <see cref="ChartTheme"/> or the theme resolved from resources.</param>
    public void RenderTo(SKCanvas canvas, int widthPixels, int heightPixels, float scale = 1f, ChartTheme? theme = null)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        if (widthPixels <= 0 || heightPixels <= 0) return;
        var resolved = theme ?? ResolveTheme();
        ChartTypography.EnsureFromAvalonia(TextElement.GetFontFamily(this));
        lock (_gate)
        {
            var scene = SceneCore;
            scene.Theme = resolved;
            scene.Focused = false;
            ApplyMargins(scene);
            scene.Resize(widthPixels, heightPixels, scale);
            _renderedVersion = DataVersion;
            UpdateScene(!IsPaused);
            var count = canvas.Save();
            try
            {
                canvas.ClipRect(new SKRect(0, 0, widthPixels, heightPixels));
                scene.OnGpu = false;
                scene.Draw(canvas);
            }
            finally
            {
                canvas.RestoreToCount(count);
            }
        }
    }

    /// <inheritdoc/>
    public sealed override void Render(DrawingContext context)
    {
        var size = Bounds.Size;
        if (size.Width <= 0 || size.Height <= 0) return;
        var scale = (float)(TopLevel.GetTopLevel(this)?.RenderScaling ?? 1.0);
        if (!(scale > 0) || !float.IsFinite(scale)) scale = 1f;
        _scale = scale;
        var theme = ResolveTheme();
        lock (_gate)
        {
            var scene = SceneCore;
            scene.Theme = theme;
            scene.Focused = IsFocused && IsKeyboardFocusWithin && FocusVisible;
            ApplyMargins(scene);
            scene.Resize((int)Math.Round(size.Width * scale), (int)Math.Round(size.Height * scale), scale);
            _renderedVersion = DataVersion;
            try
            {
                UpdateScene(!IsPaused);
            }
            catch (Exception ex)
            {
                ReportError(ex);
            }
        }

        FramesRecorded++;
        var bounds = new Rect(size);
        if (_drawOperation is null || _drawOperation.Bounds != bounds) _drawOperation = new DrawOperation(this, bounds);
        context.Custom(_drawOperation);
    }

    /// <summary>Called by the clock: invalidates the chart when its data changed since the last recorded frame.</summary>
    internal bool OnClockTick()
    {
        if (DataVersion == _renderedVersion) return false;
        InvalidateVisual();
        return true;
    }

    /// <summary>Whether a focus frame should be drawn (keyboard users only).</summary>
    private protected bool FocusVisible { get; set; }

    /// <summary>Tells the clock that liveness may have changed (source assigned, pause toggled, visibility).</summary>
    private protected void WakeClock()
    {
        if (_attached) ChartClock.Shared.Wake(this);
    }

    /// <summary>Converts a position in DIPs (pointer events) to device pixels of the scene.</summary>
    private protected SKPoint ToScene(Point point) => new((float)(point.X * _scale), (float)(point.Y * _scale));

    /// <inheritdoc/>
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _attached = true;
        _viewport = null;
        _resolvedTheme = null;
        ChartTypography.EnsureFromAvalonia(TextElement.GetFontFamily(this));
        ChartStrings.Changed += OnStringsChanged;
        _root = TopLevel.GetTopLevel(this);
        if (_root is not null) _root.ScalingChanged += OnScalingChanged;
        ChartClock.Shared.Register(this);
    }

    /// <inheritdoc/>
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _attached = false;
        ChartClock.Shared.Unregister(this);
        ChartStrings.Changed -= OnStringsChanged;
        if (_root is not null) _root.ScalingChanged -= OnScalingChanged;
        _root = null;
        _resolvedTheme = null;
        lock (_gate) SceneCore.ReleaseResources();
        base.OnDetachedFromVisualTree(e);
    }

    /// <inheritdoc/>
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsPausedProperty)
        {
            // Force a frame when resuming so data that arrived meanwhile is shown at once.
            _renderedVersion = long.MinValue;
            WakeClock();
        }
        else if (change.Property == ChartThemeProperty)
        {
            _resolvedTheme = null;
        }
        else if (change.Property == IsFocusedProperty)
        {
            InvalidateVisual();
        }
    }

    /// <summary>Called by derived classes when a live source property changed.</summary>
    private protected void OnSourceChanged()
    {
        _renderedVersion = long.MinValue;
        InvalidateVisual();
        WakeClock();
    }

    private void ApplyMargins(ChartScene scene)
    {
        scene.MarginLeftDip = (float)PlotMarginLeft;
        scene.MarginRightDip = (float)PlotMarginRight;
    }

    private ChartTheme ResolveTheme()
    {
        if (ChartTheme is { } explicitTheme) return explicitTheme;
        return _resolvedTheme ??= NoiseTrace.Charts.ChartTheme.FromResources(this, ActualThemeVariant);
    }

    private void InvalidateTheme()
    {
        if (_resolvedTheme is null && !_attached) return;
        _resolvedTheme = null;
        InvalidateVisual();
    }

    private void OnViewportChanged(object? sender, EffectiveViewportChangedEventArgs e)
    {
        _viewport = e.EffectiveViewport;
        WakeClock();
    }

    private void OnScalingChanged(object? sender, EventArgs e) => InvalidateVisual();

    private void OnStringsChanged()
    {
        if (Dispatcher.UIThread.CheckAccess()) InvalidateVisual();
        else Dispatcher.UIThread.Post(InvalidateVisual);
    }

    private void ReportError(Exception exception)
    {
        var message = exception.GetType().Name + ": " + exception.Message;
        if (Volatile.Read(ref _lastRenderError) == message) return;
        Volatile.Write(ref _lastRenderError, message);
        Logger.TryGet(LogEventLevel.Error, "NoiseTrace.Charts")?.Log(this, "Chart rendering failed: {Error}", exception);
    }

    /// <summary>Render thread: draws the scene in device pixels on the leased Skia canvas.</summary>
    private void DrawScene(SKCanvas canvas, bool onGpu)
    {
        lock (_gate)
        {
            var scene = SceneCore;
            if (scene.Width <= 0 || scene.Height <= 0) return;
            var count = canvas.Save();
            try
            {
                var matrix = canvas.TotalMatrix;
                var scale = scene.Scale;
                var aligned = matrix.SkewX == 0 && matrix.SkewY == 0 && matrix.Persp0 == 0 && matrix.Persp1 == 0 &&
                              MathF.Abs(matrix.ScaleX - scale) < 0.002f * scale &&
                              MathF.Abs(matrix.ScaleY - scale) < 0.002f * scale;
                if (aligned)
                {
                    // The usual case: replace "DIPs times scale" by an integer translation and draw in device
                    // pixels, so every rule and glyph lands on the pixel grid.
                    canvas.SetMatrix(SKMatrix.CreateTranslation(MathF.Round(matrix.TransX), MathF.Round(matrix.TransY)));
                }
                else
                {
                    // Inside a render transform or a view box: keep the transform, map scene pixels back to DIPs.
                    canvas.Scale(1f / scale);
                }

                canvas.ClipRect(new SKRect(0, 0, scene.Width, scene.Height));
                scene.OnGpu = onGpu;
                scene.Draw(canvas);
            }
            catch (Exception ex)
            {
                ReportError(ex);
            }
            finally
            {
                canvas.RestoreToCount(count);
            }
        }
    }

    /// <summary>
    /// The custom draw operation handed to Avalonia. One instance is reused for as long as the bounds stay the same,
    /// so recording a frame allocates nothing in this library.
    /// </summary>
    private sealed class DrawOperation(ChartControl owner, Rect bounds) : ICustomDrawOperation
    {
        public Rect Bounds { get; } = bounds;

        public bool HitTest(Point p) => Bounds.Contains(p);

        public bool Equals(ICustomDrawOperation? other) => false;

        public void Dispose()
        {
            // Nothing to release: native objects belong to the scene and are freed when the control is detached.
        }

        public void Render(ImmediateDrawingContext context)
        {
            var feature = context.TryGetFeature<ISkiaSharpApiLeaseFeature>();
            if (feature is null) return; // not a Skia backend; charts require Avalonia.Skia
            using var lease = feature.Lease();
            owner.DrawScene(lease.SkCanvas, lease.GrContext is not null);
        }
    }
}
