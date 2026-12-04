using AtlasImage.Annotations;
using AtlasImage.Core;
using AtlasImage.Destinations;
using SkiaSharp;

namespace AtlasImage.EditorUI;

public sealed record SidecarLoadResult(Document Document, string? Subtitle, string? WarningNotification);

public static class SidecarStore
{
    public static string SidecarPathFor(string imagePath) => imagePath + Product.SidecarExtension;

    public static void SaveSidecar(string imagePath, Document doc)
    {
        var sidecarPath = SidecarPathFor(imagePath);
        var bytes = DocumentCodec.Encode(doc);
        var tmp = sidecarPath + ".tmp";
        File.WriteAllBytes(tmp, bytes);
        File.Move(tmp, sidecarPath, overwrite: true);
    }

    public static SidecarLoadResult OpenImageWithOptionalSidecar(string imagePath)
    {
        var (bmp, scale) = ImageImporter.LoadImage(imagePath);
        var plainRef = new ImageRef(bmp, scale);
        var plainDoc = new Document(plainRef);
        bmp.Dispose();

        var sidecarPath = SidecarPathFor(imagePath);
        if (!File.Exists(sidecarPath))
            return new SidecarLoadResult(plainDoc, null, null);

        try
        {
            var bytes = File.ReadAllBytes(sidecarPath);
            var sidecarDoc = DocumentCodec.Decode(bytes);

            var imgTime = File.GetLastWriteTimeUtc(imagePath);
            var scTime = File.GetLastWriteTimeUtc(sidecarPath);
            bool sizeMismatch = sidecarDoc.Image.PixelWidth != plainRef.PixelWidth || sidecarDoc.Image.PixelHeight != plainRef.PixelHeight;
            bool newerImage = (imgTime - scTime).TotalSeconds > 2.0;

            if (sizeMismatch || newerImage)
            {
                var rebased = DocumentOps.Normalized(sidecarDoc with { Image = plainRef, CanvasSize = plainRef.PointSize });
                return new SidecarLoadResult(rebased, "Image changed since annotations were saved", null);
            }

            return new SidecarLoadResult(sidecarDoc, "Loaded annotations from sidecar", null);
        }
        catch (UnsupportedSchemaException ex)
        {
            return new SidecarLoadResult(
                plainDoc,
                $"Ignored sidecar (newer schema v{ex.SchemaVersion})",
                $"Could not load annotations from {Path.GetFileName(sidecarPath)} because it was created by a newer version of AtlasImage.");
        }
        catch (Exception ex)
        {
            AppLogger.Warn("Sidecar", $"Ignored unreadable sidecar {sidecarPath}: {ex.Message}");
            return new SidecarLoadResult(plainDoc, "Ignored unreadable sidecar", null);
        }
    }
}

public static class ImageImporter
{
    private static readonly HashSet<string> SupportedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff", ".webp", ".heic"
    };

    public static bool IsSupportedImageFile(string path) =>
        !string.IsNullOrWhiteSpace(path) && SupportedExtensions.Contains(Path.GetExtension(path));

    public static (SKBitmap Bitmap, double Scale) LoadImage(string path)
    {
        var bytes = File.ReadAllBytes(path);
        var bmp = SKBitmap.Decode(bytes) ?? throw new InvalidDataException($"Could not decode image: {path}");
        var scale = DetectPngScale(bytes);
        return (bmp, scale);
    }

    private static double DetectPngScale(byte[] bytes)
    {
        // Parse PNG pHYs chunk if present: 144 DPI (~5669 ppm) -> 2x, 72 DPI (~2835 ppm) -> 1x
        if (bytes.Length < 40 || bytes[0] != 0x89 || bytes[1] != (byte)'P') return 1.0;
        int pos = 8;
        while (pos + 12 <= bytes.Length)
        {
            uint len = (uint)((bytes[pos] << 24) | (bytes[pos + 1] << 16) | (bytes[pos + 2] << 8) | bytes[pos + 3]);
            if (bytes[pos + 4] == (byte)'p' && bytes[pos + 5] == (byte)'H' && bytes[pos + 6] == (byte)'Y' && bytes[pos + 7] == (byte)'s' && len == 9 && pos + 17 <= bytes.Length)
            {
                if (bytes[pos + 16] == 1)
                {
                    uint ppm = (uint)((bytes[pos + 8] << 24) | (bytes[pos + 9] << 16) | (bytes[pos + 10] << 8) | bytes[pos + 11]);
                    double dpi = ppm * 0.0254;
                    if (dpi >= 120) return Math.Round(dpi / 72.0, 2);
                }
                break;
            }
            if (bytes[pos + 4] == (byte)'I' && bytes[pos + 5] == (byte)'D') break;
            pos += 12 + (int)len;
        }
        return 1.0;
    }
}
