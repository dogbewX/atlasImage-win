using AtlasImage.Annotations;
using AtlasImage.Core;
using SkiaSharp;
using Xunit;

namespace AtlasImage.Annotations.Tests;

/// <summary>
/// Spec 06 parity: editor operations shared with macOS AtlasImage 1.0.12 (polygon/curve, skew, invert, airbrush).
/// </summary>
public sealed class EditorOperationsParityTests
{
    private static Annotation ShapeWith(ShapeKind kind, IReadOnlyList<PointD> pts) => new Annotation
    {
        Kind = AnnotationKind.Shape,
        Shape = kind,
        Points = pts,
        Style = new Style(Rgba.Black, null, 2)
    }.WithSyncedFrame();

    // Polygon: N vertices (closed). Curve: cubic Bézier (start, control 1, control 2, end), as on macOS.
    public static TheoryData<ShapeKind, int> PolygonAndCurve => new()
    {
        { ShapeKind.Polygon, 5 },
        { ShapeKind.Polygon, 3 },
        { ShapeKind.Curve, 4 },
    };

    private static readonly PointD[] AllPts = [new(10, 10), new(80, 15), new(95, 60), new(50, 90), new(5, 55)];

    [Theory]
    [MemberData(nameof(PolygonAndCurve))]
    public void PolygonAndCurve_ExposeOneHandlePerPoint_AndPathBoundsContainPoints(ShapeKind kind, int n)
    {
        var pts = AllPts.Take(n).ToArray();
        var item = ShapeWith(kind, pts);

        var handles = Geometry.GetHandles(item);
        Assert.Equal(pts.Length, handles.Count);
        for (int i = 0; i < pts.Length; i++)
        {
            Assert.Equal(HandleKind.Vertex, handles[i].Kind);
            Assert.Equal(i, handles[i].Index);
            Assert.Equal(pts[i], handles[i].Pos);
        }

        using var path = ShapePaths.BuildPath(item);
        var b = path.Bounds;
        Assert.False(path.IsEmpty);
        Assert.True(b.Width > 0 && b.Height > 0);
        const float eps = 0.5f;
        foreach (var p in pts)
        {
            Assert.True(p.X >= b.Left - eps && p.X <= b.Right + eps && p.Y >= b.Top - eps && p.Y <= b.Bottom + eps,
                $"{kind} path bounds {b} do not contain {p}");
        }
    }

    [Fact]
    public void Skew_GrowsCanvasByTangentAndFillsCornersWithColour2()
    {
        const int w = 100, h = 50;
        var doc = new Document(ImageRef.Blank(w, h, 1.0, Rgba.White));
        var fill = new Rgba(0, 0, 1, 1);

        var skewed = DocumentOps.Skew(doc, 30, 20, fill);

        int expectedW = (int)Math.Ceiling(w + Math.Tan(30 * Math.PI / 180) * h);
        int expectedH = (int)Math.Ceiling(h + Math.Tan(20 * Math.PI / 180) * w);
        Assert.InRange(skewed.Image.PixelWidth, expectedW - 1, expectedW + 1);
        Assert.InRange(skewed.Image.PixelHeight, expectedH - 1, expectedH + 1);
        Assert.True(skewed.CanvasSize.Width > w);
        Assert.True(skewed.CanvasSize.Height > h);

        var bmp = skewed.Image.Bitmap;
        var blue = new SKColor(0, 0, 255, 255);
        // Bottom-left and top-right corners lie outside the skewed parallelogram.
        Assert.Equal(blue, bmp.GetPixel(0, bmp.Height - 1));
        Assert.Equal(blue, bmp.GetPixel(bmp.Width - 1, 0));
        // Centre stays the original image colour.
        Assert.Equal(SKColors.White, bmp.GetPixel(bmp.Width / 2, bmp.Height / 2));
    }

    [Fact]
    public void Skew_HorizontalOnly_GrowsWidthKeepsHeight()
    {
        var doc = new Document(ImageRef.Blank(100, 50, 1.0, Rgba.White));
        var skewed = DocumentOps.Skew(doc, 45, 0, Rgba.Black);
        Assert.InRange(skewed.Image.PixelWidth, 149, 151);
        Assert.Equal(50, skewed.Image.PixelHeight);
        Assert.Equal(SKColors.Black, skewed.Image.Bitmap.GetPixel(0, 49));
    }

