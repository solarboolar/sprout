# Sensors

Real Windows implementations of the sensor interfaces in `Sprout.Core/Sensors`. They only
read numbers; every decision is made in `Sprout.Core`. Nothing here needs admin, and
nothing uses WMI.

```csharp
using var sensors = new WindowsSensors();        // create once, dispose on exit
var source = sensors.CreateSnapshotSource();     // ISnapshotSource
var snapshot = source.Capture();                 // call every ~5 s
```

| Sensor | Source | Notes |
|---|---|---|
| `WindowsMemorySensor` | `GlobalMemoryStatusEx`, `GetPerformanceInfo`, counter `\Memory\Pages Input/sec` | Commit figures match Task Manager's "Committed". |
| `WindowsCpuSensor` | `GetSystemTimes`, counter `\Processor Information(_Total)\% Processor Performance` | Time-based usage. Task Manager on Windows 11 shows "utility", which reads a few points higher under turbo. |
| `WindowsBatterySensor` | `GetSystemPowerStatus` | Desktops: `HasBattery = false`. |
| `WindowsDiskSensor` | `DriveInfo`, `SHQueryRecycleBin` | `ReadRecycleBin()` is extra (not on the 5 s path). |
| `WindowsQuietStateSensor` | `SHQueryUserNotificationState`, consent store in the registry | Camera/mic keys are re-read only when they change. Do Not Disturb is best effort. |
| `WindowsAppUsageSource` | `NtQuerySystemInformation` (one call for all processes), counter `\GPU Engine(*)\Utilization Percentage` | Grouping rule: `AppGrouper`. GPU refreshes every 15 s. |
| `WindowsPortSource` | `GetExtendedTcpTable` | TCP listeners, IPv4 and IPv6. For the report, not every tick. |

## What the per-app numbers mean

- `PrivateBytes`: committed private memory, Task Manager's "Commit size".
- `WorkingSetBytes`: the **private** working set, Task Manager's "Memory" column. Shared
  pages aren't counted once per helper process.
- `CpuPercent`: share of all cores since the previous sample (first sample is 0).
- `GpuPercent`: the app's busiest GPU engine, averaged over the last 15 s. Null until GPU
  data exists, when the app does no GPU work, or when the PC has no GPU counters.

## Grouping

Processes are filed under an app by walking up the parent chain; processes whose roots
share an executable path are one app. Shells, terminals, Explorer and Windows service
hosts never adopt what they launch, and a child with its own window is its own app. The
full rule and its reasons are in `AppGrouper.cs`; the cases are in `AppGrouperTests.cs`.

## Cost

Measured on a desktop PC with a few hundred processes running: one full snapshot takes
about 5 ms, almost all of it the process list. `Sprout.Probe --timings` shows the split.
