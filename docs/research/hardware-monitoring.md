# Read-only hardware telemetry on Windows from .NET

Research report for NoiseTrace. Date of research: 2026-12-20. Scope: what can be read, with which privileges, how fast, under which licence, and how to structure it.

Claim markers: `[verified: url]` = checked against that source during this research. `[from memory - unverified]` = not re-checked; treat as a hypothesis. Years in brackets are inferred where the source page showed only day and month.

## 0. Conclusions in brief

1. Use `LibreHardwareMonitorLib` **0.9.6** (pin the exact version) as the provider for CPU temperature, MSR RAPL power, SuperIO fan RPM and motherboard temperatures. It needs both the separately installed **PawnIO** driver and an **elevated** process for those sensors. Without them it fails silently (null / 0 / missing sensors), so NoiseTrace must detect and explain this itself.
2. Do not take 0.9.7 prereleases yet. They replace the storage/RAM dependencies with `BlackSharp.*` packages and add a second driver, **HAWK**, which the library extracts and starts as a service at runtime. It landed on master on 2026-12-09 and its repository had 2 stars and 6 commits when checked.
3. Never ship or load WinRing0. LHM <= 0.9.4 embeds it; Defender detects it as `VulnerableDriver:WinNT/Winring0` and it is in Microsoft's driver block rules.
4. A useful product exists with **no admin and no kernel driver**: CPU load and effective frequency, GPU load/temperature/power/fan/clocks (NVIDIA, AMD, Intel, plus a vendor-neutral WDDM path), battery charge/discharge rate, AC plug events, disk activity, CPU package power via the Windows `Energy Meter` counter where present, ACPI thermal zones, and frame rate via RTSS shared memory. Ship this tier first and make it the default.
5. Put driver-backed sensors in an optional elevated helper process. Keep the UI, the audio capture and the embedded Kestrel server unelevated.
6. Frame rate (the most relevant correlate for coil whine): read RTSS shared memory when RTSS is running (no privilege); add PresentMon (MIT) through the elevated helper or its service later. Do not depend on HWiNFO shared memory.
7. NoiseTrace must never change hardware state. See section 7.5 for the exact wording, including the honest caveat about bus-level addressing writes.

## 1. LibreHardwareMonitorLib

