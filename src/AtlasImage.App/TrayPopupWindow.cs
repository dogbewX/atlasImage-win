using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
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
/// AtlasKit-styled floating tray menu popup that opens strictly clamped inside the current monitor's
/// working area (above the cursor when near the taskbar/overflow tray) so Quit and Settings are never clipped.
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

        Deactivated += (_, _) => Dismiss();
        Opened += (_, _) =>
        {
            PositionClamped();
            if (TryGetPlatformHandle()?.Handle is { } hwnd && hwnd != IntPtr.Zero)
                SetForegroundWindow(hwnd);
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

    private void PositionClamped()
    {
        var screen = Screens.ScreenFromPoint(new PixelPoint(_anchorPxX, _anchorPxY)) ?? Screens.Primary;
        if (screen is null) return;
        var work = screen.WorkingArea;
        var scale = screen.Scaling > 0 ? screen.Scaling : (RenderScaling > 0 ? RenderScaling : 1.0);

        int w = Math.Max(260, (int)Math.Ceiling(Bounds.Width * scale));
        int h = Math.Max(100, (int)Math.Ceiling(Bounds.Height * scale));
        int pad = (int)Math.Round(8 * scale);

        // Prefer opening ABOVE the cursor when in the lower half of the screen (taskbar / overflow tray)
        int x = _anchorPxX - w / 2;
        int y = _anchorPxY > work.Y + work.Height / 2
            ? _anchorPxY - h - pad
            : _anchorPxY + pad;

        x = Math.Clamp(x, work.X + pad, Math.Max(work.X + pad, work.Right - w - pad));
        y = Math.Clamp(y, work.Y + pad, Math.Max(work.Y + pad, work.Bottom - h - pad));

        Position = new PixelPoint(x, y);
    }

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);
}
