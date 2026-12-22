using NoiseTrace.Core;
using NoiseTrace.Core.Analysis;
using NoiseTrace.Core.Audio;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Sessions;

namespace NoiseTrace.Reporting.Text;

/// <summary>Facts about a session that several exports need.</summary>
internal static class SessionFacts
{
    /// <summary>
    /// The least trustworthy origin of anything in the session. One simulated part is enough to mark the whole
    /// export as simulated, so a mixed session can never pass for a measurement.
    /// </summary>
    public static DataOrigin Origin(SessionData session)
    {
        var manifest = session.Manifest;
        if (manifest.Origin == DataOrigin.Simulated || manifest.Audio.Kind == AudioSourceKind.Simulator ||
            session.Analysis?.Origin == DataOrigin.Simulated || session.Telemetry.Sensors.Any(s => s.Origin == DataOrigin.Simulated))
            return DataOrigin.Simulated;
        if (manifest.Origin == DataOrigin.Imported || session.Analysis?.Origin == DataOrigin.Imported ||
            session.Telemetry.Sensors.Any(s => s.Origin == DataOrigin.Imported))
            return DataOrigin.Imported;
        return DataOrigin.Real;
    }

    /// <summary>Key of the notice for sound from a file. Without readings it also says what cannot be concluded.</summary>
    public static string ImportedNotice(SessionManifest manifest) => manifest.IsSoundOnly ? "report.banner.sound_only" : "report.banner.imported";
}

/// <summary>
/// Reader-friendly sensor names for one session: the role in the report language ("GPU power") and, only when
/// several sensors share it, the sensor or hardware name that tells them apart. Sensors without a known role keep
/// hardware and provider name.
/// </summary>
internal sealed class SensorLabels
{
    private readonly TelemetrySeries _telemetry;
    private readonly ReportText _text;
    private readonly string[] _labels;

    public SensorLabels(TelemetrySeries telemetry, ReportText text)
    {
        _telemetry = telemetry;
        _text = text;
        var sensors = telemetry.Sensors;
        _labels = new string[sensors.Count];
        for (var i = 0; i < _labels.Length; i++)
        {
            var sensor = sensors[i];
            if (sensor.Role == SensorRole.None || !text.TryGet("hardware.role." + sensor.Role, out var role))
            {
                _labels[i] = FullName(sensor);
                continue;
            }
            var peers = sensors.Where(s => s.Role == sensor.Role).ToList();
            if (peers.Count == 1)
            {
                _labels[i] = role;
                continue;
            }
            var name = SensorName(sensor.Name);
            var detail = peers.Count(s => s.Name == sensor.Name) == 1 && name.Length > 0 ? name
                : peers.Count(s => s.HardwareName == sensor.HardwareName) == 1 && sensor.HardwareName.Length > 0 ? sensor.HardwareName
                : FullName(sensor);
            _labels[i] = role + " (" + detail + ")";
        }
    }

    public string Of(int index) => _labels[index];

    /// <summary>Label of a sensor id, or null when the session has no such sensor.</summary>
    public string? Of(string sensorId) => _telemetry.IndexOf(sensorId) is >= 0 and var index ? _labels[index] : null;

    /// <summary>Label of the sensor of an association; the name stored with the association when telemetry lacks it.</summary>
    public string Of(AssociationResult association) => Of(association.SensorId) ?? SensorName(association.SensorName);

    private string FullName(SensorDescriptor sensor)
    {
        var hardware = sensor.HardwareName?.Trim() ?? "";
        var name = SensorName(sensor.Name);
        if (hardware.Length == 0) return name.Length == 0 ? sensor.Id : name;
        if (name.Length == 0) return hardware;
        return name.Contains(hardware, StringComparison.OrdinalIgnoreCase) ? name : hardware + " " + name;
    }

    /// <summary>
    /// Translates the fixed English names of NoiseTrace's own providers ("Package power" is
    /// <c>hardware.name.package_power</c>); names reported by a driver stay as they are.
    /// </summary>
    private string SensorName(string? name)
    {
        var trimmed = name?.Trim() ?? "";
        if (trimmed.Length == 0) return "";
        return _text.TryGet("hardware.name." + trimmed.ToLowerInvariant().Replace(' ', '_'), out var translated) ? translated : trimmed;
    }
}
