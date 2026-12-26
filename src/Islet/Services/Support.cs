using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Islet.Services;

internal static class Clock
{
    /// <summary>Monotonic time that keeps counting through sleep and ignores changes to the system clock.</summary>
    public static TimeSpan Now => TimeSpan.FromMilliseconds(Environment.TickCount64);
}

internal static class Images
{
    /// <summary>Decodes a cover, crops it square and picks its accent colour. Safe off the UI thread.</summary>
    public static (BitmapSource?, Rgb) Decode(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes);
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
        image.DecodePixelHeight = 256;
        image.StreamSource = stream;
        image.EndInit();
        image.Freeze();

        int side = Math.Min(image.PixelWidth, image.PixelHeight);
        BitmapSource square = image;
        if (image.PixelWidth != image.PixelHeight)
        {
            square = new CroppedBitmap(image, new Int32Rect((image.PixelWidth - side) / 2, (image.PixelHeight - side) / 2, side, side));
            square.Freeze();
        }
        return (square, AccentOf(square));
    }

    public static Rgb AccentOf(BitmapSource image)
    {
        double s = 48d / Math.Max(image.PixelWidth, image.PixelHeight);
        var small = new FormatConvertedBitmap(new TransformedBitmap(image, new ScaleTransform(s, s)), PixelFormats.Bgra32, null, 0);
        var pixels = new byte[small.PixelWidth * small.PixelHeight * 4];
        small.CopyPixels(pixels, small.PixelWidth * 4, 0);
        return Palette.Accent(pixels);
    }

    /// <summary>A thumbnail for picture files, otherwise the icon Explorer shows.</summary>
    public static ImageSource? ForFile(string path)
    {
        try
        {
            if (Path.GetExtension(path).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".bmp" or ".gif" && new FileInfo(path).Length < 30_000_000)
                return Decode(File.ReadAllBytes(path)).Item1;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or FileFormatException or COMException or ArgumentException) { }

        var info = new Native.SHFILEINFO();
        if (Native.SHGetFileInfo(path, 0, ref info, Marshal.SizeOf<Native.SHFILEINFO>(), 0x100) == 0 || info.Icon == 0) return null;
        try
        {
            var icon = Imaging.CreateBitmapSourceFromHIcon(info.Icon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            icon.Freeze();
            return icon;
        }
        finally { Native.DestroyIcon(info.Icon); }
    }
}
