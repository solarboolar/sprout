# Actions

`WindowsAppActions` carries out the fixes defined in `Sprout.Core/Actions` (`FixOffer`
types). It acts; it does not ask. The confirm dialog comes first and lives in the app
(hard rule 1).

```csharp
var policy = WindowsAppActions.CreatePolicy(settings);          // never-quit list + facts about Sprout itself
IAppActions actions = new WindowsAppActions(policy, log: actionLog);
ActionResult result = await actions.ExecuteAsync(fix);          // only after the user confirmed
```

| Fix | What happens | Outcomes |
|---|---|---|
| `QuitAppFix` | Posts `WM_CLOSE` to the app's own windows (the same message the X button sends), then waits up to 10 s. | `Done` when every process has exited. `ClosedToTray` when the windows are gone but a process is still running (also when there was no window to ask). `StillRunning` when a window is still showing, for example a "save changes?" prompt. |
| `ForceQuitAppFix` | Ends the app's processes. | `Done`, or `Failed` when Windows refuses. |
| `RestartAppFix` | Reads how the app was started, quits it as above, and only if it really closed starts it again: Store/MSIX apps through `shell:AppsFolder\<AUMID>`, other apps with the same executable and arguments. | `Done`, the quit outcome (nothing is relaunched), or `Failed` when it closed but didn't come back. |
| `StopServerFix` | Checks the process still owns the port. If it has a window it is asked to close; otherwise it is ended. | `Done`, `Refused` when the port changed hands, `StillRunning`/`ClosedToTray` from the window path. |
| `EmptyRecycleBinFix` | `SHEmptyRecycleBin` for the system drive (the drive the disk sensor measures). | `Done` with the items and size freed, or `Failed`. |
| `OpenEnergySaverFix` | Opens `ms-settings:batterysaver`, the Settings page that holds energy saver. | `Done` or `Failed`. |
| `RunCleanupCommandFix` | Runs the command through `cmd.exe`, hidden, with no input, for at most 10 minutes. | `Done` on exit code 0, `Failed` with the code and the last output otherwise, `Refused` when the command isn't on the allowed list. |

Every result goes to the `IActionLog` passed in, including refusals.

## Protection

Before anything touches a process, the processes involved are read again and each one is
put through the `IProtectedProcessPolicy`. One protected process refuses the whole fix:
the result is `Refused` with the policy's reason, and nothing has happened. On top of the
policy, this layer always refuses the process it runs in and processes that belong to
another signed-in user.

The facts given to the policy (`ProcessInfo`) come from `ProcessInspector`:

- session: from the process list;
- service: the process hosts a running Windows service (`EnumServicesStatusEx`);
- elevated: from the process token. **A process that can't be inspected counts as elevated.**

`RestartAppFix` is refused outright when Sprout itself runs as administrator, because the
relaunched app would inherit administrator rights.

## Reach

An app fix acts on the processes whose executable is exactly the app's (`AppId`). Helper
programs with a different executable are not closed or ended directly; they normally exit
with their app. This keeps an action from reaching further than the app the user confirmed
(a browser opened from a chat app is not part of the chat app).

Processes are opened by ID and then checked against their start time, so a process ID that
Windows reused in the meantime is never acted on.

## Clean-up commands

Only command lines on `WindowsAppActionsOptions.AllowedCleanupCommands` run. The default is
`CleanupCommands.Known` in Core: each asks a tool to clear its own cache. Sprout never
deletes folders itself. A command with a line break or any text beyond a known command is
refused.

## Limits

- Quit is a request. An app that ignores `WM_CLOSE` stays open and is reported as such;
  nothing is ended without a `ForceQuitAppFix`.
- A restarted app starts in its own folder with Sprout's environment, not the folder and
  environment it first had. Store apps restart without their original arguments.
- The Recycle Bin of other drives is left alone unless `RecycleBinRoot` says otherwise.
- A console program started on its own is asked to close through its console window, like
  clicking that window's X.

## Tests

`tests/Sprout.Windows.Tests/Actions/` runs every action against a small test program
(`TestTargetProgram.cs`), built once per run into the temp folder and started under a
unique name, so no real app is ever a target. Tests against real Windows processes
(Explorer, service hosts, a terminal) only ever expect a refusal. The Recycle Bin test
only runs on a drive whose bin is empty, and empties only the files it put there.
