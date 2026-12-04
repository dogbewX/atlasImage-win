using AtlasImage.Core;
using SkiaSharp;

namespace AtlasImage.Annotations;

public readonly record struct ArrowHead(PointD Tip, PointD Left, PointD Right, PointD Base, double Length);

public enum HandleKind
{
    None,
    TopLeft, Top, TopRight,
    Left, Right,
    BottomLeft, Bottom, BottomRight,
    Start, End,
    Vertex // indexed vertex handle for polygon/curve/callout tail
}

public static class Geometry
{
    public static ArrowHead ComputeArrowHead(PointD from, PointD to, double lineWidth)
    {
        var dx = to.X - from.X;
        var dy = to.Y - from.Y;
        var dist = double.Hypot(dx, dy);
        if (dist <= 0) return new ArrowHead(to, to, to, to, 0);

        var len = Math.Min(4 * lineWidth + 8, dist / 3.0);
        var ux = dx / dist;
        var uy = dy / dist;
        var basePt = new PointD(to.X - ux * len, to.Y - uy * len);
        var px = uy;
        var py = -ux;
        var half = len / 2.0;
        return new ArrowHead(
            to,
            new PointD(basePt.X + px * half, basePt.Y + py * half),
            new PointD(basePt.X - px * half, basePt.Y - py * half),
            basePt,
            len);
    }

    public static PointD ConstrainAngle45(PointD start, PointD current)
    {
        var dx = current.X - start.X;
        var dy = current.Y - start.Y;
        var dist = double.Hypot(dx, dy);
        if (dist <= 0) return current;
        var angle = Math.Atan2(dy, dx);
        var snapped = Math.Round(angle / (Math.PI / 4.0)) * (Math.PI / 4.0);
        return new PointD(start.X + dist * Math.Cos(snapped), start.Y + dist * Math.Sin(snapped));
    }

    public static RectD BoundsOf(Annotation item)
    {
        var f = item.Frame.Standardized();
        if (item.Kind == AnnotationKind.Shape && item.Shape == ShapeKind.Callout)
        {
            var tip = item.Points?.FirstOrDefault() ?? ShapePaths.DefaultCalloutTip(f);
            return f.Union(new RectD(tip.X, tip.Y, 1, 1));
        }
        return f;
    }

    public static bool HitTest(Annotation item, PointD point, double tolerance = 6.0)
    {
        var tol = Math.Max(tolerance, item.Style.LineWidth / 2.0 + 4.0);
        if (item.IsLinear && item.Start is { } s && item.End is { } e)
            return DistanceToSegment(point, s, e) <= tol;

        if (item.Kind == AnnotationKind.Stroke && item.Points is { Count: > 0 } pts)
        {
            if (pts.Count == 1)
                return double.Hypot(point.X - pts[0].X, point.Y - pts[0].Y) <= tol;
            for (int i = 0; i < pts.Count - 1; i++)
                if (DistanceToSegment(point, pts[i], pts[i + 1]) <= tol) return true;
            return false;
        }

        if (item.Kind == AnnotationKind.Shape)
        {
            using var path = ShapePaths.BuildPath(item);
            if (item.Shape == ShapeKind.Curve)
            {
                var r = BoundsOf(item);
                return new RectD(r.X - tol, r.Y - tol, r.Width + tol * 2, r.Height + tol * 2).Contains(point);
            }
            if (path.Contains((float)point.X, (float)point.Y)) return true;
        }

        var f = BoundsOf(item);
        return new RectD(f.X - tol, f.Y - tol, f.Width + tol * 2, f.Height + tol * 2).Contains(point);
    }

    public static Annotation? TopHit(Document doc, PointD point, double tolerance = 6.0)
    {
        for (int i = doc.Items.Count - 1; i >= 0; i--)
        {
            var item = doc.Items[i];
            if (!doc.IsEditable(item)) continue;
            if (HitTest(item, point, tolerance)) return item;
        }
        return null;
    }

