using AtlasImage.Annotations;
using AtlasImage.Core;
using SkiaSharp;
using Xunit;

namespace AtlasImage.Annotations.Tests;

/// <summary>
/// Parity with macOS AtlasImage editor operations: Polygon/Curve shapes, Skew, Invert Colors and the airbrush.
/// </summary>
public sealed class EditorOperationsParityTests
{
    private static readonly PointD[] ShapePoints =
    [
        new(20, 20), new(80, 15), new(110, 60), new(70, 95), new(25, 70)
    ];

    [Theory]
    [InlineData(ShapeKind.Polygon)]
    [InlineData(ShapeKind.Curve)]
    public void PolygonAndCurve_ExposePointHandles_AndPathContainsPoints(ShapeKind kind)
    {
        var item = new Annotation
        {
            Kind = AnnotationKind.Shape,
            Shape = kind,
            Points = ShapePoints,
            Style = new Style(Rgba.Red, null, 2)
        }.WithSyncedFrame();

        var handles = Geometry.GetHandles(item);
        Assert.Equal(ShapePoints.Length, handles.Count);
        for (int i = 0; i < ShapePoints.Length; i++)
        {
            Assert.Equal(HandleKind.Vertex, handles[i].Kind);
            Assert.Equal(i, handles[i].Index);
            Assert.Equal(ShapePoints[i], handles[i].Pos);
        }

        using var path = ShapePaths.BuildPath(item);
        var bounds = path.Bounds;
        Assert.False(bounds.IsEmpty);
        var tolerant = SKRect.Inflate(bounds, 0.5f, 0.5f);
        foreach (var p in ShapePoints)
            Assert.True(tolerant.Contains((float)p.X, (float)p.Y), $"{kind} path bounds {bounds} should contain {p}");
    }

    [Fact]
    public void Skew_GrowsCanvas_AndFillsCornersWithColour2()
    {
        var doc = new Document(ImageRef.Blank(100, 50, 1.0, Rgba.Black));
        var colour2 = new Rgba(0, 0, 1, 1);

        // tan(45°) = 1: width grows by the image height.
        var skewedH = DocumentOps.Skew(doc, 45, 0, colour2);
        Assert.Equal(150, skewedH.Image.PixelWidth);
        Assert.Equal(50, skewedH.Image.PixelHeight);
        Assert.Equal(colour2.ToSKColor(), skewedH.Image.Bitmap.GetPixel(149, 0));
        Assert.Equal(colour2.ToSKColor(), skewedH.Image.Bitmap.GetPixel(0, 49));
        Assert.Equal(SKColors.Black, skewedH.Image.Bitmap.GetPixel(75, 25));

        // Vertical skew grows the height by the image width.
        var skewedV = DocumentOps.Skew(doc, 0, 45, colour2);
        Assert.Equal(100, skewedV.Image.PixelWidth);
        Assert.Equal(150, skewedV.Image.PixelHeight);
        Assert.Equal(colour2.ToSKColor(), skewedV.Image.Bitmap.GetPixel(0, 149));
    }

    private static readonly SKColor Base = new(51, 102, 153, 255);
    private static readonly SKColor Inverted = new(204, 153, 102, 255);

    private static Document BaseDoc() =>
        new(ImageRef.Blank(20, 20, 1.0, Rgba.FromSKColor(Base)));

    [Fact]
    public void InvertColors_WithRectRegion_InvertsOnlyInside()
    {
        var result = DocumentOps.InvertColors(BaseDoc(), new PixelRegion.Rect(new RectD(5, 5, 10, 10)));
        var bmp = result.Image.Bitmap;

        Assert.Equal(Inverted, bmp.GetPixel(5, 5));
        Assert.Equal(Inverted, bmp.GetPixel(10, 10));
        Assert.Equal(Inverted, bmp.GetPixel(14, 14));
        Assert.Equal(Base, bmp.GetPixel(2, 2));
        Assert.Equal(Base, bmp.GetPixel(15, 15));
        Assert.Equal(Base, bmp.GetPixel(18, 8));
    }

    [Fact]
    public void InvertColors_WithFreeformTriangle_InvertsInsideOnly()
    {
        var triangle = new PixelRegion.Freeform([new PointD(0, 0), new PointD(20, 0), new PointD(0, 20)]);
        var result = DocumentOps.InvertColors(BaseDoc(), triangle);
        var bmp = result.Image.Bitmap;

        Assert.Equal(Inverted, bmp.GetPixel(3, 3));
        // (17, 17) lies inside the triangle's bounding box but outside the polygon.
        Assert.True(triangle.Bounds.Contains(new PointD(17, 17)));
        Assert.Equal(Base, bmp.GetPixel(17, 17));
    }

    [Fact]
    public void SprayDots_IsDeterministicPerSeed()
    {
        PointD[] pts = [new(10, 10), new(20, 15), new(30, 25)];

        var a = StrokeSmoothing.SprayDots(pts, 12, 8, 1234);
        var b = StrokeSmoothing.SprayDots(pts, 12, 8, 1234);
        var c = StrokeSmoothing.SprayDots(pts, 12, 8, 98765);

        Assert.Equal(pts.Length * 8, a.Count);
        Assert.Equal(a, b);
        Assert.NotEqual(a, c);
        Assert.All(a, d => Assert.Contains(pts, p => Math.Sqrt((d.X - p.X) * (d.X - p.X) + (d.Y - p.Y) * (d.Y - p.Y)) <= 6.0001));
    }
}
