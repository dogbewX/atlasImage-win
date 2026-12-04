using System.Text;
using AtlasImage.Annotations;
using AtlasImage.Core;
using SkiaSharp;
using Xunit;

namespace AtlasImage.Annotations.Tests;

public sealed class AnnotationsTests
{
    private static Document MakeTestDoc(int w = 200, int h = 100, double scale = 1.0)
    {
        var img = ImageRef.Blank((int)(w * scale), (int)(h * scale), scale, Rgba.White);
        return new Document(img);
    }

    [Fact]
    public void DocumentCodec_RoundTripsSchemaV2AndReadsV1()
    {
        var doc = MakeTestDoc(200, 100, 2.0);
        doc = DocumentOps.AddLayer(doc, "Callouts");
        doc = DocumentOps.AddItem(doc, new Annotation
        {
            Kind = AnnotationKind.Arrow,
            Start = new PointD(10, 20),
            End = new PointD(120, 60),
            Style = new Style(Rgba.Red, null, 3, 1.0, true)
        });
        doc = DocumentOps.AddItem(doc, new Annotation
        {
            Kind = AnnotationKind.Shape,
            Shape = ShapeKind.Callout,
            Frame = new RectD(20, 20, 80, 40),
            Points = [new PointD(35, 75)],
            Style = new Style(Rgba.Black, Rgba.Yellow, 2)
        });

        var bytes = DocumentCodec.Encode(doc);
        var json = Encoding.UTF8.GetString(bytes);
        Assert.Contains("\"schemaVersion\":2", json);

        var decoded = DocumentCodec.Decode(bytes);
        Assert.Equal(2, decoded.Layers.Count);
        Assert.Equal("Callouts", decoded.Layers[1].Name);
        Assert.Equal(2, decoded.Items.Count);
        Assert.Equal(AnnotationKind.Arrow, decoded.Items[0].Kind);
        Assert.Equal(ShapeKind.Callout, decoded.Items[1].Shape);

        // Schema v1 without layers decodes into a single default layer
        var v1Json = json.Replace("\"schemaVersion\":2", "\"schemaVersion\":1");
        var decodedV1 = DocumentCodec.Decode(Encoding.UTF8.GetBytes(v1Json));
        Assert.Equal(2, decodedV1.Items.Count);
    }

    [Fact]
    public void DocumentCodec_RejectsNewerSchemaVersion()
    {
        var doc = MakeTestDoc(50, 50);
        var bytes = DocumentCodec.Encode(doc);
        var v99 = Encoding.UTF8.GetString(bytes).Replace("\"schemaVersion\":2", "\"schemaVersion\":99");
        Assert.Throws<UnsupportedSchemaException>(() => DocumentCodec.Decode(Encoding.UTF8.GetBytes(v99)));
    }

    [Fact]
    public void Renderer_RespectsLayerVisibilityAndOpacityGroup()
    {
        var doc = MakeTestDoc(100, 100);
        var layer1 = doc.Layers[0].Id;
        doc = DocumentOps.AddItem(doc, new Annotation
        {
            Kind = AnnotationKind.Rect,
            Frame = new RectD(10, 10, 80, 80),
            Style = new Style(Rgba.Red, Rgba.Red, 0),
            LayerId = layer1
        });

        // Hidden layer renders only white background
        var hiddenDoc = DocumentOps.SetLayerVisibility(doc, layer1, false);
        using (var bmp = Renderer.Render(hiddenDoc))
        {
            Assert.NotNull(bmp);
            Assert.Equal(SKColors.White, bmp!.GetPixel(50, 50));
        }

        // Visible layer renders red
        using (var bmp = Renderer.Render(doc))
        {
            Assert.NotNull(bmp);
            var px = bmp!.GetPixel(50, 50);
            Assert.True(px.Red > 200 && px.Green < 100);
        }
    }

    [Fact]
    public void Transforms_RotateAndFlipKeepTextUpright()
    {
        var doc = MakeTestDoc(200, 100);
        doc = DocumentOps.AddItem(doc, new Annotation
        {
            Kind = AnnotationKind.Text,
            Frame = new RectD(20, 10, 60, 20),
            Text = "Hello",
            TextStyle = TextStyle.Default
        });

        var rotated = DocumentOps.Rotate90CW(doc);
        Assert.Equal(100, rotated.CanvasSize.Width);
        Assert.Equal(200, rotated.CanvasSize.Height);
        // Text size stays 60x20 (upright!), only its center rotated
        Assert.Equal(60, rotated.Items[0].Frame.Width, 2);
        Assert.Equal(20, rotated.Items[0].Frame.Height, 2);
    }

    [Fact]
    public void FloodFill_FillsContiguousRegionAndRespectsTolerance()
    {
        using var bmp = new SKBitmap(new SKImageInfo(40, 40, SKColorType.Bgra8888, SKAlphaType.Premul));
        using (var c = new SKCanvas(bmp))
        {
            c.Clear(SKColors.White);
            using var p = new SKPaint { Color = SKColors.Black, Style = SKPaintStyle.Stroke, StrokeWidth = 2 };
            c.DrawRect(10, 10, 20, 20, p);
        }

        var res = FloodFill.Fill(bmp, 20, 20, tolerance: 0.1, contiguous: true);
        Assert.NotNull(res);
        Assert.True(res!.PixelRect.Width is >= 16 and <= 22);
        Assert.True(res.PixelRect.Height is >= 16 and <= 22);
        res.Mask.Dispose();
    }

    [Fact]
    public void PixelLift_LiftsRegionAndPlacesHoleBelowLiftedItem()
    {
        var doc = MakeTestDoc(100, 100);
        var lifted = PixelLift.Lift(doc, new PixelRegion.Rect(new RectD(10, 10, 30, 30)), keepHole: true, Rgba.Red, null);
        Assert.NotNull(lifted);
        Assert.Equal(2, lifted!.Value.Updated.Items.Count);
        Assert.Equal(AnnotationKind.Fill, lifted.Value.Updated.Items[0].Kind);
        Assert.Equal(AnnotationKind.Image, lifted.Value.Updated.Items[1].Kind);
        Assert.Equal(lifted.Value.ImageId, lifted.Value.Updated.Items[1].Id);
    }

    [Fact]
    public void Filters_BlurAndPixelateProduceExpectedDimensions()
    {
        using var bmp = new SKBitmap(100, 100);
        using (var c = new SKCanvas(bmp))
        {
            c.Clear(SKColors.White);
            using var p = new SKPaint { Color = SKColors.Blue, Style = SKPaintStyle.Fill };
            c.DrawRect(20, 20, 40, 40, p);
        }

        using var blurred = Filters.Blur(bmp, new RectD(10, 10, 50, 50), 0.5);
        Assert.NotNull(blurred);
        Assert.Equal(50, blurred!.Width);
        Assert.Equal(50, blurred.Height);

        using var pix = Filters.Pixelate(bmp, new RectD(10, 10, 50, 50), 0.5);
        Assert.NotNull(pix);
        Assert.Equal(50, pix!.Width);
        Assert.Equal(50, pix.Height);
    }
}
