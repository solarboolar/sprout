<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="media/hero-dark.png">
    <img src="media/hero-light.png" width="880" alt="Sprout: a little plant that lives next to your clock. Its mood shows how your PC is doing. Five moods: Thriving, Wilted, Scorched, Drowsy and Root-bound.">
  </picture>
</p>

<p align="center">
  <a href="https://github.com/solarboolar/sprout/actions/workflows/ci.yml"><img src="https://github.com/solarboolar/sprout/actions/workflows/ci.yml/badge.svg" alt="CI"></a>
  <img src="https://img.shields.io/badge/Windows-10%20and%2011-2c7a3a" alt="Windows 10 and 11">
  <img src="https://img.shields.io/badge/.NET-10-2c7a3a" alt=".NET 10">
  <img src="https://img.shields.io/badge/account%20%2F%20tracking-none-2c7a3a" alt="No account, no tracking">
</p>

# Sprout

Sprout is a small potted plant that lives in the Windows system tray. When your PC
is fine, it's fine. When memory runs out, the processor is flat out, the battery is
low or the disk fills up, it shows it, tells you **which app is behind it**, and
offers a fix. It **always asks before it does anything**.

No dashboards to read and nothing to learn: one glance at the plant is the whole
status report.

**[Download](#download-and-install)** · [How it works](#how-it-works) ·
[What it promises](#what-sprout-promises) · [Where it stands](#where-it-stands) ·
[Build it yourself](#build-it-yourself)

> Every picture on this page was taken in Sprout's simulate mode. The apps and
> numbers in them are made up.

## One plant, five moods

The worst problem right now decides the mood.

| | Mood | What it means | What Sprout offers |
|:-:|---|---|---|
| <img src="media/moods/thriving.png" width="56" alt=""> | **Thriving** | Everything is fine. | Nothing. It leaves you alone. |
| <img src="media/moods/wilted.png" width="56" alt=""> | **Wilted** | Memory is running out. | Restart or quit the app using the most. |
| <img src="media/moods/scorched.png" width="56" alt=""> | **Scorched** | The processor is flat out, or the PC has slowed itself down to cope. | Quit the busiest app. |
| <img src="media/moods/drowsy.png" width="56" alt=""> | **Drowsy** | The battery is low and not charging. | Open Windows' energy saver settings. |
| <img src="media/moods/rootbound.png" width="56" alt=""> | **Root-bound** | The system drive is nearly full. | A report of what can be cleaned up. |

## How it works

### 1. Glance

Click the plant, or press `Ctrl+Alt+H` from anywhere. You get the mood in one
sentence, four gauges (memory, heat, battery, space) and, when something is wrong,
the app responsible.

<p align="center">
  <img align="top" src="media/screenshots/flyout-thriving-light.png" width="270" alt="The flyout when everything is fine">
  <img align="top" src="media/screenshots/flyout-wilted-light.png" width="270" alt="The flyout when memory is nearly full, naming the app using the most">
  <img align="top" src="media/screenshots/flyout-scorched-dark.png" width="270" alt="The flyout in dark mode when the PC is working too hard">
</p>

### 2. Ask why

Every mood can explain itself. **Why?** shows the real numbers, the limit they
crossed, how long it has lasted and what has to change for the mood to lift.

<p align="center">
  <img src="media/screenshots/flyout-why-dark.png" width="300" alt="Why? shows the numbers behind the mood, each with its limit">
</p>

### 3. Fix it, if you say so

Every fix goes through the same dialog. It says exactly what will happen and what
could be lost, and the keyboard starts on Cancel. Sprout never quits, deletes or
runs anything on its own.

<p align="center">
  <img align="top" src="media/screenshots/confirm-restart.png" width="330" alt="The confirm dialog for restarting an app: what happens, what could be lost">
  <img align="top" src="media/screenshots/confirm-clean-up-command.png" width="330" alt="The confirm dialog for a clean-up command, showing the exact command first">
</p>

## The rest of the app

<table>
<tr>
<td width="50%" valign="top">

**Nudges.** If a problem lasts, Sprout says so once, with Fix it, Why? and Not
today. It stays quiet during calls, full-screen apps and Do Not Disturb, and it
reminds you less often each time.

<img src="media/screenshots/nudge-wilted.png" width="400" alt="A Windows notification: Sprout is wilting, with Fix it, Why? and Not today">

</td>
<td width="50%" valign="top">

**A welcome that takes a minute.** Name your plant, choose whether it starts with
Windows, and see how to keep the icon next to the clock.

<img src="media/screenshots/welcome-1.png" width="400" alt="The first welcome step: Hello! I'm your new plant.">

</td>
</tr>
<tr>
<td width="50%" valign="top">

**The report.** A week of moods on a timeline, the apps behind the trouble, apps
whose memory keeps growing, local servers left running, and where disk space has
quietly gone. [See the whole report.](media/screenshots/report-week-light.png)

<img src="media/screenshots/report-window-dark.png" width="400" alt="The report window: a seven-day mood timeline and the apps behind the trouble">

</td>
<td width="50%" valign="top">

**Settings in plain words.** Apps Sprout should never offer to quit, apps that are
allowed to be busy, how often to nudge, and the limits behind each mood.
[See all the settings.](media/screenshots/settings-light.png)

<img src="media/screenshots/settings-top-light.png" width="400" alt="The top of the settings window: the plant's name, starting with Windows, the shortcut and appearance">

</td>
</tr>
</table>

### It grows with you

Hours spent thriving and problems you fix help the plant grow, from a seed to a
bloom over about a month. It never dies, never shrinks and never guilt-trips you.

<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="media/growth-dark.png">
    <img src="media/growth-light.png" width="640" alt="Growth stages: Seed, Sprout, Sapling, Bloom">
  </picture>
</p>

## What Sprout promises

- **It asks first.** No automatic quitting, killing or deleting, ever. For developer
  caches it shows the tool's own clean-up command and runs it only if you say yes.
- **It leaves the important things alone.** Windows itself, File Explorer, terminals
  and anything running as administrator are never offered for quitting. You can add
  your own apps to a "never quit" list.
- **It keeps to itself.** No account, no telemetry, no ads. Sprout makes no network
  calls. It never reads what is inside your files, only how big they are, and
  everything it remembers stays in one folder on your PC (`%LocalAppData%\Sprout`).
- **It needs no administrator rights.** Anything that would need them is skipped and
  explained.
- **It is built to be light.** It looks every five seconds, slows down when all is
  well, and does the heavy measuring at most once a minute in the background.
- **It can explain itself.** Every mood comes with the numbers behind it.

## Download and install

1. Download **[Sprout-Setup.exe](https://github.com/solarboolar/sprout/releases/latest/download/Sprout-Setup.exe)**.
   That link always gives the newest version; older ones are on the
   [Releases page](https://github.com/solarboolar/sprout/releases).
2. Double-click it and choose **Install**.
3. Sprout starts and sits in the system tray, next to the clock. On its first run it
   asks whether it should start with Windows.

That's all: no .NET to install, no terminal and no administrator rights. Sprout is
installed for you alone, with a Start menu shortcut and, unless you untick it, one on
the desktop. It needs Windows 10 (version 2004 or newer) or Windows 11, 64-bit.

- **"Windows protected your PC"?** The installer isn't code-signed yet, so Windows
  SmartScreen may warn about it. Choose **More info**, then **Run anyway**.
- **Can't see the icon?** Windows tucks new tray icons behind the **^** arrow next to
  the clock. Drag Sprout out of there to keep it in view.
- **Updating:** download the newer `Sprout-Setup.exe` and run it. It closes the
  running Sprout, replaces it and keeps your settings, history and plant.
- **Uninstalling:** Windows Settings → Apps → Installed apps → Sprout → Uninstall. It
  asks whether to also delete what Sprout saved; choosing No keeps it for next time.

Prefer to build it yourself? See [Build it yourself](#build-it-yourself). How the
installer is built and released: [`work/installer/`](work/installer/README.md).

## Where it stands

Sprout is an early preview. The tray icon, flyout, fixes, nudges, report, settings
and welcome are all built, and every rule behind a mood is covered by tests.

Still to come, or not yet checked on enough real PCs:

- No animation yet: the plant is a still picture in each mood.
- The streak rewards (new pots, leaf colours, a flower) are drawn but not shown in
  the app yet.
- Sprout's own use of the processor and memory has not been measured against its
  budget over a long run.
- The installer is not code-signed, so Windows SmartScreen will warn about it.
- Windows offers no dependable temperature reading without administrator rights, so
  "heat" is worked out from how busy the processor is and whether Windows has slowed
  it down. **Why?** says so.

"Sprout" is a working name and may change.

## For the curious

- **Your own art.** The character is a sprite pack: a folder of images. Drop your own
  picture into `%LocalAppData%\Sprout\sprites` and Sprout uses it, no rebuild needed.
  See [`work/assets/`](work/assets/README.md).
- **AI agents.** [`Sprout.Mcp`](work/src/Sprout.Mcp/README.md) is an optional,
  read-only, local server that lets an agent such as Claude Code ask "why is my PC
  slow?". It can't change anything, and it is off unless you turn sharing on.
- **Original work.** The idea of a tray companion for PC health was inspired by a
  macOS app. Sprout's name, character, art, words and limits are its own.

## Build it yourself

Requires the .NET 10 SDK.

```powershell
dotnet build work/Sprout.slnx
dotnet test work/Sprout.slnx
dotnet run --project work/src/Sprout.App -- --simulate
```

`--simulate` starts Sprout with made-up readings, so you can see every mood without
breaking your PC. The Windows-only projects compile on Linux and macOS but only run
on Windows.

- Project brief and rules: [`CLAUDE.md`](CLAUDE.md)
- Plan, phases and prompts: [`plan/`](plan/README.md)
- Code: [`work/`](work) (C#, .NET 10, WPF)
- Pictures, pitch and post outlines for talking about Sprout: [`media/`](media/README.md)
