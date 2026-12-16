using System.Runtime.InteropServices;
using System.Text;
using SkiaSharp;

namespace AtlasImage.Destinations;

/// <summary>
/// Native Win32 clipboard image read/write supporting PNG (preserving alpha), CF_DIBV5/CF_DIB, and CF_HDROP image files.
/// </summary>
public static unsafe class Win32Clipboard
{
    private const uint CF_DIB = 8;
    private const uint CF_HDROP = 15;
    private const uint CF_DIBV5 = 17;
    private const uint GMEM_MOVEABLE = 0x0002;
    private static readonly uint CF_PNG = RegisterClipboardFormatW("PNG");

    public static void SetImage(SKBitmap bitmap, double scale = 1.0)
    {
        var pngBytes = ImageEncoder.EncodePng(bitmap, scale);
        var dibBytes = BuildDibV5(bitmap);

        if (!OpenClipboardWithRetry())
            throw new InvalidOperationException("Could not open the Windows clipboard.");

        try
        {
            EmptyClipboard();
            SetClipboardBytes(CF_PNG, pngBytes);
            SetClipboardBytes(CF_DIBV5, dibBytes);
        }
        finally
        {
            CloseClipboard();
        }
    }

    /// <summary>
    /// Reads an image from the Windows clipboard: file URL (CF_HDROP) first, then PNG, then DIBV5/DIB.
    /// </summary>
    public static (SKBitmap Bitmap, string? SourcePath)? TryGetImage()
    {
        if (!OpenClipboardWithRetry()) return null;
        try
        {
            // 1. Check CF_HDROP for dropped/copied image files
            if (IsClipboardFormatAvailable(CF_HDROP))
            {
                var hDrop = GetClipboardData(CF_HDROP);
                if (hDrop != IntPtr.Zero)
                {
                    var count = DragQueryFileW(hDrop, 0xFFFFFFFFu, null, 0);
                    for (uint i = 0; i < count; i++)
                    {
                        var len = DragQueryFileW(hDrop, i, null, 0);
                        if (len == 0) continue;
                        var chars = new char[len + 1];
                        fixed (char* p = chars)
                            DragQueryFileW(hDrop, i, p, len + 1);
                        var path = new string(chars, 0, (int)len);
                        if (File.Exists(path) && IsImageFilePath(path))
                        {
                            var bmp = SKBitmap.Decode(path);
                            if (bmp is not null) return (bmp, path);
                        }
                    }
                }
            }

            // 2. Check PNG clipboard format
            if (CF_PNG != 0 && IsClipboardFormatAvailable(CF_PNG))
            {
                var pngBytes = ReadClipboardBytes(CF_PNG);
                if (pngBytes is not null)
                {
                    var bmp = SKBitmap.Decode(pngBytes);
                    if (bmp is not null) return (bmp, null);
                }
            }

            // 3. Check CF_DIBV5 or CF_DIB
            foreach (var fmt in new[] { CF_DIBV5, CF_DIB })
            {
                if (!IsClipboardFormatAvailable(fmt)) continue;
                var dib = ReadClipboardBytes(fmt);
                if (dib is not null)
                {
                    var bmp = DecodeDib(dib);
                    if (bmp is not null) return (bmp, null);
                }
            }

            return null;
        }
        finally
        {
            CloseClipboard();
        }
    }

    /// <summary>
    /// Fast check for an image on the clipboard without reading or decoding bitmap data.
    /// True when PNG/DIBV5/DIB is available, or when CF_HDROP lists an existing image file.
    /// </summary>
    public static bool HasImage()
    {
        try
        {
            if (CF_PNG != 0 && IsClipboardFormatAvailable(CF_PNG)) return true;
            if (IsClipboardFormatAvailable(CF_DIBV5) || IsClipboardFormatAvailable(CF_DIB)) return true;
            if (!IsClipboardFormatAvailable(CF_HDROP)) return false;

            if (!OpenClipboardWithRetry()) return false;
            try
            {
                var hDrop = GetClipboardData(CF_HDROP);
                if (hDrop == IntPtr.Zero) return false;
                var count = DragQueryFileW(hDrop, 0xFFFFFFFFu, null, 0);
                for (uint i = 0; i < count; i++)
                {
                    var len = DragQueryFileW(hDrop, i, null, 0);
                    if (len == 0) continue;
                    var chars = new char[len + 1];
                    fixed (char* p = chars)
                        DragQueryFileW(hDrop, i, p, len + 1);
                    var path = new string(chars, 0, (int)len);
                    if (IsImageFilePath(path) && File.Exists(path)) return true;
                }
                return false;
            }
            finally
            {
                CloseClipboard();
            }
        }
        catch
        {
            return false;
        }
    }

    /// <summary>True when the path's extension is one AtlasImage can open as an image.</summary>
    public static bool IsImageFilePath(string? path) =>
        ImageEncoder.FromExtension(Path.GetExtension(path)) is not null;

    private static bool OpenClipboardWithRetry()
    {
        for (int i = 0; i < 10; i++)
        {
            if (OpenClipboard(IntPtr.Zero)) return true;
            Thread.Sleep(15);
        }
        return false;
    }

