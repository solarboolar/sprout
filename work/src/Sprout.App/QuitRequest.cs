using System.ComponentModel;
using System.Diagnostics;

namespace Sprout.App;

/// <summary>
/// <c>Sprout.exe --quit</c>: asks every Sprout this user has running to quit, the same way
/// Quit in the tray menu does, and returns once they have gone. The installer runs it before
/// it replaces or removes the program, so no file is in use and the plant is saved first.
/// </summary>
internal static class QuitRequest
{
    /// <summary>True when no Sprout is left running.</summary>
    /// <param name="timeout">How long a Sprout gets to save and leave. Ten seconds when null.</param>
    public static bool Run(TimeSpan? timeout = null)
    {
        var patience = timeout ?? TimeSpan.FromSeconds(10);
        var clock = Stopwatch.StartNew();

        // Not short-circuited: both get asked, whatever the first one answers.
        var gone = SingleInstance.RequestQuit(SingleInstance.LiveScope, patience)
            & SingleInstance.RequestQuit(SingleInstance.SimulateScope, patience);

        // A Sprout lets go of its mutex a moment before its process ends, and only then are
        // its files free to be replaced.
        return gone & WaitForCopiesOfThisProgram(patience - clock.Elapsed);
    }

    /// <summary>Waits for the other processes running this same Sprout.exe to end.</summary>
    private static bool WaitForCopiesOfThisProgram(TimeSpan timeout)
    {
        var path = Environment.ProcessPath;
        if (string.IsNullOrEmpty(path))
        {
            return true;
        }

        var clock = Stopwatch.StartNew();
        var allGone = true;
        using var self = Process.GetCurrentProcess();
        foreach (var other in Process.GetProcessesByName(self.ProcessName))
        {
            using (other)
            {
                try
                {
                    if (other.Id == self.Id
                        || other.SessionId != self.SessionId
                        || !string.Equals(other.MainModule?.FileName, path, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    var left = timeout - clock.Elapsed;
                    allGone &= other.WaitForExit(left > TimeSpan.Zero ? left : TimeSpan.Zero);
                }
                catch (Exception e) when (e is InvalidOperationException or Win32Exception or NotSupportedException)
                {
                    // It ended while we looked, or it isn't ours to look at: nothing to wait for.
                }
            }
        }

        return allGone;
    }
}
