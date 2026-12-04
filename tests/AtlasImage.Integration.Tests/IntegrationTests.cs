using AtlasImage.Annotations;
using AtlasImage.CaptureWin;
using AtlasImage.Core;
using AtlasImage.Destinations;
using AtlasImage.EditorUI;
using AtlasImage.Hotkeys;
using SkiaSharp;
using Xunit;

namespace AtlasImage.Integration.Tests;

public sealed class IntegrationTests
{
    [Fact]
    public void SelectionGeometry_HandlesSquareMoveHandlesAndLoupeClamping()
    {
        var sq = SelectionGeometry.MakeDragRect(new PointD(100, 100), new PointD(180, 130), constrainSquare: true);
        Assert.Equal(80, sq.Width);
        Assert.Equal(80, sq.Height);

        var hit = SelectionGeometry.HitTest(sq, new PointD(180, 180));
        Assert.Equal(ResizeHandle.BottomRight, hit);

        var resized = SelectionGeometry.ApplyHandleDrag(sq, ResizeHandle.Right, new PointD(20, 0), constrainSquare: false);
        Assert.Equal(100, resized.Width);

        var screen = new RectD(0, 0, 1920, 1080);
        var loupe = SelectionGeometry.PlaceLoupe(new PointD(1910, 1070), 136, 26, screen);
        Assert.True(loupe.X + 136 <= screen.Right);
        Assert.True(loupe.Y + 162 <= screen.Bottom);
    }

    [Fact]
    public void DisplayGeometry_ComposesMultiDisplayWithTransparentGaps()
    {
        using var d1 = new SKBitmap(100, 100);
        using (var c = new SKCanvas(d1)) c.Clear(SKColors.Red);
        using var d2 = new SKBitmap(100, 200);
        using (var c = new SKCanvas(d2)) c.Clear(SKColors.Blue);

        var (comp, union, scale) = DisplayGeometry.ComposeDisplays([
            (d1, new RectD(0, 0, 100, 100), 1.0),
            (d2, new RectD(100, 0, 100, 200), 2.0)
        ]);
        using (comp)
        {
            Assert.Equal(200, comp.Width);
            Assert.Equal(200, comp.Height);
            Assert.Equal(2.0, scale);
            Assert.Equal(SKColors.Red, comp.GetPixel(50, 50));
            Assert.Equal(SKColors.Blue, comp.GetPixel(150, 150));
            Assert.Equal(0, comp.GetPixel(50, 150).Alpha); // transparent gap under shorter display
        }
    }

    [Fact]
    public void Hotkeys_DetectsDuplicatesAndWindowsReservedCombos()
    {
        var map = new Dictionary<ShortcutAction, HotkeyCombo?>
        {
            [ShortcutAction.CaptureArea] = new HotkeyCombo(HotkeyDefaults.VK_A, HotkeyModifiers.Control | HotkeyModifiers.Shift),
            [ShortcutAction.CaptureWindow] = new HotkeyCombo(HotkeyDefaults.VK_A, HotkeyModifiers.Control | HotkeyModifiers.Shift),
            [ShortcutAction.CaptureFullscreen] = new HotkeyCombo(0x53, HotkeyModifiers.Win | HotkeyModifiers.Shift) // Win+Shift+S
        };

        var dupWarnings = ShortcutConflicts.GetWarnings(ShortcutAction.CaptureArea, map[ShortcutAction.CaptureArea], a => map.GetValueOrDefault(a));
        Assert.Contains(dupWarnings, w => w.Contains("Also used by"));

        var resWarnings = ShortcutConflicts.GetWarnings(ShortcutAction.CaptureFullscreen, map[ShortcutAction.CaptureFullscreen], a => map.GetValueOrDefault(a));
        Assert.Contains(resWarnings, w => w.Contains("Snipping Tool"));
    }

