using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using AtlasImage.Core;
using AtlasImage.SettingsUI;
using AtlasKitWin.Controls;
using AtlasKitWin.Theme;
using AtlasKitWin.Tokens;

namespace AtlasImage.App;

/// <summary>
/// First-launch Welcome sheet showing main hotkeys, Start-at-login toggle, and Done button.
/// Closing without clicking Done shows the sheet again on next launch.
/// </summary>
public sealed class WelcomeWindow : Window
{
    public WelcomeWindow(AppSettings settings, IHotkeyService hotkeys, Bitmap? appIcon)
    {
        Title = "Welcome to AtlasImage";
        Width = AtlasLayout.SheetWidth;
        Height = 400;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        var isDark = AtlasTheme.IsSystemDarkMode();
        AtlasTheme.ApplyWindowChrome(this, isDark);

        var ink = AtlasDesignTokens.Ink.ForTheme(isDark).ToBrush();
        var muted = AtlasDesignTokens.InkMuted.ForTheme(isDark).ToBrush();
        var border = AtlasDesignTokens.Border.ForTheme(isDark).ToBrush();
        var accent = AtlasDesignTokens.Accent.ForTheme(isDark).ToBrush();
        var onAccent = AtlasDesignTokens.OnAccent.ForTheme(isDark).ToBrush();

        var root = new StackPanel
        {
            Margin = new Thickness(AtlasSpacing.S24),
            Spacing = AtlasSpacing.S12
        };

        var header = new StackPanel { Orientation = Orientation.Horizontal, Spacing = AtlasSpacing.S12 };
        if (appIcon is not null) header.Children.Add(new Image { Source = appIcon, Width = 48, Height = 48 });
        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 2 };
        titles.Children.Add(new TextBlock { Text = "Welcome to AtlasImage", FontSize = AtlasTypography.Title2Size, FontWeight = FontWeight.Bold, Foreground = ink });
        titles.Children.Add(new TextBlock { Text = "AtlasImage lives in the system tray. Press a hotkey anytime.", FontSize = AtlasTypography.CalloutSize, Foreground = muted });
        header.Children.Add(titles);
        root.Children.Add(header);

        var card = new Border
        {
            Background = AtlasDesignTokens.SurfaceMuted.ForTheme(isDark).ToBrush(),
            BorderBrush = border,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(AtlasRadius.Md),
            Padding = new Thickness(AtlasSpacing.S12)
        };
        var shortcutList = new StackPanel { Spacing = AtlasSpacing.S8 };
        foreach (var act in new[] { ShortcutAction.CaptureArea, ShortcutAction.CaptureWindow, ShortcutAction.CaptureFullscreen })
        {
            var row = new DockPanel();
            var badge = new KeyBadge(hotkeys.GetDisplayString(act), isDark);
            DockPanel.SetDock(badge, Dock.Right);
            row.Children.Add(badge);
            row.Children.Add(new TextBlock
            {
                Text = act switch
                {
                    ShortcutAction.CaptureArea => "Capture area",
                    ShortcutAction.CaptureWindow => "Capture window",
                    _ => "Capture full screen"
                },
                FontSize = AtlasTypography.BodySize,
                Foreground = ink,
                VerticalAlignment = VerticalAlignment.Center
            });
            shortcutList.Children.Add(row);
        }
        shortcutList.Children.Add(new TextBlock
        {
            Text = "Change any hotkey anytime in Settings › Hotkeys.",
            FontSize = AtlasTypography.MetaSize,
            Foreground = muted
        });
        card.Child = shortcutList;
        root.Children.Add(card);

        var loginError = new TextBlock
        {
            FontSize = AtlasTypography.MetaSize,
            Foreground = AtlasDesignTokens.Danger.ForTheme(isDark).ToBrush(),
            IsVisible = false,
            TextWrapping = TextWrapping.Wrap
        };
        var loginBox = new CheckBox { Content = "Start at Windows login", IsChecked = settings.StartAtLogin };
        loginBox.IsCheckedChanged += (_, _) =>
        {
            var want = loginBox.IsChecked == true;
            var (ok, err) = LoginItemManager.SetEnabled(want);
            if (ok)
            {
                settings.StartAtLogin = want;
                loginError.IsVisible = false;
            }
            else
            {
                loginError.Text = err ?? "Failed to update login item.";
                loginError.IsVisible = true;
                loginBox.IsChecked = !want;
            }
        };
        root.Children.Add(loginBox);
        root.Children.Add(loginError);

        var doneBtn = new Button
        {
            Content = "Done",
            MinWidth = 96,
            HorizontalAlignment = HorizontalAlignment.Right,
            Background = accent,
            Foreground = onAccent,
            FontWeight = FontWeight.SemiBold,
            IsDefault = true
        };
        doneBtn.Click += (_, _) =>
        {
            settings.HasCompletedOnboarding = true;
            Close();
        };
        root.Children.Add(doneBtn);

        Content = root;
    }
}
