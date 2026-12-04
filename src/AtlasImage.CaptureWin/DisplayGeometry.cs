using AtlasImage.Core;
using SkiaSharp;

namespace AtlasImage.CaptureWin;

public sealed record DisplayInfo(string DisplayId, RectD PixelBounds, double Scale, bool IsPrimary);

/// <summary>
/// Enumerates physical Windows monitors with PerMonitorV2 DPI scales and composes multi-display captures.
/// </summary>
public static class DisplayGeometry
{
    public static unsafe IReadOnlyList<DisplayInfo> EnumerateDisplays()
    {
        var list = new List<DisplayInfo>();
        Win32CaptureNative.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr hMon, IntPtr _, ref Win32CaptureNative.RECT _, IntPtr _) =>
        {
            var info = new Win32CaptureNative.MONITORINFOEXW
            {
                cbSize = sizeof(Win32CaptureNative.MONITORINFOEXW)
            };
            if (!Win32CaptureNative.GetMonitorInfoW(hMon, ref info))
                return true;

            var name = new string(info.szDevice).TrimEnd('\0');
            if (string.IsNullOrEmpty(name)) name = $"MONITOR_{list.Count + 1}";

            double scale = 1.0;
            try
            {
                if (Win32CaptureNative.GetDpiForMonitor(hMon, Win32CaptureNative.MDT_EFFECTIVE_DPI, out var dpiX, out _) == 0 && dpiX > 0)
                    scale = dpiX / 96.0;
            }
            catch
            {
                scale = 1.0;
            }

            var bounds = new RectD(info.rcMonitor.Left, info.rcMonitor.Top, info.rcMonitor.Width, info.rcMonitor.Height);
            var isPrimary = (info.dwFlags & Win32CaptureNative.MONITORINFOF_PRIMARY) != 0;
            list.Add(new DisplayInfo(name, bounds, scale, isPrimary));
            return true;
        }, IntPtr.Zero);

        if (list.Count == 0)
        {
            var w = Math.Max(1, Win32CaptureNative.GetSystemMetrics(Win32CaptureNative.SM_CXVIRTUALSCREEN));
            var h = Math.Max(1, Win32CaptureNative.GetSystemMetrics(Win32CaptureNative.SM_CYVIRTUALSCREEN));
            list.Add(new DisplayInfo("PRIMARY", new RectD(0, 0, w, h), 1.0, true));
        }

        return list;
    }

    public static RectD VirtualScreenBounds()
    {
        var x = Win32CaptureNative.GetSystemMetrics(Win32CaptureNative.SM_XVIRTUALSCREEN);
        var y = Win32CaptureNative.GetSystemMetrics(Win32CaptureNative.SM_YVIRTUALSCREEN);
        var w = Win32CaptureNative.GetSystemMetrics(Win32CaptureNative.SM_CXVIRTUALSCREEN);
        var h = Win32CaptureNative.GetSystemMetrics(Win32CaptureNative.SM_CYVIRTUALSCREEN);
        return new RectD(x, y, Math.Max(1, w), Math.Max(1, h));
    }

    public static PointD GetCursorPosition()
    {
        return Win32CaptureNative.GetCursorPos(out var pt) ? new PointD(pt.X, pt.Y) : PointD.Zero;
    }

    /// <summary>
    /// Composes multiple display bitmaps positioned by their physical screen rectangles with transparent gaps.
    /// </summary>
    public static (SKBitmap Composite, RectD UnionBounds, double Scale) ComposeDisplays(
        IReadOnlyList<(SKBitmap Image, RectD PixelBounds, double Scale)> tiles)
    {
        if (tiles.Count == 0)
            throw new CaptureException(CaptureErrorKind.NothingToCapture);
        if (tiles.Count == 1)
            return (tiles[0].Image.Copy(), tiles[0].PixelBounds, tiles[0].Scale);

        var union = RectD.Zero;
        double maxScale = 1.0;
        foreach (var t in tiles)
        {
            union = union.Union(t.PixelBounds);
            maxScale = Math.Max(maxScale, t.Scale);
        }

        var width = Math.Max(1, (int)Math.Round(union.Width));
        var height = Math.Max(1, (int)Math.Round(union.Height));
        var bmp = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
        using var canvas = new SKCanvas(bmp);
        canvas.Clear(SKColors.Transparent);

        foreach (var (img, bounds, _) in tiles)
        {
            var dest = new SKRect(
                (float)(bounds.X - union.X),
                (float)(bounds.Y - union.Y),
                (float)(bounds.Right - union.X),
                (float)(bounds.Bottom - union.Y));
            canvas.DrawBitmap(img, dest);
        }

        return (bmp, union, maxScale);
    }
}
