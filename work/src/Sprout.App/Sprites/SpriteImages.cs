using System.IO;
using System.Windows.Media.Imaging;
using Sprout.Core.Growth;
using Sprout.Core.Moods;

namespace Sprout.App.Sprites;

/// <summary>
/// Turns the files <see cref="SpriteLibrary"/> points at into images the UI can show.
/// The app never names an art file itself, so art can be swapped while Sprout runs:
/// drop a file in the user's sprite folder and the next <see cref="RefreshIfChanged"/> picks it up.
/// </summary>
internal sealed class SpriteImages
{
    private readonly SpriteLibrary _library;
    private readonly SpriteLibrary _builtIn;
    private readonly Dictionary<string, BitmapSource?> _bitmaps = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<(GrowthStage Stage, Mood Mood), BitmapSource?> _sprites = [];
    private string? _fingerprint;

    public SpriteImages(string builtInFolder, string? userFolder = null)
    {
        _library = new SpriteLibrary(userFolder ?? SpriteLibrary.UserFolder, builtInFolder);
        _builtIn = new SpriteLibrary(builtInFolder);
    }

    /// <summary>The sprite pack that ships next to Sprout.exe.</summary>
    public static string BuiltInFolder => Path.Combine(AppContext.BaseDirectory, "sprites");

    public SpriteLibrary Library => _library;

    /// <summary>Goes up by one each time the art on disk changed. Lets callers key their own caches.</summary>
    public int Version { get; private set; }

    /// <summary>
    /// True when any art file was added, removed or edited since the last call. Cheap (names,
    /// sizes and dates only), but still: call it when the flyout opens or about once a minute.
    /// </summary>
    public bool RefreshIfChanged()
    {
        var fingerprint = _library.Fingerprint();
        if (fingerprint == _fingerprint)
        {
            return false;
        }

        var first = _fingerprint is null;
        _fingerprint = fingerprint;
        _bitmaps.Clear();
        _sprites.Clear();
        if (first)
        {
            return false;
        }

        Version++;
        return true;
    }

    /// <summary>The character for this stage and mood, or null when no pack has one.</summary>
    public BitmapSource? Sprite(GrowthStage stage, Mood mood)
    {
        // Asked on every reading, so remember the answer: the library itself caches nothing
        // and would read the pack's manifest from disk each time.
        if (!_sprites.TryGetValue((stage, mood), out var sprite))
        {
            sprite = Bitmap(_library.SpriteFile(stage, mood)) ?? Bitmap(_builtIn.SpriteFile(stage, mood));
            _sprites[(stage, mood)] = sprite;
        }

        return sprite;
    }

    /// <summary>
    /// The tray icon for this mood, at the size the taskbar wants. The caller owns the icon
    /// and disposes it. Null when no pack has one.
    /// </summary>
    public System.Drawing.Icon? TrayIcon(Mood mood, TaskbarTheme taskbar, int size) =>
        Icon(_library, mood, taskbar, size) ?? Icon(_builtIn, mood, taskbar, size);

    private static System.Drawing.Icon? Icon(SpriteLibrary library, Mood mood, TaskbarTheme taskbar, int size)
    {
        try
        {
            if (library.TrayIconFile(mood, taskbar) is { } ico)
            {
                // Reads the whole file and picks the frame closest to the size asked for.
                return new System.Drawing.Icon(ico, size, size);
            }

            if (library.BestTrayFile(mood, size, taskbar) is { } png)
            {
                using var bitmap = new System.Drawing.Bitmap(png);
                var handle = bitmap.GetHicon();
                try
                {
                    // Clone so the icon owns its own copy and the handle can be released now.
                    using var borrowed = System.Drawing.Icon.FromHandle(handle);
                    return (System.Drawing.Icon)borrowed.Clone();
                }
                finally
                {
                    Interop.NativeMethods.DestroyIcon(handle);
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or System.ComponentModel.Win32Exception or System.Runtime.InteropServices.ExternalException)
        {
            AppLog.Write($"A tray icon could not be loaded ({mood}, {taskbar})", e);
        }

        return null;
    }

    private BitmapSource? Bitmap(string? file)
    {
        if (file is null)
        {
            return null;
        }

        if (_bitmaps.TryGetValue(file, out var cached))
        {
            return cached;
        }

        BitmapSource? bitmap = null;
        try
        {
            var image = new BitmapImage();
            image.BeginInit();

            // OnLoad reads the file now and lets go of it, so the art can be replaced while we run.
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
            image.UriSource = new Uri(file, UriKind.Absolute);
            image.EndInit();
            image.Freeze();
            bitmap = image;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException or FormatException or System.Runtime.InteropServices.COMException)
        {
            // A broken file in the user's pack: fall back to the built-in art.
            AppLog.Write("A sprite could not be loaded: " + Path.GetFileName(file), e);
        }

        _bitmaps[file] = bitmap;
        return bitmap;
    }
}
