using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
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
    private readonly List<Control> _inkText = new();
    private readonly List<Control> _mutedText = new();
    private readonly List<Control> _accentText = new();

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

        AtlasTheme.ApplyWindowChrome(this);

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

        root.Children.Add(Ink(new TextBlock
        {
            Text = appName,
            FontSize = AtlasTypography.Title2Size,
            FontWeight = FontWeight.Bold,
            HorizontalAlignment = HorizontalAlignment.Center
        }));

        root.Children.Add(Muted(new TextBlock
        {
            Text = $"Version {version}",
            FontSize = AtlasTypography.CalloutSize,
            HorizontalAlignment = HorizontalAlignment.Center
        }));

        root.Children.Add(Muted(new TextBlock
        {
            Text = AtlasEula.Copyright,
            FontSize = AtlasTypography.MetaSize,
            HorizontalAlignment = HorizontalAlignment.Center
        }));

        var links = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = AtlasSpacing.S12,
            HorizontalAlignment = HorizontalAlignment.Center
        };

        var ghBtn = Accent(new Button
        {
            Content = "GitHub Repository",
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0)
        });
        ghBtn.Click += (_, _) => Process.Start(new ProcessStartInfo(repoUrl) { UseShellExecute = true });

        var eulaBtn = Accent(new Button
        {
            Content = "License & Acknowledgements…",
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0)
        });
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

        AtlasTheme.BindLive(this, ApplyTheme);
    }

    private T Ink<T>(T control) where T : Control { _inkText.Add(control); return control; }
    private T Muted<T>(T control) where T : Control { _mutedText.Add(control); return control; }
    private T Accent<T>(T control) where T : Control { _accentText.Add(control); return control; }

    /// <summary>Re-assigns every themed brush in place.</summary>
    private void ApplyTheme(bool dark)
    {
        var ink = AtlasDesignTokens.Ink.ForTheme(dark).ToBrush();
        var muted = AtlasDesignTokens.InkMuted.ForTheme(dark).ToBrush();
        var accent = AtlasDesignTokens.Accent.ForTheme(dark).ToBrush();

        foreach (var c in _inkText) c.SetValue(TextElement.ForegroundProperty, ink);
        foreach (var c in _mutedText) c.SetValue(TextElement.ForegroundProperty, muted);
        foreach (var c in _accentText) c.SetValue(TextElement.ForegroundProperty, accent);
    }
}
