using System.Buffers.Binary;
using LibreHardwareMonitor.Hardware;
using NoiseTrace.Core.Hardware;
using NoiseTrace.Hardware.Windows;
using static NoiseTrace.Hardware.Windows.Interop.NativeMethods;

namespace NoiseTrace.Hardware.Tests;

public sealed class WindowsMappingTests
{
    // ------------------------------------------------------------------ LibreHardwareMonitor

    [Theory]
    [InlineData(HardwareType.GpuNvidia, SensorType.Temperature, "GPU Core", SensorKind.Temperature, SensorRole.GpuTemperature)]
    [InlineData(HardwareType.GpuNvidia, SensorType.Temperature, "GPU Memory Junction", SensorKind.Temperature, SensorRole.GpuMemoryTemperature)]
    [InlineData(HardwareType.GpuAmd, SensorType.Temperature, "GPU Hot Spot", SensorKind.Temperature, SensorRole.GpuHotSpotTemperature)]
    [InlineData(HardwareType.GpuAmd, SensorType.Temperature, "GPU VR VDDC", SensorKind.Temperature, SensorRole.None)]
    [InlineData(HardwareType.GpuNvidia, SensorType.Power, "GPU Package", SensorKind.Power, SensorRole.GpuPower)]
    [InlineData(HardwareType.GpuNvidia, SensorType.Clock, "GPU Core", SensorKind.Clock, SensorRole.GpuCoreClock)]
    [InlineData(HardwareType.GpuIntel, SensorType.Clock, "GPU Memory", SensorKind.Clock, SensorRole.GpuMemoryClock)]
    [InlineData(HardwareType.GpuNvidia, SensorType.Fan, "GPU Fan 2", SensorKind.FanRpm, SensorRole.GpuFanRpm)]
    [InlineData(HardwareType.GpuNvidia, SensorType.Load, "GPU Core", SensorKind.Load, SensorRole.GpuLoad)]
    [InlineData(HardwareType.GpuNvidia, SensorType.Load, "GPU Memory", SensorKind.Load, SensorRole.GpuMemoryLoad)]
    [InlineData(HardwareType.GpuAmd, SensorType.Load, "GPU Memory", SensorKind.Load, SensorRole.None)]
    [InlineData(HardwareType.GpuNvidia, SensorType.SmallData, "GPU Memory Used", SensorKind.DataMegabytes, SensorRole.GpuMemoryUsed)]
    [InlineData(HardwareType.GpuAmd, SensorType.Factor, "Fullscreen FPS", SensorKind.FrameRate, SensorRole.FrameRate)]
    [InlineData(HardwareType.Cpu, SensorType.Temperature, "CPU Package", SensorKind.Temperature, SensorRole.CpuTemperature)]
    [InlineData(HardwareType.Cpu, SensorType.Temperature, "Core (Tctl/Tdie)", SensorKind.Temperature, SensorRole.CpuTemperature)]
    [InlineData(HardwareType.Cpu, SensorType.Power, "Package", SensorKind.Power, SensorRole.CpuPower)]
    [InlineData(HardwareType.Cpu, SensorType.Power, "CPU Platform", SensorKind.Power, SensorRole.SystemPower)]
    [InlineData(HardwareType.SuperIO, SensorType.Fan, "CPU Fan", SensorKind.FanRpm, SensorRole.CpuFanRpm)]
    [InlineData(HardwareType.SuperIO, SensorType.Fan, "System Fan #1", SensorKind.FanRpm, SensorRole.CaseFanRpm)]
    [InlineData(HardwareType.SuperIO, SensorType.Fan, "AIO Pump", SensorKind.FanRpm, SensorRole.PumpRpm)]
    [InlineData(HardwareType.SuperIO, SensorType.Temperature, "System", SensorKind.Temperature, SensorRole.MotherboardTemperature)]
    [InlineData(HardwareType.SuperIO, SensorType.Temperature, "VRM MOS", SensorKind.Temperature, SensorRole.None)]
    public void Sensors_are_mapped(HardwareType hardware, SensorType type, string name, SensorKind kind, SensorRole role)
    {
        var mapping = LhmSensorMap.Map(hardware, type, name);
        Assert.NotNull(mapping);
        Assert.Equal((kind, role), (mapping.Value.Kind, mapping.Value.Role));
        if (role != SensorRole.None) Assert.Equal(kind, SensorRoles.ExpectedKind(role));
    }

