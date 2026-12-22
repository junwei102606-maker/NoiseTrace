using System.Globalization;
using NoiseTrace.Core;
using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Localization;
using NoiseTrace.Core.Sessions;
using NoiseTrace.Reporting.Charts;
using NoiseTrace.Reporting.Text;

namespace NoiseTrace.Reporting;

/// <summary>
/// Turns a session into the render-ready <see cref="ReportModel"/>: redact first, then resolve every text in the
/// report language, then draw the charts. Parts the session does not have are named as missing, never left out
/// silently. One instance builds one report.
/// </summary>
internal sealed class ReportModelBuilder
{
    private const double LayoutWidth = 680;
    private const double PixelsPerUnit = 2.5;

    private readonly SessionData _session;
    private readonly AnalysisReport? _analysis;
    private readonly RedactionOptions _redaction;
    private readonly ReportOptions _options;
    private readonly ReportText _text;
    private readonly SensorLabels _sensors;
    private readonly DataOrigin _origin;

    private ReportModelBuilder(SessionData redacted, RedactionOptions redaction, ReportOptions options, ReportText text)
    {
        _session = redacted;
        _analysis = redacted.Analysis;
        _redaction = redaction;
        _options = options;
        _text = text;
        _sensors = new SensorLabels(redacted.Telemetry, text);
        _origin = SessionFacts.Origin(redacted);
    }

    public static ReportModel Build(SessionData session, ILocalizer localizer, RedactionOptions redaction, ReportOptions options,
        RedactionEnvironment? environment, CancellationToken cancellationToken)
    {
        var text = new ReportText(localizer, options.Language);
        var redacted = new Redactor(redaction, text, environment).Redact(session);
        return new ReportModelBuilder(redacted, redaction, options, text).Build(cancellationToken);
    }

    private ReportModel Build(CancellationToken cancellationToken)
    {
        var sections = new List<ReportSection>();

        void Add(ReportSections part, string id, Func<List<ReportBlock>> blocks)
        {
            if (!_options.Sections.HasFlag(part)) return;
            cancellationToken.ThrowIfCancellationRequested();
            var content = blocks();
            if (content.Count > 0) sections.Add(new ReportSection { Id = id, Title = _text.Get("report.section." + id), Blocks = content });
        }

        Add(ReportSections.Summary, "summary", Summary);
        Add(ReportSections.Conditions, "conditions", Conditions);
        Add(ReportSections.DataQuality, "quality", Quality);
        Add(ReportSections.Overview, "overview", Overview);
        Add(ReportSections.Findings, "findings", Findings);
        Add(ReportSections.Associations, "associations", Associations);
        Add(ReportSections.Comparisons, "comparisons", Comparisons);
        Add(ReportSections.AcousticMap, "map", AcousticMap);
        Add(ReportSections.Timeline, "timeline", Timeline);
        Add(ReportSections.Methodology, "methodology", Methodology);

        var version = string.IsNullOrWhiteSpace(_options.AppVersion) ? AppInfo.Version : _options.AppVersion;
        var generated = _options.GeneratedAt ?? DateTimeOffset.Now;
        var versionText = AppInfo.Name + " " + version;
        var generatedText = _text.Format("report.generated", ReportText.DateTime(generated, !_redaction.HideSystemIdentity));
        var title = _text.Get("report.title");
        var name = _session.Manifest.Name.Trim();

        return new ReportModel
        {
            Language = _text.Language,
            Title = title,
            SessionName = name.Length > 0 ? name : _text.Get("report.unnamed"),
            AppName = AppInfo.Name,
            AppVersion = version,
            Tagline = _text.IsChinese ? AppInfo.TaglineZh : AppInfo.TaglineEn,
            GeneratedAt = generated,
            GeneratedText = generatedText,
            VersionText = versionText,
            Origin = _origin,
            OriginBanner = OriginBanner(),
            OriginMark = SessionCharts.OriginTag(_origin, _text)?.Text,
            Paper = _options.Paper,
            Sections = sections,
            Footer = [_text.Get("report.footer.local"), versionText + " \u00B7 " + generatedText],
            RunningHeader = name.Length > 0 ? title + " \u00B7 " + name : title,
            PageNumberFormat = _text.Get("report.page"),
        };
    }

    private CalloutBlock? OriginBanner() => _origin switch
    {
        DataOrigin.Simulated => new CalloutBlock(ReportTone.Simulated, _text.Get("report.chart.tag.simulated"),
            _text.Get(_session.Manifest.Origin == DataOrigin.Simulated ? "report.banner.simulated" : "report.banner.partly_simulated")),
        DataOrigin.Imported => new CalloutBlock(ReportTone.Info, _text.Get("report.chart.tag.imported"), _text.Get(SessionFacts.ImportedNotice(_session.Manifest))),
        _ => null,
    };

    // ---- summary -------------------------------------------------------------------------------------------

