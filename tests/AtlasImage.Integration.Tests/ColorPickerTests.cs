using AtlasImage.Annotations;
using AtlasImage.EditorUI;
using Xunit;

namespace AtlasImage.Integration.Tests;

public sealed class ColorPickerTests
{
    private const double Eps = 1e-6;

    [Fact]
    public void FromHsv_ZeroHue_IsPureRed()
    {
        var c = ColorPickerMath.FromHsv(0, 1, 1, 1);
        Assert.Equal(1, c.R, Eps);
        Assert.Equal(0, c.G, Eps);
        Assert.Equal(0, c.B, Eps);
        Assert.Equal(1, c.A, Eps);
    }

    [Fact]
    public void FromHsv_120Hue_IsGreenWithAlpha()
    {
        var c = ColorPickerMath.FromHsv(120, 1, 1, 0.5);
        Assert.Equal(0, c.R, Eps);
        Assert.Equal(1, c.G, Eps);
        Assert.Equal(0, c.B, Eps);
        Assert.Equal(0.5, c.A);
    }

    [Theory]
    [InlineData(0, 1, 1)]
    [InlineData(30, 0.5, 0.8)]
    [InlineData(200, 0.25, 0.6)]
    [InlineData(300, 0.9, 0.4)]
    [InlineData(45, 1, 0.5)]
    public void ToHsv_RoundTripsFromHsv(double h, double s, double v)
    {
        var (h2, s2, v2) = ColorPickerMath.ToHsv(ColorPickerMath.FromHsv(h, s, v, 1));
        Assert.Equal(h, h2, Eps);
        Assert.Equal(s, s2, Eps);
        Assert.Equal(v, v2, Eps);
    }

    [Theory]
    [InlineData("#FF8800", 1.0)]
    [InlineData("ff8800", 1.0)]
    [InlineData("#FF880080", 128 / 255.0)]
    public void TryParseHex_AcceptsValidForms(string text, double alpha)
    {
        Assert.True(ColorPickerMath.TryParseHex(text, out var c));
        Assert.Equal(1, c.R, Eps);
        Assert.Equal(0x88 / 255.0, c.G, Eps);
        Assert.Equal(0, c.B, Eps);
        Assert.Equal(alpha, c.A, Eps);
    }

    [Theory]
    [InlineData("#XYZ")]
    [InlineData("")]
    [InlineData("#12345")]
    public void TryParseHex_RejectsInvalidWithoutThrowing(string text)
    {
        var ex = Record.Exception(() => Assert.False(ColorPickerMath.TryParseHex(text, out _)));
        Assert.Null(ex);
    }
}
