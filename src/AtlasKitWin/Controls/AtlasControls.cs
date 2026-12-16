using System.Globalization;
using Avalonia;
using Avalonia.Automation;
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

    /// <summary>"2 blocked · 1 done", "2 blocked", "1 done", or "" when both counts are zero.</summary>
    public static string StatusSummary(int blocked, int done)
    {
        blocked = Math.Max(0, blocked);
        done = Math.Max(0, done);
        if (blocked > 0 && done > 0) return $"{blocked} blocked \u00b7 {done} done";
        if (blocked > 0) return $"{blocked} blocked";
        if (done > 0) return $"{done} done";
        return "";
    }
}

/// <summary>
/// AtlasKit elapsed-time format: "42s", "1:05", "1h 05m".
/// </summary>
public static class ElapsedFormat
{
    public static string Format(TimeSpan elapsed)
    {
        var total = Math.Max(0L, (long)Math.Floor(elapsed.TotalSeconds));
        if (total < 60) return string.Create(CultureInfo.InvariantCulture, $"{total}s");
        if (total < 3600) return string.Create(CultureInfo.InvariantCulture, $"{total / 60}:{total % 60:00}");
        return string.Create(CultureInfo.InvariantCulture, $"{total / 3600}h {total % 3600 / 60:00}m");
    }
}

/// <summary>
/// Token-backed helpers for row highlights and no-layout-shift focus borders.
/// </summary>
public static class AtlasControls
{
    public static IBrush RowHighlight(bool active, bool? forceDark = null)
    {
        var isDark = forceDark ?? AtlasTheme.IsDark;
        return new SolidColorBrush(AtlasDesignTokens.Accent.ForTheme(isDark).ToAvaloniaColor(),
            active ? AtlasOpacity.RowActive : AtlasOpacity.RowSelected);
    }

    public static (IBrush Brush, Thickness Thickness) FocusBorder(bool focused, bool indicator = false, bool? forceDark = null)
    {
        var thickness = new Thickness(indicator ? AtlasLayout.IndicatorStroke : AtlasLayout.FocusStroke);
        if (!focused) return (Brushes.Transparent, thickness);
        var isDark = forceDark ?? AtlasTheme.IsDark;
        return (AtlasDesignTokens.Accent.ForTheme(isDark).ToBrush(), thickness);
    }

    /// <summary>Live controls follow AtlasTheme; pinned controls apply once.</summary>
    internal static void Bind(Control control, bool? forceDark, Action<bool> apply)
    {
        if (forceDark is null) AtlasTheme.BindLive(control, apply);
        else apply(forceDark.Value);
    }
}

/// <summary>
/// Monospaced bold 10px shortcut badge ("Ctrl+Shift+A" or single key "E"). Null shows "not set".
/// </summary>
public sealed class KeyBadge : Border
{
    private readonly TextBlock _text;
    private readonly bool _empty;

    public KeyBadge(string? shortcut, bool? forceDark = null)
    {
        _empty = string.IsNullOrWhiteSpace(shortcut);
        if (_empty)
        {
            Background = Brushes.Transparent;
            _text = new TextBlock
            {
                Text = "not set",
                FontSize = AtlasTypography.CalloutSize
            };
        }
        else
        {
            CornerRadius = new CornerRadius(AtlasRadius.Xs);
            Padding = new Thickness(AtlasSpacing.S4, 1);
            _text = new TextBlock
            {
                Text = shortcut,
                FontFamily = new FontFamily(AtlasTypography.MonoFamily),
                FontSize = AtlasTypography.KeyBadgeSize,
                FontWeight = FontWeight.Bold
            };
        }
        Child = _text;
        AtlasControls.Bind(this, forceDark, ApplyTheme);
    }

    public void ApplyTheme(bool dark)
    {
        if (_empty)
        {
            _text.Foreground = AtlasDesignTokens.InkMuted.ForTheme(dark).ToBrush();
            return;
        }
        Background = new SolidColorBrush(AtlasDesignTokens.Ink.ForTheme(dark).ToAvaloniaColor(), 0.12);
        _text.Foreground = AtlasDesignTokens.Ink.ForTheme(dark).ToBrush();
    }
}

/// <summary>
/// AtlasKit 92×76 rounded-10 destination tile with glyph, label, and optional top-right KeyBadge.
/// </summary>
public sealed class DestinationTile : Button
{
    private readonly TextBlock _glyph;
    private readonly TextBlock _title;
    private readonly KeyBadge? _badge;

