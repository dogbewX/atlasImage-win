using AtlasImage.Core;
using SkiaSharp;

namespace AtlasImage.Annotations;

/// <summary>
/// Pure value-returning Document operations: items, z-order, layers, crop, resize, expand, rotate, flip, skew, invert.
/// </summary>
public static class DocumentOps
{
    public static Document Normalized(Document doc)
    {
        var layers = doc.Layers.Count > 0 ? doc.Layers.ToList() : [Layer.Create()];
        var layerOrder = layers.Select((l, idx) => (l.Id, idx)).ToDictionary(x => x.Id, x => x.idx);
        var defaultLayerId = layers[0].Id;

        var grouped = new List<Annotation>[layers.Count];
        for (int i = 0; i < layers.Count; i++) grouped[i] = [];

        foreach (var item in doc.Items)
        {
            var lid = item.LayerId is { } id && layerOrder.ContainsKey(id) ? id : defaultLayerId;
            grouped[layerOrder[lid]].Add(item with { LayerId = lid });
        }

        var flat = new List<Annotation>(doc.Items.Count);
        foreach (var g in grouped) flat.AddRange(g);

        var activeId = layerOrder.ContainsKey(doc.ActiveLayerId) ? doc.ActiveLayerId : layers[^1].Id;
        return doc with { Layers = layers, Items = flat, ActiveLayerId = activeId };
    }

    public static Document AddItem(Document doc, Annotation item)
    {
        var lid = item.LayerId ?? doc.ActiveLayerId;
        var list = doc.Items.ToList();
        list.Add((item with { LayerId = lid }).WithSyncedFrame());
        return Normalized(doc with { Items = list });
    }

    public static Document UpdateItem(Document doc, Annotation updated)
    {
        var list = doc.Items.ToList();
        var idx = list.FindIndex(i => i.Id == updated.Id);
        if (idx < 0) return doc;
        list[idx] = updated.WithSyncedFrame();
        return Normalized(doc with { Items = list });
    }

    public static Document RemoveItems(Document doc, IReadOnlySet<Guid> ids)
    {
        if (ids.Count == 0) return doc;
        return doc with { Items = doc.Items.Where(i => !ids.Contains(i.Id)).ToList() };
    }

    public static Annotation Offset(Annotation item, double dx, double dy)
    {
        return item with
        {
            Frame = new RectD(item.Frame.X + dx, item.Frame.Y + dy, item.Frame.Width, item.Frame.Height),
            Start = item.Start is { } s ? new PointD(s.X + dx, s.Y + dy) : null,
            End = item.End is { } e ? new PointD(e.X + dx, e.Y + dy) : null,
            Points = item.Points?.Select(p => new PointD(p.X + dx, p.Y + dy)).ToList()
        };
    }

    public static Document MoveItems(Document doc, IReadOnlySet<Guid> ids, double dx, double dy)
    {
        var list = doc.Items.Select(i => ids.Contains(i.Id) ? Offset(i, dx, dy) : i).ToList();
        return doc with { Items = list };
    }

    public static (Document Updated, List<Guid> NewIds) DuplicateItems(Document doc, IReadOnlySet<Guid> ids, double dx = 10, double dy = 10)
    {
        var list = doc.Items.ToList();
        var newIds = new List<Guid>();
        foreach (var item in doc.Items.Where(i => ids.Contains(i.Id)))
        {
            var copy = Offset(item with { Id = Guid.NewGuid() }, dx, dy);
            list.Add(copy);
            newIds.Add(copy.Id);
        }
        return (Normalized(doc with { Items = list }), newIds);
    }

