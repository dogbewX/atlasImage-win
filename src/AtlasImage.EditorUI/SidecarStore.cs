using AtlasImage.Annotations;
using AtlasImage.Core;
using AtlasImage.Destinations;
using SkiaSharp;

namespace AtlasImage.EditorUI;

public sealed record SidecarLoadResult(Document Document, string? Subtitle, string? WarningNotification, bool LoadedFromSidecar = false);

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
                return new SidecarLoadResult(rebased, "Image changed since annotations were saved", null, LoadedFromSidecar: true);
            }

            return new SidecarLoadResult(sidecarDoc, "Loaded annotations from sidecar", null, LoadedFromSidecar: true);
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
        ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff", ".webp", ".heic", ".heif"
    };

    public static bool IsSupportedImageFile(string path) =>
        !string.IsNullOrWhiteSpace(path) && SupportedExtensions.Contains(Path.GetExtension(path));

    public static (SKBitmap Bitmap, double Scale) LoadImage(string path)
    {
        var bytes = File.ReadAllBytes(path);
        SKBitmap? bmp;
        try
        {
            bmp = SKBitmap.Decode(bytes);
        }
        catch (ArgumentException)
        {
            bmp = null; // Skia throws "codec is null" for formats it does not recognise.
        }
        if (bmp is not null)
            return (bmp, DetectPngScale(bytes));

        // Skia cannot decode HEIC/HEIF (and some TIFF variants): fall back to Windows Imaging Component.
        try
        {
            return WicImageDecoder.Decode(bytes);
        }
        catch (Exception inner)
        {
            var ext = Path.GetExtension(path);
            if (ext.Equals(".heic", StringComparison.OrdinalIgnoreCase) || ext.Equals(".heif", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("HEIC decoding requires Microsoft's HEIF Image Extensions from the Microsoft Store.", inner);
            throw new InvalidDataException($"Could not decode image: {path}", inner);
        }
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

/// <summary>Decodes images through WinRT BitmapDecoder (WIC), including HEIC/HEIF when the HEIF extension is installed.</summary>
public static class WicImageDecoder
{
    public static (SKBitmap Bitmap, double Scale) Decode(byte[] bytes)
    {
        try
        {
            return DecodeAsync(bytes).GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            throw new InvalidDataException("Windows Imaging Component could not decode the image.", ex);
        }
    }

    private static async Task<(SKBitmap Bitmap, double Scale)> DecodeAsync(byte[] bytes)
    {
        using var ras = new Windows.Storage.Streams.InMemoryRandomAccessStream();
        using (var writer = new Windows.Storage.Streams.DataWriter(ras.GetOutputStreamAt(0)))
        {
            writer.WriteBytes(bytes);
            await writer.StoreAsync();
            await writer.FlushAsync();
            writer.DetachStream();
        }
        ras.Seek(0);

        var decoder = await Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(ras);
        double dpiX = decoder.DpiX;
        double scale = dpiX >= 120 ? Math.Round(dpiX / 72.0, 2) : 1.0;

        using var soft = await decoder.GetSoftwareBitmapAsync(
            Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8,
            Windows.Graphics.Imaging.BitmapAlphaMode.Premultiplied);
        int w = soft.PixelWidth, h = soft.PixelHeight;
        var pixels = new byte[w * h * 4];
        soft.CopyToBuffer(System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeBufferExtensions.AsBuffer(pixels));

        var bmp = new SKBitmap(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul));
        try
        {
            var dst = bmp.GetPixels();
            int rowBytes = bmp.RowBytes;
            if (rowBytes == w * 4)
            {
                System.Runtime.InteropServices.Marshal.Copy(pixels, 0, dst, pixels.Length);
            }
            else
            {
                for (int y = 0; y < h; y++)
                    System.Runtime.InteropServices.Marshal.Copy(pixels, y * w * 4, dst + y * rowBytes, w * 4);
            }
            bmp.NotifyPixelsChanged();
            return (bmp, scale);
        }
        catch
        {
            bmp.Dispose();
            throw;
        }
    }
}
