using System.Globalization;
using AtlasImage.Annotations;

namespace AtlasImage.EditorUI;

/// <summary>HSV ↔ RGB conversion and hex parsing for the graphical colour picker.</summary>
public static class ColorPickerMath
{
    /// <summary>Converts to HSV with H in 0–360 and S/V in 0–1.</summary>
    public static (double H, double S, double V) ToHsv(Rgba c)
    {
        double r = Math.Clamp(c.R, 0, 1), g = Math.Clamp(c.G, 0, 1), b = Math.Clamp(c.B, 0, 1);
        double max = Math.Max(r, Math.Max(g, b));
        double min = Math.Min(r, Math.Min(g, b));
        double delta = max - min;

        double h = 0;
        if (delta > 0)
        {
            if (max == r) h = 60 * (((g - b) / delta) % 6);
            else if (max == g) h = 60 * (((b - r) / delta) + 2);
            else h = 60 * (((r - g) / delta) + 4);
        }
        if (h < 0) h += 360;

        double s = max <= 0 ? 0 : delta / max;
        return (h, s, max);
    }

    /// <summary>Builds a colour from HSV (H in 0–360, S/V/A in 0–1).</summary>
    public static Rgba FromHsv(double h, double s, double v, double a)
    {
        if (!double.IsFinite(h)) h = 0;
        h %= 360;
        if (h < 0) h += 360;
        s = double.IsFinite(s) ? Math.Clamp(s, 0, 1) : 0;
        v = double.IsFinite(v) ? Math.Clamp(v, 0, 1) : 0;
        a = double.IsFinite(a) ? Math.Clamp(a, 0, 1) : 1;

        double c = v * s;
        double hp = h / 60.0;
        double x = c * (1 - Math.Abs(hp % 2 - 1));
        double m = v - c;
        (double r, double g, double b) = (int)Math.Floor(hp) switch
        {
            0 => (c, x, 0.0),
            1 => (x, c, 0.0),
            2 => (0.0, c, x),
            3 => (0.0, x, c),
            4 => (x, 0.0, c),
            _ => (c, 0.0, x)
        };
        return new Rgba(r + m, g + m, b + m, a);
    }

    /// <summary>Parses <c>#RRGGBB</c>, <c>RRGGBB</c> or <c>#RRGGBBAA</c>; never throws.</summary>
    public static bool TryParseHex(string? text, out Rgba color)
    {
        color = Rgba.Black;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var s = text.Trim();
        bool hasHash = s.StartsWith('#');
        if (hasHash) s = s[1..];
        if (!(s.Length == 6 || (hasHash && s.Length == 8))) return false;

        var bytes = new byte[s.Length / 2];
        for (int i = 0; i < bytes.Length; i++)
        {
            if (!byte.TryParse(s.AsSpan(i * 2, 2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out bytes[i]))
                return false;
        }
        color = new Rgba(bytes[0] / 255.0, bytes[1] / 255.0, bytes[2] / 255.0, bytes.Length == 4 ? bytes[3] / 255.0 : 1.0);
        return true;
    }

    /// <summary>Formats as <c>#RRGGBB</c>, or <c>#RRGGBBAA</c> when not fully opaque.</summary>
    public static string ToHex(Rgba c)
    {
        var hex = c.ToHex();
        var a = (byte)Math.Clamp(Math.Round(c.A * 255), 0, 255);
        return a == 255 ? hex : $"{hex}{a:X2}";
    }
}
