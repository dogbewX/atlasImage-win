using AtlasImage.Core;
using SkiaSharp;

namespace AtlasImage.Annotations;

public static class Filters
{
    public static double BlurRadius(double intensity) => 4.0 + 28.0 * Math.Clamp(intensity, 0.0, 1.0);
    public static double PixelScale(double intensity) => 4.0 + 44.0 * Math.Clamp(intensity, 0.0, 1.0);

    public static SKBitmap? Blur(SKBitmap source, RectD pixelRect, double intensity)
    {
        var clipped = ClipToBitmap(source, pixelRect);
        if (clipped is null) return null;
        var (x, y, w, h) = clipped.Value;
        var sigma = (float)(BlurRadius(intensity) / 2.0);
        int pad = (int)Math.Ceiling(sigma * 3);

        int sx = Math.Max(0, x - pad), sy = Math.Max(0, y - pad);
        int sr = Math.Min(source.Width, x + w + pad), sb = Math.Min(source.Height, y + h + pad);
        int sw = sr - sx, sh = sb - sy;

        using var padded = new SKBitmap(new SKImageInfo(sw, sh, SKColorType.Bgra8888, SKAlphaType.Premul));
        using (var c = new SKCanvas(padded))
        {
            c.DrawBitmap(source, new SKRect(sx, sy, sr, sb), new SKRect(0, 0, sw, sh));
        }

        using var blurred = new SKBitmap(new SKImageInfo(sw, sh, SKColorType.Bgra8888, SKAlphaType.Premul));
        using (var c = new SKCanvas(blurred))
        using (var paint = new SKPaint { ImageFilter = SKImageFilter.CreateBlur(sigma, sigma, SKShaderTileMode.Clamp) })
        {
            c.DrawBitmap(padded, 0, 0, paint);
        }

        var result = new SKBitmap(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul));
        using (var c = new SKCanvas(result))
        {
            c.DrawBitmap(blurred, new SKRect(x - sx, y - sy, x - sx + w, y - sy + h), new SKRect(0, 0, w, h));
        }
        return result;
    }

    public static SKBitmap? Pixelate(SKBitmap source, RectD pixelRect, double intensity)
    {
        var clipped = ClipToBitmap(source, pixelRect);
        if (clipped is null) return null;
        var (rx, ry, rw, rh) = clipped.Value;
        var cell = Math.Max(2, (int)Math.Round(PixelScale(intensity)));

        var result = new SKBitmap(new SKImageInfo(rw, rh, SKColorType.Bgra8888, SKAlphaType.Premul));
        for (int cy = 0; cy < rh; cy += cell)
        {
            int bh = Math.Min(cell, rh - cy);
            for (int cx = 0; cx < rw; cx += cell)
            {
                int bw = Math.Min(cell, rw - cx);
                long r = 0, g = 0, b = 0, a = 0;
                int count = 0;
                for (int yy = 0; yy < bh; yy++)
                for (int xx = 0; xx < bw; xx++)
                {
                    var px = source.GetPixel(rx + cx + xx, ry + cy + yy);
                    r += px.Red; g += px.Green; b += px.Blue; a += px.Alpha;
                    count++;
                }
                var avg = new SKColor((byte)(r / count), (byte)(g / count), (byte)(b / count), (byte)(a / count));
                for (int yy = 0; yy < bh; yy++)
                for (int xx = 0; xx < bw; xx++)
                    result.SetPixel(cx + xx, cy + yy, avg);
            }
        }
        return result;
    }

    private static (int X, int Y, int W, int H)? ClipToBitmap(SKBitmap bmp, RectD rect)
    {
        var r = rect.Standardized();
        int x0 = Math.Clamp((int)Math.Floor(r.Left), 0, bmp.Width);
        int y0 = Math.Clamp((int)Math.Floor(r.Top), 0, bmp.Height);
        int x1 = Math.Clamp((int)Math.Ceiling(r.Right), 0, bmp.Width);
        int y1 = Math.Clamp((int)Math.Ceiling(r.Bottom), 0, bmp.Height);
        if (x1 <= x0 || y1 <= y0) return null;
        return (x0, y0, x1 - x0, y1 - y0);
    }
}

public sealed record FloodFillResult(SKBitmap Mask, RectD PixelRect);

