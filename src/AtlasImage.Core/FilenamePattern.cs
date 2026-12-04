using System.Globalization;
using System.Text;

namespace AtlasImage.Core;

/// <summary>
/// Renders filenames from patterns like "AtlasImage {yyyy-MM-dd} at {HH.mm.ss}".
/// Supports {app}, {counter} (3-digit zero-padded), and .NET date format tokens.
/// </summary>
public static class FilenamePattern
{
    private readonly record struct Piece(bool IsToken, string Text);

    public static string Render(string pattern, DateTimeOffset date, string? appName, int counter, TimeZoneInfo? timeZone = null)
    {
        var tz = timeZone ?? TimeZoneInfo.Local;
        var local = TimeZoneInfo.ConvertTime(date, tz);
        var (pieces, _) = Parse(pattern);
        var sb = new StringBuilder();

        foreach (var piece in pieces)
        {
            if (!piece.IsToken)
            {
                sb.Append(piece.Text);
                continue;
            }

            if (piece.Text == "app")
            {
                sb.Append(appName ?? string.Empty);
            }
            else if (piece.Text == "counter")
            {
                var digits = Math.Abs(counter).ToString(CultureInfo.InvariantCulture);
                if (counter < 0) sb.Append('-');
                if (digits.Length < 3) sb.Append('0', 3 - digits.Length);
                sb.Append(digits);
            }
            else
            {
                try
                {
                    // Single-char date tokens need "%" prefix in .NET custom format strings.
                    var fmt = piece.Text.Length == 1 ? "%" + piece.Text : piece.Text;
                    sb.Append(local.ToString(fmt, CultureInfo.InvariantCulture));
                }
                catch
                {
                    sb.Append(piece.Text);
                }
            }
        }

        // Sanitize Windows-invalid filename characters
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new StringBuilder(sb.Length);
        foreach (var ch in sb.ToString())
        {
            if (ch is '/' or '\\' or ':' or '*' or '?' or '"' or '<' or '>' or '|' || char.IsControl(ch) || Array.IndexOf(invalid, ch) >= 0)
                cleaned.Append('-');
            else
                cleaned.Append(ch);
        }

        var trimmed = cleaned.ToString().Trim().TrimEnd('.');
        return string.IsNullOrEmpty(trimmed) ? Product.Name : trimmed;
    }

    public static bool IsValid(string pattern) => Parse(pattern).IsBalanced;

    private static (List<Piece> Pieces, bool IsBalanced) Parse(string pattern)
    {
        var pieces = new List<Piece>();
        var literal = new StringBuilder();
        var balanced = true;
        int i = 0;

        while (i < pattern.Length)
        {
            var c = pattern[i];
            if (c == '{')
            {
                var close = pattern.IndexOf('}', i + 1);
                if (close >= 0)
                {
                    var content = pattern.Substring(i + 1, close - i - 1);
                    if (content.Contains('{'))
                    {
                        balanced = false;
                        literal.Append(c);
                        i++;
                        continue;
                    }
                    if (literal.Length > 0) { pieces.Add(new Piece(false, literal.ToString())); literal.Clear(); }
                    pieces.Add(new Piece(true, content));
                    i = close + 1;
                    continue;
                }
                balanced = false;
                literal.Append(pattern[i..]);
                break;
            }
            if (c == '}') balanced = false;
            literal.Append(c);
            i++;
        }

        if (literal.Length > 0) pieces.Add(new Piece(false, literal.ToString()));
        return (pieces, balanced);
    }
}