    public static Document ReorderZ(Document doc, IReadOnlySet<Guid> ids, int mode)
    {
        // mode: +1 forward, -1 backward, +2 front, -2 back (within each item's layer)
        var list = doc.Items.ToList();
        if (ids.Count == 0) return doc;

        foreach (var layer in doc.Layers)
        {
            var indices = new List<int>();
            for (int i = 0; i < list.Count; i++)
                if (doc.LayerIdOf(list[i]) == layer.Id) indices.Add(i);
            if (indices.Count < 2) continue;

            var layerItems = indices.Select(i => list[i]).ToList();
            if (mode == 2)
            {
                var unselected = layerItems.Where(i => !ids.Contains(i.Id)).ToList();
                var selected = layerItems.Where(i => ids.Contains(i.Id)).ToList();
                layerItems = [.. unselected, .. selected];
            }
            else if (mode == -2)
            {
                var selected = layerItems.Where(i => ids.Contains(i.Id)).ToList();
                var unselected = layerItems.Where(i => !ids.Contains(i.Id)).ToList();
                layerItems = [.. selected, .. unselected];
            }
            else if (mode == 1)
            {
                for (int i = layerItems.Count - 2; i >= 0; i--)
                    if (ids.Contains(layerItems[i].Id) && !ids.Contains(layerItems[i + 1].Id))
                        (layerItems[i], layerItems[i + 1]) = (layerItems[i + 1], layerItems[i]);
            }
            else if (mode == -1)
            {
                for (int i = 1; i < layerItems.Count; i++)
                    if (ids.Contains(layerItems[i].Id) && !ids.Contains(layerItems[i - 1].Id))
                        (layerItems[i], layerItems[i - 1]) = (layerItems[i - 1], layerItems[i]);
            }

            for (int k = 0; k < indices.Count; k++)
                list[indices[k]] = layerItems[k];
        }

        return Normalized(doc with { Items = list });
    }

    // --- Layer operations ---

    public static Document AddLayer(Document doc, string? name = null)
    {
        var n = doc.Layers.Count + 1;
        var layerName = string.IsNullOrWhiteSpace(name) ? $"Layer {n}" : name.Trim();
        var layer = Layer.Create(layerName);
        var layers = doc.Layers.ToList();
        layers.Add(layer);
        return Normalized(doc with { Layers = layers, ActiveLayerId = layer.Id });
    }

    public static Document DeleteLayer(Document doc, Guid layerId)
    {
        if (doc.Layers.Count <= 1) return doc;
        var idx = doc.Layers.ToList().FindIndex(l => l.Id == layerId);
        if (idx < 0) return doc;
        var layers = doc.Layers.Where(l => l.Id != layerId).ToList();
        var items = doc.Items.Where(i => doc.LayerIdOf(i) != layerId).ToList();
        var active = doc.ActiveLayerId == layerId ? layers[Math.Clamp(idx - 1, 0, layers.Count - 1)].Id : doc.ActiveLayerId;
        return Normalized(doc with { Layers = layers, Items = items, ActiveLayerId = active });
    }

    public static Document RenameLayer(Document doc, Guid layerId, string newName)
    {
        if (string.IsNullOrWhiteSpace(newName)) return doc;
        var layers = doc.Layers.Select(l => l.Id == layerId ? l with { Name = newName.Trim() } : l).ToList();
        return doc with { Layers = layers };
    }

    public static Document SetLayerVisibility(Document doc, Guid layerId, bool visible) =>
        doc with { Layers = doc.Layers.Select(l => l.Id == layerId ? l with { IsVisible = visible } : l).ToList() };

    public static Document SetLayerLocked(Document doc, Guid layerId, bool locked) =>
        doc with { Layers = doc.Layers.Select(l => l.Id == layerId ? l with { IsLocked = locked } : l).ToList() };

    public static Document SetLayerOpacity(Document doc, Guid layerId, double opacity)
    {
        var clamped = Math.Clamp(opacity, 0.0, 1.0);
        return doc with { Layers = doc.Layers.Select(l => l.Id == layerId ? l with { Opacity = clamped } : l).ToList() };
    }

    public static Document ReorderLayer(Document doc, Guid layerId, int targetIndex)
    {
        var layers = doc.Layers.ToList();
        var cur = layers.FindIndex(l => l.Id == layerId);
        if (cur < 0) return doc;
        var item = layers[cur];
        layers.RemoveAt(cur);
        layers.Insert(Math.Clamp(targetIndex, 0, layers.Count), item);
        return Normalized(doc with { Layers = layers });
    }

