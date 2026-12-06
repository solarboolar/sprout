using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace Sprout.Windows.Tests.Actions;

/// <summary>
/// The program the action tests act on, so that no real app is ever touched. This file is
/// compiled twice: into the test assembly (which keeps it building) and, by
/// <see cref="TestTargetApp"/>, into a small standalone exe that the tests start.
/// </summary>
/// <remarks>
/// Roles (first argument):
/// <list type="bullet">
/// <item><c>window</c>: shows a window and exits when asked to close, like a well-behaved app.</item>
/// <item><c>tray</c>: hides its window when asked to close and keeps running, like a chat app.</item>
/// <item><c>stubborn</c>: keeps its window open when asked to close, like an app with unsaved work.</item>
/// <item><c>idle</c>: no window, just runs.</item>
/// <item><c>listen</c>: no window, listens on a TCP port, like a dev server.</item>
/// <item><c>listen-window</c>: listens on a TCP port and shows a window that closes normally.</item>
/// </list>
/// <c>--ready &lt;file&gt;</c>: once up, appends a line "pid|port|arguments" to the file.
/// The program ends itself after two minutes so a failed test can't leave it behind.
/// </remarks>
public static class TestTargetProgram
{
    public const char ArgumentSeparator = '\u001f';

    private const uint WM_DESTROY = 0x0002;
    private const uint WM_CLOSE = 0x0010;
    private const int SW_HIDE = 0;
    private const int SW_SHOWNOACTIVATE = 4;
    private const uint WS_OVERLAPPEDWINDOW = 0x00CF0000;

    private static WndProc? s_wndProc; // keeps the callback alive for the life of the window
    private static string s_role = string.Empty;

    private delegate nint WndProc(nint window, uint message, nuint wParam, nint lParam);

    public static int Run(string[] args)
    {
        s_role = args.Length > 0 ? args[0] : string.Empty;
        var readyFile = ValueOf(args, "--ready");

        var lifetime = new Thread(static () =>
        {
            Thread.Sleep(TimeSpan.FromMinutes(2));
            Environment.Exit(3);
        })
        { IsBackground = true };
        lifetime.Start();

        var port = 0;
        TcpListener? listener = null;
        if (s_role is "listen" or "listen-window")
        {
            listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            port = ((IPEndPoint)listener.LocalEndpoint).Port;
        }

        void Ready()
        {
            if (readyFile is not null)
            {
                File.AppendAllText(readyFile, $"{Environment.ProcessId}|{port}|{string.Join(ArgumentSeparator, args)}{Environment.NewLine}");
            }
        }

        switch (s_role)
        {
            case "window" or "tray" or "stubborn" or "listen-window":
                RunWindow(Ready);
                return 0;
            case "idle" or "listen":
                Ready();
                Thread.Sleep(Timeout.Infinite);
                return 0;
            default:
                return 2;
        }
    }

    private static string? ValueOf(string[] args, string name)
    {
        var index = Array.IndexOf(args, name);
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }

    private static void RunWindow(Action ready)
    {
        const string ClassName = "SproutTestTargetWindow";
        s_wndProc = OnMessage;
        var windowClass = new WNDCLASSEXW
        {
            cbSize = (uint)Marshal.SizeOf<WNDCLASSEXW>(),
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(s_wndProc),
            hInstance = GetModuleHandleW(null),
            lpszClassName = ClassName,
        };
        if (RegisterClassExW(ref windowClass) == 0)
        {
            Environment.Exit(4);
        }

        var window = CreateWindowExW(0, ClassName, "Sprout test target", WS_OVERLAPPEDWINDOW, 40, 40, 320, 120, 0, 0, windowClass.hInstance, 0);
        if (window == 0)
        {
            Environment.Exit(5);
        }

        ShowWindow(window, SW_SHOWNOACTIVATE); // visible, without taking the keyboard away from anyone
        ready();

        while (GetMessageW(out var message, 0, 0, 0) > 0)
        {
            TranslateMessage(ref message);
            DispatchMessageW(ref message);
        }
    }

    private static nint OnMessage(nint window, uint message, nuint wParam, nint lParam)
    {
        switch (message)
        {
            case WM_CLOSE when s_role == "tray":
                ShowWindow(window, SW_HIDE);
                return 0;
            case WM_CLOSE when s_role == "stubborn":
                return 0;
            case WM_CLOSE:
                DestroyWindow(window);
                return 0;
            case WM_DESTROY:
                PostQuitMessage(0);
                return 0;
            default:
                return DefWindowProcW(window, message, wParam, lParam);
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEXW
    {
        public uint cbSize;
        public uint style;
        public nint lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public nint hInstance;
        public nint hIcon;
        public nint hCursor;
        public nint hbrBackground;
        public string? lpszMenuName;
        public string lpszClassName;
        public nint hIconSm;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public nint hwnd;
        public uint message;
        public nuint wParam;
        public nint lParam;
        public uint time;
        public int x;
        public int y;
        public uint lPrivate;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern nint GetModuleHandleW(string? moduleName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ushort RegisterClassExW(ref WNDCLASSEXW windowClass);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateWindowExW(
        uint exStyle, string className, string windowName, uint style,
        int x, int y, int width, int height, nint parent, nint menu, nint instance, nint param);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(nint window, int command);

    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(nint window);

    [DllImport("user32.dll")]
    private static extern void PostQuitMessage(int exitCode);

    [DllImport("user32.dll")]
    private static extern nint DefWindowProcW(nint window, uint message, nuint wParam, nint lParam);

    [DllImport("user32.dll")]
    private static extern int GetMessageW(out MSG message, nint window, uint filterMin, uint filterMax);

    [DllImport("user32.dll")]
    private static extern bool TranslateMessage(ref MSG message);

    [DllImport("user32.dll")]
    private static extern nint DispatchMessageW(ref MSG message);
}
