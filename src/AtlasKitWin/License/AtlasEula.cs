using System.Diagnostics;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using AtlasKitWin.Theme;
using AtlasKitWin.Tokens;

namespace AtlasKitWin.License;

public readonly record struct AtlasAcknowledgement(string Name, string License, string? Url = null);

/// <summary>
/// Atlas Suite End User License Agreement (EULA v1, © 2026 Gary Howe).
/// </summary>
public static class AtlasEula
{
    public const int Version = 1;
    public const string Copyright = "© 2026 Gary Howe";
    public const string AcceptedVersionArg = "-atlas.eula.acceptedVersion";

    private const string Section9Heading = "## 9. Privacy and update checks";
    private const string Section10Heading = "## 10. Updates and changes to this Agreement";

    private static readonly Lazy<string> _bundledText = new(LoadBundledText);

    public static string GetText(string? privacySection = null)
    {
        var text = _bundledText.Value;
        if (privacySection is null) return text;

        var startIdx = text.IndexOf(Section9Heading, StringComparison.Ordinal);
        var nextIdx = text.IndexOf(Section10Heading, startIdx >= 0 ? startIdx : 0, StringComparison.Ordinal);
        if (startIdx < 0 || nextIdx < 0)
            throw new InvalidOperationException("Bundled EULA.md is missing section 9 or 10 headings.");

        var body = privacySection.Trim();
        return text[..(startIdx + Section9Heading.Length)] + "\n\n" + body + "\n\n" + text[nextIdx..];
    }

    public static bool IsAccepted(int acceptedVersion, string[]? cliArgs = null)
    {
        if (acceptedVersion >= Version) return true;
        if (cliArgs is not null)
        {
            for (int i = 0; i < cliArgs.Length - 1; i++)
            {
                if (string.Equals(cliArgs[i], AcceptedVersionArg, StringComparison.OrdinalIgnoreCase) &&
                    int.TryParse(cliArgs[i + 1], out var v) && v >= Version)
                {
                    return true;
                }
            }
        }
        return false;
    }

    private static string LoadBundledText()
    {
        var asm = typeof(AtlasEula).Assembly;
        using var stream = asm.GetManifestResourceStream("AtlasKitWin.Resources.EULA.md")
            ?? throw new InvalidOperationException("Embedded AtlasKit EULA.md resource is missing.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}

/// <summary>
/// First-run License Agreement window (Agree / Quit). Styled with AtlasKit tokens.
/// </summary>
public sealed class LicenseAgreementWindow : Window
{
    public bool Accepted { get; private set; }

    public LicenseAgreementWindow(string appName, string? privacySection = null, bool readOnly = false,
        IReadOnlyList<AtlasAcknowledgement>? acknowledgements = null)
    {
        Title = readOnly ? $"{appName} License Agreement" : $"{appName} — License Agreement";
        Width = 560;
        Height = 520;
        MinWidth = 460;
        MinHeight = 380;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        CanResize = true;

        var isDark = AtlasTheme.IsSystemDarkMode();
        AtlasTheme.ApplyWindowChrome(this, isDark);

        var ink = AtlasDesignTokens.Ink.ForTheme(isDark).ToBrush();
        var muted = AtlasDesignTokens.InkMuted.ForTheme(isDark).ToBrush();
        var surfaceMuted = AtlasDesignTokens.SurfaceMuted.ForTheme(isDark).ToBrush();
        var border = AtlasDesignTokens.Border.ForTheme(isDark).ToBrush();
        var accent = AtlasDesignTokens.Accent.ForTheme(isDark).ToBrush();
        var onAccent = AtlasDesignTokens.OnAccent.ForTheme(isDark).ToBrush();

        var root = new DockPanel { Margin = new Thickness(AtlasSpacing.S24) };

        // Header
        var header = new StackPanel { Spacing = AtlasSpacing.S4, Margin = new Thickness(0, 0, 0, AtlasSpacing.S12) };
        header.Children.Add(new TextBlock
        {
            Text = $"{appName} License Agreement",
            FontSize = AtlasTypography.Title2Size,
            FontWeight = FontWeight.Bold,
            Foreground = ink
        });
        header.Children.Add(new TextBlock
        {
            Text = $"Atlas Suite End User License Agreement (Version {AtlasEula.Version}) · {AtlasEula.Copyright}",
            FontSize = AtlasTypography.CalloutSize,
            Foreground = muted
        });
        DockPanel.SetDock(header, Dock.Top);
        root.Children.Add(header);

        // Footer buttons
        var footer = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = AtlasSpacing.S8,
            Margin = new Thickness(0, AtlasSpacing.S16, 0, 0)
        };

        if (readOnly)
        {
            var closeBtn = new Button
            {
                Content = "Close",
                MinWidth = 88,
                IsDefault = true,
                IsCancel = true
            };
            closeBtn.Click += (_, _) => Close();
            footer.Children.Add(closeBtn);
        }
        else
        {
            var quitBtn = new Button
            {
                Content = "Quit",
                MinWidth = 88,
                IsCancel = true
            };
            quitBtn.Click += (_, _) =>
            {
                Accepted = false;
                Close();
            };

            var agreeBtn = new Button
            {
                Content = "Agree",
                MinWidth = 96,
                Background = accent,
                Foreground = onAccent,
                FontWeight = FontWeight.SemiBold,
                IsDefault = true
            };
            agreeBtn.Click += (_, _) =>
            {
                Accepted = true;
                Close();
            };

            footer.Children.Add(quitBtn);
            footer.Children.Add(agreeBtn);
        }

        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(footer);

        // Scrollable license body
        var bodyStack = new StackPanel { Spacing = AtlasSpacing.S12, Margin = new Thickness(AtlasSpacing.S16) };
        bodyStack.Children.Add(new TextBox
        {
            Text = AtlasEula.GetText(privacySection),
            IsReadOnly = true,
            TextWrapping = TextWrapping.Wrap,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Foreground = ink,
            FontSize = AtlasTypography.CalloutSize
        });

        if (acknowledgements is { Count: > 0 })
        {
            bodyStack.Children.Add(new Border { Height = 1, Background = border, Margin = new Thickness(0, AtlasSpacing.S8) });
            bodyStack.Children.Add(new TextBlock
            {
                Text = "THIRD-PARTY ACKNOWLEDGEMENTS",
                FontSize = AtlasTypography.SectionLabelSize,
                FontWeight = FontWeight.Bold,
                Foreground = muted
            });
            foreach (var ack in acknowledgements)
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = AtlasSpacing.S6 };
                row.Children.Add(new TextBlock { Text = $"• {ack.Name} — {ack.License}", FontSize = AtlasTypography.CalloutSize, Foreground = ink });
                if (!string.IsNullOrWhiteSpace(ack.Url))
                {
                    var link = new Button
                    {
                        Content = ack.Url,
                        Background = Brushes.Transparent,
                        BorderThickness = new Thickness(0),
                        Padding = new Thickness(2, 0),
                        Foreground = accent,
                        FontSize = AtlasTypography.MetaSize
                    };
                    var url = ack.Url;
                    link.Click += (_, _) => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
                    row.Children.Add(link);
                }
                bodyStack.Children.Add(row);
            }
        }

        var well = new Border
        {
            Background = surfaceMuted,
            BorderBrush = border,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(AtlasRadius.Md),
            Child = new ScrollViewer { Content = bodyStack }
        };
        root.Children.Add(well);

        Content = root;
    }
}
