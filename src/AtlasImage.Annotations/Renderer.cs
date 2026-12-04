using AtlasImage.Core;
using SkiaSharp;

namespace AtlasImage.Annotations;

/// <summary>
/// Single unified SkiaSharp Renderer shared by the live Editor canvas and headless export.
/// Mirrors Mac AtlasImage's Core Graphics Renderer 1:1.
/// </summary>
public static class Renderer
{
    public static void Draw(Document doc, SKCanvas canvas, double scale)
    {
        var canvasRect = new SKRect(0, 0, (float)doc.CanvasSize.Width, (float)doc.CanvasSize.Height);
        using (var basePaint = new SKPaint { FilterQuality = SKFilterQuality.High })
            canvas.DrawBitmap(doc.Image.Bitmap, canvasRect, basePaint);

        bool multiOrSpecial = doc.Layers.Count > 1 || doc.Layers.Any(l => !l.IsVisible || l.Opacity < 1.0);
        if (!multiOrSpecial)
        {
            DrawItemsOnly(doc, doc.Items, canvas, scale);
            return;
        }

        foreach (var layer in doc.Layers)
        {
            if (!layer.IsVisible) continue;
            var items = doc.ItemsInLayer(layer.Id);
            if (items.Count == 0) continue;

            if (layer.Opacity < 1.0)
            {
                using var layerPaint = new SKPaint
                {
                    Color = new SKColor(255, 255, 255, (byte)Math.Clamp(Math.Round(layer.Opacity * 255), 0, 255))
                };
                canvas.SaveLayer(canvasRect, layerPaint);
                DrawItemsOnly(doc, items, canvas, scale);
                canvas.Restore();
            }
            else
            {
                DrawItemsOnly(doc, items, canvas, scale);
            }
        }
    }

    public static void DrawItemsOnly(Document doc, IReadOnlyList<Annotation> items, SKCanvas canvas, double scale)
    {
        foreach (var item in items)
        {
            canvas.Save();
            DrawItem(item, doc, canvas, scale);
            canvas.Restore();
        }
    }