    private static void SetClipboardBytes(uint format, byte[] data)
    {
        var hMem = GlobalAlloc(GMEM_MOVEABLE, (nuint)data.Length);
        if (hMem == IntPtr.Zero) return;
        var ptr = GlobalLock(hMem);
        if (ptr == IntPtr.Zero) { GlobalFree(hMem); return; }
        try
        {
            Marshal.Copy(data, 0, ptr, data.Length);
        }
        finally
        {
            GlobalUnlock(hMem);
        }
        if (SetClipboardData(format, hMem) == IntPtr.Zero)
            GlobalFree(hMem);
    }

    private static byte[]? ReadClipboardBytes(uint format)
    {
        var hData = GetClipboardData(format);
        if (hData == IntPtr.Zero) return null;
        var size = (int)GlobalSize(hData);
        if (size <= 0) return null;
        var ptr = GlobalLock(hData);
        if (ptr == IntPtr.Zero) return null;
        try
        {
            var buf = new byte[size];
            Marshal.Copy(ptr, buf, 0, size);
            return buf;
        }
        finally
        {
            GlobalUnlock(hData);
        }
    }

    private static byte[] BuildDibV5(SKBitmap bitmap)
    {
        int w = bitmap.Width, h = bitmap.Height;
        const int headerSize = 124; // BITMAPV5HEADER
        int pixelSize = w * h * 4;
        var buf = new byte[headerSize + pixelSize];
        BitConverter.TryWriteBytes(buf.AsSpan(0), headerSize);
        BitConverter.TryWriteBytes(buf.AsSpan(4), w);
        BitConverter.TryWriteBytes(buf.AsSpan(8), -h); // top-down
        BitConverter.TryWriteBytes(buf.AsSpan(12), (ushort)1);
        BitConverter.TryWriteBytes(buf.AsSpan(14), (ushort)32);
        BitConverter.TryWriteBytes(buf.AsSpan(16), 3u); // BI_BITFIELDS
        BitConverter.TryWriteBytes(buf.AsSpan(20), pixelSize);
        BitConverter.TryWriteBytes(buf.AsSpan(40), 0x00FF0000u); // R mask
        BitConverter.TryWriteBytes(buf.AsSpan(44), 0x0000FF00u); // G mask
        BitConverter.TryWriteBytes(buf.AsSpan(48), 0x000000FFu); // B mask
        BitConverter.TryWriteBytes(buf.AsSpan(52), 0xFF000000u); // A mask
        BitConverter.TryWriteBytes(buf.AsSpan(56), 0x73524742u); // LCS_sRGB

        int offset = headerSize;
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                var c = bitmap.GetPixel(x, y);
                buf[offset++] = c.Blue;
                buf[offset++] = c.Green;
                buf[offset++] = c.Red;
                buf[offset++] = c.Alpha;
            }
        }
        return buf;
    }

    private static SKBitmap? DecodeDib(byte[] dib)
    {
        if (dib.Length < 40) return null;
        // Wrap DIB into a valid BMP buffer and let Skia decode all bit depths cleanly
        int headerSize = BitConverter.ToInt32(dib, 0);
        int bitCount = BitConverter.ToUInt16(dib, 14);
        int compression = BitConverter.ToInt32(dib, 16);
        int clrUsed = BitConverter.ToInt32(dib, 32);
        int paletteBytes = bitCount <= 8 ? (clrUsed > 0 ? clrUsed : 1 << bitCount) * 4 : (headerSize == 40 && compression == 3 ? 12 : 0);
        int pixelOffset = 14 + headerSize + paletteBytes;

        var bmpFile = new byte[14 + dib.Length];
        bmpFile[0] = (byte)'B'; bmpFile[1] = (byte)'M';
        BitConverter.TryWriteBytes(bmpFile.AsSpan(2), bmpFile.Length);
        BitConverter.TryWriteBytes(bmpFile.AsSpan(10), pixelOffset);
        Buffer.BlockCopy(dib, 0, bmpFile, 14, dib.Length);
        return SKBitmap.Decode(bmpFile);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterClipboardFormatW(string lpszFormat);
    [DllImport("user32.dll")] private static extern bool OpenClipboard(IntPtr hWndNewOwner);
    [DllImport("user32.dll")] private static extern bool CloseClipboard();
    [DllImport("user32.dll")] private static extern bool EmptyClipboard();
    [DllImport("user32.dll")] private static extern bool IsClipboardFormatAvailable(uint format);
    [DllImport("user32.dll")] private static extern IntPtr GetClipboardData(uint uFormat);
    [DllImport("user32.dll")] private static extern IntPtr SetClipboardData(uint uFormat, IntPtr hMem);
    [DllImport("kernel32.dll")] private static extern IntPtr GlobalAlloc(uint uFlags, nuint dwBytes);
    [DllImport("kernel32.dll")] private static extern IntPtr GlobalFree(IntPtr hMem);
    [DllImport("kernel32.dll")] private static extern IntPtr GlobalLock(IntPtr hMem);
    [DllImport("kernel32.dll")] private static extern bool GlobalUnlock(IntPtr hMem);
    [DllImport("kernel32.dll")] private static extern nuint GlobalSize(IntPtr hMem);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern uint DragQueryFileW(IntPtr hDrop, uint iFile, char* lpszFile, uint cch);
}
