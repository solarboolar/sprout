# Sprout

[![CI](https://github.com/solarboolar/sprout/actions/workflows/ci.yml/badge.svg)](https://github.com/solarboolar/sprout/actions/workflows/ci.yml)

A small plant creature that lives in the Windows system tray. Its mood shows how
your PC is doing (memory, heat, battery, disk). When something's wrong it names
the app responsible and offers a fix, and it always asks before doing anything.

**Status:** early. The foundation is built; the parts are being built in parallel.

- Project brief and rules: [`CLAUDE.md`](CLAUDE.md)
- Plan, phases and prompts: [`plan/`](plan/README.md)
- Code: [`work/`](work) (.NET 10, WPF)

## Build

Requires the .NET 10 SDK.

```powershell
dotnet build work/Sprout.slnx
dotnet test work/Sprout.slnx
```

Windows-only projects compile on Linux/macOS but only run on Windows.