    public static Document MoveItemsToLayer(Document doc, IReadOnlySet<Guid> ids, Guid targetLayerId)
    {
        if (!doc.Layers.Any(l => l.Id == targetLayerId)) return doc;
        var list = doc.Items.Select(i => ids.Contains(i.Id) ? i with { LayerId = targetLayerId } : i).ToList();
        return Normalized(doc with { Items = list, ActiveLayerId = targetLayerId });
    }

    public static Document MergeLayerDown(Document doc, Guid layerId)
    {
        var layers = doc.Layers.ToList();
        var idx = layers.FindIndex(l => l.Id == layerId);
        if (idx <= 0) return doc;
        var belowId = layers[idx - 1].Id;
        var items = doc.Items.Select(i => doc.LayerIdOf(i) == layerId ? i with { LayerId = belowId } : i).ToList();
        layers.RemoveAt(idx);
        return Normalized(doc with { Layers = layers, Items = items, ActiveLayerId = belowId });
    }

    public static Document FlattenLayer(Document doc, Guid layerId)
    {
        var layer = doc.GetLayer(layerId);
        if (layer is null) return doc;
        var items = doc.ItemsInLayer(layerId);
        if (items.Count == 0) return doc;

        var scale = doc.Image.Scale > 0 ? doc.Image.Scale : 1.0;
        var w = Math.Max(1, (int)Math.Round(doc.CanvasSize.Width * scale));
        var h = Math.Max(1, (int)Math.Round(doc.CanvasSize.Height * scale));
        using var bmp = new SKBitmap(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul));
        using (var c = new SKCanvas(bmp))
        {
            c.Clear(SKColors.Transparent);
            c.Scale((float)scale, (float)scale);
            var subDoc = new Document(ImageRef.Blank(w, h, scale, Rgba.Clear), items, doc.NextBullet, [layer], layer.Id, doc.CanvasSize);
            Renderer.DrawItemsOnly(subDoc, items, c, scale);
        }

