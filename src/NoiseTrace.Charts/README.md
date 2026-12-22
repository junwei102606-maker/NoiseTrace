# NoiseTrace.Charts

Custom-drawn real-time chart controls for Avalonia 12 (Skia). Namespace `NoiseTrace.Charts`, no view models, no app
dependencies; only `NoiseTrace.Core`.

> **Changes since the first version of this file.** Nothing described there changed. Added: `SpectrogramView`, `TimelineView`,
> `BandBarsView`, `LevelMeterBar`, `Sparkline`, `ScatterView`, `HeatMapView` (with `LayoutClicked`), the stores `LevelStore` and
> `BandLevelStore`, and `ITimeSeriesSource.IsLive` (default true, so existing implementations keep working).

## Live pages in five minutes

```csharp
// Once at start-up, with the application's localizer:
ChartStrings.Register(jsonLocalizer);   // adds the charts' own few words (en, zh-CN)
ChartStrings.Use(jsonLocalizer);        // charts follow its language
ChartClock.Shared.LowResourceMode = settings.PerformanceMode == PerformanceMode.LowResource; // 15 instead of 60 fps

// Data stores: thread-safe, one producer thread each, no allocation per call in steady state.
var spectra = new SpectrumStore(historyColumns: 256);
var samples = new SampleRingBuffer(sampleRate, capacitySamples: sampleRate * 12);
var rms = new TimeSeriesBuffer(maxPoints: 50_000);
var level = new LevelStore();
var bands = new BandLevelStore();

// Analysis thread:
spectra.Publish(spectrumFrame);                     // Core SpectrumFrame, or (ReadOnlySpan<float> dB, binHz, time)
samples.Write(audioBlockMono);
rms.Append(time, rmsDb);
level.Publish(rmsDb, peakDb, clipped, time);
bands.Publish(bandLevelsDb, time);

// When capture stops or the device changes (producer stopped):
spectra.Clear();  samples.Reset(newSampleRate);  rms.Clear();  level.Clear();  bands.Clear();
```

```xml
<!-- xmlns:c="using:NoiseTrace.Charts"; sources are plain view-model properties -->
<c:SpectrumView Source="{Binding Spectra}" ShowPeakHold="{Binding PeakHold}" IsPaused="{Binding IsPaused}"
                ViewMinHz="{Binding ViewMinHz}" ViewMaxHz="{Binding ViewMaxHz}" />
<c:WaterfallView Source="{Binding Spectra}" WindowSeconds="30" ColorMap="Magma" Markers="{Binding Markers}"
                 ViewMinHz="{Binding ViewMinHz}" ViewMaxHz="{Binding ViewMaxHz}" />
<c:TimelineView Tracks="{Binding Tracks}" FollowLive="True" WindowSeconds="120" TimeLabels="RelativeToEnd" />
```

## Common to all charts (`ChartControl`)

| Member | Meaning |
|---|---|
| `IsPaused` | Freezes the picture (badge "Paused"); zoom and hover keep working. Data that arrives meanwhile is caught up from the store on resume, as far as the store still holds it; the rest stays empty |
| `ChartTheme` | Explicit colours. Default null = `Nt*` resources (`NtAccentBrush` or `NtAccentColor` ...), then built-in dark/light. Follows theme switches |
| `PlotMarginLeft`, `PlotMarginRight` | Axis gutters in DIPs, NaN = default. Left is 44 (scatter 52). Right is 12, or 56 with a colour scale: set `PlotMarginRight="56"` on charts stacked with a waterfall or spectrogram to line up time |
| `RenderTo(SKCanvas, w, h, scale, theme)` | Draws the chart off-screen (PNG or PDF export); needs no window |
| `LastRenderError` | Last drawing exception, else null. Drawing errors never reach the app |

Gestures: wheel = zoom around the pointer, drag = pan (select on recorded charts, Shift+drag swaps), double click or Home =
reset, arrows = pan, +/- = zoom, hover = read-out. `IsHitTestVisible="False"` gives a chart without interaction.
Lists and arrays are read as they are: assign a new one to change markers, tracks, points or levels.

## Controls

**`SpectrumView`** - `Source` (`ISpectrumSource`), `FrequencyScale`, `MinFrequency`/`MaxFrequency` (20 / 20000),
`ViewMinHz`/`ViewMaxHz` (two-way, NaN = full range), `FloorDb`/`CeilingDb` (-120 / -10), `ShowPeakHold`, `PeakHoldSeconds` (5,
then falls 20 dB/s), `ShowAverage`, `AverageSeconds` (4), `PeakLabelCount` (5, 0 = off), `Reference`
(`SpectrumTrace(float[] dB, double binHz, string? label)`, violet), `BandLowHz`/`BandHighHz` (two-way, NaN = no band, edges
draggable), event `BandChanged`, `ResetTraces()`, `CaptureReference(label)` / `CaptureAverage(label)`.

