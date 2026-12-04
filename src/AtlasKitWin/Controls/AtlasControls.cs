using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using AtlasKitWin.Theme;
using AtlasKitWin.Tokens;

namespace AtlasKitWin.Controls;

public static class AtlasCopy
{
    public static string MenuPath(params string[] items) => string.Join(" ▸ ", items);
    public static string UpdateAvailable(string appName, string version) => $"{appName} {version} is available.";
    public const string DismissUntilNextLaunch = "Dismiss until next launch";
}

/// <summary>
/// Monospaced bold 10px shortcut badge ("Ctrl+Shift+A" or single key "E"). Null shows "not set".
/// </summary>
public sealed class KeyBadge : Border
{
    public KeyBadge(string? shortcut, bool? forceDark = null)
    {
        var isDark = forceDark ?? AtlasTheme.IsSystemDarkMode();
        if (string.IsNullOrWhiteSpace(shortcut))
        {
            Background = Brushes.Transparent;
            Child = new TextBlock
            {
                Text = "not set",
                FontSize = AtlasTypography.CalloutSize,
                Foreground = AtlasDesignTokens.InkMuted.ForTheme(isDark).ToBrush()
            };
            return;
        }

        Background = new SolidColorBrush(AtlasDesignTokens.Ink.ForTheme(isDark).ToAvaloniaColor(), 0.12);
        CornerRadius = new CornerRadius(AtlasRadius.Xs);
        Padding = new Thickness(AtlasSpacing.S4, 1);
        Child = new TextBlock
        {
            Text = shortcut,
            FontFamily = new FontFamily(AtlasTypography.MonoFamily),
            FontSize = AtlasTypography.KeyBadgeSize,
            FontWeight = FontWeight.Bold,
            Foreground = AtlasDesignTokens.Ink.ForTheme(isDark).ToBrush()
        };
    }
}

/// <summary>
/// AtlasKit 92×76 rounded-10 destination tile with glyph, label, and optional top-right KeyBadge.
/// </summary>
public sealed class DestinationTile : Button
{
    public DestinationTile(string title, string glyph, string? key, Action onClick, bool? forceDark = null)
    {
        var isDark = forceDark ?? AtlasTheme.IsSystemDarkMode();
        Width = AtlasLayout.DestinationTileWidth;
        Height = AtlasLayout.DestinationTileHeight;
        Padding = new Thickness(0);
        CornerRadius = new CornerRadius(AtlasRadius.Lg);
        Background = AtlasDesignTokens.SurfaceMuted.ForTheme(isDark).ToBrush();
        BorderBrush = AtlasDesignTokens.Border.ForTheme(isDark).ToBrush();
        BorderThickness = new Thickness(1);
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;

        var grid = new Grid();
        var stack = new StackPanel
        {
            Spacing = AtlasSpacing.S6,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        stack.Children.Add(new TextBlock
        {
            Text = glyph,
            FontSize = 22,
            HorizontalAlignment = HorizontalAlignment.Center,
            Foreground = AtlasDesignTokens.Ink.ForTheme(isDark).ToBrush()
        });
        stack.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = AtlasTypography.CalloutSize,
            HorizontalAlignment = HorizontalAlignment.Center,
            Foreground = AtlasDesignTokens.Ink.ForTheme(isDark).ToBrush(),
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        grid.Children.Add(stack);

        if (!string.IsNullOrWhiteSpace(key))
        {
            var badge = new KeyBadge(key, isDark)
            {
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(AtlasSpacing.S4)
            };
            grid.Children.Add(badge);
        }

        Content = grid;
        Click += (_, _) => onClick();
    }
}

/// <summary>
/// AtlasKit 28px non-focusable update banner ("AtlasImage 1.1.0 is available." · Download · ×).
/// </summary>
public sealed class UpdateBanner : Border
{
    public UpdateBanner(string appName, string version, Action onDownload, Action onDismiss, bool? forceDark = null)
    {
        var isDark = forceDark ?? AtlasTheme.IsSystemDarkMode();
        Height = AtlasLayout.BarHeight;
        Background = AtlasDesignTokens.Chrome.ForTheme(isDark).ToBrush();
        BorderBrush = AtlasDesignTokens.Border.ForTheme(isDark).ToBrush();
        BorderThickness = new Thickness(0, 0, 0, 1);
        Padding = new Thickness(AtlasSpacing.S10, 0);

        var dock = new DockPanel();
        var closeBtn = new Button
        {
            Content = "✕",
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Focusable = false,
            Padding = new Thickness(4, 0),
            Foreground = AtlasDesignTokens.InkMuted.ForTheme(isDark).ToBrush(),
            VerticalAlignment = VerticalAlignment.Center
        };
        ToolTip.SetTip(closeBtn, AtlasCopy.DismissUntilNextLaunch);
        closeBtn.Click += (_, _) => onDismiss();
        DockPanel.SetDock(closeBtn, Dock.Right);
        dock.Children.Add(closeBtn);

        var left = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = AtlasSpacing.S8,
            VerticalAlignment = VerticalAlignment.Center
        };
        left.Children.Add(new TextBlock
        {
            Text = AtlasCopy.UpdateAvailable(appName, version),
            FontSize = AtlasTypography.CalloutSize,
            Foreground = AtlasDesignTokens.Ink.ForTheme(isDark).ToBrush(),
            VerticalAlignment = VerticalAlignment.Center
        });
        var dlBtn = new Button
        {
            Content = "Download",
            Focusable = false,
            FontSize = AtlasTypography.MetaSize,
            Padding = new Thickness(8, 2),
            Background = AtlasDesignTokens.Accent.ForTheme(isDark).ToBrush(),
            Foreground = AtlasDesignTokens.OnAccent.ForTheme(isDark).ToBrush()
        };
        dlBtn.Click += (_, _) => onDownload();
        left.Children.Add(dlBtn);

