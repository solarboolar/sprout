# Sprout: a Windows PC-health tray companion

Working name: **Sprout** (placeholder; rename freely). A small character lives in
the Windows system tray. Its mood reflects the PC's health: memory, heat/CPU,
battery and disk. The worst signal wins. When something is wrong it names the
app responsible and offers a fix, and it always asks before doing anything.

Inspired by a macOS app's concept, but this is an **original Windows app**.
Never copy another product's name, character names, art, marketing text or UI.
Write our own copy, draw our own art, and choose our own thresholds.

- Full plan, parts, and Windows specifics: `plan/docs/PLAN.md`
- Phases, parallel threads and who owns which files: `plan/docs/PROJECT.md`
- Prompts for local sessions (UI, polish): `plan/docs/PROMPTS.md`
- When and how to use REA (reverse-engineering tool): `plan/docs/REA.md`

**Status:** Phase 1 (foundation) is done. See `plan/docs/PROJECT.md` for what's next.

## Stack

- C# on **.NET 10 (LTS)**, **WPF** for UI, targeting `net10.0-windows10.0.19041.0`
- Tray icon: `H.NotifyIcon.Wpf`
- MVVM helpers: `CommunityToolkit.Mvvm`
- Storage: `Microsoft.Data.Sqlite` (history), JSON (settings)
- Tests: xUnit
- Windows APIs through P/Invoke (`LibraryImport`), performance counters, WMI
  only where nothing lighter exists, registry reads

## Project layout

Open Claude Code sessions in `D:\Projects\Sprout` (this folder). Planning docs
live in `plan/`; **all code lives in `work/`**. Run `dotnet` commands from `work/`.
The git repository is this top folder, so plans and code are versioned together.

```
D:\Projects\Sprout\
  CLAUDE.md             # this file
  plan/
    README.md
    docs/               # PLAN.md, PROJECT.md, PROMPTS.md, REA.md
  media/                # README pictures, social images and the media kit (pitch, post outlines)
  work/
    Sprout.slnx         # solution (XML format)
    Directory.Build.props
    global.json         # .NET 10 SDK
    src/
      Sprout.Core/      # net10.0. Contract + pure logic. No Windows or UI code.
      Sprout.Storage/   # net10.0. SQLite history.
      Sprout.Windows/   # Windows-only. Sensors/ and Actions/.
      Sprout.App/       # Windows-only. WPF tray app (exe name: Sprout.exe).
      Sprout.Probe/     # Windows-only. Console tool printing live readings.
      Sprout.Mcp/       # net10.0. Optional local MCP server for AI agents.
    tests/
      Sprout.Core.Tests/    # net10.0: runs anywhere, including cloud threads
      Sprout.Windows.Tests/ # Windows-only: run on a real PC
    assets/             # original character sprites and icons
    installer/          # Sprout-Setup.exe: Inno Setup script, build + try-out scripts
```

### The shared contract (`work/src/Sprout.Core`)

These types are what every part builds against. Prefer adding new files to
changing them; if a change is needed, keep it additive and call it out.

| Folder | Contents |
|---|---|
| `Apps/` | `AppId` (exe path, case-insensitive) |
| `Time/` | `IClock`, `SystemClock` |
| `Signals/` | `MemoryReading`, `CpuReading`, `BatteryReading`, `DiskReading`, `QuietState`, `AppUsage`, `ListeningPort`, `SystemSnapshot` |
| `Sensors/` | sensor interfaces, `ISnapshotSource`, `SnapshotSource` |
| `Moods/` | `Mood`, `Vital`, `MoodResult`, `Explanation`, `Culprit`, `Thresholds`, `BusyList`, `IMoodEngine`, `PlaceholderMoodEngine` |
| `Actions/` | `FixOffer` types, `IAppActions`, `ActionResult`, `IProtectedProcessPolicy`, `ProtectedProcessDefaults` |
| `Growth/` | `GrowthStage`, `PlantState`, `IGrowthTracker` |
| `History/` | `MinuteSample`, `IMinuteAggregator`, `IHistoryStore`, `ILeakDetector` |
| `Nudges/` | `NudgePlanner` (when a mood becomes a notification), `Nudge`, `NudgeText`, `DayTally`, `RecapPlanner` |
| `Report/` | `MoodTimeline`, `TroubleRanking`, `HistoryDigest` (the week worked out once), `DevLeftoverRules`, `ReportProtection`, `ReportText` |
| `Sharing/` | `StatusDocument`, `StatusJson` (status.json for AI agents) |
| `Settings/` | `SproutSettings`, `SettingsJson`, `ReminderPace`, the editing rules (`PlantNames`, `NeverQuitEntries`, `BusyAllowanceEdits`, `RecapTimes`), `SimpleLimits` (the limits shown in Settings), `SettingsChanges` (what differs between two versions) |
| `Simulation/` | `FakeClock`, `FakeSensors`, `Scenarios` (one per mood), `SimulatedWeek` (a made-up week of history) |
| `SproutPaths.cs` | data file locations |

