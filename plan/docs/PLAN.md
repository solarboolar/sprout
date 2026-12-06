# Sprout: plan

A tray companion whose mood shows how the PC is doing, names the app causing a
problem, and offers a fix that always asks first.

## The character (original concept)

Sprout is a small potted plant creature. Its moods map to PC problems in a way
that reads instantly:

| Mood | PC problem | How Sprout looks |
|---|---|---|
| **Thriving** | everything fine | upright, leaves open; can be petted for a little wiggle |
| **Wilted** | memory running out | drooping leaves |
| **Scorched** | CPU flat-out / heat / throttling | red-tinged, sweating droplets |
| **Drowsy** | battery low and not charging | dimmed, eyes half closed |
| **Root-bound** | system disk nearly full | roots bursting out of the pot |

The worst current problem decides the mood. Growth stages: **Seed → Sprout →
Sapling → Bloom**. It never dies and never guilt-trips. Unlockables: pots,
leaf colours, flowers. (Swap in your own character if you prefer; keep it
original.)

## Architecture

```
            ┌────────────── Sprout.Windows ───────────────┐
 Windows ──►│ sensors: memory, CPU/GPU, battery, disk,    │
            │ processes, ports, quiet-state               │
            └───────────────┬─────────────────────────────┘
                            │ readings every 5 s
            ┌───────────────▼──────────── Sprout.Core ────┐
            │ app grouping → mood engine (rules, timers,  │
            │ worst-wins, culprit) → fixes on offer       │
            └──────┬──────────────┬───────────────┬───────┘
                   │              │               │
          tray + flyout     notifications    history (SQLite)
           (Sprout.App)     (Sprout.App)     → report window
                   │                              │
             confirm flow ──► actions        Sprout.Mcp (opt-in,
            (quit, restart,   (Sprout.Windows) read-only status
             empty bin...)                     for AI agents)
```

---

## Part 1: Sensors (`Sprout.Windows`)

**What it does:** reads raw numbers from Windows. No decisions here.

| Signal | Windows source | Notes |
|---|---|---|
| Memory load | `GlobalMemoryStatusEx` (load %, physical avail, commit avail) | Windows has no macOS-style "memory pressure" level. Combine low available RAM, commit near its limit, and hard page faults. |
| Paging (pressure sign) | perf counter `\Memory\Pages Input/sec` | High sustained hard faults mean the PC is actually struggling, not just "using RAM". |
| Per-app memory | `Process` private bytes / working set | Group processes by app (Chrome, Edge, Teams and Electron apps run many processes). |
| CPU total | `GetSystemTimes` deltas | Cheap; no WMI. |
| CPU per app | process CPU time deltas | Sum per app group. |
| GPU per app | perf counter `\GPU Engine(*)\Utilization Percentage` (instance names contain `pid_N`) | Read every ~15 s; it's heavier. |
| Heat / throttling | `\Processor Information(_Total)\% Processor Performance` | Windows has **no reliable temperature API without admin and a kernel driver**. Use "busy + performance dropping" as the heat proxy. Say so in "Why?". |
| Battery | `GetSystemPowerStatus` and `Windows.System.Power.PowerManager` | Percent, charging, energy saver on/off. No public per-app watts API: rank apps by CPU+GPU share instead. |
| Disk | `DriveInfo` for the system drive | Free % and free GB. |
| Recycle Bin | `SHQueryRecycleBin` | Size and item count. |
| Listening ports | `GetExtendedTcpTable` (listener table with owner PID) | For "local servers running" in the report. |
| Quiet state | `SHQueryUserNotificationState`, camera/mic in-use registry (`CapabilityAccessManager\ConsentStore`, `LastUsedTimeStop = 0`) | Full-screen app, presentation mode, Do Not Disturb, camera or mic on. |

**App grouping rule:** group by executable path. Merge child processes into the
top-level app (Chrome helpers → "Google Chrome"). Display name and icon come from
the exe's version info and icon.

**Done when:** `Sprout.Probe` prints live readings and the top 5 apps by memory
and CPU every 5 s, and Probe itself stays under 1% CPU.

## Part 2: Mood engine (`Sprout.Core`)

**What it does:** turns readings into one mood, one culprit and a set of offered
fixes. Pure logic, fully unit-tested with fake sensors and a fake clock.

Starting thresholds (all configurable, tune them later):

| Mood | Triggers when (sustained) | Recovers when |
|---|---|---|
| Wilted | available RAM < 10% **and** (commit > 90% of limit **or** hard faults high), for 2 min | available RAM > 15% for 1 min |
| Scorched | total CPU > 85% for 5 min, **or** busy and processor performance < 70% for 2 min | CPU < 60% for 1 min |
| Drowsy | on battery, < 20%, not charging | charging, or > 25% |
| Root-bound | system drive < 10% free **or** < 10 GB free | > 12% and > 12 GB |
| Thriving | none of the above | n/a |

