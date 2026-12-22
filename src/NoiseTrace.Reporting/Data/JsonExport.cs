using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using NoiseTrace.Core;
using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Localization;
using NoiseTrace.Core.Sessions;
using NoiseTrace.Reporting.Text;

namespace NoiseTrace.Reporting.Data;

/// <summary>
/// The analysis as JSON (schema <see cref="Schema"/>, documented in README.md). Property names are stable; readers
/// must ignore properties they do not know, and <see cref="SchemaVersion"/> only changes when one is removed or
/// changes its meaning. Enum values are their names, times are session seconds, levels are dBFS, and a number that
/// is not available is null.
/// </summary>
internal static class JsonExport
{
    public const string Schema = "noisetrace.report";
    public const int SchemaVersion = 1;

    public static void Write(SessionData redacted, RedactionOptions redaction, ReportText text, string version, DateTimeOffset generatedAt, Stream output)
    {
        // Relaxed escaping keeps Chinese readable. The file is never embedded in HTML.
        using var json = new Utf8JsonWriter(output, new JsonWriterOptions { Indented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        new Writer(json, text).Root(redacted, redaction, version, generatedAt);
    }

    private sealed class Writer(Utf8JsonWriter json, ReportText text)
    {
        public void Root(SessionData session, RedactionOptions redaction, string version, DateTimeOffset generatedAt)
        {
            var origin = SessionFacts.Origin(session);
            json.WriteStartObject();
            json.WriteString("schema", Schema);
            json.WriteNumber("schemaVersion", SchemaVersion);
            json.WriteString("dataOrigin", origin.ToString());
            String("notice", origin switch
            {
                DataOrigin.Simulated => text.Get("report.chart.tag.simulated") + ": " +
                                        text.Get(session.Manifest.Origin == DataOrigin.Simulated ? "report.banner.simulated" : "report.banner.partly_simulated"),
                DataOrigin.Imported => text.Get("report.chart.tag.imported") + ": " + text.Get(SessionFacts.ImportedNotice(session.Manifest)),
                _ => null,
            });
            json.WriteString("generator", AppInfo.Name + " " + version);
            json.WriteString("generatedAt", redaction.HideSystemIdentity ? generatedAt.ToUniversalTime() : generatedAt); // the zone tells where the PC stands
            json.WriteString("language", text.Language);
            json.WriteStartObject("redaction");
            json.WriteBoolean("hardwareNames", redaction.HideHardwareNames);
            json.WriteBoolean("deviceNames", redaction.HideDeviceNames);
            json.WriteBoolean("systemIdentity", redaction.HideSystemIdentity);
            json.WriteBoolean("userNames", redaction.HideUserNames);
            json.WriteBoolean("notes", redaction.HideNotes);
            json.WriteEndObject();

            Session(session.Manifest);
            Array("sensors", Enumerable.Range(0, session.Telemetry.Sensors.Count), i => Sensor(session.Telemetry, i));
            Array("events", session.Events.OrderBy(e => e.Time), e =>
            {
                Number("time", e.Time);
                json.WriteString("kind", e.Kind.ToString());
                json.WriteString("name", text.Term(e.Kind));
                json.WriteString("origin", e.Origin.ToString());
                String("label", e.Label);
            });
            Array("segments", session.Segments.OrderBy(s => s.Start), s =>
            {
                Number("start", s.Start);
                Number("end", s.End);
                json.WriteString("condition", s.Condition);
                Text("label", s.Label);
                json.WriteNumber("repeat", s.Repeat);
                String("positionId", s.PositionId);
            });

            if (session.Analysis is { } analysis) Analysis(analysis);
            else json.WriteNull("analysis");
            json.WriteEndObject();
        }

        private void Session(SessionManifest m)
        {
            json.WriteStartObject("session");
            json.WriteString("id", m.Id);
            json.WriteString("name", m.Name);
            json.WriteString("notes", m.Notes);
            json.WriteString("createdUtc", m.CreatedUtc);
            Number("durationSeconds", m.DurationSeconds);
            json.WriteString("kind", m.Kind.ToString());
            String("guidedTestId", m.GuidedTestId);
            json.WriteString("state", m.State.ToString());
            json.WriteString("origin", m.Origin.ToString());
            json.WriteString("appVersion", m.AppVersion);
            json.WriteStartObject("audio");
            json.WriteString("deviceName", m.Audio.DeviceName);
            json.WriteString("sourceKind", m.Audio.Kind.ToString());
            json.WriteNumber("sampleRate", m.Audio.SampleRate);
            json.WriteString("format", m.Audio.Format);
            json.WriteString("rawMode", m.Audio.RawMode.ToString());
            json.WriteString("systemEffects", m.Audio.SystemEffects.ToString());
            Number("endpointVolume", m.Audio.EndpointVolume);
            json.WriteEndObject();
            json.WriteBoolean("hasAudio", m.HasAudio);
            Number("averageLevelDb", m.AverageLevelDb);
            Number("peakLevelDb", m.PeakLevelDb);
            Number("telemetryIntervalSeconds", m.TelemetryIntervalSeconds);
            if (m.Machine is { } machine)
            {
                json.WriteStartObject("machine");
                String("cpu", machine.CpuName);
                Strings("gpus", machine.GpuNames);
                String("motherboard", machine.MotherboardName);
                String("systemManufacturer", machine.SystemManufacturer);
                String("systemModel", machine.SystemModel);
                String("os", machine.OsDescription);
                Number("memoryMegabytes", machine.TotalMemoryMegabytes);
                json.WriteBoolean("hasBattery", machine.HasBattery);
                json.WriteBoolean("isVirtualMachine", machine.IsVirtualMachine);
                json.WriteEndObject();
            }
            else
            {
                json.WriteNull("machine");
            }
            Strings("tags", m.Tags);
            Strings("remarks", m.Remarks.Select(text.Resolve));
            json.WriteEndObject();
        }

        private void Sensor(TelemetrySeries telemetry, int index)
        {
            var s = telemetry.Sensors[index];
            json.WriteString("id", s.Id);
            json.WriteString("hardware", s.Hardware.ToString());
            json.WriteString("hardwareName", s.HardwareName);
            json.WriteString("kind", s.Kind.ToString());
            json.WriteString("role", s.Role.ToString());
            json.WriteString("name", s.Name);
            json.WriteString("unit", s.Unit);
            json.WriteString("provider", s.Provider);
            json.WriteString("origin", s.Origin.ToString());
            Number("averagingWindowSeconds", s.AveragingWindowSeconds);

            var values = index < telemetry.Values.Length ? telemetry.Values[index].Where(float.IsFinite).ToList() : [];
            json.WriteNumber("readings", values.Count);
            Number("minimum", values.Count == 0 ? null : values.Min());
            Number("average", values.Count == 0 ? null : values.Average(v => (double)v));
            Number("maximum", values.Count == 0 ? null : values.Max());
        }

        private void Analysis(AnalysisReport a)
        {
            json.WriteStartObject("analysis");
            json.WriteNumber("version", a.Version);
            json.WriteString("generatedUtc", a.GeneratedUtc);
            json.WriteString("appVersion", a.AppVersion);
            json.WriteString("origin", a.Origin.ToString());
            Number("analysedStart", a.AnalysedStart);
            Number("analysedEnd", a.AnalysedEnd);
            json.WriteStartObject("options");
            Number("startTime", a.Options.StartTime);
            Number("endTime", a.Options.EndTime);
            json.WriteStartObject("fanBladeCounts");
            foreach (var (id, blades) in a.Options.FanBladeCounts.OrderBy(b => b.Key, StringComparer.Ordinal)) json.WriteNumber(id, blades);
            json.WriteEndObject();
            Number("defaultFanBladeCount", a.Options.DefaultFanBladeCount);
            Number("mainsFrequencyHz", a.Options.MainsFrequencyHz);
            Number("targetHz", a.Options.TargetHz);
            Number("bandLowHz", a.Options.BandLowHz);
            Number("bandHighHz", a.Options.BandHighHz);
            json.WriteNumber("seed", a.Options.Seed);
            json.WriteEndObject();
            Text("headline", a.Headline);
            json.WriteString("overallConfidence", a.OverallConfidence.ToString());
            json.WriteString("soundState", a.State.ToString());
            Array("findings", a.Findings, Finding);
            Array("toneTracks", a.ToneTracks, ToneTrack);
            Array("associations", a.Associations, Association);
            Array("comparisons", a.Comparisons, Comparison);
            if (a.Map is { } map) Map(map);
            else json.WriteNull("map");
            Texts("dataQualityNotes", a.DataQualityNotes);
            Texts("limitations", a.Limitations);
            json.WriteEndObject();
        }

        private void Finding(Finding f)
        {
            json.WriteString("id", f.Id);
            json.WriteString("kind", f.Kind.ToString());
            json.WriteString("severity", f.Severity.ToString());
            json.WriteString("confidence", f.Confidence.ToString());
            Text("title", f.Title);
            Text("summary", f.Summary);
            if (f.Interpretation is { } interpretation) Text("interpretation", interpretation);
            else json.WriteNull("interpretation");
            Number("frequencyHz", f.FrequencyHz);
            Number("startTime", f.StartTime);
            Number("durationSeconds", f.DurationSeconds);
            Array("evidence", f.Evidence, e =>
            {
                Text("label", e.Label);
                Text("value", e.Value);
                String("support", e.Support?.ToString());
            });
            Array("possibleSources", f.PossibleSources, s =>
            {
                json.WriteString("source", s.Source.ToString());
                json.WriteString("name", text.Term(s.Source));
                json.WriteString("support", s.Support.ToString());
                Texts("reasons", s.Reasons);
                Texts("against", s.Against);
            });
            Texts("notExcluded", f.NotExcluded);
            Texts("nextSteps", f.NextSteps);
            Texts("limitations", f.Limitations);
            json.WriteStartArray("toneTrackIds");
            foreach (var id in f.ToneTrackIds) json.WriteNumberValue(id);
            json.WriteEndArray();
            json.WriteStartObject("metrics");
            foreach (var (key, value) in f.Metrics.OrderBy(m => m.Key, StringComparer.Ordinal)) Number(key, value);
            json.WriteEndObject();
        }

        private void ToneTrack(ToneTrack t)
        {
            json.WriteNumber("id", t.Id);
            Number("startTime", t.StartTime);
            Number("endTime", t.EndTime);
            Number("medianHz", t.MedianHz);
            Number("minHz", t.MinHz);
            Number("maxHz", t.MaxHz);
            Number("spreadCents", t.SpreadCents);
            Number("driftHzPerSecond", t.DriftHzPerSecond);
            Number("medianLevelDb", t.MedianLevelDb);
            Number("maxLevelDb", t.MaxLevelDb);
            Number("medianProminenceDb", t.MedianProminenceDb);
            Number("coverage", t.Coverage);
            json.WriteNumber("harmonicGroup", t.HarmonicGroup);
            json.WriteNumber("harmonicNumber", t.HarmonicNumber);
            Numbers("times", t.Times);
            Numbers("hz", t.Hz.Select(v => (double)v));
            Numbers("levelDb", t.LevelDb.Select(v => (double)v));
        }

        private void Association(AssociationResult a)
        {
            json.WriteString("featureId", a.FeatureId);
            Text("feature", a.FeatureLabel);
            json.WriteString("sensorId", a.SensorId);
            json.WriteString("sensorRole", a.Role.ToString());
            json.WriteString("sensorName", a.SensorName);
            json.WriteString("sensorUnit", a.SensorUnit);
            json.WriteString("strength", a.Strength.ToString());
            json.WriteString("reason", a.Reason.ToString());
            json.WriteNumber("sampleCount", a.SampleCount);
            Number("effectiveSampleCount", a.EffectiveSampleCount);
            Number("pearson", a.Pearson);
            Number("spearman", a.Spearman);
            Number("lagSeconds", a.LagSeconds);
            Number("lagSpearman", a.LagSpearman);
            Number("spearmanLow", a.SpearmanLow);
            Number("spearmanHigh", a.SpearmanHigh);
            Number("partialSpearman", a.PartialSpearman);
            Number("pValue", a.PValue);
            Number("adjustedPValue", a.AdjustedPValue);
            json.WriteBoolean("significant", a.Significant);
            Number("sensorRange", a.SensorRange);
            Number("featureRange", a.FeatureRange);
            Number("slope", a.Slope);
            String("confoundedWithSensorId", a.ConfoundedWithSensorId);
            Strings("groupSensorIds", a.GroupSensorIds);
            json.WriteBoolean("slowDriftOnly", a.SlowDriftOnly);
            json.WriteNumber("transitions", a.Transitions);
            json.WriteNumber("consistentTransitions", a.ConsistentTransitions);
            Number("eventDelta", a.EventDelta);
            Number("eventDeltaLow", a.EventDeltaLow);
            Number("eventDeltaHigh", a.EventDeltaHigh);
            Number("eventPValue", a.EventPValue);
            Number("eventThreshold", a.EventThreshold);
        }

        private void Comparison(ConditionComparison c)
        {
            json.WriteString("conditionA", c.ConditionA);
            json.WriteString("conditionB", c.ConditionB);
            Text("labelA", c.LabelA);
            Text("labelB", c.LabelB);
            json.WriteNumber("repeatsA", c.RepeatsA);
            json.WriteNumber("repeatsB", c.RepeatsB);
            Number("secondsA", c.SecondsA);
            Number("secondsB", c.SecondsB);
            Number("broadbandDeltaDb", c.BroadbandDeltaDb);
            Number("broadbandDeltaLowDb", c.BroadbandDeltaLowDb);
            Number("broadbandDeltaHighDb", c.BroadbandDeltaHighDb);
            if (c.ConsistentAcrossRepeats is { } consistent) json.WriteBoolean("consistentAcrossRepeats", consistent);
            else json.WriteNull("consistentAcrossRepeats");
            json.WriteString("confidence", c.Confidence.ToString());
            Array("bands", c.Bands, b =>
            {
                Number("centerHz", b.CenterHz);
                Number("levelADb", b.LevelADb);
                Number("levelBDb", b.LevelBDb);
                Number("deltaDb", b.DeltaDb);
                json.WriteBoolean("notable", b.Notable);
            });
            Array("tones", c.Tones, t =>
            {
                Number("frequencyHz", t.FrequencyHz);
                Number("levelADb", t.LevelADb);
                Number("levelBDb", t.LevelBDb);
                Number("deltaDb", t.DeltaDb);
                json.WriteBoolean("onlyInA", t.OnlyInA);
                json.WriteBoolean("onlyInB", t.OnlyInB);
            });
            Texts("notes", c.Notes);
        }

        private void Map(MapResult map)
        {
            json.WriteStartObject("map");
            json.WriteString("layoutId", map.LayoutId);
            Number("targetHz", map.TargetHz);
            Number("targetLowHz", map.TargetLowHz);
            Number("targetHighHz", map.TargetHighHz);
            Number("spreadDb", map.SpreadDb);
            json.WriteString("confidence", map.Confidence.ToString());
            Array("points", map.Points, p =>
            {
                json.WriteString("positionId", p.PositionId);
                Text("label", p.Label);
                Number("x", p.X);
                Number("y", p.Y);
                Number("targetLevelDb", p.TargetLevelDb);
                Number("broadbandDb", p.BroadbandDb);
                Number("relativeDb", p.RelativeDb);
                json.WriteNumber("rank", p.Rank);
                Number("seconds", p.Seconds);
                Numbers("bandDb", p.BandDb.Select(v => (double)v));
                Texts("notes", p.Notes);
            });
            Texts("warnings", map.Warnings);
            json.WriteEndObject();
        }

        // ---- values ----

        private void Array<T>(string name, IEnumerable<T> items, Action<T> properties)
        {
            json.WriteStartArray(name);
            foreach (var item in items)
            {
                json.WriteStartObject();
                properties(item);
                json.WriteEndObject();
            }
            json.WriteEndArray();
        }

        private void String(string name, string? value)
        {
            if (value is null) json.WriteNull(name);
            else json.WriteString(name, value);
        }

        private void Strings(string name, IEnumerable<string> values)
        {
            json.WriteStartArray(name);
            foreach (var value in values) json.WriteStringValue(value);
            json.WriteEndArray();
        }

        private void Number(string name, double? value)
        {
            json.WritePropertyName(name);
            NumberValue(value);
        }

        private void NumberValue(double? value)
        {
            if (value is not { } v || !double.IsFinite(v))
            {
                json.WriteNullValue();
                return;
            }
            // Seven digits hold everything a float or a measurement contains; more would only be rounding noise.
            json.WriteRawValue(v.ToString(Math.Abs(v) < 1e7 ? "G7" : "R", CultureInfo.InvariantCulture));
        }

        private void Numbers(string name, IEnumerable<double> values)
        {
            json.WriteStartArray(name);
            foreach (var value in values) NumberValue(value);
            json.WriteEndArray();
        }

        private void Texts(string name, IReadOnlyList<LocalizedText> texts)
        {
            json.WriteStartArray(name);
            foreach (var item in texts) TextValue(item);
            json.WriteEndArray();
        }

        private void Text(string name, LocalizedText value)
        {
            json.WritePropertyName(name);
            TextValue(value);
        }

        /// <summary>The words in the report language plus the language-neutral key and arguments they were made from.</summary>
        private void TextValue(LocalizedText value)
        {
            json.WriteStartObject();
            json.WriteString("text", text.Resolve(value));
            String("key", value.IsLiteral || value.IsEmpty ? null : value.Key);
            json.WriteStartArray("args");
            foreach (var arg in value.Args)
            {
                if (LocalizedText.ParseArgument(arg) is { } nested) TextValue(nested);
                else json.WriteStringValue(arg);
            }
            json.WriteEndArray();
            json.WriteEndObject();
        }
    }
}
