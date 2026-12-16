using AtlasImage.CaptureWin;
using AtlasImage.Core;
using Avalonia.Input;
using Xunit;

namespace AtlasImage.Integration.Tests;

public sealed class SelectionOverlayGeometryTests
{
    private static readonly RectD Rect = new(100, 100, 200, 100);

    [Theory]
    [InlineData(100, 100, ResizeHandle.TopLeft)]
    [InlineData(200, 100, ResizeHandle.Top)]
    [InlineData(300, 100, ResizeHandle.TopRight)]
    [InlineData(100, 150, ResizeHandle.Left)]
    [InlineData(300, 150, ResizeHandle.Right)]
    [InlineData(100, 200, ResizeHandle.BottomLeft)]
    [InlineData(200, 200, ResizeHandle.Bottom)]
    [InlineData(300, 200, ResizeHandle.BottomRight)]
    public void HitTest_HandlePointsReturnTheirOwnHandle(double x, double y, ResizeHandle expected)
    {
        Assert.Equal(expected, SelectionGeometry.HitTest(Rect, new PointD(x, y)));
    }

    [Fact]
    public void HitTest_InteriorIsInside()
    {
        Assert.Equal(ResizeHandle.Inside, SelectionGeometry.HitTest(Rect, new PointD(200, 150)));
    }

    [Fact]
    public void HitTest_OutsideIsNone()
    {
        Assert.Equal(ResizeHandle.None, SelectionGeometry.HitTest(Rect, new PointD(50, 50)));
    }

    [Fact]
    public void HitTest_DegenerateRectIsNoneEvenAtCorner()
    {
        var tiny = new RectD(100, 100, 1, 1);
        Assert.Equal(ResizeHandle.None, SelectionGeometry.HitTest(tiny, new PointD(100, 100)));
        Assert.Equal(ResizeHandle.None, SelectionGeometry.HitTest(tiny, new PointD(101, 101)));
    }

    [Fact]
    public void HitTest_NegativeSizeRectIsStandardized()
    {
        var flipped = new RectD(300, 200, -200, -100);
        Assert.Equal(ResizeHandle.Inside, SelectionGeometry.HitTest(flipped, new PointD(200, 150)));
    }

    [Fact]
    public void MoveClamped_ClampsToNegativeOriginBounds()
    {
        var bounds = new RectD(-1920, -400, 3840, 1480);
        var moved = SelectionGeometry.MoveClamped(new RectD(-1800, -200, 300, 200), new PointD(-500, -500), bounds);
        Assert.Equal(new RectD(-1920, -400, 300, 200), moved);
    }

    [Fact]
    public void MoveClamped_ClampsToRightBottomKeepingSize()
    {
        var bounds = new RectD(-1920, -400, 3840, 1480);
        var moved = SelectionGeometry.MoveClamped(new RectD(1000, 500, 300, 200), new PointD(5000, 5000), bounds);
        Assert.Equal(new RectD(bounds.Right - 300, bounds.Bottom - 200, 300, 200), moved);
    }

    [Fact]
    public void MoveClamped_MovesFreelyWithinBounds()
    {
        var bounds = new RectD(-1920, -400, 3840, 1480);
        var moved = SelectionGeometry.MoveClamped(new RectD(0, 0, 300, 200), new PointD(-100, 50), bounds);
        Assert.Equal(new RectD(-100, 50, 300, 200), moved);
    }

    [Theory]
    [InlineData(ResizeHandle.TopLeft, StandardCursorType.TopLeftCorner)]
    [InlineData(ResizeHandle.TopRight, StandardCursorType.TopRightCorner)]
    [InlineData(ResizeHandle.BottomLeft, StandardCursorType.BottomLeftCorner)]
    [InlineData(ResizeHandle.BottomRight, StandardCursorType.BottomRightCorner)]
    [InlineData(ResizeHandle.Top, StandardCursorType.SizeNorthSouth)]
    [InlineData(ResizeHandle.Bottom, StandardCursorType.SizeNorthSouth)]
    [InlineData(ResizeHandle.Left, StandardCursorType.SizeWestEast)]
    [InlineData(ResizeHandle.Right, StandardCursorType.SizeWestEast)]
    [InlineData(ResizeHandle.Inside, StandardCursorType.SizeAll)]
    [InlineData(ResizeHandle.None, StandardCursorType.Cross)]
    public void CursorForHit_MapsEachHandle(ResizeHandle hit, StandardCursorType expected)
    {
        Assert.Equal(expected, SelectionGeometry.CursorForHit(hit));
    }
}