    public static double DistanceToSegment(PointD p, PointD a, PointD b)
    {
        var dx = b.X - a.X;
        var dy = b.Y - a.Y;
        var lenSq = dx * dx + dy * dy;
        if (lenSq <= 1e-9) return double.Hypot(p.X - a.X, p.Y - a.Y);
        var t = Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / lenSq, 0.0, 1.0);
        return double.Hypot(p.X - (a.X + t * dx), p.Y - (a.Y + t * dy));
    }

    public static IReadOnlyList<(HandleKind Kind, int Index, PointD Pos)> GetHandles(Annotation item)
    {
        if (item.IsLinear && item.Start is { } s && item.End is { } e)
            return [(HandleKind.Start, 0, s), (HandleKind.End, 1, e)];

        if (item.Kind == AnnotationKind.Shape && item.Shape is ShapeKind.Polygon or ShapeKind.Curve && item.Points is { Count: > 0 } pts)
        {
            var list = new List<(HandleKind, int, PointD)>(pts.Count);
            for (int i = 0; i < pts.Count; i++) list.Add((HandleKind.Vertex, i, pts[i]));
            return list;
        }

        var f = item.Frame.Standardized();
        var mx = f.X + f.Width / 2;
        var my = f.Y + f.Height / 2;
        var handles = new List<(HandleKind, int, PointD)>
        {
            (HandleKind.TopLeft, -1, new PointD(f.Left, f.Top)),
            (HandleKind.Top, -1, new PointD(mx, f.Top)),
            (HandleKind.TopRight, -1, new PointD(f.Right, f.Top)),
            (HandleKind.Left, -1, new PointD(f.Left, my)),
            (HandleKind.Right, -1, new PointD(f.Right, my)),
            (HandleKind.BottomLeft, -1, new PointD(f.Left, f.Bottom)),
            (HandleKind.Bottom, -1, new PointD(mx, f.Bottom)),
            (HandleKind.BottomRight, -1, new PointD(f.Right, f.Bottom)),
        };

        if (item.Kind == AnnotationKind.Shape && item.Shape == ShapeKind.Callout)
        {
            var tip = item.Points?.FirstOrDefault() ?? ShapePaths.DefaultCalloutTip(f);
            handles.Add((HandleKind.Vertex, 0, tip));
        }
        return handles;
    }
}

public static class ShapePaths
{
    private const double StarInnerRatio = 0.382;
    private const double CornerRatio = 0.15;

    public static SKPath BuildPath(Annotation item)
    {
        var f = item.Frame.Standardized();
        if (item.Shape is null) return RectPath(f);

        return item.Shape.Value switch
        {
            ShapeKind.RoundedRect => RoundedRectPath(f),
            ShapeKind.Triangle => ClosedPath([new(f.X + f.Width / 2, f.Top), new(f.Right, f.Bottom), new(f.Left, f.Bottom)]),
            ShapeKind.RightTriangle => ClosedPath([new(f.Left, f.Top), new(f.Left, f.Bottom), new(f.Right, f.Bottom)]),
            ShapeKind.Diamond => ClosedPath([new(f.X + f.Width / 2, f.Top), new(f.Right, f.Y + f.Height / 2), new(f.X + f.Width / 2, f.Bottom), new(f.Left, f.Y + f.Height / 2)]),
            ShapeKind.Pentagon => ClosedPath(Fitted(RegularVertices(5), f)),
            ShapeKind.Hexagon => ClosedPath(Fitted(RegularVertices(6), f)),
            ShapeKind.Star => ClosedPath(Fitted(StarVertices(), f)),
            ShapeKind.Callout => CalloutPath(f, item.Points?.FirstOrDefault() ?? DefaultCalloutTip(f)),
            ShapeKind.Polygon => BuildPolygon(item.Points, f),
            ShapeKind.Curve => BuildCurve(item.Points, f),
            _ => RectPath(f)
        };
    }