    [Theory]
    [InlineData(HardwareType.Cpu, SensorType.Temperature, "P-Core #1 Distance to TjMax")]
    [InlineData(HardwareType.Cpu, SensorType.Temperature, "CPU Core #4")]
    [InlineData(HardwareType.Cpu, SensorType.Load, "CPU Total")]
    [InlineData(HardwareType.GpuNvidia, SensorType.Load, "GPU Power")]
    [InlineData(HardwareType.GpuNvidia, SensorType.Load, "D3D 3D")]
    [InlineData(HardwareType.GpuNvidia, SensorType.SmallData, "GPU Memory Total")]
    [InlineData(HardwareType.SuperIO, SensorType.Temperature, "#Unused #1")]
    [InlineData(HardwareType.Storage, SensorType.Temperature, "Temperature")]
    public void Meaningless_or_duplicate_sensors_are_left_out(HardwareType hardware, SensorType type, string name) =>
        Assert.Null(LhmSensorMap.Map(hardware, type, name));

    [Fact]
    public void Control_sensors_are_never_published()
    {
        foreach (var hardware in Enum.GetValues<HardwareType>())
            foreach (var name in (string[])["GPU Fan", "GPU Fan 1", "CPU Fan", "Fan #1", "GPU Core"])
                Assert.Null(LhmSensorMap.Map(hardware, SensorType.Control, name));
    }

    [Fact]
    public void Only_the_preferred_sensor_keeps_an_exclusive_role_but_every_fan_keeps_its_role()
    {
        (SensorType Type, string Name)[] sensors =
        [
            (SensorType.Power, "GPU Core"), (SensorType.Power, "GPU PPT"), (SensorType.Power, "GPU Package"),
            (SensorType.Fan, "GPU Fan 1"), (SensorType.Fan, "GPU Fan 2"),
        ];
        var roles = LhmSensorMap.ResolveRoles([.. sensors.Select(s => LhmSensorMap.Map(HardwareType.GpuAmd, s.Type, s.Name)!.Value)]);
        Assert.Equal([SensorRole.None, SensorRole.None, SensorRole.GpuPower, SensorRole.GpuFanRpm, SensorRole.GpuFanRpm], roles);
    }

    [Theory]
    [InlineData(SensorKind.Temperature, 0f, float.NaN)]
    [InlineData(SensorKind.Temperature, 255f, float.NaN)]
    [InlineData(SensorKind.Temperature, 45.5f, 45.5f)]
    [InlineData(SensorKind.Power, 0f, float.NaN)]
    [InlineData(SensorKind.Clock, 0f, float.NaN)]
    [InlineData(SensorKind.FanRpm, 0f, 0f)]
    [InlineData(SensorKind.FanRpm, -1f, float.NaN)]
    [InlineData(SensorKind.Load, 0f, 0f)]
    [InlineData(SensorKind.Load, 104f, 100f)]
    [InlineData(SensorKind.FrameRate, -1f, float.NaN)]
    [InlineData(SensorKind.Load, float.NaN, float.NaN)]
    [InlineData(SensorKind.Load, null, float.NaN)]
    public void Silent_failures_of_the_library_become_NaN(SensorKind kind, float? raw, float expected) =>
        Assert.Equal(expected, LhmSensorMap.Normalise(kind, raw));

    [Fact]
    public void Nvidia_power_window_depends_on_the_generation()
    {
        Assert.Null(LhmSensorMap.NvidiaPowerWindowSeconds(0x1E07)); // RTX 2080 Ti
        Assert.Equal(1.0, LhmSensorMap.NvidiaPowerWindowSeconds(0x2204)); // RTX 3090
        Assert.Equal(1.0, LhmSensorMap.NvidiaPowerWindowSeconds(0x2C02)); // RTX 5080
    }