- **Worst wins:** priority Wilted > Scorched > Root-bound > Drowsy (tunable).
- **Hysteresis:** separate enter/exit thresholds so the mood doesn't flicker.
- **Culprit:** the app group most responsible (top memory for Wilted, top CPU/GPU
  for Scorched, top CPU+GPU on battery for Drowsy, biggest clean-up candidate for
  Root-bound).
- **"Allowed to be busy":** the user can mark an app as expected to be busy for
  1 hour, today, or always. It's excluded from culprit choice and CPU totals.
- **Baseline:** rolling median of each signal per hour of day, as "normal for
  this PC". "Why?" compares against it.
- **Explanation object:** every mood carries the numbers, thresholds and
  durations behind it.

**Done when:** tests cover every trigger, recovery, the timing rules, worst-wins,
the busy-list exclusion and flicker prevention.

## Part 3: Tray and flyout (`Sprout.App`)

**What it does:** shows the character in the tray, and a small panel when clicked.

- Tray icon drawn per mood at 16/20/24/32 px, for light and dark taskbars.
- Tooltip: name + one-line status.
- Left click opens the **flyout**: a borderless window positioned above the
  tray icon (`Shell_NotifyIconGetRect`), closes when it loses focus. It contains
  the character (larger, animated), a one-line summary, four gauges
  (Memory, Heat, Battery, Space) with a reason line each, the culprit with
  **Fix**, **Why?** and **Not now**, and Report / Settings buttons.
- Right click opens a menu: Open, Report, Pause nudges 1 h, Settings, Quit.
- Global hotkey opens the flyout (`RegisterHotKey`, default `Ctrl+Alt+H`,
  configurable).
- Windows 11 hides new tray icons in the overflow. Onboarding shows how to
  keep Sprout visible (Settings → Personalization → Taskbar → Other system
  tray icons).

**Done when:** the icon changes with the mood (test via simulate mode), the flyout
shows live gauges, and the hotkey works.

## Part 4: Actions and confirm flow (`Sprout.Windows` + `Sprout.App`)

**What it does:** carries out fixes, only after confirmation.

| Action | How | Watch out for |
|---|---|---|
| Quit app | `Process.CloseMainWindow` (asks the app to close normally), wait up to 10 s | Many apps (Discord, Slack, Teams, Spotify) **close to tray** instead of quitting. Detect "window gone but process alive" and offer a clearly worded **Force quit** (may lose unsaved work). |
| Restart app | Save exe path and command line, quit as above, relaunch non-elevated with the same arguments | Store/packaged apps relaunch via `shell:AppsFolder\<AUMID>`. |
| Empty Recycle Bin | `SHEmptyRecycleBin` after confirm | Show size first. |
| Stop local server | Show process + port; graceful close if it has a window, otherwise a confirmed force stop | Never touch system services. |
| Energy saver | Open the Windows energy saver settings page | Apps can't toggle it directly. |
| Calm it down (optional) | Put a busy app into a low-power, low-priority mode instead of quitting it, like Task Manager's Efficiency mode | Research the exact public API first with REA (`plan/docs/REA.md`, Use 1). Undo on request or when the app is no longer busy. |
| Dev caches | Show the exact command (e.g. `npm cache clean --force`, `dotnet nuget locals all --clear`, `pip cache purge`, `docker system prune`) and a Copy button; Run only after a second confirm | Never delete folders directly. |

- One confirm dialog for everything: what, which app, what could be lost.
- Protected-process list enforced in Core (see CLAUDE.md rule 2).
- Log every action to history.

**Done when:** each action works on a test app (Notepad, a dummy console server)
and protected processes can't be selected.

## Part 5: Notifications ("nudges") (`Sprout.App`)

**What it does:** tells you when a mood has lasted, with a fix button.

- Windows toasts with actions: **Fix it**, **Why?**, **Not today**. Fix runs the
  same confirm flow as the flyout.
- Unpackaged apps need an AppUserModelID and Start-menu shortcut for reliable
  toasts; use a library that handles this.
- **Quiet mode:** hold nudges while the camera or mic is on, an app is full
  screen, or presentation/Do Not Disturb is on; send only if the problem is still
  there afterwards.
- Rate limit: at most one nudge per problem per 30 min; "Not today" snoozes until
  midnight.
- Optional nightly recap: one line about the day, at a chosen time.

**Done when:** a simulated Wilted mood produces a toast whose Fix button opens the
confirm flow, and nudges stay quiet during a full-screen video.

**As built** (defaults chosen to get it working; all easy to change):

