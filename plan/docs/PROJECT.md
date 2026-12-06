# Running Sprout as a Claude Project

Sprout is built in phases. Phase 1 (the foundation) is done: every project exists,
the shared contract (models, interfaces, fakes, scenarios) is in `work/src/Sprout.Core`,
and `dotnet build` + `dotnet test` pass.

| Phase | Where | What |
|---|---|---|
| 1. Foundation | done | Solution, projects, shared contract, contract tests |
| 2. Parallel parts | **Claude Project** (cloud threads) | Six threads, below |
| 3. App UI | **local** Code sessions on your PC | Tray, flyout, confirm flow, toasts, report, settings |
| 4. Polish + release | **local** | Performance, packaging, REA release audit |

Cloud threads run on Linux. They can build every project (thanks to
`EnableWindowsTargeting`) and run `Sprout.Core.Tests`, but they **can't run Windows
code**. Threads marked 🪟 must be checked on your PC before merging.

---

## Paste this into the Project

### Project instructions (standing rules)

```
- Read CLAUDE.md first; its hard rules always apply.
- Code lives in work/. Build with `dotnet build work/Sprout.slnx`; test with
  `dotnet test work/tests/Sprout.Core.Tests`.
- Edit only the paths your thread owns (plan/docs/PROJECT.md, "Threads").
- Never edit work/Directory.Build.props, work/global.json or work/Sprout.slnx.
- The existing files in work/src/Sprout.Core are the shared contract. Prefer adding
  new files. If you must change a contract file, keep it additive and say so
  clearly at the top of your PR.
- Never claim Windows behaviour works when you couldn't run it. List what needs
  checking on Windows in the PR.
- If `dotnet` is missing, install the .NET 10 SDK with Microsoft's dotnet-install
  script. If the network blocks the download, say which domains it needs.
```

### First message to the coordinator

```
We're building Sprout, a Windows tray companion. Read CLAUDE.md and
plan/docs/PROJECT.md. Phase 1 is done. Run Phase 2: start the six threads in
"Threads", using each thread's prompt as written. When a PR comes back, check
it against that thread's "Owns" and "Done when", and send it back if it edits
files it doesn't own or breaks `dotnet test work/tests/Sprout.Core.Tests`.
Merge Mood engine, History and MCP when they pass. Growth/art: show me the
sprites before merging. Sensors and Actions are Windows-only: don't merge
them until I confirm I checked them on my PC. Tell me when Phase 2 is done.
```

---

## Threads (Phase 2)

Each thread works on its own branch and opens a PR. Ownership doesn't overlap, so
the PRs merge cleanly in any order.

### Thread 1: Mood engine ☁️ (fully testable in the cloud)

**Owns:** `work/src/Sprout.Core/Moods/` (new files only, e.g. `MoodEngine.cs`),
`work/tests/Sprout.Core.Tests/Moods/`

```
Build the real mood engine (plan/docs/PLAN.md, Part 2) in work/src/Sprout.Core/Moods/
as MoodEngine : IMoodEngine. Use the existing Thresholds, BusyList, MoodResult,
Explanation and Culprit types; don't change them unless unavoidable.

- Sustain timers and separate enter/recover thresholds (no flicker).
- Worst-wins using Thresholds.Priority.
- Culprit per mood: top memory (Wilted), top CPU+GPU (Scorched), top CPU+GPU on
  battery (Drowsy). Skip apps on the busy list. Root-bound has no app culprit.
- Offer fixes using the FixOffer types (QuitAppFix, RestartAppFix,
  OpenEnergySaverFix...). Root-bound fixes come later from the report; offer none.
- Vitals: Normal / Watch / Bad with a short reason line each.
- Explanation: the numbers, thresholds and duration behind the mood.
- Inject IClock.

Write xUnit tests first in work/tests/Sprout.Core.Tests/Moods/ using FakeClock,
FakeSensors and Scenarios: every trigger and recovery, timing, worst-wins,
flicker prevention, busy-list exclusion. Then implement until they pass.
Done when: all Sprout.Core.Tests pass.
```

### Thread 2: Growth and character art ☁️

**Owns:** `work/src/Sprout.Core/Growth/` (new files), `work/assets/`,
`work/tests/Sprout.Core.Tests/Growth/`

```
Build Part 7's logic and art (plan/docs/PLAN.md).

1. GrowthTracker : IGrowthTracker in work/src/Sprout.Core/Growth/. Growth from
   healthy hours and fixed problems; stages Seed / Sprout / Sapling / Bloom at
   roughly day 0 / 1 / 7 / 30 of use; a care streak; unlocks (pots, leaf colours,
   a flower) tied to streaks. Never dies, never shames. Tests with FakeClock in
   work/tests/Sprout.Core.Tests/Growth/.
2. Original pixel-art for Sprout, a small potted plant creature: one sprite per
   mood (Thriving, Wilted, Scorched, Drowsy, RootBound) per stage, plus tray
   icons at 16/20/24/32 px readable on light and dark taskbars. Keep editable
   sources (SVG) in work/assets/sprites/ and PNG exports beside them. Put any
   generator script in work/assets/tools/ (not in the solution). Add a contact
   sheet PNG showing everything side by side.
The art must be original; don't imitate any existing app's mascot.
Done when: tests pass and the contact sheet exists.
```

### Thread 3: History and leak detection ☁️

**Owns:** `work/src/Sprout.Storage/`, `work/src/Sprout.Core/History/` (new files),
`work/tests/Sprout.Core.Tests/History/`

