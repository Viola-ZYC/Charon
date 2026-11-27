using System.Collections.Concurrent;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Charon.App.Services;

public static class ShellIconService
{
    private static readonly ConcurrentDictionary<string, ImageSource?> IconCache = new(StringComparer.OrdinalIgnoreCase);

    public static ImageSource? GetIconForPath(string? path, bool isDirectory)
    {
        string key = isDirectory
            ? "__FOLDER__"
            : string.IsNullOrEmpty(path) ? "__FILE__" : (Path.GetExtension(path).ToLowerInvariant() is { Length: > 0 } ext ? ext : "__FILE__");

        // For .exe/.lnk/.ico use unique file path so each executable displays its own icon
        if (!isDirectory && !string.IsNullOrEmpty(path) && (key is ".exe" or ".lnk" or ".ico"))
            key = path;

        return IconCache.GetOrAdd(key, _ => ExtractIcon(path, isDirectory));
    }

    private static ImageSource? ExtractIcon(string? path, bool isDirectory)
    {
        var shfi = new NativeMethods.SHFILEINFO();
        uint flags = NativeMethods.SHGFI_ICON | NativeMethods.SHGFI_LARGEICON;
        uint attrs = isDirectory ? NativeMethods.FILE_ATTRIBUTE_DIRECTORY : NativeMethods.FILE_ATTRIBUTE_NORMAL;

        bool useExistingFile = !string.IsNullOrWhiteSpace(path) && (isDirectory ? Directory.Exists(path) : File.Exists(path));
        if (!useExistingFile)
            flags |= NativeMethods.SHGFI_USEFILEATTRIBUTES;

        string target = string.IsNullOrWhiteSpace(path) ? (isDirectory ? "folder" : "file.bin") : path;
        IntPtr res = NativeMethods.SHGetFileInfo(target, attrs, ref shfi, (uint)Marshal.SizeOf<NativeMethods.SHFILEINFO>(), flags);
        if (res == IntPtr.Zero || shfi.hIcon == IntPtr.Zero)
            return null;

        try
        {
            var source = Imaging.CreateBitmapSourceFromHIcon(
                shfi.hIcon,
                Int32Rect.Empty,
                BitmapSizeOptions.FromWidthAndHeight(32, 32));
            source.Freeze();
            return source;
        }
        catch
        {
            return null;
        }
        finally
        {
            NativeMethods.DestroyIcon(shfi.hIcon);
        }
    }

    /// <summary>
    /// Loads a frozen thumbnail fully into memory (BitmapCacheOption.OnLoad) so no file lock is ever held on disk.
    /// </summary>
    public static BitmapImage? LoadThumbnailUnlocked(string filePath, int decodePixelWidth = 360)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return null;

        try
        {
            byte[] bytes = File.ReadAllBytes(filePath);
            using var ms = new MemoryStream(bytes);
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.DecodePixelWidth = decodePixelWidth;
            bitmap.StreamSource = ms;
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }
        catch
        {
            return null;
        }
    }

    public static BitmapImage? LoadFullImageUnlocked(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return null;

        try
        {
            byte[] bytes = File.ReadAllBytes(filePath);
            using var ms = new MemoryStream(bytes);
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.StreamSource = ms;
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }
        catch
        {
            return null;
        }
    }

    public static (int Width, int Height) ReadImageDimensions(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return (0, 0);

        try
        {
            using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var decoder = BitmapDecoder.Create(fs, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
            if (decoder.Frames.Count > 0)
            {
                var frame = decoder.Frames[0];
                return (frame.PixelWidth, frame.PixelHeight);
            }
        }
        catch
        {
            // Ignore unreadable formats
        }

        return (0, 0);
    }

    public static (byte[] PngBytes, int Width, int Height) EncodeBitmapSourceToPng(BitmapSource source)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(source));
        using var ms = new MemoryStream();
        encoder.Save(ms);
        return (ms.ToArray(), source.PixelWidth, source.PixelHeight);
    }
}