| Item | Value | Source |
|---|---|---|
| Latest stable | 0.9.6, published 2026-02-14 | [verified: https://www.nuget.org/packages/LibreHardwareMonitorLib] |
| Latest prerelease | 0.9.7-pre804, 2026-12-19 (9 prereleases that day) | same |
| TFMs, 0.9.6 | net472, netstandard2.0, net8.0, net9.0, net10.0 | same |
| TFMs, 0.9.7-pre | net472, netstandard2.0, net10.0, net11.0 | [verified: https://www.nuget.org/packages/LibreHardwareMonitorLib/0.9.7-pre804] |
| Licence | MPL-2.0 (`PackageLicenseExpression`) | [verified: https://raw.githubusercontent.com/LibreHardwareMonitor/LibreHardwareMonitor/master/LibreHardwareMonitorLib/LibreHardwareMonitorLib.csproj] |
| 0.9.6 net10.0 dependencies | DiskInfoToolkit >= 1.1.2, HidSharp >= 2.6.4, RAMSPDToolkit-NDD >= 1.4.2, Mono.Posix.NETStandard 1.0.0, System.IO.Ports >= 10.0.3, System.Management >= 10.0.2, System.IO.FileSystem.AccessControl 5.0.0 | NuGet page above |
| Maintenance | Active: 9.7k stars, 1,607 commits, not archived, daily prerelease builds | [verified: https://github.com/LibreHardwareMonitor/LibreHardwareMonitor] |

Release history relevant to drivers [verified: https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/releases/tag/v0.9.5 and https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/issues/984]:

- v0.9.4 (24 Nov [2024]): last stable with WinRing0.
- PR #1857 "Swap WinRing0 to PawnIO" merged 2025-09-16; PR #1908 "Use PawnIO driver directly in LibreHardwareMonitorLib".
- v0.9.5 (2026-01-07): first stable with PawnIO; adds net10.0; AMD Family 10h temporarily disabled.
- v0.9.6 (2026-02-14): PawnIO modules 2.2, fix for the new PawnIO release, Intel integrated GPU telemetry, NVIDIA core voltage.
- master / 0.9.7-pre: `HardwareDriver.Kind` selects `HardwareDriverKind.Hawk` or `HardwareDriverKind.PawnIo` (namespace `LibreHardwareMonitor.KernelDriver`); an Avalonia app (net10.0) was added [verified: https://github.com/LibreHardwareMonitor/LibreHardwareMonitor].

### 1.1 What an MIT-licensed app must do to redistribute it

MPL-2.0 is file-level copyleft. Sections 3.2 and 3.3 allow shipping the unmodified DLL inside a larger work under terms of our choice, provided the MPL obligations for the covered files are met [verified: https://www.mozilla.org/en-US/MPL/2.0/ and https://www.mozilla.org/en-US/MPL/2.0/FAQ/]. Checklist:

1. NoiseTrace's own code stays MIT. `LibreHardwareMonitorLib.dll` stays MPL-2.0. State both in `THIRD-PARTY-NOTICES.txt` and in the About dialog.
2. Tell recipients where the source is (section 3.2(a)): name the exact version and link the tag, e.g. `https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/tree/v0.9.6`. Ship the MPL-2.0 text.
3. Do not add terms that restrict recipients' MPL rights in that DLL (3.2(b)). MIT does not.
4. If we ever patch LHM source files, those files must be published under MPL-2.0 and keep their notices (3.4). New files of ours are not "Modifications" (FAQ Q11). Prefer upstream PRs over a fork.
5. Pass through LHM's own third-party notices. They list Aga.Controls (BSD) and **PawnIO.Modules (LGPL-2.1)** [verified: https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/blob/master/THIRD-PARTY-NOTICES.txt]. The LGPL module binaries are embedded resources of the LHM DLL (`Resources\PawnIo\*.bin`), so include the LGPL-2.1 text and a pointer to https://github.com/namazso/PawnIO.Modules.
6. Transitive packages for 0.9.6: DiskInfoToolkit (MPL-2.0) and RAMSPDToolkit-NDD (MPL-2.0, README asks for a copy of the licence) [verified: https://www.nuget.org/packages/DiskInfoToolkit, https://www.nuget.org/packages/RAMSPDToolkit-NDD]; HidSharp (Apache-2.0 per its 2.0 release notes; the 2.6.4 page only links "License Info") [verified: https://www.nuget.org/packages/HidSharp].
7. Engineering consequence: keep LHM as a separate, replaceable assembly. Do not IL-merge it and do not Native-AOT the process that hosts it. LHM uses `System.Management` (WMI/COM) and is unlikely to be trim-safe [from memory - unverified].

This is an engineering reading of the licence, not legal advice.

## 2. The kernel-driver situation, 2025-2026

### 2.1 WinRing0

- Vulnerability: CVE-2020-14979 (local privilege escalation; any process can reach arbitrary memory/MSR/port access through the driver). Microsoft's support article names the detection `VulnerableDriver:WinNT/Winring0`, calls it valid, and lists Libre Hardware Monitor, Open Hardware Monitor, FanCtrl, HWiNFO, MSI Afterburner, OpenRGB, CapFrameX, ZenTimings and others. The only workaround offered is a Defender exclusion, which Microsoft does not recommend [verified: https://support.microsoft.com/en-us/windows/security/threat-malware-protection/microsoft-defender-antivirus-alert-vulnerabledriver-winnt-winring0].
- Timeline: mass Defender quarantines were reported from 2025-03 (press reports, also under the name `HackTool:Win32/Winring0`) [verified via search results: https://tech.slashdot.org/story/25/03/14/1351225, https://www.neowin.net/news/windows-1110-is-flagging-winring0-on-your-pc-monitoring-fan-control-apps-heres-why/]. LHM issues about Defender detections continued through 2026-01 until 0.9.5 shipped [verified: issue #984].
- Blocklist: Microsoft's recommended driver block rules contain WinRing0 deny rules (`ID_DENY_WINRING0_SHA1`, a file-attribute rule for `WinRing0.sys`) [verified via search result of the Microsoft docs source: https://github.com/MicrosoftDocs/windows-itpro-docs/blob/ce56a2f15015e07bf35cd05ce3299340d16e759a/windows/security/threat-protection/windows-defender-application-control/microsoft-recommended-driver-block-rules.md]. The blocklist is on by default since the Windows 11 2022 update, is also enforced with Memory Integrity (HVCI), Smart App Control or S mode, and is updated quarterly; the in-OS list can lag the published one [verified: https://learn.microsoft.com/en-us/windows/security/application-security/application-control/app-control-for-business/design/microsoft-recommended-driver-block-rules].
- The date WinRing0 entered the in-OS list was not found. [unverified]

### 2.2 PawnIO

- What: "a scriptable universal kernel driver"; signed "Official" edition, plus an unsigned "Unrestricted" edition selectable in the installer [verified: https://pawnio.eu/]. Client programs load small Pawn modules and call their functions through IOCTLs.
- Licence of the driver: GPL-2.0-or-later with an exception permitting combination with LGPL programs and with independent modules that talk to it only through the device I/O control interface; modules loaded into it must be licence-compatible, LGPL-2.1 recommended; alternative licensing by contacting the author [verified: https://github.com/namazso/PawnIO]. Official modules are LGPL-2.1 [verified: https://github.com/namazso/PawnIO.Modules].
- Releases (PawnIO.Setup): 2.0.0 (24 May [2025]), 2.0.1 (29 Jun [2025], fixed ARM64 install), 2.1.0 (12 Feb [2026]), 2.2.0 (15 Mar [2026], latest). 2.2.0 notes: upgrade without uninstall, silent mode returns `ERROR_SUCCESS_REBOOT_REQUIRED`, fixes BSODs on Windows 10 RS5/19H1/19H2, and "the device can now be exposed to non-administrators (not recommended)" [verified: https://github.com/namazso/PawnIO.Setup/releases]. That last note implies the default device ACL is administrators-only; OpenRGB's merge request states "Use of PawnIO requires running OpenRGB as administrator" [verified: https://gitlab.com/CalcProgrammer1/OpenRGB/-/merge_requests/2885].
- Is it bundled with the NuGet library? **No.** The library embeds only the module blobs. The driver is a separate, system-wide install (`winget install namazso.PawnIO -e`, or `PawnIO_setup.exe`) [verified: https://github.com/vlinkevych/megamini-g1-toolkit/issues/1; csproj above]. Only the LHM WinForms app ships the installer.
- How 0.9.6 finds it: reads `DisplayVersion` under `HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO` (`PawnIo.IsInstalled`, `PawnIo.Version`), then opens `\\?\GLOBALROOT\Device\PawnIO` and sends the module with `IOCTL_PIO_LOAD_BINARY` [verified: https://raw.githubusercontent.com/LibreHardwareMonitor/LibreHardwareMonitor/v0.9.6/LibreHardwareMonitorLib/PawnIo/PawnIo.cs].
- When absent: **no exception.** `LoadModuleFromResource` returns an unloaded instance, `Execute` returns zero-filled arrays, MSR reads return false. Effects on an Intel CPU: temperatures null, clocks fall back or are missing, power sensors not created or 0, no motherboard/SuperIO hardware [verified: PawnIo.cs and https://raw.githubusercontent.com/LibreHardwareMonitor/LibreHardwareMonitor/v0.9.6/LibreHardwareMonitorLib/Hardware/Cpu/IntelCpu.cs]. Downstream projects hit exactly this: an elevated run without PawnIO returned only GPU readings, with no CPU row and no error [verified: https://github.com/laurentiu021/SystemManager/issues/2828, https://github.com/pountzas/PC-Temp/pull/92].
- Maintainer guidance: without the driver LHM "will start anyway and display what it can without low level access", and `PawnIo.IsInstalled` is the detection hook [verified: https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/discussions/2149].
- HVCI: one report shows PawnIO 2.2.0 installed on Windows 11 build 26200 with Memory Integrity enabled [verified: megamini issue above]. No primary statement on HVCI compatibility was found. [unverified]
- Recommendation: do not bundle the PawnIO installer. Link to pawnio.eu and show the winget command. That keeps NoiseTrace's installer free of GPL binaries and of any kernel component.

### 2.3 HAWK (0.9.7 prereleases only)

`BlackSharp.Driver` 1.0.0 (MPL-2.0, published 2026-12-04, 6.93 MB): on Windows "the library extracts the HAWK kernel driver, checks it against the embedded payload and expected hash, and starts it as a service"; it exposes MSR, port I/O, PCI config and physical memory access; managing the service needs administrator rights [verified: https://www.nuget.org/packages/BlackSharp.Driver, https://github.com/Blacktempel/BlackSharp.Driver]. In master, `CreateDriver` falls through to HAWK for any kind other than `PawnIo` [verified: https://raw.githubusercontent.com/LibreHardwareMonitor/LibreHardwareMonitor/master/LibreHardwareMonitorLib/KernelDriver/HardwareDriver.cs]. Signing and HVCI status are not stated clearly, and there is no AV track record. Dropping a `.sys` to disk at runtime is the pattern that got WinRing0 apps quarantined. When NoiseTrace eventually moves to 0.9.7+, set `HardwareDriver.Kind = HardwareDriverKind.PawnIo` before `Computer.Open()` unless HAWK has been vetted.

### 2.4 What works at which privilege level (LHM 0.9.6 plus OS APIs)

| Signal | No admin, no driver | Needs |
|---|---|---|
| CPU total / per-core load | Yes (PDH, `NtQuerySystemInformation`) | - |
| CPU effective frequency | Yes (`% Processor Performance` x nominal MHz) | - |
| CPU core / package temperature | **No** | PawnIO + elevation (MSR `IA32_THERM_STATUS` 0x19C, `IA32_PACKAGE_THERM_STATUS` 0x1B1; AMD via SMU/PCI) |
| CPU package power, MSR RAPL | **No** | PawnIO + elevation (MSR 0x606, 0x611, 0x639, 0x641, 0x619, 0x64D) |
| CPU package power, OS counter | Often yes (`\Energy Meter(RAPL_Package0_PKG)\Power`) | Counter object must exist; see 3.6 |
| NVIDIA GPU: load, temperature, hot spot, fan RPM, clocks, power, VRAM | Yes: LHM's `NvidiaGpu` uses only NVAPI, NVML and D3D [verified: https://raw.githubusercontent.com/LibreHardwareMonitor/LibreHardwareMonitor/v0.9.6/LibreHardwareMonitorLib/Hardware/Gpu/NvidiaGpu.cs] | NVIDIA driver |
| AMD GPU: load, temperatures, fan RPM, power, clocks, voltages, FPS | Yes: ADL2 through `atiadlxx` [verified: https://raw.githubusercontent.com/LibreHardwareMonitor/LibreHardwareMonitor/v0.9.6/LibreHardwareMonitorLib/Hardware/Gpu/AmdGpu.cs] | AMD driver |
| Intel GPU | Yes (IGCL telemetry + D3D); iGPU temperature often absent | Intel driver |
| Any WDDM GPU: per-engine load, VRAM, temperature, fan RPM | Yes (PDH `GPU Engine`, `D3DKMT_ADAPTER_PERFDATA`) | WDDM 2.x driver |
| Battery, AC state, charge/discharge rate | Yes | - |
| Disk activity | Yes (PDH `PhysicalDisk`) | - |
| SMART / NVMe temperature | Mixed; reports conflict [unverified] | Often elevation |
| SuperIO fan RPM, motherboard temperatures, voltages | **No** | PawnIO + elevation (`LpcIO` module) |
| DIMM temperatures (SPD hub over SMBus) | **No** | PawnIO + elevation |
| Laptop fan RPM | Usually **not at all** | EC is vendor-specific; only a few ECs are supported |
| ACPI thermal zones | Yes via PDH `Thermal Zone Information`; WMI class needs admin | - |
| Frame rate | Yes via RTSS shared memory, AMD ADL FPS | PresentMon needs admin, `Performance Log Users`, or its service |

Community tests agree: unelevated, with or without PawnIO, CPU package temperature and core clocks are null while GPU, memory and network work [verified via search results of downstream projects, e.g. https://github.com/laurentiu021/SystemManager/issues/2828].

## 3. Vendor and OS interfaces usable without a kernel driver

### 3.1 NVIDIA

- **NVML** (`nvml.dll`, installed by the display driver; DCH drivers place it in `System32`, older packages in `%ProgramW6432%\NVIDIA Corporation\NVSMI`; some driver versions were reported to omit one of the two, so probe both) [verified via search results of https://docs.nvidia.com/deploy/nvml-api/nvml-api-reference.html and https://forums.developer.nvidia.com/t/nvml-dll-location/327758].
  - `nvmlDeviceGetUtilizationRates`: `gpu` and `memory` in percent "over the past sample period"; the period "may be between 1 second and 1/6 second, depending on the product" [verified: https://docs.nvidia.com/deploy/nvml-api/api/structnvmlUtilization__t.html].
  - `nvmlDeviceGetTemperatureV` (deg C), `nvmlDeviceGetPowerUsage` (mW), `nvmlDeviceGetTotalEnergyConsumption` (mJ since driver load), `nvmlDeviceGetFanSpeed` / `_v2` (the *intended* speed, percent), `nvmlDeviceGetFanSpeedRPM`, `nvmlDeviceGetNumFans`, `nvmlDeviceGetClockInfo`, `nvmlDeviceGetMemoryInfo` (bytes), `nvmlDeviceGetSamples` [verified: https://docs.nvidia.com/deploy/nvml-api/api/group__nvmlDeviceQueries.html].
  - Power on Ampere or newer (except GA100) is **averaged over 1 s**; older parts return instantaneous power, +/-5 % on Fermi/Kepler. `NVML_FI_DEV_POWER_INSTANT` and `NVML_FI_DEV_POWER_AVERAGE` select explicitly [verified via search result: https://nvidia.github.io/cuda-python/cuda-bindings/latest/module/generated/cuda.bindings.nvml.device_get_power_usage.html]. One consumer RTX 4060 laptop returned `NOT_SUPPORTED` for power [verified: https://github.com/gybaoyu/PCPowerMonitor].
  - Memory temperature: field `NVML_FI_DEV_MEMORY_TEMP` (id 82) via `nvmlDeviceGetFieldValues` exists, but consumer-card support is not documented [verified via search result: https://docs.nvidia.com/deploy/nvml-api/group__nvmlFieldValueEnums.html]. Treat as "probe, usually unsupported on GeForce". LHM gets memory-junction and hot-spot temperatures from undocumented NVAPI thermal-sensor calls with per-series index tables, which is fragile [verified: NvidiaGpu.cs].
- **NVAPI**: headers and import libraries are MIT; the implementation is in the driver [verified: https://github.com/NVIDIA/nvapi]. Documented: `NvAPI_GPU_GetThermalSettings` (up to 3 sensors), `NvAPI_GPU_GetTachReading` (RPM; returns 0 on some cards) [verified via search results: https://docs.nvidia.com/nvapi/group__gpucooler.html]. LHM additionally uses `NvAPI_GPU_ClientFanCoolersGetStatus` (per-fan RPM), `NvAPI_GPU_GetAllClockFrequencies`, `NvAPI_GPU_GetDynamicPstatesInfoEx`, `NvAPI_GPU_ClientPowerTopologyGetStatus` (power as percent) [verified: NvidiaGpu.cs].
- Decision: let LHM cover NVIDIA through NVAPI + NVML. Add a thin own NVML P/Invoke provider (about 12 functions) only where LHM lacks a field (`nvmlDeviceGetSamples`, instant power).

### 3.2 AMD

- **ADLX** SDK is MIT, C/C++/C# bindings, needs an ADLX-compatible driver [verified: https://github.com/GPUOpen-LibrariesAndSDKs/ADLX]. `IADLXGPUMetrics`: `GPUUsage`, `GPUClockSpeed`, `GPUVRAMClockSpeed`, `GPUTemperature`, `GPUHotspotTemperature`, `GPUPower`, `GPUTotalBoardPower`, `GPUFanSpeed`, `GPUVRAM`, `GPUVoltage`, `GPUIntakeTemperature`, `TimeStamp` [verified: https://gpuopen.com/manuals/adlx/adlx-sdk-references/adlx-interfaces/performance-monitoring/iadlxgpumetrics]. Default sampling interval 1000 ms; range from `GetSamplingIntervalRange` [verified via search result: https://gpuopen.com/manuals/adlx/adlx-sdk-references/adlx-interfaces/performance-monitoring/iadlxperformancemonitoringservices/setsamplinginterval/]. Units per method were not captured. [unverified]
- LHM uses the older **ADL2** (Overdrive 5/6/N/8 + PMLOG) and already exposes hot spot, VRM temperatures, fan RPM, several power rails and a "Fullscreen FPS" sensor from `ADL2_Adapter_FrameMetrics_*` [verified: AmdGpu.cs]. Decision: use LHM for AMD; no separate ADLX provider in v1.

### 3.3 Intel

- **IGCL** binaries ship with the Intel graphics driver; headers and wrapper source are in the repo; performance and telemetry APIs are 64-bit only [verified: https://github.com/intel/drivers.gpu.control-library]. Telemetry initialisation usually needs `CTL_INIT_FLAG_USE_LEVEL_ZERO`; unit enums cover W/mW, J, deg C, V, MHz, percent, RPM; an insufficient-permissions result code exists but the page does not say which calls need elevation [verified: https://intel.github.io/drivers.gpu.control-library/Control/api.html]. The `ctl_power_telemetry_t` field list (energy counters, temperatures, fan speeds, activity counters) is [from memory - unverified].
- LHM 0.9.6 added Intel iGPU IGCL telemetry (temperature, clock, voltage) and discrete Arc support [verified: v0.9.6 release notes; https://newreleases.io/project/github/nickbabcock/OhmGraphite/release/v0.37.0 via search]. Decision: LHM only.

### 3.4 Vendor-neutral GPU: WDDM

- `D3DKMTQueryAdapterInfo` with `KMTQAITYPE_ADAPTERPERFDATA` returns `D3DKMT_ADAPTER_PERFDATA`: `Temperature` in 0.1 deg C, `FanRPM`, `Power` in 0.1 % (a percentage, **not watts**), `MemoryFrequency` (Hz), `PowerStateOverride` (1 = GPU powered) [verified: https://learn.microsoft.com/en-us/windows-hardware/drivers/ddi/d3dkmthk/ns-d3dkmthk-_d3dkmt_adapter_perfdata]. This is the data behind Task Manager's GPU temperature. It is a fallback that works for any vendor without any SDK.
- PDH `GPU Engine(*)\Utilization Percentage`: instances look like `pid_1124_luid_0x00000000_0x0000FB3B_phys_0_eng_0_engtype_3D`; always enumerate, never construct. `GPU Adapter Memory(luid_..._phys_0)\Dedicated Usage` / `Shared Usage` [verified via search results: https://learn.microsoft.com/en-us/answers/questions/5641645/how-to-get-the-special-process-gpu-usage-with-the]. Task Manager shows the busiest engine, not a sum [verified via search result: https://devblogs.microsoft.com/directx/gpus-in-the-task-manager/]. Aggregation rule for NoiseTrace: sum over PIDs per (LUID, engine), then take the max over engines per adapter.

### 3.5 CPU and disk performance counters

- `Processor Information(_Total or N,M)\% Processor Utility` is what Task Manager shows since Windows 8; it can exceed 100 %. `% Processor Performance` is delivered frequency as a percentage of nominal. Relation: `Utility ~= Time x Performance / 100` [verified via search results: https://github.com/microsoft/Windows-Dev-Performance/issues/78 and https://bitsum.com/cpu-utility-vs-cpu-time/; the formula has no Microsoft primary source].
- For noise analysis prefer `% Processor Time` (busy fraction) and `% Processor Performance` (frequency/boost state) as two separate series; they separate "load" from "clock/voltage state".
- `PhysicalDisk(*)\% Disk Time`, `Disk Transfers/sec`, `Avg. Disk Queue Length` for HDD seek noise [from memory - unverified].
- Use PDH directly with `PdhAddEnglishCounterW`: counter names are localised, and with wildcards the documented sequence is add English path -> `PdhGetCounterInfo` -> `PdhExpandWildCardPath` -> `PdhAddCounter` [verified: https://learn.microsoft.com/en-us/windows/win32/api/pdh/nf-pdh-pdhaddenglishcounterw]. A real-world failure from hard-coded English names on German Windows is documented [verified via search result: https://github.com/stefanoginella/herdr-powertools/issues/74]. `System.Diagnostics.PerformanceCounter` (11.0.1, MIT, has a net10.0 asset) is an alternative, but its category/instance enumeration is slow [verified: https://www.nuget.org/packages/System.Diagnostics.PerformanceCounter; slowness from memory].
- Rate counters need two collections; the first formatted value is invalid.

### 3.6 Power: EMI and the Energy Meter counter

- EMI: device interface GUID `{45BD8344-7ED6-49cf-A440-C276C933B053}` (`GUID_DEVICE_ENERGY_METER`), `IOCTL_EMI_GET_VERSION` / `_GET_METADATA_SIZE` / `_GET_METADATA` / `_GET_MEASUREMENT`; `AbsoluteEnergy` in picowatt-hours with an arbitrary zero and `AbsoluteTime`; V1 since Windows 10, V2 (multi-channel) since 1809. Average power is `dE/dt` between two reads chosen by the client [verified: https://learn.microsoft.com/en-us/windows-hardware/drivers/powermeter/energy-meter-interface].
  - Conversion: `P[W] = dE[pWh] x 3.6e-9 / dt[s]`.
- The same data appears as PDH `\Energy Meter(RAPL_Package0_PKG)\Power` (mW) and `\Energy` (cumulative pWh). Several independent projects report it is readable without admin and without a driver; it is common on Windows 11 and rare on Windows 10 (only with real metering hardware); per-core channels such as `RAPL_Package0_Core3_CORE` may exist; there is no matching WMI class [verified via search results and https://github.com/gybaoyu/PCPowerMonitor]. AMD coverage is claimed but not demonstrated. [unverified]
- Sanitise: one project saw spikes such as 342 W on a 65 W CPU and discards samples above a ceiling or more than 2.5x the previous sample [verified: same repo].
- This counter is the only route to CPU package power without elevation, so implement it in the first provider set and report "not exposed on this PC" when the object is missing.

### 3.7 Battery, AC and power events

- `GetSystemPowerStatus` -> `SYSTEM_POWER_STATUS` (AC line status, battery flag, percent) for a cheap poll [verified: https://learn.microsoft.com/en-us/windows/win32/api/winbase/nf-winbase-getsystempowerstatus].
- Events instead of polling: `RegisterPowerSettingNotification` with `GUID_ACDC_POWER_SOURCE` `5D3E9A59-E9D5-4B00-A6BD-FF34FF516548` (data: `PoAc` 0, `PoDc` 1, `PoHot` 2), `GUID_BATTERY_PERCENTAGE_REMAINING` `A7AD8041-B45A-4CAE-87A3-EECBB468A9E1`, `GUID_POWERSCHEME_PERSONALITY` `245D8541-3943-4422-B025-13A784F679B7`, `GUID_POWER_SAVING_STATUS` `E00958C0-C213-4ACE-AC77-FECCED2EEEA5` [verified: https://learn.microsoft.com/en-us/windows/win32/power/power-setting-guids]. Delivery is `WM_POWERBROADCAST` / `PBT_POWERSETTINGCHANGE` to a window handle, so a hidden message-only window on a dedicated thread is needed [from memory - unverified]. Timestamp on receipt with QPC; this is the key marker for "charger buzz starts when plugged in".
- Charge/discharge rate: `IOCTL_BATTERY_QUERY_STATUS` -> `BATTERY_STATUS { PowerState, Capacity (mWh), Voltage (mV), Rate (mW, signed; positive = charging) }`; units become relative when `BATTERY_CAPACITY_RELATIVE` is set; `BATTERY_UNKNOWN_RATE` is possible and some batteries report only discharge [verified: https://learn.microsoft.com/en-us/windows/win32/power/battery-status-str]. LHM's battery group wraps this and needs no admin [from memory - unverified].
- WMI: `root\cimv2:Win32_Battery` is documented but coarse. `root\wmi:BatteryStatus` (ChargeRate, DischargeRate, Voltage, RemainingCapacity, PowerOnline) is **undocumented** by Microsoft's own account [verified via search result: https://devblogs.microsoft.com/scripting/?p=65123]. Prefer the IOCTL.
- EC update rate of battery rate/voltage is slow, typically 1-30 s [from memory - unverified]. Charger buzz correlates with charge *state* (plugged, charging, percent band) better than with fast power numbers.

### 3.8 WMI thermal and fan classes

- `root\wmi:MSAcpi_ThermalZoneTemperature`: tenths of kelvin, needs administrator, often a static or firmware-estimated zone rather than the CPU die [verified via search results: OSHI javadoc and community reports; admin requirement from a community project, not a Microsoft source].
- Better: PDH `Thermal Zone Information(*)\Temperature` in kelvin, readable unelevated, "polled only when requested" [verified: https://learn.microsoft.com/en-us/windows-hardware/design/device-experiences/examples--requirements-and-diagnostics]. `High Precision Temperature` in tenths of kelvin and "inactive zones read 0 K, accept only > 250 K" are community findings [verified via search results only]. Label these "System thermal zone (firmware-defined)", never "CPU temperature".
- `Win32_Fan`: no current-RPM property. `DesiredSpeed` is the *requested* speed and is normally empty; `SetSpeed` is "Not implemented" [verified: https://learn.microsoft.com/en-us/windows/win32/cimwin32prov/win32-fan]. Do not implement.

## 4. Refresh rates, cost, timestamping, fan lag

| Source | Native update | Read cost | Recommended poll |
|---|---|---|---|
| CPU load / frequency (PDH) | any interval; value is an average since the last collect | < 1 ms | 250 ms |
| `GPU Engine` counters | about 1 s granularity in practice [from memory - unverified]; hundreds of instances | 1-10 ms | 1 s |
| NVML utilisation | 1/6 s to 1 s window [verified] | < 1 ms per call [from memory - unverified] | 250-500 ms |
| NVML power | 1 s moving average on Ampere+ [verified] | same | 500 ms; expect a smoothed, lagging series |
| NVAPI / ADL fan RPM, temperature | about 1 s [from memory - unverified] | about 1 ms | 500 ms - 1 s |
| MSR RAPL through PawnIO | counter updates about every 1 ms [from memory - unverified; PLATYPUS coverage cites about 20 kHz bandwidth] | one IOCTL per MSR | 250 ms |
| MSR core temperature | fast; 1 deg C resolution | one IOCTL per core, with thread affinity | 500 ms |
| SuperIO fan tach and temperatures | chip refreshes about 1 Hz; Linux `it87` re-reads at most every 1.5 s [verified via search result: https://docs.kernel.org/6.7/hwmon/it87.html] | tens of port I/O operations under a global mutex | 1 s; faster only yields repeats |
| `Energy Meter` counter | driver-defined | < 1 ms | 250-500 ms |
| Battery IOCTL | EC, 1-30 s [from memory - unverified] | 1-5 ms | 2 s, plus events |
| Thermal zones | evaluates ACPI `_TMP` on demand; can be slow | variable | 2-5 s |
| RTSS shared memory | per frame / per 1 s window | memory read | 100-250 ms |

Guidance:

- Three tiers: fast 250 ms, normal 1 s, slow 5 s. Offer 100 ms only for the fast tier and only as an expert option. LHM itself skips RAPL updates when `dt < 10 ms` and computes `P = unit x dCounter / dt` with `unit = 1 / 2^ESU` joules, `ESU` = bits 12:8 of MSR 0x606 [verified: IntelCpu.cs].
- Budget: keep the sampler below about 1 % of one core. Call `IHardware.Update()` per hardware on its own tier rather than a global update. Disable hardware classes that are not needed.
- **Observer effect.** Polling changes what is being measured. Timer wake-ups alter CPU package C-state residency, which itself modulates coil whine. Any NVML/NVAPI call counts as GPU use and can keep a hybrid-laptop dGPU awake [verified via search results for Linux: https://bugs.kde.org/show_bug.cgi?id=505300 and NVIDIA RTD3 documentation; Windows behaviour is unverified]. Mitigations: per-provider enable switches, a "quiet polling" preset (1 s everywhere), skip a GPU while `PowerStateOverride == 0`, and record the sampler configuration in every session.
- SMART polling can spin up or click sleeping HDDs [from memory - unverified]. Keep `IsStorageEnabled = false`; use `PhysicalDisk` counters.
- **Timestamps.** One clock for everything: QPC. WASAPI gives `pu64QPCPosition` already converted to 100 ns units as `10,000,000 x t / f` [verified: https://learn.microsoft.com/en-us/windows/win32/api/audioclient/nf-audioclient-iaudiocaptureclient-getbuffer]. Stamp telemetry with `Stopwatch.GetTimestamp() * 10_000_000 / Stopwatch.Frequency`. QPC is system-wide, so the elevated helper can stamp samples itself and no clock translation is needed across the pipe [from memory - unverified].
- Store `t_read` (midpoint of the read call) and a per-sensor `window` (the averaging span the source reports). Effective time is `t_read - window / 2`. For NVML power on Ampere+ that is a 0.5 s shift.
- **Fan RPM lags** for four stacked reasons [from memory - unverified]: firmware fan-curve smoothing and hysteresis (seconds); rotor inertia (roughly 0.5-3 s to settle); tach measurement and SuperIO refresh (up to about 1 s); our poll interval. Do not assume zero lag: estimate it by cross-correlating RPM against the audio feature over a window of about -2 s to +10 s. The microphone is the faster fan sensor: blade-pass frequency `f = blades x RPM / 60` (7 blades at 1200 RPM = 140 Hz). Use reported RPM to label the tone, and the tone to refine timing.

## 5. How other tools structure this, and frame-rate sources

- **LibreHardwareMonitor app**: `Computer` -> `IHardware` (with sub-hardware) -> `ISensor { SensorType, float? Value, Identifier }`, refreshed by a visitor on a timer; cross-process coordination through named mutexes `Global\Access_ISABUS.HTP.Method`, `Global\Access_PCI`, `Global\Access_EC`, `Global\Access_USB_Sensors` shared by convention with other monitoring tools [verified: https://raw.githubusercontent.com/LibreHardwareMonitor/LibreHardwareMonitor/v0.9.6/LibreHardwareMonitorLib/Hardware/Mutexes.cs]. Lesson: concurrent bus access by several tools is a real hazard; never bypass those mutexes.
- **FanControl** (closed source): LHM as the main backend, NvAPIWrapper and ADLXWrapper for GPU, plugin interface for extra sensors, HWiNFO import as an optional plugin; moved to a PawnIO build of LHM in V238 [verified: https://github.com/Rem0o/FanControl.Releases]. Lesson: a provider/plugin boundary around LHM is the norm.
- **Sidebar Diagnostics**: GPL-3.0, LHM as a submodule, "You will need to run it as administrator" [verified: https://github.com/ArcadeRenegade/SidebarDiagnostics]. Lesson: whole-app elevation is the common shortcut; NoiseTrace should not copy it, because the audio pipeline and the web server would then run elevated.
- **OpenRGB**: switched SMBus/SuperIO access from WinRing0 to PawnIO; needs admin [verified: OpenRGB MR 2885]. It is an RGB tool, not a sensor source.
- **HWiNFO shared memory**: mapping `Global\HWiNFO_SENS_SM2`, mutex `Global\HWiNFO_SM2_MUTEX`; the official headers are proprietary; a GPL-3.0 reimplementation exists [verified: https://gist.github.com/namazso/0c37be5a53863954c8c8279f66cfb1cc]. In the free edition shared memory switches off after 12 h and free use is non-commercial only; the vendor's forum says the spec may not be redistributed by open-source apps and the interfacing part must stay closed [verified via search results of hwinfo.com pages; direct fetch returned HTTP 403]. An MIT reader exists (`Hwinfo.SharedMemory.Net` 4.0.0, net10.0-windows) and notes that HWiNFO usually runs elevated, so the mutex may not be openable from a normal process [verified: https://www.nuget.org/packages/Hwinfo.SharedMemory.Net/]. Decision: not in core. At most a later, clearly labelled optional import written from observed layout, not from the GPL gist or the proprietary header.
- **RTSS / MSI Afterburner**: mapping `RTSSSharedMemoryV2`; header `dwSignature == 'RTSS'`, `dwVersion >= 0x00020000`, `dwAppEntrySize`, `dwAppArrOffset`, `dwAppArrSize`; per-app entry `dwProcessID`, `szName`, `dwTime0`, `dwTime1`, `dwFrames`, `dwFrameTime`, and from v2.5 a 1024-entry frame-time ring `dwStatFrameTimeBuf` with `dwStatFrameTimeBufPos`. Frame rate `= 1000 x dwFrames / (dwTime1 - dwTime0)`; the per-frame form is `1e6 / dwFrameTime` [verified: https://github.com/Kaldaien/BMF/blob/master/BMF/RTSSSharedMemory.h]. Pitfall: one project measured `dwFrameTime` as time inside `Present`, inflating FPS about 5x, so use the windowed formula and treat `dwFrameTime` only as a liveness hint [verified via search result: https://github.com/pozitronik/steelclock-go/pull/52]. Always walk the array using the offsets and entry sizes from the header. RTSS is proprietary freeware; the header copies carry no licence notice and RTSS's SDK terms were not found, so write our own struct definitions from the documented layout [licence unverified]. No privilege is needed to open the mapping [from memory - unverified].
- **PresentMon** (Intel, MIT) [verified: https://github.com/GameTechDev/PresentMon]: ETW based. The user must be in `Performance Log Users` or tracing fails with access denied; without admin, processes of other accounts show as `<unknown>`. Latest release v2.6.1 (4 Dec [2026]); since v2.3.1 the service architecture lets clients run without administrator, with `PresentMonAPI2.dll` deployed next to the service [verified: https://github.com/GameTechDev/PresentMon/releases, https://github.com/GameTechDev/PresentMon/blob/main/README-Service.md]. Console app options: `--output_stdout`, `--process_id`, `--process_name`, `--session_name`, `--terminate_on_proc_exit`, `--restart_as_admin`; columns include `MsBetweenPresents`, `MsCPUBusy`, `MsGPUBusy`, `DisplayLatency` [verified: https://github.com/GameTechDev/PresentMon/blob/main/README-ConsoleApplication.md].
- Feasibility and licence verdict for frame data:
  1. RTSS reader: feasible now, zero privilege, only when the user runs RTSS/Afterburner. Phase 1.
  2. PresentMon console exe shipped alongside (MIT, compatible with MIT; include its licence), started by the elevated helper, CSV parsed from stdout, per-frame resolution. Phase 2.
  3. PresentMon service client if the user has it installed (unelevated). Phase 2 alternative.
  4. AMD ADL "Fullscreen FPS" arrives free through LHM on Radeon.
- Why this matters: coil whine tracks current ripple at frame cadence and GPU load transitions. With no frame source the UI should say "frame rate unknown; start RTSS or enable the frame probe" rather than imply none exists.

## 6. Honest handling of unavailable sensors

A sensor that cannot be read is a first-class state, never a zero and never a hidden row. Detection order and wording:

| Code | How to detect | Text for the user |
|---|---|---|
| `NotPresent` | no battery; no dGPU | "This PC has no battery." |
| `NeedsElevation` | token not elevated and the provider needs it | "Reading CPU temperature needs administrator approval. NoiseTrace only reads; it never changes settings." |
| `NeedsKernelDriver` | `PawnIo.IsInstalled == false`, or opening `\\?\GLOBALROOT\Device\PawnIO` fails with file-not-found | "Motherboard sensors need the open-source PawnIO driver, installed separately. Without it NoiseTrace still analyses GPU, CPU load and power state." |
| `DriverBlocked` | driver installed but the open fails otherwise, or its version is below the required one | "PawnIO is installed but could not be opened (security policy or version)." |
| `VendorDriverMissing` | `nvml.dll` / `atiadlxx.dll` / IGCL absent; Microsoft Basic Display Adapter | "GPU driver not installed or too old; GPU sensors unavailable." |
| `FirmwareDoesNotExpose` | driver loaded, SuperIO not detected, or laptop chassis type | "This laptop's fan controller is not readable by any open interface. NoiseTrace will estimate fan speed from the sound itself." |
| `VirtualMachine` | SMBIOS/`Win32_ComputerSystem` model or manufacturer strings | "Running in a virtual machine: hardware sensors are not passed through." |
| `ExternalAppNotRunning` | RTSS mapping absent | "Frame rate needs RTSS (MSI Afterburner) running, or the optional frame probe." |
| `Unsupported` | API returns `NOT_SUPPORTED` | "This GPU does not report power draw." |
| `Stale` | value unchanged beyond N x expected period, or flat ACPI zone | grey value with age |

Rules:

- Do not use the CPUID hypervisor bit as a VM test: it is set on bare metal whenever Hyper-V/VBS is active [from memory - unverified]. Use SMBIOS strings together with the absence of sensors.
- LHM quirk to normalise: "Distance to TjMax" sensors are distances, not temperatures; one project showed a 38 deg C core as 62 deg C [verified: SystemManager issue #2828]. Filter by sensor name and type.
- Persist the capability report in every recording so an analysis never claims "no correlation with CPU temperature" when that signal was simply absent.
- The analysis engine must weigh hypotheses by available evidence: say "cannot be tested on this PC" instead of "ruled out".

## 7. Recommended design

### 7.1 Provider abstraction

`NoiseTrace.Core` (net10.0, no Windows references):

```csharp
public enum SensorKind { LoadPercent, FrequencyPercent, TemperatureC, PowerW, PowerPercent,
    FanRpm, FanPercent, ClockMHz, VoltageV, FrameRateHz, FrameTimeMs,
    BatteryRateW, BatteryPercent, PowerSource, DiskActivityPercent }
public enum Availability { Ok, NotPresent, NeedsElevation, NeedsKernelDriver, DriverBlocked,
    VendorDriverMissing, FirmwareDoesNotExpose, VirtualMachine, ExternalAppNotRunning,
    Unsupported, Stale, Error }
public sealed record SensorDescriptor(string Id, string Provider, string Device, string Name,
    SensorKind Kind, TimeSpan NativeWindow, TimeSpan MinInterval);
public readonly record struct Sample(int SensorIndex, long Qpc100ns, float Value);
public interface ISensorProvider : IAsyncDisposable
{
    string Id { get; }                               // "pdh", "power", "d3dkmt", "lhm", "rtss", ...
    ProviderCapabilities Probe();                    // never throws; fills Availability + reason
    IReadOnlyList<SensorDescriptor> Sensors { get; }
    void Sample(SamplingTier tier, long qpc100ns, ISampleSink sink);   // sampler thread only
    IObservable<TelemetryEvent>? Events { get; }     // AC plug, power scheme, device change
}
```

- A single dedicated sampler thread drives all polled providers (LHM is not thread-safe [from memory - unverified]). Events come from a message-only window thread.
- Samples go to a lock-free ring buffer, then to SQLite in batches (one row per sensor per tick, or a packed blob per tick).
- Windows providers live in `NoiseTrace.Sensors.Windows` (net10.0-windows). A later Linux set (hwmon sysfs, powercap RAPL, `libnvidia-ml.so`) implements the same interface. LHM master already targets Linux through HAWK, but do not plan on that yet.

### 7.2 Implementation order

1. `PowerEventsProvider`: `GUID_ACDC_POWER_SOURCE`, battery percent, power scheme, plus the battery IOCTL. Highest diagnostic value per line of code for charger buzz.
2. `PdhProvider`: CPU time and performance (total and per core), `GPU Engine`, `GPU Adapter Memory`, `PhysicalDisk`, `Energy Meter`, `Thermal Zone Information`. Locale-safe through `PdhAddEnglishCounterW`.
3. `LhmProvider` in-process and unelevated, with `IsGpuEnabled = true`, `IsBatteryEnabled = true`, and CPU, motherboard, controller, storage, network and memory disabled. This yields NVIDIA/AMD/Intel GPU sensors with no driver.
4. `D3dkmtProvider` as the vendor-neutral GPU fallback (temperature, fan RPM, power state).
5. `RtssProvider`: frame rate when RTSS is running.
6. `NoiseTrace.SensorHost.exe` (elevated, optional): LHM with `IsCpuEnabled` and `IsMotherboardEnabled`; phase 2 adds PresentMon.
7. Later: own NVML provider for `nvmlDeviceGetSamples` and instant power; ADLX only if LHM's ADL path proves insufficient.

### 7.3 Process model

- Main app manifest: `asInvoker`. Audio, UI, SQLite and Kestrel never run elevated.
- Elevated helper started only on an explicit user action ("Unlock motherboard sensors") through `ShellExecute` with `runas`. It is a separate small exe with a `requireAdministrator` manifest, no network code and no file writes outside its log.
- IPC: named pipe whose ACL allows only the launching user's SID; length-prefixed binary frames. Protocol verbs: `Hello(version)`, `Describe`, `Subscribe(tiers)`, `Stop`. There is deliberately **no verb that carries a value towards hardware**.
- The helper exits when the pipe closes or the parent PID exits, and calls `Computer.Close()`.
- Before `Open()`: check `PawnIo.IsInstalled`, then attempt to open the device, and report `NeedsKernelDriver` or `DriverBlocked` over the pipe. LHM will not report it.
- The app never installs a driver. It shows the pawnio.eu link and `winget install namazso.PawnIO -e`, then re-probes.
- CI guard: fail the build if the publish output contains any `*.sys` file, or anything matching `WinRing0`.

### 7.4 What to show when running unelevated (the default)

- Live: CPU load and effective frequency, GPU load, temperature, fan, power and clocks, VRAM, GPU engine by process, disk activity, battery rate, AC and power-scheme events, CPU package power where the Energy Meter counter exists, system thermal zones, frame rate if RTSS is present.
- A "Sensor coverage" panel listing every expected signal with one status chip from section 6. Locked rows (CPU temperature, motherboard temperatures, chassis and CPU fan RPM, voltages, DIMM temperatures) show the reason and a single "Unlock" action explaining the two prerequisites, PawnIO and administrator approval.
- Analysis runs regardless. The report states which hypotheses could not be tested.

### 7.5 Statement: NoiseTrace never writes to hardware

Proposed wording for README, About dialog and helper source header:

> NoiseTrace is a read-only observer. It never sets fan speeds, fan curves, voltages, clocks, power limits, RGB, or any firmware or driver setting, and it contains no code path that does. It does not install, bundle or load any kernel driver. Optional low-level sensors are read through the separately installed PawnIO driver using the unmodified LibreHardwareMonitor library.

Engineering rules behind that statement:

- Never reference `ISensor.Control`, `IControl.SetSoftware` / `SetDefault`, or any `Set*` API. LHM does contain write paths, for example `NvAPI_GPU_SetCoolerLevels` and `NvAPI_GPU_ClientFanCoolersSetControl` behind its control sensors [verified: NvidiaGpu.cs]. Enforce with a Roslyn banned-API analyzer and a unit test that scans the helper's IL for references to `IControl`.
- Skip sensors of `SensorType.Control` entirely. Keep `IsControllerEnabled = false` by default so USB fan controllers and AIO devices are not opened (opt-in later; they often conflict with vendor software).
- Honest caveat for the documentation: reading some sensors requires protocol-level writes that do not change configuration, such as selecting a SuperIO logical device or register index, issuing an EC read command, an SMBus read transaction, or an AMD SMU mailbox request [from memory - unverified]. These are performed inside LHM and the PawnIO modules under the shared global mutexes. Describe this as "no state-changing writes" in technical documentation and keep the plain-language claim above for users.

## 8. Items that need verification on real hardware

1. PawnIO 2.2.0 with Memory Integrity (HVCI) on, Smart App Control on, and on Windows 10 22H2: install, device open and Defender reaction with LHM 0.9.6.
2. Exact unelevated behaviour of LHM 0.9.6: does `Computer.Open()` throw, how long does it take, which sensors appear, on Intel desktop, AMD desktop, Intel laptop and AMD laptop.
3. `Energy Meter` counter availability and unelevated access on Windows 10 22H2 and Windows 11 24H2/25H2, Intel and AMD; the same for direct EMI IOCTLs.
4. `Thermal Zone Information` unelevated access, update behaviour and the `High Precision Temperature` unit.
5. `D3DKMT_ADAPTER_PERFDATA` validity per vendor (temperature and fan RPM are zero on some drivers).
6. Whether NVML/NVAPI/D3DKMT polling wakes a sleeping dGPU on Optimus and AMD hybrid laptops, and whether `PowerStateOverride` can gate polling.
7. Real update periods: SuperIO fan tach per chip family, NVAPI fan RPM, battery rate; measured fan RPM lag against the acoustic blade-pass tone.
8. Cost of one full sampler tick per tier, and the audible effect of 100 ms versus 1 s polling on a known coil-whine machine.
9. RTSS mapping access from an unelevated process when RTSS runs elevated; behaviour of `dwStatFrameTimeBuf`.
10. PresentMon console latency in real-time mode and behaviour for a non-admin member of `Performance Log Users`.
11. SMART/NVMe reads without elevation, and whether they spin up idle HDDs.
12. NVML location and load behaviour across current driver branches (System32 versus NVSMI folder).
13. VM detection heuristics on Hyper-V, VMware, VirtualBox, and on bare metal with VBS enabled.

## Sources

- https://www.nuget.org/packages/LibreHardwareMonitorLib
- https://www.nuget.org/packages/LibreHardwareMonitorLib/0.9.7-pre804
- https://github.com/LibreHardwareMonitor/LibreHardwareMonitor
- https://raw.githubusercontent.com/LibreHardwareMonitor/LibreHardwareMonitor/master/README.md
- https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/releases
- https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/releases/tag/v0.9.5
- https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/pull/1857
- https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/issues/984
- https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/discussions/2149
- https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/blob/master/THIRD-PARTY-NOTICES.txt
- https://raw.githubusercontent.com/LibreHardwareMonitor/LibreHardwareMonitor/master/LibreHardwareMonitorLib/LibreHardwareMonitorLib.csproj
- https://raw.githubusercontent.com/LibreHardwareMonitor/LibreHardwareMonitor/master/LibreHardwareMonitorLib/KernelDriver/HardwareDriver.cs
- https://raw.githubusercontent.com/LibreHardwareMonitor/LibreHardwareMonitor/master/LibreHardwareMonitorLib/KernelDriver/Hawk/HardwareDriver.cs
- https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/tree/master/LibreHardwareMonitorLib/KernelDriver
- https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/tree/v0.9.6/LibreHardwareMonitorLib/Hardware
- https://raw.githubusercontent.com/LibreHardwareMonitor/LibreHardwareMonitor/v0.9.6/LibreHardwareMonitorLib/PawnIo/PawnIo.cs
- https://raw.githubusercontent.com/LibreHardwareMonitor/LibreHardwareMonitor/v0.9.6/LibreHardwareMonitorLib/Hardware/Cpu/IntelCpu.cs
- https://raw.githubusercontent.com/LibreHardwareMonitor/LibreHardwareMonitor/v0.9.6/LibreHardwareMonitorLib/Hardware/Gpu/NvidiaGpu.cs
- https://raw.githubusercontent.com/LibreHardwareMonitor/LibreHardwareMonitor/v0.9.6/LibreHardwareMonitorLib/Hardware/Gpu/AmdGpu.cs
- https://raw.githubusercontent.com/LibreHardwareMonitor/LibreHardwareMonitor/v0.9.6/LibreHardwareMonitorLib/Hardware/Mutexes.cs
- https://www.nuget.org/packages/BlackSharp.Driver
- https://github.com/Blacktempel/BlackSharp.Driver
- https://www.nuget.org/packages/DiskInfoToolkit
- https://www.nuget.org/packages/RAMSPDToolkit-NDD
- https://www.nuget.org/packages/HidSharp
- https://www.nuget.org/packages/System.Diagnostics.PerformanceCounter
- https://www.nuget.org/packages/Hwinfo.SharedMemory.Net/
- https://github.com/namazso/PawnIO
- https://github.com/namazso/PawnIO.Modules
- https://github.com/namazso/PawnIO.Setup
- https://github.com/namazso/PawnIO.Setup/releases
- https://pawnio.eu/
- https://gitlab.com/CalcProgrammer1/OpenRGB/-/merge_requests/2885
- https://github.com/Rem0o/FanControl.Releases
- https://github.com/ArcadeRenegade/SidebarDiagnostics
- https://forgepc.co.uk/versus/winring0-vs-pawnio
- https://github.com/vlinkevych/megamini-g1-toolkit/issues/1
- https://github.com/laurentiu021/SystemManager/issues/2828
- https://github.com/pountzas/PC-Temp/pull/92
- https://github.com/gybaoyu/PCPowerMonitor
- https://synaxon.com/de-en/services/managed-services/newsfeed/important-breaking-news-vulnerability-in-libre-hardware-monitor/
- https://support.microsoft.com/en-us/windows/security/threat-malware-protection/microsoft-defender-antivirus-alert-vulnerabledriver-winnt-winring0
- https://learn.microsoft.com/en-us/windows/security/application-security/application-control/app-control-for-business/design/microsoft-recommended-driver-block-rules
- https://www.mozilla.org/en-US/MPL/2.0/
- https://www.mozilla.org/en-US/MPL/2.0/FAQ/
- https://docs.nvidia.com/deploy/nvml-api/api/group__nvmlDeviceQueries.html
- https://docs.nvidia.com/deploy/nvml-api/api/structnvmlUtilization__t.html
- https://github.com/NVIDIA/nvapi
- https://github.com/GPUOpen-LibrariesAndSDKs/ADLX
- https://gpuopen.com/manuals/adlx/adlx-sdk-references/adlx-interfaces/performance-monitoring/iadlxgpumetrics
- https://github.com/intel/drivers.gpu.control-library
- https://intel.github.io/drivers.gpu.control-library/Control/api.html
- https://learn.microsoft.com/en-us/windows-hardware/drivers/ddi/d3dkmthk/ns-d3dkmthk-_d3dkmt_adapter_perfdata
- https://learn.microsoft.com/en-us/windows-hardware/drivers/powermeter/energy-meter-interface
- https://learn.microsoft.com/en-us/windows/win32/power/power-setting-guids
- https://learn.microsoft.com/en-us/windows/win32/power/battery-status-str
- https://learn.microsoft.com/en-us/windows/win32/api/winbase/nf-winbase-getsystempowerstatus
- https://learn.microsoft.com/en-us/windows/win32/cimwin32prov/win32-fan
- https://learn.microsoft.com/en-us/windows-hardware/design/device-experiences/examples--requirements-and-diagnostics
- https://learn.microsoft.com/en-us/windows/win32/api/pdh/nf-pdh-pdhaddenglishcounterw
- https://learn.microsoft.com/en-us/windows/win32/api/audioclient/nf-audioclient-iaudiocaptureclient-getbuffer
- https://github.com/GameTechDev/PresentMon
- https://github.com/GameTechDev/PresentMon/releases
- https://github.com/GameTechDev/PresentMon/blob/main/README-ConsoleApplication.md
- https://github.com/GameTechDev/PresentMon/blob/main/README-Service.md
- https://github.com/Kaldaien/BMF/blob/master/BMF/RTSSSharedMemory.h
- https://gist.github.com/namazso/0c37be5a53863954c8c8279f66cfb1cc
- Seen only as web-search result snippets (not fetched in full): tech.slashdot.org/story/25/03/14/1351225; neowin.net WinRing0 article; MicrosoftDocs windows-itpro-docs driver block rules source; docs.nvidia.com NVML reference and field enums; nvidia.github.io cuda-python `device_get_power_usage`; forums.developer.nvidia.com nvml.dll location thread; docs.nvidia.com/nvapi gpucooler group; gpuopen.com ADLX `SetSamplingInterval`; learn.microsoft.com Q&A 5641645; devblogs.microsoft.com/directx/gpus-in-the-task-manager; github.com/microsoft/Windows-Dev-Performance/issues/78; bitsum.com/cpu-utility-vs-cpu-time; github.com/stefanoginella/herdr-powertools/issues/74; devblogs.microsoft.com/scripting/?p=65123; docs.kernel.org/6.7/hwmon/it87.html; bugs.kde.org/show_bug.cgi?id=505300; github.com/pozitronik/steelclock-go/pull/52; newreleases.io OhmGraphite v0.37.0; hwinfo.com forum and licence pages (direct fetch returned HTTP 403).