```
Build Part 6's data layer (plan/docs/PLAN.md); the report window comes later.

- MinuteAggregator : IMinuteAggregator in Sprout.Core/History: turn ~5 s
  snapshots into one MinuteSample per minute, with the top 10 apps by memory.
- LeakDetector : ILeakDetector: flag apps whose private bytes grow steadily
  (e.g. > 300 MB/hour for 2+ hours and over 1.5 GB). Use a robust trend, not
  just first vs last.
- SqliteHistoryStore : IHistoryStore in Sprout.Storage with Microsoft.Data.Sqlite
  (add the package to Sprout.Storage.csproj): schema, indexes, 7-day pruning,
  action log. Keep it small: target < 20 MB for 7 days.
Tests for all three in work/tests/Sprout.Core.Tests/History/ (use a temp file
database). Done when: all Sprout.Core.Tests pass.
```

### Thread 4: MCP server ☁️

**Owns:** `work/src/Sprout.Mcp/`, `work/tests/Sprout.Core.Tests/Mcp/`, and the one
`ProjectReference` line it adds to `Sprout.Core.Tests.csproj`

```
Build Part 9's server (plan/docs/PLAN.md) in work/src/Sprout.Mcp: a stdio MCP
server using the official C# MCP SDK (ModelContextProtocol NuGet package) that
reads the status file (SproutPaths.StatusFile, format StatusDocument / StatusJson
in Sprout.Core.Sharing). Read-only tools: get_status, get_top_apps,
get_mood_history. Handle a missing or stale file politely ("Sprout isn't
running or sharing is off"). No actions through MCP. Allow overriding the file
path with an environment variable for tests.
Tests in work/tests/Sprout.Core.Tests/Mcp/ with sample status files (you may add
a ProjectReference to Sprout.Mcp in Sprout.Core.Tests.csproj). Include a short
README in work/src/Sprout.Mcp/ showing how to register it with Claude Code.
Done when: tests pass and the server answers a tools/list request over stdio.
```

### Thread 5: Windows sensors 🪟 (needs a check on your PC)

**Owns:** `work/src/Sprout.Windows/Sensors/`, `work/src/Sprout.Windows/Sprout.Windows.csproj`,
`work/src/Sprout.Probe/`, `work/tests/Sprout.Windows.Tests/Sensors/`

```
Build Part 1 (plan/docs/PLAN.md): real Windows implementations of IMemorySensor,
ICpuSensor, IBatterySensor, IDiskSensor, IQuietStateSensor, IAppUsageSource and
IPortSource in work/src/Sprout.Windows/Sensors/, using the sources in the plan's
table. LibraryImport for P/Invoke, no admin, no WMI in the 5-second path. App
grouping by executable path with child processes merged into their app, and
display names from version info.
Update Sprout.Probe: real sensors by default, `--simulate <mood>` for the
scenarios, print a live table every 5 s including the mood from MoodEngine if
it exists (otherwise PlaceholderMoodEngine).
You can't run Windows code in the cloud. Make it build, write the tests in
work/tests/Sprout.Windows.Tests/Sensors/, and list in the PR exactly what I
should check on Windows.
```

### Thread 6: Windows actions and protection 🪟 (needs a check on your PC)

**Owns:** `work/src/Sprout.Windows/Actions/`, `work/src/Sprout.Core/Actions/`
(new files only, e.g. `ProtectedProcessPolicy.cs`), `work/tests/Sprout.Core.Tests/Actions/`,
`work/tests/Sprout.Windows.Tests/Actions/`

```
Build Part 4's engine (plan/docs/PLAN.md); the confirm dialog comes later.

1. ProtectedProcessPolicy : IProtectedProcessPolicy in Sprout.Core/Actions:
   system processes, session 0 / services, terminals, Sprout itself, elevated
   processes when we're not elevated, plus the user's never-quit list. Full
   tests in work/tests/Sprout.Core.Tests/Actions/ (these run in the cloud).
2. WindowsAppActions : IAppActions in Sprout.Windows/Actions for every FixOffer
   type: normal quit (close main windows, wait up to 10 s), detect close-to-tray
   (window gone, process alive -> ActionOutcome.ClosedToTray), force quit,
   restart with the same command line (packaged apps via AUMID), empty Recycle
   Bin, stop a server by port, open energy saver settings, run a cleanup
   command. Re-check the protection policy before every action.
If you need a NuGet package in Sprout.Windows.csproj, say so in the PR instead of
editing it (thread 5 owns that file). You can't run Windows code in the cloud:
make it build, write tests in work/tests/Sprout.Windows.Tests/Actions/, and list
in the PR exactly what I should check on Windows.
```

---

## Checking the 🪟 threads on your PC

When thread 5 or 6 opens a PR, open a **local** Claude Code session in
`D:\Projects\Sprout` and paste:

```
Check out the branch for PR <number> (thread "<Sensors or Actions>") and verify
it on this PC: build, run work/tests/Sprout.Windows.Tests, then follow the
"check on Windows" list in the PR. For sensors, run Sprout.Probe and compare
with Task Manager. For actions, test on safe targets only (Notepad with unsaved
text, a dummy console server, a few files in the Recycle Bin) and confirm
protected processes are refused. Fix what's broken, push to the same branch,
and tell me if it's ready to merge.
```

Then tell the coordinator it passed.

## After Phase 2: Phase 3 (local)

Once all six PRs are merged, pull `main` and use the local prompts in
`plan/docs/PROMPTS.md` for the UI, one chat each: **Prompt 3** (tray + flyout),
**Prompt 4** (only the confirm dialog and wiring Fix to `IAppActions`), **Prompt 5**
(notifications), **Prompt 6** (only the report window), **Prompt 8** (settings and
onboarding), then **Prompt 10** (performance + packaging). They need Windows to
run, which is why they're local.
