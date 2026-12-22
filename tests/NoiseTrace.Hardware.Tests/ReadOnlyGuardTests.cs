using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text;
using NoiseTrace.Hardware.Windows;

namespace NoiseTrace.Hardware.Tests;

/// <summary>
/// NoiseTrace promises never to change hardware. These tests read the compiled Windows assembly, so the promise does
/// not depend on anybody reading the source.
/// </summary>
public sealed class ReadOnlyGuardTests
{
    private static List<string> References(out List<string> nativeImports)
    {
        using var stream = File.OpenRead(typeof(WindowsHardware).Assembly.Location);
        using var pe = new PEReader(stream);
        var metadata = pe.GetMetadataReader();

        string TypeName(EntityHandle handle) => handle.Kind switch
        {
            HandleKind.TypeReference => Full(metadata.GetTypeReference((TypeReferenceHandle)handle)),
            _ => handle.Kind.ToString(),
        };
        string Full(TypeReference type) => metadata.GetString(type.Namespace) + "." + metadata.GetString(type.Name);

        var references = new List<string>();
        foreach (var handle in metadata.TypeReferences) references.Add(Full(metadata.GetTypeReference(handle)));
        foreach (var handle in metadata.MemberReferences)
        {
            var member = metadata.GetMemberReference(handle);
            references.Add(TypeName(member.Parent) + "::" + metadata.GetString(member.Name));
        }

        nativeImports = [];
        foreach (var handle in metadata.MethodDefinitions)
        {
            var import = metadata.GetMethodDefinition(handle).GetImport();
            if (!import.Module.IsNil) nativeImports.Add(metadata.GetString(import.Name));
        }
        return references;
    }

    [Fact]
    public void No_control_interface_of_LibreHardwareMonitor_is_referenced()
    {
        var references = References(out _);
        // Prove that the scan sees what it should see before trusting what it does not see.
        Assert.Contains("LibreHardwareMonitor.Hardware.ISensor::get_Value", references);
        Assert.Contains("LibreHardwareMonitor.Hardware.Computer::set_IsGpuEnabled", references);

        Assert.DoesNotContain(references, r => r.StartsWith("LibreHardwareMonitor.Hardware.IControl", StringComparison.Ordinal));
        Assert.DoesNotContain(references, r => r.StartsWith("LibreHardwareMonitor.", StringComparison.Ordinal)
            && (r.EndsWith("::get_Control", StringComparison.Ordinal) || r.Contains("::SetSoftware") || r.Contains("::SetDefault")));

        // The only LibreHardwareMonitor setters in use choose which groups are read and switch off its history in memory.
        string[] allowed = ["IsGpuEnabled", "IsCpuEnabled", "IsMotherboardEnabled", "ValuesTimeWindow"];
        var setters = references.Where(r => r.StartsWith("LibreHardwareMonitor.", StringComparison.Ordinal) && r.Contains("::set_")).ToArray();
        Assert.All(setters, s => Assert.Contains(s[(s.IndexOf("::set_", StringComparison.Ordinal) + 6)..], allowed));
    }

    [Fact]
    public void Native_imports_only_read_state()
    {
        References(out var imports);
        Assert.Contains("GetSystemPowerStatus", imports);
        string[] forbidden = ["DeviceIoControl", "WriteFile", "SetSuspendState", "SetSystemPowerState", "PowerSet", "PowerWrite", "CreateService", "StartService", "NtLoadDriver", "Escape"];
        Assert.All(imports, import => Assert.DoesNotContain(forbidden, f => import.Contains(f, StringComparison.OrdinalIgnoreCase)
            && !import.StartsWith("PowerSetting", StringComparison.Ordinal)));
    }

    [Fact]
    public void Nvml_is_used_through_getters_only()
    {
        var bytes = File.ReadAllBytes(typeof(WindowsHardware).Assembly.Location);
        Assert.True(bytes.AsSpan().IndexOf(Encoding.Unicode.GetBytes("nvmlDeviceGetFanSpeed_v2")) >= 0);
        Assert.True(bytes.AsSpan().IndexOf(Encoding.Unicode.GetBytes("nvmlDeviceSet")) < 0);
        Assert.True(bytes.AsSpan().IndexOf(Encoding.Unicode.GetBytes("WinRing0")) < 0);
    }
}