    public static PointD DefaultCalloutTip(RectD frame)
    {
        var f = frame.Standardized();
        return new PointD(f.Left + 0.25 * f.Width, f.Bottom + 0.25 * f.Height);
    }

    private static SKPath RectPath(RectD f)
    {
        var p = new SKPath();
        p.AddRect(new SKRect((float)f.Left, (float)f.Top, (float)f.Right, (float)f.Bottom));
        return p;
    }

    private static SKPath RoundedRectPath(RectD f)
    {
        var r = (float)(Math.Min(f.Width, f.Height) * CornerRatio);
        var p = new SKPath();
        var rect = new SKRect((float)f.Left, (float)f.Top, (float)f.Right, (float)f.Bottom);
        if (r > 0) p.AddRoundRect(rect, r, r);
        else p.AddRect(rect);
        return p;
    }

    private static SKPath CalloutPath(RectD f, PointD tip)
    {
        using var body = RoundedRectPath(f);
        var cx = f.X + f.Width / 2;
        var cy = f.Y + f.Height / 2;
        var dx = tip.X - cx;
        var dy = tip.Y - cy;
        var len = double.Hypot(dx, dy);
        var halfBase = Math.Min(f.Width, f.Height) * 0.2;
        if (len <= 0 || halfBase <= 0) return new SKPath(body);

        var nx = -dy / len * halfBase;
        var ny = dx / len * halfBase;
        using var tail = ClosedPath([new(cx + nx, cy + ny), tip, new(cx - nx, cy - ny)]);
        var union = new SKPath();
        if (body.Op(tail, SKPathOp.Union, union)) return union;
        union.Dispose();
        var fallback = new SKPath(body);
        fallback.AddPath(tail);
        return fallback;
    }

    private static SKPath BuildPolygon(IReadOnlyList<PointD>? pts, RectD fallback)
    {
        if (pts is null || pts.Count < 3) return RectPath(fallback);
        var clean = new List<PointD>(pts.Count);
        foreach (var p in pts)
            if (clean.Count == 0 || clean[^1] != p) clean.Add(p);
        if (clean.Count > 1 && clean[0] == clean[^1]) clean.RemoveAt(clean.Count - 1);
        return clean.Count >= 3 ? ClosedPath(clean) : RectPath(fallback);
    }

    private static SKPath BuildCurve(IReadOnlyList<PointD>? pts, RectD fallback)
    {
        if (pts is null || pts.Count < 4) return RectPath(fallback);
        var p = new SKPath();
        p.MoveTo((float)pts[0].X, (float)pts[0].Y);
        p.CubicTo((float)pts[1].X, (float)pts[1].Y, (float)pts[2].X, (float)pts[2].Y, (float)pts[3].X, (float)pts[3].Y);
        return p;
    }

    private static SKPath ClosedPath(IReadOnlyList<PointD> verts)
    {
        var p = new SKPath();
        p.MoveTo((float)verts[0].X, (float)verts[0].Y);
        for (int i = 1; i < verts.Count; i++) p.LineTo((float)verts[i].X, (float)verts[i].Y);
        p.Close();
        return p;
    }

    private static List<PointD> RegularVertices(int count)
    {
        var list = new List<PointD>(count);
        for (int k = 0; k < count; k++)
        {
            var a = -Math.PI / 2 + 2 * Math.PI * k / count;
            list.Add(new PointD(Math.Cos(a), Math.Sin(a)));
        }
        return list;
    }

    private static List<PointD> StarVertices()
    {
        var list = new List<PointD>(10);
        for (int k = 0; k < 10; k++)
        {
            var a = -Math.PI / 2 + Math.PI * k / 5;
            var r = (k % 2 == 0) ? 1.0 : StarInnerRatio;
            list.Add(new PointD(r * Math.Cos(a), r * Math.Sin(a)));
        }
        return list;
    }

