using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using AtlasImage.Core;
using AtlasKitWin.Controls;
using AtlasKitWin.Theme;
using AtlasKitWin.Tokens;

namespace AtlasImage.App;

/// <summary>
/// AtlasKit-styled floating tray menu popup anchored directly above the system tray icon
/// (both taskbar-pinned and Windows 11 overflow flyout) and strictly clamped within the monitor's work area.
/// Entries with <see cref="TrayMenuEntry.Children"/> open a non-activating submenu flyout beside their row.
/// </summary>
internal sealed class TrayPopupWindow : Window
{
    private readonly int _anchorPxX;
    private readonly int _anchorPxY;
    private readonly TrayPopupWindow? _parent;
    private readonly Func<int, int, PixelPoint>? _submenuPlacer;
    private TrayPopupWindow? _submenu;
    private TrayMenuEntry? _submenuOwner;
    private bool _closed;

    public TrayPopupWindow(int anchorPxX, int anchorPxY, IReadOnlyList<TrayMenuEntry> entries)
        : this(anchorPxX, anchorPxY, entries, parent: null, submenuPlacer: null)
    {
    }

    private TrayPopupWindow(int anchorPxX, int anchorPxY, IReadOnlyList<TrayMenuEntry> entries,
        TrayPopupWindow? parent, Func<int, int, PixelPoint>? submenuPlacer)
    {
        _anchorPxX = anchorPxX;
        _anchorPxY = anchorPxY;
        _parent = parent;
        _submenuPlacer = submenuPlacer;

        SystemDecorations = SystemDecorations.None;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Topmost = true;
        ShowInTaskbar = false;
        CanResize = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        Background = Brushes.Transparent;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        if (IsSubmenu) ShowActivated = false;

        var isDark = AtlasTheme.IsDark;
        var surface = AtlasDesignTokens.Surface.ForTheme(isDark).ToBrush();
        var border = AtlasDesignTokens.Border.ForTheme(isDark).ToBrush();

        var stack = new StackPanel
        {
            MinWidth = IsSubmenu ? 160 : 264,
            Spacing = 1,
            Margin = new Thickness(AtlasSpacing.S6)
        };

        foreach (var entry in entries)
            stack.Children.Add(BuildRow(entry, isDark, border));

        Content = new Border
        {
            Background = surface,
            BorderBrush = border,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(AtlasRadius.Lg),
            Child = stack
        };

        // Pre-position before Show() so it never flashes at top-left
        Position = ComputeOrigin(IsSubmenu ? 180 : 280, IsSubmenu ? 160 : 440);

        Deactivated += (_, _) => OnDeactivated();
        SizeChanged += (_, _) => SnapToAnchorWithWin32();
        Opened += (_, _) =>
        {
            SnapToAnchorWithWin32();
            Dispatcher.UIThread.Post(() =>
            {
                if (_closed) return;
                SnapToAnchorWithWin32();
                if (!IsSubmenu && TryGetPlatformHandle()?.Handle is { } hwnd && hwnd != IntPtr.Zero)
                    SetForegroundWindow(hwnd);
            }, DispatcherPriority.Render);
        };
        Closed += (_, _) =>
        {
            _closed = true;
            CloseSubmenu();
        };
    }

    private bool IsSubmenu => _parent is not null;

    private TrayPopupWindow Root => _parent?.Root ?? this;

    /// <summary>Builds one AtlasKit-styled row; shared by the root popup and submenu flyouts.</summary>
    private Control BuildRow(TrayMenuEntry entry, bool isDark, IBrush border)
    {
        if (entry.IsSeparator)
        {
            var sep = new Border
            {
                Height = 1,
                Background = border,
                Margin = new Thickness(AtlasSpacing.S6, AtlasSpacing.S4)
            };
            sep.PointerEntered += (_, _) => CloseSubmenu();
            return sep;
        }

        var ink = AtlasDesignTokens.Ink.ForTheme(isDark).ToBrush();
        var muted = AtlasDesignTokens.InkMuted.ForTheme(isDark).ToBrush();
        var danger = AtlasDesignTokens.Danger.ForTheme(isDark).ToBrush();
        var accent = AtlasDesignTokens.Accent.ForTheme(isDark).ToBrush();
        var hoverBg = new SolidColorBrush(AtlasDesignTokens.Accent.ForTheme(isDark).ToAvaloniaColor(), AtlasOpacity.RowSelected);

        var e = entry;
        bool hasChildren = e.Children is { Count: > 0 };
        var fg = !e.Enabled ? muted : e.IsDanger ? danger : e.IsAccent ? accent : ink;
        var row = new DockPanel { LastChildFill = true };
        if (hasChildren)
        {
            var chevron = new TextBlock
            {
                Text = "▸",
                FontSize = AtlasTypography.CalloutSize,
                Foreground = muted,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(AtlasSpacing.S8, 0, 0, 0)
            };
            DockPanel.SetDock(chevron, Dock.Right);
            row.Children.Add(chevron);
        }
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
        btn.PointerExited += (_, _) => btn.Background = Brushes.Transparent;
        btn.Click += (_, _) =>
        {
            bool hasOwnAction = e.Action is not null || e.ActionWithModifiers is not null;
            if (hasChildren && !hasOwnAction)
            {
                OpenSubmenu(e, btn);
                return;
            }
            var mods = ReadClickModifiers();
            Root.Dismiss();
            e.Invoke(mods);
        };

        // Hover is tracked on a transparent container so disabled rows still close an open submenu.
        var container = new Border { Background = Brushes.Transparent, Child = btn };
        container.PointerEntered += (_, _) =>
        {
            if (e.Enabled) btn.Background = hoverBg;
            if (e.Enabled && hasChildren) OpenSubmenu(e, btn);
            else CloseSubmenu();
        };
        return container;
    }