`tests/Sprout.Core.Tests/ContractTests.cs` pins the contract down.

### Cloud vs. local

Cloud sessions (Claude Project threads) run on Linux. They can build every project
(`EnableWindowsTargeting`) and run `Sprout.Core.Tests`, but cannot run Windows code
(`Sprout.Windows`, `Sprout.App`, `Sprout.Probe`, `Sprout.Windows.Tests`). Never call
Windows behaviour verified unless it ran on Windows; list what needs checking.
Local threads and sessions run on the Windows dev PC and can run everything; when
testing actions there, use safe test targets, never the user's real apps or files.

## Hard rules (never break these)

1. **Nothing happens without confirmation.** No automatic quitting, killing or
   deleting. Every fix goes through one confirm flow that says exactly what will
   happen. Developer caches: show the clean-up command; run it only after the
   user clicks and confirms.
2. **Protected processes are never offered for quitting:** system processes
   (session 0, services, `csrss`, `winlogon`, `lsass`, `dwm`, `svchost`, `sihost`),
   `explorer`, terminals (`WindowsTerminal`, `cmd`, `powershell`, `pwsh`, `conhost`,
   `OpenConsole`), Sprout itself, and elevated processes when Sprout is not elevated.
   The user can add apps to a "never quit" list.
3. **Private by design.** No telemetry and no account. The only network call is an
   optional update check. Never read file contents, only sizes. All data stays in
   `%LocalAppData%\Sprout`.
4. **Light on the PC it's watching.** Budget: idle CPU under 0.5% averaged, working
   set under 80 MB. Sample every 5 s; slow down when everything is fine. Run heavy
   queries (WMI, folder sizes) at most once a minute, in the background, cached.
5. **Runs as a normal user.** No admin. Features that would need admin are skipped
   gracefully and explained.
6. **Every sensor has a fake.** Tests use fakes, and the app has a simulate mode
   for testing moods (the dev PC has no battery).
7. **Every mood is explainable.** "Why?" shows the actual numbers, the threshold
   and how long it has lasted.

## Conventions

- Nullable reference types on; warnings as errors in `Sprout.Core`.
- Every mood rule and threshold has unit tests (use a fake clock for timing).
- Keep Windows-specific code out of `Sprout.Core`.
- Before saying a task is done: `dotnet build work/Sprout.slnx` and `dotnet test
  work/Sprout.slnx` pass (in the cloud: `dotnet test work/tests/Sprout.Core.Tests`).
  For UI work, also run the app and check it.
- Don't edit `work/Directory.Build.props`, `work/global.json` or `work/Sprout.slnx`
  in parallel threads; the foundation owns them.
- **CI** (`.github/workflows/ci.yml`) runs on every push and PR: a Windows job
  builds everything and runs *all* tests (including `Sprout.Windows.Tests`), and a
  Linux job mirrors cloud threads. A PR isn't done until both are green. Cloud
  threads: the Windows job is how your Windows tests get run.
- **Releases** (`.github/workflows/release.yml`): a version tag builds
  `Sprout-Setup.exe`, tries it on a clean Windows runner and attaches it to a GitHub
  Release. Only one release is kept: publishing a new one removes the older releases and
  their tags. Details in `work/installer/README.md`. Never tag or release without the owner's OK.
- Small commits, one feature at a time, with clear messages.

## Using REA

REA is installed on this PC and connected to Claude Code (MCP server `rea`).
Use it only as `plan/docs/REA.md` describes: on copies, and only on software we own or
are allowed to analyze. Never use it to copy another product's code or art.
