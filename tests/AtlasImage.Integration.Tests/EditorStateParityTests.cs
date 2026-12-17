using AtlasImage.Annotations;
using AtlasImage.Core;
using AtlasImage.EditorUI;
using SkiaSharp;
using Xunit;

namespace AtlasImage.Integration.Tests;

/// <summary>
/// Parity with macOS AtlasImage editor state rules: shape outline/fill and transparent selection.
/// </summary>
public sealed class EditorStateParityTests
{
    private static EditorState MakeState(Document doc) => new(doc, new AppSettings(new InMemorySettingsStore()));

    [Fact]
    public void SetShapeOutlineFill_NeverTurnsOutlineAndFillBothOff()
    {
        var state = MakeState(new Document(ImageRef.Blank(100, 100, 1.0, Rgba.White)));

        state.SetShapeOutlineFill(false, false);

        Assert.True(state.DefaultStyle.DrawsOutline);
        Assert.Null(state.DefaultStyle.Fill);

        state.SetShapeOutlineFill(false, true);
        Assert.False(state.DefaultStyle.DrawsOutline);
        Assert.Equal(state.Color2, state.DefaultStyle.Fill);
    }

    [Fact]
    public void TransparentSelection_LiftKeysOutColour2Pixels()
    {
        // Left half red, right half white (white is the default Colour 2).
        using var bmp = new SKBitmap(new SKImageInfo(40, 20, SKColorType.Bgra8888, SKAlphaType.Premul));
        using (var c = new SKCanvas(bmp))
        {
            c.Clear(SKColors.White);
            using var red = new SKPaint { Color = SKColors.Red };
            c.DrawRect(new SKRect(0, 0, 20, 20), red);
        }
        var state = MakeState(new Document(new ImageRef(bmp.Copy(), 1.0)));
        Assert.Equal(Rgba.White, state.Color2);

        state.TransparentSelection = true;
        state.SetPixelSelection(new PixelRegion.Rect(new RectD(10, 0, 30, 20)));
        Assert.True(state.LiftPixelSelection(keepHole: false));

        var lifted = Assert.Single(state.Document.Items, i => i.Kind == AnnotationKind.Image);
        var mask = lifted.Mask!.Bitmap;
        Assert.Equal(30, mask.Width);
        Assert.Equal(20, mask.Height);
        Assert.Equal(0, mask.GetPixel(25, 10).Alpha);  // Colour 2 (white) region keyed out
        Assert.Equal(0, mask.GetPixel(29, 0).Alpha);
        Assert.Equal(255, mask.GetPixel(2, 10).Alpha); // red stays opaque
        Assert.Equal(SKColors.Red, mask.GetPixel(2, 10));
    }
}
