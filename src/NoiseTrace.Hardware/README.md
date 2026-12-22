# Hardware telemetry

Read-only hardware readings on one clock. Two assemblies:

- `NoiseTrace.Hardware` (platform neutral): `HardwareMonitor`, fault isolation, sensor ids, roles, ordering, texts.
- `NoiseTrace.Hardware.Windows`: the providers for Windows and `WindowsHardware.CreateMonitor`.

Nothing here writes to hardware, elevates, or installs or starts a driver or service. `ReadOnlyGuardTests` checks the
compiled Windows assembly for that.

## Use

```csharp
localizer.RegisterAssembly(typeof(HardwareMonitor).Assembly)      // hardware.*.json
         .RegisterAssembly(typeof(WindowsHardware).Assembly);     // hardware.windows.*.json

await using HardwareMonitor monitor = WindowsHardware.CreateMonitor(loggerFactory);
await monitor.InitializeAsync(ct);                                // discovery, about 0.8 s on the test PC
monitor.SampleAvailable += sample => { /* poll thread: be quick, do not block */ };
await monitor.StartAsync(TimeSpan.FromSeconds(1), ct);            // call again while running to change the interval

for (var i = 0; i < monitor.Sensors.Count; i++)
{
    SensorDescriptor s = monitor.Sensors[i];
    float value = monitor.Latest?.Values[i] ?? float.NaN;         // NaN = no reading: show a dash, never 0
    string name = localizer.Resolve(HardwareText.SensorName(s));
}
foreach (UnavailableSensor u in monitor.Unavailable)
{
    string what = localizer.Resolve(HardwareText.Role(u.Role));
    string why = localizer.Resolve(HardwareText.Reason(u.Reason));
    string detail = localizer.Resolve(HardwareText.Detail(u.Detail));   // may be empty; ReasonHint is the general text
}
```

`Detail` strings of `UnavailableSensor` and `ProviderStatus` are message codes, not text: always go through
`HardwareText.Detail`. A project that calls the Windows assembly needs `[assembly: SupportedOSPlatform("windows")]`,
otherwise the compiler reports CA1416.

## Behaviour to know

- `Sensors` is fixed after `InitializeAsync`; `Values[i]` belongs to `Sensors[i]`. Read `Sensors` after `StartAsync`
  when recording: starting and changing the interval update `AveragingWindowSeconds`.
- The first sample has NaN for counters that are averages since the previous poll (CPU, disks), when the time since
  discovery or the last stop is too short or too long to be meaningful. They are there from the second sample on.
- The interval is clamped to 250-5000 ms. Tick `n` is due at `start + n * interval`, so the cadence does not drift.
- A provider that throws or hangs gives NaN for its own sensors, shows up in `Providers`, and is retried with back-off.
- `RediscoverAsync` (only while stopped) finds sensors that appeared later: RTSS started, PawnIO installed.
- `PowerEventOccurred` fires only between `StartAsync` and `StopAsync`.
- `GetDiagnostics()` returns timing and failure counts per provider.
- Several sensors can share a role: one per fan, GPU (`HardwareIndex`) or disk. GPU 0 is the card with the most memory.

## Threads

Each provider has its own background thread and is only ever called there. One more thread schedules the polls, waits for
all providers (at most 1 s), stamps the sample when the poll is complete and raises `SampleAvailable`. Power events
arrive on a Windows thread. All public members are thread-safe. Do not block on `StopAsync` inside a handler.

## Providers on Windows, in priority order

When two providers deliver the same role for the same device, the earlier one wins.

| Provider | Delivers | Needs |
|---|---|---|
| LibreHardwareMonitor | GPU load, temperatures, power, clocks, fan RPM, memory, voltage | vendor driver |
| LibreHardwareMonitor | CPU temperature and power, motherboard temperatures, fan and pump RPM | PawnIO installed **and** process elevated |
| NVML | GPU fan duty in percent | NVIDIA driver |
| Windows (PDH) | CPU load, effective clock, CPU power (energy meter), disk activity and throughput, ACPI zones; GPU load and memory as fallback | nothing |
| Windows memory / power | memory load; mains state, battery level and rate | nothing |
| RTSS | frame rate of the foreground application | RivaTuner Statistics Server running |

Details that matter for analysis:

- CPU load is the busy fraction ("% Processor Time"), not Task Manager's utility figure. The clock is weighted by how
  busy the cores are.
- Disk activity is 100 minus idle time. "% Disk Time" is a queue length that exceeds 100 and is not used.
- NVIDIA power is a 1 s average on the 30 series and newer (`AveragingWindowSeconds = 1`), refreshed about every 0.5 s.
- MB means 1024 x 1024 bytes throughout.
- A fan at 0 RPM is a real reading: stopped, or on motherboard headers possibly nothing connected.
- Roles of motherboard fans come from the header names (`SensorRoles.InferFanRole`); "Fan #1" counts as a case fan.
- ACPI thermal zones carry no role. Many desktop boards report a constant placeholder (27.85 °C on the test PC).

## Limitations

- Tested on one PC: Intel CPU, NVIDIA GPU, no battery, not elevated, no PawnIO. The AMD / Intel GPU tables, battery
  readings, the elevated PawnIO path and RTSS itself are covered by synthetic tests only.
- LibreHardwareMonitor 0.9.6 delivers no hot spot temperature for GeForce RTX 50 cards; it is listed as unavailable.
- The library keeps the last value when an NVIDIA query fails during a run, so a driver crash can freeze GPU values.
- One GPU update takes about 75 ms, mostly waiting inside NVML for PCIe statistics the library always reads. It runs on
  its own thread. The whole monitor used about 1.8 % of one core at 1 s.
- Polling may keep the discrete GPU of a hybrid laptop awake.
- Disk temperatures are not read: SMART queries can wake a sleeping disk.
- The sensor for the frame rate exists only if RTSS was running during discovery.

## See what a PC delivers

`dotnet run --project tools/NoiseTrace.HwProbe` prints machine, providers, missing readings with reasons and five polls.
Options: `--polls N`, `--interval MS`, `--watch`, `--json`, `--lang zh-CN`.
