# Sprout

[![CI](https://github.com/solarboolar/sprout/actions/workflows/ci.yml/badge.svg)](https://github.com/solarboolar/sprout/actions/workflows/ci.yml)

A small plant creature that lives in the Windows system tray. Its mood shows how
your PC is doing (memory, heat, battery, disk). When something's wrong it names
the app responsible and offers a fix, and it always asks before doing anything.

**Status:** early. The foundation is built; the parts are being built in parallel.

- Project brief and rules: [`CLAUDE.md`](CLAUDE.md)
- Plan, phases and prompts: [`plan/`](plan/README.md)
- Code: [`work/`](work) (.NET 10, WPF)

## Download and install

1. Download **[Sprout-Setup.exe](https://github.com/solarboolar/sprout/releases/latest/download/Sprout-Setup.exe)**
   (or pick a version on the [Releases page](https://github.com/solarboolar/sprout/releases)).
2. Double-click it and choose **Install**.
3. Sprout starts and sits in the system tray, next to the clock. On its first run it asks
   whether it should start with Windows.

That's all: no .NET to install, no terminal, no administrator rights. Sprout is installed for
you alone, with a Start menu shortcut and, unless you untick it, one on the desktop.

- **"Windows protected your PC"?** The installer isn't code-signed yet, so Windows
  SmartScreen may warn about it. Choose **More info**, then **Run anyway**.
- **Can't see the icon?** Windows tucks new tray icons behind the **^** arrow next to the
  clock. Drag Sprout out of there to keep it in view.
- **Updating:** download the newer `Sprout-Setup.exe` and run it. It closes the running
  Sprout, replaces it and keeps your settings, history and plant.
- **Uninstalling:** Windows Settings → Apps → Installed apps → Sprout → Uninstall. It asks
  whether to also delete what Sprout saved; choosing No keeps it for next time.
- **Needs:** Windows 10 (version 2004 or newer) or Windows 11, 64-bit.

How the installer is built and released: [`work/installer/`](work/installer/README.md).

## Build

Requires the .NET 10 SDK.

```powershell
dotnet build work/Sprout.slnx
dotnet test work/Sprout.slnx
```

Windows-only projects compile on Linux/macOS but only run on Windows.
