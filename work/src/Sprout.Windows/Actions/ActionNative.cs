using System.Runtime.InteropServices;

namespace Sprout.Windows.Actions;

/// <summary>
/// P/Invoke declarations for the actions. Unlike the sensors' declarations, some of these
/// change things (close a window, end a process, empty the Recycle Bin), so every caller
/// sits behind the confirm flow and the protection policy. Nothing here needs admin.
/// </summary>
internal static unsafe partial class ActionNative
{
    // ---- user32: windows ----------------------------------------------------------------

    internal const uint WM_CLOSE = 0x0010;

    /// <summary>Queues the message and returns at once, so a frozen app can't stall Sprout.</summary>
    [LibraryImport("user32.dll", EntryPoint = "PostMessageW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool PostMessage(nint window, uint message, nuint wParam, nint lParam);

    [LibraryImport("user32.dll", EntryPoint = "FindWindowExW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial nint FindWindowEx(nint parent, nint childAfter, string? className, string? windowName);

    [LibraryImport("user32.dll", EntryPoint = "GetClassNameW")]
    internal static partial int GetClassName(nint window, char* className, int maxCount);

    // ---- kernel32: processes ------------------------------------------------------------

    internal const uint PROCESS_TERMINATE = 0x0001;
    internal const uint SYNCHRONIZE = 0x00100000;
    internal const uint WAIT_OBJECT_0 = 0;
    internal const int ERROR_INVALID_PARAMETER = 87;
    internal const int ERROR_MORE_DATA = 234;

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool TerminateProcess(nint process, uint exitCode);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    internal static partial uint WaitForSingleObject(nint handle, uint milliseconds);

    /// <summary>Times are FILETIME values. The creation time tells a process from a later one that reused its ID.</summary>
    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetProcessTimes(nint process, out long creationTime, out long exitTime, out long kernelTime, out long userTime);

    [LibraryImport("kernel32.dll")]
    internal static partial nint GetCurrentProcess();

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool ProcessIdToSessionId(uint processId, out uint sessionId);

    /// <summary>Returns 0 and the app's ID for Store/MSIX apps; an error for ordinary programs.</summary>
    [LibraryImport("kernel32.dll")]
    internal static partial int GetApplicationUserModelId(nint process, ref uint length, char* applicationUserModelId);

    // ---- ntdll: a process's command line, without reading its memory -------------------

    internal const int ProcessCommandLineInformation = 60;

    [LibraryImport("ntdll.dll")]
    internal static partial int NtQueryInformationProcess(nint process, int informationClass, void* information, uint length, out uint returnLength);

    // ---- advapi32: is a process elevated? ------------------------------------------------

    internal const uint TOKEN_QUERY = 0x0008;
    internal const int TokenElevation = 20;

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool OpenProcessToken(nint process, uint desiredAccess, out nint token);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetTokenInformation(nint token, int informationClass, void* information, uint length, out uint returnLength);

    // ---- advapi32: which processes host Windows services --------------------------------

    internal const uint SC_MANAGER_CONNECT = 0x0001;
    internal const uint SC_MANAGER_ENUMERATE_SERVICE = 0x0004;
    internal const int SC_ENUM_PROCESS_INFO = 0;
    internal const uint SERVICE_WIN32 = 0x00000030;
    internal const uint SERVICE_ACTIVE = 0x00000001;

    [StructLayout(LayoutKind.Sequential)]
    internal struct ENUM_SERVICE_STATUS_PROCESS
    {
        public nint ServiceName;
        public nint DisplayName;
        public uint ServiceType;
        public uint CurrentState;
        public uint ControlsAccepted;
        public uint Win32ExitCode;
        public uint ServiceSpecificExitCode;
        public uint CheckPoint;
        public uint WaitHint;
        public uint ProcessId;
        public uint ServiceFlags;
    }

    [LibraryImport("advapi32.dll", EntryPoint = "OpenSCManagerW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    internal static partial nint OpenSCManager(string? machineName, string? databaseName, uint desiredAccess);

    [LibraryImport("advapi32.dll", EntryPoint = "EnumServicesStatusExW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool EnumServicesStatusEx(
        nint serviceManager,
        int infoLevel,
        uint serviceType,
        uint serviceState,
        byte* services,
        uint bufferSize,
        out uint bytesNeeded,
        out uint servicesReturned,
        ref uint resumeHandle,
        string? groupName);

    [LibraryImport("advapi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool CloseServiceHandle(nint handle);

    // ---- shell32 ------------------------------------------------------------------------

    internal const uint SHERB_NOCONFIRMATION = 0x1;
    internal const uint SHERB_NOPROGRESSUI = 0x2;
    internal const uint SHERB_NOSOUND = 0x4;

    /// <summary>Sprout's own confirm dialog has already asked, so the Windows one is turned off.</summary>
    [LibraryImport("shell32.dll", EntryPoint = "SHEmptyRecycleBinW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial int SHEmptyRecycleBin(nint window, string? rootPath, uint flags);
}
