using System.Text.Json;
using AtlasImage.Core;

namespace AtlasImage.Annotations;

public sealed class UnsupportedSchemaException(int version)
    : Exception($"Sidecar schema version {version} is newer than this version of AtlasImage supports.")
{
    public int SchemaVersion { get; } = version;
}

/// <summary>
/// Mac ↔ Windows compatible JSON codec for .screenshot.json sidecar files (schemaVersion 2 write, v1 & v2 read).
/// Uses Swift Codable tuple shapes ([x, y], [w, h], [[x, y], [w, h]]) so sidecars interchange losslessly.
/// </summary>
public static class DocumentCodec
{
    public const int SchemaVersion = 2;

    public static byte[] Encode(Document doc)
    {
        using var ms = new MemoryStream();
        using var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = false });

        w.WriteStartObject();
        w.WriteString("activeLayerID", doc.ActiveLayerId.ToString().ToUpperInvariant());
        w.WritePropertyName("canvasSize"); WriteSize(w, doc.CanvasSize);
        w.WritePropertyName("image"); WriteImageRef(w, doc.Image);

        w.WritePropertyName("items");
        w.WriteStartArray();
        foreach (var item in doc.Items) WriteAnnotation(w, item);
        w.WriteEndArray();

        w.WritePropertyName("layers");
        w.WriteStartArray();
        foreach (var layer in doc.Layers)
        {
            w.WriteStartObject();
            w.WriteString("id", layer.Id.ToString().ToUpperInvariant());
            w.WriteBoolean("isLocked", layer.IsLocked);
            w.WriteBoolean("isVisible", layer.IsVisible);
            w.WriteString("name", layer.Name);
            w.WriteNumber("opacity", layer.Opacity);
            w.WriteEndObject();
        }
        w.WriteEndArray();

        w.WriteNumber("nextBullet", doc.NextBullet);
        w.WriteNumber("schemaVersion", SchemaVersion);
        w.WriteEndObject();
        w.Flush();
        return ms.ToArray();
    }

    public static Document Decode(byte[] data)
    {
        using var jdoc = JsonDocument.Parse(data);
        var root = jdoc.RootElement;

        if (!root.TryGetProperty("schemaVersion", out var verEl) || !verEl.TryGetInt32(out var ver) || ver < 1 || ver > SchemaVersion)
            throw new UnsupportedSchemaException(verEl.ValueKind == JsonValueKind.Number && verEl.TryGetInt32(out var v) ? v : 0);

        var image = ReadImageRef(root.GetProperty("image"));
        var canvasSize = ReadSize(root.GetProperty("canvasSize"));
        var nextBullet = root.TryGetProperty("nextBullet", out var nb) ? nb.GetInt32() : 1;

        var layers = new List<Layer>();
        if (root.TryGetProperty("layers", out var layersEl) && layersEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var l in layersEl.EnumerateArray())
            {
                layers.Add(new Layer(
                    Guid.Parse(l.GetProperty("id").GetString()!),
                    l.GetProperty("name").GetString() ?? Layer.DefaultName,
                    l.TryGetProperty("isVisible", out var vis) ? vis.GetBoolean() : true,
                    l.TryGetProperty("isLocked", out var lck) && lck.GetBoolean(),
                    l.TryGetProperty("opacity", out var op) ? op.GetDouble() : 1.0));
            }
        }
        if (layers.Count == 0) layers.Add(Layer.Create());

        var activeLayerId = root.TryGetProperty("activeLayerID", out var alEl) && Guid.TryParse(alEl.GetString(), out var al)
            ? al
            : layers[^1].Id;

        var items = new List<Annotation>();
        if (root.TryGetProperty("items", out var itemsEl) && itemsEl.ValueKind == JsonValueKind.Array)
        {
            int idx = 0;
            foreach (var el in itemsEl.EnumerateArray())
            {
                try
                {
                    items.Add(ReadAnnotation(el));
                }
                catch (Exception ex)
                {
                    AppLogger.Warn("Annotations", $"Skipped annotation item {idx}: {ex.Message}");
                }
                idx++;
            }
        }

        return DocumentOps.Normalized(new Document(image, items, nextBullet, layers, activeLayerId, canvasSize));
    }

    private static void WriteAnnotation(Utf8JsonWriter w, Annotation a)
    {
        w.WriteStartObject();
        if (a.Brush is { } br) w.WriteString("brush", ToCamel(br.ToString()));
        if (a.End is { } end) { w.WritePropertyName("end"); WritePoint(w, end); }
        w.WritePropertyName("frame"); WriteRect(w, a.Frame);
        w.WriteString("id", a.Id.ToString().ToUpperInvariant());
        w.WriteNumber("intensity", a.Intensity);
        w.WriteString("kind", ToCamel(a.Kind.ToString()));
        if (a.LayerId is { } lid) w.WriteString("layerID", lid.ToString().ToUpperInvariant());
        if (a.Mask is { } mask) { w.WritePropertyName("mask"); WriteImageRef(w, mask); }
        if (a.Number is { } num) w.WriteNumber("number", num);
        if (a.Points is { Count: > 0 } pts)
        {
            w.WritePropertyName("points");
            w.WriteStartArray();
            foreach (var p in pts) WritePoint(w, p);
            w.WriteEndArray();
        }
        if (a.Seed is { } seed) w.WriteNumber("seed", seed);
        if (a.Shape is { } sh) w.WriteString("shape", ToCamel(sh.ToString()));
        if (a.Start is { } st) { w.WritePropertyName("start"); WritePoint(w, st); }
        w.WritePropertyName("style"); WriteStyle(w, a.Style);
        if (a.Text is not null) w.WriteString("text", a.Text);
        if (a.TextStyle is { } ts) { w.WritePropertyName("textStyle"); WriteTextStyle(w, ts); }
        w.WriteEndObject();
    }

    private static Annotation ReadAnnotation(JsonElement el)
    {
        var kindStr = el.GetProperty("kind").GetString() ?? throw new FormatException("Missing kind");
        if (!Enum.TryParse<AnnotationKind>(kindStr, true, out var kind))
            throw new FormatException($"Unknown annotation kind: {kindStr}");

        List<PointD>? pts = null;
        if (el.TryGetProperty("points", out var ptsEl) && ptsEl.ValueKind == JsonValueKind.Array)
        {
            pts = [];
            foreach (var p in ptsEl.EnumerateArray()) pts.Add(ReadPoint(p));
        }

        BrushKind? brush = el.TryGetProperty("brush", out var bEl) && Enum.TryParse<BrushKind>(bEl.GetString(), true, out var bk) ? bk : null;
        ShapeKind? shape = el.TryGetProperty("shape", out var sEl) && Enum.TryParse<ShapeKind>(sEl.GetString(), true, out var sk) ? sk : null;

        return new Annotation
        {
            Id = el.TryGetProperty("id", out var idEl) && Guid.TryParse(idEl.GetString(), out var id) ? id : Guid.NewGuid(),
            Kind = kind,
            Frame = ReadRect(el.GetProperty("frame")),
            Start = el.TryGetProperty("start", out var stEl) && stEl.ValueKind != JsonValueKind.Null ? ReadPoint(stEl) : null,
            End = el.TryGetProperty("end", out var enEl) && enEl.ValueKind != JsonValueKind.Null ? ReadPoint(enEl) : null,
            Style = ReadStyle(el.GetProperty("style")),
            Text = el.TryGetProperty("text", out var tEl) && tEl.ValueKind == JsonValueKind.String ? tEl.GetString() : null,
            TextStyle = el.TryGetProperty("textStyle", out var tsEl) && tsEl.ValueKind == JsonValueKind.Object ? ReadTextStyle(tsEl) : null,
            Number = el.TryGetProperty("number", out var nEl) && nEl.ValueKind == JsonValueKind.Number ? nEl.GetInt32() : null,
            Intensity = el.TryGetProperty("intensity", out var iEl) ? iEl.GetDouble() : 0.5,
            Points = pts,
            Brush = brush,
            Shape = shape,
            Mask = el.TryGetProperty("mask", out var mEl) && mEl.ValueKind == JsonValueKind.Object ? ReadImageRef(mEl) : null,
            Seed = el.TryGetProperty("seed", out var sdEl) && sdEl.ValueKind == JsonValueKind.Number ? sdEl.GetUInt64() : null,
            LayerId = el.TryGetProperty("layerID", out var lEl) && Guid.TryParse(lEl.GetString(), out var lid) ? lid : null
        }.WithSyncedFrame();
    }

    private static void WriteImageRef(Utf8JsonWriter w, ImageRef img)
    {
        w.WriteStartObject();
        w.WriteBase64String("png", img.PngData);
        w.WriteNumber("scale", img.Scale);
        w.WriteEndObject();
    }

    private static ImageRef ReadImageRef(JsonElement el) =>
        new(el.GetProperty("png").GetBytesFromBase64(), el.GetProperty("scale").GetDouble());

    private static void WriteStyle(Utf8JsonWriter w, Style s)
    {
        w.WriteStartObject();
        if (s.Fill is { } fill) { w.WritePropertyName("fill"); WriteRgba(w, fill); }
        w.WriteNumber("lineWidth", s.LineWidth);
        w.WriteNumber("opacity", s.Opacity);
        if (s.Outline is { } o) w.WriteBoolean("outline", o);
        w.WriteBoolean("shadow", s.Shadow);
        w.WritePropertyName("stroke"); WriteRgba(w, s.Stroke);
        w.WriteEndObject();
    }

    private static Style ReadStyle(JsonElement el) => new(
        ReadRgba(el.GetProperty("stroke")),
        el.TryGetProperty("fill", out var fEl) && fEl.ValueKind == JsonValueKind.Object ? ReadRgba(fEl) : null,
        el.GetProperty("lineWidth").GetDouble(),
        el.TryGetProperty("opacity", out var op) ? op.GetDouble() : 1.0,
        el.TryGetProperty("shadow", out var sh) && sh.GetBoolean(),
        el.TryGetProperty("outline", out var ol) && ol.ValueKind is JsonValueKind.True or JsonValueKind.False ? ol.GetBoolean() : null);

    private static void WriteTextStyle(Utf8JsonWriter w, TextStyle ts)
    {
        w.WriteStartObject();
        if (ts.Background is { } bg) { w.WritePropertyName("background"); WriteRgba(w, bg); }
        w.WriteBoolean("bold", ts.Bold);
        w.WritePropertyName("color"); WriteRgba(w, ts.EffectiveColor);
        w.WriteString("fontFamily", ts.FontFamily);
        w.WriteNumber("fontSize", ts.FontSize);
        w.WriteBoolean("italic", ts.Italic);
        w.WriteEndObject();
    }

    private static TextStyle ReadTextStyle(JsonElement el) => new(
        el.GetProperty("fontFamily").GetString() ?? "Segoe UI",
        el.GetProperty("fontSize").GetDouble(),
        el.TryGetProperty("bold", out var b) && b.GetBoolean(),
        el.TryGetProperty("italic", out var i) && i.GetBoolean(),
        ReadRgba(el.GetProperty("color")),
        el.TryGetProperty("background", out var bg) && bg.ValueKind == JsonValueKind.Object ? ReadRgba(bg) : null);

    private static void WriteRgba(Utf8JsonWriter w, Rgba c)
    {
        w.WriteStartObject();
        w.WriteNumber("a", c.A);
        w.WriteNumber("b", c.B);
        w.WriteNumber("g", c.G);
        w.WriteNumber("r", c.R);
        w.WriteEndObject();
    }

    private static Rgba ReadRgba(JsonElement el) => new(
        el.GetProperty("r").GetDouble(),
        el.GetProperty("g").GetDouble(),
        el.GetProperty("b").GetDouble(),
        el.GetProperty("a").GetDouble());

    private static void WritePoint(Utf8JsonWriter w, PointD p)
    {
        w.WriteStartArray(); w.WriteNumberValue(p.X); w.WriteNumberValue(p.Y); w.WriteEndArray();
    }

    private static PointD ReadPoint(JsonElement el) => new(el[0].GetDouble(), el[1].GetDouble());

    private static void WriteSize(Utf8JsonWriter w, SizeD s)
    {
        w.WriteStartArray(); w.WriteNumberValue(s.Width); w.WriteNumberValue(s.Height); w.WriteEndArray();
    }

    private static SizeD ReadSize(JsonElement el) => new(el[0].GetDouble(), el[1].GetDouble());

    private static void WriteRect(Utf8JsonWriter w, RectD r)
    {
        w.WriteStartArray();
        WritePoint(w, new PointD(r.X, r.Y));
        WriteSize(w, new SizeD(r.Width, r.Height));
        w.WriteEndArray();
    }

    private static RectD ReadRect(JsonElement el)
    {
        var origin = ReadPoint(el[0]);
        var size = ReadSize(el[1]);
        return new RectD(origin.X, origin.Y, size.Width, size.Height);
    }

    private static string ToCamel(string s) => string.IsNullOrEmpty(s) ? s : char.ToLowerInvariant(s[0]) + s[1..];
}
