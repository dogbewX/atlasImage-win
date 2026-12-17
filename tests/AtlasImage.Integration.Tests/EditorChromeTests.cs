using AtlasImage.Annotations;
using AtlasImage.Core;
using AtlasImage.EditorUI;
using Xunit;

namespace AtlasImage.Integration.Tests;

/// <summary>
/// Acceptance tests for docs/specs/05 (chrome-state): fit zoom, ruler geometry, menu predicates,
/// zoom presets and toolbar Brush/Shapes dropdown state.
/// </summary>
public sealed class EditorChromeTests
{
    private static EditorState NewState() =>
        new(new Document(ImageRef.Blank(200, 120, 1.0, Rgba.White)), new AppSettings(new InMemorySettingsStore()));

    [Fact]
    public void ComputeFitZoom_FitsLargeAndKeepsSmallAt100()
    {
        Assert.Equal(0.3125, EditorState.ComputeFitZoom(new SizeD(3840, 2160), new SizeD(1200, 800)), 1e-9);
        Assert.Equal(1.0, EditorState.ComputeFitZoom(new SizeD(800, 600), new SizeD(1200, 800)));
        Assert.Equal(1.0, EditorState.ComputeFitZoom(new SizeD(0, 600), new SizeD(1200, 800)));
        Assert.Equal(1.0, EditorState.ComputeFitZoom(new SizeD(3840, 2160), new SizeD(0, 800)));
        Assert.Equal(1.0, EditorState.ComputeFitZoom(new SizeD(3840, 2160), new SizeD(double.NaN, 800)));
        Assert.Equal(1.0, EditorState.ComputeFitZoom(new SizeD(3840, 2160), new SizeD(1200, double.PositiveInfinity)));
    }

    [Fact]
    public void RulerGeometry_MapsWithScrollZoomAndCentering()
    {
        Assert.Equal(74, RulerGeometry.DocToRuler(100, 2.0, 150));
        Assert.Equal(264, RulerGeometry.DocToRuler(100, 2.0, 0, 40));

        (double X, double Z, double O, double C)[] combos =
            [(37.5, 0.3125, 12, 0), (1234, 4.0, 3000, 0), (61, 0.75, 0, 182.5), (999.9, 16, 15000.25, 7)];
        foreach (var (x, z, o, c) in combos)
            Assert.Equal(x, RulerGeometry.RulerToDoc(RulerGeometry.DocToRuler(x, z, o, c), z, o, c), 1e-9);

        Assert.Equal(50, RulerGeometry.MajorStep(1.0));
        Assert.Equal(25, RulerGeometry.MajorStep(2.0));
        Assert.Equal(200, RulerGeometry.MajorStep(0.25));
        Assert.Equal(10, RulerGeometry.MajorStep(8.0));
        Assert.Equal(500, RulerGeometry.MajorStep(0.1));

        var ticks = RulerGeometry.VisibleTicks(2.0, 150, 0, 1000, 300);
        Assert.Equal([75d, 100, 125, 150, 175, 200], ticks.Select(t => t.Doc).ToArray());
        Assert.Equal(24, ticks[0].Pos);
    }

    [Fact]
    public void RulerGeometry_MarkerGuard()
    {
        const double len = 300;
        Assert.False(RulerGeometry.IsDrawableMarker(null, len));
        Assert.False(RulerGeometry.IsDrawableMarker(double.NaN, len));
        Assert.False(RulerGeometry.IsDrawableMarker(double.PositiveInfinity, len));
        Assert.False(RulerGeometry.IsDrawableMarker(-1, len));
        Assert.False(RulerGeometry.IsDrawableMarker(len + 1, len));
        Assert.True(RulerGeometry.IsDrawableMarker(0, len));
        Assert.True(RulerGeometry.IsDrawableMarker(len / 2, len));
    }

    [Fact]
    public void MenuPredicates_ReflectState()
    {
        var state = NewState();
        Assert.Single(state.Document.Layers);
        Assert.False(state.CanUndo);
        Assert.False(state.CanCutOrCrop);
        Assert.False(state.CanDeleteLayer);
        Assert.False(state.CanMergeDown);

        state.SelectAllPixels();
        Assert.True(state.CanCutOrCrop);

        state.Commit(DocumentOps.AddLayer(state.Document));
        Assert.True(state.CanUndo);
        Assert.True(state.CanDeleteLayer);
        Assert.True(state.CanMergeDown);

        state.Undo();
        Assert.True(state.CanRedo);
    }

    [Fact]
    public void ZoomPresetsAndFormatting()
    {
        Assert.Equal([0.25, 0.5, 0.75, 1, 1.5, 2, 4, 8], EditorState.ZoomPresets.ToArray());
        Assert.Equal("31%", EditorState.FormatZoomPercent(0.3125));
        Assert.Equal("100%", EditorState.FormatZoomPercent(1.0));

        var state = NewState();
        state.SetZoom(8.0);
        Assert.Equal(8.0, state.Zoom);
    }

    [Fact]
    public void ToolbarKinds_SetToolAndTitles()
    {
        Assert.Equal(8, EditorState.ShapeGallery.Count);
        Assert.Equal(ShapeKind.RoundedRect, EditorState.ShapeGallery[0]);
        Assert.Equal(ShapeKind.Callout, EditorState.ShapeGallery[^1]);
        Assert.Equal([BrushKind.Brush, BrushKind.Marker, BrushKind.Calligraphy, BrushKind.Airbrush],
            EditorState.ToolbarBrushKinds.ToArray());

        var state = NewState();
        state.SetShapeKind(ShapeKind.Star);
        Assert.True(state.ActiveTool == EditorTool.Shape && state.ActiveShape == ShapeKind.Star);

        state.SetBrushKind(BrushKind.Airbrush);
        Assert.Equal(EditorTool.Brush, state.ActiveTool);
        Assert.Equal(BrushKind.Airbrush, state.ActiveBrush);

        Assert.Equal("Right Triangle", EditorToolMeta.GetShapeTitle(ShapeKind.RightTriangle));
        Assert.Equal("Airbrush", EditorToolMeta.GetBrushTitle(BrushKind.Airbrush));

        // S still cycles through the shared gallery.
        state.CycleShapeKind();
        Assert.Equal(ShapeKind.Callout, state.ActiveShape);
        state.CycleShapeKind();
        Assert.Equal(ShapeKind.RoundedRect, state.ActiveShape);
    }
}