    public DestinationTile(string title, string glyph, string? key, Action onClick, bool? forceDark = null)
    {
        Width = AtlasLayout.DestinationTileWidth;
        Height = AtlasLayout.DestinationTileHeight;
        Padding = new Thickness(0);
        CornerRadius = new CornerRadius(AtlasRadius.Lg);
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
        _glyph = new TextBlock
        {
            Text = glyph,
            FontSize = 22,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        _title = new TextBlock
        {
            Text = title,
            FontSize = AtlasTypography.CalloutSize,
            HorizontalAlignment = HorizontalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        stack.Children.Add(_glyph);
        stack.Children.Add(_title);
        grid.Children.Add(stack);

        if (!string.IsNullOrWhiteSpace(key))
        {
            _badge = new KeyBadge(key, forceDark)
            {
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(AtlasSpacing.S4)
            };
            grid.Children.Add(_badge);
        }

        Content = grid;
        Click += (_, _) => onClick();
        AtlasControls.Bind(this, forceDark, ApplyTheme);
    }

    public void ApplyTheme(bool dark)
    {
        Background = AtlasDesignTokens.SurfaceMuted.ForTheme(dark).ToBrush();
        BorderBrush = AtlasDesignTokens.Border.ForTheme(dark).ToBrush();
        _glyph.Foreground = AtlasDesignTokens.Ink.ForTheme(dark).ToBrush();
        _title.Foreground = AtlasDesignTokens.Ink.ForTheme(dark).ToBrush();
        _badge?.ApplyTheme(dark);
    }
}

/// <summary>
/// AtlasKit 28px non-focusable update banner ("AtlasImage 1.1.0 is available." · Download · ×).
/// </summary>
public sealed class UpdateBanner : Border
{
    private readonly Button _closeBtn;
    private readonly TextBlock _message;
    private readonly Button _downloadBtn;

    public UpdateBanner(string appName, string version, Action onDownload, Action onDismiss, bool? forceDark = null)
    {
        Height = AtlasLayout.BarHeight;
        BorderThickness = new Thickness(0, 0, 0, 1);
        Padding = new Thickness(AtlasSpacing.S10, 0);

        var dock = new DockPanel();
        _closeBtn = new Button
        {
            Content = "✕",
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Focusable = false,
            Padding = new Thickness(4, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        ToolTip.SetTip(_closeBtn, AtlasCopy.DismissUntilNextLaunch);
        _closeBtn.Click += (_, _) => onDismiss();
        DockPanel.SetDock(_closeBtn, Dock.Right);
        dock.Children.Add(_closeBtn);

        var left = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = AtlasSpacing.S8,
            VerticalAlignment = VerticalAlignment.Center
        };
        _message = new TextBlock
        {
            Text = AtlasCopy.UpdateAvailable(appName, version),
            FontSize = AtlasTypography.CalloutSize,
            VerticalAlignment = VerticalAlignment.Center
        };
        left.Children.Add(_message);
        _downloadBtn = new Button
        {
            Content = "Download",
            Focusable = false,
            FontSize = AtlasTypography.MetaSize,
            Padding = new Thickness(8, 2)
        };
        _downloadBtn.Click += (_, _) => onDownload();
        left.Children.Add(_downloadBtn);

        dock.Children.Add(left);
        Child = dock;
        AtlasControls.Bind(this, forceDark, ApplyTheme);
    }

    public void ApplyTheme(bool dark)
    {
        Background = AtlasDesignTokens.Chrome.ForTheme(dark).ToBrush();
        BorderBrush = AtlasDesignTokens.Border.ForTheme(dark).ToBrush();
        _closeBtn.Foreground = AtlasDesignTokens.InkMuted.ForTheme(dark).ToBrush();
        _message.Foreground = AtlasDesignTokens.Ink.ForTheme(dark).ToBrush();
        _downloadBtn.Background = AtlasDesignTokens.Accent.ForTheme(dark).ToBrush();
        _downloadBtn.Foreground = AtlasDesignTokens.OnAccent.ForTheme(dark).ToBrush();
    }
}

/// <summary>
/// Collapsible sidebar/inspector section with uppercase 10px AtlasKit header.
/// </summary>
public sealed class CollapsibleSection : StackPanel
{
    private readonly Border _bodyHost;
    private readonly TextBlock _chevron;
    private readonly TextBlock _header;
    private bool _expanded;

    public CollapsibleSection(string title, Control body, bool defaultExpanded = true, Action<bool>? onToggle = null, bool? forceDark = null)
    {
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
            VerticalAlignment = VerticalAlignment.Center
        };
        headerRow.Children.Add(_chevron);
        _header = new TextBlock
        {
            Text = title.ToUpperInvariant(),
            FontSize = AtlasTypography.SectionLabelSize,
            FontWeight = FontWeight.Bold,
            VerticalAlignment = VerticalAlignment.Center
        };
        headerRow.Children.Add(_header);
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
        AtlasControls.Bind(this, forceDark, ApplyTheme);
    }

    public void ApplyTheme(bool dark)
    {
        _chevron.Foreground = AtlasDesignTokens.InkMuted.ForTheme(dark).ToBrush();
        _header.Foreground = AtlasDesignTokens.InkMuted.ForTheme(dark).ToBrush();
    }
}

/// <summary>
/// AtlasKit 7px status dot coloured by <see cref="AtlasStatus"/>.
/// </summary>
public sealed class StatusDot : Border
{
    private AtlasStatus _status;
    private bool _dark;

    public StatusDot(AtlasStatus status, bool? forceDark = null)
    {
        _status = status;
        Width = AtlasLayout.StatusDot;
        Height = AtlasLayout.StatusDot;
        CornerRadius = new CornerRadius(AtlasRadius.Pill);
        AtlasControls.Bind(this, forceDark, ApplyTheme);
    }

    public AtlasStatus Status
    {
        get => _status;
        set
        {
            _status = value;
            ApplyTheme(_dark);
        }
    }

    public void ApplyTheme(bool dark)
    {
        _dark = dark;
        Background = AtlasStatusPalette.ColorFor(_status, dark).ToBrush();
        Opacity = AtlasStatusPalette.OpacityFor(_status);
        AutomationProperties.SetName(this, AtlasStatusPalette.Label(_status));
    }
}

/// <summary>
/// Monospaced elapsed-time label ("1:05") tinted by <see cref="AtlasStatus"/>.
/// </summary>
public sealed class StatusTimeLabel : TextBlock
{
    private AtlasStatus _status;
    private TimeSpan _elapsed;
    private bool _dark;

    public StatusTimeLabel(AtlasStatus status, TimeSpan elapsed, bool? forceDark = null)
    {
        _status = status;
        _elapsed = elapsed;
        FontFamily = new FontFamily(AtlasTypography.MonoFamily);
        FontSize = AtlasTypography.MonoMetaSize;
        Text = ElapsedFormat.Format(elapsed);
        AtlasControls.Bind(this, forceDark, ApplyTheme);
    }

    public AtlasStatus Status
    {
        get => _status;
        set
        {
            _status = value;
            ApplyTheme(_dark);
        }
    }

    public TimeSpan Elapsed
    {
        get => _elapsed;
        set
        {
            _elapsed = value;
            Text = ElapsedFormat.Format(value);
        }
    }

    public void ApplyTheme(bool dark)
    {
        _dark = dark;
        Foreground = AtlasStatusPalette.ColorFor(_status, dark).ToBrush();
    }
}

/// <summary>
/// Toolbar pill showing a status dot and "2 blocked · 1 done"; hidden when both counts are zero.
/// </summary>
public sealed class StatusCapsule : Border
{
    private readonly StatusDot _dot;
    private readonly TextBlock _text;

    public StatusCapsule(int blocked, int done, bool? forceDark = null)
    {
        CornerRadius = new CornerRadius(AtlasRadius.Pill);
        BorderThickness = new Thickness(1);
        Padding = new Thickness(AtlasSpacing.S8, AtlasSpacing.S2);

        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = AtlasSpacing.S4 };
        _dot = new StatusDot(AtlasStatus.Done, forceDark) { VerticalAlignment = VerticalAlignment.Center };
        _text = new TextBlock
        {
            FontSize = AtlasTypography.MetaStrongSize,
            FontWeight = FontWeight.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        };
        row.Children.Add(_dot);
        row.Children.Add(_text);
        Child = row;

        Update(blocked, done);
        AtlasControls.Bind(this, forceDark, ApplyTheme);
    }

    public void Update(int blocked, int done)
    {
        _dot.Status = blocked > 0 ? AtlasStatus.Blocked : AtlasStatus.Done;
        _text.Text = AtlasCopy.StatusSummary(blocked, done);
        IsVisible = Math.Max(0, blocked) + Math.Max(0, done) > 0;
    }

    public void ApplyTheme(bool dark)
    {
        Background = AtlasDesignTokens.Control.ForTheme(dark).ToBrush();
        BorderBrush = AtlasDesignTokens.Border.ForTheme(dark).ToBrush();
        _text.Foreground = AtlasDesignTokens.Ink.ForTheme(dark).ToBrush();
        _dot.ApplyTheme(dark);
    }
}
