using System.Globalization;
using System.IO;
using Sprout.Core;

namespace Sprout.App;

/// <summary>
/// A tray app has no console, so problems go to a small text file in Sprout's data folder.
/// It stays on this PC and holds only Sprout's own errors.
/// </summary>
internal static class AppLog
{
    private const long MaxBytes = 256 * 1024;
    private static readonly object Gate = new();

    public static string File => Path.Combine(SproutPaths.DataDirectory, "sprout.log");

    /// <summary>
    /// Off until the app itself starts, so tests that use the app's classes never write
    /// into the real data folder.
    /// </summary>
    public static bool Enabled { get; set; }

    public static void Write(string message, Exception? exception = null)
    {
        if (!Enabled)
        {
            return;
        }

        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(SproutPaths.DataDirectory);
                var file = new FileInfo(File);
                if (file.Exists && file.Length > MaxBytes)
                {
                    file.Delete(); // our own log: start again rather than grow without end
                }

                var line = DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + "  " + message;
                if (exception is not null)
                {
                    line += Environment.NewLine + "    " + exception.GetType().Name + ": " + exception.Message;
                }

                System.IO.File.AppendAllText(File, line + Environment.NewLine);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Logging must never be the thing that breaks.
        }
    }
}