    private void OpenSubmenu(TrayMenuEntry entry, Control rowControl)
    {
        if (_closed || entry.Children is not { Count: > 0 } children) return;
        if (_submenu is not null && ReferenceEquals(_submenuOwner, entry)) return;
        CloseSubmenu();

        var hwnd = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
        if (hwnd == IntPtr.Zero || !GetWindowRect(hwnd, out var pr)) return;

        var scale = RenderScaling > 0 ? RenderScaling : 1.0;
        var rowTopLeft = rowControl.PointToScreen(new Point(0, 0));
        var parentRect = new RectD(pr.Left, pr.Top, pr.Right - pr.Left, pr.Bottom - pr.Top);
        var rowRect = new RectD(rowTopLeft.X, rowTopLeft.Y, parentRect.Width, rowControl.Bounds.Height * scale);
        var rootAnchorX = Root._anchorPxX;
        var rootAnchorY = Root._anchorPxY;

        PixelPoint Place(int w, int h)
        {
            var wa = GetMonitorWorkArea(rootAnchorX, rootAnchorY);
            var work = new RectD(wa.Left, wa.Top, wa.Right - wa.Left, wa.Bottom - wa.Top);
            var p = TrayMenuLayout.PlaceSubmenu(parentRect, rowRect, w, h, work);
            return new PixelPoint((int)Math.Round(p.X), (int)Math.Round(p.Y));
        }

        var sub = new TrayPopupWindow(rootAnchorX, rootAnchorY, children, this, Place);
        _submenu = sub;
        _submenuOwner = entry;
        sub.Closed += (_, _) =>
        {
            if (ReferenceEquals(_submenu, sub))
            {
                _submenu = null;
                _submenuOwner = null;
            }
        };
        sub.MakeNonActivating();
        sub.Show();
    }

    private void CloseSubmenu()
    {
        var sub = _submenu;
        _submenu = null;
        _submenuOwner = null;
        sub?.Dismiss();
    }

    private void OnDeactivated()
    {
        // Deferred check: activation may have moved to our own submenu (or back to the root),
        // in which case the menu stays open so the submenu item's action can run.
        Dispatcher.UIThread.Post(() =>
        {
            var root = Root;
            if (root._closed) return;
            var fg = GetForegroundWindow();
            if (fg != IntPtr.Zero && root.OwnsWindow(fg)) return;
            root.Dismiss();
        });
    }

    private bool OwnsWindow(IntPtr hwnd)
    {
        if (TryGetPlatformHandle()?.Handle == hwnd) return true;
        return _submenu is { _closed: false } sub && sub.OwnsWindow(hwnd);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Root.Dismiss();
            return;
        }
        base.OnKeyDown(e);
    }

    private void Dismiss()
    {
        if (_closed) return;
        _closed = true;
        CloseSubmenu();
        Close();
    }

    private static TrayClickModifiers ReadClickModifiers()
    {
        const int VK_SHIFT = 0x10;
        const int VK_CONTROL = 0x11;
        const int VK_MENU = 0x12;
        var mods = TrayClickModifiers.None;
        if ((GetAsyncKeyState(VK_MENU) & 0x8000) != 0) mods |= TrayClickModifiers.Alt;
        if ((GetAsyncKeyState(VK_SHIFT) & 0x8000) != 0) mods |= TrayClickModifiers.Shift;
        if ((GetAsyncKeyState(VK_CONTROL) & 0x8000) != 0) mods |= TrayClickModifiers.Control;
        return mods;
    }

    private void MakeNonActivating()
    {
        var hwnd = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
        if (hwnd == IntPtr.Zero) return;
        const int GWL_EXSTYLE = -20;
        const int WS_EX_NOACTIVATE = 0x08000000;
        const int WS_EX_TOOLWINDOW = 0x00000080;
        var style = GetWindowLongW(hwnd, GWL_EXSTYLE);
        SetWindowLongW(hwnd, GWL_EXSTYLE, style | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW);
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
            w = Math.Max(IsSubmenu ? 160 : 264, (int)Math.Ceiling(Bounds.Width * scale));
            h = Math.Max(IsSubmenu ? 40 : 120, (int)Math.Ceiling(Bounds.Height * scale));
        }

        var origin = ComputeOrigin(w, h);
        Position = origin;
        const uint SWP_NOSIZE = 0x0001;
        const uint SWP_NOACTIVATE = 0x0010;
        SetWindowPos(hwnd, new IntPtr(-1) /* HWND_TOPMOST */, origin.X, origin.Y, 0, 0, SWP_NOSIZE | SWP_NOACTIVATE);
    }

    private PixelPoint ComputeOrigin(int winW, int winH) =>
        _submenuPlacer?.Invoke(winW, winH) ?? ComputeClampedOrigin(winW, winH);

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
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(POINT pt, uint dwFlags);
    [DllImport("user32.dll")] private static extern bool GetMonitorInfoW(IntPtr hMonitor, ref MONITORINFO lpmi);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vKey);
    [DllImport("user32.dll")] private static extern int GetWindowLongW(IntPtr hWnd, int nIndex);
    [DllImport("user32.dll")] private static extern int SetWindowLongW(IntPtr hWnd, int nIndex, int dwNewLong);
}
