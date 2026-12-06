# Sprout: prompts, in build order

> **Status:** Prompt 0 is done (the foundation is built). If you're using a
> Claude Project, Prompts 1, 2, 7, 9 and the logic halves of 4 and 6 are covered
> by its threads (see `PROJECT.md`); use the prompts here for the local, Windows-only
> work afterwards. Without a Project, carry on from Prompt 1 in order.

How to use these:

- Open a Claude Code session in `D:\Projects\Sprout` (the top folder, not
  `plan` or `work`). `CLAUDE.md` is read automatically, so the prompts can stay
  short.
- Do **one prompt per chat**. When a step is done and committed, start a new
  chat for the next one. Long chats get worse.
- Paste the prompt as it is, or tweak it. If a step is too big, ask Claude to
  split it and do the first half.
- After each step, try the result yourself before moving on.

---

## Prompt 0: Project setup

```
Read CLAUDE.md and plan/docs/PLAN.md. Set up the project:

1. The .NET 10 SDK isn't installed on this PC. Install it with winget
   (Microsoft.DotNet.SDK.10). Ask me before installing.
2. Inside work/, create the solution and projects exactly as in CLAUDE.md's
   "Project layout": Sprout.Core (class library), Sprout.Windows (class
   library, Windows TFM), Sprout.App (WPF), Sprout.Probe (console),
   tests/Sprout.Core.Tests (xUnit). Leave Sprout.Mcp for later.
3. Add work/Directory.Build.props with: nullable on, implicit usings,
   LangVersion latest, warnings-as-errors for Sprout.Core.
4. git init in the top folder (D:\Projects\Sprout), with a .gitignore for
   .NET/Visual Studio and an .editorconfig.
5. Make `dotnet build` and `dotnet test` pass (one placeholder test is fine).
6. Commit: "Project skeleton".

Show me the final folder tree when you're done.
```

## Prompt 1: Sensors + Probe

```
Build Part 1 (Sensors) from plan/docs/PLAN.md.

- In Sprout.Core: define reading models and sensor interfaces for memory,
  CPU, GPU, battery, disk, processes (with app grouping), listening ports and
  quiet state. Add fake implementations for tests and simulate mode.
- In Sprout.Windows: implement them with the Windows sources listed in the
  plan's table. Use LibraryImport for P/Invoke. No admin, no WMI in hot paths.
- App grouping: group processes by executable path, merge child processes into
  their top-level app, get display name + icon from the exe.
- In Sprout.Probe: print a live table every 5 s: memory, CPU, disk, battery
  (or "no battery"), quiet state, and the top 5 apps by memory and by CPU.

Done when: Probe runs, the numbers roughly match Task Manager, and Probe itself
uses under 1% CPU. Compare with Task Manager for me and say where they differ
and why. Commit.
```

## Prompt 2: Mood engine

```
Build Part 2 (Mood engine) from plan/docs/PLAN.md in Sprout.Core.

- Moods: Thriving, Wilted, Scorched, Drowsy, Root-bound, with the plan's starting
  thresholds as a configurable Thresholds object.
- Sustain timers and separate enter/exit thresholds (no flicker), worst-wins
  priority, culprit selection per mood, the allowed-to-be-busy list
  (1 hour / today / always), and a per-hour-of-day baseline.
- Every mood result carries an Explanation: numbers, thresholds, how long.
- Inject IClock so timing is testable.

Write thorough xUnit tests first for each trigger, recovery, timing rule,
worst-wins, busy-list exclusion and flicker prevention, then implement until
they pass. Add a "mood" column to Probe's output. Commit.
```

## Prompt 3: Tray icon + flyout

```
Build Part 3 (Tray and flyout) from plan/docs/PLAN.md in Sprout.App.

- Tray icon with H.NotifyIcon.Wpf. For now, draw simple placeholder faces per
  mood in code (16/20/24/32 px, readable on light and dark taskbars). Real art
  comes in a later step.
- Tooltip: name + one-line status.
- Left click: the flyout panel above the tray icon, closes on focus loss. Show
  the character, summary line, four gauges with reason lines, the culprit with
  Fix / Why? / Not now buttons (Fix can show "coming soon" for now), and
  Report/Settings buttons.
- Right-click menu: Open, Report, Pause nudges 1 h, Settings, Quit.
- Global hotkey Ctrl+Alt+H opens the flyout.
- Single instance: a second launch opens the flyout.
- Add a hidden dev "simulate mode" (e.g. launch with --simulate) where I can
  force each mood, so I can test without stressing the PC. This PC has no
  battery, so Drowsy must be testable this way.

Run the app and show me screenshots of each mood. Commit.
```

## Prompt 4: Actions + confirm flow

