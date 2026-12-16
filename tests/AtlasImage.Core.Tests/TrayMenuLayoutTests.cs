using AtlasImage.Core;
using Xunit;

namespace AtlasImage.Core.Tests;

public sealed class TrayMenuLayoutTests
{
    private static readonly RectD WorkArea = new(0, 0, 1920, 1040);

    [Fact]
    public void PlaceSubmenu_FlipsLeftWhenRightSideDoesNotFit()
    {
        var parentPopup = new RectD(1600, 600, 280, 400);
        var parentRow = new RectD(1600, 700, 280, 32);

        var pos = TrayMenuLayout.PlaceSubmenu(parentPopup, parentRow, 200, 150, WorkArea);

        Assert.Equal(1600 - 200, pos.X);
        Assert.Equal(700, pos.Y);
    }

    [Fact]
    public void PlaceSubmenu_OpensRightWhenSpaceIsAvailable()
    {
        var parentPopup = new RectD(100, 600, 280, 400);
        var parentRow = new RectD(100, 700, 280, 32);

        var pos = TrayMenuLayout.PlaceSubmenu(parentPopup, parentRow, 200, 150, WorkArea);

        Assert.Equal(380, pos.X);
        Assert.Equal(700, pos.Y);
    }

    [Fact]
    public void PlaceSubmenu_ClampsYToBottomWorkAreaEdge()
    {
        var parentPopup = new RectD(100, 600, 280, 400);
        var parentRow = new RectD(100, 1000, 280, 32);

        var pos = TrayMenuLayout.PlaceSubmenu(parentPopup, parentRow, 200, 150, WorkArea);

        Assert.Equal(380, pos.X);
        Assert.Equal(1040 - 10 - 150, pos.Y);
    }

    [Fact]
    public void PlaceSubmenu_ClampsTopAndHandlesNegativeMultiMonitorCoordinates()
    {
        var leftMonitor = new RectD(-1920, -200, 1920, 1040);
        var parentPopup = new RectD(-320, -195, 280, 400);
        var parentRow = new RectD(-320, -210, 280, 32);

        var pos = TrayMenuLayout.PlaceSubmenu(parentPopup, parentRow, 200, 150, leftMonitor);

        Assert.Equal(-320 - 200, pos.X);
        Assert.Equal(-200 + 10, pos.Y);
    }

    [Fact]
    public void PlaceSubmenu_ClampsGracefullyWhenSubmenuExceedsWorkArea()
    {
        var smallWork = new RectD(0, 0, 150, 100);
        var parentPopup = new RectD(10, 10, 100, 80);
        var parentRow = new RectD(10, 20, 100, 24);

        var pos = TrayMenuLayout.PlaceSubmenu(parentPopup, parentRow, 300, 250, smallWork);

        Assert.Equal(10, pos.X);
        Assert.Equal(10, pos.Y);
    }
}