    // ------------------------------------------------------------------ driver gate

    [Theory]
    [InlineData(false, PawnIoState.NotInstalled, false, false, UnavailableReason.NeedsDriver)]
    [InlineData(true, PawnIoState.NotInstalled, false, false, UnavailableReason.NeedsDriver)]
    [InlineData(false, PawnIoState.InstalledNotElevated, false, false, UnavailableReason.NeedsElevation)]
    [InlineData(false, PawnIoState.Ready, false, false, UnavailableReason.NeedsElevation)]
    [InlineData(true, PawnIoState.Blocked, false, false, UnavailableReason.DriverBlocked)]
    [InlineData(true, PawnIoState.Ready, true, false, UnavailableReason.VirtualMachine)]
    [InlineData(true, PawnIoState.Ready, false, true, default(UnavailableReason))]
    public void Driver_sensors_need_elevation_and_the_driver(bool elevated, PawnIoState state, bool vm, bool open, UnavailableReason reason)
    {
        var gate = DriverGate.Evaluate(elevated, new PawnIoStatus(state, "2.2.0", 5), vm);
        Assert.Equal(open, gate.IsOpen);
        if (!open) Assert.Equal(reason, gate.Reason);
    }

    // ------------------------------------------------------------------ graphics adapters

    private static GpuAdapter Adapter(string name, uint vendor, uint device, uint subsystem, long luid, ulong gigabytes) =>
        new(name, vendor, device, subsystem, luid, gigabytes << 30);

    [Fact]
    public void Adapter_order_is_independent_of_the_enumeration_order_and_identical_cards_stay_apart()
    {
        var integrated = Adapter("Intel(R) UHD Graphics 770", 0x8086, 0xA780, 1, 3, 0);
        var first = Adapter("NVIDIA GeForce RTX 3090", 0x10DE, 0x2204, 7, 10, 24);
        var second = first with { Luid = 20 };
        var order = GpuAdapters.Order([integrated, second, first]);
        Assert.Equal([first, second, integrated], order);
        Assert.Equal(order, GpuAdapters.Order([second, first, integrated]));

        var taken = new HashSet<int>();
        var id = GpuAdapters.ParsePnpId(@"PCI\VEN_10DE&DEV_2204&SUBSYS_00000007&REV_A1\4&123");
        var a = GpuAdapters.Match(order, taken, id, null);
        taken.Add(a);
        var b = GpuAdapters.Match(order, taken, id, null);
        Assert.Equal((0, 1), (a, b));
        Assert.Equal(2, GpuAdapters.Match(order, taken, null, "Intel UHD Graphics 770".Replace("Intel ", "Intel(R) ")));
        Assert.Equal(-1, GpuAdapters.Match(order, taken, (0x1002, 1, 1), "AMD Radeon"));
        Assert.Equal(0, GpuAdapters.Match(order, new HashSet<int>(), null, "GeForce RTX 3090"));
    }

    [Fact]
    public void Pnp_ids_are_parsed()
    {
        Assert.Equal((0x10DEu, 0x2D04u, 0x15307377u), GpuAdapters.ParsePnpId(@"PCI\VEN_10DE&DEV_2D04&SUBSYS_15307377&REV_A1\B6C868"));
        Assert.Null(GpuAdapters.ParsePnpId(@"ROOT\DISPLAY\0000"));
        Assert.Null(GpuAdapters.ParsePnpId(null));
        Assert.Null(GpuAdapters.ParsePnpId("PCI\\VEN_10"));
    }

    // ------------------------------------------------------------------ performance counters