    public static SKBitmap? Render(Document doc, double? scale = null)
    {
        var s = scale ?? (doc.Image.Scale > 0 ? doc.Image.Scale : 1.0);
        int w = Math.Max(1, (int)Math.Round(doc.CanvasSize.Width * s));
        int h = Math.Max(1, (int)Math.Round(doc.CanvasSize.Height * s));
        var bmp = new SKBitmap(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul));
        using var canvas = new SKCanvas(bmp);
        canvas.Clear(SKColors.Transparent);
        canvas.Scale((float)s, (float)s);
        Draw(doc, canvas, s);
        return bmp;
    }

    public static void DrawItem(Annotation item, Document doc, SKCanvas canvas, double scale)
    {
        var style = item.Style;
        var opacity = Math.Clamp(style.Opacity, 0.0, 1.0);
        var f = item.Frame.Standardized();
        var rect = new SKRect((float)f.Left, (float)f.Top, (float)f.Right, (float)f.Bottom);

        using var shadowFilter = style.Shadow
            ? SKImageFilter.CreateDropShadow(2f, 3f, 3f, 3f, new SKColor(0, 0, 0, (byte)Math.Round(115 * opacity)))
            : null;

        switch (item.Kind)
        {
            case AnnotationKind.Rect:
            case AnnotationKind.Ellipse:
            {
                if (style.Fill is { } fill)
                {
                    using var p = new SKPaint { Color = fill.ToSKColor(opacity), Style = SKPaintStyle.Fill, IsAntialias = true, ImageFilter = shadowFilter };
                    if (item.Kind == AnnotationKind.Rect) canvas.DrawRect(rect, p);
                    else canvas.DrawOval(rect, p);
                }
                if (style.LineWidth > 0)
                {
                    using var p = new SKPaint { Color = style.Stroke.ToSKColor(opacity), Style = SKPaintStyle.Stroke, StrokeWidth = (float)style.LineWidth, IsAntialias = true, ImageFilter = style.Fill is null ? shadowFilter : null };
                    if (item.Kind == AnnotationKind.Rect) canvas.DrawRect(rect, p);
                    else canvas.DrawOval(rect, p);
                }
                break;
            }

            case AnnotationKind.Line:
            case AnnotationKind.Arrow:
            {
                if (item.Start is not { } start || item.End is not { } end) return;
                if (shadowFilter is not null)
                {
                    using var layerPaint = new SKPaint { ImageFilter = shadowFilter };
                    canvas.SaveLayer(layerPaint);
                }

                var shaftEnd = end;
                ArrowHead? head = null;
                if (item.Kind == AnnotationKind.Arrow)
                {
                    var h = Geometry.ComputeArrowHead(start, end, style.LineWidth);
                    if (h.Length > 0) { shaftEnd = h.Base; head = h; }
                }

                using (var stroke = new SKPaint
                {
                    Color = style.Stroke.ToSKColor(opacity),
                    Style = SKPaintStyle.Stroke,
                    StrokeWidth = (float)style.LineWidth,
                    StrokeCap = SKStrokeCap.Round,
                    StrokeJoin = SKStrokeJoin.Round,
                    IsAntialias = true
                })
                {
                    canvas.DrawLine((float)start.X, (float)start.Y, (float)shaftEnd.X, (float)shaftEnd.Y, stroke);
                }

                if (head is { } ah)
                {
                    using var headPath = new SKPath();
                    headPath.MoveTo((float)ah.Tip.X, (float)ah.Tip.Y);
                    headPath.LineTo((float)ah.Left.X, (float)ah.Left.Y);
                    headPath.LineTo((float)ah.Right.X, (float)ah.Right.Y);
                    headPath.Close();
                    using var fill = new SKPaint { Color = style.Stroke.ToSKColor(opacity), Style = SKPaintStyle.Fill, IsAntialias = true };
                    canvas.DrawPath(headPath, fill);
                }

                if (shadowFilter is not null) canvas.Restore();
                break;
            }

            case AnnotationKind.Text:
            {
                var ts = item.TextStyle ?? TextStyle.Default;
                if (ts.Background is { } bg)
                {
                    using var bgPaint = new SKPaint { Color = bg.ToSKColor(opacity), Style = SKPaintStyle.Fill, IsAntialias = true };
                    canvas.DrawRoundRect(rect, 3, 3, bgPaint);
                }
                if (!string.IsNullOrEmpty(item.Text))
                {
                    var weight = ts.Bold ? SKFontStyleWeight.Bold : SKFontStyleWeight.Normal;
                    var slant = ts.Italic ? SKFontStyleSlant.Italic : SKFontStyleSlant.Upright;
                    using var tf = SKTypeface.FromFamilyName(ts.FontFamily, weight, SKFontStyleWidth.Normal, slant) ?? SKTypeface.Default;
                    using var paint = new SKPaint
                    {
                        Color = ts.EffectiveColor.ToSKColor(opacity),
                        TextSize = (float)ts.FontSize,
                        Typeface = tf,
                        IsAntialias = true,
                        ImageFilter = shadowFilter
                    };
                    var lines = item.Text.Replace("\r\n", "\n").Split('\n');
                    var lineHeight = paint.FontSpacing;
                    float y = rect.Top - paint.FontMetrics.Ascent + 2f;
                    foreach (var line in lines)
                    {
                        canvas.DrawText(line, rect.Left + 4f, y, paint);
                        y += lineHeight;
                    }
                }
                break;
            }

            case AnnotationKind.Bullet:
            {
                var d = (float)Math.Max(f.Height, 12);
                var circle = new SKRect((float)f.Left, (float)f.Top, (float)f.Left + d, (float)f.Top + d);
                using (var bg = new SKPaint { Color = style.Stroke.ToSKColor(opacity), Style = SKPaintStyle.Fill, IsAntialias = true, ImageFilter = shadowFilter })
                    canvas.DrawOval(circle, bg);

                var label = item.Text ?? item.Number?.ToString();
                if (!string.IsNullOrEmpty(label))
                {
                    using var tf = SKTypeface.FromFamilyName("Segoe UI", SKFontStyle.Bold) ?? SKTypeface.Default;
                    using var tp = new SKPaint
                    {
                        Color = Rgba.White.ToSKColor(opacity),
                        TextSize = 0.55f * d,
                        Typeface = tf,
                        IsAntialias = true,
                        TextAlign = SKTextAlign.Center
                    };
                    var metrics = tp.FontMetrics;
                    var textY = circle.MidY - (metrics.Ascent + metrics.Descent) / 2f;
                    canvas.DrawText(label, circle.MidX, textY, tp);
                }
                break;
            }

            case AnnotationKind.Highlight:
            {
                using var p = new SKPaint
                {
                    Color = style.Stroke.ToSKColor(0.4 * opacity),
                    Style = SKPaintStyle.Fill,
                    BlendMode = SKBlendMode.Multiply,
                    IsAntialias = true
                };
                canvas.DrawRect(rect, p);
                break;
            }

            case AnnotationKind.Blur:
            case AnnotationKind.Pixelate:
            {
                var canvasBounds = new RectD(0, 0, doc.CanvasSize.Width, doc.CanvasSize.Height);
                var region = f.Intersect(canvasBounds);
                if (region.IsEmpty) return;
                var imgScale = doc.Image.Scale > 0 ? doc.Image.Scale : 1.0;
                var pxRect = new RectD(region.Left * imgScale, region.Top * imgScale, region.Width * imgScale, region.Height * imgScale);
                using var patch = item.Kind == AnnotationKind.Blur
                    ? Filters.Blur(doc.Image.Bitmap, pxRect, item.Intensity)
                    : Filters.Pixelate(doc.Image.Bitmap, pxRect, item.Intensity);
                if (patch is null) return;

                var dstRect = new SKRect(
                    (float)(Math.Floor(pxRect.Left) / imgScale),
                    (float)(Math.Floor(pxRect.Top) / imgScale),
                    (float)((Math.Floor(pxRect.Left) + patch.Width) / imgScale),
                    (float)((Math.Floor(pxRect.Top) + patch.Height) / imgScale));

                canvas.Save();
                canvas.ClipRect(new SKRect((float)region.Left, (float)region.Top, (float)region.Right, (float)region.Bottom));
                using var paint = new SKPaint { FilterQuality = SKFilterQuality.High };
                canvas.DrawBitmap(patch, dstRect, paint);
                canvas.Restore();
                break;
            }

            case AnnotationKind.Stroke:
                DrawStroke(item, canvas, scale, opacity);
                break;

            case AnnotationKind.Shape:
                DrawShape(item, canvas, opacity, shadowFilter);
                break;

            case AnnotationKind.Fill:
                DrawFill(item, rect, canvas, opacity);
                break;

            case AnnotationKind.Image:
            {
                if (item.Mask is null) return;
                using var paint = new SKPaint
                {
                    FilterQuality = SKFilterQuality.High,
                    Color = new SKColor(255, 255, 255, (byte)Math.Clamp(Math.Round(opacity * 255), 0, 255))
                };
                canvas.DrawBitmap(item.Mask.Bitmap, rect, paint);
                break;
            }
        }
    }

    private static void DrawStroke(Annotation item, SKCanvas canvas, double scale, double opacity)
    {
        var pts = item.Points;
        if (pts is null || pts.Count == 0) return;
        var brush = item.Brush ?? BrushKind.Brush;
        var width = (float)Math.Max(item.Style.LineWidth, 0.5);
        var color = item.Style.Stroke;
        var pixel = (float)(1.0 / Math.Max(scale, 0.01));

        switch (brush)
        {
            case BrushKind.Pencil:
                DrawPolyline(pts, width, SKStrokeCap.Butt, SKStrokeJoin.Miter, antialias: false, color.ToSKColor(opacity), SKBlendMode.SrcOver, canvas);
                break;

            case BrushKind.Eraser:
                if (color.A <= 0.001)
                    DrawPolyline(pts, width, SKStrokeCap.Square, SKStrokeJoin.Miter, antialias: true, SKColors.Black, SKBlendMode.Clear, canvas);
                else
                    DrawPolyline(pts, width, SKStrokeCap.Square, SKStrokeJoin.Miter, antialias: true, color.ToSKColor(opacity), SKBlendMode.SrcOver, canvas);
                break;

            case BrushKind.Brush:
            {
                using var p = new SKPaint
                {
                    Color = color.ToSKColor(opacity),
                    Style = pts.Count == 1 ? SKPaintStyle.Fill : SKPaintStyle.Stroke,
                    StrokeWidth = width,
                    StrokeCap = SKStrokeCap.Round,
                    StrokeJoin = SKStrokeJoin.Round,
                    IsAntialias = true
                };
                if (pts.Count == 1)
                    canvas.DrawCircle((float)pts[0].X, (float)pts[0].Y, width / 2f, p);
                else
                {
                    using var path = StrokeSmoothing.CatmullRom(pts);
                    canvas.DrawPath(path, p);
                }
                break;
            }

            case BrushKind.Marker:
            {
                using var layerPaint = new SKPaint { Color = new SKColor(255, 255, 255, (byte)Math.Clamp(Math.Round(0.4 * opacity * 255), 0, 255)) };
                canvas.SaveLayer(layerPaint);
                using var p = new SKPaint
                {
                    Color = color.ToSKColor(1.0),
                    Style = pts.Count == 1 ? SKPaintStyle.Fill : SKPaintStyle.Stroke,
                    StrokeWidth = width,
                    StrokeCap = SKStrokeCap.Square,
                    StrokeJoin = SKStrokeJoin.Round,
                    IsAntialias = true
                };
                if (pts.Count == 1)
                    canvas.DrawRect(new SKRect((float)pts[0].X - width / 2, (float)pts[0].Y - width / 2, (float)pts[0].X + width / 2, (float)pts[0].Y + width / 2), p);
                else
                {
                    using var path = StrokeSmoothing.CatmullRom(pts);
                    canvas.DrawPath(path, p);
                }
                canvas.Restore();
                break;
            }

            case BrushKind.Calligraphy:
            {
                using var p = new SKPaint { Color = color.ToSKColor(opacity), Style = SKPaintStyle.Fill, IsAntialias = true };
                if (pts.Count == 1)
                {
                    var (dx, dy) = StrokeSmoothing.NibOffset(width);
                    var t = pixel / 2f;
                    using var nib = new SKPath();
                    nib.MoveTo((float)(pts[0].X + dx + t), (float)(pts[0].Y + dy - t));
                    nib.LineTo((float)(pts[0].X - dx + t), (float)(pts[0].Y - dy - t));
                    nib.LineTo((float)(pts[0].X - dx - t), (float)(pts[0].Y - dy + t));
                    nib.LineTo((float)(pts[0].X + dx - t), (float)(pts[0].Y + dy + t));
                    nib.Close();
                    canvas.DrawPath(nib, p);
                }
                else
                {
                    using var path = StrokeSmoothing.CalligraphyOutline(pts, width);
                    canvas.DrawPath(path, p);
                }
                break;
            }

            case BrushKind.Airbrush:
            {
                using var p = new SKPaint { Color = color.ToSKColor(opacity), Style = SKPaintStyle.Fill, IsAntialias = false };
                int density = (int)Math.Round(8 + 24 * Math.Clamp(item.Intensity, 0, 1));
                var dots = StrokeSmoothing.SprayDots(pts, width, density, item.Seed ?? 0);
                foreach (var d in dots)
                    canvas.DrawRect((float)d.X - pixel / 2f, (float)d.Y - pixel / 2f, pixel, pixel, p);
                break;
            }
        }
    }

    private static void DrawPolyline(IReadOnlyList<PointD> pts, float width, SKStrokeCap cap, SKStrokeJoin join,
        bool antialias, SKColor color, SKBlendMode blend, SKCanvas canvas)
    {
        using var p = new SKPaint
        {
            Color = color,
            BlendMode = blend,
            IsAntialias = antialias,
            StrokeWidth = width,
            StrokeCap = cap,
            StrokeJoin = join
        };
        if (pts.Count == 1)
        {
            p.Style = SKPaintStyle.Fill;
            canvas.DrawRect((float)pts[0].X - width / 2f, (float)pts[0].Y - width / 2f, width, width, p);
            return;
        }
        p.Style = SKPaintStyle.Stroke;
        using var path = new SKPath();
        path.MoveTo((float)pts[0].X, (float)pts[0].Y);
        for (int i = 1; i < pts.Count; i++) path.LineTo((float)pts[i].X, (float)pts[i].Y);
        canvas.DrawPath(path, p);
    }

    private static void DrawShape(Annotation item, SKCanvas canvas, double opacity, SKImageFilter? shadowFilter)
    {
        using var path = ShapePaths.BuildPath(item);
        var style = item.Style;
        if (item.Shape != ShapeKind.Curve && style.Fill is { } fill)
        {
            using var fp = new SKPaint { Color = fill.ToSKColor(opacity), Style = SKPaintStyle.Fill, IsAntialias = true, ImageFilter = shadowFilter };
            canvas.DrawPath(path, fp);
        }
        if (style.DrawsOutline && style.LineWidth > 0)
        {
            using var sp = new SKPaint
            {
                Color = style.Stroke.ToSKColor(opacity),
                Style = SKPaintStyle.Stroke,
                StrokeWidth = (float)style.LineWidth,
                StrokeCap = SKStrokeCap.Round,
                StrokeJoin = SKStrokeJoin.Round,
                IsAntialias = true,
                ImageFilter = style.Fill is null ? shadowFilter : null
            };
            canvas.DrawPath(path, sp);
        }
    }

    private static void DrawFill(Annotation item, SKRect rect, SKCanvas canvas, double opacity)
    {
        if (item.Mask is null) return;
        var color = item.Style.Stroke;
        if (color.A <= 0.001)
        {
            // Punch transparent hole through destination where mask has alpha
            using var p = new SKPaint { BlendMode = SKBlendMode.DstOut, FilterQuality = SKFilterQuality.None };
            canvas.DrawBitmap(item.Mask.Bitmap, rect, p);
        }
        else
        {
            using var filter = SKColorFilter.CreateBlendMode(color.ToSKColor(opacity), SKBlendMode.SrcIn);
            using var p = new SKPaint { ColorFilter = filter, FilterQuality = SKFilterQuality.Low };
            canvas.DrawBitmap(item.Mask.Bitmap, rect, p);
        }
    }
}