    private List<ReportBlock> Summary()
    {
        if (_analysis is null)
            return [new CalloutBlock(ReportTone.Info, _text.Get("report.summary.not_analysed"), _text.Get("report.missing.analysis"))];

        var blocks = new List<ReportBlock>();
        var headline = _text.Resolve(_analysis.Headline);
        if (headline.Length == 0) headline = _text.Format("report.summary.findings", _analysis.Findings.Count);
        blocks.Add(new ParagraphBlock(headline, Style: ParagraphStyle.Lead));
        // Whether the sound is unusual and how sure its source is are two questions, so they get two answers.
        if (_analysis.State != SoundState.NotAssessed)
            blocks.Add(new CalloutBlock(ReportTone.Info, _text.Term(_analysis.State), _analysis.StateReason is { } why ? _text.Resolve(why) : ""));
        blocks.Add(Level(_analysis.OverallConfidence));
        blocks.Add(new ParagraphBlock(_text.Resolve(KeyPoints.Meaning(_analysis.OverallConfidence)), Style: ParagraphStyle.Muted));
        var points = KeyPoints.Of(_analysis);
        AddList(blocks, "report.summary.why", points.Why);
        AddList(blocks, "report.summary.caution", points.Caution);
        AddList(blocks, "report.summary.next", points.Next);

        if (_analysis.Findings.Count > 1)
        {
            blocks.Add(new TableBlock
            {
                Columns =
                [
                    new(_text.Get("report.findings.column.finding"), Weight: 4),
                    new(_text.Get(_analysis.State != SoundState.NotAssessed ? "report.findings.column.state" : "report.findings.column.importance"), Weight: 1.6),
                    new(_text.Get("report.confidence"), Weight: 1.6),
                ],
                Rows =
                [
                    .. _analysis.Findings.Select(f => (IReadOnlyList<ReportCell>)
                    [
                        new ReportCell(_text.Resolve(f.Title), Strong: true),
                        f.State != SoundState.NotAssessed ? _text.Term(f.State) : _text.Term(f.Severity),
                        new ReportCell(_text.Term(f.Confidence), (int)f.Confidence),
                    ]),
                ],
            });
        }
        return blocks;
    }

    private LevelBlock Level(ConfidenceLevel confidence) =>
        new(_text.Get("report.confidence"), Math.Clamp((int)confidence, 0, 3), _text.Term(confidence));

    // ---- recording conditions ------------------------------------------------------------------------------

