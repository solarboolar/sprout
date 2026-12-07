# Sprout's installer

`Sprout-Setup.exe` is the one file people download. Double-clicking it installs Sprout for
the person signed in: no administrator rights, no .NET to install first, no terminal.

| File | What it is |
|---|---|
| `Sprout.iss` | The installer itself, an [Inno Setup](https://jrsoftware.org/isinfo.php) script. |
| `build.ps1` | Publishes the app and packs it into `work/artifacts/Sprout-Setup.exe`. |
| `smoke-test.ps1` | Tries the installer out for real. GitHub Actions only (see below). |
| `screenshots.ps1` | Takes pictures of the install window and Sprout's first start, for reviewing pull requests. GitHub Actions only. |

## What installing does

- Copies Sprout, with its own copy of .NET, to `%LocalAppData%\Programs\Sprout`.
- Adds a Start menu shortcut, and a desktop shortcut unless that box is unticked.
- Lists Sprout under Settings → Apps → Installed apps, with an uninstaller.
- Offers to start Sprout when it finishes.

It does not decide whether Sprout starts with Windows. Sprout's own welcome asks that on
the first run and Settings can change it later, so there is one switch and it lives in the
app. The uninstaller takes that startup entry away again.

It does make sure the installed Sprout is the one in charge. If another Sprout is running
(an older copy, or one started from another folder), the installer asks it to quit, because
the installed one would otherwise only hand over to it. And if a startup entry for Sprout
already exists, it is pointed at the installed program. A build made while developing never
writes that entry in the first place.

What Sprout saves (settings, history, the plant) lives in `%LocalAppData%\Sprout`, a
different folder. Updating never touches it. Uninstalling asks before deleting it, and the
answer defaults to keeping it.

Updating or uninstalling first closes the Sprout that is running, by starting
`Sprout.exe --quit`: the same as choosing Quit in the tray menu, so the plant is saved.

## Why Inno Setup

- It installs per user without administrator rights, which is how Sprout runs anyway.
- It gives a familiar, short install window, an entry in Installed apps and an uninstaller,
  and it updates in place when a newer installer is run.
- It needs nothing inside the app: no extra package, no network call.

Velopack, the other candidate, adds automatic updates. That is a feature of its own (a
network call, a setting, a way to say "not now"), and by default it installs into
`%LocalAppData%\Sprout`, the folder Sprout keeps its data in. Automatic updates can still
be added later; until then, updating means running the newer installer.

## Building it yourself

On Windows, with the .NET 10 SDK and Inno Setup 6.3 or newer installed
(`winget install JRSoftware.InnoSetup`):

```powershell
./work/installer/build.ps1 -Version 1.1.0
```

The installer and its SHA-256 checksum land in `work/artifacts/`, which git ignores.

## Releasing

Releases are built by GitHub Actions (`.github/workflows/release.yml`), never by hand, so
every published installer comes from a tested commit on a clean machine.

Either:

- push a version tag: `git tag v1.1.0` then `git push origin v1.1.0`, or
- on GitHub: **Actions → Installer → Run workflow**, type the version (`1.1.0`) and run it
  on `main`.

The workflow then runs every test, builds the installer, tries it out (below) and publishes
a GitHub Release named after the version with `Sprout-Setup.exe` attached. The top README
links straight to the newest installer (`releases/latest/download/Sprout-Setup.exe`), so the
file must keep that name.

**Only one release is kept.** Once the new release is up with its installer, the workflow
removes the older releases and their tags, so the Releases page only ever offers the current
Sprout. The history stays in git and in the merged pull requests. A version with a suffix,
such as `1.2.0-beta.1`, is published as a pre-release: it does not become "latest" and
removes nothing, and the next full release clears it away with the rest. The same clean-up
can be run on its own: **Actions → Tidy releases → Run workflow** keeps the newest release
and removes the others (`.github/workflows/tidy-releases.yml`).

Running the workflow with no version only builds and tries the installer, and keeps it on
the run's page for 14 days. Pull requests that change the installer do the same.

## What gets tried automatically

`smoke-test.ps1` runs on the GitHub Actions Windows runner, a clean machine that is thrown
away afterwards. It installs silently, then checks that:

- the files, both shortcuts and the Installed apps entry are there, with the right version;
- Sprout starts and keeps running, and a second launch does not start a second Sprout;
- with "start with Windows" chosen, Sprout registers the installed `Sprout.exe` to start
  at sign-in;
- `Sprout.exe --quit` closes it, and the plant is saved on the way out;
- installing over a running Sprout closes it first and keeps the settings;
- uninstalling a running Sprout removes the program, the shortcuts, the Installed apps
  entry and the startup entry, and keeps what Sprout saved.
- installing while a Sprout from another folder is running closes that one and points the
  startup entry at the installed Sprout;
- starting the installed Sprout while another copy is running repairs the startup entry
  even though it hands over to that copy.

It refuses to run anywhere else: it writes Sprout's settings file, so on a PC where Sprout
is in use it would overwrite real settings.

## Not covered yet

- **Code signing.** The installer is unsigned, so SmartScreen warns on first download
  ("More info", then "Run anyway"). Signing needs a certificate: Azure Trusted Signing
  (paid, monthly) or SignPath Foundation (free for open-source projects, by application).
- **Automatic updates**, as described above.
- **A native ARM64 build.** ARM64 PCs run the x64 build.
