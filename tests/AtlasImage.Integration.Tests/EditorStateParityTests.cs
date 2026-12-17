using AtlasImage.Annotations;
using AtlasImage.Core;
using AtlasImage.EditorUI;
using SkiaSharp;
using Xunit;

namespace AtlasImage.Integration.Tests;

/// <summary>
/// Spec 06 parity: EditorState behaviours shared with macOS AtlasImage 1.0.12.
/// </summary>
public sealed class EditorStateParityTests
{
    private static EditorState NewState(Document doc) => new(doc, new AppSettings(new InMemorySettingsStore()));

    [Fact]
    public void SetShapeOutlineFill_BothOff_ForcesOutlineOn()
    {
        var state = NewState(new Document(ImageRef.Blank(50, 50, 1.0, Rgba.White)));

        state.SetShapeOutlineFill(false, false);

        Assert.True(state.DefaultStyle.DrawsOutline);
        Assert.Null(state.DefaultStyle.Fill);
    }

    [Fact]
    public void SetShapeOutlineFill_FillOnly_IsAllowed()
    {
        var state = NewState(new Document(ImageRef.Blank(50, 50, 1.0, Rgba.White)));

        state.SetShapeOutlineFill(false, true);

        Assert.False(state.DefaultStyle.DrawsOutline);
        Assert.NotNull(state.DefaultStyle.Fill);
        Assert.Equal(state.Color2.ToHex(), state.DefaultStyle.Fill!.Value.ToHex());
    }

    [Fact]
    public void TransparentSelection_LiftOfColour2Region_YieldsTransparentPixels()
    {
        // Left half blue (Colour 2), right half red.
        using var bmp = new SKBitmap(new SKImageInfo(80, 40, SKColorType.Bgra8888, SKAlphaType.Premul));
        using (var c = new SKCanvas(bmp))
        {
            c.Clear(new SKColor(0, 0, 255));
            using var red = new SKPaint { Color = new SKColor(255, 0, 0), Style = SKPaintStyle.Fill };
            c.DrawRect(new SKRect(40, 0, 80, 40), red);
        }
        var state = NewState(new Document(new ImageRef(bmp, 1.0)));
        state.SetColor2(new Rgba(0, 0, 1, 1));
        state.TransparentSelection = true;

        state.SetPixelSelection(new PixelRegion.Rect(new RectD(10, 10, 60, 20)));
        Assert.True(state.LiftPixelSelection(keepHole: false));

        var lifted = state.Document.Items.Single(i => i.Kind == AnnotationKind.Image);
        Assert.NotNull(lifted.Mask);
        var img = lifted.Mask!.Bitmap;
        Assert.Equal(60, img.Width);
        Assert.Equal(20, img.Height);

        // Colour-2 (blue) pixels are keyed out; red pixels survive opaque.
        Assert.Equal(0, img.GetPixel(5, 10).Alpha);
        Assert.Equal(0, img.GetPixel(25, 10).Alpha);
        var kept = img.GetPixel(50, 10);
        Assert.Equal(255, kept.Alpha);
        Assert.True(kept.Red > 200 && kept.Blue < 50);
    }

    [Fact]
    public void TransparentSelectionOff_LiftKeepsColour2Opaque()
    {
        var state = NewState(new Document(ImageRef.Blank(40, 40, 1.0, new Rgba(0, 0, 1, 1))));
        state.SetColor2(new Rgba(0, 0, 1, 1));
        state.TransparentSelection = false;

        state.SetPixelSelection(new PixelRegion.Rect(new RectD(5, 5, 20, 20)));
        Assert.True(state.LiftPixelSelection(keepHole: false));

        var img = state.Document.Items.Single(i => i.Kind == AnnotationKind.Image).Mask!.Bitmap;
        Assert.Equal(255, img.GetPixel(10, 10).Alpha);
    }
}
