using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using AtlasImage.Destinations;
using AtlasKitWin.Theme;
using AtlasKitWin.Tokens;

namespace AtlasImage.App;

/// <summary>
/// Non-focus-stealing bottom-right AtlasKit toast notification with optional "Show in Explorer" action.
/// Works identically in portable .zip and installed .exe builds without requiring MSIX package identity.
/// </summary>
public sealed class ToastNotificationWindow : Window
{
    public ToastNotificationWindow(string title, string body, string? revealFilePath)
    {
        SystemDecorations = SystemDecorations.None;
        Topmost = true;
        ShowInTaskbar = false;
        CanResize = false;
        ShowActivated = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        Background = Brushes.Transparent;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];

        var isDark = AtlasTheme.IsSystemDarkMode();
        var surface = AtlasDesignTokens.Surface.ForTheme(isDark).ToBrush();
        var border = AtlasDesignTokens.Border.ForTheme(isDark).ToBrush();
        var ink = AtlasDesignTokens.Ink.ForTheme(isDark).ToBrush();
        var muted = AtlasDesignTokens.InkMuted.ForTheme(isDark).ToBrush();
        var accent = AtlasDesignTokens.Accent.ForTheme(isDark).ToBrush();

        var stack = new StackPanel { Spacing = AtlasSpacing.S6, MaxWidth = 320 };
        var header = new DockPanel();
        var closeBtn = new Button { Content = "✕", Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = muted, Padding = new Thickness(4, 0) };
        closeBtn.Click += (_, _) => Close();
        DockPanel.SetDock(closeBtn, Dock.Right);
        header.Children.Add(closeBtn);
        header.Children.Add(new TextBlock { Text = title, FontSize = AtlasTypography.HeadlineSize, FontWeight = FontWeight.Bold, Foreground = ink });
        stack.Children.Add(header);

        stack.Children.Add(new TextBlock { Text = body, FontSize = AtlasTypography.CalloutSize, Foreground = muted, TextWrapping = TextWrapping.Wrap });

        if (!string.IsNullOrWhiteSpace(revealFilePath))
        {
            var showBtn = new Button
            {
                Content = "Show in Explorer",
                FontSize = AtlasTypography.MetaSize,
                Foreground = accent,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(0, 2),
                HorizontalAlignment = HorizontalAlignment.Left
            };
            showBtn.Click += (_, _) =>
            {
                WinNotifier.RevealInExplorer(revealFilePath);
                Close();
            };
            stack.Children.Add(showBtn);
        }

        Content = new Border
        {
            Background = surface,
            BorderBrush = border,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(AtlasRadius.Lg),
            Padding = new Thickness(AtlasSpacing.S12),
            Child = stack
        };

        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4.5) };
        timer.Tick += (_, _) => { timer.Stop(); Close(); };
        timer.Start();

        Opened += (_, _) =>
        {
            MakeNoActivate();
            PositionBottomRight();
        };
    }

    private void PositionBottomRight()
    {
        var primary = Screens.Primary;
        if (primary is null) return;
        var work = primary.WorkingArea;
        var scale = primary.Scaling > 0 ? primary.Scaling : 1.0;
        var w = (int)(Bounds.Width * scale);
        var h = (int)(Bounds.Height * scale);
        Position = new PixelPoint(work.Right - w - (int)(16 * scale), work.Bottom - h - (int)(16 * scale));
    }

    private void MakeNoActivate()
    {
        var hwnd = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
        if (hwnd == IntPtr.Zero) return;
        const int GWL_EXSTYLE = -20;
        var style = GetWindowLongW(hwnd, GWL_EXSTYLE);
        SetWindowLongW(hwnd, GWL_EXSTYLE, style | 0x08000000 | 0x00000080);
    }

    [DllImport("user32.dll")] private static extern int GetWindowLongW(IntPtr hWnd, int nIndex);
    [DllImport("user32.dll")] private static extern int SetWindowLongW(IntPtr hWnd, int nIndex, int dwNewLong);
}
