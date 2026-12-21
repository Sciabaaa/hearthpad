using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ConsoleUI.Core;

namespace ConsoleUI.Shell;

/// <summary>Gets the same icon Windows shows in the Start menu.</summary>
internal static class Icons
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Size { public int Width, Height; }

    [StructLayout(LayoutKind.Sequential)]
    private struct Bitmap
    {
        public int Type, Width, Height, WidthBytes;
        public ushort Planes, BitsPixel;
        public IntPtr Bits;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapHeader
    {
        public int Size, Width, Height;
        public short Planes, BitCount;
        public int Compression, SizeImage, XPerMeter, YPerMeter, ColorsUsed, ColorsImportant;
    }

    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig] int GetImage(Size size, int flags, out IntPtr bitmap);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHCreateItemFromParsingName(string path, IntPtr context, in Guid interfaceId,
        [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory? factory);

    [DllImport("gdi32.dll")] private static extern int GetObject(IntPtr handle, int size, out Bitmap bitmap);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr handle);
    [DllImport("gdi32.dll")] private static extern int GetDIBits(IntPtr dc, IntPtr bitmap, uint start, uint lines, byte[] bits, ref BitmapHeader header, uint usage);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr window);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr window, IntPtr dc);

    public static BitmapSource? ForPath(string path)
    {
        var large = Load(path, 256);
        if (large is null) return null;
        var pixels = new byte[large.PixelWidth * large.PixelHeight * 4];
        large.CopyPixels(pixels, large.PixelWidth * 4, 0);
        // Programs without a large icon get their real small one, scaled up.
        var picture = large.Format == PixelFormats.Pbgra32 && Tint.IsSmallInside(pixels, large.PixelWidth, large.PixelHeight)
            ? Load(path, 48) ?? large
            : large;
        return Crisper(picture);
    }

    /// <summary>Icons that are only an enlarged small picture are enlarged properly and sharpened; sharp ones stay as they are.</summary>
    private static BitmapSource Crisper(BitmapSource picture)
    {
        try
        {
            var hasAlpha = picture.Format == PixelFormats.Pbgra32;
            if (picture.PixelWidth != picture.PixelHeight || (!hasAlpha && picture.Format != PixelFormats.Bgr32)) return picture;
            var size = picture.PixelWidth;
            var pixels = new byte[size * size * 4];
            picture.CopyPixels(pixels, size * 4, 0);
            if (IconSharpen.Improve(pixels, size, hasAlpha) is not { } better) return picture;
            var result = BitmapSource.Create(better.Size, better.Size, 96, 96, picture.Format, null, better.Pixels, better.Size * 4);
            result.Freeze();
            return result;
        }
        catch (Exception)
        {
            return picture; // Whatever goes wrong, the icon stays as Windows gave it.
        }
    }

    private static BitmapSource? Load(string path, int pixels)
    {
        var handle = IntPtr.Zero;
        try
        {
            var id = typeof(IShellItemImageFactory).GUID;
            if (SHCreateItemFromParsingName(path, IntPtr.Zero, id, out var factory) != 0 || factory is null) return null;
            var result = factory.GetImage(new Size { Width = pixels, Height = pixels }, 0x4 /* icon only */, out handle);
            Marshal.FinalReleaseComObject(factory);
            return result == 0 ? Convert(handle) : null;
        }
        catch (Exception)
        {
            return null; // No icon: the tile shows the name only.
        }
        finally
        {
            if (handle != IntPtr.Zero) DeleteObject(handle);
        }
    }

    private static BitmapSource? Convert(IntPtr handle)
    {
        if (GetObject(handle, Marshal.SizeOf<Bitmap>(), out var bitmap) == 0) return null;
        int width = bitmap.Width, height = Math.Abs(bitmap.Height);
        // A negative height asks for the rows from top to bottom.
        var header = new BitmapHeader { Size = Marshal.SizeOf<BitmapHeader>(), Width = width, Height = -height, Planes = 1, BitCount = 32 };
        var pixels = new byte[width * height * 4];
        var dc = GetDC(IntPtr.Zero);
        try
        {
            if (GetDIBits(dc, handle, 0, (uint)height, pixels, ref header, 0) == 0) return null;
        }
        finally
        {
            ReleaseDC(IntPtr.Zero, dc);
        }

        var transparent = false;
        for (var i = 3; i < pixels.Length && !transparent; i += 4) transparent = pixels[i] != 0;
        var source = BitmapSource.Create(width, height, 96, 96,
            transparent ? PixelFormats.Pbgra32 : PixelFormats.Bgr32, null, pixels, width * 4);
        source.Freeze();
        return source;
    }
}