        dock.Children.Add(left);
        Child = dock;
    }
}

/// <summary>
/// Collapsible sidebar/inspector section with uppercase 10px AtlasKit header.
/// </summary>
public sealed class CollapsibleSection : StackPanel
{
    private readonly Border _bodyHost;
    private readonly TextBlock _chevron;
    private bool _expanded;

    public CollapsibleSection(string title, Control body, bool defaultExpanded = true, Action<bool>? onToggle = null, bool? forceDark = null)
    {
        var isDark = forceDark ?? AtlasTheme.IsSystemDarkMode();
        _expanded = defaultExpanded;
        Spacing = AtlasSpacing.S4;

        var headerBtn = new Button
        {
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(AtlasSpacing.S4, AtlasSpacing.S2),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left
        };

        var headerRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = AtlasSpacing.S4 };
        _chevron = new TextBlock
        {
            Text = _expanded ? "▾" : "▸",
            FontSize = AtlasTypography.SectionLabelSize,
            Foreground = AtlasDesignTokens.InkMuted.ForTheme(isDark).ToBrush(),
            VerticalAlignment = VerticalAlignment.Center
        };
        headerRow.Children.Add(_chevron);
        headerRow.Children.Add(new TextBlock
        {
            Text = title.ToUpperInvariant(),
            FontSize = AtlasTypography.SectionLabelSize,
            FontWeight = FontWeight.Bold,
            Foreground = AtlasDesignTokens.InkMuted.ForTheme(isDark).ToBrush(),
            VerticalAlignment = VerticalAlignment.Center
        });
        headerBtn.Content = headerRow;

        _bodyHost = new Border { Child = body, IsVisible = _expanded };

        headerBtn.Click += (_, _) =>
        {
            _expanded = !_expanded;
            _bodyHost.IsVisible = _expanded;
            _chevron.Text = _expanded ? "▾" : "▸";
            onToggle?.Invoke(_expanded);
        };

        Children.Add(headerBtn);
        Children.Add(_bodyHost);
    }
}
