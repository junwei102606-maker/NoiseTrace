# NoiseTrace research: UI stack, rendering, app infrastructure and Windows packaging

Research date: 2026-12-20. Scope: Avalonia, custom real-time drawing, charting, MVVM/infra packages, localisation, fonts, icons, PDF, publishing, installer, headless UI tests, visual design guidance.

Evidence legend: `[verified: <url>]` = read on a primary source during this research. `[from memory - unverified]` = engineering knowledge not re-checked; treat as a hypothesis. `[inferred]` = conclusion drawn from verified facts, not itself stated by a source. Nothing was installed or measured; every size, timing and GPU-load number is an estimate until measured on a real device (section 13).

## 0. Conclusions and recommended stack

1. Stay on **Avalonia 12.2.2** (latest stable, 2026-12-15, MIT, ships net8.0 + net10.0 builds). The 11.3.x line is still patched (11.3.24, 2026-12-16) and is the fallback only if a must-have library is 11-only. [verified: https://www.nuget.org/packages/Avalonia]
2. Build the three core plots (spectrum, waveform, spectrogram) as **custom controls** drawing through `ICustomDrawOperation` + `ISkiaSharpApiLeaseFeature`. No charting library in v1.
3. **Pin SkiaSharp to 3.119.4**. SkiaSharp 4.x (4.159.0) is out and is a breaking upgrade; Avalonia.Skia 12.2.2 only declares `SkiaSharp >= 3.119.4`, so NuGet can float up if any other package asks for 4.x.
4. PDF: **SkiaSharp `SKDocument.CreatePdf`** (already in the graph, MIT, offline). QuestPDF is not an open-source licence; PDFsharp/MigraDoc became AGPL-or-commercial in 6.5.0.
5. Publish **self-contained win-x64, ReadyToRun, untrimmed, no Native AOT**; ship the folder inside an **Inno Setup 7.1.1** per-user installer. Single-file only as an optional portable artefact.
6. The repository's existing choices (`Directory.Packages.props`: Avalonia 12.2.2, SkiaSharp 3.119.4, CommunityToolkit.Mvvm 8.4.2, Microsoft.Extensions.* 10.0.16, xunit.v3 3.2.2; JSON string tables + `JsonLocalizer`) are all consistent with what the primary sources show today. Two changes are suggested: set `CentralPackageTransitivePinningEnabled=true`, and add the packages marked "add" below.

| Package / tool | Version | Licence | Status | Evidence |
|---|---|---|---|---|
| .NET SDK / runtime | 10.0.405 / 10.0.16 | MIT | in repo (global.json rolls forward) | [verified: https://dotnet.microsoft.com/en-us/download/dotnet/10.0] |
| Avalonia, Avalonia.Desktop, Avalonia.Themes.Fluent, Avalonia.Skia, Avalonia.Fonts.Inter | 12.2.2 | MIT | in repo | [verified: https://www.nuget.org/packages/Avalonia] |
| Avalonia.HarfBuzz | 12.2.2 | MIT | transitive via Avalonia.Desktop and Avalonia.Headless | [verified: https://www.nuget.org/packages/Avalonia.Desktop] |
| Avalonia.Headless, Avalonia.Headless.XUnit | 12.2.2 | MIT | in repo | [verified: https://www.nuget.org/packages/Avalonia.Headless.XUnit] |
| SkiaSharp | 3.119.4 (not 4.x) | MIT | in repo | [verified: https://www.nuget.org/packages/Avalonia.Skia] |
| CommunityToolkit.Mvvm | 8.4.2 | MIT | in repo | [verified: https://www.nuget.org/packages/CommunityToolkit.Mvvm] |
| Microsoft.Extensions.DependencyInjection / Logging | 10.0.16 | MIT | in repo | [verified: https://www.nuget.org/packages/Microsoft.Extensions.Hosting] |
| Microsoft.Data.Sqlite | 10.0.16 | MIT | in repo | [verified: https://www.nuget.org/packages/Microsoft.Data.Sqlite/10.0.16] |
| SQLitePCLRaw.bundle_e_sqlite3 | >= 2.1.14 (transitive) | Apache-2.0 | transitive | [verified: https://www.nuget.org/packages/SQLitePCLRaw.bundle_e_sqlite3] |
| Serilog | 4.4.2 | Apache-2.0 | add | [verified: https://www.nuget.org/packages/Serilog] |
| Serilog.Sinks.File | 8.0.0 | Apache-2.0 | add | [verified: https://www.nuget.org/packages/Serilog.Sinks.File] |
| Serilog.Extensions.Logging | 10.0.0 | Apache-2.0 [from memory - unverified] | add | version exists: [verified: https://api.nuget.org/v3-flatcontainer/serilog.extensions.logging/index.json] |
| System.Text.Json source generation | in-box (.NET 10) | MIT | no package | [from memory - unverified] |
| xunit.v3 | 3.2.2 (not 4.x) | Apache-2.0 [from memory - unverified] | in repo | [verified: https://www.nuget.org/packages/Avalonia.Headless.XUnit] |
| LibreHardwareMonitorLib | 0.9.6 | MPL-2.0 | in repo | [verified: https://www.nuget.org/packages/LibreHardwareMonitorLib] |
| Fluent UI System Icons (path data copied in) | 1.1.348 | MIT | add as resource dictionary, no package | [verified: https://github.com/microsoft/fluentui-system-icons] |
| Inno Setup | 7.1.1 (2026-10-28) | Inno Setup licence (free, incl. commercial) | build tool | [verified: https://jrsoftware.org/isdl.php] |

## 1. Avalonia

**Version and platform.** 12.0 shipped 2026-04-07, targets .NET 10 and SkiaSharp 3.0; 12.1.0 on 2026-07-09; 12.2.0 on 2026-11-23; 12.2.2 on 2026-12-15. [verified: https://avaloniaui.net/blog/avalonia-12] [verified: https://www.nuget.org/packages/Avalonia] Only .NET 8+ is supported and .NET 10 is the recommended target. [verified: https://docs.avaloniaui.net/docs/avalonia12-breaking-changes] The core framework is MIT; DevTools, Parcel, TreeDataGrid, charts and similar are paid (Plus EUR 299, Pro EUR 899 per seat per year). [verified: https://avaloniaui.net/pricing]

**Breaking changes versus v11** that matter when following older tutorials or samples [verified: https://docs.avaloniaui.net/docs/avalonia12-breaking-changes]:
- Compiled bindings are the default (`AvaloniaUseCompiledBindingsByDefault=true`); every view and `DataTemplate` needs `x:DataType`. `IBinding` is replaced by `BindingBase`; binding plugins are removed.
- `Avalonia.Diagnostics` is gone; the replacement is `AvaloniaUI.DiagnosticsSupport` with `AttachDeveloperTools()`. `Avalonia.Direct2D1` is removed (Skia only).
- Text shaping is a separate package: `Avalonia.HarfBuzz` + `UseHarfBuzz()`. An explicitly configured Skia setup without it throws `InvalidOperationException` ("No text shaping system configured"). Relevant for headless tests.
- Never cast the visual root to `TopLevel`; use `TopLevel.GetTopLevel(visual)`. `Window.SystemDecorations` becomes `WindowDecorations`; `TitleBar`/`CaptionButtons` are replaced by `WindowDrawnDecorations`; `ExtendClientAreaToDecorationsHint` is fixed on Windows (remove old margin hacks).
- Clipboard and drag-drop use `DataTransfer`; `TextBox.Watermark` becomes `PlaceholderText`; file dialogs only via `IStorageProvider`; headless test support moved to xUnit v3 / NUnit 4.
- `Dispatcher.InvokeAsync` now captures the execution context; `Animation.PlaybackBehavior=Always` is needed to keep animating hidden controls (default pauses them).

**Developer tools.** `Avalonia.Diagnostics` has no 12.x release. [verified: https://www.nuget.org/packages/Avalonia.Diagnostics] `AvaloniaUI.DiagnosticsSupport` 2.2.3 is only a bridge package: it needs no licence by itself and may be referenced in public projects, but opening the separate Developer Tools application requires a licence and an Avalonia portal account. [verified: https://docs.avaloniaui.net/tools/faq] Its NuGet page states no licence expression. [verified: https://www.nuget.org/packages/AvaloniaUI.DiagnosticsSupport] Recommendation: do not reference it by default; allow an opt-in MSBuild property for contributors who have it, Debug only, and build our own diagnostics overlay (frame time, dropped frames, queue depth).

**Theme.** Options: `Avalonia.Themes.Fluent` 12.2.2 (mature), `Avalonia.Themes.Fluent2` 12.2.x (new in 12.2, opt-in, used by new templates, `<Fluent2Theme />`), `Avalonia.Themes.Simple` 12.2.2. [verified: https://avaloniaui.net/blog/release-12-2] [verified: https://www.nuget.org/packages/Avalonia.Themes.Simple] Recommendation: Fluent as the base for v1 plus our own design tokens and `ControlTheme` overrides in one resource dictionary; evaluate Fluent2 after it has a few patch releases (the switch is one line). A fully custom theme means restyling every control we use and is not worth it; Simple is lighter but looks unfinished [from memory - unverified].

**Light/dark.** Set `RequestedThemeVariant` on `Application`, a `Window` or a `ThemeVariantScope` (`Light`, `Dark`, `Default` = follow system). Variant-specific resources go in `ResourceDictionary.ThemeDictionaries` and are only found through `DynamicResource`; `StaticResource` throws at runtime. [verified: https://docs.avaloniaui.net/docs/guides/styles-and-resources/how-to-use-theme-variants] Custom-drawn controls hold Skia paints that do not update by themselves: subscribe to `ActualThemeVariantChanged`, rebuild paints and colour LUTs, call `InvalidateVisual()` [from memory - unverified].

**Tables.** `Avalonia.Controls.DataGrid` (12.1.2, MIT) is deprecated and receives bug fixes only; the maintainers point to `TableView` (new in 12.1, read-only, XAML columns, row and cell recycling) or TreeDataGrid. [verified: https://www.nuget.org/packages/Avalonia.Controls.DataGrid] [verified: https://avaloniaui.net/blog/release-12-1] TreeDataGrid requires a paid licence. [verified: https://avaloniaui.net/pricing] Recommendation: `TableView` or `ListBox` with grid item templates for session lists and sensor tables; no DataGrid, no TreeDataGrid.

**Windows specifics** [verified: https://docs.avaloniaui.net/docs/platform-specific-guides/windows] [verified: https://docs.avaloniaui.net/troubleshooting/platform-specific-issues/windows]:
- Rendering default is `AngleEgl` (ANGLE over Direct3D 11), then `Software`. Composition default is `WinUIComposition` (Windows 10 17134+, supports high refresh rate), then `DirectComposition`, then `RedirectionSurface`. Always keep `Software` and `RedirectionSurface` in the lists for RDP and VMs.
- DPI default is `PerMonitorDpiAware`. Do not override DPI awareness in the app manifest.
- Windows 10 keeps a light title bar with a dark theme (no official API). Either use an extended client area with our own title bar or P/Invoke `DwmSetWindowAttribute` attribute 20 (works from build 18985, undocumented).
- Windows can suppress transparency under battery saver or remote sessions: do not depend on Mica or acrylic; always set an opaque background.
- Resize flicker is a Win32 limitation; set `Background` on the `Window`.
- 12.1 lowered GPU usage on integrated graphics when transparency is not needed, and made non-default composition modes follow the monitor refresh rate; 12.2 added opt-in `UseCompositionSwapChain` for lower latency. [verified: https://avaloniaui.net/blog/release-12-1] [verified: https://avaloniaui.net/blog/release-12-2]
- `GraphicsAdapterSelectionCallback` lets the app choose the adapter (AngleEgl/D3D11 only).

Product-specific point [inferred]: NoiseTrace's own rendering is a load on the GPU it is trying to diagnose. Default to 30 fps, offer a low-impact mode (10-15 fps or software rendering), and never run decorative continuous animations.

## 2. High-performance custom drawing

**Thread model.** `Control.Render(DrawingContext)` runs on the UI thread and records draw operations; a custom draw operation's `Render` executes later on the render thread [from memory - unverified; the docs confirm UI-thread `Render` and render-thread `CompositionCustomVisualHandler`: https://docs.avaloniaui.net/docs/graphics-animation/custom-rendering]. Therefore everything handed to a draw operation must be an immutable snapshot or protected by a lock.

**Exact API in 12.2** (checked against source and current docs):
- `ICustomDrawOperation` members: `Rect Bounds`, `void Render(ImmediateDrawingContext context)`, `bool HitTest(Point p)`, `bool Equals(ICustomDrawOperation? other)`, `void Dispose()`. Submit with `context.Custom(op)` inside `Control.Render`. [verified: https://docs.avaloniaui.net/docs/graphics-animation/custom-rendering]
- `var feature = context.TryGetFeature<ISkiaSharpApiLeaseFeature>(); using var lease = feature.Lease();` then `lease.SkCanvas`. `ISkiaSharpApiLease` exposes `SKCanvas SkCanvas`, `GRContext? GrContext`, `SKSurface? SkSurface`, `double CurrentOpacity`, `TryLeasePlatformGraphicsApi()`. All are marked `[Unstable]`, so wrap them in one internal helper. [verified: https://raw.githubusercontent.com/AvaloniaUI/Avalonia/master/src/Skia/Avalonia.Skia/ISkiaSharpApiLeaseFeature.cs]
- `TopLevel.RequestAnimationFrame(Action<TimeSpan> action)`: UI thread only (`VerifyAccess`), forwards to `MediaContext`. [verified: https://raw.githubusercontent.com/AvaloniaUI/Avalonia/master/src/Avalonia.Controls/TopLevel.cs] It is one-shot; re-register inside the callback [from memory - unverified].
- `CompositionCustomVisualHandler` is an abstract class: `abstract void OnRender(ImmediateDrawingContext)`, `virtual void OnMessage(object)`, `virtual void OnAnimationFrameUpdate()`, `virtual Rect GetRenderBounds()`, protected `Invalidate()`, `Invalidate(Rect)`, `RegisterForNextAnimationFrameUpdate()`, `EffectiveSize`, `CompositionNow`. [verified: https://raw.githubusercontent.com/AvaloniaUI/Avalonia/master/src/Avalonia.Base/Rendering/Composition/CompositionCustomVisualHandler.cs] Attach with `compositor.CreateCustomVisual(handler)`, `ElementComposition.SetElementChildVisual(control, visual)`, set `visual.Size`, talk to it with `visual.SendHandlerMessage(obj)`. [verified: https://raw.githubusercontent.com/AvaloniaUI/Avalonia/master/samples/ControlCatalog/Pages/CompositionPage.axaml.cs]
- Pitfall: the sample on the official custom-rendering docs page shows a delegate-based constructor and an `SKCanvas` parameter for this class; that does not match the source above. Follow the source and the ControlCatalog sample.
- `WriteableBitmap(PixelSize size, Vector dpi, PixelFormat? format = null, AlphaFormat? alphaFormat = null)` and `ILockedFramebuffer Lock()` (use `Address`, `RowBytes`). [verified: https://raw.githubusercontent.com/AvaloniaUI/Avalonia/master/src/Avalonia.Base/Media/Imaging/WriteableBitmap.cs]

**Which mechanism for which layer.**

| Layer | Mechanism | Why |
|---|---|---|
| Axes, grid, tick labels, legends | plain `Control.Render` with cached `Pen`, `FormattedText` | redraws only on resize, zoom, theme or language change; scene graph caches it |
| Spectrum line, peak hold, waveform, cursors | `ICustomDrawOperation` + Skia lease, driven by `InvalidateVisual()` | full Skia API, reused `SKPath`/`SKPaint`, no per-frame managed allocation |
| Spectrogram | CPU pixel ring buffer drawn with two image blits inside the same kind of draw operation | one column written per FFT hop, no memmove |
| Later, only if profiling shows UI-thread jitter | host the same draw code in a `CompositionCustomVisualHandler` | render-thread loop that keeps running while the UI thread is busy |

**Frame scheduling.** One shared `FrameClock` service owns the `RequestAnimationFrame` loop. Each tick: (1) drop out if the window is minimised or no plot is effectively visible; (2) skip if less than the frame budget has elapsed (33.3 ms for 30 fps, 16.7 ms for 60 fps), because `WinUIComposition` can tick at the monitor rate of 120-240 Hz; (3) call `InvalidateVisual()` only on plots whose data version changed. Audio capture and analysis never depend on this loop.

**Throttling.** `IsVisible=False` removes a control from layout and rendering and pauses its keyframe animations. [verified: https://docs.avaloniaui.net/docs/app-development/performance] Avalonia documents no occlusion signal, and whether the compositor stops presenting for a minimised window was not confirmed. Gate explicitly on `Window.WindowState == Minimized`, `IsEffectivelyVisible`, attachment to the visual tree, and optionally drop to 5-10 fps when `Window.IsActive` is false [from memory - unverified for the property names]. Stop the loop completely rather than re-registering an empty callback.

**Spectrogram bitmap.**
- Allocate in device pixels: `PixelSize.FromSize(Bounds.Size, topLevel.RenderScaling)`, `Bgra8888`, opaque alpha, DPI `96 * scaling`; re-create on resize and on scaling change [from memory - unverified for helper names].
- Time runs along X so it can share an axis with telemetry lanes (section 11). Keep a write index `x`; for each new column write H pixels at `base + row * RowBytes + x * 4`, then `x = (x + 1) % W`. Always step by `RowBytes`, never `W * 4`.
- Draw as two blits: source `[x, W)` to the left part of the destination, source `[0, x)` to the right part. A memmove scroll would copy `(W-1) * H * 4` bytes per column (about 4 MB for 2048 x 512) for no benefit.
- Keep a parallel `byte[W * H]` history of quantised dB values. Changing colour map or dB range then re-colours the whole image from the history (about 1 M table lookups) without re-running the FFT.
- GPU cost: Skia re-uploads the changed bitmap, so upload per frame is `W * H * 4` bytes (2048 x 512 = 4.2 MB; at 30 fps about 126 MB/s) [inferred]. Keep the bitmap at or below about 2048 x 1024. Skia's GPU resource cache defaults to roughly 28 MB and images over the limit can be re-uploaded every frame; raise `SkiaOptions.MaxGpuResourceSizeBytes` to 64-128 MB if several large bitmaps are alive. [verified: https://docs.avaloniaui.net/docs/app-development/performance]
- Sampling: nearest or low-quality interpolation at 1:1 (`RenderOptions.BitmapInterpolationMode="LowQuality"` is the documented cheap mode), medium only when the image is scaled.
- An `Image` control bound to a `WriteableBitmap` does not refresh on pixel writes; call `InvalidateVisual()` after unlocking [from memory - unverified]. Alternative inside the draw operation: own an `SKBitmap`, call `NotifyPixelsChanged()`, and `canvas.DrawBitmap(bitmap, src, dst, paint)`; take a short lock around column writes and around the blit.

**Trace drawing.** Reduce to at most two points per device pixel column (min and max per column) before drawing; a 4096-bin spectrum on a 1000 px plot becomes about 2000 points. Build log-frequency bin-to-pixel maps once per resize. Use `SKPath.Rewind()` and reuse the path, or `DrawPoints` with a pooled `SKPoint[]`.

**GPU versus software.** GPU (ANGLE) is the default; software is the automatic fallback and should also be a user setting and a `--software-rendering` switch that sets `Win32PlatformOptions.RenderingMode` to software only. With software rendering the 126 MB/s figure becomes plain memory traffic, which is fine, but full-window redraws at 60 fps cost CPU [inferred]. Region dirty-rect clipping is off by default since 12.1 (`CompositionOptions.UseRegionDirtyRectClipping`). [verified: https://docs.avaloniaui.net/docs/app-development/performance]

**Memory pitfalls.**
- Zero per-frame allocations in render paths: no LINQ, no `new FormattedText`, no `new SKPaint`, no `StreamGeometry` rebuild; pool arrays.
- `WriteableBitmap`, `SKBitmap`, `SKPaint`, `SKPath` hold native memory the GC cannot see. Dispose on detach and on resize.
- `ICustomDrawOperation.Dispose()` is called when the compositor drops the operation; never dispose shared paints or bitmaps there. Return `false` from `Equals` (or compare a data version) so the frame is actually redrawn.
- Capture `Bounds` when the operation is created; reading control properties on the render thread is a data race.
- Unsubscribe from the frame clock in `OnDetachedFromVisualTree`, otherwise hidden pages keep rendering and leak.

## 3. Charting library or custom controls

| Library | Version | Licence | Avalonia / Skia dependency | Assessment |
|---|---|---|---|---|
| ScottPlot.Avalonia | 5.1.59 (2026-06-22) | MIT | Avalonia >= 12.0.0, SkiaSharp >= 3.119.0 | Compatible. `Signal`, `DataStreamer`, `DataLogger`, `Heatmap` exist; `Signal` is documented as fast enough for millions of points. General-purpose look and interaction model. [verified: https://www.nuget.org/packages/ScottPlot.Avalonia] [verified: https://www.nuget.org/packages/ScottPlot] [verified: https://scottplot.net/cookbook/5/] |
| LiveChartsCore.SkiaSharpView.Avalonia | 2.2.0 (2026-11-19) | MIT | Avalonia >= 11.0.0, SkiaSharp >= 2.88.9 | Built against Avalonia 11 and SkiaSharp 2.88; do not use with Avalonia 12 [inferred]. [verified: https://www.nuget.org/packages/LiveChartsCore.SkiaSharpView.Avalonia] [verified: https://www.nuget.org/packages/LiveChartsCore.SkiaSharpView] |
| OxyPlot.Avalonia | 2.2.0 (2026-10-25) | MIT | Avalonia >= 12.0.2 | Compatible but draws through Avalonia primitives; weak for 30-60 fps and for spectrograms [from memory - unverified]. [verified: https://www.nuget.org/packages/OxyPlot.Avalonia] |

Recommendation: custom controls. Reasons: a shared time axis between spectrogram and telemetry lanes, a log-frequency axis with peak labels, strict theming, control over GPU load, and one less package that can drag SkiaSharp to an incompatible major version. ScottPlot is the only acceptable candidate if a later analysis view (scatter of frequency against fan RPM, histograms) needs generic charting; it should then live in its own view assembly.

## 4. MVVM and infrastructure

- **CommunityToolkit.Mvvm 8.4.2** (MIT, 2026-03-25). [verified: https://www.nuget.org/packages/CommunityToolkit.Mvvm] Source-generated `[ObservableProperty]` and `[RelayCommand]`, no reflection, works with compiled bindings [from memory - unverified].
- **Microsoft.Extensions.DependencyInjection / Logging 10.0.16** (MIT). 11.0.1 exists but belongs to .NET 11; stay on the 10.0.x line that matches the LTS runtime. [verified: https://www.nuget.org/packages/Microsoft.Extensions.Hosting] [verified: https://api.nuget.org/v3-flatcontainer/microsoft.extensions.dependencyinjection/index.json] `Microsoft.Extensions.Hosting` is not needed in the desktop process: a plain `ServiceCollection` with `ValidateOnBuild` is enough, and the phone probe gets its own host from `WebApplication` [inferred].
- **Logging to file.** Serilog 4.4.2 + Serilog.Sinks.File 8.0.0 + Serilog.Extensions.Logging 10.0.0 (all Apache-2.0 per NuGet for the first two). Use the 10.0.0 bridge, not 11.x: the 11.x Serilog integration packages depend on Microsoft.Extensions.* 11.0.0. [verified: https://www.nuget.org/packages/Serilog.Extensions.Hosting] Sink defaults are `fileSizeLimitBytes` = 1 GB and `retainedFileCountLimit` = 31, which are too large for a consumer tool. [verified: https://www.nuget.org/packages/Serilog.Sinks.File] Suggested: `rollingInterval: Day`, `fileSizeLimitBytes: 5_000_000`, `rollOnFileSizeLimit: true`, `retainedFileCountLimit: 7`, path `%LOCALAPPDATA%\NoiseTrace\logs\noisetrace-.log`. If the dependency budget is tight, a rolling `ILoggerProvider` of about 100 lines is a valid zero-dependency alternative.
- **SQLite.** Microsoft.Data.Sqlite 10.0.16 (MIT) pulls SQLitePCLRaw.bundle_e_sqlite3 >= 2.1.14 (Apache-2.0) and its native `e_sqlite3.dll`. [verified: https://www.nuget.org/packages/Microsoft.Data.Sqlite/10.0.16] Microsoft.Data.Sqlite 11.0.1 moves to SQLitePCLRaw 3.0.5. [verified: https://www.nuget.org/packages/Microsoft.Data.Sqlite] The bundle maintainer no longer publishes free encryption-enabled builds; not needed here. [verified: https://www.nuget.org/packages/SQLitePCLRaw.bundle_e_sqlite3] SQLite itself is public domain [from memory - unverified].
- **System.Text.Json source generation.** In-box. One `partial class AppJsonContext : JsonSerializerContext` with `[JsonSerializable]` per persisted or HTTP type; register with `TypeInfoResolverChain.Insert(0, AppJsonContext.Default)` for minimal APIs. [verified: https://learn.microsoft.com/en-us/aspnet/core/fundamentals/native-aot] Set `JsonSerializerIsReflectionEnabledByDefault=false` early so reflection use fails in development rather than after a future trimming switch [from memory - unverified]. `JsonLocalizer` should parse its string tables through the same context or `JsonDocument`.
- **Dependency hygiene.** Set `CentralPackageTransitivePinningEnabled=true` so the pinned SkiaSharp 3.119.4 also binds transitive references [from memory - unverified for exact NuGet behaviour]. Keep xunit.v3 at 3.2.x: 4.0.4 is the newest, but Avalonia.Headless.XUnit 12.2.2 requires `xunit.v3.extensibility.core >= 3.2.2 && < 4.0.0`. [verified: https://www.nuget.org/packages/Avalonia.Headless.XUnit] [verified: https://api.nuget.org/v3-flatcontainer/xunit.v3/index.json]

## 5. Localisation and fonts

**Runtime language switching.** The official guide uses resx with `{x:Static}` and states that such references do not update when the culture changes; the listed workarounds are re-creating the window or a localisation service that raises change notifications. [verified: https://docs.avaloniaui.net/docs/guides/implementation-guides/localizing] A custom markup extension may return a binding or `IObservable<T>.ToBinding()`. [verified: https://docs.avaloniaui.net/docs/concepts/markupextensions]

Recommendation: keep the repository's JSON tables and `ILocalizer` (it already has `LanguageChanged`) and add a UI-side markup extension, `{l:Tr Key=session.start}`, whose `ProvideValue` returns an observable (initial value plus one value per `LanguageChanged`) converted with `ToBinding()`. Comparison:

| Approach | Live switch | Compile-time key check | Trim/AOT | Notes |
|---|---|---|---|---|
| resx + `x:Static` | no | yes | yes | needs window re-creation; satellite assemblies; `SatelliteResourceLanguages=en` in this repo would strip zh-CN satellites |
| resx + service + markup extension | yes | partial | yes | tooling for translators, but two mechanisms |
| JSON tables + markup extension (recommended, matches repo) | yes | no; add a test | yes with source-gen JSON | translators edit plain files in pull requests |
| JSON to `ResourceDictionary` + `DynamicResource` | yes | no | yes | no format arguments; view-model strings need a second path |

Pitfalls: (1) a missing key must show the key, not empty text; (2) add a unit test that every key used in `.axaml` and code exists in both `en` and `zh-CN` and that placeholder counts match; (3) strings composed in view models must be stored as key + arguments (`LocalizedText`) and re-resolved on language change; (4) set `CultureInfo.CurrentCulture`/`CurrentUICulture` for number and date formatting but keep data files invariant; (5) Chinese strings are shorter horizontally but need about 1 px more line height, German or Russian (if added later) run 30-40% longer, so no fixed-width buttons [from memory - unverified]; (6) axis labels and cached `FormattedText` in custom-drawn controls need an explicit invalidation on language change.

**Fonts.**
- Avalonia's docs state that variable fonts are not supported. [verified: https://docs.avaloniaui.net/docs/guides/styles-and-resources/how-to-use-fonts] Segoe UI Variable is a single variable font file (`SegUIVar.ttf`) and was added in Windows 11, so it is unusable as the primary UI face for a Windows 10/11 app on this framework [inferred]. [verified: https://learn.microsoft.com/en-us/typography/fonts/windows_11_font_list]
- Latin and digits: bundled **Inter** via `Avalonia.Fonts.Inter` 12.2.2 (`.WithInterFont()`, family `fonts:Inter#Inter`; 1.87 MB package). [verified: https://www.nuget.org/packages/Avalonia.Fonts.Inter] Inter is OFL 1.1 with no Reserved Font Name; the newest upstream release is 4.1. [verified: https://github.com/rsms/inter/blob/master/LICENSE.txt] [verified: https://github.com/rsms/inter/releases] Bundling gives identical metrics on Windows 10 and 11 and in headless screenshots.
- CJK: rely on the system **Microsoft YaHei UI** (Light, Regular, Bold ship in the default Windows 11 font set; Windows 10 as well [from memory - unverified]). [verified: https://learn.microsoft.com/en-us/typography/fonts/windows_11_font_list] Configure `FontManagerOptions { DefaultFamilyName = "fonts:Inter#Inter", FontFallbacks = [ new FontFallback { FontFamily = "Microsoft YaHei UI" } ] }`; `FontFallbacks` are consulted before the system lookup. [verified: https://docs.avaloniaui.net/api/avalonia/media/fontmanageroptions] An explicit fallback avoids Han characters being matched to a Japanese or Traditional Chinese face by the system fallback [from memory - unverified].
- Do not bundle Noto Sans SC in the app: static files are roughly 8-10 MB per weight [from memory - unverified] and the variable build cannot be used. Packaging options and version (Sans 2.004) are listed upstream. [verified: https://github.com/notofonts/noto-cjk/tree/main/Sans]
- Monospace (logs only): system chain `Cascadia Mono, Consolas`; Cascadia was added in Windows 11, Consolas is everywhere. JetBrains Mono (OFL 1.1) is optional and not needed. [verified: https://github.com/JetBrains/JetBrainsMono]
- OFL obligations when bundling: ship the copyright statement and licence text for each bundled font (About box plus THIRD-PARTY-NOTICES), fonts may not be sold on their own, bundling does not change the application's licence, subsetting counts as modification, and embedding in PDF documents is allowed. [verified: https://openfontlicense.org/ofl-faq/]

## 6. Icons

| Set | Licence | Geometry | Evidence |
|---|---|---|---|
| Fluent UI System Icons 1.1.348 | MIT | filled outlines, Regular/Filled/Light, several sizes | [verified: https://github.com/microsoft/fluentui-system-icons] |
| Lucide | ISC, plus MIT for Feather-derived icons (both notices must be kept) | 24 px grid, stroked paths | [verified: https://github.com/lucide-icons/lucide/blob/main/LICENSE] |
| Tabler Icons | MIT | 24 x 24, 2 px stroke, round caps; 5,636 outline + 1,373 filled | [verified: https://github.com/tabler/tabler-icons] |
| Phosphor | MIT | SVG in several weights | [verified: https://github.com/phosphor-icons/core] |
| Material Symbols / Icons | Apache-2.0, attribution appreciated but not required | variable fonts and static icons | [verified: https://github.com/google/material-design-icons] |

All five are usable in an MIT application. Consumption in Avalonia: copy the SVG `d` attribute into `<StreamGeometry x:Key="Icon.Record">...</StreamGeometry>` in an `Icons.axaml` dictionary and show it with `<PathIcon Data="{StaticResource Icon.Record}" />`, which fills the geometry with `Foreground` and therefore follows the theme [from memory - unverified]. Consequence: fill-based sets (Fluent, Phosphor, Material) work directly; stroke-based sets (Lucide, Tabler outline) render wrong in `PathIcon` and need a `Path` with `Stroke`, round caps and a `Viewbox`, or pre-outlining. Recommendation: Fluent UI System Icons, Regular style, the 20 px drawings for 16-20 px display, 40-60 icons copied by hand, MIT notice in THIRD-PARTY-NOTICES. No icon NuGet package (each one is another Avalonia-12 compatibility risk).

## 7. PDF report generation

| Option | Licence | Offline | CJK | Verdict |
|---|---|---|---|---|
| SkiaSharp `SKDocument.CreatePdf` | MIT (already referenced by NoiseTrace.Reporting) | yes | yes, with a CJK typeface per text run | **recommended** |
| QuestPDF 2026.9.2 | custom Community/commercial licence, 47.7 MB package | yes | yes | reject |
| PDFsharp / MigraDoc 6.5.1 | AGPL-3.0-only or commercial | yes | needs a font resolver | reject |
| PDFsharp 6.2.4 | MIT (last MIT release, 2026-01-06) | yes | needs a font resolver | reject: frozen branch |
| Edge headless `--print-to-pdf` | n/a | needs Edge installed | good | fallback only |

- QuestPDF: free for individuals, non-profits, open-source projects and organisations under USD 1M revenue, but it is not an open-source licence, forbids source redistribution, restricts some uses, and anyone who stops qualifying has 90 days to buy a licence. Legally usable by this project, but it would attach conditions to every downstream fork and commercial user of an MIT codebase. [verified: https://www.questpdf.com/license/community.html] [verified: https://www.nuget.org/packages/QuestPDF]
- PDFsharp: NuGet shows AGPL-3.0-only for 6.5.1; from 6.5.0 code must call `PdfSharpLicense.SetAgplLicense()` or load a commercial key; the repository README says "AGPL and Commercial License". [verified: https://www.nuget.org/packages/PDFsharp] [verified: https://docs.pdfsharp.net/General/History.html] [verified: https://github.com/empira/PDFsharp] AGPL is incompatible with shipping the product as MIT [inferred]. This contradicts the common belief that PDFsharp 6.x is MIT.
- Edge: Chromium documents `--headless --print-to-pdf` and `--no-pdf-header-footer` (formerly `--print-to-pdf-no-header`). [verified: https://developer.chrome.com/docs/automation-and-testing/headless-cli] Edge accepts the same switches [from memory - unverified], but the flag rename shows they are not a stable contract, Edge can be removed or blocked by policy, and launching a browser process weakens the "fully offline, no telemetry" claim. Better fallback: export a self-contained HTML report and let the user print it.

**How to do it with Skia.** Overloads `SKDocument.CreatePdf(Stream)`, `(Stream, float dpi)`, `(Stream, SKDocumentPdfMetadata)` and path/`SKWStream` equivalents exist; page units are points (1 pt = 1/72 inch), so A4 is 595 x 842. [verified: https://learn.microsoft.com/en-us/dotnet/api/skiasharp.skdocument.createpdf] Use `BeginPage(w, h)` / `EndPage()` / `Close()` and the same drawing code as the on-screen plots, which gives vector charts [from memory - unverified].
- Text: `SKCanvas.DrawText` performs no font fallback. Either draw whole zh-CN reports with one CJK-capable typeface (`SKTypeface.FromFamilyName("Microsoft YaHei")`, which also covers Latin) or split runs with `SKFontManager.Default.MatchCharacter` [from memory - unverified]. Use `SKFont`-based APIs only and always assign a typeface explicitly: in SkiaSharp 4 the obsolete `SKPaint` text members are compile errors and a parameterless `SKFont` uses `SKTypeface.Empty`, which draws nothing. [verified: https://www.infoq.com/news/2026/08/skia-sharp-4-release/] Writing to that standard now makes a later 4.x move cheap.
- Line breaking is ours to write: break between any two Han characters, never start a line with closing punctuation, break Latin at spaces, measure with `SKFont.MeasureText` [from memory - unverified].
- Embedding: in current Skia, TrueType-outline fonts are embedded as subsetted Type 0 fonts (`SkPDFSubsetFont` with the used glyphs), while variable fonts, CFF-outline fonts, fonts flagged not embeddable and glyphs with mask filters are forced to Type 3. [verified: https://skia.googlesource.com/skia/+/refs/heads/main/src/pdf/SkPDFFont.cpp] That is Skia's main branch; SkiaSharp 3.119 wraps an older milestone, so behaviour may differ [inferred]. Practical rule: use TrueType-flavoured static fonts for report text (Microsoft YaHei and the Inter files shipped by Avalonia are TrueType [from memory - unverified]); avoid CFF `.otf` builds of Noto Sans SC and any variable font. Whether Chinese text from `msyh.ttc` stays selectable and searchable and how large the file becomes must be tested (section 13).
- Plan B that reuses Avalonia text layout: `Avalonia.Skia.Helpers.DrawingContextHelper.RenderAsync(SKCanvas canvas, Visual visual, Rect clipRect, Vector dpi)` renders any Avalonia visual into a foreign canvas, including a PDF page canvas. [verified: https://raw.githubusercontent.com/AvaloniaUI/Avalonia/master/src/Skia/Avalonia.Skia/Helpers/DrawingContextHelper.cs] It ties reporting to the UI thread and to Avalonia, so keep it as a fallback.

## 8. Publishing

**Recommended properties (installer payload):**

```xml
<RuntimeIdentifier>win-x64</RuntimeIdentifier>
<SelfContained>true</SelfContained>
<PublishReadyToRun>true</PublishReadyToRun>
<PublishTrimmed>false</PublishTrimmed>
<PublishAot>false</PublishAot>
<PublishSingleFile>false</PublishSingleFile>
<DebugType>embedded</DebugType>
```

- **Single-file** (optional portable artefact): only managed assemblies are bundled; native libraries stay beside the exe unless `IncludeNativeLibrariesForSelfExtract=true`, in which case they are extracted to `%TEMP%\.net` at start. `Assembly.Location` returns an empty string; use `AppContext.BaseDirectory` and `Environment.ProcessPath`. `EnableCompressionInSingleFile=true` shrinks the file but adds start-up delay and can add hundreds of MB of private memory when ReadyToRun images are present. [verified: https://learn.microsoft.com/en-us/dotnet/core/deploying/single-file/overview] Native payload here: `libSkiaSharp.dll`, `libHarfBuzzSharp.dll`, `av_libglesv2.dll` (ANGLE), `e_sqlite3.dll` [from memory - unverified for the file list]. Self-extraction into `%TEMP%` plus an unsigned exe is a classic antivirus heuristic trigger [from memory - unverified]. Hence: folder layout in the installer, single-file without compression only for the portable download, after device tests.
- **Trimming and Native AOT: not for v1.** Native AOT has no built-in COM on Windows, no dynamic loading and requires full trimming. [verified: https://learn.microsoft.com/en-us/dotnet/core/deploying/native-aot/] LibreHardwareMonitorLib depends on `System.Management` and HidSharp. [verified: https://www.nuget.org/packages/LibreHardwareMonitorLib] `System.Management` is reported as not Native-AOT capable (secondary source: WmiLight README). [verified: https://github.com/MartinKuschnik/WmiLight] NAudio's WASAPI layer uses classic COM interop [from memory - unverified]. Avalonia itself supports AOT with compiled bindings. [verified: https://docs.avaloniaui.net/docs/deployment/native-aot] For ASP.NET Core, minimal APIs (partial), static files and WebSockets are listed as Native-AOT compatible when using `CreateSlimBuilder` and JSON source generation; MVC is not. [verified: https://learn.microsoft.com/en-us/aspnet/core/fundamentals/native-aot] Keep the code trim-clean anyway (compiled bindings, source-generated JSON, constructor-injected DI, minimal APIs, `WebApplication.CreateSlimBuilder`); if hardware access later moves into a separate elevated helper process, the UI process could be trimmed or AOT-compiled.
- **ASP.NET Core** in a non-web project needs `<FrameworkReference Include="Microsoft.AspNetCore.App" />`; a self-contained publish then carries the whole shared framework [from memory - unverified].
- **Sizes and start-up** [from memory - unverified, must be measured]: untrimmed self-contained folder roughly 130-170 MB (runtime about 70 MB, ASP.NET Core about 25-30 MB, Avalonia + Skia + ANGLE about 25-30 MB); LZMA2 installer roughly 45-65 MB; cold start 0.8-1.5 s with JIT only, 0.4-0.8 s with ReadyToRun. ReadyToRun adds roughly 20-40% to assembly size. `SatelliteResourceLanguages=en` (already set) removes framework satellite folders.
- **Signing hook**: sign binaries between `PrepareForBundle` and `GenerateSingleFileBundle` if single-file is ever signed. [verified: https://learn.microsoft.com/en-us/dotnet/core/deploying/single-file/overview]

## 9. Installer and SmartScreen

| Tool | Version | Licence | Per-user, no admin | Silent | zh-CN | Verdict |
|---|---|---|---|---|---|---|
| Inno Setup | 7.1.1 (6.7.4 still maintained) | free for any use incl. commercial; commercial users are asked, not required, to buy a licence | yes | yes | official translation | **recommended** |
| Velopack | 1.2.161 | MIT | yes, `%LocalAppData%\{packId}` | one-click, no wizard | no wizard to translate | optional later |
| WiX | 7.0.1 | source under project licence; binaries under Open Source Maintenance Fee EULA for revenue-generating users | yes (MSI) | yes | via WXL | not for v1 |
| NSIS | 3.13 (2026-09-27) | zlib/libpng [from memory - unverified] | yes | yes | yes | viable, more scripting |

Evidence: [verified: https://jrsoftware.org/isdl.php] [verified: https://jrsoftware.org/files/is/license.txt] [verified: https://jrsoftware.org/isorder.php] [verified: https://www.nuget.org/packages/Velopack] [verified: https://docs.velopack.io/packaging/installer] [verified: https://www.nuget.org/packages/wix] [verified: https://nsis.sourceforge.io/Download]

**Inno Setup details.**
- Licence: "use this software for any purpose, including commercial applications". The purchase request targets for-profit users above USD 5,000 annual revenue; donations received by open-source projects count toward that threshold. A zero-revenue MIT project owes nothing.
- Per-user: `PrivilegesRequired=lowest` forces non-administrative install mode; `{autopf}` then resolves to `{userpf}` (the user's Program Files folder), `{autoprograms}` and `{autodesktop}` to the per-user locations. [verified: https://jrsoftware.org/ishelp/topic_setup_privilegesrequired.htm] [verified: https://jrsoftware.org/ishelp/topic_consts.htm] Add `PrivilegesRequiredOverridesAllowed=dialog commandline` to let the user or `/ALLUSERS` choose a machine-wide install [from memory - unverified for the directive values].
- Automated test install: `NoiseTrace-Setup.exe /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP- /CURRENTUSER /DIR="C:\nt-test" /LANG=zh_CN /LOG="install.log"`. [verified: https://jrsoftware.org/ishelp/topic_setupcmdline.htm]
- Automated uninstall: `"C:\nt-test\unins000.exe" /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /LOG="uninstall.log"`. [verified: https://jrsoftware.org/ishelp/topic_uninstcmdline.htm] (`unins000.exe` is the default name [from memory - unverified].)
- Chinese (Simplified) is now an official translation for 6.5.0 and later. [verified: https://jrsoftware.org/files/istrans/] Vendor `ChineseSimplified.isl` into the repository anyway so the build does not depend on the compiler's bundled files.
- Interaction with hardware telemetry: the app can install per-user without elevation, but LibreHardwareMonitor needs administrator rights for some sensors and relies on the PawnIO driver, which its own app installs with a bundled installer. [verified: https://github.com/LibreHardwareMonitor/LibreHardwareMonitor] Driver installation must therefore be a separate, explicit, elevated step (optional installer task or in-app prompt), never a silent side effect.

**Why not Velopack now.** It is a good MIT updater (delta packages, static-file or GitHub hosting), but its `Setup.exe` deliberately shows no wizard, so there is no language choice, licence page or optional driver task, and an auto-updater is a network feature that a "fully offline" product should only add as an explicit opt-in. [verified: https://docs.velopack.io/packaging/installer] v1: no update check, or a manual button that opens the releases page.

**SmartScreen, stated honestly** [verified: https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/smartscreen-reputation]:
- An unsigned installer shows "Windows protected your PC"; the user must choose "More info" then "Run anyway". Enterprise policy can remove that option.
- Unsigned files start from zero reputation with every new version; reputation cannot carry over.
- EV certificates no longer bypass SmartScreen. Signing with any valid certificate (including Azure Artifact Signing, from USD 9.99 per month, identity validation required) still shows a warning at first, but shows the publisher name and lets reputation accumulate across releases.
- On Windows 11, Smart App Control can block unsigned executables outright.
- Suggested README wording: "NoiseTrace installers are currently not code-signed. Windows SmartScreen will show 'Windows protected your PC' on first run. This means Windows does not recognise the publisher yet; it is not a malware detection. Verify the SHA-256 checksum published with the release, then choose More info > Run anyway. On PCs with Smart App Control enabled the installer may be blocked; use the portable zip or build from source." Publish checksums, keep builds deterministic, and plan for signing later.

## 10. Automated UI tests and screenshots

- Packages: Avalonia.Headless 12.2.2 (depends on Avalonia, Avalonia.Fonts.Inter, Avalonia.HarfBuzz), Avalonia.Headless.XUnit 12.2.2 (xunit.v3 3.2.x), plus Avalonia.Skia for real pixels. [verified: https://www.nuget.org/packages/Avalonia.Headless] [verified: https://www.nuget.org/packages/Avalonia.Headless.XUnit]
- Setup: `AppBuilder.Configure<App>().UseSkia().UseHarfBuzz().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })`. With the default `UseHeadlessDrawing = true` no pixels are produced. Other options: `FrameBufferFormat` (default `Rgba8888`), `Fps` (60), `ShouldRenderOnUIThread` (true). [verified: https://docs.avaloniaui.net/docs/concepts/headless/] The application type is announced with an assembly-level `AvaloniaTestApplication` attribute and tests use `[AvaloniaFact]` [from memory - unverified for the attribute name].
- Capture: `window.Show(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); using var frame = window.CaptureRenderedFrame(); frame?.Save("spectrum-1366x768.png");` `CaptureRenderedFrame()` returns a `WriteableBitmap`. Input simulation: `KeyPress`, `KeyTextInput`, `MouseDown`, `MouseMove`, `MouseWheel`, `DragDrop` on `Window`. [verified: https://docs.avaloniaui.net/docs/concepts/headless/]
- Limitations: CPU Skia only (no ANGLE, so no GPU-path bugs and no GPU timing); no real window chrome, DPI changes, native popups or drivers; `RequestAnimationFrame`-driven controls advance only when the test forces ticks; system fonts differ per machine, so pin Inter and use explicit CJK test strings; `RenderTargetBitmap` is software-only and needs an attached control. [verified: https://docs.avaloniaui.net/docs/graphics-animation/custom-rendering] Whether custom draw operations with a Skia lease render in headless mode should be proven by the first test [inferred].
- Use: golden-image tests per view at 1366 x 768 and 1280 x 720, light and dark, en and zh-CN, with synthetic deterministic data, and the same harness to produce README screenshots. Real-window smoke tests (start, record 5 s, export, exit) need a Windows runner with FlaUI or Appium [from memory - unverified].

## 11. Design guidance

Observations about existing tools in this section are from experience [from memory - unverified]; the colour-map licences are verified.

**What good analysers do.**
- Sonic Visualiser, iZotope RX: time on X, frequency on Y, stacked panes sharing one time axis and one playhead. NoiseTrace needs exactly this: spectrogram on top, hardware lanes (GPU load, power, fan RPM, temperature, AC state) underneath on the same time scale with one shared crosshair. This is the feature that turns two data streams into a visible correlation.
- SDR++, SDRangel: live spectrum directly attached to the waterfall with an identical frequency axis, adjustable floor and ceiling sliders next to the plot, peak hold trace.
- REW, Friture: log-frequency axis with 1-2-5 ticks, selectable smoothing, readable dB grid.
- HWiNFO, MSI Afterburner: per sensor current / min / max / average, compact rows, sparkline per sensor.
- Linear, Raycast: restrained dark surfaces, one accent colour, hairline borders, keyboard-first command access, short transitions.

**Spectrogram colour maps.** Ship four: magma (default on dark UI because zero maps to near-black and blends into the plot background), viridis, cividis (designed for red-green colour-vision deficiency, linear lightness), and grayscale. Offer Turbo only as an explicit "high contrast" choice with a note that it is not perceptually uniform (its lightness rises then falls). Store each as a 256-entry BGRA table.

| Map | Data licence | Evidence |
|---|---|---|
| viridis, magma, inferno, plasma | CC0 public domain dedication (credit appreciated) | [verified: https://raw.githubusercontent.com/BIDS/colormap/master/colormaps.py] |
| cividis | paper published under CC0 | [verified: https://journals.plos.org/plosone/article?id=10.1371/journal.pone.0199239] |
| Turbo | Apache-2.0, Copyright 2019 Google LLC, 256-entry table | [verified: https://gist.github.com/mikhailov-work/ee72ba4191942acecc03fe6da94fc73f] [verified: https://research.google/blog/turbo-an-improved-rainbow-colormap-for-visualization/] |

Background reading on perceptual uniformity: Kovesi, "Good Colour Maps: How to Design Them", arXiv:1509.03700. [verified: https://colorcet.com/]

**Level mapping.** Default display range -100 to -20 dBFS (80 dB) with floor and ceiling controls; index = `clamp((dB - floor) / (ceiling - floor), 0, 1) * 255`. Label the scale "dBFS (uncalibrated)" unless a calibration exists; never print "dB SPL" for an uncalibrated microphone.

**Axes.**
- Frequency: log by default, 20 Hz to Nyquist (24 kHz at 48 kHz), major ticks 20, 50, 100, 200, 500, 1k, 2k, 5k, 10k, 20k; a linear toggle matters because coil whine and switching noise live at 2-20 kHz, where a log axis compresses detail. Labels "500 Hz", "2 kHz", "12.5 kHz".
- Time: relative seconds while live ("-30 s ... 0"), absolute clock time in recorded sessions; ticks on a 1-2-5 sequence.
- At most 6-8 labelled ticks per axis; grid lines at 6-10% opacity; plot frame without heavy borders.
- Useful numbers: FFT 4096 at 48 kHz gives 11.7 Hz bins; hop 1024 gives 46.9 columns per second; one column per pixel then shows 21 s across 1000 px. Offer fixed scales (10, 20, 50, 100 ms per pixel) and max-aggregate columns when zoomed out.

**Peak labels.** Label at most 3-5 peaks; require prominence of at least 6-10 dB over the local median and a minimum spacing (for example one third of an octave); hold a label 0.5-1 s and apply hysteresis so it does not flicker; format "8.42 kHz  -41.3 dB"; clicking a label pins a frequency tracker whose history can be drawn as a lane next to fan RPM.

**Numeric readouts.** Tabular figures everywhere numbers change: `FontFeatures="+tnum"` (HarfBuzz syntax, depends on the font; Inter supports it [from memory - unverified]). [verified: https://docs.avaloniaui.net/docs/guides/styles-and-resources/how-to-use-fonts] Fixed-width templates and right alignment, true minus sign U+2212, units in the secondary text colour, value text refreshed at 4-5 Hz even when plots run at 30 fps, one decimal for dB and temperature, integers for RPM and percent.

**Density and dark surface.** 4 px spacing grid; control height 28-32 px; body 13 px, axis labels 11 px, section headers 12 px semibold, primary readouts 20-28 px semibold. Three background levels a few percent apart (for example #0F1012, #16181B, #1D2024), hairline borders at white 6-10%, primary text around #E6E8EB and secondary around #9BA1A9, one accent hue; text contrast at least 4.5:1. Transitions 120-160 ms ease-out, no idle animation.

**Layout for 1366 x 768.** Usable client area is about 1366 x 696 at 100% scaling after the taskbar and title bar; a 1920 x 1080 laptop at 150% is only 1280 x 720 effective pixels, so treat 1280 x 720 as the real minimum and set `MinWidth=1024`, `MinHeight=640` [inferred].
- Left navigation rail 48 px (icons with tooltips), expandable to about 200 px on wide windows.
- Top bar 40 px: input device, record/stop, session name, low-impact toggle.
- Centre column: spectrum about 180 px, spectrogram flexible (at least 220 px), telemetry lanes 4 x 32 px; splitters between them.
- Right inspector 280 px, collapsible: findings, peak list, sensor table; below 1200 px width it becomes an overlay.
- Status bar 24 px: sample rate, dropped buffers, render fps, sensor status.

## 12. Rendering architecture (concrete)

```
WASAPI capture thread -> lock-free SPSC float ring
        -> DSP thread: STFT, peaks, quantise to byte dB
              -> SpectrumStore (latest frame, version counter)
              -> SpectrogramStore (byte history ring + BGRA ring bitmap, short lock)
Telemetry thread (1-2 Hz) -> TelemetryStore (time-stamped ring per sensor)
UI thread: FrameClock (TopLevel.RequestAnimationFrame, 30 fps cap, pauses when minimised or hidden)
        -> each visible plot: if store.Version changed -> InvalidateVisual()
        -> Control.Render: context.Custom(new PlotDrawOp(bounds, snapshot handle))
Render thread: PlotDrawOp.Render -> ISkiaSharpApiLeaseFeature.Lease() -> SKCanvas
```

1. Stores are UI-agnostic (in the engine assembly), which keeps them testable and reusable for a later non-Windows UI.
2. Each plot is two stacked controls: a rarely invalidated chrome layer (axes, labels through `DrawingContext`) and a data layer (custom draw operation).
3. All plots take time and frequency mapping from one shared `ViewportModel`, so the spectrogram, spectrum and telemetry lanes cannot drift apart.
4. Draw code lives in plain classes taking `(SKCanvas, SKRect, snapshot)`; the same classes are called by the screen draw operation, the PDF report (`SKDocument` page canvas) and headless screenshot tests.
5. Settings: frame cap 15/30/60, software rendering, low-impact mode; expose the measured frame time in the status bar.

## 13. Needs real-device verification

1. GPU and CPU load of the 30 fps and 60 fps UI on an integrated GPU, a hybrid laptop and a desktop dGPU; confirm the UI does not wake the discrete GPU or alter the noise under test.
2. Whether Avalonia keeps presenting frames while minimised or fully covered, and that the `FrameClock` gate drops usage to near zero.
3. Spectrogram at 100%, 125%, 150%, 200% scaling and when dragged between monitors with different scaling (bitmap re-creation, no blur, no stride bugs).
4. Software-rendering fallback over RDP and in a VM without GPU.
5. CJK rendering: Inter + Microsoft YaHei UI fallback on clean Windows 10 22H2 and Windows 11 (glyph forms, baseline alignment, bold weight), and `+tnum` on Inter.
6. PDF: Chinese text selectable and searchable, file size, fonts embedded or outlined, opens in Edge, Chrome and Adobe Reader.
7. Published size, installer size and cold-start time with and without ReadyToRun; single-file extraction behaviour and antivirus reaction.
8. Installer: silent per-user install and uninstall on a standard (non-admin) account, zh-CN wizard, upgrade over a running instance, SmartScreen and Smart App Control behaviour for the unsigned build.
9. Headless tests: custom draw operations produce pixels with `UseHeadlessDrawing = false`; goldens stable across CI machines.
10. Theme switch and language switch while recording: no dropped audio buffers, all custom-drawn text and colours refresh.

## Sources

- https://www.nuget.org/packages/Avalonia
- https://github.com/AvaloniaUI/Avalonia/releases
- https://docs.avaloniaui.net/docs/avalonia12-breaking-changes
- https://avaloniaui.net/blog/avalonia-12
- https://avaloniaui.net/blog/release-12-1
- https://avaloniaui.net/blog/release-12-2
- https://avaloniaui.net/pricing
- https://www.nuget.org/packages/Avalonia.Skia
- https://www.nuget.org/packages/Avalonia.Desktop
- https://www.nuget.org/packages/Avalonia.HarfBuzz
- https://www.nuget.org/packages/Avalonia.Themes.Simple
- https://www.nuget.org/packages/Avalonia.Fonts.Inter
- https://www.nuget.org/packages/Avalonia.Controls.DataGrid
- https://www.nuget.org/packages/Avalonia.Diagnostics
- https://www.nuget.org/packages/AvaloniaUI.DiagnosticsSupport
- https://docs.avaloniaui.net/tools/faq
- https://www.nuget.org/packages/Avalonia.Headless
- https://www.nuget.org/packages/Avalonia.Headless.XUnit
- https://api.nuget.org/v3-flatcontainer/avalonia.desktop/index.json
- https://api.nuget.org/v3-flatcontainer/avalonia.themes.fluent/index.json
- https://api.nuget.org/v3-flatcontainer/avalonia.themes.fluent2/index.json
- https://docs.avaloniaui.net/docs/graphics-animation/custom-rendering
- https://docs.avaloniaui.net/docs/app-development/performance
- https://docs.avaloniaui.net/docs/platform-specific-guides/windows
- https://docs.avaloniaui.net/troubleshooting/platform-specific-issues/windows
- https://docs.avaloniaui.net/docs/guides/styles-and-resources/how-to-use-theme-variants
- https://docs.avaloniaui.net/docs/guides/styles-and-resources/how-to-use-fonts
- https://docs.avaloniaui.net/docs/guides/implementation-guides/localizing
- https://docs.avaloniaui.net/docs/concepts/markupextensions
- https://docs.avaloniaui.net/docs/concepts/headless/
- https://docs.avaloniaui.net/docs/deployment/native-aot
- https://docs.avaloniaui.net/api/avalonia/media/fontmanageroptions
- https://docs.avaloniaui.net/api/avalonia/rendering/composition/compositioncustomvisualhandler
- https://raw.githubusercontent.com/AvaloniaUI/Avalonia/master/src/Skia/Avalonia.Skia/ISkiaSharpApiLeaseFeature.cs
- https://raw.githubusercontent.com/AvaloniaUI/Avalonia/master/src/Avalonia.Base/Rendering/Composition/CompositionCustomVisualHandler.cs
- https://raw.githubusercontent.com/AvaloniaUI/Avalonia/master/samples/ControlCatalog/Pages/CompositionPage.axaml.cs
- https://raw.githubusercontent.com/AvaloniaUI/Avalonia/master/src/Avalonia.Controls/TopLevel.cs
- https://raw.githubusercontent.com/AvaloniaUI/Avalonia/master/src/Avalonia.Base/Media/Imaging/WriteableBitmap.cs
- https://raw.githubusercontent.com/AvaloniaUI/Avalonia/master/src/Skia/Avalonia.Skia/Helpers/DrawingContextHelper.cs
- https://github.com/AvaloniaUI/Avalonia/issues?q=SkiaSharp%204%20in%3Atitle
- https://www.nuget.org/packages/SkiaSharp
- https://api.nuget.org/v3-flatcontainer/skiasharp/index.json
- https://www.infoq.com/news/2026/08/skia-sharp-4-release/
- https://learn.microsoft.com/en-us/dotnet/api/skiasharp.skdocument.createpdf
- https://skia.googlesource.com/skia/+/refs/heads/main/src/pdf/SkPDFFont.cpp
- https://www.nuget.org/packages/ScottPlot.Avalonia
- https://www.nuget.org/packages/ScottPlot
- https://scottplot.net/cookbook/5/
- https://www.nuget.org/packages/LiveChartsCore.SkiaSharpView.Avalonia
- https://www.nuget.org/packages/LiveChartsCore.SkiaSharpView
- https://www.nuget.org/packages/OxyPlot.Avalonia
- https://www.nuget.org/packages/CommunityToolkit.Mvvm
- https://www.nuget.org/packages/Microsoft.Extensions.Hosting
- https://api.nuget.org/v3-flatcontainer/microsoft.extensions.dependencyinjection/index.json
- https://www.nuget.org/packages/Microsoft.Data.Sqlite
- https://www.nuget.org/packages/Microsoft.Data.Sqlite/10.0.16
- https://www.nuget.org/packages/SQLitePCLRaw.bundle_e_sqlite3
- https://www.nuget.org/packages/Serilog
- https://www.nuget.org/packages/Serilog.Sinks.File
- https://www.nuget.org/packages/Serilog.Extensions.Hosting
- https://api.nuget.org/v3-flatcontainer/serilog.extensions.hosting/index.json
- https://api.nuget.org/v3-flatcontainer/serilog.extensions.logging/index.json
- https://api.nuget.org/v3-flatcontainer/xunit.v3/index.json
- https://dotnet.microsoft.com/en-us/download/dotnet/10.0
- https://learn.microsoft.com/en-us/dotnet/core/deploying/single-file/overview
- https://learn.microsoft.com/en-us/dotnet/core/deploying/native-aot/
- https://learn.microsoft.com/en-us/aspnet/core/fundamentals/native-aot
- https://www.nuget.org/packages/LibreHardwareMonitorLib
- https://github.com/LibreHardwareMonitor/LibreHardwareMonitor
- https://github.com/MartinKuschnik/WmiLight
- https://www.nuget.org/packages/QuestPDF
- https://www.questpdf.com/license/
- https://www.questpdf.com/license/community.html
- https://www.nuget.org/packages/PDFsharp
- https://www.nuget.org/packages/PDFsharp/6.2.4
- https://www.nuget.org/packages/PDFsharp-MigraDoc
- https://docs.pdfsharp.net/General/History.html
- https://docs.pdfsharp.net/General/License/License-FAQ.html
- https://github.com/empira/PDFsharp
- https://developer.chrome.com/docs/automation-and-testing/headless-cli
- https://jrsoftware.org/isdl.php
- https://jrsoftware.org/files/is/license.txt
- https://jrsoftware.org/isorder.php
- https://jrsoftware.org/files/istrans/
- https://jrsoftware.org/ishelp/topic_setupcmdline.htm
- https://jrsoftware.org/ishelp/topic_uninstcmdline.htm
- https://jrsoftware.org/ishelp/topic_setup_privilegesrequired.htm
- https://jrsoftware.org/ishelp/topic_consts.htm
- https://www.nuget.org/packages/Velopack
- https://docs.velopack.io/
- https://docs.velopack.io/packaging/installer
- https://www.nuget.org/packages/wix
- https://docs.firegiant.com/wix/osmf/
- https://nsis.sourceforge.io/Download
- https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/smartscreen-reputation
- https://learn.microsoft.com/en-us/typography/fonts/windows_11_font_list
- https://github.com/rsms/inter/releases
- https://github.com/rsms/inter/blob/master/LICENSE.txt
- https://github.com/JetBrains/JetBrainsMono
- https://github.com/notofonts/noto-cjk/tree/main/Sans
- https://openfontlicense.org/ofl-faq/
- https://github.com/lucide-icons/lucide/blob/main/LICENSE
- https://github.com/microsoft/fluentui-system-icons
- https://github.com/phosphor-icons/core
- https://github.com/tabler/tabler-icons
- https://github.com/google/material-design-icons
- https://raw.githubusercontent.com/BIDS/colormap/master/colormaps.py
- https://gist.github.com/mikhailov-work/ee72ba4191942acecc03fe6da94fc73f
- https://research.google/blog/turbo-an-improved-rainbow-colormap-for-visualization/
- https://journals.plos.org/plosone/article?id=10.1371/journal.pone.0199239
- https://colorcet.com/