    [Fact]
    public void Gpu_load_is_the_busiest_engine_summed_over_processes()
    {
        var load = new GpuEngineLoad();
        load.Add("pid_10_luid_0x00000000_0x0000F8C4_phys_0_eng_0_engtype_3D", 30);
        load.Add("pid_20_luid_0x00000000_0x0000F8C4_phys_0_eng_0_engtype_3D", 25);
        load.Add("pid_20_luid_0x00000000_0x0000F8C4_phys_0_eng_5_engtype_VideoDecode", 40);
        load.Add("pid_30_luid_0x00000001_0x0000F8C4_phys_0_eng_0_engtype_3D", 5);
        load.Add("pid_30_luid_0x00000000_0x0000F8C4_phys_0_eng_0_engtype_3D", double.NaN);
        load.Add("garbage", 80);
        Assert.Equal(55, load.LoadOf(0xF8C4));
        Assert.Equal(5, load.LoadOf(0x1_0000F8C4));
        Assert.Equal(double.NaN, load.LoadOf(1));
        load.Add("pid_40_luid_0x00000000_0x0000F8C4_phys_0_eng_0_engtype_3D", 70);
        Assert.Equal(100, load.LoadOf(0xF8C4));
    }

    [Theory]
    [InlineData("0 C: D:", true, 0, "C: D:")]
    [InlineData("12", true, 12, "")]
    [InlineData("_Total", false, 0, "_Total")]
    public void Disk_instances_are_parsed(string instance, bool ok, int number, string volumes)
    {
        Assert.Equal(ok, PdhInstances.TryParseDisk(instance, out var parsed, out var rest));
        Assert.Equal(number, parsed);
        Assert.Equal(volumes, rest.ToString());
    }

    [Theory]
    [InlineData("RAPL_Package0_PKG", HardwareKind.Cpu, 0, SensorRole.CpuPower)]
    [InlineData("RAPL_Package1_PKG", HardwareKind.Cpu, 1, SensorRole.CpuPower)]
    [InlineData("RAPL_Package0_PP0", HardwareKind.Cpu, 0, SensorRole.None)]
    [InlineData("RAPL_Package0_PSYS", HardwareKind.System, 0, SensorRole.SystemPower)]
    [InlineData("PSU_USB", HardwareKind.System, 0, SensorRole.None)]
    public void Energy_channels_are_classified(string instance, HardwareKind hardware, int index, SensorRole role)
    {
        var channel = PdhInstances.ClassifyEnergy(instance);
        Assert.NotNull(channel);
        Assert.Equal((hardware, index, role), (channel.Value.Hardware, channel.Value.HardwareIndex, channel.Value.Role));
    }

    [Theory]
    [InlineData("_Total")]
    [InlineData("RAPL_Package0_Core3_CORE")]
    [InlineData("")]
    public void Energy_totals_and_single_cores_are_left_out(string instance) => Assert.Null(PdhInstances.ClassifyEnergy(instance));

    [Theory]
    [InlineData(301, 27.85)]
    [InlineData(0, double.NaN)]
    [InlineData(6553.5, double.NaN)]
    public void Thermal_zones_are_converted_from_kelvin(double kelvin, double celsius) =>
        Assert.Equal(celsius, PdhInstances.ZoneCelsius(kelvin), 6);

    // ------------------------------------------------------------------ power

    private static SYSTEM_POWER_STATUS Status(byte ac, byte flag, byte percent) =>
        new() { ACLineStatus = ac, BatteryFlag = flag, BatteryLifePercent = percent };

    [Fact]
    public void Desktop_without_battery()
    {
        var reading = PowerReader.Interpret(Status(1, 128, 255), new SYSTEM_BATTERY_STATE { AcOnLine = 1 });
        Assert.Equal(new PowerReading(true, false, float.NaN, float.NaN), reading);
        Assert.Null(PowerReader.Interpret(Status(255, 255, 255), null).AcOnline);
    }

    [Theory]
    [InlineData(0xFFFFCD38u, 0, 1, -13f)] // -13000 mW as an unsigned field
    [InlineData(45000u, 1, 0, 45f)]
    [InlineData(0u, 0, 0, 0f)] // full and idle: a real zero
    [InlineData(0u, 0, 1, float.NaN)] // "discharging at 0 W" is not a measurement
    [InlineData(0x80000000u, 0, 1, float.NaN)]
    public void Battery_rate_is_signed_watts(uint rate, byte charging, byte discharging, float expected)
    {
        var reading = PowerReader.Interpret(Status(0, 1, 80), new SYSTEM_BATTERY_STATE
        {
            BatteryPresent = 1, Charging = charging, Discharging = discharging, MaxCapacity = 50000, RemainingCapacity = 40500, Rate = rate,
        });
        Assert.Equal(expected, reading.BatteryWatts);
        Assert.Equal(81f, reading.BatteryPercent, 3);
        Assert.False(reading.AcOnline);
    }

