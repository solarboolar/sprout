using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

namespace Sprout.App.Nudges;

/// <summary>What a shortcut file says.</summary>
/// <param name="AppId">Its AppUserModelID: the name Windows files the app's notifications under.</param>
internal sealed record ShortcutInfo(string Target, string Arguments, string AppId);

/// <summary>
/// Reads and writes a .lnk file that carries an AppUserModelID. Windows only shows
/// notification banners from an unpackaged app once a Start-menu shortcut names the app this
/// way; without one they go straight to the notification centre, unseen.
/// </summary>
internal static class StartMenuShortcut
{
    private const int MaxPath = 1024;
    private const ushort VT_LPWSTR = 31;
    private const uint STGM_READ = 0;

    /// <summary>System.AppUserModel.ID.</summary>
    private static readonly Guid AppUserModelFormat = new("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3");

    public static void Write(string linkPath, ShortcutInfo info, string? iconPath = null, string? description = null)
    {
        var link = (IShellLinkW)new CShellLink();
        try
        {
            link.SetPath(info.Target);
            link.SetArguments(info.Arguments);
            if (Path.GetDirectoryName(info.Target) is { Length: > 0 } folder)
            {
                link.SetWorkingDirectory(folder);
            }

            if (!string.IsNullOrEmpty(description))
            {
                link.SetDescription(description);
            }

            if (!string.IsNullOrEmpty(iconPath))
            {
                link.SetIconLocation(iconPath, 0);
            }

            var store = (IPropertyStore)link;
            var key = new PROPERTYKEY { fmtid = AppUserModelFormat, pid = 5 };
            var value = new PROPVARIANT { vt = VT_LPWSTR, pointer = Marshal.StringToCoTaskMemUni(info.AppId) };
            try
            {
                store.SetValue(ref key, ref value);
                store.Commit();
            }
            finally
            {
                Marshal.FreeCoTaskMem(value.pointer);
            }

            Directory.CreateDirectory(Path.GetDirectoryName(linkPath)!);
            ((IPersistFile)link).Save(linkPath, true);
        }
        finally
        {
            Marshal.FinalReleaseComObject(link);
        }
    }

    /// <summary>Null when the file is missing or is not a shortcut Windows can read.</summary>
    public static ShortcutInfo? Read(string linkPath)
    {
        if (!File.Exists(linkPath))
        {
            return null;
        }

        var link = (IShellLinkW)new CShellLink();
        try
        {
            ((IPersistFile)link).Load(linkPath, (int)STGM_READ);

            var target = new StringBuilder(MaxPath);
            link.GetPath(target, target.Capacity, 0, 0);
            var arguments = new StringBuilder(MaxPath);
            link.GetArguments(arguments, arguments.Capacity);

            var appId = string.Empty;
            var store = (IPropertyStore)link;
            var key = new PROPERTYKEY { fmtid = AppUserModelFormat, pid = 5 };
            store.GetValue(ref key, out var value);
            try
            {
                if (value.vt == VT_LPWSTR && value.pointer != 0)
                {
                    appId = Marshal.PtrToStringUni(value.pointer) ?? string.Empty;
                }
            }
            finally
            {
                PropVariantClear(ref value);
            }

            return new ShortcutInfo(target.ToString(), arguments.ToString(), appId);
        }
        catch (Exception e) when (e is COMException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
        finally
        {
            Marshal.FinalReleaseComObject(link);
        }
    }

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PROPVARIANT value);

#pragma warning disable SA1307 // Win32 field names are kept as Windows documents them.

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct PROPERTYKEY
    {
        public Guid fmtid;
        public uint pid;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROPVARIANT
    {
        public ushort vt;
        public ushort reserved1;
        public ushort reserved2;
        public ushort reserved3;
        public nint pointer;
        public nint extra;
    }

#pragma warning restore SA1307

    [ComImport]
    [Guid("00021401-0000-0000-C000-000000000046")]
    private class CShellLink
    {
    }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("000214F9-0000-0000-C000-000000000046")]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int max, nint findData, uint flags);

        void GetIDList(out nint idList);

        void SetIDList(nint idList);

        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder name, int max);

        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);

        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder folder, int max);

        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string folder);

        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder arguments, int max);

        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string arguments);

        void GetHotkey(out short hotkey);

        void SetHotkey(short hotkey);

        void GetShowCmd(out int showCommand);

        void SetShowCmd(int showCommand);

        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder iconPath, int max, out int iconIndex);

        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string iconPath, int iconIndex);

        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, uint reserved);

        void Resolve(nint window, uint flags);

        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
    }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99")]
    private interface IPropertyStore
    {
        void GetCount(out uint count);

        void GetAt(uint index, out PROPERTYKEY key);

        void GetValue(ref PROPERTYKEY key, out PROPVARIANT value);

        void SetValue(ref PROPERTYKEY key, ref PROPVARIANT value);

        void Commit();
    }
}