    private List<ReportBlock> Conditions()
    {
        var manifest = _session.Manifest;
        var audio = manifest.Audio;
        var rows = new List<ReportKeyValue>();

        void Row(string key, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value)) rows.Add(new ReportKeyValue(_text.Get("report.conditions." + key), value.Trim()));
        }

        // When the sound of a file was recorded is not known, only when it was read.
        if (manifest.CreatedUtc != default) Row(manifest.Kind == SessionKind.ImportedAudio ? "imported" : "recorded", ReportText.DateTime(manifest.CreatedUtc.ToLocalTime(), !_redaction.HideSystemIdentity));
        Row("kind", _text.Term(manifest.Kind));
        Row("duration", _text.Duration(manifest.DurationSeconds));
        if (_origin != DataOrigin.Real) Row("origin", _text.Term(_origin));
        Row("source", string.IsNullOrWhiteSpace(audio.DeviceName) ? _text.Get("report.source." + audio.Kind)
            : audio.Kind == AudioSourceKind.PhoneProbe ? audio.DeviceName + " (" + _text.Get("report.source.PhoneProbe") + ")"
            : audio.DeviceName);
        Row("sample_rate", audio.SampleRate > 0 ? ReportText.Number(audio.SampleRate / 1000.0, "0.###") + " kHz" : ReportText.Missing);
        Row("format", audio.Format);
        if (audio.Kind is AudioSourceKind.Microphone or AudioSourceKind.PhoneProbe || audio.RawMode != Tristate.Unknown)
            Row("processing", _text.Get("report.processing." + audio.RawMode));
        if (audio.SystemEffects != Tristate.Unknown) Row("effects", _text.Get("report.effects." + audio.SystemEffects));
        if (audio.EndpointVolume is { } volume && float.IsFinite(volume)) Row("volume", ReportText.Number(volume * 100, "0") + " %");
        if (manifest.AverageLevelDb is { } average) Row("average_level", _text.Dbfs(average));
        if (manifest.PeakLevelDb is { } peak) Row("peak_level", _text.Dbfs(peak));
        Row("audio_saved", _text.Get(manifest.HasAudio ? "report.conditions.audio_saved.yes" : "report.conditions.audio_saved.no"));

        if (manifest.Machine is { } machine)
        {
            Row("cpu", machine.CpuName);
            Row("gpu", _text.Join(machine.GpuNames.Where(g => !string.IsNullOrWhiteSpace(g))));
            Row("board", machine.MotherboardName);
            if (machine.TotalMemoryMegabytes is > 0 and var memory) Row("memory", ReportText.Number(memory / 1024.0, "0.#") + " GB");
            Row("system", string.Join(' ', new[] { machine.SystemManufacturer, machine.SystemModel }.Where(s => !string.IsNullOrWhiteSpace(s))));
            Row("os", machine.OsDescription);
            if (machine.IsVirtualMachine) Row("virtual", _text.Get("report.yes"));
        }
        else
        {
            Row("machine", _text.Get("report.missing.machine"));
        }

        var sensorCount = _session.Telemetry.Count == 0 ? 0 : _session.Telemetry.Sensors.Count;
        Row("sensors", sensorCount == 0
            ? _text.Get("report.missing.telemetry")
            : manifest.TelemetryIntervalSeconds > 0
                ? _text.Format("report.conditions.sensors.value", sensorCount, ReportText.Number(manifest.TelemetryIntervalSeconds, "0.##"))
                : sensorCount.ToString(CultureInfo.InvariantCulture));
        Row("notes", manifest.Notes);
        Row("hidden", HiddenParts());
        return [new KeyValueBlock(rows)];
    }

    /// <summary>What was removed before export, so a reader does not take a gap for a measurement problem.</summary>
    private string HiddenParts()
    {
        var parts = new List<string>();
        if (_redaction.HideHardwareNames) parts.Add(_text.Get("report.hidden.hardware"));
        if (_redaction.HideDeviceNames) parts.Add(_text.Get("report.hidden.devices"));
        if (_redaction.HideSystemIdentity) parts.Add(_text.Get("report.hidden.system"));
        if (_redaction.HideUserNames) parts.Add(_text.Get("report.hidden.users"));
        if (_redaction.HideNotes) parts.Add(_text.Get("report.hidden.notes"));
        return _text.Join(parts);
    }

    // ---- data quality --------------------------------------------------------------------------------------

    private List<ReportBlock> Quality()
    {
        var notes = new List<string>();
        if (_session.Manifest.State != SessionState.Complete) notes.Add(_text.Get("report.quality.state." + _session.Manifest.State));
        notes.AddRange(Resolve(_session.Manifest.Remarks));
        if (_analysis is not null) notes.AddRange(Resolve(_analysis.DataQualityNotes));
        else AddMeasuredProblems(notes);

        if (_session.Features is not { Count: > 0 }) notes.Add(_text.Get("report.missing.features"));
        if (_session.Spectrogram is not { Columns: > 0 }) notes.Add(_text.Get("report.missing.spectrogram"));
        if (_session.Telemetry.Count == 0 || _session.Telemetry.Sensors.Count == 0)
        {
            if (_analysis is null) notes.Add(_text.Get("report.missing.telemetry.effect")); // the analysis says so itself
        }
        else if (MissingReadings() is { Count: > 0 } missing) notes.Add(_text.Format("report.quality.no_readings", _text.Join(missing)));

        if (notes.Count > 0) return [new ListBlock(null, Distinct(notes))];
        return [new ParagraphBlock(_text.Get(_analysis is null ? "report.quality.not_checked" : "report.quality.none"))];
    }

    /// <summary>Without an analysis report the two facts that can be read straight from the features are stated here.</summary>
    private void AddMeasuredProblems(List<string> notes)
    {
        if (_session.Features is not { Count: > 0 } features) return;
        var gaps = features.Discontinuity.Count(lost => lost);
        if (gaps > 0) notes.Add(_text.Format("report.quality.gaps", gaps));
        var clipped = features.ClipFraction.Count(f => f > 0);
        if (clipped > 0)
            notes.Add(_text.Format("report.quality.clipping", ReportText.Number(Math.Max(0.1, 100.0 * clipped / features.Count), "0.#")));
    }

    private List<string> MissingReadings()
    {
        var telemetry = _session.Telemetry;
        var names = new List<string>();
        for (var i = 0; i < telemetry.Sensors.Count; i++)
            if (i >= telemetry.Values.Length || !telemetry.Values[i].Any(float.IsFinite)) names.Add(_sensors.Of(i));
        return names;
    }

    // ---- overview charts -----------------------------------------------------------------------------------

    private List<ReportBlock> Overview()
    {
        if (!_options.IncludeCharts) return [];
        var blocks = new List<ReportBlock>();
        var markers = SessionCharts.Markers(_session);

        if (SessionCharts.Spectrogram(_session, _text, markers) is { } spectrogram)
        {
            var data = spectrogram.Data;
            blocks.Add(Chart("spectrogram", spectrogram, 320, Sentences(_text.Get("report.caption.spectrogram"), markers.Count > 0 ? _text.Get("report.caption.events") : null),
                _text.Format("report.alt.spectrogram", ReportText.Hz(data.MinHz), ReportText.Hz(data.MaxHz), _text.Duration(_session.Manifest.DurationSeconds), markers.Count)));
        }
        if (SessionCharts.Timeline(_session, _text, markers) is { } timeline)
        {
            var names = timeline.Panels.SelectMany(p => p.Series).Select(s => s.Label);
            blocks.Add(Chart("timeline", timeline, 180 + 95 * (timeline.Panels.Count - 1), _text.Get(_session.Telemetry.Count > 0 ? "report.caption.timeline" : "report.caption.timeline.sound"),
                _text.Format("report.alt.timeline", _text.Join(names))));
        }
        if (SessionCharts.AverageSpectrum(_session, _text) is { } spectrum)
        {
            var loudest = LoudestBand(spectrum);
            blocks.Add(Chart("spectrum", spectrum, 290, _text.Get("report.caption.spectrum"), _text.Format("report.alt.spectrum",
                ReportText.Hz(SpectrumBarsChart.NominalCentre(spectrum.CenterHz[loudest])), _text.Dbfs(spectrum.LevelsA[loudest]))));
        }
        if (SessionCharts.ToneTracks(_session, _text, markers, out var omitted) is { } tones)
        {
            var caption = Sentences(_text.Get("report.caption.tones"),
                omitted > 0 ? _text.Format("report.caption.tones.omitted", tones.Tracks.Count, tones.Tracks.Count + omitted) : null);
            blocks.Add(Chart("tones", tones, 300, caption, _text.Format("report.alt.tones", _text.Join(tones.Tracks.Select(t => t.Label).Distinct()))));
        }
        if (blocks.Count == 0) blocks.Add(new ParagraphBlock(_text.Get("report.missing.charts"), Style: ParagraphStyle.Muted));
        return blocks;
    }

    private string Sentences(string first, string? second) => second is null ? first : first + (_text.IsChinese ? "" : " ") + second;

    private static int LoudestBand(SpectrumBarsChartSpec spectrum)
    {
        var best = 0;
        for (var i = 1; i < spectrum.LevelsA.Length; i++)
            if (float.IsFinite(spectrum.LevelsA[i]) && !(spectrum.LevelsA[best] >= spectrum.LevelsA[i])) best = i;
        return best;
    }

    private ChartBlock Chart(string id, ChartSpec spec, double layoutHeight, string caption, string altText)
    {
        var render = new ChartRenderOptions
        {
            Width = (int)(LayoutWidth * PixelsPerUnit),
            Height = (int)(layoutHeight * PixelsPerUnit),
            Scale = PixelsPerUnit,
            Theme = _options.ChartTheme,
        };
        return new ChartBlock
        {
            Id = id,
            Caption = caption,
            AltText = altText,
            Png = ChartRenderer.RenderPng(spec, render),
            PixelWidth = render.Width,
            PixelHeight = render.Height,
        };
    }

    // ---- findings ------------------------------------------------------------------------------------------

    private List<ReportBlock> Findings()
    {
        if (_analysis is null) // the summary has already said so
            return _options.Sections.HasFlag(ReportSections.Summary) ? [] : [new ParagraphBlock(_text.Get("report.missing.analysis"), Style: ParagraphStyle.Muted)];
        if (_analysis.Findings.Count == 0) return [new ParagraphBlock(_text.Get("report.findings.none"))];

        var blocks = new List<ReportBlock>();
        foreach (var finding in _analysis.Findings)
        {
            blocks.Add(new HeadingBlock(_text.Resolve(finding.Title), _text.Term(finding.Severity), finding.Severity switch
            {
                FindingSeverity.Severe => ReportTone.Critical,
                FindingSeverity.Attention => ReportTone.Attention,
                FindingSeverity.Notice => ReportTone.Notice,
                _ => ReportTone.Neutral,
            }));
            blocks.Add(new ParagraphBlock(FindingFacts(finding), Style: ParagraphStyle.Muted));
            blocks.Add(new ParagraphBlock(_text.Resolve(finding.Summary), _text.Get("report.findings.observed")));
            if (finding.Interpretation is { IsEmpty: false } interpretation)
                blocks.Add(new ParagraphBlock(_text.Resolve(interpretation), _text.Get("report.findings.meaning")));
            blocks.Add(Level(finding.Confidence));

            if (finding.Evidence.Count > 0)
            {
                var graded = finding.Evidence.Any(e => e.Support is not null);
                List<ReportColumn> columns = [new(_text.Get("report.findings.evidence"), Weight: 2), new(_text.Get("report.findings.column.value"), Weight: graded ? 2 : 3.2)];
                if (graded) columns.Add(new ReportColumn(_text.Get("report.findings.column.support"), Weight: 1.2));
                blocks.Add(new TableBlock
                {
                    Columns = columns,
                    Rows =
                    [
                        .. finding.Evidence.Select(e => (IReadOnlyList<ReportCell>)
                            [_text.Resolve(e.Label), _text.Resolve(e.Value), .. graded ? [e.Support is { } support ? Support(support) : ""] : (ReportCell[])[]]),
                    ],
                });
            }
            if (finding.PossibleSources.Count > 0)
            {
                blocks.Add(new TableBlock
                {
                    Columns = [new(_text.Get("report.findings.sources"), Weight: 2), new(_text.Get("report.findings.column.support"), Weight: 1.2), new(_text.Get("report.findings.column.reasons"), Weight: 3.6)],
                    Rows =
                    [
                        .. finding.PossibleSources.Select(s => (IReadOnlyList<ReportCell>)
                            [new ReportCell(_text.Term(s.Source), Strong: true), Support(s.Support), Reasons(s)]),
                    ],
                });
            }
            AddList(blocks, "report.findings.not_excluded", finding.NotExcluded);
            AddList(blocks, "report.findings.next_steps", finding.NextSteps);
            AddList(blocks, "report.findings.limitations", finding.Limitations);
        }
        return blocks;
    }

    /// <summary>"Steady tone · 8.2 kHz · from 0:12 · 1 min 20 s".</summary>
    private string FindingFacts(Finding finding)
    {
        var parts = new List<string> { _text.Term(finding.Kind) };
        if (finding.FrequencyHz is { } hz && double.IsFinite(hz)) parts.Add(ReportText.Hz(hz));
        if (finding.StartTime is { } start && double.IsFinite(start)) parts.Add(_text.Format("report.findings.from", ReportText.Clock(start)));
        if (finding.DurationSeconds is { } duration && double.IsFinite(duration)) parts.Add(_text.Duration(duration));
        return string.Join(" \u00B7 ", parts);
    }

    private ReportCell Support(SupportLevel support) => new(_text.Term(support), Math.Clamp((int)support, 0, 3));

    private string Reasons(SourceHypothesis source)
    {
        var lines = Resolve(source.Reasons);
        lines.AddRange(source.Against.Select(a => _text.Format("report.findings.against", _text.Resolve(a))));
        return lines.Count == 0 ? ReportText.Missing : string.Join('\n', lines);
    }

    private void AddList(List<ReportBlock> blocks, string labelKey, IReadOnlyList<LocalizedText> items)
    {
        var lines = Distinct(Resolve(items));
        if (lines.Count > 0) blocks.Add(new ListBlock(_text.Get(labelKey), lines));
    }

    private List<string> Resolve(IReadOnlyList<LocalizedText> texts) => [.. texts.Select(_text.Resolve).Where(t => t.Length > 0)];

    private static List<string> Distinct(List<string> items) => [.. items.Distinct(StringComparer.Ordinal)];

    // ---- associations --------------------------------------------------------------------------------------

    private List<ReportBlock> Associations()
    {
        if (_analysis is null) return [];
        if (_analysis.Associations.Count == 0)
            return [new ParagraphBlock(_text.Get(_session.Telemetry.Count == 0 ? "report.missing.telemetry.effect" : "report.associations.empty"))];

        var blocks = new List<ReportBlock> { new ParagraphBlock(_text.Get("report.associations.intro")) };
        var tested = _analysis.Associations
            .Where(a => a.Strength != AssociationStrength.NotAssessable)
            .OrderByDescending(a => a.Strength)
            .ThenByDescending(a => Correlation(a) is var r && double.IsFinite(r) ? Math.Abs(r) : 0)
            .ToList();
        var untested = UntestedRows();

        if (tested.Count > 0)
        {
            blocks.Add(new TableBlock
            {
                Columns =
                [
                    new(_text.Get("report.associations.column.sound"), Weight: 1.5),
                    new(_text.Get("report.associations.column.reading"), Weight: 1.5),
                    new(_text.Get("report.associations.column.result"), Weight: 2.6),
                    new(_text.Get("report.associations.column.spearman"), ColumnAlign.Right, 1.4),
                    new(_text.Get("report.associations.column.lag"), ColumnAlign.Right, 0.8),
                    new(_text.Get("report.associations.column.samples"), ColumnAlign.Right, 0.95),
                    new(_text.Get("report.associations.column.p"), ColumnAlign.Right, 0.95),
                ],
                Rows = [.. tested.Take(_options.MaxAssociationRows).Select(AssociationRow)],
            });
            AddOmitted(blocks, "report.associations.more", tested.Count - _options.MaxAssociationRows);
            blocks.Add(new ParagraphBlock(_text.Get("report.associations.p_note"), Style: ParagraphStyle.Muted));
        }

        if (untested.Count > 0)
        {
            blocks.Add(new TableBlock
            {
                Caption = _text.Get("report.associations.untested"),
                Columns =
                [
                    new(_text.Get("report.associations.column.sound"), Weight: 2.4),
                    new(_text.Get("report.associations.column.reading"), Weight: 1.5),
                    new(_text.Get("report.associations.column.reason"), Weight: 2.4),
                ],
                Rows = [.. untested.Take(_options.MaxAssociationRows)],
            });
            AddOmitted(blocks, "report.associations.more", untested.Count - _options.MaxAssociationRows);
        }

        if (!_options.IncludeCharts) return blocks;
        var drawn = 0;
        var drawnSensors = new HashSet<string>();
        // Several sounds often follow the same reading; one chart per reading says it, for the sound the findings are about.
        foreach (var association in tested.Where(a => a.Strength >= AssociationStrength.Weak).OrderByDescending(a => a.Strength).ThenBy(FindingRank))
        {
            if (drawn >= _options.MaxAssociationCharts) break;
            if (drawnSensors.Contains(association.SensorId) || SessionCharts.Association(_session, association, _text) is not { } spec) continue;
            drawnSensors.Add(association.SensorId);
            drawn++;
            var feature = _text.Resolve(association.FeatureLabel);
            var sensor = _sensors.Of(association);
            blocks.Add(Chart("association-" + drawn.ToString(CultureInfo.InvariantCulture), spec, 270,
                _text.Format("report.caption.association", feature, sensor),
                _text.Format("report.alt.association", feature, sensor, _text.Term(association.Strength))));
        }
        return blocks;
    }

    /// <summary>Position of the first finding about the tone of an association; after all findings when there is none.</summary>
    private int FindingRank(AssociationResult a)
    {
        var findings = _analysis!.Findings;
        var colon = a.FeatureId.IndexOf(':');
        if (colon < 0 || !double.TryParse(a.FeatureId[(colon + 1)..], NumberStyles.Float, CultureInfo.InvariantCulture, out var hz)) return findings.Count;
        for (var i = 0; i < findings.Count; i++)
            if (findings[i].FrequencyHz is > 0 and var f && Math.Abs(f / hz - 1) < 0.01) return i;
        return findings.Count;
    }

    /// <summary>
    /// What could not be tested, one row per cause: sounds that could not be tested against anything, then each
    /// reading with the sounds it could not be tested against.
    /// </summary>
    private List<IReadOnlyList<ReportCell>> UntestedRows()
    {
        var untestable = new List<AssociationResult>();
        var remaining = new List<AssociationResult>();
        foreach (var sound in _analysis!.Associations.GroupBy(a => a.FeatureId))
        {
            var missing = sound.Where(a => a.Strength == AssociationStrength.NotAssessable).ToList();
            if (missing.Count > 1 && missing.Count == sound.Count() && missing.TrueForAll(a => a.Reason == missing[0].Reason))
                untestable.Add(missing[0]);
            else remaining.AddRange(missing);
        }

        string Sounds(IEnumerable<AssociationResult> group) => _text.Join(group.Select(a => _text.Resolve(a.FeatureLabel)));
        var rows = untestable.GroupBy(a => a.Reason).Select(g => (IReadOnlyList<ReportCell>)
            [Sounds(g), _text.Get("report.associations.all_readings"), UntestedReason(g.First())]).ToList();
        rows.AddRange(remaining.GroupBy(a => (a.SensorId, a.Reason)).Select(g => (IReadOnlyList<ReportCell>)
            [Sounds(g), _sensors.Of(g.First()), UntestedReason(g.First())]));
        return rows;
    }

    private static double Correlation(AssociationResult a) => double.IsFinite(a.LagSpearman) ? a.LagSpearman : a.Spearman;

    private string UntestedReason(AssociationResult a)
    {
        var reason = _text.Term(a.Reason);
        return reason.Length > 0 ? reason : _text.Term(a.Strength);
    }

    private IReadOnlyList<ReportCell> AssociationRow(AssociationResult a)
    {
        var interval = double.IsFinite(a.SpearmanLow) && double.IsFinite(a.SpearmanHigh)
            ? _text.Format("report.range", ReportText.Signed(a.SpearmanLow, "0.00"), ReportText.Signed(a.SpearmanHigh, "0.00"))
            : null;
        return
        [
            new ReportCell(_text.Resolve(a.FeatureLabel), Strong: true),
            _sensors.Of(a),
            new ReportCell(_text.Term(a.Strength), Math.Clamp((int)a.Strength, 0, 3), Detail: AssociationDetail(a)),
            new ReportCell(ReportText.Signed(Correlation(a), "0.00"), Detail: interval),
            double.IsFinite(a.LagSeconds) ? _text.Format("report.unit.duration_s", ReportText.Signed(a.LagSeconds)) : ReportText.Missing,
            ReportText.Number(a.EffectiveSampleCount, "0"),
            SessionCharts.FormatP(a.AdjustedPValue),
        ];
    }

    /// <summary>The same plain-language remarks the application shows next to an association.</summary>
    private string? AssociationDetail(AssociationResult a)
    {
        var parts = new List<string>();
        if (a.Transitions > 0) parts.Add(_text.Format("report.associations.transitions", a.ConsistentTransitions, a.Transitions));
        if (double.IsFinite(a.EventDelta) && a.Strength > AssociationStrength.None)
        {
            var unit = _text.Get(a.FeatureId.StartsWith("tonefreq:", StringComparison.Ordinal) ? "report.unit.hz" : "report.unit.db");
            parts.Add(double.IsFinite(a.EventDeltaLow) && double.IsFinite(a.EventDeltaHigh)
                ? _text.Format("report.associations.delta_range", ReportText.Signed(a.EventDelta), unit, ReportText.Signed(a.EventDeltaLow), ReportText.Signed(a.EventDeltaHigh))
                : ReportText.Signed(a.EventDelta) + " " + unit);
        }
        IEnumerable<string> group = a.GroupSensorIds.Count > 0 ? a.GroupSensorIds : a.ConfoundedWithSensorId is { Length: > 0 } other ? [other] : [];
        var peers = group.Where(id => id != a.SensorId).Select(id => _sensors.Of(id) ?? id).Distinct().ToList();
        if (peers.Count > 0) parts.Add(_text.Format("report.associations.group", _text.Join(peers)));
        if (a.SlowDriftOnly) parts.Add(_text.Get("report.associations.drift"));
        return parts.Count == 0 ? null : string.Join(" \u00B7 ", parts);
    }

    private void AddOmitted(List<ReportBlock> blocks, string key, int omitted)
    {
        if (omitted > 0) blocks.Add(new ParagraphBlock(_text.Format(key, omitted), Style: ParagraphStyle.Muted));
    }

    // ---- comparisons ---------------------------------------------------------------------------------------

    private List<ReportBlock> Comparisons()
    {
        var blocks = new List<ReportBlock>();
        if (_analysis is null) return blocks;
        for (var index = 0; index < _analysis.Comparisons.Count; index++)
        {
            var c = _analysis.Comparisons[index];
            var labelA = _text.Resolve(c.LabelA);
            var labelB = _text.Resolve(c.LabelB);
            blocks.Add(new HeadingBlock(_text.Format("report.comparisons.title", labelA, labelB)));

            var change = _text.DeltaDb(c.BroadbandDeltaDb);
            if (double.IsFinite(c.BroadbandDeltaDb) && double.IsFinite(c.BroadbandDeltaLowDb) && double.IsFinite(c.BroadbandDeltaHighDb))
                change = _text.Format("report.comparisons.change.value", change, ReportText.Signed(c.BroadbandDeltaLowDb), ReportText.Signed(c.BroadbandDeltaHighDb));
            blocks.Add(new KeyValueBlock(
            [
                new(_text.Get("report.comparisons.change"), change),
                new(_text.Format("report.comparisons.condition", "A", labelA), _text.Format("report.comparisons.measured", c.RepeatsA, _text.Duration(c.SecondsA))),
                new(_text.Format("report.comparisons.condition", "B", labelB), _text.Format("report.comparisons.measured", c.RepeatsB, _text.Duration(c.SecondsB))),
                new(_text.Get("report.comparisons.agreement"), _text.Get(c.ConsistentAcrossRepeats switch
                {
                    true => "report.comparisons.consistent",
                    false => "report.comparisons.inconsistent",
                    null => "report.comparisons.single",
                })),
            ]));
            blocks.Add(Level(c.Confidence));

            if (_options.IncludeCharts && SessionCharts.Comparison(_session, c, _text) is { } spec)
            {
                blocks.Add(Chart("comparison-" + (index + 1).ToString(CultureInfo.InvariantCulture), spec, 400,
                    _text.Format("report.caption.comparison", labelA, labelB),
                    _text.Format("report.alt.comparison", labelA, labelB, change)));
            }
            if (c.Tones.Count > 0)
            {
                blocks.Add(LevelTable(_text.Get("report.comparisons.tones"), _text.Get("report.comparisons.column.tone"), c.Tones.Select(t =>
                    (ReportText.Hz(t.FrequencyHz), t.LevelADb, t.LevelBDb,
                        t.OnlyInB ? _text.Get("report.comparisons.new_tone") : t.OnlyInA ? _text.Get("report.comparisons.gone_tone") : _text.DeltaDb(t.DeltaDb)))));
            }
            var notable = c.Bands.Where(b => b.Notable).ToList();
            if (notable.Count > 0)
            {
                blocks.Add(LevelTable(_text.Get("report.comparisons.bands"), _text.Get("report.comparisons.column.band"), notable.Select(b =>
                    (ReportText.Hz(SpectrumBarsChart.NominalCentre(b.CenterHz)), b.LevelADb, b.LevelBDb, _text.DeltaDb(b.DeltaDb)))));
            }
            var notes = Distinct(Resolve(c.Notes));
            if (notes.Count > 0) blocks.Add(new ListBlock(null, notes));
        }
        return blocks;
    }

    private TableBlock LevelTable(string caption, string firstColumn, IEnumerable<(string Name, float A, float B, string Change)> rows) => new()
    {
        Caption = caption,
        Columns = [new(firstColumn, Weight: 1.4), new("A", ColumnAlign.Right), new("B", ColumnAlign.Right), new(_text.Get("report.comparisons.column.change"), ColumnAlign.Right, 1.2)],
        Rows = [.. rows.Select(r => (IReadOnlyList<ReportCell>)[new ReportCell(r.Name, Strong: true), _text.Dbfs(r.A), _text.Dbfs(r.B), r.Change])],
    };

    // ---- acoustic map --------------------------------------------------------------------------------------

    private List<ReportBlock> AcousticMap()
    {
        var blocks = new List<ReportBlock>();
        var result = _analysis?.Map;
        if (result is null && _session.Map is not { Positions.Count: > 0 }) return blocks;

        if (result is not null)
        {
            blocks.Add(new ParagraphBlock(MapTarget(result)));
            blocks.Add(Level(result.Confidence));
        }
        else
        {
            blocks.Add(new ParagraphBlock(_text.Get("report.chart.map.not_analysed"), Style: ParagraphStyle.Muted));
        }

        if (_options.IncludeCharts && SessionCharts.Map(_session, _text) is { } spec)
        {
            var loudest = spec.Points.Where(p => p.Rank == 1).Select(p => p.Label).FirstOrDefault();
            blocks.Add(Chart("map", spec, 400, _text.Get(result is null ? "report.caption.map_positions" : "report.caption.map"),
                loudest is null ? _text.Format("report.alt.map_positions", spec.Points.Count) : _text.Format("report.alt.map", spec.Points.Count, loudest)));
        }

        if (result is { Points.Count: > 0 })
        {
            blocks.Add(new TableBlock
            {
                Columns =
                [
                    new(_text.Get("report.map.column.rank"), ColumnAlign.Right, 0.6),
                    new(_text.Get("report.map.column.position"), Weight: 2.2),
                    new(_text.Get("report.map.column.level"), ColumnAlign.Right, 1.2),
                    new(_text.Get("report.map.column.relative"), ColumnAlign.Right, 1.3),
                    new(_text.Get("report.map.column.overall"), ColumnAlign.Right, 1.2),
                    new(_text.Get("report.map.column.time"), ColumnAlign.Right, 0.9),
                ],
                Rows =
                [
                    .. result.Points.OrderBy(p => p.Rank <= 0 ? int.MaxValue : p.Rank).Select(p => (IReadOnlyList<ReportCell>)
                    [
                        p.Rank > 0 ? p.Rank.ToString(CultureInfo.InvariantCulture) : ReportText.Missing,
                        new ReportCell(_text.Resolve(p.Label), Strong: true, Detail: p.Notes.Count == 0 ? null : string.Join(' ', Resolve(p.Notes))),
                        _text.Dbfs(p.TargetLevelDb),
                        _text.DeltaDb(p.RelativeDb),
                        _text.Dbfs(p.BroadbandDb),
                        _text.Duration(p.Seconds),
                    ]),
                ],
            });
            var warnings = Distinct(Resolve(result.Warnings));
            if (warnings.Count > 0) blocks.Add(new ListBlock(null, warnings));
        }
        if (_session.Map?.DistanceNote is { Length: > 0 } note) blocks.Add(new ParagraphBlock(note, _text.Get("report.map.distance")));
        return blocks;
    }

    private string MapTarget(MapResult map)
    {
        var target = map.TargetHz is { } hz ? ReportText.Hz(hz)
            : map.TargetLowHz is { } low && map.TargetHighHz is { } high ? _text.Format("report.range", ReportText.Hz(low), ReportText.Hz(high))
            : _text.Get("report.map.overall");
        return _text.Format("report.map.target", target, ReportText.Number(map.SpreadDb));
    }

    // ---- timeline ------------------------------------------------------------------------------------------

    private List<ReportBlock> Timeline()
    {
        var blocks = new List<ReportBlock>();
        var events = SessionCharts.OrderedEvents(_session);
        if (events.Count > 0)
        {
            blocks.Add(new TableBlock
            {
                Columns =
                [
                    new(_text.Get("report.timeline.column.number"), ColumnAlign.Right, 0.45),
                    new(_text.Get("report.timeline.column.time"), ColumnAlign.Right, 0.8),
                    new(_text.Get("report.timeline.column.event"), Weight: 2),
                    new(_text.Get("report.timeline.column.note"), Weight: 3),
                    new(_text.Get("report.timeline.column.origin"), Weight: 1.2),
                ],
                Rows =
                [
                    .. events.Take(_options.MaxTimelineRows).Select((e, i) => (IReadOnlyList<ReportCell>)
                    [
                        (i + 1).ToString(CultureInfo.InvariantCulture),
                        ReportText.Clock(e.Time, tenths: true),
                        new ReportCell(_text.Term(e.Kind), Strong: true),
                        e.Label?.Trim() ?? "",
                        _text.Get("report.timeline.origin." + e.Origin),
                    ]),
                ],
            });
            AddOmitted(blocks, "report.timeline.more", events.Count - _options.MaxTimelineRows);
        }

        var segments = _session.Segments.OrderBy(s => s.Start).ToList();
        if (segments.Count > 0)
        {
            blocks.Add(new TableBlock
            {
                Caption = _text.Get("report.timeline.segments"),
                Columns =
                [
                    new(_text.Get("report.timeline.column.start"), ColumnAlign.Right, 0.8),
                    new(_text.Get("report.timeline.column.end"), ColumnAlign.Right, 0.8),
                    new(_text.Get("report.timeline.column.situation"), Weight: 4),
                    new(_text.Get("report.timeline.column.repeat"), ColumnAlign.Right),
                ],
                Rows =
                [
                    .. segments.Take(_options.MaxTimelineRows).Select(s => (IReadOnlyList<ReportCell>)
                    [
                        ReportText.Clock(s.Start, tenths: true), ReportText.Clock(s.End, tenths: true),
                        new ReportCell(_text.Resolve(s.Label), Strong: true), s.Repeat.ToString(CultureInfo.InvariantCulture),
                    ]),
                ],
            });
            AddOmitted(blocks, "report.timeline.more", segments.Count - _options.MaxTimelineRows);
        }
        if (blocks.Count == 0) blocks.Add(new ParagraphBlock(_text.Get("report.timeline.empty"), Style: ParagraphStyle.Muted));
        return blocks;
    }

    // ---- methodology ---------------------------------------------------------------------------------------

    private List<ReportBlock> Methodology()
    {
        var method = new List<string> { _text.Get("report.method.level") };
        if (_session.Features?.Config is { } config)
        {
            method.Add(_text.Format("report.method.windows", ReportText.Number(config.FftSize / (double)config.SampleRate, "0.##"),
                ReportText.Number(config.FrameRate, "0.#"), ReportText.Number(config.BinHz, "0.#")));
            method.Add(_text.Get("report.method.tones"));
        }
        if (_session.Telemetry.Count > 0) method.Add(_text.Get("report.method.associations"));
        if (_analysis?.Map is not null) method.Add(_text.Get("report.method.map"));

        // The analysis brings the standing limitations of its results; the report adds how to take its own statements.
        var limits = new List<string>();
        if (_analysis is not null)
        {
            limits.AddRange(Resolve(_analysis.Limitations));
            if (limits.Count == 0) limits.Add(_text.Get("report.limits.cause"));
            limits.Add(_text.Get("report.limits.sources"));
        }
        limits.Add(_text.Get("report.limits.safety"));
        return [new ListBlock(_text.Get("report.method.title"), method), new ListBlock(_text.Get("report.limits.title"), Distinct(limits))];
    }
}
