using System.Diagnostics;
using System.Runtime.InteropServices;
using AtlasImage.Core;
using SkiaSharp;

namespace AtlasImage.CaptureWin;

/// <summary>
/// Captures Windows screens, regions, windows, and all-displays composites.
/// Uses fast BitBlt/DWM desktop capture + PrintWindow fallback with 8s/30s timeouts.
/// </summary>
public sealed class WindowsCapturer : IScreenCapturer
{
    public bool HasPermission() => true;

    public IReadOnlyList<(string DisplayId, RectD Bounds, double Scale, bool IsPrimary)> GetDisplays() =>
        DisplayGeometry.EnumerateDisplays()
            .Select(d => (d.DisplayId, d.PixelBounds, d.Scale, d.IsPrimary))
            .ToList();

    public PointD GetCursorPosition() => DisplayGeometry.GetCursorPosition();

    public Task<IReadOnlyList<CapturableWindow>> GetCapturableWindowsAsync(CancellationToken ct = default)
    {
        return Task.Run<IReadOnlyList<CapturableWindow>>(() => EnumerateWindows(), ct);
    }

    public async Task<Capture> CaptureAsync(CaptureSelection selection, CaptureOptions options, CancellationToken ct = default)
    {
        using var deadlineCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadlineCts.CancelAfter(TimeSpan.FromSeconds(FlowPolicy.CaptureDeadlineSeconds));

        try
        {
            if (selection is CaptureSelection.Window winSel && !options.IncludeWindowShadow && WgcCapturer.IsAvailable())
            {
                var wgcBmp = await WgcCapturer.TryCaptureWindowAsync(winSel.Target.Handle, includeCursor: false, deadlineCts.Token);
                if (wgcBmp is not null)
                {
                    var displays = DisplayGeometry.EnumerateDisplays();
                    var primary = displays.FirstOrDefault(d => d.IsPrimary) ?? displays[0];
                    var disp = displays.FirstOrDefault(d => d.DisplayId == winSel.Target.DisplayId) ?? primary;
                    AppLogger.Info("Capture", $"Captured window via WGC ({wgcBmp.Width}x{wgcBmp.Height})");
                    return new Capture(wgcBmp, disp.Scale, winSel.Target.Frame, disp.DisplayId, winSel.Target.Title, winSel.Target.AppName, DateTimeOffset.Now);
                }
            }

            return await Task.Run(() => CaptureSync(selection, options), deadlineCts.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw FlowPolicy.DeadlineExceededError();
        }
    }

    /// <summary>
    /// Captures the full virtual desktop as a single SKBitmap for the instant selection overlay.
    /// </summary>
    public static (SKBitmap Image, RectD VirtualBounds) CaptureVirtualDesktop(bool includeCursor = false)
    {
        var bounds = DisplayGeometry.VirtualScreenBounds();
        var bmp = CaptureDesktopRect(bounds, includeCursor);
        return (bmp, bounds);
    }

    private Capture CaptureSync(CaptureSelection selection, CaptureOptions options)
    {
        var displays = DisplayGeometry.EnumerateDisplays();
        var primary = displays.FirstOrDefault(d => d.IsPrimary) ?? displays[0];

        switch (selection)
        {
            case CaptureSelection.FullDisplay fd:
            {
                var disp = displays.FirstOrDefault(d => d.DisplayId == fd.DisplayId) ?? primary;
                var bmp = CaptureDesktopRect(disp.PixelBounds, options.IncludeCursor);
                return new Capture(bmp, disp.Scale, disp.PixelBounds, disp.DisplayId, null, null, DateTimeOffset.Now);
            }

            case CaptureSelection.Area area:
            {
                var r = area.Rect.Standardized();
                if (r.Width < 1 || r.Height < 1)
                    throw new CaptureException(CaptureErrorKind.NothingToCapture);
                var disp = displays.FirstOrDefault(d => d.DisplayId == area.DisplayId) ?? primary;
                var bmp = CaptureDesktopRect(r, options.IncludeCursor);
                return new Capture(bmp, disp.Scale, r, disp.DisplayId, null, null, DateTimeOffset.Now);
            }

            case CaptureSelection.AllDisplays:
            {
                if (displays.Count == 1)
                {
                    var d = displays[0];
                    var single = CaptureDesktopRect(d.PixelBounds, options.IncludeCursor);
                    return new Capture(single, d.Scale, d.PixelBounds, d.DisplayId, null, null, DateTimeOffset.Now);
                }

                var tiles = new List<(SKBitmap Image, RectD PixelBounds, double Scale)>(displays.Count);
                try
                {
                    foreach (var d in displays)
                        tiles.Add((CaptureDesktopRect(d.PixelBounds, options.IncludeCursor), d.PixelBounds, d.Scale));
                    var (composite, unionBounds, scale) = DisplayGeometry.ComposeDisplays(tiles);
                    return new Capture(composite, scale, unionBounds, primary.DisplayId, null, null, DateTimeOffset.Now);
                }
                finally
                {
                    foreach (var (img, _, _) in tiles) img.Dispose();
                }
            }

            case CaptureSelection.Window win:
            {
                var target = win.Target;
                var disp = displays.FirstOrDefault(d => d.DisplayId == target.DisplayId) ?? primary;
                var bmp = CaptureWindow(target, options.IncludeWindowShadow, out var capturedRect);
                return new Capture(bmp, disp.Scale, capturedRect, disp.DisplayId, target.Title, target.AppName, DateTimeOffset.Now);
            }

            default:
                throw new CaptureException(CaptureErrorKind.NothingToCapture);
        }
    }

    private static SKBitmap CaptureWindow(CapturableWindow target, bool includeShadow, out RectD capturedRect)
    {
        var rect = target.Frame.Standardized();
        if (includeShadow)
        {
            // Expand slightly to preserve DWM drop shadow on desktop capture
            const double pad = 16;
            var virtualBounds = DisplayGeometry.VirtualScreenBounds();
            capturedRect = new RectD(rect.X - pad, rect.Y - pad, rect.Width + pad * 2, rect.Height + pad * 2)
                .Intersect(virtualBounds);
            if (!capturedRect.IsEmpty)
                return CaptureDesktopRect(capturedRect, includeCursor: false);
        }

        // Try PrintWindow(PW_RENDERFULLCONTENT) first so occluded windows render cleanly without shadows
        capturedRect = rect;
        var w = Math.Max(1, (int)Math.Round(rect.Width));
        var h = Math.Max(1, (int)Math.Round(rect.Height));
        var printed = TryCaptureWithPrintWindow(target.Handle, w, h);
        if (printed is not null)
            return printed;

        return CaptureDesktopRect(rect, includeCursor: false);
    }

    private static unsafe SKBitmap? TryCaptureWithPrintWindow(nint hwnd, int width, int height)
    {
        var screenDc = Win32CaptureNative.GetDC(IntPtr.Zero);
        if (screenDc == IntPtr.Zero) return null;
        var memDc = IntPtr.Zero;
        var hBmp = IntPtr.Zero;
        try
        {
            memDc = Win32CaptureNative.CreateCompatibleDC(screenDc);
            hBmp = Win32CaptureNative.CreateCompatibleBitmap(screenDc, width, height);
            var old = Win32CaptureNative.SelectObject(memDc, hBmp);
            try
            {
                if (!Win32CaptureNative.PrintWindow(hwnd, memDc, Win32CaptureNative.PW_RENDERFULLCONTENT))
                    return null;
            }
            finally
            {
                Win32CaptureNative.SelectObject(memDc, old);
            }
            return ReadBitmapBits(memDc, hBmp, width, height);
        }
        catch
        {
            return null;
        }
        finally
        {
            if (hBmp != IntPtr.Zero) Win32CaptureNative.DeleteObject(hBmp);
            if (memDc != IntPtr.Zero) Win32CaptureNative.DeleteDC(memDc);
            Win32CaptureNative.ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    public static unsafe SKBitmap CaptureDesktopRect(RectD rect, bool includeCursor)
    {
        var r = rect.Standardized();
        var x = (int)Math.Floor(r.X);
        var y = (int)Math.Floor(r.Y);
        var w = Math.Max(1, (int)Math.Ceiling(r.Width));
        var h = Math.Max(1, (int)Math.Ceiling(r.Height));

        var screenDc = Win32CaptureNative.GetDC(IntPtr.Zero);
        if (screenDc == IntPtr.Zero)
            throw new CaptureException(CaptureErrorKind.Underlying, "Could not acquire Windows display device context.");

        var memDc = IntPtr.Zero;
        var hBmp = IntPtr.Zero;
        try
        {
            memDc = Win32CaptureNative.CreateCompatibleDC(screenDc);
            hBmp = Win32CaptureNative.CreateCompatibleBitmap(screenDc, w, h);
            var old = Win32CaptureNative.SelectObject(memDc, hBmp);
            try
            {
                if (!Win32CaptureNative.BitBlt(memDc, 0, 0, w, h, screenDc, x, y,
                        Win32CaptureNative.SRCCOPY | Win32CaptureNative.CAPTUREBLT))
                {
                    throw new CaptureException(CaptureErrorKind.Underlying, "Screen capture BitBlt failed.");
                }

                if (includeCursor)
                    DrawCursorOntoDc(memDc, x, y);
            }
            finally
            {
                Win32CaptureNative.SelectObject(memDc, old);
            }

            return ReadBitmapBits(memDc, hBmp, w, h);
        }
        finally
        {
            if (hBmp != IntPtr.Zero) Win32CaptureNative.DeleteObject(hBmp);
            if (memDc != IntPtr.Zero) Win32CaptureNative.DeleteDC(memDc);
            Win32CaptureNative.ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    private static void DrawCursorOntoDc(IntPtr memDc, int originX, int originY)
    {
        var ci = new Win32CaptureNative.CURSORINFO { cbSize = Marshal.SizeOf<Win32CaptureNative.CURSORINFO>() };
        if (!Win32CaptureNative.GetCursorInfo(ref ci) || (ci.flags & Win32CaptureNative.CURSOR_SHOWING) == 0 || ci.hCursor == IntPtr.Zero)
            return;

        int hotX = 0, hotY = 0;
        if (Win32CaptureNative.GetIconInfo(ci.hCursor, out var iconInfo))
        {
            hotX = iconInfo.xHotspot;
            hotY = iconInfo.yHotspot;
            if (iconInfo.hbmMask != IntPtr.Zero) Win32CaptureNative.DeleteObject(iconInfo.hbmMask);
            if (iconInfo.hbmColor != IntPtr.Zero) Win32CaptureNative.DeleteObject(iconInfo.hbmColor);
        }

        Win32CaptureNative.DrawIconEx(
            memDc,
            ci.ptScreenPos.X - originX - hotX,
            ci.ptScreenPos.Y - originY - hotY,
            ci.hCursor,
            0, 0, 0, IntPtr.Zero, Win32CaptureNative.DI_NORMAL);
    }

    private static unsafe SKBitmap ReadBitmapBits(IntPtr dc, IntPtr hBmp, int width, int height)
    {
        var bmp = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque));
        var bmi = new Win32CaptureNative.BITMAPINFO
        {
            bmiHeader = new Win32CaptureNative.BITMAPINFOHEADER
            {
                biSize = (uint)sizeof(Win32CaptureNative.BITMAPINFOHEADER),
                biWidth = width,
                biHeight = -height, // top-down DIB
                biPlanes = 1,
                biBitCount = 32,
                biCompression = 0 // BI_RGB
            }
        };

        var ptr = bmp.GetPixels();
        var lines = Win32CaptureNative.GetDIBits(dc, hBmp, 0, (uint)height, (void*)ptr, ref bmi, 0);
        if (lines == 0)
        {
            bmp.Dispose();
            throw new CaptureException(CaptureErrorKind.Underlying, "Failed to read captured bitmap pixels.");
        }

        // Force alpha = 255 on desktop GDI captures so PNG exports are never accidentally transparent.
        var total = width * height;
        var p = (uint*)ptr;
        for (int i = 0; i < total; i++)
            p[i] |= 0xFF000000u;

        return bmp;
    }

    private static unsafe IReadOnlyList<CapturableWindow> EnumerateWindows()
    {
        var shell = Win32CaptureNative.GetShellWindow();
        var currentPid = (uint)Environment.ProcessId;
        var displays = DisplayGeometry.EnumerateDisplays();
        var primaryId = (displays.FirstOrDefault(d => d.IsPrimary) ?? displays[0]).DisplayId;
        var results = new List<CapturableWindow>();

        Win32CaptureNative.EnumWindows((hWnd, _) =>
        {
            if (hWnd == shell || !Win32CaptureNative.IsWindowVisible(hWnd) || Win32CaptureNative.IsIconic(hWnd))
                return true;

            Win32CaptureNative.GetWindowThreadProcessId(hWnd, out var pid);
            if (pid == currentPid)
                return true;

            // Skip DWM-cloaked UWP/virtual-desktop windows
            if (Win32CaptureNative.DwmGetWindowAttribute(hWnd, Win32CaptureNative.DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0)
                return true;

            Win32CaptureNative.RECT rect;
            if (Win32CaptureNative.DwmGetWindowAttribute(hWnd, Win32CaptureNative.DWMWA_EXTENDED_FRAME_BOUNDS, out rect, sizeof(Win32CaptureNative.RECT)) != 0)
            {
                if (!Win32CaptureNative.GetWindowRect(hWnd, out rect))
                    return true;
            }

            if (rect.Width < 16 || rect.Height < 16)
                return true;

            var titleLen = Win32CaptureNative.GetWindowTextLengthW(hWnd);
            string? title = null;
            if (titleLen > 0)
            {
                var buf = stackalloc char[Math.Min(titleLen + 1, 512)];
                var read = Win32CaptureNative.GetWindowTextW(hWnd, buf, Math.Min(titleLen + 1, 512));
                if (read > 0) title = new string(buf, 0, read);
            }

            string? appName = null;
            try
            {
                using var proc = Process.GetProcessById((int)pid);
                appName = proc.ProcessName;
            }
            catch
            {
                // Access denied on elevated process; still capturable via desktop BitBlt.
            }

            if (string.IsNullOrWhiteSpace(title) && string.IsNullOrWhiteSpace(appName))
                return true;

            var frame = new RectD(rect.Left, rect.Top, rect.Width, rect.Height);
            var center = new PointD(frame.X + frame.Width / 2, frame.Y + frame.Height / 2);
            var dispId = displays.FirstOrDefault(d => d.PixelBounds.Contains(center))?.DisplayId ?? primaryId;

            results.Add(new CapturableWindow(hWnd, frame, title, appName, (int)pid, dispId));
            return true;
        }, IntPtr.Zero);

        return results;
    }
}