    [Fact]
    public void Power_notifications_are_reduced_to_changes()
    {
        var filter = new PowerNotificationFilter();
        Assert.Null(filter.PowerSource(0)); // the initial state is not an event
        Assert.Null(filter.PowerSource(0));
        Assert.Equal(PowerEventKind.AcDisconnected, filter.PowerSource(1));
        Assert.Null(filter.PowerSource(2)); // battery to UPS: still not on mains
        Assert.Equal(PowerEventKind.AcConnected, filter.PowerSource(0));
        Assert.Null(filter.Display(1));
        Assert.Null(filter.Display(2)); // dimmed
        Assert.Equal(PowerEventKind.DisplayOff, filter.Display(0));
        Assert.Equal(PowerEventKind.DisplayOn, filter.Display(1));
        Assert.Null(filter.Broadcast(PBT_APMRESUMEAUTOMATIC)); // resume without a suspend we saw
        Assert.Equal(PowerEventKind.Suspending, filter.Broadcast(PBT_APMSUSPEND));
        Assert.Equal(PowerEventKind.Resumed, filter.Broadcast(PBT_APMRESUMEAUTOMATIC));
        Assert.Null(filter.Broadcast(PBT_APMRESUMESUSPEND));
    }

    // ------------------------------------------------------------------ machine

    [Theory]
    [InlineData("Microsoft Corporation", "Virtual Machine", null, "American Megatrends", true)]
    [InlineData("Microsoft Corporation", "Surface Laptop 5", null, "Microsoft", false)]
    [InlineData("VMware, Inc.", "VMware20,1", null, null, true)]
    [InlineData("innotek GmbH", "VirtualBox", null, null, true)]
    [InlineData("QEMU", "Standard PC (Q35 + ICH9, 2009)", null, "SeaBIOS", true)]
    [InlineData("Micro-Star International Co., Ltd.", "MS-7D25", "Micro-Star International Co., Ltd.", "American Megatrends", false)]
    [InlineData("LENOVO", "Xenon 5", null, null, false)]
    [InlineData(null, null, null, null, false)]
    public void Virtual_machines_are_recognised_by_firmware_strings(string? maker, string? model, string? board, string? bios, bool expected) =>
        Assert.Equal(expected, MachineInfoReader.IsVirtualMachine(maker, model, board, bios));

    [Fact]
    public void Machine_strings_are_cleaned()
    {
        Assert.Null(MachineInfoReader.Clean("To Be Filled By O.E.M."));
        Assert.Null(MachineInfoReader.Clean("   "));
        Assert.Equal("Intel(R) Core(TM) i5", MachineInfoReader.Clean("Intel(R)  Core(TM) i5   "));
        Assert.Equal("Windows 11 Pro 24H2 (26100.2314)", MachineInfoReader.FormatOs("Windows 10 Pro", "24H2", 26100, 2314));
        Assert.Equal("Windows 10 Home 22H2 (19045)", MachineInfoReader.FormatOs("Windows 10 Home", "22H2", 19045, 0));
    }

    // ------------------------------------------------------------------ RTSS

