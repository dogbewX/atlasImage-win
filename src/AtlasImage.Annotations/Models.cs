using AtlasImage.Core;
using SkiaSharp;

namespace AtlasImage.Annotations;

public readonly record struct Rgba(double R, double G, double B, double A = 1.0)
{
    public static Rgba Black => new(0, 0, 0, 1);
    public static Rgba White => new(1, 1, 1, 1);
    public static Rgba Red => new(0.957, 0.263, 0.212, 1); // #f44336
    public static Rgba Yellow => new(1, 0.922, 0.231, 1);   // #ffeb3b
    public static Rgba Clear => new(0, 0, 0, 0);

    public SKColor ToSKColor(double opacityMultiplier = 1.0) => new(
        (byte)Math.Clamp(Math.Round(R * 255), 0, 255),
        (byte)Math.Clamp(Math.Round(G * 255), 0, 255),
        (byte)Math.Clamp(Math.Round(B * 255), 0, 255),
        (byte)Math.Clamp(Math.Round(A * opacityMultiplier * 255), 0, 255));

    public static Rgba FromSKColor(SKColor c) => new(c.Red / 255.0, c.Green / 255.0, c.Blue / 255.0, c.Alpha / 255.0);

    public static Rgba FromHex(string hex)
    {
        var s = hex.TrimStart('#');
        if (s.Length == 6)
        {
            return new Rgba(
                Convert.ToByte(s[0..2], 16) / 255.0,
                Convert.ToByte(s[2..4], 16) / 255.0,
                Convert.ToByte(s[4..6], 16) / 255.0, 1.0);
        }
        if (s.Length == 8)
        {
            return new Rgba(
                Convert.ToByte(s[0..2], 16) / 255.0,
                Convert.ToByte(s[2..4], 16) / 255.0,
                Convert.ToByte(s[4..6], 16) / 255.0,
                Convert.ToByte(s[6..8], 16) / 255.0);
        }
        return Black;
    }

    public string ToHex()
    {
        var r = (byte)Math.Clamp(Math.Round(R * 255), 0, 255);
        var g = (byte)Math.Clamp(Math.Round(G * 255), 0, 255);
        var b = (byte)Math.Clamp(Math.Round(B * 255), 0, 255);
        return $"#{r:X2}{g:X2}{b:X2}";
    }
}

public sealed record Style(
    Rgba Stroke,
    Rgba? Fill = null,
    double LineWidth = 2.0,
    double Opacity = 1.0,
    bool Shadow = false,
    bool? Outline = null)
{
    public static Style Default => new(Rgba.Red, null, 2.0, 1.0, false, null);
    public bool DrawsOutline => Outline ?? true;
}

public sealed record TextStyle(
    string FontFamily,
    double FontSize,
    bool Bold = false,
    bool Italic = false,
    Rgba? Color = null,
    Rgba? Background = null)
{
    public Rgba EffectiveColor => Color ?? Rgba.Black;
    public static TextStyle Default => new("Segoe UI", 16, false, false, Rgba.Black, null);
}

public enum AnnotationKind
{
    Rect, Ellipse, Line, Arrow, Text, Bullet, Highlight, Blur, Pixelate,
    Stroke, Shape, Fill, Image
}

public enum BrushKind
{
    Pencil, Brush, Marker, Calligraphy, Airbrush, Eraser
}

public enum ShapeKind
{
    RoundedRect, Triangle, RightTriangle, Diamond, Pentagon, Hexagon, Star, Callout, Polygon, Curve
}

public sealed class ImageRef
{
    public byte[] PngData { get; }
    public double Scale { get; }
    public SKBitmap Bitmap { get; }

    public int PixelWidth => Bitmap.Width;
    public int PixelHeight => Bitmap.Height;
    public SizeD PointSize
    {
        get
        {
            var s = Scale > 0 ? Scale : 1.0;
            return new SizeD(PixelWidth / s, PixelHeight / s);
        }
    }

    public ImageRef(SKBitmap bitmap, double scale = 1.0)
    {
        Bitmap = bitmap.Copy();
        Scale = scale > 0 ? scale : 1.0;
        using var img = SKImage.FromBitmap(Bitmap);
        using var data = img.Encode(SKEncodedImageFormat.Png, 100);
        PngData = data.ToArray();
    }

    public ImageRef(byte[] pngData, double scale)
    {
        var decoded = SKBitmap.Decode(pngData) ?? throw new InvalidDataException("Invalid PNG data in ImageRef.");
        PngData = pngData;
        Scale = scale > 0 ? scale : 1.0;
        Bitmap = decoded;
    }

