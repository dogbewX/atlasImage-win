using SkiaSharp;

namespace AtlasImage.Core;

public static class ExportBuilder
{
    public static ExportedImage FromCapture(Capture capture, string pattern, ImageFormat format, double jpegQuality, TimeZoneInfo? timeZone = null)
    {
        var name = FilenamePattern.Render(pattern, capture.Timestamp, capture.AppName, 1, timeZone);
        return new ExportedImage(capture.Image, capture.Scale, name, format, jpegQuality);
    }

    public static ExportedImage FromCapture(Capture capture, AppSettings settings) =>
        FromCapture(capture, settings.FilenamePattern, settings.FileFormat, settings.JpegQuality);

    /// <summary>
    /// Caps the longest side at maxPixels while preserving aspect ratio.
    /// Scale shrinks by the same factor so logical point size stays consistent.
    /// </summary>
    public static Capture Downscaled(Capture capture, int maxPixels)
    {
        var w = capture.Image.Width;
        var h = capture.Image.Height;
        var longest = Math.Max(w, h);
        if (maxPixels <= 0 || longest <= maxPixels) return capture;

        var factor = (double)maxPixels / longest;
        var newW = w >= h ? maxPixels : Math.Max(1, (int)Math.Round(w * factor));
        var newH = h > w ? maxPixels : Math.Max(1, (int)Math.Round(h * factor));

        var info = new SKImageInfo(newW, newH, SKColorType.Bgra8888, SKAlphaType.Premul);
        var resized = capture.Image.Resize(info, SKFilterQuality.High);
        if (resized is null) return capture;

        return capture with { Image = resized, Scale = capture.Scale * factor };
    }
}