    /// <summary>Builds a synthetic RTSS mapping with entries of (process, start ms, end ms, frames).</summary>
    internal static byte[] Rtss(uint version, params (uint Process, uint Start, uint End, uint Frames)[] entries)
    {
        const int header = 96, entrySize = 512;
        var memory = new byte[header + entrySize * 8];
        void Write(int at, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(memory.AsSpan(at), value);
        "SSTR"u8.CopyTo(memory); // the constant 'RTSS' as it lies in little-endian memory
        Write(4, version);
        Write(8, entrySize);
        Write(12, header);
        Write(16, 8);
        for (var i = 0; i < entries.Length; i++)
        {
            // Leave slot 0 empty: RTSS does not fill the table from the front.
            var at = header + (i + 1) * entrySize;
            Write(at, entries[i].Process);
            Write(at + 268, entries[i].Start);
            Write(at + 272, entries[i].End);
            Write(at + 276, entries[i].Frames);
        }
        return memory;
    }

    [Fact]
    public void Rtss_frame_rate_comes_from_the_foreground_application()
    {
        var memory = Rtss(0x00020015, (10, 5000, 6000, 144), (20, 5200, 6200, 60));
        Assert.Equal(RtssSharedMemory.State.Ok, RtssSharedMemory.Check(memory));
        Assert.Equal(144f, RtssSharedMemory.FrameRate(memory, 10, 99, 6300));
        Assert.Equal(60f, RtssSharedMemory.FrameRate(memory, 20, 99, 6300));
        // Foreground is something else: the application that presented last.
        Assert.Equal(60f, RtssSharedMemory.FrameRate(memory, 1234, 99, 6300));
        // NoiseTrace itself is never reported, even when it is in front.
        Assert.Equal(144f, RtssSharedMemory.FrameRate(memory, 20, 20, 6300));
        // A period that is not exactly one second.
        Assert.Equal(1000f * 61 / 1016, RtssSharedMemory.FrameRate(Rtss(0x00020000, (10, 1000, 2016, 61)), 10, 99, 2100));
    }

    [Fact]
    public void Rtss_stale_and_wrapped_periods()
    {
        Assert.Equal(float.NaN, RtssSharedMemory.FrameRate(Rtss(0x00020015, (10, 5000, 6000, 144)), 10, 99, 9500));
        Assert.Equal(float.NaN, RtssSharedMemory.FrameRate(Rtss(0x00020015, (10, 5000, 5000, 0)), 10, 99, 5000));
        // The millisecond counter wraps after 49.7 days.
        Assert.Equal(100f, RtssSharedMemory.FrameRate(Rtss(0x00020015, (10, uint.MaxValue - 499, 500, 100)), 10, 99, 700));
    }

    [Fact]
    public void Rtss_bad_headers_are_rejected()
    {
        var dead = Rtss(0x00020015, (10, 5000, 6000, 144));
        BinaryPrimitives.WriteUInt32LittleEndian(dead, 0xDEAD);
        Assert.Equal(RtssSharedMemory.State.NotRunning, RtssSharedMemory.Check(dead));
        Assert.Equal(RtssSharedMemory.State.NotRunning, RtssSharedMemory.Check([]));
        Assert.Equal(RtssSharedMemory.State.UnknownLayout, RtssSharedMemory.Check(Rtss(0x00030000)));
        // A table that claims to extend past the mapping must not be read.
        var truncated = Rtss(0x00020015, (10, 5000, 6000, 144)).AsSpan(0, 1000);
        Assert.Equal(RtssSharedMemory.State.UnknownLayout, RtssSharedMemory.Check(truncated));
        Assert.Equal(float.NaN, RtssSharedMemory.FrameRate(truncated, 10, 99, 6300));
        var huge = Rtss(0x00020015);
        BinaryPrimitives.WriteUInt32LittleEndian(huge.AsSpan(12), uint.MaxValue);
        Assert.Equal(RtssSharedMemory.State.UnknownLayout, RtssSharedMemory.Check(huge));
    }

    /// <summary>Solid-state drives cannot be heard, and only hard disks have a speed.</summary>
    [Theory]
    [InlineData(3u, 7200u, true, 7200.0)]
    [InlineData(3u, 0u, true, null)]
    [InlineData(3u, 0xFFFFFFFFu, true, null)]
    [InlineData(4u, 0u, false, null)]
    [InlineData(0u, 0u, null, null)] // most USB disks
    [InlineData(0u, 5400u, true, 5400.0)]
    public void Kind_of_disk_is_read_from_the_inventory(uint media, uint speed, bool? spins, double? rpm) => Assert.Equal((spins, rpm), DiskInventory.Kind(media, speed));
}