**`WaterfallView`** - `Source` (`ISpectrumHistorySource`, normally the same `SpectrumStore`), `WindowSeconds` (30), the frequency
and level properties of the spectrum, `ColorMap` (`Enum.Parse<ColormapKind>(settings.Colormap, ignoreCase: true)`),
`ShowColorScale`, `Markers`, `ClearHistory()`. Colours, level range and zoom can change without losing history.

**`WaveformView`** - `Source` (`ISampleSource`), `WindowSeconds` (5), `AmplitudeRange` (NaN = automatic; 1 = full scale), `ShowRms`.
Full-scale samples are marked red with a "Clipping" badge.

**`LevelHistoryView`** - `Rms`, `Peak` (dBFS, peak optional), `WindowSeconds` (60), `FloorDb`/`CeilingDb` (NaN = automatic), `Markers`.

**`TimelineView`** - `Tracks`: `new TimelineTrack("GPU power", "W", [new TimelineSeries("", source) { Decimals = 0 }])`, with optional
`Minimum`/`Maximum`/`Weight` per track and `ColorIndex`/`Fill` per series. `Markers`, `Segments` (`ChartSegment(start, end, label,
group)`), `FollowLive` (two-way; turns off when the user pans or selects), `WindowSeconds` (120), `TrackHeight` (NaN = share the
height; a value makes it fit a ScrollViewer). Shared with the spectrogram: `ViewStart`/`ViewEnd`, `Selection` (`TimeRange?`),
`CursorTime` (all two-way), `FullRange`, `PlaybackPosition`, `DragMode` (Select, Pan), `TimeLabels` (Elapsed, RelativeToEnd, Clock with
`ClockOriginSeconds`), events `SelectionChanged` (`Range`, `IsFinal`) and `TimeClicked` (`Time`, `Marker`). Recorded data:
`new ArrayTimeSeries(times, values)`.

**`SpectrogramView`** - `Spectrogram` (Core `SpectrogramSeries`), `ToneTracks`, `HighlightedTrackIds` (e.g. `Finding.ToneTrackIds`),
`Markers`, plus the shared properties above and the frequency, level and colour properties of the waterfall. Ctrl+wheel zooms
frequency. Bind the two-way properties of a timeline and a spectrogram to the same values to keep them in step.

**`BandBarsView`** - `Bands` (`AnalysisConfig.Bands`), live `Source` or fixed `Levels`, `CompareLevels`, `Label`/`CompareLabel`, `Mode`
(Levels, Difference = first minus second), `ShowPeaks`, `FloorDb`/`CeilingDb` (-110 / -10), `DifferenceRangeDb` (NaN = automatic).

**`LevelMeterBar`** - `Source`, `Orientation`, `ShowScale` (false = 8 DIP mini meter), `FloorDb` (-90), `PeakHoldSeconds`,
`ClipHoldSeconds`, `ResetHold()` (also by click). **`Sparkline`** - `Source`, `WindowSeconds` (60), `MinimumSpan`, `ColorIndex`.

**`ScatterView`** - `X`, `Y`, `XTitle`, `YTitle`, `ShowTrend`, `Trend` (null = least squares). Hide the trend when the analysis found no
relationship.

**`HeatMapView`** - `DeviceLayout` (`HeatMapLayout(width, height, outlineSvgPath, detailsSvgPath)`), `Points` (`HeatMapPoint(id, label, x, y,
value)`, x/y 0..1 from the top left, NaN = not measured), `SelectedId` (two-way), `ShowField`, `FieldOpacity`, `Minimum`/`Maximum`, `Unit`,
`Caption` (null = built-in "estimate from N points" note). Events `PointClicked` (`Point`) and `LayoutClicked` (`X`, `Y` in the same
0..1 coordinates; only inside the outline and away from points).

## Threading and cost

- Controls, properties and events: UI thread. Stores: one producer thread each, any thread. Drawing: Avalonia's render thread,
  from a scene guarded by a per-chart lock.
- Charts pull. `ChartClock` asks each visible chart once per tick whether its source `Version` changed and repaints only then. It
  stops while the window is minimised or no live chart is in view (hidden, paused or scrolled away).
- Custom sources are called on the UI thread and must answer quickly without blocking.
- A frame allocates no managed memory in steady state. A waterfall fills up to 2048 history columns of 2 bytes per bin first
  (about 8 MB at FFT 4096, 34 MB at 16384).

## Honesty rules and limits

NaN and missing time are gaps, never interpolated or drawn as zero. Levels are dBFS. The heat-map field is an estimate and says so.
Charts do not know whether data is simulated: the app shows that marking next to them. They need a Skia backend, and they expose
no data to screen readers: set `AutomationProperties.Name`.

`tools/NoiseTrace.ChartGallery` shows every control with synthetic data (`--render <dir>`, `--bench`, `--run <seconds>`).
