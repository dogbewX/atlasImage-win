using System.Diagnostics;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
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
/// First-run License Agreement window (Agree / Quit). Styled with AtlasKit tokens and restyled live
/// on theme changes; brought to the foreground with Agree focused by <see cref="ActivationGate"/>.
/// </summary>
public sealed class LicenseAgreementWindow : Window
{
    public bool Accepted { get; private set; }

    private readonly List<Control> _inkText = new();
    private readonly List<Control> _mutedText = new();
    private readonly List<Control> _accentText = new();
    private readonly List<Border> _dividers = new();
    private readonly Button? _agreeBtn;
    private readonly Border _well;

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

        AtlasTheme.ApplyWindowChrome(this);

        var root = new DockPanel { Margin = new Thickness(AtlasSpacing.S24) };

        // Header
        var header = new StackPanel { Spacing = AtlasSpacing.S4, Margin = new Thickness(0, 0, 0, AtlasSpacing.S12) };
        header.Children.Add(Ink(new TextBlock
        {
            Text = $"{appName} License Agreement",
            FontSize = AtlasTypography.Title2Size,
            FontWeight = FontWeight.Bold
        }));
        header.Children.Add(Muted(new TextBlock
        {
            Text = $"Atlas Suite End User License Agreement (Version {AtlasEula.Version}) · {AtlasEula.Copyright}",
            FontSize = AtlasTypography.CalloutSize
        }));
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

        Button defaultButton;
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
            defaultButton = closeBtn;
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
            _agreeBtn = agreeBtn;
            defaultButton = agreeBtn;
        }

        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(footer);

        // Scrollable license body
        var bodyStack = new StackPanel { Spacing = AtlasSpacing.S12, Margin = new Thickness(AtlasSpacing.S16) };
        bodyStack.Children.Add(Ink(new TextBox
        {
            Text = AtlasEula.GetText(privacySection),
            IsReadOnly = true,
            TextWrapping = TextWrapping.Wrap,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            FontSize = AtlasTypography.CalloutSize
        }));

        if (acknowledgements is { Count: > 0 })
        {
            var divider = new Border { Height = 1, Margin = new Thickness(0, AtlasSpacing.S8) };
            _dividers.Add(divider);
            bodyStack.Children.Add(divider);
            bodyStack.Children.Add(Muted(new TextBlock
            {
                Text = "THIRD-PARTY ACKNOWLEDGEMENTS",
                FontSize = AtlasTypography.SectionLabelSize,
                FontWeight = FontWeight.Bold
            }));
            foreach (var ack in acknowledgements)
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = AtlasSpacing.S6 };
                row.Children.Add(Ink(new TextBlock { Text = $"• {ack.Name} — {ack.License}", FontSize = AtlasTypography.CalloutSize }));
                if (!string.IsNullOrWhiteSpace(ack.Url))
                {
                    var link = Accent(new Button
                    {
                        Content = ack.Url,
                        Background = Brushes.Transparent,
                        BorderThickness = new Thickness(0),
                        Padding = new Thickness(2, 0),
                        FontSize = AtlasTypography.MetaSize
                    });
                    var url = ack.Url;
                    link.Click += (_, _) => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
                    row.Children.Add(link);
                }
                bodyStack.Children.Add(row);
            }
        }

        _well = new Border
        {
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(AtlasRadius.Md),
            Child = new ScrollViewer { Content = bodyStack }
        };
        root.Children.Add(_well);

        Content = root;

        AtlasTheme.BindLive(this, ApplyTheme);
        ActivationGate.Attach(this, defaultButton);
    }

    private T Ink<T>(T control) where T : Control { _inkText.Add(control); return control; }
    private T Muted<T>(T control) where T : Control { _mutedText.Add(control); return control; }
    private T Accent<T>(T control) where T : Control { _accentText.Add(control); return control; }

    /// <summary>Re-assigns every themed brush in place (no rebuild, so scroll position and text are kept).</summary>
    private void ApplyTheme(bool dark)
    {
        var ink = AtlasDesignTokens.Ink.ForTheme(dark).ToBrush();
        var muted = AtlasDesignTokens.InkMuted.ForTheme(dark).ToBrush();
        var surfaceMuted = AtlasDesignTokens.SurfaceMuted.ForTheme(dark).ToBrush();
        var border = AtlasDesignTokens.Border.ForTheme(dark).ToBrush();
        var accent = AtlasDesignTokens.Accent.ForTheme(dark).ToBrush();
        var onAccent = AtlasDesignTokens.OnAccent.ForTheme(dark).ToBrush();

        foreach (var c in _inkText) c.SetValue(TextElement.ForegroundProperty, ink);
        foreach (var c in _mutedText) c.SetValue(TextElement.ForegroundProperty, muted);
        foreach (var c in _accentText) c.SetValue(TextElement.ForegroundProperty, accent);
        foreach (var d in _dividers) d.Background = border;
        if (_agreeBtn is not null)
        {
            _agreeBtn.Background = accent;
            _agreeBtn.Foreground = onAccent;
        }
        _well.Background = surfaceMuted;
        _well.BorderBrush = border;
    }
}
