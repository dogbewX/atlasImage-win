using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AtlasImage.Core;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum BulletStyle
{
    Numbers,
    UpperLetters,
    LowerLetters,
    Roman,
    Symbol
}

public static class BulletStyleExtensions
{
    public static string GetTitle(this BulletStyle style) => style switch
    {
        BulletStyle.Numbers => "Numbers (1, 2, 3)",
        BulletStyle.UpperLetters => "Letters (A, B, C)",
        BulletStyle.LowerLetters => "Letters (a, b, c)",
        BulletStyle.Roman => "Roman (I, II, III)",
        BulletStyle.Symbol => "Symbol",
        _ => style.ToString()
    };

    public static bool Counts(this BulletStyle style) => style != BulletStyle.Symbol;

    public static string LabelFor(this BulletStyle style, int n, string symbol)
    {
        n = Math.Max(n, 1);
        return style switch
        {
            BulletStyle.Numbers => n.ToString(),
            BulletStyle.UpperLetters => ToLetters(n),
            BulletStyle.LowerLetters => ToLetters(n).ToLowerInvariant(),
            BulletStyle.Roman => ToRoman(n),
            BulletStyle.Symbol => symbol,
            _ => n.ToString()
        };
    }

    public static string ToLetters(int n)
    {
        var sb = new StringBuilder();
        while (n > 0)
        {
            var r = (n - 1) % 26;
            sb.Insert(0, (char)('A' + r));
            n = (n - 1) / 26;
        }
        return sb.ToString();
    }

    public static string ToRoman(int n)
    {
        if (n is < 1 or > 3999) return n.ToString();
        (int Value, string Numeral)[] table =
        [
            (1000, "M"), (900, "CM"), (500, "D"), (400, "CD"),
            (100, "C"), (90, "XC"), (50, "L"), (40, "XL"),
            (10, "X"), (9, "IX"), (5, "V"), (4, "IV"), (1, "I")
        ];
        var sb = new StringBuilder();
        foreach (var (val, numeral) in table)
        {
            while (n >= val) { sb.Append(numeral); n -= val; }
        }
        return sb.ToString();
    }
}

public sealed class BulletOptions
{
    public static readonly string[] DefaultSymbols = ["✓", "✗", "!", "?", "★", "➜"];
    public static readonly string[] Catalog =
    [
        "✓", "✗", "!", "?", "★", "➜", "●", "■", "▲", "◆", "♥", "⚑",
        "⚠", "ℹ", "＋", "－", "←", "→", "↑", "↓", "☺", "☹", "✎", "⌘"
    ];

    [JsonPropertyName("style")]
    public BulletStyle Style { get; set; } = BulletStyle.Numbers;

    [JsonPropertyName("symbol")]
    public string Symbol { get; set; } = "✓";

    [JsonPropertyName("symbols")]
    public List<string> Symbols { get; set; } = [.. DefaultSymbols];

    [JsonIgnore]
    public string CurrentSymbol =>
        Symbols.Contains(Symbol) ? Symbol : (Symbols.FirstOrDefault() ?? DefaultSymbols[0]);

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public static BulletOptions Load(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new BulletOptions();
        try
        {
            var loaded = JsonSerializer.Deserialize<BulletOptions>(json, JsonOpts) ?? new BulletOptions();
            if (loaded.Symbols is null || loaded.Symbols.Count == 0)
                loaded.Symbols = [.. DefaultSymbols];
            if (string.IsNullOrEmpty(loaded.Symbol))
                loaded.Symbol = loaded.Symbols[0];
            return loaded;
        }
        catch
        {
            return new BulletOptions();
        }
    }

    public string ToJson() => JsonSerializer.Serialize(this, JsonOpts);
}