    private static readonly Rgba Base = new(0.2, 0.4, 0.6, 1);
    private static readonly SKColor BaseColor = new(51, 102, 153, 255);
    private static readonly SKColor InvertedColor = new(204, 153, 102, 255);

    [Fact]
    public void InvertColors_RectRegion_InvertsOnlyInsideRectangle()
    {
        var doc = new Document(ImageRef.Blank(40, 40, 1.0, Base));

        var inverted = DocumentOps.InvertColors(doc, new PixelRegion.Rect(new RectD(10, 10, 10, 10)));
        var bmp = inverted.Image.Bitmap;

        Assert.Equal(InvertedColor, bmp.GetPixel(15, 15));
        Assert.Equal(InvertedColor, bmp.GetPixel(10, 10));
        Assert.Equal(BaseColor, bmp.GetPixel(5, 5));
        Assert.Equal(BaseColor, bmp.GetPixel(25, 25));
        Assert.Equal(BaseColor, bmp.GetPixel(15, 30));
    }

    [Fact]
    public void InvertColors_FreeformTriangle_InvertsInsideLeavesOutsideWithinBoundsUnchanged()
    {
        var doc = new Document(ImageRef.Blank(40, 40, 1.0, Base));
        var triangle = new PixelRegion.Freeform([new PointD(0, 0), new PointD(30, 0), new PointD(0, 30)]);

        var inverted = DocumentOps.InvertColors(doc, triangle);
        var bmp = inverted.Image.Bitmap;

        Assert.Equal(InvertedColor, bmp.GetPixel(5, 5));
        // (25,25) is within the triangle's bounding box but outside the polygon.
        Assert.True(triangle.Bounds.Contains(new PointD(25, 25)));
        Assert.Equal(BaseColor, bmp.GetPixel(25, 25));
        Assert.Equal(BaseColor, bmp.GetPixel(35, 35));
    }

    [Fact]
    public void InvertColors_NoRegion_InvertsWholeImage()
    {
        var doc = new Document(ImageRef.Blank(10, 10, 1.0, Base));
        var bmp = DocumentOps.InvertColors(doc).Image.Bitmap;
        Assert.Equal(InvertedColor, bmp.GetPixel(0, 0));
        Assert.Equal(InvertedColor, bmp.GetPixel(9, 9));
    }

    [Fact]
    public void Airbrush_SprayDots_DeterministicForSeedAndDifferentForOtherSeed()
    {
        PointD[] pts = [new(10, 10), new(20, 18), new(35, 30), new(50, 32)];

        var a = StrokeSmoothing.SprayDots(pts, 12, 8, 42UL);
        var b = StrokeSmoothing.SprayDots(pts, 12, 8, 42UL);
        var c = StrokeSmoothing.SprayDots(pts, 12, 8, 43UL);

        Assert.Equal(pts.Length * 8, a.Count);
        Assert.Equal(a, b);
        Assert.Equal(a.Count, c.Count);
        Assert.NotEqual(a, c);

        // Every dot stays within the nozzle radius of its source point.
        for (int i = 0; i < a.Count; i++)
        {
            var src = pts[i / 8];
            Assert.True(double.Hypot(a[i].X - src.X, a[i].Y - src.Y) <= 6.0 + 1e-9);
        }
    }

    [Fact]
    public void Airbrush_SeedOnAnnotation_RoundTripsThroughSidecar()
    {
        var doc = new Document(ImageRef.Blank(60, 60, 1.0, Rgba.White));
        doc = DocumentOps.AddItem(doc, new Annotation
        {
            Kind = AnnotationKind.Stroke,
            Brush = BrushKind.Airbrush,
            Points = [new PointD(5, 5), new PointD(30, 30)],
            Seed = 123456789UL,
            Style = new Style(Rgba.Black, null, 10)
        }.WithSyncedFrame());

        var decoded = DocumentCodec.Decode(DocumentCodec.Encode(doc));
        Assert.Equal(123456789UL, decoded.Items[0].Seed);
        Assert.Equal(BrushKind.Airbrush, decoded.Items[0].Brush);
    }
}