    [Fact]
    public void ImageEncoder_EncodesAllSevenFormats()
    {
        using var bmp = new SKBitmap(new SKImageInfo(32, 24, SKColorType.Bgra8888, SKAlphaType.Premul));
        using (var c = new SKCanvas(bmp))
        {
            c.Clear(SKColors.Transparent);
            using var p = new SKPaint { Color = SKColors.Coral, Style = SKPaintStyle.Fill };
            c.DrawRect(4, 4, 24, 16, p);
        }

        foreach (var fmt in Enum.GetValues<ImageFormat>())
        {
            var encoded = ImageEncoder.Encode(new ExportedImage(bmp, 2.0, "test", fmt, 0.85));
            Assert.NotEmpty(encoded.Data);
            if (fmt == ImageFormat.Pdf)
                Assert.Equal((byte)'%', encoded.Data[0]); // %PDF-
            else if (fmt == ImageFormat.Gif)
                Assert.Equal((byte)'G', encoded.Data[0]); // GIF89a
            else if (fmt == ImageFormat.Bmp)
                Assert.Equal((byte)'B', encoded.Data[0]); // BM
            else if (fmt == ImageFormat.Tiff)
            {
                Assert.Equal((byte)'I', encoded.Data[0]); // II
                Assert.True(encoded.Data.Length < bmp.Width * bmp.Height * 4); // LZW compressed
            }
            else if (fmt == ImageFormat.Heic)
                Assert.True(encoded.Format is ImageFormat.Heic or ImageFormat.Png);
        }
    }

    [Fact]
    public void FileDestination_NeverOverwritesExistingFiles()
    {
        var dir = Path.Combine(Path.GetTempPath(), "AtlasImageTest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var p1 = FileDestination.UniquePath(dir, "shot", "png");
            File.WriteAllText(p1, "1");
            var p2 = FileDestination.UniquePath(dir, "shot", "png");
            Assert.EndsWith("shot 2.png", p2);
            File.WriteAllText(p2, "2");
            var p3 = FileDestination.UniquePath(dir, "shot", "png");
            Assert.EndsWith("shot 3.png", p3);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void SidecarStore_SavesAndRestoresEditableAnnotations()
    {
        var dir = Path.Combine(Path.GetTempPath(), "AtlasSidecarTest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var imgPath = Path.Combine(dir, "capture.png");
            var doc = new Document(ImageRef.Blank(80, 60, 2.0, Rgba.White));
            doc = DocumentOps.AddItem(doc, new Annotation
            {
                Kind = AnnotationKind.Rect,
                Frame = new RectD(5, 5, 20, 15),
                Style = Style.Default
            });

            using (var rendered = Renderer.Render(doc))
                File.WriteAllBytes(imgPath, ImageEncoder.EncodePng(rendered!, 2.0));
            SidecarStore.SaveSidecar(imgPath, doc);

            var loaded = SidecarStore.OpenImageWithOptionalSidecar(imgPath);
            Assert.Equal("Loaded annotations from sidecar", loaded.Subtitle);
            Assert.Single(loaded.Document.Items);
            Assert.Equal(AnnotationKind.Rect, loaded.Document.Items[0].Kind);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void EditorState_SupportsUndoRedoColorSwapAndPixelLift()
    {
        var settings = new AppSettings(new InMemorySettingsStore());
        var doc = new Document(ImageRef.Blank(100, 100, 1.0, Rgba.White));
        var state = new EditorState(doc, settings);

        state.SetColor1(Rgba.Red);
        state.SetColor2(Rgba.Black);
        state.SwapColors();
        Assert.Equal(Rgba.Black.ToHex(), state.Color1.ToHex());
        Assert.Equal(Rgba.Red.ToHex(), state.Color2.ToHex());

        state.SelectAllPixels();
        Assert.NotNull(state.PixelSelection);
        Assert.True(state.LiftPixelSelection(keepHole: true));
        Assert.Equal(2, state.Document.Items.Count);
        Assert.True(state.CanUndo);

        state.Undo();
        Assert.Empty(state.Document.Items);
        Assert.True(state.CanRedo);

        state.Redo();
        Assert.Equal(2, state.Document.Items.Count);
    }
}
