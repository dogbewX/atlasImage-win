using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using AtlasKitWin.Tokens;

namespace AtlasImage.CaptureWin;

/// <summary>
/// Bottom-center floating AtlasKit HUD shown during "Capture after delay" without stealing keyboard focus.
/// </summary>
public sealed class CountdownHudWindow : Window
{
    private readonly TextBlock _label;

    public CountdownHudWindow(int seconds)
    {
        SystemDecorations = SystemDecorations.None;
        Topmost = true;
        ShowInTaskbar = false;
        CanResize = false;
        ShowActivated = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        Background = Brushes.Transparent;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];

        _label = new TextBlock
        {
            Text = FormatText(seconds),
            FontSize = AtlasTypography.BodySize,
            FontWeight = FontWeight.SemiBold,
            Foreground = AtlasDesignTokens.Ink.Dark.ToBrush(),
            VerticalAlignment = VerticalAlignment.Center
        };

        Content = new Border
        {
            Background = new SolidColorBrush(AtlasDesignTokens.Surface.Dark.ToAvaloniaColor(), 0.92),
            BorderBrush = AtlasDesignTokens.Border.Dark.ToBrush(),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(AtlasRadius.Xl),
            Padding = new Thickness(AtlasSpacing.S20, AtlasSpacing.S10),
            Child = _label
        };

        Opened += (_, _) =>
        {
            MakeNonActivating();
            PositionBottomCenter();
        };
    }

    public void UpdateSeconds(int seconds) => _label.Text = FormatText(seconds);

    private static string FormatText(int seconds) => $"Capturing in {seconds}… press Esc to cancel";

    private void PositionBottomCenter()
    {
        var primary = Screens.Primary;
        if (primary is null) return;
        var work = primary.WorkingArea;
        var scale = primary.Scaling > 0 ? primary.Scaling : 1.0;
        var pxW = (int)(Bounds.Width * scale);
        var pxH = (int)(Bounds.Height * scale);
        Position = new PixelPoint(
            work.X + (work.Width - pxW) / 2,
            work.Y + work.Height - pxH - (int)(48 * scale));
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

    [DllImport("user32.dll")] private static extern int GetWindowLongW(IntPtr hWnd, int nIndex);
    [DllImport("user32.dll")] private static extern int SetWindowLongW(IntPtr hWnd, int nIndex, int dwNewLong);
}