        var flattened = new Annotation
        {
            Kind = AnnotationKind.Image,
            Frame = new RectD(0, 0, doc.CanvasSize.Width, doc.CanvasSize.Height),
            Style = new Style(Rgba.Black, null, 0),
            Mask = new ImageRef(bmp, scale),
            LayerId = layerId
        };
        var remaining = doc.Items.Where(i => doc.LayerIdOf(i) != layerId).ToList();
        remaining.Add(flattened);
        return Normalized(doc with { Items = remaining });
    }

    public static Document FlattenAll(Document doc)
    {
        var scale = doc.Image.Scale > 0 ? doc.Image.Scale : 1.0;
        using var rendered = Renderer.Render(doc, scale);
        if (rendered is null) return doc;
        var freshLayer = Layer.Create();
        return new Document(new ImageRef(rendered, scale), [], doc.NextBullet, [freshLayer], freshLayer.Id);
    }

    // --- Canvas operations ---

    public static Document Crop(Document doc, RectD rect)
    {
        var r = rect.Standardized().Intersect(new RectD(0, 0, doc.CanvasSize.Width, doc.CanvasSize.Height));
        if (r.IsEmpty) return doc;
        var scale = doc.Image.Scale > 0 ? doc.Image.Scale : 1.0;
        int sx = Math.Clamp((int)Math.Floor(r.Left * scale), 0, doc.Image.PixelWidth);
        int sy = Math.Clamp((int)Math.Floor(r.Top * scale), 0, doc.Image.PixelHeight);
        int sw = Math.Clamp((int)Math.Ceiling(r.Width * scale), 1, doc.Image.PixelWidth - sx);
        int sh = Math.Clamp((int)Math.Ceiling(r.Height * scale), 1, doc.Image.PixelHeight - sy);

        using var cropped = new SKBitmap(new SKImageInfo(sw, sh, SKColorType.Bgra8888, SKAlphaType.Premul));
        using (var c = new SKCanvas(cropped))
        {
            c.Clear(SKColors.Transparent);
            c.DrawBitmap(doc.Image.Bitmap, new SKRect(sx, sy, sx + sw, sy + sh), new SKRect(0, 0, sw, sh));
        }

        var dx = -(sx / scale);
        var dy = -(sy / scale);
        var shifted = doc.Items.Select(i => Offset(i, dx, dy)).ToList();
        var newRef = new ImageRef(cropped, scale);
        return Normalized(doc with { Image = newRef, CanvasSize = newRef.PointSize, Items = shifted });
    }

    public static Document ExpandCanvas(Document doc, int padPoints, Rgba? fill = null)
    {
        if (padPoints <= 0) return doc;
        var scale = doc.Image.Scale > 0 ? doc.Image.Scale : 1.0;
        int padPx = (int)Math.Round(padPoints * scale);
        int newW = doc.Image.PixelWidth + padPx * 2;
        int newH = doc.Image.PixelHeight + padPx * 2;

        using var expanded = new SKBitmap(new SKImageInfo(newW, newH, SKColorType.Bgra8888, SKAlphaType.Premul));
        using (var c = new SKCanvas(expanded))
        {
            c.Clear((fill ?? Rgba.White).ToSKColor());
            c.DrawBitmap(doc.Image.Bitmap, padPx, padPx);
        }

        var shifted = doc.Items.Select(i => Offset(i, padPoints, padPoints)).ToList();
        var newRef = new ImageRef(expanded, scale);
        return Normalized(doc with { Image = newRef, CanvasSize = newRef.PointSize, Items = shifted });
    }

    public static Document ResizeImage(Document doc, int newPixelWidth, int newPixelHeight)
    {
        if (newPixelWidth < 1 || newPixelHeight < 1) return doc;
        var fx = (double)newPixelWidth / Math.Max(1, doc.Image.PixelWidth);
        var fy = (double)newPixelHeight / Math.Max(1, doc.Image.PixelHeight);

        using var resized = doc.Image.Bitmap.Resize(new SKImageInfo(newPixelWidth, newPixelHeight, SKColorType.Bgra8888, SKAlphaType.Premul), SKFilterQuality.High);
        if (resized is null) return doc;

        var scaledItems = doc.Items.Select(i => ScaleAnnotation(i, fx, fy)).ToList();
        var newRef = new ImageRef(resized, doc.Image.Scale);
        return Normalized(doc with { Image = newRef, CanvasSize = newRef.PointSize, Items = scaledItems });
    }

    private static Annotation ScaleAnnotation(Annotation a, double fx, double fy)
    {
        var avg = (fx + fy) / 2.0;
        return (a with
        {
            Frame = new RectD(a.Frame.X * fx, a.Frame.Y * fy, a.Frame.Width * fx, a.Frame.Height * fy),
            Start = a.Start is { } s ? new PointD(s.X * fx, s.Y * fy) : null,
            End = a.End is { } e ? new PointD(e.X * fx, e.Y * fy) : null,
            Points = a.Points?.Select(p => new PointD(p.X * fx, p.Y * fy)).ToList(),
            Style = a.Style with { LineWidth = a.Style.LineWidth * avg },
            TextStyle = a.TextStyle is { } ts ? ts with { FontSize = Math.Max(6, ts.FontSize * avg) } : null
        }).WithSyncedFrame();
    }

    // --- Paint Transforms (Spec 17) ---

    public static Document Rotate90CW(Document doc) => TransformDocument(doc, TransformKind.Rotate90CW);
    public static Document Rotate90CCW(Document doc) => TransformDocument(doc, TransformKind.Rotate90CCW);
    public static Document Rotate180(Document doc) => TransformDocument(doc, TransformKind.Rotate180);
    public static Document FlipHorizontal(Document doc) => TransformDocument(doc, TransformKind.FlipH);
    public static Document FlipVertical(Document doc) => TransformDocument(doc, TransformKind.FlipV);

    private enum TransformKind { Rotate90CW, Rotate90CCW, Rotate180, FlipH, FlipV }

    private static Document TransformDocument(Document doc, TransformKind kind)
    {
        var w = doc.CanvasSize.Width;
        var h = doc.CanvasSize.Height;
        using var newBmp = TransformBitmap(doc.Image.Bitmap, kind);
        var newRef = new ImageRef(newBmp, doc.Image.Scale);

        PointD MapPt(PointD p) => kind switch
        {
            TransformKind.Rotate90CW => new PointD(h - p.Y, p.X),
            TransformKind.Rotate90CCW => new PointD(p.Y, w - p.X),
            TransformKind.Rotate180 => new PointD(w - p.X, h - p.Y),
            TransformKind.FlipH => new PointD(w - p.X, p.Y),
            TransformKind.FlipV => new PointD(p.X, h - p.Y),
            _ => p
        };

        RectD MapRect(RectD r, bool keepUpright)
        {
            var s = r.Standardized();
            if (keepUpright)
            {
                var c = MapPt(new PointD(s.X + s.Width / 2, s.Y + s.Height / 2));
                return new RectD(c.X - s.Width / 2, c.Y - s.Height / 2, s.Width, s.Height);
            }
            var p1 = MapPt(new PointD(s.Left, s.Top));
            var p2 = MapPt(new PointD(s.Right, s.Bottom));
            return RectD.Spanning(p1, p2);
        }

        var items = doc.Items.Select(item =>
        {
            // Text and bullets stay upright: move their center, keep size!
            var keepUpright = item.Kind is AnnotationKind.Text or AnnotationKind.Bullet;
            ImageRef? newMask = item.Mask;
            if (item.Mask is not null && item.Kind is AnnotationKind.Image or AnnotationKind.Fill)
            {
                using var tm = TransformBitmap(item.Mask.Bitmap, kind);
                newMask = new ImageRef(tm, item.Mask.Scale);
            }
            return (item with
            {
                Frame = MapRect(item.Frame, keepUpright),
                Start = item.Start is { } s ? MapPt(s) : null,
                End = item.End is { } e ? MapPt(e) : null,
                Points = item.Points?.Select(MapPt).ToList(),
                Mask = newMask
            }).WithSyncedFrame();
        }).ToList();

        return Normalized(doc with { Image = newRef, CanvasSize = newRef.PointSize, Items = items });
    }

    private static SKBitmap TransformBitmap(SKBitmap src, TransformKind kind)
    {
        bool swap = kind is TransformKind.Rotate90CW or TransformKind.Rotate90CCW;
        int w = swap ? src.Height : src.Width;
        int h = swap ? src.Width : src.Height;
        var dst = new SKBitmap(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul));
        using var c = new SKCanvas(dst);
        c.Clear(SKColors.Transparent);
        switch (kind)
        {
            case TransformKind.Rotate90CW:
                c.Translate(w, 0);
                c.RotateDegrees(90);
                break;
            case TransformKind.Rotate90CCW:
                c.Translate(0, h);
                c.RotateDegrees(-90);
                break;
            case TransformKind.Rotate180:
                c.Translate(w, h);
                c.RotateDegrees(180);
                break;
            case TransformKind.FlipH:
                c.Translate(w, 0);
                c.Scale(-1, 1);
                break;
            case TransformKind.FlipV:
                c.Translate(0, h);
                c.Scale(1, -1);
                break;
        }
        c.DrawBitmap(src, 0, 0);
        return dst;
    }

    public static Document Skew(Document doc, double horizontalDeg, double verticalDeg, Rgba fill)
    {
        var flat = FlattenAll(doc);
        var hAngle = Math.Clamp(horizontalDeg, -89, 89) * Math.PI / 180.0;
        var vAngle = Math.Clamp(verticalDeg, -89, 89) * Math.PI / 180.0;
        var kx = (float)Math.Tan(hAngle);
        var ky = (float)Math.Tan(vAngle);

        var src = flat.Image.Bitmap;
        var mat = SKMatrix.CreateSkew(kx, ky);
        var mapped = mat.MapRect(new SKRect(0, 0, src.Width, src.Height));
        int newW = Math.Clamp((int)Math.Ceiling(mapped.Width), 1, 16384);
        int newH = Math.Clamp((int)Math.Ceiling(mapped.Height), 1, 16384);

        using var dst = new SKBitmap(new SKImageInfo(newW, newH, SKColorType.Bgra8888, SKAlphaType.Premul));
        using (var c = new SKCanvas(dst))
        {
            c.Clear(fill.ToSKColor());
            c.Translate(-mapped.Left, -mapped.Top);
            c.Concat(ref mat);
            using var paint = new SKPaint { FilterQuality = SKFilterQuality.High, IsAntialias = true };
            c.DrawBitmap(src, 0, 0, paint);
        }

        var fresh = Layer.Create();
        return new Document(new ImageRef(dst, flat.Image.Scale), [], doc.NextBullet, [fresh], fresh.Id);
    }

    public static Document InvertColors(Document doc, PixelRegion? selection = null)
    {
        var flat = FlattenAll(doc);
        var src = flat.Image.Bitmap;
        using var dst = src.Copy();
        var scale = flat.Image.Scale > 0 ? flat.Image.Scale : 1.0;

        byte[]? allowed = null;
        if (selection is not null)
        {
            using var maskBmp = new SKBitmap(new SKImageInfo(dst.Width, dst.Height, SKColorType.Bgra8888, SKAlphaType.Premul));
            using (var c = new SKCanvas(maskBmp))
            {
                c.Clear(SKColors.Transparent);
                using var path = selection.ToSKPath(scale);
                using var p = new SKPaint { Color = SKColors.White, Style = SKPaintStyle.Fill };
                c.DrawPath(path, p);
            }
            allowed = new byte[dst.Width * dst.Height];
            for (int y = 0; y < dst.Height; y++)
            for (int x = 0; x < dst.Width; x++)
                allowed[y * dst.Width + x] = maskBmp.GetPixel(x, y).Alpha > 0 ? (byte)1 : (byte)0;
        }

        for (int y = 0; y < dst.Height; y++)
        for (int x = 0; x < dst.Width; x++)
        {
            if (allowed is not null && allowed[y * dst.Width + x] == 0) continue;
            var c = dst.GetPixel(x, y);
            dst.SetPixel(x, y, new SKColor((byte)(255 - c.Red), (byte)(255 - c.Green), (byte)(255 - c.Blue), c.Alpha));
        }

        var fresh = Layer.Create();
        return new Document(new ImageRef(dst, flat.Image.Scale), [], doc.NextBullet, [fresh], fresh.Id);
    }

    /// <summary>
    /// Applies rotate/flip/invert to selected image items only (Spec 17).
    /// </summary>
    public static Document TransformSelectedImageItems(Document doc, IReadOnlySet<Guid> ids, string op)
    {
        var items = doc.Items.Select(item =>
        {
            if (!ids.Contains(item.Id) || item.Kind != AnnotationKind.Image || item.Mask is null) return item;
            SKBitmap nextBmp;
            var frame = item.Frame;
            if (op == "invert")
            {
                nextBmp = item.Mask.Bitmap.Copy();
                for (int y = 0; y < nextBmp.Height; y++)
                for (int x = 0; x < nextBmp.Width; x++)
                {
                    var c = nextBmp.GetPixel(x, y);
                    nextBmp.SetPixel(x, y, new SKColor((byte)(255 - c.Red), (byte)(255 - c.Green), (byte)(255 - c.Blue), c.Alpha));
                }
            }
            else
            {
                var tk = op switch
                {
                    "cw" => TransformKind.Rotate90CW,
                    "ccw" => TransformKind.Rotate90CCW,
                    "180" => TransformKind.Rotate180,
                    "fliph" => TransformKind.FlipH,
                    "flipv" => TransformKind.FlipV,
                    _ => TransformKind.FlipH
                };
                nextBmp = TransformBitmap(item.Mask.Bitmap, tk);
                if (tk is TransformKind.Rotate90CW or TransformKind.Rotate90CCW)
                {
                    var cx = frame.X + frame.Width / 2;
                    var cy = frame.Y + frame.Height / 2;
                    frame = new RectD(cx - frame.Height / 2, cy - frame.Width / 2, frame.Height, frame.Width);
                }
            }
            using (nextBmp)
                return item with { Frame = frame, Mask = new ImageRef(nextBmp, item.Mask.Scale) };
        }).ToList();

        return doc with { Items = items };
    }
}
