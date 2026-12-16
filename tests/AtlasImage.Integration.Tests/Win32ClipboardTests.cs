using AtlasImage.Destinations;
using Xunit;

namespace AtlasImage.Integration.Tests;

public sealed class Win32ClipboardTests
{
    [Theory]
    [InlineData("a.png")]
    [InlineData("b.JPG")]
    [InlineData("c.tiff")]
    public void IsImageFilePath_TrueForImageExtensions(string path)
    {
        Assert.True(Win32Clipboard.IsImageFilePath(path));
    }

    [Theory]
    [InlineData("d.txt")]
    [InlineData("e")]
    [InlineData(null)]
    public void IsImageFilePath_FalseForNonImages(string? path)
    {
        Assert.False(Win32Clipboard.IsImageFilePath(path));
    }
}