/// <summary>
/// Paint-style scanline flood fill with 0-100% tolerance, 1px antialiased fringe, global mode, and selection clipping.
/// </summary>
public static class FloodFill
{
    public static FloodFillResult? Fill(SKBitmap image, int seedX, int seedY, double tolerance, bool contiguous, SKPath? limitTo = null)
    {
        int w = image.Width, h = image.Height;
        if (w <= 0 || h <= 0 || seedX < 0 || seedY < 0 || seedX >= w || seedY >= h) return null;

        var t = double.IsFinite(tolerance) ? Math.Clamp(tolerance, 0, 1) : 0;
        int coreLimit = (int)Math.Floor(t * 255 + 1e-9);
        int fringeLimit = t > 0 ? (int)Math.Floor(2 * t * 255 + 1e-9) : coreLimit;

        byte[]? allowed = limitTo is not null ? RasterizeAllowed(limitTo, w, h) : null;
        if (allowed is not null && allowed[seedY * w + seedX] == 0) return null;

        var seed = image.GetPixel(seedX, seedY);
        var coverage = new byte[w * h];
        int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue;

        int Dist(int x, int y)
        {
            var c = image.GetPixel(x, y);
            return Math.Max(
                Math.Max(Math.Abs(c.Red - seed.Red), Math.Abs(c.Green - seed.Green)),
                Math.Max(Math.Abs(c.Blue - seed.Blue), Math.Abs(c.Alpha - seed.Alpha)));
        }

        bool IsAllowed(int idx) => allowed is null || allowed[idx] != 0;
        bool IsCore(int x, int y)
        {
            int idx = y * w + x;
            return coverage[idx] == 0 && IsAllowed(idx) && Dist(x, y) <= coreLimit;
        }

        void Mark(int x, int y)
        {
            coverage[y * w + x] = 255;
            if (x < minX) minX = x;
            if (x > maxX) maxX = x;
            if (y < minY) minY = y;
            if (y > maxY) maxY = y;
        }

        if (contiguous)
        {
            var stack = new Stack<(int X, int Y)>();
            stack.Push((seedX, seedY));
            while (stack.Count > 0)
            {
                var (sx, y) = stack.Pop();
                if (!IsCore(sx, y)) continue;
                int lx = sx, rx = sx;
                while (lx > 0 && IsCore(lx - 1, y)) lx--;
                while (rx < w - 1 && IsCore(rx + 1, y)) rx++;
                for (int x = lx; x <= rx; x++) Mark(x, y);

                foreach (int ny in new[] { y - 1, y + 1 })
                {
                    if (ny < 0 || ny >= h) continue;
                    int x = lx;
                    while (x <= rx)
                    {
                        if (IsCore(x, ny))
                        {
                            stack.Push((x, ny));
                            while (x <= rx && IsCore(x, ny)) x++;
                        }
                        else x++;
                    }
                }
            }
        }
        else
        {
            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                if (IsCore(x, y)) Mark(x, y);
        }

        if (minX > maxX) return null;

        // 1-pixel antialiased fringe
        if (t > 0)
        {
            int fx0 = Math.Max(minX - 1, 0), fx1 = Math.Min(maxX + 1, w - 1);
            int fy0 = Math.Max(minY - 1, 0), fy1 = Math.Min(maxY + 1, h - 1);
            for (int y = fy0; y <= fy1; y++)
            for (int x = fx0; x <= fx1; x++)
            {
                int idx = y * w + x;
                if (coverage[idx] != 0 || !IsAllowed(idx)) continue;
                bool nextToCore = (x > 0 && coverage[idx - 1] == 255) || (x < w - 1 && coverage[idx + 1] == 255)
                                  || (y > 0 && coverage[idx - w] == 255) || (y < h - 1 && coverage[idx + w] == 255);
                if (!nextToCore) continue;
                int m = Dist(x, y);
                if (m <= coreLimit || m > fringeLimit) continue;
                double d = m / 255.0;
                int alpha = Math.Clamp((int)Math.Round(255.0 * (2 * t - d) / t), 0, 254);
                if (alpha <= 0) continue;
                coverage[idx] = (byte)alpha;
                if (x < minX) minX = x;
                if (x > maxX) maxX = x;
                if (y < minY) minY = y;
                if (y > maxY) maxY = y;
            }
        }

        int rw = maxX - minX + 1, rh = maxY - minY + 1;
        var maskBmp = new SKBitmap(new SKImageInfo(rw, rh, SKColorType.Bgra8888, SKAlphaType.Premul));
        for (int y = 0; y < rh; y++)
        for (int x = 0; x < rw; x++)
        {
            var a = coverage[(minY + y) * w + (minX + x)];
            maskBmp.SetPixel(x, y, new SKColor(0, 0, 0, a));
        }

        return new FloodFillResult(maskBmp, new RectD(minX, minY, rw, rh));
    }

