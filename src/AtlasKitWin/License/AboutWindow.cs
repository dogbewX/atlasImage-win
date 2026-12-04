using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using AtlasKitWin.Theme;
using AtlasKitWin.Tokens;

namespace AtlasKitWin.License;

/// <summary>
/// AtlasKit About window showing app icon, version, GitHub link, EULA, and third-party acknowledgements.
/// </summary>
public sealed class AboutWindow : Window
{
    public AboutWindow(
        string appName,
        string version,
        string repoUrl,
        Bitmap? appIcon,
        IReadOnlyList<AtlasAcknowledgement> acknowledgements,
        string? privacySection = null)
    {
        Title = $"About {appName}";
        Width = AtlasLayout.SheetWidth;
        Height = 360;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        var isDark = AtlasTheme.IsSystemDarkMode();
        AtlasTheme.ApplyWindowChrome(this, isDark);

        var ink = AtlasDesignTokens.Ink.ForTheme(isDark).ToBrush();
        var muted = AtlasDesignTokens.InkMuted.ForTheme(isDark).ToBrush();
        var accent = AtlasDesignTokens.Accent.ForTheme(isDark).ToBrush();

        var root = new StackPanel
        {
            Margin = new Thickness(AtlasSpacing.S24),
            Spacing = AtlasSpacing.S12,
            HorizontalAlignment = HorizontalAlignment.Center
        };

        if (appIcon is not null)
        {
            root.Children.Add(new Image
            {
                Source = appIcon,
                Width = 64,
                Height = 64,
                HorizontalAlignment = HorizontalAlignment.Center
            });
        }

        root.Children.Add(new TextBlock
        {
            Text = appName,
            FontSize = AtlasTypography.Title2Size,
            FontWeight = FontWeight.Bold,
            Foreground = ink,
            HorizontalAlignment = HorizontalAlignment.Center
        });

        root.Children.Add(new TextBlock
        {
            Text = $"Version {version}",
            FontSize = AtlasTypography.CalloutSize,
            Foreground = muted,
            HorizontalAlignment = HorizontalAlignment.Center
        });

        root.Children.Add(new TextBlock
        {
            Text = AtlasEula.Copyright,
            FontSize = AtlasTypography.MetaSize,
            Foreground = muted,
            HorizontalAlignment = HorizontalAlignment.Center
        });

        var links = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = AtlasSpacing.S12,
            HorizontalAlignment = HorizontalAlignment.Center
        };

        var ghBtn = new Button
        {
            Content = "GitHub Repository",
            Foreground = accent,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0)
        };
        ghBtn.Click += (_, _) => Process.Start(new ProcessStartInfo(repoUrl) { UseShellExecute = true });

        var eulaBtn = new Button
        {
            Content = "License & Acknowledgements…",
            Foreground = accent,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0)
        };
        eulaBtn.Click += (_, _) =>
        {
            var win = new LicenseAgreementWindow(appName, privacySection, readOnly: true, acknowledgements);
            win.Show(this);
        };

        links.Children.Add(ghBtn);
        links.Children.Add(eulaBtn);
        root.Children.Add(links);

        var closeBtn = new Button
        {
            Content = "OK",
            MinWidth = 88,
            HorizontalAlignment = HorizontalAlignment.Center,
            IsDefault = true,
            IsCancel = true,
            Margin = new Thickness(0, AtlasSpacing.S8, 0, 0)
        };
        closeBtn.Click += (_, _) => Close();
        root.Children.Add(closeBtn);

        Content = root;
    }
}
