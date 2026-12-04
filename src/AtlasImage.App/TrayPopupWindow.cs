using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using AtlasKitWin.Controls;
using AtlasKitWin.Theme;
using AtlasKitWin.Tokens;

namespace AtlasImage.App;

internal sealed record TrayMenuEntry(
    string Title,
    string? Shortcut,
    Action? Action,
    bool Enabled = true,
    bool IsSeparator = false,
    bool IsDanger = false,
    bool IsAccent = false);

/// <summary>
/// AtlasKit-styled floating tray menu popup anchored directly above the system tray icon
/// (both taskbar-pinned and Windows 11 overflow flyout) and strictly clamped within the monitor's work area.
/// </summary>
internal sealed class TrayPopupWindow : Window
{
    private readonly int _anchorPxX;
    private readonly int _anchorPxY;
    private bool _closed;

    public TrayPopupWindow(int anchorPxX, int anchorPxY, IReadOnlyList<TrayMenuEntry> entries)
    {
        _anchorPxX = anchorPxX;
        _anchorPxY = anchorPxY;

        SystemDecorations = SystemDecorations.None;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Topmost = true;
        ShowInTaskbar = false;
        CanResize = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        Background = Brushes.Transparent;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];

        var isDark = AtlasTheme.IsDark;
        var surface = AtlasDesignTokens.Surface.ForTheme(isDark).ToBrush();
        var border = AtlasDesignTokens.Border.ForTheme(isDark).ToBrush();
        var ink = AtlasDesignTokens.Ink.ForTheme(isDark).ToBrush();
        var muted = AtlasDesignTokens.InkMuted.ForTheme(isDark).ToBrush();
        var danger = AtlasDesignTokens.Danger.ForTheme(isDark).ToBrush();
        var accent = AtlasDesignTokens.Accent.ForTheme(isDark).ToBrush();
        var hoverBg = new SolidColorBrush(AtlasDesignTokens.Accent.ForTheme(isDark).ToAvaloniaColor(), AtlasOpacity.RowSelected);

        var stack = new StackPanel
        {
            MinWidth = 264,
            Spacing = 1,
            Margin = new Thickness(AtlasSpacing.S6)
        };

        foreach (var entry in entries)
        {
            if (entry.IsSeparator)
            {
                stack.Children.Add(new Border
                {
                    Height = 1,
                    Background = border,
                    Margin = new Thickness(AtlasSpacing.S6, AtlasSpacing.S4)
                });
                continue;
            }

            var e = entry;
            var fg = !e.Enabled ? muted : e.IsDanger ? danger : e.IsAccent ? accent : ink;
            var row = new DockPanel { LastChildFill = true };
            if (!string.IsNullOrWhiteSpace(e.Shortcut))
            {
                var badge = new KeyBadge(e.Shortcut, isDark)
                {
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(AtlasSpacing.S12, 0, 0, 0)
                };
                DockPanel.SetDock(badge, Dock.Right);
                row.Children.Add(badge);
            }
            row.Children.Add(new TextBlock
            {
                Text = e.Title,
                FontSize = AtlasTypography.CalloutSize,
                FontWeight = e.IsAccent || e.IsDanger ? FontWeight.SemiBold : FontWeight.Normal,
                Foreground = fg,
                VerticalAlignment = VerticalAlignment.Center
            });

            var btn = new Button
            {
                Content = row,
                IsEnabled = e.Enabled,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                CornerRadius = new CornerRadius(AtlasRadius.Sm),
                Padding = new Thickness(AtlasSpacing.S8, 5),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch
            };
            btn.PointerEntered += (_, _) => { if (e.Enabled) btn.Background = hoverBg; };
            btn.PointerExited += (_, _) => btn.Background = Brushes.Transparent;
            btn.Click += (_, _) =>
            {
                Dismiss();
                e.Action?.Invoke();
            };
            stack.Children.Add(btn);
        }

        Content = new Border
        {
            Background = surface,
            BorderBrush = border,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(AtlasRadius.Lg),
            Child = stack
        };

        // Pre-position near the tray anchor before Show() so it never flashes at top-left
        Position = ComputeClampedOrigin(280, 440);

        Deactivated += (_, _) => Dismiss();
        SizeChanged += (_, _) => SnapToAnchorWithWin32();
        Opened += (_, _) =>
        {
            SnapToAnchorWithWin32();
            Dispatcher.UIThread.Post(() =>
            {
                if (_closed) return;
                SnapToAnchorWithWin32();
                if (TryGetPlatformHandle()?.Handle is { } hwnd && hwnd != IntPtr.Zero)
                    SetForegroundWindow(hwnd);
            }, DispatcherPriority.Render);
        };
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Dismiss();
            return;
        }
        base.OnKeyDown(e);
    }

    private void Dismiss()
    {
        if (_closed) return;
        _closed = true;
        Close();
    }

    private void SnapToAnchorWithWin32()
    {
        var hwnd = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
        if (hwnd == IntPtr.Zero) return;

        int w, h;
        if (GetWindowRect(hwnd, out var wr) && wr.Right > wr.Left && wr.Bottom > wr.Top)
        {
            w = wr.Right - wr.Left;
            h = wr.Bottom - wr.Top;
        }
        else
        {
            var scale = RenderScaling > 0 ? RenderScaling : 1.0;
            w = Math.Max(264, (int)Math.Ceiling(Bounds.Width * scale));
            h = Math.Max(120, (int)Math.Ceiling(Bounds.Height * scale));
        }

        var origin = ComputeClampedOrigin(w, h);
        Position = origin;
        const uint SWP_NOSIZE = 0x0001;
        const uint SWP_NOACTIVATE = 0x0010;
        SetWindowPos(hwnd, new IntPtr(-1) /* HWND_TOPMOST */, origin.X, origin.Y, 0, 0, SWP_NOSIZE | SWP_NOACTIVATE);
    }

    private PixelPoint ComputeClampedOrigin(int winW, int winH)
    {
        var work = GetMonitorWorkArea(_anchorPxX, _anchorPxY);
        const int pad = 10;

        // Open directly above the tray icon when in the lower half of the monitor, or below when taskbar is at top
        int x = _anchorPxX - winW / 2;
        int y = _anchorPxY >= work.Top + (work.Bottom - work.Top) / 2
            ? _anchorPxY - winH - pad
            : _anchorPxY + pad;

        int maxX = Math.Max(work.Left + pad, work.Right - winW - pad);
        int maxY = Math.Max(work.Top + pad, work.Bottom - winH - pad);

        x = Math.Clamp(x, work.Left + pad, maxX);
        y = Math.Clamp(y, work.Top + pad, maxY);
        return new PixelPoint(x, y);
    }

    private static RECT GetMonitorWorkArea(int pxX, int pxY)
    {
        var hMon = MonitorFromPoint(new POINT { X = pxX, Y = pxY }, 2 /* MONITOR_DEFAULTTONEAREST */);
        var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (hMon != IntPtr.Zero && GetMonitorInfoW(hMon, ref mi))
            return mi.rcWork;
        return new RECT { Left = 0, Top = 0, Right = 1920, Bottom = 1040 };
    }

    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(POINT pt, uint dwFlags);
    [DllImport("user32.dll")] private static extern bool GetMonitorInfoW(IntPtr hMonitor, ref MONITORINFO lpmi);
}
