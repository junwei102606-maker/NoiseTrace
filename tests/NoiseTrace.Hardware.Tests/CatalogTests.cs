using System.Text.RegularExpressions;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Core.Localization;
using NoiseTrace.Hardware.Windows;

namespace NoiseTrace.Hardware.Tests;

public sealed class CatalogTests
{
    [Theory]
    [InlineData("GPU Hot Spot", "lhm/gpu0/temperature/gpu-hot-spot")]
    [InlineData("  Fan #2 ", "lhm/gpu0/temperature/fan-2")]
    [InlineData("温度", "lhm/gpu0/temperature")]
    [InlineData(null, "lhm/gpu0/temperature")]
    public void Ids_are_stable_ascii_paths(string? name, string expected) =>
        Assert.Equal(expected, SensorId.Create("LHM", HardwareKind.Gpu, 0, SensorKind.Temperature, name));

    [Fact]
    public void Duplicate_ids_get_numbered_and_the_first_keeps_its_name()
    {
        List<string> ids = ["a", "b", "a", "a-2", "a"];
        Assert.Equal(3, SensorId.MakeUnique(ids));
        Assert.Equal(["a", "b", "a-2", "a-2-2", "a-3"], ids);
    }

    [Fact]
    public void Natural_ordering_compares_numbers_by_value()
    {
        string[] names = ["Fan #10", "fan #2", "Fan #1", "CPU Fan", "Fan #02"];
        Array.Sort(names, SensorOrdering.CompareNatural);
        Assert.Equal(["CPU Fan", "Fan #1", "Fan #02", "fan #2", "Fan #10"], names);
    }

    [Fact]
    public void Display_order_groups_by_device_and_puts_primary_readings_first()
    {
        SensorDescriptor[] sensors =
        [
            Make.Sensor("disk", HardwareKind.Storage, SensorKind.Load, SensorRole.DiskActivity),
            Make.Sensor("gpu1-load", HardwareKind.Gpu, SensorKind.Load, SensorRole.GpuLoad, 1),
            Make.Sensor("gpu0-volt", HardwareKind.Gpu, SensorKind.Voltage),
            Make.Sensor("gpu0-power", HardwareKind.Gpu, SensorKind.Power, SensorRole.GpuPower),
            Make.Sensor("gpu0-load", HardwareKind.Gpu, SensorKind.Load, SensorRole.GpuLoad),
            Make.Sensor("cpu", HardwareKind.Cpu, SensorKind.Temperature, SensorRole.CpuTemperature),
        ];
        Assert.Equal(["cpu", "gpu0-load", "gpu0-power", "gpu0-volt", "gpu1-load", "disk"],
            SensorOrdering.DisplayOrder(sensors).Select(i => sensors[i].Id));
    }

    [Theory]
    [InlineData("CPU Fan", SensorRole.CpuFanRpm)]
    [InlineData("CPU Optional Fan", SensorRole.CpuFanRpm)]
    [InlineData("CPU_FAN1", SensorRole.CpuFanRpm)]
    [InlineData("AIO Pump", SensorRole.PumpRpm)]
    [InlineData("CPU Pump Fan", SensorRole.PumpRpm)]
    [InlineData("System Fan #5 / Pump", SensorRole.PumpRpm)]
    [InlineData("Chassis Fan #3", SensorRole.CaseFanRpm)]
    [InlineData("Fan #1", SensorRole.CaseFanRpm)]
    [InlineData("Radiogram Fan", SensorRole.CaseFanRpm)]
    [InlineData(null, SensorRole.CaseFanRpm)]
    public void Fan_roles_follow_the_documented_rules(string? name, SensorRole expected) =>
        Assert.Equal(expected, SensorRoles.InferFanRole(name));

    [Theory]
    [InlineData(HardwareKind.Cpu, SensorKind.Temperature, "Core #3", SensorRole.None)]
    [InlineData(HardwareKind.Cpu, SensorKind.Temperature, "CPU Package", SensorRole.CpuTemperature)]
    [InlineData(HardwareKind.Gpu, SensorKind.Temperature, "GPU Hot Spot", SensorRole.GpuHotSpotTemperature)]
    [InlineData(HardwareKind.Gpu, SensorKind.Load, "GPU Memory Controller", SensorRole.None)]
    [InlineData(HardwareKind.Motherboard, SensorKind.Temperature, "VRM MOS", SensorRole.None)]
    [InlineData(HardwareKind.Motherboard, SensorKind.Temperature, "System", SensorRole.MotherboardTemperature)]
    [InlineData(HardwareKind.Memory, SensorKind.Load, "Virtual Memory", SensorRole.None)]
    public void Generic_inference_only_names_primary_readings(HardwareKind hardware, SensorKind kind, string name, SensorRole expected) =>
        Assert.Equal(expected, SensorRoles.Infer(hardware, kind, name));

    [Fact]
    public void Every_inferred_role_has_the_kind_it_requires()
    {
        string?[] names = [null, "CPU Package", "GPU Core", "GPU Memory Used", "Total", "System", "Hot Spot", "Pump", "Effective"];
        foreach (var hardware in Enum.GetValues<HardwareKind>())
            foreach (var kind in Enum.GetValues<SensorKind>())
                foreach (var name in names)
                {
                    var role = SensorRoles.Infer(hardware, kind, name);
                    if (role != SensorRole.None) Assert.Equal(kind, SensorRoles.ExpectedKind(role));
                }
    }

    [Fact]
    public void Details_round_trip_through_the_localizer()
    {
        var text = new JsonLocalizer("en").RegisterAssembly(typeof(HardwareMonitor).Assembly);
        Assert.Equal("The last reading failed: Access is denied",
            text.Resolve(HardwareText.Detail(DetailCode.Create(HardwareText.PollFailed, "Access is\tdenied"))));
        Assert.Equal("plain text", text.Resolve(HardwareText.Detail("plain text")));
        Assert.Equal("", text.Resolve(HardwareText.Detail(null)));
    }

    [Fact]
    public void Both_languages_contain_every_key()
    {
        var text = new JsonLocalizer("en").RegisterAssembly(typeof(HardwareMonitor).Assembly).RegisterAssembly(typeof(WindowsHardware).Assembly);
        var english = text.Keys("en").Order().ToArray();
        var chinese = text.Keys("zh-CN").Order().ToArray();
        Assert.Equal(english, chinese);
        foreach (var key in HardwareText.RequiredKeys().Concat(WindowsText.RequiredKeys())) Assert.Contains(key, english);

        // The same placeholders in both languages, whatever their order.
        var other = new JsonLocalizer("zh-CN").RegisterAssembly(typeof(HardwareMonitor).Assembly).RegisterAssembly(typeof(WindowsHardware).Assembly);
        foreach (var key in english) Assert.Equal(Placeholders(text.Get(key)), Placeholders(other.Get(key)));

        static string[] Placeholders(string value) => [.. Regex.Matches(value, @"\{\d[^}]*\}").Select(m => m.Value).Order()];
    }
}
