# Running Sprout as a Claude Project

Sprout is built in phases. Phase 1 (the foundation) is done: every project exists,
the shared contract (models, interfaces, fakes, scenarios) is in `work/src/Sprout.Core`,
and `dotnet build` + `dotnet test` pass.

| Phase | Where | What |
|---|---|---|
| 1. Foundation | done | Solution, projects, shared contract, contract tests |
| 2. Parallel parts | **Claude Project**: 4 cloud threads ☁️ + 2 local threads 🪟 | Six threads, below |
| 3. App UI | **local** threads (or local Code sessions) on your PC | Tray, flyout, confirm flow, toasts, report, settings |
| 4. Polish + release | **local** | Performance, packaging, REA release audit |

- ☁️ **Cloud threads** run on Ubuntu Linux VMs. They can build every project (thanks
  to `EnableWindowsTargeting`) and run `Sprout.Core.Tests`, but **can't run Windows
  code**. The VMs have no .NET, so the project's environment needs the setup script below.
- 🪟 **Local threads** run on your Windows PC through Remote Control, in a worktree of
  `D:\Projects\Sprout`. They can run everything, including the app. They only run
  while the PC is awake with Remote Control on.

---

## One-time setup

### 1. Let the Project run threads on this PC (for 🪟 threads)

In the Claude desktop app: **Settings → Code** (or **Claude Code**) → turn on
**"Let your phone and claude.ai start sessions here"**, and add `D:\Projects\Sprout`
to the folder list under it. Optionally turn on keeping the computer awake for
Remote Control.

### 2. Cloud environment setup script (for ☁️ threads)

**Project settings → Environment** → choose or create an environment and paste this
as its **Setup script**:

```bash
#!/bin/bash
set -euo pipefail
export DOTNET_CLI_TELEMETRY_OPTOUT=1
if ! command -v dotnet >/dev/null 2>&1 || ! dotnet --list-sdks | grep -q '^10\.'; then
  curl -fsSL https://dot.net/v1/dotnet-install.sh -o /tmp/dotnet-install.sh
  bash /tmp/dotnet-install.sh --channel 10.0 --install-dir /usr/share/dotnet
  ln -sf /usr/share/dotnet/dotnet /usr/local/bin/dotnet
fi
dotnet --list-sdks
```

If the first thread reports that the download was blocked, add these to the
environment's allowed hosts: `dot.net`, `dotnet.microsoft.com`,
`builds.dotnet.microsoft.com`, `api.nuget.org`.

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
- Never claim Windows behaviour works when you couldn't run it. In the cloud, list
  what needs checking on Windows in the PR. In a local thread on the Windows PC,
  run it and report what you saw.
- If `dotnet` is missing in the cloud, the environment's setup script didn't run:
  say so instead of working around it.
- Every PR runs CI on GitHub (Windows: build + all tests; Linux: build + Core
  tests). A PR is only ready when both CI jobs are green.
```

### First message to the coordinator

```
We're building Sprout, a Windows tray companion. Read CLAUDE.md and
plan/docs/PROJECT.md. Phase 1 is done. Run Phase 2: start the six threads in
"Threads", using each thread's prompt as written. Threads 1–4 run in the
cloud. Threads 5 and 6 (Windows sensors, Windows actions) must run locally on
my Windows PC in the folder D:\Projects\Sprout with Worktree on, because they
need Windows to test. When a PR comes back, check it against that thread's
"Owns" and "Done when", and send it back if it edits files it doesn't own or
its CI (Windows and Linux jobs) isn't green. Merge threads 1, 3 and 4 when
they pass. Thread 2: show me the sprites before merging. Threads 5 and 6:
show me what they tested on Windows and wait for my OK before merging. Tell me
when Phase 2 is done.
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

### Thread 5: Windows sensors 🪟 (local thread on your PC, Worktree on)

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
You're running on the Windows PC: write tests in
work/tests/Sprout.Windows.Tests/Sensors/, run them, run Sprout.Probe and
compare its numbers with Task Manager. Put that comparison in the PR.
Done when: build and all tests pass, Probe matches Task Manager closely, and
Probe itself stays under 1% CPU.
```

### Thread 6: Windows actions and protection 🪟 (local thread on your PC, Worktree on)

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
editing it (thread 5 owns that file). You're running on the Windows PC: write
tests in work/tests/Sprout.Windows.Tests/Actions/ and try each action on safe
targets only (Notepad with unsaved text, a dummy console app listening on a
port, a few files you put in the Recycle Bin). Never act on the user's real
apps or files. Confirm protected processes are refused. Report results in the PR.
Done when: build and all tests pass and every action behaved as described.
```

---

## If a 🪟 thread ran in the cloud by mistake

Local threads need "One-time setup", step 1. If thread 5 or 6 ran in the cloud
instead, its Windows code is untested. Open a **local** Claude Code session in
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

Once all six PRs are merged, ask the coordinator to run these as **local**
threads one after another (they all edit Sprout.App, so not in parallel), or
pull `main` and run them yourself in local Code sessions, one chat each.
They're in `plan/docs/PROMPTS.md`: **Prompt 3** (tray + flyout),
**Prompt 4** (only the confirm dialog and wiring Fix to `IAppActions`), **Prompt 5**
(notifications), **Prompt 6** (only the report window), **Prompt 8** (settings and
onboarding), then **Prompt 10** (performance + packaging). They need Windows to
run, which is why they're local.

Keep your own copy current with `git pull` in `D:\Projects\Sprout` after merges.
