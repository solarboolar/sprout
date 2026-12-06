using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Sprout.App.Nudges;

/// <summary>
/// The character's picture for a notification. Windows wants a file and would smooth small
/// pixel art into a blur, so the sprite is enlarged by a whole number, pixel for pixel, and
/// saved as a small temporary file.
/// </summary>
internal static class ToastArt
{
    /// <summary>The picture's target size. Windows shows it at 48 px, more on a scaled-up screen.</summary>
    private const int Size = 96;

    /// <summary>
    /// In the user's temp folder, not Sprout's data folder: the part of Windows that draws
    /// notifications reads the file itself, and on the PC this was built on it could read
    /// pictures from the temp folder but not from the data folder. The files are only the
    /// character's art, and are written again whenever they are missing.
    /// </summary>
    public static string Folder => Path.Combine(Path.GetTempPath(), "Sprout", "nudges");

    /// <summary>Saves the enlarged sprite as <paramref name="name"/>.png. Null when there is no sprite or it can't be saved.</summary>
    public static string? Save(BitmapSource? sprite, string name, string? folder = null)
    {
        if (sprite is not { PixelWidth: > 0, PixelHeight: > 0 })
        {
            return null;
        }

        try
        {
            folder ??= Folder;
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, name + ".png");

            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(Enlarge(sprite)));
            using (var stream = File.Create(path))
            {
                encoder.Save(stream);
            }

            return path;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            // The nudge goes out without a picture.
            AppLog.Write("A notification picture could not be saved", e);
            return null;
        }
    }

    /// <summary>Each pixel becomes a square of pixels: no smoothing, so the art stays sharp.</summary>
    internal static BitmapSource Enlarge(BitmapSource sprite)
    {
        var source = new FormatConvertedBitmap(sprite, PixelFormats.Bgra32, null, 0);
        int width = source.PixelWidth, height = source.PixelHeight;
        var scale = Math.Max(1, Size / Math.Max(width, height));

        var pixels = new byte[width * height * 4];
        source.CopyPixels(pixels, width * 4, 0);

        int bigWidth = width * scale, bigHeight = height * scale;
        var big = new byte[bigWidth * bigHeight * 4];
        for (var y = 0; y < bigHeight; y++)
        {
            for (var x = 0; x < bigWidth; x++)
            {
                var from = (((y / scale) * width) + (x / scale)) * 4;
                var to = ((y * bigWidth) + x) * 4;
                big[to] = pixels[from];
                big[to + 1] = pixels[from + 1];
                big[to + 2] = pixels[from + 2];
                big[to + 3] = pixels[from + 3];
            }
        }

        var result = BitmapSource.Create(bigWidth, bigHeight, 96, 96, PixelFormats.Bgra32, null, big, bigWidth * 4);
        result.Freeze();
        return result;
    }
}