    private static List<PointD> Fitted(List<PointD> verts, RectD f)
    {
        double minX = verts.Min(v => v.X), maxX = verts.Max(v => v.X);
        double minY = verts.Min(v => v.Y), maxY = verts.Max(v => v.Y);
        double w = maxX - minX, h = maxY - minY;
        return verts.Select(v => new PointD(
            f.Left + (w > 0 ? (v.X - minX) / w : 0.5) * f.Width,
            f.Top + (h > 0 ? (v.Y - minY) / h : 0.5) * f.Height)).ToList();
    }
}

public static class StrokeSmoothing
{
    public static SKPath CatmullRom(IReadOnlyList<PointD> pts, int segments = 4)
    {
        var path = new SKPath();
        if (pts.Count == 0) return path;
        path.MoveTo((float)pts[0].X, (float)pts[0].Y);
        if (pts.Count == 1) return path;
        if (pts.Count == 2) { path.LineTo((float)pts[1].X, (float)pts[1].Y); return path; }

        for (int i = 0; i < pts.Count - 1; i++)
        {
            var p0 = pts[Math.Max(0, i - 1)];
            var p1 = pts[i];
            var p2 = pts[i + 1];
            var p3 = pts[Math.Min(pts.Count - 1, i + 2)];

            for (int s = 1; s <= segments; s++)
            {
                double t = (double)s / segments;
                double t2 = t * t;
                double t3 = t2 * t;
                double x = 0.5 * ((2 * p1.X) + (-p0.X + p2.X) * t + (2 * p0.X - 5 * p1.X + 4 * p2.X - p3.X) * t2 + (-p0.X + 3 * p1.X - 3 * p2.X + p3.X) * t3);
                double y = 0.5 * ((2 * p1.Y) + (-p0.Y + p2.Y) * t + (2 * p0.Y - 5 * p1.Y + 4 * p2.Y - p3.Y) * t2 + (-p0.Y + 3 * p1.Y - 3 * p2.Y + p3.Y) * t3);
                path.LineTo((float)x, (float)y);
            }
        }
        return path;
    }

    public static (double Dx, double Dy) NibOffset(double width)
    {
        var half = width / 2.0 * Math.Sqrt(0.5);
        return (half, -half); // 45° nib in y-down space
    }

    public static SKPath CalligraphyOutline(IReadOnlyList<PointD> pts, double width)
    {
        var (dx, dy) = NibOffset(width);
        var path = new SKPath();
        for (int i = 0; i < pts.Count - 1; i++)
        {
            var a = pts[i];
            var b = pts[i + 1];
            path.MoveTo((float)(a.X + dx), (float)(a.Y + dy));
            path.LineTo((float)(b.X + dx), (float)(b.Y + dy));
            path.LineTo((float)(b.X - dx), (float)(b.Y - dy));
            path.LineTo((float)(a.X - dx), (float)(a.Y - dy));
            path.Close();
        }
        return path;
    }

    /// <summary>
    /// Deterministic seeded airbrush spray dots (SplitMix64 PRNG so strokes redraw identically).
    /// </summary>
    public static List<PointD> SprayDots(IReadOnlyList<PointD> pts, double width, int density, ulong seed)
    {
        var dots = new List<PointD>(pts.Count * Math.Max(density, 1));
        ulong state = seed == 0 ? 0x9E3779B97F4A7C15UL : seed;
        double NextUnit()
        {
            state += 0x9E3779B97F4A7C15UL;
            ulong z = state;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            z ^= z >> 31;
            return (z >> 11) * (1.0 / (1UL << 53));
        }

        var radius = Math.Max(width / 2.0, 0.5);
        foreach (var p in pts)
        {
            for (int k = 0; k < density; k++)
            {
                var r = radius * Math.Sqrt(NextUnit());
                var angle = 2 * Math.PI * NextUnit();
                dots.Add(new PointD(p.X + r * Math.Cos(angle), p.Y + r * Math.Sin(angle)));
            }
        }
        return dots;
    }
}
