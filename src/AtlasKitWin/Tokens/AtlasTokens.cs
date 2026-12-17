using System.Reflection;
using System.Text.Json;
using Avalonia.Media;

namespace AtlasKitWin.Tokens;

public readonly record struct AtlasRgb(byte R, byte G, byte B, byte A = 255)
{
    public Color ToAvaloniaColor() => Color.FromArgb(A, R, G, B);
    public SolidColorBrush ToBrush() => new(ToAvaloniaColor());
    public string ToHex() => A == 255 ? $"#{R:x2}{G:x2}{B:x2}" : $"#{A:x2}{R:x2}{G:x2}{B:x2}";

    public static AtlasRgb ParseHex(string hex)
    {
        var span = hex.AsSpan().Trim();
        if (span.StartsWith("#")) span = span[1..];
        if (span.Length == 6)
        {
            return new AtlasRgb(
                Convert.ToByte(span[0..2].ToString(), 16),
                Convert.ToByte(span[2..4].ToString(), 16),
                Convert.ToByte(span[4..6].ToString(), 16));
        }
        if (span.Length == 8)
        {
            return new AtlasRgb(
                Convert.ToByte(span[0..2].ToString(), 16),
                Convert.ToByte(span[2..4].ToString(), 16),
                Convert.ToByte(span[4..6].ToString(), 16),
                Convert.ToByte(span[6..8].ToString(), 16));
        }
        throw new FormatException($"Invalid hex color: {hex}");
    }

    public double RelativeLuminance()
    {
        static double Linear(byte channel)
        {
            var s = channel / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Linear(R) + 0.7152 * Linear(G) + 0.0722 * Linear(B);
    }

    public static double ContrastRatio(AtlasRgb a, AtlasRgb b)
    {
        var l1 = a.RelativeLuminance();
        var l2 = b.RelativeLuminance();
        var lighter = Math.Max(l1, l2);
        var darker = Math.Min(l1, l2);
        return (lighter + 0.05) / (darker + 0.05);
    }
}

public readonly record struct ThemedRgb(AtlasRgb Dark, AtlasRgb Light)
{
    public AtlasRgb ForTheme(bool isDark) => isDark ? Dark : Light;
}

public static class AtlasSpacing
{
    public const double S2 = 2;
    public const double S4 = 4;
    public const double S6 = 6;
    public const double S8 = 8;
    public const double S10 = 10;
    public const double S12 = 12;
    public const double S16 = 16;
    public const double S20 = 20;
    public const double S24 = 24;
    public const double S40 = 40;
    public const double S48 = 48;
}

public static class AtlasRadius
{
    public const double Xs = 3;
    public const double Sm = 4;
    public const double Md = 6;
    public const double Lg = 10;
    public const double Xl = 14;
    public const double Pill = 9999;
}

public static class AtlasLayout
{
    public const double ToolbarHeight = 44;
    public const double BarHeight = 28;
    public const double PaneHeaderHeight = 20;
    public const double SidebarWidth = 220;
    public const double EditorTextInsetX = 16;
    public const double EditorTextInsetY = 8;
    public const double InspectorWidth = 300;
    public const double SheetWidth = 460;
    public const double DocMaxWidth = 920;
    public const double StatusDot = 7;
    public const double UnreadDot = 6;
    public const double SwatchSize = 20;
    public const double FocusStroke = 1;
    public const double IndicatorStroke = 2;
    public const double DestinationTileWidth = 92;
    public const double DestinationTileHeight = 76;
}

public static class AtlasOpacity
{
    public const double RowSelected = 0.15;
    public const double RowActive = 0.25;
    public const double Glow = 0.35;
    public const double IconLines = 0.55;
    public const double Edge = 0.08;
    public const double Unknown = 0.60;
}

public static class AtlasTypography
{
    public const string SansFamily = "Segoe UI Variable Text, Segoe UI, sans-serif";
    public const string MonoFamily = "Cascadia Mono, Consolas, monospace";

    public const double Title2Size = 17;
    public const double HeadlineSize = 13;
    public const double BodySize = 13;
    public const double CalloutSize = 12;
    public const double SubheadlineStrongSize = 11;
    public const double MetaSize = 11;
    public const double MetaStrongSize = 11;
    public const double SectionLabelSize = 10;
    public const double CaptionSize = 10;
    public const double MonoCommandSize = 12;
    public const double MonoMetaSize = 11;
    public const double KeyBadgeSize = 10;
    public const double DocH1Size = 32;
    public const double DocH2Size = 24;
    public const double DocH3Size = 20;
    public const double DocBodySize = 16;
}

/// <summary>AtlasKit terminal palette: 16 ANSI colours plus surface, ink and selection for one theme.</summary>
public sealed record TerminalPalette(IReadOnlyList<AtlasRgb> Ansi, AtlasRgb Surface, AtlasRgb Ink, AtlasRgb Selection);

public enum AtlasStatus { Working, Blocked, Done, Idle, Unknown }

public static class AtlasStatusPalette
{
    public static AtlasRgb ColorFor(AtlasStatus status, bool isDark) => (status switch
    {
        AtlasStatus.Working => AtlasDesignTokens.StateWorking,
        AtlasStatus.Blocked => AtlasDesignTokens.StateBlocked,
        AtlasStatus.Done => AtlasDesignTokens.StateDone,
        _ => AtlasDesignTokens.StateIdle,
    }).ForTheme(isDark);

    public static double OpacityFor(AtlasStatus status) => status == AtlasStatus.Unknown ? AtlasOpacity.Unknown : 1.0;

    public static string Label(AtlasStatus status) => status switch
    {
        AtlasStatus.Working => "working",
        AtlasStatus.Blocked => "blocked",
        AtlasStatus.Done => "done",
        AtlasStatus.Idle => "idle",
        _ => "unknown",
    };
}

/// <summary>
/// Loads and exposes every token from the embedded AtlasKit design/tokens.json file.
/// </summary>
public static class AtlasDesignTokens
{
    private static readonly Lazy<IReadOnlyDictionary<string, ThemedRgb>> _colors = new(LoadColors);
    private static readonly Lazy<string> _rawJson = new(LoadRawJson);

    public static string RawJson => _rawJson.Value;

    public static ThemedRgb Surface => GetColor("surface");
    public static ThemedRgb SurfaceMuted => GetColor("surface-muted");
    public static ThemedRgb Chrome => GetColor("chrome");
    public static ThemedRgb Control => GetColor("control");
    public static ThemedRgb Border => GetColor("border");
    public static ThemedRgb Ink => GetColor("ink");
    public static ThemedRgb InkMuted => GetColor("ink-muted");
    public static ThemedRgb Accent => GetColor("accent");
    public static ThemedRgb OnAccent => GetColor("on-accent");
    public static ThemedRgb Selection => GetColor("selection");
    public static ThemedRgb StateWorking => GetColor("state-working");
    public static ThemedRgb StateBlocked => GetColor("state-blocked");
    public static ThemedRgb StateDone => GetColor("state-done");
    public static ThemedRgb StateIdle => GetColor("state-idle");
    public static ThemedRgb Danger => GetColor("danger");

    /// <summary>
    /// Exact 12 annotation swatches from AtlasKit tokens.json, in canonical order.
    /// </summary>
    public static IReadOnlyList<(string Name, AtlasRgb Color)> AnnotationSwatches { get; } =
    [
        ("Red", AtlasRgb.ParseHex("#f44336")),
        ("Orange", AtlasRgb.ParseHex("#ff9800")),
        ("Yellow", AtlasRgb.ParseHex("#ffeb3b")),
        ("Green", AtlasRgb.ParseHex("#4caf50")),
        ("Teal", AtlasRgb.ParseHex("#009688")),
        ("Blue", AtlasRgb.ParseHex("#2196f3")),
        ("Purple", AtlasRgb.ParseHex("#9c27b0")),
        ("Pink", AtlasRgb.ParseHex("#e91e63")),
        ("Black", AtlasRgb.ParseHex("#000000")),
        ("Dark Grey", AtlasRgb.ParseHex("#555555")),
        ("Light Grey", AtlasRgb.ParseHex("#bbbbbb")),
        ("White", AtlasRgb.ParseHex("#ffffff")),
    ];

    public static ThemedRgb GetColor(string tokenName)
    {
        if (_colors.Value.TryGetValue(tokenName, out var themed))
            return themed;
        throw new KeyNotFoundException($"AtlasKit color token '{tokenName}' not found in tokens.json.");
    }

    public static IReadOnlyDictionary<string, ThemedRgb> AllColors => _colors.Value;

    public static TerminalPalette TerminalDark => GetTerminalPalette(true);
    public static TerminalPalette TerminalLight => GetTerminalPalette(false);

    public static TerminalPalette GetTerminalPalette(bool isDark)
    {
        var ansi = new AtlasRgb[16];
        for (var i = 0; i < ansi.Length; i++)
            ansi[i] = GetColor($"ansi-{i}").ForTheme(isDark);
        return new TerminalPalette(ansi, Surface.ForTheme(isDark), Ink.ForTheme(isDark), Selection.ForTheme(isDark));
    }

    private static string LoadRawJson()
    {
        var asm = typeof(AtlasDesignTokens).Assembly;
        using var stream = asm.GetManifestResourceStream("AtlasKitWin.Resources.tokens.json")
            ?? throw new InvalidOperationException("Embedded AtlasKit tokens.json resource is missing.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private static IReadOnlyDictionary<string, ThemedRgb> LoadColors()
    {
        using var doc = JsonDocument.Parse(RawJson);
        var rawTokens = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
        foreach (var el in doc.RootElement.GetProperty("color").GetProperty("tokens").EnumerateArray())
        {
            var name = el.GetProperty("name").GetString()!;
            rawTokens[name] = el.GetProperty("value").Clone();
        }

        var resolved = new Dictionary<string, ThemedRgb>(StringComparer.OrdinalIgnoreCase);

        ThemedRgb Resolve(string name)
        {
            if (resolved.TryGetValue(name, out var cached)) return cached;
            var val = rawTokens[name];
            ThemedRgb result;
            if (val.ValueKind == JsonValueKind.String)
            {
                var str = val.GetString()!;
                if (str.StartsWith('{') && str.EndsWith('}'))
                {
                    result = Resolve(str[1..^1]);
                }
                else
                {
                    var rgb = AtlasRgb.ParseHex(str);
                    result = new ThemedRgb(rgb, rgb);
                }
            }
            else
            {
                var dark = AtlasRgb.ParseHex(val.GetProperty("dark").GetString()!);
                var light = AtlasRgb.ParseHex(val.GetProperty("light").GetString()!);
                result = new ThemedRgb(dark, light);
            }
            resolved[name] = result;
            return result;
        }

        foreach (var key in rawTokens.Keys)
            Resolve(key);

        return resolved;
    }
}
