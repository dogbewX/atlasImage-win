using AtlasImage.Annotations;
using AtlasImage.Core;
using AtlasImage.Destinations;
using AtlasImage.EditorUI;
using SkiaSharp;
using Xunit;

namespace AtlasImage.Integration.Tests;

/// <summary>
/// Acceptance tests for docs/specs/04 (editor-safety): WIC HEIC/HEIF fallback decoder,
/// ImageImporter error messages, sidecar pair tracking and InlineTextEditSession.
/// </summary>
public sealed class EditorSafetyTests
{
    private const string HeifMessage = "HEIC decoding requires Microsoft's HEIF Image Extensions from the Microsoft Store.";

    private static readonly SKColor Probe = new(200, 40, 90, 255);

    // ---------------------------------------------------------------- helpers

    private static SKBitmap MakeOpaqueBitmap(int w, int h)
    {
        var bmp = new SKBitmap(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul));
        using var canvas = new SKCanvas(bmp);
        canvas.Clear(Probe);
        return bmp;
    }

    private static byte[] EncodeWith(ImageFormat format, SKBitmap bmp, double scale = 1.0)
    {
        var encoded = ImageEncoder.Encode(new ExportedImage(bmp, scale, "probe", format, 0.9));
        Assert.Equal(format, encoded.Format);
        return encoded.Data;
    }

    private static void AssertClose(SKColor expected, SKColor actual)
    {
        Assert.InRange(actual.Red, expected.Red - 2, expected.Red + 2);
        Assert.InRange(actual.Green, expected.Green - 2, expected.Green + 2);
        Assert.InRange(actual.Blue, expected.Blue - 2, expected.Blue + 2);
        Assert.InRange(actual.Alpha, expected.Alpha - 2, expected.Alpha + 2);
    }

    private static void AssertWicRoundTrip(ImageFormat format)
    {
        using var src = MakeOpaqueBitmap(37, 23);
        var bytes = EncodeWith(format, src);

        var (bitmap, scale) = WicImageDecoder.Decode(bytes);
        using (bitmap)
        {
            Assert.Equal(37, bitmap.Width);
            Assert.Equal(23, bitmap.Height);
            AssertClose(Probe, bitmap.GetPixel(bitmap.Width / 2, bitmap.Height / 2));
            Assert.Equal(1.0, scale);
        }
    }

    private static string NewTempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "AtlasEditorSafety_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static string WritePng(string dir, int w, int h, string name = "capture.png")
    {
        var path = Path.Combine(dir, name);
        using var bmp = MakeOpaqueBitmap(w, h);
        File.WriteAllBytes(path, ImageEncoder.EncodePng(bmp, 1.0));
        return path;
    }

    private static Document DocWithRect(int w, int h)
    {
        var doc = new Document(ImageRef.Blank(w, h, 1.0, Rgba.White));
        return DocumentOps.AddItem(doc, new Annotation
        {
            Kind = AnnotationKind.Rect,
            Frame = new RectD(2, 2, 10, 8),
            Style = Style.Default
        });
    }

    private static (EditorState State, Guid Id) StateWithItem(AnnotationKind kind, string? text, int? number = null)
    {
        var settings = new AppSettings(new InMemorySettingsStore());
        var item = new Annotation
        {
            Kind = kind,
            Frame = new RectD(10, 10, 120, 30),
            Text = text,
            Number = number,
            TextStyle = TextStyle.Default
        };
        var doc = DocumentOps.AddItem(new Document(ImageRef.Blank(200, 120, 1.0, Rgba.White)), item);
        var state = new EditorState(doc, settings);
        return (state, item.Id);
    }

    private static Annotation? Find(EditorState state, Guid id) =>
        state.Document.Items.FirstOrDefault(i => i.Id == id);

    // ---------------------------------------------------------------- WIC decoder

    [Fact]
    public void Wic_Decode_RoundTripsBmp() => AssertWicRoundTrip(ImageFormat.Bmp);

    [Fact]
    public void Wic_Decode_RoundTripsPng() => AssertWicRoundTrip(ImageFormat.Png);

    [Fact]
    public void Wic_Decode_RoundTripsTiff() => AssertWicRoundTrip(ImageFormat.Tiff);

    [Fact]
    public void Wic_Decode_PngAtScale2_ReportsScale2()
    {
        using var src = MakeOpaqueBitmap(40, 20);
        var bytes = ImageEncoder.EncodePng(src, 2.0);

        var (bitmap, scale) = WicImageDecoder.Decode(bytes);
        using (bitmap)
        {
            Assert.Equal(40, bitmap.Width);
            Assert.Equal(20, bitmap.Height);
            Assert.Equal(2.0, scale);
        }
    }

    [Fact]
    public void Wic_Decode_ProducesBgraPremulBitmap()
    {
        using var src = MakeOpaqueBitmap(8, 8);
        var (bitmap, _) = WicImageDecoder.Decode(EncodeWith(ImageFormat.Png, src));
        using (bitmap)
        {
            Assert.Equal(SKColorType.Bgra8888, bitmap.ColorType);
            Assert.Equal(SKAlphaType.Premul, bitmap.AlphaType);
        }
    }

    [Fact]
    public void Wic_Decode_RandomBytes_ThrowsInvalidDataException()
    {
        var bytes = new byte[512];
        new Random(1234).NextBytes(bytes);
        var ex = Assert.Throws<InvalidDataException>(() => WicImageDecoder.Decode(bytes));
        Assert.NotNull(ex.InnerException);
    }

    // ---------------------------------------------------------------- ImageImporter

    [Fact]
    public void ImageImporter_GarbageHeic_ThrowsHeifExtensionMessage()
    {
        var dir = NewTempDir();
        try
        {
            var path = Path.Combine(dir, "x.heic");
            var bytes = new byte[256];
            new Random(42).NextBytes(bytes);
            File.WriteAllBytes(path, bytes);

            var ex = Assert.Throws<InvalidDataException>(() => ImageImporter.LoadImage(path));
            Assert.Equal(HeifMessage, ex.Message);
            Assert.NotNull(ex.InnerException);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void ImageImporter_GarbageHeif_ThrowsHeifExtensionMessage()
    {
        var dir = NewTempDir();
        try
        {
            var path = Path.Combine(dir, "x.heif");
            var bytes = new byte[256];
            new Random(43).NextBytes(bytes);
            File.WriteAllBytes(path, bytes);

            var ex = Assert.Throws<InvalidDataException>(() => ImageImporter.LoadImage(path));
            Assert.Equal(HeifMessage, ex.Message);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void ImageImporter_GarbagePng_ThrowsCouldNotDecode()
    {
        var dir = NewTempDir();
        try
        {
            var path = Path.Combine(dir, "x.png");
            var bytes = new byte[256];
            new Random(7).NextBytes(bytes);
            File.WriteAllBytes(path, bytes);

            var ex = Assert.Throws<InvalidDataException>(() => ImageImporter.LoadImage(path));
            Assert.StartsWith("Could not decode image", ex.Message);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void ImageImporter_SupportsHeifAndHeicExtensions()
    {
        Assert.True(ImageImporter.IsSupportedImageFile("a.heif"));
        Assert.True(ImageImporter.IsSupportedImageFile("a.HEIF"));
        Assert.True(ImageImporter.IsSupportedImageFile("a.heic"));
    }

    [Fact]
    public void ImageImporter_ValidPng_StillDecodesWithPngScale()
    {
        var dir = NewTempDir();
        try
        {
            var path = Path.Combine(dir, "scaled.png");
            using (var bmp = MakeOpaqueBitmap(30, 10))
                File.WriteAllBytes(path, ImageEncoder.EncodePng(bmp, 2.0));

            var (bitmap, scale) = ImageImporter.LoadImage(path);
            using (bitmap)
            {
                Assert.Equal(30, bitmap.Width);
                Assert.Equal(10, bitmap.Height);
                Assert.Equal(2.0, scale);
            }
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    // ---------------------------------------------------------------- LoadedFromSidecar

    [Fact]
    public void LoadedFromSidecar_TrueWithValidSidecar()
    {
        var dir = NewTempDir();
        try
        {
            var img = WritePng(dir, 60, 40);
            SidecarStore.SaveSidecar(img, DocWithRect(60, 40));

            var res = SidecarStore.OpenImageWithOptionalSidecar(img);
            Assert.Equal("Loaded annotations from sidecar", res.Subtitle);
            Assert.True(res.LoadedFromSidecar);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void LoadedFromSidecar_TrueWhenRebasedOntoDifferentPixelSize()
    {
        var dir = NewTempDir();
        try
        {
            var img = WritePng(dir, 60, 40);
            SidecarStore.SaveSidecar(img, DocWithRect(90, 70));

            var res = SidecarStore.OpenImageWithOptionalSidecar(img);
            Assert.Equal("Image changed since annotations were saved", res.Subtitle);
            Assert.True(res.LoadedFromSidecar);
            Assert.Single(res.Document.Items);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void LoadedFromSidecar_FalseWithoutSidecar()
    {
        var dir = NewTempDir();
        try
        {
            var img = WritePng(dir, 60, 40);
            var res = SidecarStore.OpenImageWithOptionalSidecar(img);
            Assert.Null(res.Subtitle);
            Assert.False(res.LoadedFromSidecar);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void LoadedFromSidecar_FalseWithUnreadableSidecar()
    {
        var dir = NewTempDir();
        try
        {
            var img = WritePng(dir, 60, 40);
            File.WriteAllBytes(SidecarStore.SidecarPathFor(img), new byte[] { 0x01, 0x02, 0x7B, 0x00, 0xFF, 0x13 });

            var res = SidecarStore.OpenImageWithOptionalSidecar(img);
            Assert.Equal("Ignored unreadable sidecar", res.Subtitle);
            Assert.False(res.LoadedFromSidecar);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void LoadedFromSidecar_DefaultsToFalseOnRecord()
    {
        var res = new SidecarLoadResult(new Document(ImageRef.Blank(4, 4, 1.0, Rgba.White)), null, null);
        Assert.False(res.LoadedFromSidecar);
    }

    // ---------------------------------------------------------------- ShouldWriteSidecarOnSave

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    [InlineData(true, true, true)]
    public void ShouldWriteSidecarOnSave_TruthTable(bool saveSidecar, bool hasSidecarPair, bool expected)
    {
        var settings = new AppSettings(new InMemorySettingsStore()) { SaveSidecar = saveSidecar };
        var doc = new Document(ImageRef.Blank(20, 20, 1.0, Rgba.White));
        var state = new EditorState(doc, settings, null, null, hasSidecarPair);

        Assert.Equal(hasSidecarPair, state.HasSidecarPair);
        Assert.Equal(expected, state.ShouldWriteSidecarOnSave());
    }

    [Fact]
    public void ShouldWriteSidecarOnSave_MarkSidecarWrittenFlipsToTrue()
    {
        var settings = new AppSettings(new InMemorySettingsStore()) { SaveSidecar = false };
        var state = new EditorState(new Document(ImageRef.Blank(20, 20, 1.0, Rgba.White)), settings);

        Assert.False(state.HasSidecarPair);
        Assert.False(state.ShouldWriteSidecarOnSave());

        state.MarkSidecarWritten();

        Assert.True(state.HasSidecarPair);
        Assert.True(state.ShouldWriteSidecarOnSave());
    }

    // ---------------------------------------------------------------- InlineTextEditSession

    [Fact]
    public void InlineTextEditSession_BeginExposesState()
    {
        var (state, id) = StateWithItem(AnnotationKind.Text, "before");
        var session = new InlineTextEditSession(state, () => "ignored");

        Assert.False(session.IsActive);
        Assert.Null(session.ItemId);

        session.Begin(id, isBullet: false);
        Assert.True(session.IsActive);
        Assert.Equal(id, session.ItemId);
        Assert.False(session.IsBullet);
    }

    [Fact]
    public void InlineTextEditSession_CommitWhenInactive_ReturnsFalse()
    {
        var (state, id) = StateWithItem(AnnotationKind.Text, "before");
        var session = new InlineTextEditSession(state, () => null);

        Assert.False(session.Commit("after"));
        Assert.Equal("before", Find(state, id)!.Text);
        Assert.False(state.CanUndo);
    }

    [Fact]
    public void InlineTextEditSession_SecondCommit_ReturnsFalseAndLeavesTextUnchanged()
    {
        var (state, id) = StateWithItem(AnnotationKind.Text, "before");
        var session = new InlineTextEditSession(state, () => null);
        session.Begin(id, isBullet: false);

        Assert.True(session.Commit("first"));
        Assert.False(session.IsActive);
        Assert.False(session.Commit("second"));
        Assert.Equal("first", Find(state, id)!.Text);
    }

    [Fact]
    public void InlineTextEditSession_ReentrantCommitFromStateChanged_ReturnsFalse()
    {
        var (state, id) = StateWithItem(AnnotationKind.Text, "before");
        var session = new InlineTextEditSession(state, () => null);
        session.Begin(id, isBullet: false);

        var reentrantResults = new List<bool>();
        state.StateChanged += () => reentrantResults.Add(session.Commit("reentrant"));

        Assert.True(session.Commit("outer"));
        Assert.NotEmpty(reentrantResults);
        Assert.All(reentrantResults, r => Assert.False(r));
        Assert.Equal("outer", Find(state, id)!.Text);
    }

    [Fact]
    public void InlineTextEditSession_CommitAddsExactlyOneUndoStep()
    {
        var (state, id) = StateWithItem(AnnotationKind.Text, "before");
        Assert.False(state.CanUndo);
        var session = new InlineTextEditSession(state, () => null);
        session.Begin(id, isBullet: false);

        Assert.True(session.Commit("after"));
        Assert.Equal("after", Find(state, id)!.Text);
        Assert.True(state.CanUndo);

        state.Undo();
        Assert.Equal("before", Find(state, id)!.Text);
        Assert.False(state.CanUndo);
    }

    [Fact]
    public void InlineTextEditSession_Discard_LeavesDocumentUnchanged()
    {
        var (state, id) = StateWithItem(AnnotationKind.Text, "before");
        var session = new InlineTextEditSession(state, () => "typed");
        var before = state.Document;
        session.Begin(id, isBullet: false);

        Assert.True(session.Discard());
        Assert.False(session.IsActive);
        Assert.Same(before, state.Document);
        Assert.Equal("before", Find(state, id)!.Text);
        Assert.False(state.CanUndo);
        Assert.False(session.Discard());
        Assert.False(session.Commit("late"));
    }

    [Fact]
    public void InlineTextEditSession_EmptyText_RemovesTextItem()
    {
        var (state, id) = StateWithItem(AnnotationKind.Text, "before");
        var session = new InlineTextEditSession(state, () => null);
        session.Begin(id, isBullet: false);

        Assert.True(session.Commit("   "));
        Assert.Null(Find(state, id));
    }

    [Fact]
    public void InlineTextEditSession_TextCommit_GrowsFrameForLongText()
    {
        var (state, id) = StateWithItem(AnnotationKind.Text, "a");
        var original = Find(state, id)!.Frame;
        var session = new InlineTextEditSession(state, () => null);
        session.Begin(id, isBullet: false);

        Assert.True(session.Commit("a much longer line of inline text\nsecond line\nthird line"));
        var frame = Find(state, id)!.Frame;
        Assert.True(frame.Width >= original.Width);
        Assert.True(frame.Height > original.Height);
        Assert.Equal(original.X, frame.X);
        Assert.Equal(original.Y, frame.Y);
    }

    [Fact]
    public void InlineTextEditSession_BulletCommit_TrimsAndParsesNumber()
    {
        var (state, id) = StateWithItem(AnnotationKind.Bullet, "1", number: 1);
        var session = new InlineTextEditSession(state, () => null);
        session.Begin(id, isBullet: true);
        Assert.True(session.IsBullet);

        Assert.True(session.Commit("  7  "));
        var item = Find(state, id)!;
        Assert.Equal("7", item.Text);
        Assert.Equal(7, item.Number);
    }

    [Fact]
    public void InlineTextEditSession_BulletCommit_NonNumericKeepsExistingNumber()
    {
        var (state, id) = StateWithItem(AnnotationKind.Bullet, "3", number: 3);
        var session = new InlineTextEditSession(state, () => null);
        session.Begin(id, isBullet: true);

        Assert.True(session.Commit(" A "));
        var item = Find(state, id)!;
        Assert.Equal("A", item.Text);
        Assert.Equal(3, item.Number);
    }

    [Fact]
    public void InlineTextEditSession_SetToolDuringSession_CommitsCurrentText()
    {
        var (state, id) = StateWithItem(AnnotationKind.Text, "before");
        state.SetTool(EditorTool.Text);
        var session = new InlineTextEditSession(state, () => "typed while editing");
        session.Begin(id, isBullet: false);

        EditorTool? observedArg = null;
        EditorTool? activeDuringEvent = null;
        string? textDuringEvent = null;
        state.ToolChanging += tool =>
        {
            observedArg = tool;
            activeDuringEvent = state.ActiveTool;
            textDuringEvent = Find(state, id)?.Text;
        };

        state.SetTool(EditorTool.Pencil);

        Assert.Equal(EditorTool.Pencil, observedArg);
        Assert.Equal(EditorTool.Text, activeDuringEvent);
        // The session subscribed first, so its commit has already run when later handlers observe the event.
        Assert.Equal("typed while editing", textDuringEvent);
        Assert.Equal(EditorTool.Pencil, state.ActiveTool);
        Assert.False(session.IsActive);
        Assert.Equal("typed while editing", Find(state, id)!.Text);

        // Exactly one undo step for the commit.
        state.Undo();
        Assert.Equal("before", Find(state, id)!.Text);
    }

    [Fact]
    public void EditorState_ToolChanging_OnlyRaisedWhenToolActuallyChanges()
    {
        var settings = new AppSettings(new InMemorySettingsStore());
        var state = new EditorState(new Document(ImageRef.Blank(20, 20, 1.0, Rgba.White)), settings);
        var raised = new List<EditorTool>();
        var order = new List<string>();
        state.ToolChanging += t => { raised.Add(t); order.Add("ToolChanging"); };
        state.StateChanged += () => order.Add("StateChanged");

        state.SetTool(EditorTool.Select); // already Select by default
        Assert.Empty(raised);

        state.SetTool(EditorTool.Rect);
        Assert.Equal(new[] { EditorTool.Rect }, raised);
        Assert.Equal("ToolChanging", order[0]);
        Assert.Contains("StateChanged", order);

        state.SetTool(EditorTool.Rect);
        Assert.Single(raised);
    }

    [Fact]
    public void InlineTextEditSession_SetToolWhileInactive_DoesNotMutateDocument()
    {
        var (state, _) = StateWithItem(AnnotationKind.Text, "before");
        var before = state.Document;
        _ = new InlineTextEditSession(state, () => "should not be used");

        state.SetTool(EditorTool.Pencil);

        Assert.Same(before, state.Document);
        Assert.False(state.CanUndo);
    }
}
