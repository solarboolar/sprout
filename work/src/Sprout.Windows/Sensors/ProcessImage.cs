using System.Collections.Concurrent;
using System.Diagnostics;
using static Sprout.Windows.Sensors.SensorNative;

namespace Sprout.Windows.Sensors;

/// <summary>Where a process's executable lives and whether it is a Store/MSIX app.</summary>
/// <param name="ExecutablePath">Null for the few processes with no file behind them (System, Registry, Memory Compression).</param>
/// <param name="IsPackaged">Only known for processes we may open; false otherwise.</param>
internal readonly record struct ProcessImage(string? ExecutablePath, bool IsPackaged)
{
    public static readonly ProcessImage Unknown = new(null, false);

    /// <summary>
    /// Asks Windows for the executable path with the least access a process handle can have.
    /// That works without admin for the user's own apps. System services and protected
    /// processes refuse the handle, so for those the path is looked up by PID instead
    /// (<see cref="DevicePaths"/>), which needs no handle at all.
    /// </summary>
    public static unsafe ProcessImage Query(int pid)
    {
        if (pid <= 4)
        {
            return Unknown; // Idle and System have no executable file
        }

        var handle = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, (uint)pid);
        if (handle == 0)
        {
            return new ProcessImage(DevicePaths.TryGetExecutablePath(pid), false);
        }

        try
        {
            string? path = null;
            const int MaxPath = 1024;
            var buffer = stackalloc char[MaxPath];
            var size = (uint)MaxPath;
            if (QueryFullProcessImageNameW(handle, 0, buffer, ref size) && size > 0)
            {
                path = new string(buffer, 0, (int)size);
            }

            uint length = 0;
            var packaged = GetPackageFullName(handle, ref length, null) == ERROR_INSUFFICIENT_BUFFER;
            return new ProcessImage(path, packaged);
        }
        finally
        {
            CloseHandle(handle);
        }
    }
}

/// <summary>
/// Friendly app names from each executable's version info ("Google Chrome" rather than
/// "chrome.exe"), the same text Task Manager shows. Looked up once per executable and cached.
/// </summary>
internal sealed class AppNames
{
    private const int MaxEntries = 4096;
    private readonly ConcurrentDictionary<string, string> _byPath = new(StringComparer.OrdinalIgnoreCase);

    public string ForPath(string executablePath)
    {
        if (_byPath.TryGetValue(executablePath, out var cached))
        {
            return cached;
        }

        if (_byPath.Count >= MaxEntries)
        {
            _byPath.Clear();
        }

        var name = Lookup(executablePath);
        _byPath[executablePath] = name;
        return name;
    }

    /// <summary>For processes without a readable path: "svchost.exe" becomes "svchost".</summary>
    public static string ForImageName(string imageName) =>
        imageName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && imageName.Length > 4
            ? imageName[..^4]
            : imageName;

    private static string Lookup(string executablePath)
    {
        try
        {
            var info = FileVersionInfo.GetVersionInfo(executablePath);
            // The file description is what Task Manager shows. The product name is no use as a
            // fallback: dozens of different Windows programs all say "Microsoft Windows Operating System".
            var description = info.FileDescription?.Trim();
            if (!string.IsNullOrEmpty(description))
            {
                return description;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            // Fall through to the file name.
        }

        return ForImageName(Path.GetFileName(executablePath));
    }
}