- The rules live in `Sprout.Core/Nudges` (`NudgePlanner`, `RecapPlanner`) and are
  tested with a fake clock. The Windows side is `Sprout.App/Nudges`.
- No library: Sprout calls Windows' notification API directly and writes its own
  Start-menu shortcut carrying the AppUserModelID (`Sprout.lnk`). Without that
  shortcut Windows files the notifications away without showing a banner.
- A "problem" is one mood. The first nudge comes after the mood has shown for
  1 minute. While the same problem goes on, reminders back off: 30 min, 2 h,
  then every 8 h.
- No nudge while the flyout or the confirm dialog is open, and opening the flyout
  or pressing "Not now" there counts as having been told.
- "Fix it" opens the confirm dialog only if that fix is still on offer; otherwise
  it opens the flyout. "Why?" opens the flyout with the numbers showing.
- A nudge is taken off the screen when its problem ends, and all of them when
  Sprout closes. Nudges are silent.
- The line under the text is always "Fix it asks you first.": Windows shows four
  lines and cuts the rest, so it must not grow with an app's name.
- The recap counts time since Sprout started that day (it will read history once
  Part 6 exists), skips problems shorter than a minute, and needs 10 minutes of
  watching before it has anything to say.
- Simulate mode is a separate app to Windows ("Sprout (simulated)"), says the
  readings are made up, and removes its shortcut on exit. For trying nudges:
  `--fast-nudges`, `--quiet`, and two items in the tray's Simulate menu.

## Part 6: History and report (`Sprout.App` + `Sprout.Core`)

**What it does:** remembers the week and explains it.

- SQLite at `%LocalAppData%\Sprout\history.db`. One row per minute (aggregated,
  not every sample) plus per-app top-N per minute. Keep 7 days.
- **Report window:** mood timeline (today / 7 days), live per-app table with
  Quit/Restart, "who caused the most trouble this week", growing apps (leaks),
  listening ports, Recycle Bin / Downloads / TEMP sizes, and dev leftovers with
  their clean commands.
- **Leak detection:** per-app private bytes over hours; flag steady growth (e.g.
  > 300 MB/hour for 2+ hours and over 1.5 GB). Offer Restart.
- **Dev leftovers:** scan only folders the user picks (e.g. their code folder)
  for `node_modules`, `bin`/`obj`, `.venv`; plus known caches (`~/.nuget/packages`,
  `%LocalAppData%\npm-cache`, `%LocalAppData%\pip\Cache`, `~/.gradle/caches`,
  Docker/WSL disk images). Background, throttled, cached.

**Done when:** after a day of running, the report shows a real timeline and
per-app table, and the database stays small (< 20 MB).

**As built** (defaults chosen to get it working; all easy to change):

- The rules live in `Sprout.Core/Report` (timeline, trouble ranking, the weekly
  digest, which leftovers count, which rows are protected) and are tested with
  made-up history. The window is `Sprout.App/Report`.
- One normal, resizable window that scrolls, opened from the tray menu or the
  flyout's "Report". Today / 7 days is a switch at the top. It follows the
  Windows light or dark theme.
- **Every button asks first.** A button in the report only hands a fix to the
  same confirm dialog the flyout uses; the report never runs anything itself.
- The live table offers Quit only; Restart is offered for apps that keep growing.
  Protected apps get no button, and protected ports are summed up in one line.
- "Behind the trouble" names, for each problem minute, the app using the most
  memory or the most processor. Minutes with no app behind them (a full drive)
  are counted in a footnote.
- Downloads, temporary files and project leftovers are **size plus "Open
  folder" only**: Sprout never deletes a folder. The Recycle Bin and the known
  caches offer a fix, and a cache's fix is the tool's own clean-up command.
- Known caches: npm, pnpm, Yarn, NuGet, pip, Go build, Gradle, Docker's disk
  image. One under 10 MB is not listed.
- Project leftovers (`node_modules`, `.venv`/`venv`, `bin`/`obj` beside a .NET
  project, `target` beside `Cargo.toml`) are searched only in folders the user
  adds in the report (saved as `CleanupScanFolders`): 6 levels deep, 20 MB or
  more, the 12 largest.
- Measuring adds up file sizes and never opens a file. It runs on one
  low-priority background thread, skips links and cloud placeholder files, and
  is cached (Recycle Bin 1 minute, folders 10 minutes). "Refresh" measures again.
- History is recorded in live mode only: one row a minute, written as the
  monitor samples. In simulate mode the whole report is made up and says so,
  and nothing on the PC is measured.
- Times are shown in 24-hour form.

## Part 7: Character, growth and art (`Sprout.App` + `work/assets/`)

**What it does:** makes it charming.