```
Build Part 4 (Actions and confirm flow) from plan/docs/PLAN.md.

- Actions: quit app (normal close, wait up to 10 s), detect close-to-tray
  (window gone, process alive) and offer a clearly worded Force quit; restart
  app (save exe + command line, quit, relaunch non-elevated; Store apps via
  their AUMID); empty Recycle Bin; stop a local server; open energy saver
  settings; show dev-cache commands with Copy and a confirmed Run.
- One confirm dialog for all of them that says exactly what will happen and
  what could be lost.
- Enforce the protected-process rules from CLAUDE.md in Sprout.Core, with tests.
- Log every action.
- Wire the flyout's Fix button to this.

Test each action on safe targets: Notepad with unsaved text, a dummy console
app listening on a port, a few files in the Recycle Bin. Confirm that
protected processes can't be chosen. Commit.
```

## Prompt 5: Notifications

```
Build Part 5 (Notifications) from plan/docs/PLAN.md.

- Windows toasts with Fix it / Why? / Not today buttons. Fix opens the same
  confirm flow. Handle the AppUserModelID/shortcut setup unpackaged apps need.
- Quiet mode: hold nudges while camera or mic is in use, an app is full screen,
  or presentation / Do Not Disturb is on; send afterwards only if the problem
  remains.
- Rate limit: one nudge per problem per 30 min; Not today snoozes until midnight.
- Optional nightly recap at a chosen time (off by default).

Test with simulate mode: a toast appears for Wilted, its Fix button works, and
nothing pops up during a full-screen video. Commit.
```

## Prompt 6: History + report

```
Build Part 6 (History and report) from plan/docs/PLAN.md.

- SQLite history in %LocalAppData%\Sprout\history.db: one aggregated row per
  minute plus per-app top-N, 7-day retention, small and fast.
- Report window: mood timeline (today / 7 days), live per-app table with
  Quit/Restart, weekly "most trouble" list, leak detection (steady growth per
  the plan) with Restart, listening ports with Stop, Recycle Bin / Downloads /
  TEMP sizes, dev leftovers in folders I choose plus known caches, each with
  its clean command.
- Folder-size scanning in the background, throttled and cached.

Add tests for leak detection and aggregation. Run it, fill it with simulated
history so I can see a full report, and show me a screenshot. Commit.
```

## Prompt 7: Character, art and growth

```
Build Part 7 (Character, growth and art) from plan/docs/PLAN.md.

- Create original pixel-art sprites for Sprout (a small potted plant creature)
  for every mood and growth stage (Seed, Sprout, Sapling, Bloom), plus tray-size
  versions. Make them as PNG sprite sheets in work/assets/ generated from code or
  SVG so I can redraw them later.
- Idle sway animation, mood transition, and a petting trick on click.
- Growth from healthy hours and fixed problems; stages around day 0/1/7/30;
  never dies, never shames. Unlockable pots, leaf colours, a flower.
- First-run naming.
- Tests for growth and unlocks with a fake clock.

Show me all the sprites side by side. Commit.
```

## Prompt 8: Settings, startup, onboarding

```
Build Part 8 (Settings, startup and onboarding) from plan/docs/PLAN.md.

- settings.json in %LocalAppData%\Sprout with a typed settings model.
- Settings window: start with Windows (HKCU Run), never-quit list, allowed-to-be-
  busy list, hotkey, nudge/quiet/recap options, appearance, advanced thresholds,
  simulate mode (dev builds only).
- First-run flow: name the plant, start-with-Windows choice, and how to keep the
  icon visible in the Windows 11 tray.

Commit.
```

## Prompt 9: Local AI sharing (MCP)

```
Build Part 9 (Local AI sharing) from plan/docs/PLAN.md.

- Off by default; a Settings toggle turns it on.
- When on, Sprout writes a read-only status.json (mood, culprit, top apps,
  24 h summary) to %LocalAppData%\Sprout.
- Add Sprout.Mcp: a stdio MCP server using the official C# MCP SDK
  (ModelContextProtocol NuGet package) with read-only tools get_status,
  get_top_apps and get_mood_history. No actions through MCP.
- Register it with Claude Code for me (ask first), then test by asking
  "why is my PC slow right now?" in a new chat.

Commit.
```

## Prompt 10: Performance + packaging

```
Do Part 10 (Performance, packaging and release) from plan/docs/PLAN.md.

1. Measure Sprout's own CPU and memory over 30 minutes idle and while a mood
   is active. If it misses the budget in CLAUDE.md, profile and fix it.
2. Publish self-contained single-file builds for win-x64 and win-arm64.
3. Add an installer with auto-updates using Velopack.
4. Write a short release checklist, including code signing options and the
   REA release audit from plan/docs/REA.md.

Commit.
```

---

## Handy follow-up prompts (any time)

- "Run Sprout in simulate mode and show me every mood in the flyout."
- "Something's off: Sprout says Scorched but Task Manager shows 20% CPU. Debug it."
- "Review the code for anything that breaks the hard rules in CLAUDE.md."
- "Tune the thresholds using the last 3 days of history. Show me what would change."
- "Write the README and a short description for a download page."
