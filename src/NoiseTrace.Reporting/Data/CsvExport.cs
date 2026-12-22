using System.Globalization;
using System.Text;
using NoiseTrace.Core;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Sessions;
using NoiseTrace.Reporting.Charts;
using NoiseTrace.Reporting.Text;

namespace NoiseTrace.Reporting.Data;

/// <summary>
/// CSV files: RFC 4180 quoting, CRLF, comma, invariant numbers, UTF-8 with byte order mark (so that Excel reads
/// Chinese text correctly). A value that could not be measured is an empty cell. Every row carries the origin of the
/// data in its second or third column, so simulated rows stay recognisable when they are copied elsewhere.
/// </summary>
internal static class CsvExport
{
    public static readonly Encoding Encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);

    private const string TimeFormat = "0.######";

    /// <summary>Label of the <c>data_origin</c> column. Not localised: scripts filter on it.</summary>
    public static string OriginLabel(SessionData session) => SessionFacts.Origin(session) switch
    {
        DataOrigin.Simulated => "SIMULATED DATA",
        DataOrigin.Imported => session.Manifest.IsSoundOnly ? "IMPORTED (SOUND ONLY)" : "IMPORTED",
        _ => "MEASURED",
    };

    /// <summary>time_s, data_origin, then one column per sensor with its unit.</summary>
    public static void Telemetry(SessionData redacted, TextWriter output)
    {
        var telemetry = redacted.Telemetry;
        var origin = OriginLabel(redacted);
        var csv = new Writer(output);
        csv.Number("time_s").Number("data_origin");
        foreach (var header in SensorHeaders(telemetry.Sensors)) csv.Text(header);
        csv.EndRow();
        for (var i = 0; i < telemetry.Count; i++)
        {
            csv.Number(telemetry.Time[i].ToString(TimeFormat, CultureInfo.InvariantCulture)).Number(origin);
            for (var s = 0; s < telemetry.Sensors.Count; s++)
                csv.Value(s < telemetry.Values.Length && i < telemetry.Values[s].Length ? telemetry.Values[s][i] : float.NaN);
            csv.EndRow();
        }
    }

    /// <summary>"GPU 1 - Power [W]"; repeated names get a number so that every column is unique.</summary>
    internal static IReadOnlyList<string> SensorHeaders(IReadOnlyList<SensorDescriptor> sensors)
    {
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var headers = new List<string>(sensors.Count);
        foreach (var sensor in sensors)
        {
            var name = string.IsNullOrWhiteSpace(sensor.HardwareName) ? sensor.Name : sensor.HardwareName + " - " + sensor.Name;
            var unit = sensor.Unit.Length > 0 ? sensor.Unit : sensor.Kind == SensorKind.State ? "0/1" : "";
            if (unit.Length > 0) unit = " [" + unit + "]";
            var header = name + unit;
            for (var n = 2; !used.Add(header); n++) header = name + " #" + n.ToString(CultureInfo.InvariantCulture) + unit;
            headers.Add(header);
        }
        return headers;
    }

    /// <summary>One row per analysis window: levels, spectral descriptors and all third-octave bands.</summary>
    public static void Features(SessionData redacted, TextWriter output)
    {
        var f = redacted.Features ?? throw new ArgumentException("The session has no features.", nameof(redacted));
        var origin = OriginLabel(redacted);
        var csv = new Writer(output);
        foreach (var name in (string[])["time_s", "data_origin", "rms_dbfs", "peak_dbfs", "clip_fraction", "noise_floor_dbfs_per_bin", "centroid_hz", "flatness", "flux_db", "kurtosis", "discontinuity"])
            csv.Number(name);
        var bands = Math.Min(f.Config.Bands.Count, f.BandDb.Length);
        for (var b = 0; b < bands; b++)
            csv.Number("band_" + SpectrumBarsChart.NominalCentre(f.Config.Bands[b].CenterHz).ToString("0.##", CultureInfo.InvariantCulture) + "hz_dbfs");
        csv.EndRow();

        for (var i = 0; i < f.Count; i++)
        {
            csv.Number(f.Time[i].ToString(TimeFormat, CultureInfo.InvariantCulture)).Number(origin);
            csv.Value(At(f.RmsDb, i)).Value(At(f.PeakDb, i)).Value(At(f.ClipFraction, i)).Value(At(f.NoiseFloorDb, i))
                .Value(At(f.CentroidHz, i)).Value(At(f.Flatness, i)).Value(At(f.FluxDb, i)).Value(At(f.Kurtosis, i));
            csv.Number(i < f.Discontinuity.Length && f.Discontinuity[i] ? "1" : "0");
            for (var b = 0; b < bands; b++) csv.Value(At(f.BandDb[b], i));
            csv.EndRow();
        }
    }

    private static float At(float[] values, int index) => index < values.Length ? values[index] : float.NaN;

    /// <summary>Marks on the timeline, numbered as in the report and in the charts.</summary>
    public static void Events(SessionData redacted, ReportText text, TextWriter output)
    {
        var origin = OriginLabel(redacted);
        var csv = new Writer(output);
        foreach (var name in (string[])["number", "time_s", "data_origin", "kind", "event", "text", "set_by"]) csv.Number(name);
        csv.EndRow();
        var events = SessionCharts.OrderedEvents(redacted);
        for (var i = 0; i < events.Count; i++)
        {
            var e = events[i];
            csv.Number((i + 1).ToString(CultureInfo.InvariantCulture)).Number(e.Time.ToString(TimeFormat, CultureInfo.InvariantCulture)).Number(origin);
            csv.Number(e.Kind.ToString()).Text(text.Term(e.Kind)).Text(e.Label ?? "").Number(e.Origin.ToString());
            csv.EndRow();
        }
    }

    internal sealed class Writer(TextWriter output)
    {
        private bool _first = true;

        /// <summary>A number or a fixed identifier: written as it is.</summary>
        public Writer Number(string value)
        {
            if (!_first) output.Write(',');
            _first = false;
            output.Write(value);
            return this;
        }

        public Writer Value(float value) =>
            Number(float.IsFinite(value) ? value.ToString(CultureInfo.InvariantCulture) : "");

        /// <summary>
        /// Free text, quoted when necessary. Text that a spreadsheet would run as a formula ("=...", "+...", "-...",
        /// "@...") gets a leading apostrophe: labels can come from recordings made by other people.
        /// </summary>
        public Writer Text(string value)
        {
            if (value.Length > 0 && value[0] is '=' or '+' or '-' or '@' or '\t' or '\r') value = "'" + value;
            if (value.AsSpan().IndexOfAny("\",\r\n") >= 0 || value.StartsWith(' ') || value.EndsWith(' '))
                value = "\"" + value.Replace("\"", "\"\"") + "\"";
            return Number(value);
        }

        public void EndRow()
        {
            output.Write("\r\n");
            _first = true;
        }
    }
}