- Original pixel-art sprites for each mood and growth stage (start with simple
  code-drawn placeholders; replace with hand-made art later, e.g. in Aseprite).
- Idle animation (gentle sway), mood transitions, petting trick on click.
- **Growth:** earns growth from healthy hours and from problems you fixed. Stages
  at roughly day 0 / 1 / 7 / 30 of use. Never dies, never shames.
- Unlockables tied to streaks: pots, leaf colours, a flower.
- Naming at first run.
- Optional share card: PNG of Sprout, its mood, age and streak.

**Done when:** all moods and stages have sprites, and growth progresses
correctly with a fake clock in tests.

## Part 8: Settings, startup and onboarding (`Sprout.App`)

- Settings JSON in `%LocalAppData%\Sprout\settings.json`.
- Start with Windows (HKCU `Run` key), asked at first run.
- Never-quit list, allowed-to-be-busy list, thresholds (advanced), hotkey, nudge
  and recap options, appearance (light/dark/system), simulate mode (dev only).
- Single instance (named mutex); a second launch opens the flyout.
- First run: name the plant, start-with-Windows choice, tray-visibility tip.

**As built** (defaults chosen to get it working; all easy to change):

- The editing rules live in `Sprout.Core/Settings` (tidying a name, the two app
  lists, the recap time, the simple limits, and which parts of the settings
  changed) and are tested everywhere. The windows are `Sprout.App/Settings` and
  `Sprout.App/Onboarding`.
- **Settings save as you go.** There is no OK or Cancel: each change is written
  to settings.json at once and the running app follows it without a restart
  (name, hotkey, theme, nudges, limits, both app lists, project folders). Each
  save changes only its own setting in the file as it is at that moment, so a
  hand edit made meanwhile is kept, and the window shows it when it comes back
  to the front. Only simulate mode waits for the next start.
- **Start with Windows** is one value under the current user's `Run` key: no
  admin, and unticking removes it. If the user switched Sprout off in Windows'
  own Startup apps list, that switch wins and Settings says so. Simulate mode
  saves the choice but never tells Windows. A development build never repoints
  an existing entry at itself.
- **Reminders** about a problem that stays: less often each time (the default,
  as before), at the same pace, or only once. The gap is 15 or 30 minutes, 1 or
  2 hours. The daily recap is off until ticked and then suggests 21:00. "Not
  now" in the flyout stays at 30 minutes and has no setting.
- **Never quit** takes a program name ("code.exe") or a full path; Browse adds
  the name, which still fits after the program updates into a new folder.
  **Allowed to be busy** needs a full path, because that is how the mood engine
  tells apps apart, and what is added here is allowed always. The built-in
  protections can't be switched off.
- **Advanced** shows seven limits (when Wilted, Scorched, Drowsy and Root-bound
  start). The matching "recovered" values keep their distance by themselves.
  After a change the mood engine starts its timing afresh. The other thresholds
  stay in settings.json for hand editing.
- **The welcome** is three small steps: name, start with Windows (suggested, but
  only saved when Next is pressed), and how to keep the tray icon in view, with
  a button that opens Windows' taskbar settings. Closing it early counts as
  shown. It opens by itself on the first live run only, and again from Settings.
- Local AI sharing has no switch yet; Part 9 adds it with the feature.

## Part 9: Local AI sharing (`Sprout.Mcp`, opt-in)

**What it does:** lets Claude (or any MCP client) ask "why is my PC slow?".

- Off by default. When on, Sprout writes a read-only `status.json` (mood,
  culprit, top apps, last 24 h summary), and `Sprout.Mcp` exposes it over stdio
  using the official C# MCP SDK.
- Tools: `get_status`, `get_top_apps`, `get_mood_history`. **Read-only**: no actions
  through MCP.

## Part 10: Performance, packaging and release

- Measure Sprout's own CPU/RAM over an hour; meet the budget in CLAUDE.md.
- `dotnet publish` self-contained, win-x64 (done: `work/installer/build.ps1`; win-arm64
  runs the x64 build, a native one can come later).
- Installer: Inno Setup, per user, no admin (done: `work/installer/`, released by
  `.github/workflows/release.yml`). Auto-updates: not yet; the optional update check
  is its own piece of work.
- Code signing to avoid SmartScreen warnings (e.g. Azure Trusted Signing).
- Licensing/payments only if you decide to sell it: add later, offline grace period.
- Audit the release build with REA before publishing (see `plan/docs/REA.md`).

## Build order

1. Setup → 2. Sensors + Probe → 3. Mood engine → 4. Tray + flyout →
5. Actions → 6. Notifications → 7. History + report → 8. Character + growth →
9. Settings + onboarding → 10. MCP → 11. Performance + packaging.

The prompts for each step are in `plan/docs/PROMPTS.md`.
