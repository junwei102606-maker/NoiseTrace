# NoiseTrace.Reporting

Turns a recorded session into files for people and programs: HTML and PDF reports, CSV and JSON data, single charts as PNG.
Everything is redacted first and marked when the data are simulated. References `NoiseTrace.Core` and SkiaSharp (3.x); no
UI framework, no network.

## Use

```csharp
localizer.RegisterAssembly(typeof(ReportExporter).Assembly);   // report.*.json; all other modules must be registered too
var exporter = new ReportExporter(localizer);                  // one per application, thread-safe, stateless

string name = exporter.SuggestFileName(ExportFormat.Pdf, session, redaction);   // "NoiseTrace SIMULATED Coil whine.pdf"
ExportResult result = await exporter.ExportAsync(ExportFormat.Pdf, session, path, redaction,
    new ReportOptions { Language = "zh-CN", Paper = PaperSize.Letter }, cancellationToken);
if (!result.IsWritten) Show(result.Reason);                    // localised: nothing to export in this format

ChartExportResult png = exporter.RenderChart(SessionChartKind.Spectrogram, session, redaction,
    new ChartRenderOptions { Width = 1920, Height = 1080, Theme = ChartTheme.Dark });   // Png or Reason
await exporter.ExportChartAsync(SessionChartKind.Association, session, path, redaction, new ChartRenderOptions(),
    new SessionChartOptions { Index = 2 });                    // index into AnalysisReport.Associations / Comparisons
```

| Format | Content |
|---|---|
| `Html` | One file without scripts, links or external requests. Prints on A4 / Letter |
| `Pdf` | The same content, paginated, text can be searched and copied |
| `Json` | Session, sensors, events and the whole analysis with all numbers (schema below) |
| `TelemetryCsv` | `time_s`, `data_origin`, one column per sensor: `GPU 1 - Power [W]` |
| `FeaturesCsv` | `time_s`, `data_origin`, levels and spectral descriptors, all third-octave bands (`band_8000hz_dbfs`) |
| `EventsCsv` | `number`, `time_s`, `data_origin`, `kind`, `event`, `text`, `set_by` |

- `ReportOptions`: language (default: that of the localizer, which is never switched), sections, paper, charts on / off,
  chart theme, time stamp and version, row limits for long tables.
- `Unavailable(format, session)` says before an export why a format makes no sense (CSV without readings, for example).
- `BuildModel(...)` returns the `ReportModel` that both HTML and PDF are rendered from: resolved, redacted plain text and PNG
  bytes. Useful for a preview.
- `ExportAsync` creates missing folders, writes to a temporary file beside the target and moves it into place at the end. On
  failure or cancellation an existing file stays as it was. I/O errors are thrown as `IOException` or
  `UnauthorizedAccessException`.
- Parts that a session lacks are named in the report. `Write` (stream) throws `ArgumentException` where `ExportAsync` returns
  a reason.

## Simulated data

The least trustworthy origin of manifest, sound source, analysis and sensors counts for the whole export. A simulated session
gets a banner, a mark on every section (HTML) or page (PDF), a tag inside every chart, "SIMULATED DATA" in every CSV row, a
`notice` in JSON and "SIMULATED" in the suggested file name. Imported sound is marked as "from a file" in the same places, except the file name.

## Redaction

`RedactionOptions` is applied by `Redactor`, which can also be used alone: `new Redactor(options, localizer).Redact(session)`
returns a copy, the input is never changed.

| Option | Effect |
|---|---|
| `HideHardwareNames` | Model names become "CPU", "GPU 1", "Drive 2", sensor ids become neutral (`gpu1/power/1`) |
| `HideDeviceNames` | The microphone becomes "Microphone", "Phone" or "Sound file" |
| `HideSystemIdentity` | No manufacturer, model, Windows version; the computer name is removed from text |
| `HideUserNames` | The account name and names found in profile paths become "[user]" |
| `HideNotes` | The notes are removed |

Hidden names are also replaced wherever they occur in text: session name, tags, event labels, findings and their arguments.
Only exact spellings are found (case does not matter); a nickname typed by the user ("my 4070") is not recognised. User and
computer name come from the running process; pass a `RedactionEnvironment` to name others.

## CSV details

RFC 4180, CRLF, UTF-8 with byte order mark, invariant numbers. No reading = empty cell, never 0. `data_origin` is
`MEASURED`, `SIMULATED DATA`, `IMPORTED` or, without hardware readings, `IMPORTED (SOUND ONLY)`. Text that a spreadsheet would run as a formula (starting with `=`, `+`, `-`, `@`)
gets a leading apostrophe.

## JSON schema `noisetrace.report`, version 1

Top level: `schema`, `schemaVersion`, `dataOrigin`, `notice`, `generator`, `generatedAt`, `language`, `redaction` (which
options were on), `session` (the redacted manifest), `sensors` (descriptor, number of readings, minimum, average, maximum),
`events`, `segments`, `analysis` (null when not analysed).

- `analysis`: `headline`, `overallConfidence`, `findings`, `toneTracks`, `associations`, `comparisons`, `map`,
  `dataQualityNotes`, `limitations`, `options`. Properties have the names of the Core records in camel case.
- Texts are objects: `{ "text": "words in the report language", "key": "analysis.tone.title", "args": ["8.2 kHz"] }`. An
  argument that is itself a text is such an object; user text has `key` null.
- Enum values are names, times are session seconds, levels dBFS. A number that is not available is null, not 0.
- Properties may be added within version 1. The version rises when one is removed or changes its meaning.

## Charts and fonts

`SessionCharts.Build` makes a `ChartSpec` (plain data with resolved labels), `ChartRenderer.RenderPng` / `Draw` draw it. Specs
can also be built by hand. Images are 64 to 8192 pixels wide and high.

Latin text uses the first installed family of Inter, Segoe UI, Arial ...; other characters are matched per run, Chinese first
against Microsoft YaHei and its counterparts on other systems. In PDFs, TrueType fonts are cut down to the characters used
(`FontSubset`), because SkiaSharp would embed the complete font: 1.5 MB instead of 25 MB for the Chinese sample. Fonts that
cannot be reduced (OpenType/CFF, variable, or not permitted by the font) are embedded whole.

## Threads

Public classes can be used from any thread. `Export...Async` work on the thread pool; `Write`, `BuildModel` and `RenderChart`
run on the calling thread and belong on a background thread.

## Limitations

- Line breaking covers Latin and Chinese / Japanese / Korean text, not scripts that need shaping (Arabic, Thai, Indic).
- The PDF has no bookmarks and no accessibility tags; charts have text alternatives in HTML only.
- The associations table shows the 12 strongest pairs by default (`MaxAssociationRows`), the timeline 200 rows.
- The map field is an interpolation between positions and is always labelled as an estimate.

## Samples

`NOISETRACE_SAMPLES=<folder>`, then `NoiseTrace.Reporting.Tests.exe -explicit only` writes every format in both languages.
