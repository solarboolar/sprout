# Using REA in the Sprout project

REA (Reverse Engineer Anything) is installed on this PC and connected to Claude
Code. On Windows it decompiles native programs with Ghidra and reads Electron/
JavaScript apps, .NET assemblies, websites and archives.

Sprout is mostly ordinary Windows programming, so REA isn't needed for most
steps. It helps where the answer is hidden inside **someone else's shipped
program**, or where you want to see your **own release build** the way an outsider
would.

## Ground rules

- Analyze **copies**, kept in a folder outside the git repo (for example
  `D:\claude downloads\targets\`), never the installed originals.
- Only software you own or are allowed to analyze. Use what you learn to pick
  the right **documented** Windows APIs or to interoperate with an app; don't
  copy anyone's code or art into Sprout.
- Ask for evidence: function addresses, file paths, and what's confirmed vs.
  guessed.
- The first Ghidra analysis of a big program can take a few minutes.

---

## Use 1: Find how Windows gets numbers it doesn't document well

Windows has no simple API for some things Sprout wants: per-app power use,
"memory pressure", how Task Manager's **Efficiency mode** calms an app down.
Task Manager already shows all of these, so REA can show which Windows functions
it calls. Sprout then calls the same **public, documented** APIs itself.

Example payoff: if Efficiency mode turns out to be a documented process
power-throttling setting, Sprout gains a gentler fix: **"Calm it down"**
instead of "Quit it" for a busy app.

Prompt:

```
Use REA. I copied Task Manager to D:\claude downloads\targets\Taskmgr.exe.
I want to know which Windows APIs it uses for:
1. Turning on "Efficiency mode" for a process
2. The "Power usage" column in the Processes tab
3. Per-process GPU usage
List the imported functions and strings involved, find the code paths behind
each feature, and tell me which of those are public, documented Windows APIs
that Sprout can call as a normal (non-admin) user. Show evidence for each
claim and mark anything that's a guess. Don't write Sprout code yet.
```

(Copy it first: `Copy-Item C:\Windows\System32\Taskmgr.exe "D:\claude downloads\targets\"`.)
Microsoft's licence limits reverse engineering beyond what the law allows. Checking
which public APIs a program uses for interoperability is the light end of that.
Don't copy Microsoft code.

## Use 2: Make Quit and Restart work for apps that hide in the tray

Discord, Slack, Teams, Spotify and similar apps often **close to the tray**
instead of quitting, so a normal close doesn't free memory. Many are Electron
apps, which REA can read directly, so you can find out how each one really quits
and whether it restores your session after a restart.

Prompt:

```
Use REA on a copy of Discord's app at
D:\claude downloads\targets\Discord\resources\app.asar
(analyze-javascript-application). Find:
1. What happens when its main window gets a normal close request
2. Every real quit path (tray menu Quit, command-line flags, IPC messages)
3. Whether it restores its state after being restarted
Then tell me the most reliable way for Sprout to ask it to quit properly,
without force-killing it. Show the code locations you found.
```

Do the same for the 3–5 apps you use most, then add a small "how to quit this
app properly" table to Sprout (in `Sprout.Windows`) with what you learned.

## Use 3: Audit your own release build before you share or sell it

Before publishing, see what anyone could recover from Sprout's installer and
exe: leftover debug files (PDBs), readable strings, paths from your PC, and, if
you add licensing, how easy the licence check is to read. .NET apps decompile
easily, so this tells you what not to rely on.

Prompt:

```
Use REA to audit my release build at
D:\claude downloads\targets\Sprout-release\ (audit-release-exposure).
Report what's recoverable: debug symbols/PDBs, embedded paths or usernames,
secrets or keys, readable licence logic, anything unexpected that got bundled.
Rank the findings and tell me how to fix each in the build settings.
```

## Use 4: Compare two of your builds

Catch size creep and files that sneak into a release.

Prompt:

```
Use REA to compare my last two release builds
(compare-artifacts): D:\claude downloads\targets\Sprout-1.0.0\ and
D:\claude downloads\targets\Sprout-1.1.0\. What was added, removed or grew,
and is any of it unexpected?
```

---

## What REA is not for here

- **Not on the Mac app that inspired this.** It's a paid macOS product: build
  Sprout from its public description and your own ideas, not its code. Technically,
  it also wouldn't work: REA can't unpack macOS disk images, and its Windows
  Ghidra mode only opens Windows programs.
- **Not for normal Sprout coding.** Building sensors, UI and tests from our own
  source doesn't need REA.
