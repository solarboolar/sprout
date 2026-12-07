using System.IO;
using System.Security;
using Microsoft.Win32;

namespace Sprout.App.Settings;

/// <summary>What Windows currently has on record about starting Sprout at sign-in.</summary>
internal enum StartupState
{
    /// <summary>Sprout is not in the list of programs to start.</summary>
    Off,

    /// <summary>Sprout starts when the user signs in.</summary>
    On,

    /// <summary>
    /// Sprout is in the list, but the user switched it off in Windows' own "Startup apps"
    /// (Task Manager or Settings). That switch is theirs: Sprout reports it and leaves it alone.
    /// </summary>
    SwitchedOffInWindows,
}

/// <summary>"Start with Windows", as far as Windows is concerned.</summary>
internal interface IStartupRegistration
{
    StartupState Read();

    /// <summary>Adds Sprout to, or takes it out of, the programs Windows starts at sign-in. False when Windows refused.</summary>
    bool Set(bool enabled);
}

/// <summary>
/// The real thing: one value under the current user's <c>Run</c> key. No admin rights
/// needed, nothing outside this user's own settings is touched, and switching it off
/// removes the value again (CLAUDE.md, hard rule 5).
/// </summary>
internal sealed class WindowsStartupRegistration : IStartupRegistration
{
    public const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    /// <summary>Where Windows keeps the on/off switches of its own "Startup apps" list.</summary>
    public const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

    public const string DefaultValueName = "Sprout";

    private readonly string _valueName;
    private readonly string _runKey;
    private readonly string _approvedKey;

    /// <param name="executablePath">The program to start; normally this Sprout.exe.</param>
    /// <param name="valueName">Tests use a name of their own, so they never touch Sprout's real entry.</param>
    public WindowsStartupRegistration(
        string? executablePath = null,
        string valueName = DefaultValueName,
        string runKey = RunKey,
        string approvedKey = ApprovedKey)
    {
        var executable = executablePath ?? Environment.ProcessPath ?? string.Empty;
        Command = executable.Length == 0 ? string.Empty : $"\"{executable}\"";
        _valueName = valueName;
        _runKey = runKey;
        _approvedKey = approvedKey;
    }

    /// <summary>What Windows runs at sign-in: the program's path in quotes, no arguments.</summary>
    public string Command { get; }

    public StartupState Read()
    {
        try
        {
            using var run = Registry.CurrentUser.OpenSubKey(_runKey);
            if (run?.GetValue(_valueName) is not string { Length: > 0 })
            {
                return StartupState.Off;
            }

            using var approved = Registry.CurrentUser.OpenSubKey(_approvedKey);
            return IsSwitchedOff(approved?.GetValue(_valueName) as byte[])
                ? StartupState.SwitchedOffInWindows
                : StartupState.On;
        }
        catch (Exception e) when (e is SecurityException or UnauthorizedAccessException or IOException)
        {
            AppLog.Write("The startup entry could not be read", e);
            return StartupState.Off;
        }
    }

    public bool Set(bool enabled)
    {
        try
        {
            if (enabled)
            {
                if (Command.Length == 0)
                {
                    return false;
                }

                using var run = Registry.CurrentUser.CreateSubKey(_runKey, writable: true);
                run.SetValue(_valueName, Command, RegistryValueKind.String);
            }
            else
            {
                using var run = Registry.CurrentUser.OpenSubKey(_runKey, writable: true);
                run?.DeleteValue(_valueName, throwOnMissingValue: false);
            }

            return true;
        }
        catch (Exception e) when (e is SecurityException or UnauthorizedAccessException or IOException)
        {
            AppLog.Write("The startup entry could not be changed", e);
            return false;
        }
    }

    /// <summary>
    /// Brings Windows in line with the setting when they disagree: the entry is missing, is
    /// still there after being switched off, or points at a Sprout.exe that has since moved.
    /// </summary>
    public void Reconcile(bool wanted)
    {
        try
        {
            using var run = Registry.CurrentUser.OpenSubKey(_runKey);
            var current = run?.GetValue(_valueName) as string;
            if (wanted ? !string.Equals(current, Command, StringComparison.OrdinalIgnoreCase) : current is not null)
            {
                Set(wanted);
            }
        }
        catch (Exception e) when (e is SecurityException or UnauthorizedAccessException or IOException)
        {
            AppLog.Write("The startup entry could not be checked", e);
        }
    }

    /// <summary>
    /// Windows writes a few bytes per startup program when it is switched on or off in Task
    /// Manager or Settings. The format is not documented; what is consistent is that an odd
    /// first byte (3) means switched off and an even one (2) means on. No entry means on.
    /// </summary>
    internal static bool IsSwitchedOff(byte[]? approved) => approved is { Length: > 0 } && (approved[0] & 1) == 1;
}

/// <summary>
/// Simulate mode and development builds: the choice is saved in the settings file like any
/// other, but Windows is not told, so trying things out never makes a build from the source
/// folder the program Windows starts at sign-in.
/// </summary>
internal sealed class PretendStartup : IStartupRegistration
{
    public StartupState Read() => StartupState.Off;

    public bool Set(bool enabled) => true;
}