    public static ImageRef Blank(int width, int height, double scale, Rgba fill)
    {
        var bmp = new SKBitmap(new SKImageInfo(Math.Max(1, width), Math.Max(1, height), SKColorType.Bgra8888, SKAlphaType.Premul));
        using var canvas = new SKCanvas(bmp);
        canvas.Clear(fill.ToSKColor());
        return new ImageRef(bmp, scale);
    }
}

public sealed record Layer(
    Guid Id,
    string Name,
    bool IsVisible = true,
    bool IsLocked = false,
    double Opacity = 1.0)
{
    public const string DefaultName = "Layer 1";
    public static Layer Create(string name = DefaultName) => new(Guid.NewGuid(), name, true, false, 1.0);
}

public sealed record Annotation
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public AnnotationKind Kind { get; init; }
    public RectD Frame { get; init; }
    public PointD? Start { get; init; }
    public PointD? End { get; init; }
    public Style Style { get; init; } = Style.Default;
    public string? Text { get; init; }
    public TextStyle? TextStyle { get; init; }
    public int? Number { get; init; }
    public double Intensity { get; init; } = 0.5;
    public IReadOnlyList<PointD>? Points { get; init; }
    public BrushKind? Brush { get; init; }
    public ShapeKind? Shape { get; init; }
    public ImageRef? Mask { get; init; }
    public ulong? Seed { get; init; }
    public Guid? LayerId { get; init; }

    public bool IsLinear => Kind is AnnotationKind.Line or AnnotationKind.Arrow;

    public Annotation WithSyncedFrame()
    {
        if (IsLinear && Start is { } s && End is { } e)
            return this with { Frame = RectD.Spanning(s, e) };

        if (Kind == AnnotationKind.Shape && Shape is ShapeKind.Polygon or ShapeKind.Curve && Points is { Count: > 0 } pts)
        {
            double minX = pts[0].X, minY = pts[0].Y, maxX = pts[0].X, maxY = pts[0].Y;
            for (int i = 1; i < pts.Count; i++)
            {
                minX = Math.Min(minX, pts[i].X); minY = Math.Min(minY, pts[i].Y);
                maxX = Math.Max(maxX, pts[i].X); maxY = Math.Max(maxY, pts[i].Y);
            }
            return this with { Frame = new RectD(minX, minY, maxX - minX, maxY - minY) };
        }

        if (Kind == AnnotationKind.Stroke && Points is { Count: > 0 } spts)
        {
            double pad = Math.Max(Style.LineWidth / 2.0, 1.0);
            double minX = spts[0].X, minY = spts[0].Y, maxX = spts[0].X, maxY = spts[0].Y;
            for (int i = 1; i < spts.Count; i++)
            {
                minX = Math.Min(minX, spts[i].X); minY = Math.Min(minY, spts[i].Y);
                maxX = Math.Max(maxX, spts[i].X); maxY = Math.Max(maxY, spts[i].Y);
            }
            return this with { Frame = new RectD(minX - pad, minY - pad, (maxX - minX) + pad * 2, (maxY - minY) + pad * 2) };
        }

        return this;
    }
}

public sealed record Document
{
    public ImageRef Image { get; init; }
    public SizeD CanvasSize { get; init; }
    public IReadOnlyList<Annotation> Items { get; init; }
    public int NextBullet { get; init; }
    public IReadOnlyList<Layer> Layers { get; init; }
    public Guid ActiveLayerId { get; init; }

    public Document(ImageRef image, IReadOnlyList<Annotation>? items = null, int nextBullet = 1,
        IReadOnlyList<Layer>? layers = null, Guid? activeLayerId = null, SizeD? canvasSize = null)
    {
        var layerList = layers is { Count: > 0 } ? layers.ToList() : [Layer.Create()];
        Image = image;
        CanvasSize = canvasSize ?? image.PointSize;
        Items = items?.ToList() ?? [];
        NextBullet = Math.Max(1, nextBullet);
        Layers = layerList;
        ActiveLayerId = activeLayerId is { } aid && layerList.Any(l => l.Id == aid) ? aid : layerList[^1].Id;
    }

    public Guid LayerIdOf(Annotation item)
    {
        if (item.LayerId is { } lid && Layers.Any(l => l.Id == lid)) return lid;
        return Layers.Count > 0 ? Layers[0].Id : ActiveLayerId;
    }

    public Layer? GetLayer(Guid id) => Layers.FirstOrDefault(l => l.Id == id);
    public Layer? ActiveLayer => GetLayer(ActiveLayerId);
    public IReadOnlyList<Annotation> ItemsInLayer(Guid layerId) => Items.Where(i => LayerIdOf(i) == layerId).ToList();

    public bool IsEditable(Annotation item)
    {
        var layer = GetLayer(LayerIdOf(item));
        return layer is null || (layer.IsVisible && !layer.IsLocked);
    }
}