    private static byte[] RasterizeAllowed(SKPath path, int w, int h)
    {
        using var bmp = new SKBitmap(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul));
        using (var c = new SKCanvas(bmp))
        {
            c.Clear(SKColors.Transparent);
            using var p = new SKPaint { Color = SKColors.White, Style = SKPaintStyle.Fill, IsAntialias = false };
            c.DrawPath(path, p);
        }
        var allowed = new byte[w * h];
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
            allowed[y * w + x] = bmp.GetPixel(x, y).Alpha > 0 ? (byte)1 : (byte)0;
        return allowed;
    }
}

public abstract record PixelRegion
{
    public sealed record Rect(RectD Box) : PixelRegion;
    public sealed record Freeform(IReadOnlyList<PointD> Points) : PixelRegion;

    public RectD Bounds => this switch
    {
        Rect r => r.Box.Standardized(),
        Freeform f when f.Points.Count >= 3 => ComputeBounds(f.Points),
        _ => RectD.Zero
    };

    public SKPath ToSKPath(double scale = 1.0)
    {
        var path = new SKPath();
        switch (this)
        {
            case Rect r:
                var s = r.Box.Standardized();
                path.AddRect(new SKRect((float)(s.Left * scale), (float)(s.Top * scale), (float)(s.Right * scale), (float)(s.Bottom * scale)));
                break;
            case Freeform f when f.Points.Count >= 3:
                path.MoveTo((float)(f.Points[0].X * scale), (float)(f.Points[0].Y * scale));
                for (int i = 1; i < f.Points.Count; i++)
                    path.LineTo((float)(f.Points[i].X * scale), (float)(f.Points[i].Y * scale));
                path.Close();
                break;
        }
        return path;
    }

    private static RectD ComputeBounds(IReadOnlyList<PointD> pts)
    {
        double minX = pts[0].X, minY = pts[0].Y, maxX = pts[0].X, maxY = pts[0].Y;
        for (int i = 1; i < pts.Count; i++)
        {
            minX = Math.Min(minX, pts[i].X); minY = Math.Min(minY, pts[i].Y);
            maxX = Math.Max(maxX, pts[i].X); maxY = Math.Max(maxY, pts[i].Y);
        }
        return new RectD(minX, minY, maxX - minX, maxY - minY);
    }
}

public static class PixelLift
{
    public const double TransparentTolerance = 0.04;

    public static (Document Updated, Guid ImageId)? Lift(
        Document doc,
        PixelRegion region,
        bool keepHole,
        Rgba holeColor,
        Rgba? transparentColor)
    {
        var scale = doc.Image.Scale > 0 ? doc.Image.Scale : 1.0;
        using var composite = Renderer.Render(doc, scale);
        if (composite is null) return null;

        var px = PixelRect(region, scale, composite.Width, composite.Height);
        if (px is null) return null;
        var (rx, ry, rw, rh) = px.Value;

        using var lifted = CopyPixels(composite, scale, region);
        if (lifted is null) return null;

        if (transparentColor is { } key)
            KeyOut(lifted, key);

        var frame = new RectD(rx / scale, ry / scale, rw / scale, rh / scale);
        var outDoc = DocumentOps.Normalized(doc);

        if (keepHole)
        {
            var hole = CreateHoleItem(region, holeColor, scale, outDoc.ActiveLayerId);
            outDoc = DocumentOps.AddItem(outDoc, hole);
        }

        var liftedItem = new Annotation
        {
            Kind = AnnotationKind.Image,
            Frame = frame,
            Style = new Style(Rgba.Black, null, 0),
            Mask = new ImageRef(lifted, scale),
            LayerId = outDoc.ActiveLayerId
        };
        outDoc = DocumentOps.AddItem(outDoc, liftedItem);
        return (outDoc, liftedItem.Id);
    }

    public static SKBitmap? CopyPixels(SKBitmap composite, double scale, PixelRegion region)
    {
        scale = scale > 0 ? scale : 1.0;
        var px = PixelRect(region, scale, composite.Width, composite.Height);
        if (px is null) return null;
        var (rx, ry, rw, rh) = px.Value;

        var dst = new SKBitmap(new SKImageInfo(rw, rh, SKColorType.Bgra8888, SKAlphaType.Premul));
        using var c = new SKCanvas(dst);
        c.Clear(SKColors.Transparent);
        if (region is PixelRegion.Freeform)
        {
            using var path = region.ToSKPath(scale);
            path.Offset(-rx, -ry);
            c.ClipPath(path, antialias: true);
        }
        c.DrawBitmap(composite, new SKRect(rx, ry, rx + rw, ry + rh), new SKRect(0, 0, rw, rh));
        return dst;
    }

    public static Annotation CreateHoleItem(PixelRegion region, Rgba color, double scale, Guid? layerId)
    {
        scale = scale > 0 ? scale : 1.0;
        var b = region.Bounds;
        int rx = (int)Math.Floor(b.Left * scale);
        int ry = (int)Math.Floor(b.Top * scale);
        int rw = Math.Max(1, (int)Math.Ceiling(b.Right * scale) - rx);
        int rh = Math.Max(1, (int)Math.Ceiling(b.Bottom * scale) - ry);
        var frame = new RectD(rx / scale, ry / scale, rw / scale, rh / scale);

        ImageRef mask;
        if (region is PixelRegion.Freeform)
        {
            using var bmp = new SKBitmap(new SKImageInfo(rw, rh, SKColorType.Bgra8888, SKAlphaType.Premul));
            using (var c = new SKCanvas(bmp))
            {
                c.Clear(SKColors.Transparent);
                using var path = region.ToSKPath(scale);
                path.Offset(-rx, -ry);
                using var p = new SKPaint { Color = SKColors.Black, Style = SKPaintStyle.Fill, IsAntialias = true };
                c.DrawPath(path, p);
            }
            mask = new ImageRef(bmp, scale);
        }
        else
        {
            mask = ImageRef.Blank(rw, rh, scale, Rgba.Black);
        }

        return new Annotation
        {
            Kind = AnnotationKind.Fill,
            Frame = frame,
            Style = new Style(color, null, 0),
            Mask = mask,
            LayerId = layerId
        };
    }

    public static Document CropToRegion(Document doc, PixelRegion region, Rgba fill)
    {
        var scale = doc.Image.Scale > 0 ? doc.Image.Scale : 1.0;
        var px = PixelRect(region, scale, doc.Image.PixelWidth, doc.Image.PixelHeight);
        if (px is null) return doc;
        var (rx, ry, rw, rh) = px.Value;
        var rect = new RectD(rx / scale, ry / scale, rw / scale, rh / scale);
        var outDoc = DocumentOps.Crop(doc, rect);

        if (region is PixelRegion.Freeform ff)
        {
            var shifted = ff.Points.Select(p => new PointD(p.X - rect.Left, p.Y - rect.Top)).ToList();
            using var bmp = new SKBitmap(new SKImageInfo(rw, rh, SKColorType.Bgra8888, SKAlphaType.Premul));
            using (var c = new SKCanvas(bmp))
            {
                c.Clear(SKColors.Transparent);
                using var outer = new SKPath { FillType = SKPathFillType.EvenOdd };
                outer.AddRect(new SKRect(0, 0, rw, rh));
                using var inner = new PixelRegion.Freeform(shifted).ToSKPath(scale);
                outer.AddPath(inner);
                using var p = new SKPaint { Color = SKColors.Black, Style = SKPaintStyle.Fill, IsAntialias = true };
                c.DrawPath(outer, p);
            }
            var item = new Annotation
            {
                Kind = AnnotationKind.Fill,
                Frame = new RectD(0, 0, rect.Width, rect.Height),
                Style = new Style(fill, null, 0),
                Mask = new ImageRef(bmp, scale),
                LayerId = outDoc.Layers[0].Id
            };
            var list = outDoc.Items.ToList();
            list.Insert(0, item);
            outDoc = DocumentOps.Normalized(outDoc with { Items = list });
        }

        return outDoc;
    }

    private static (int X, int Y, int W, int H)? PixelRect(PixelRegion region, double scale, int maxW, int maxH)
    {
        var b = region.Bounds;
        if (b.IsEmpty) return null;
        int x0 = Math.Clamp((int)Math.Floor(b.Left * scale), 0, maxW);
        int y0 = Math.Clamp((int)Math.Floor(b.Top * scale), 0, maxH);
        int x1 = Math.Clamp((int)Math.Ceiling(b.Right * scale), 0, maxW);
        int y1 = Math.Clamp((int)Math.Ceiling(b.Bottom * scale), 0, maxH);
        if (x1 <= x0 || y1 <= y0) return null;
        return (x0, y0, x1 - x0, y1 - y0);
    }

    private static void KeyOut(SKBitmap bmp, Rgba target)
    {
        var tc = target.ToSKColor();
        int tol = (int)Math.Round(TransparentTolerance * 255);
        for (int y = 0; y < bmp.Height; y++)
        for (int x = 0; x < bmp.Width; x++)
        {
            var c = bmp.GetPixel(x, y);
            if (Math.Abs(c.Red - tc.Red) <= tol &&
                Math.Abs(c.Green - tc.Green) <= tol &&
                Math.Abs(c.Blue - tc.Blue) <= tol &&
                Math.Abs(c.Alpha - tc.Alpha) <= tol)
            {
                bmp.SetPixel(x, y, SKColors.Transparent);
            }
        }
    }
}
