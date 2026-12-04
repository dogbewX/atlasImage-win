using System.Buffers.Binary;
using System.Runtime.InteropServices;
using AtlasImage.Core;
using SkiaSharp;

namespace AtlasImage.Destinations;

public sealed record EncodedImage(byte[] Data, ImageFormat Format, string? Note = null);

/// <summary>
/// Encodes ExportedImages in all 7 AtlasImage formats:
/// PNG (with pHYs DPI), JPEG (50-100%), HEIC (WIC HEIF codec with PNG fallback),
/// TIFF (LZW-compressed), GIF (white-flattened), BMP (white-flattened), and 1-page bitmap PDF.
/// </summary>
public static class ImageEncoder
{
    public static EncodedImage Encode(ExportedImage export)
    {
        var scale = export.Scale > 0 ? export.Scale : 1.0;
        return export.Format switch
        {
            ImageFormat.Png => new EncodedImage(EncodePng(export.Image, scale), ImageFormat.Png),
            ImageFormat.Jpeg => new EncodedImage(EncodeJpeg(export.Image, export.JpegQuality), ImageFormat.Jpeg),
            ImageFormat.Heic => EncodeHeicOrFallback(export.Image, scale),
            ImageFormat.Tiff => new EncodedImage(EncodeTiffLzw(export.Image, scale), ImageFormat.Tiff),
            ImageFormat.Gif => new EncodedImage(EncodeGif(export.Image), ImageFormat.Gif),
            ImageFormat.Bmp => new EncodedImage(EncodeBmp(export.Image, scale), ImageFormat.Bmp),
            ImageFormat.Pdf => new EncodedImage(EncodePdf(export.Image, scale), ImageFormat.Pdf),
            _ => throw new NotSupportedException($"Unsupported format: {export.Format}")
        };
    }

    public static string GetExtension(ImageFormat format) => format switch
    {
        ImageFormat.Png => "png",
        ImageFormat.Jpeg => "jpg",
        ImageFormat.Heic => "heic",
        ImageFormat.Tiff => "tiff",
        ImageFormat.Gif => "gif",
        ImageFormat.Bmp => "bmp",
        ImageFormat.Pdf => "pdf",
        _ => "png"
    };

    public static ImageFormat? FromExtension(string? ext)
    {
        var clean = ext?.TrimStart('.').ToLowerInvariant();
        return clean switch
        {
            "png" => ImageFormat.Png,
            "jpg" or "jpeg" => ImageFormat.Jpeg,
            "heic" or "heif" => ImageFormat.Heic,
            "tif" or "tiff" => ImageFormat.Tiff,
            "gif" => ImageFormat.Gif,
            "bmp" => ImageFormat.Bmp,
            "pdf" => ImageFormat.Pdf,
            _ => null
        };
    }

    public static string WriteTemporaryFile(ExportedImage export)
    {
        var encoded = Encode(export);
        var folder = Path.Combine(Path.GetTempPath(), "AtlasImage", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, $"{export.SuggestedFilename}.{GetExtension(encoded.Format)}");
        File.WriteAllBytes(path, encoded.Data);
        return path;
    }

    public static byte[] EncodePng(SKBitmap bitmap, double scale)
    {
        using var img = SKImage.FromBitmap(bitmap);
        using var data = img.Encode(SKEncodedImageFormat.Png, 100);
        var raw = data.ToArray();
        return InjectPngPhysChunk(raw, 72.0 * (scale > 0 ? scale : 1.0));
    }

    private static byte[] EncodeJpeg(SKBitmap bitmap, double quality)
    {
        using var opaque = FlattenOnWhite(bitmap);
        using var img = SKImage.FromBitmap(opaque);
        var q = Math.Clamp((int)Math.Round(quality * 100), 50, 100);
        using var data = img.Encode(SKEncodedImageFormat.Jpeg, q);
        return data.ToArray();
    }

    private static EncodedImage EncodeHeicOrFallback(SKBitmap bitmap, double scale)
    {
        try
        {
            var heic = WicHeifEncoder.TryEncodeHeic(bitmap, scale);
            if (heic is { Length: > 0 })
                return new EncodedImage(heic, ImageFormat.Heic);
        }
        catch (Exception ex)
        {
            AppLogger.Warn("ImageEncoder", $"WIC HEIF encode unavailable: {ex.Message}");
        }

        return new EncodedImage(
            EncodePng(bitmap, scale),
            ImageFormat.Png,
            "HEIC encoding is not installed on this PC; saved as PNG.");
    }

    private static byte[] EncodePdf(SKBitmap bitmap, double scale)
    {
        var factor = (float)(scale > 0 ? scale : 1.0);
        var wPt = bitmap.Width / factor;
        var hPt = bitmap.Height / factor;
        using var ms = new MemoryStream();
        using (var doc = SKDocument.CreatePdf(ms))
        {
            using var canvas = doc.BeginPage(wPt, hPt);
            canvas.DrawBitmap(bitmap, new SKRect(0, 0, wPt, hPt));
            doc.EndPage();
            doc.Close();
        }
        return ms.ToArray();
    }

    public static SKBitmap FlattenOnWhite(SKBitmap src)
    {
        var dst = new SKBitmap(new SKImageInfo(src.Width, src.Height, SKColorType.Bgra8888, SKAlphaType.Opaque));
        using var canvas = new SKCanvas(dst);
        canvas.Clear(SKColors.White);
        canvas.DrawBitmap(src, 0, 0);
        return dst;
    }

    private static byte[] EncodeBmp(SKBitmap bitmap, double scale)
    {
        using var opaque = FlattenOnWhite(bitmap);
        int w = opaque.Width, h = opaque.Height;
        int rowStride = (w * 3 + 3) & ~3;
        int imageSize = rowStride * h;
        int fileSize = 14 + 40 + imageSize;
        int ppm = (int)Math.Round(72.0 * scale / 0.0254);

        var buf = new byte[fileSize];
        buf[0] = (byte)'B'; buf[1] = (byte)'M';
        BinaryPrimitives.WriteInt32LittleEndian(buf.AsSpan(2), fileSize);
        BinaryPrimitives.WriteInt32LittleEndian(buf.AsSpan(10), 54);
        BinaryPrimitives.WriteInt32LittleEndian(buf.AsSpan(14), 40);
        BinaryPrimitives.WriteInt32LittleEndian(buf.AsSpan(18), w);
        BinaryPrimitives.WriteInt32LittleEndian(buf.AsSpan(22), h);
        BinaryPrimitives.WriteInt16LittleEndian(buf.AsSpan(26), 1);
        BinaryPrimitives.WriteInt16LittleEndian(buf.AsSpan(28), 24);
        BinaryPrimitives.WriteInt32LittleEndian(buf.AsSpan(34), imageSize);
        BinaryPrimitives.WriteInt32LittleEndian(buf.AsSpan(38), ppm);
        BinaryPrimitives.WriteInt32LittleEndian(buf.AsSpan(42), ppm);

        for (int y = 0; y < h; y++)
        {
            int dstRow = 54 + (h - 1 - y) * rowStride;
            for (int x = 0; x < w; x++)
            {
                var c = opaque.GetPixel(x, y);
                int o = dstRow + x * 3;
                buf[o] = c.Blue;
                buf[o + 1] = c.Green;
                buf[o + 2] = c.Red;
            }
        }
        return buf;
    }

    /// <summary>
    /// LZW-compressed (TIFF tag 259 = 5) little-endian RGBA TIFF with DPI metadata.
    /// </summary>
    private static byte[] EncodeTiffLzw(SKBitmap bitmap, double scale)
    {
        int w = bitmap.Width, h = bitmap.Height;
        var raw = new byte[w * h * 4];
        int p = 0;
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            var c = bitmap.GetPixel(x, y);
            raw[p++] = c.Red;
            raw[p++] = c.Green;
            raw[p++] = c.Blue;
            raw[p++] = c.Alpha;
        }

        var compressed = CompressTiffLzw(raw);
        var dpiNum = (uint)Math.Round(72.0 * scale * 100);
        const uint dpiDen = 100;

        using var ms = new MemoryStream(compressed.Length + 512);
        using var bw = new BinaryWriter(ms);

        bw.Write((byte)'I'); bw.Write((byte)'I');
        bw.Write((ushort)42);
        bw.Write((uint)8);

        const ushort entryCount = 12;
        uint afterIfd = 8u + 2u + entryCount * 12u + 4u;
        uint bitsOffset = afterIfd;
        uint xResOffset = bitsOffset + 8u;
        uint yResOffset = xResOffset + 8u;
        uint pixelOffset = yResOffset + 8u;

        bw.Write(entryCount);
        void WriteTag(ushort tag, ushort type, uint count, uint valueOrOffset)
        {
            bw.Write(tag); bw.Write(type); bw.Write(count); bw.Write(valueOrOffset);
        }

        WriteTag(256, 4, 1, (uint)w);
        WriteTag(257, 4, 1, (uint)h);
        WriteTag(258, 3, 4, bitsOffset);
        WriteTag(259, 3, 1, 5); // Compression = LZW
        WriteTag(262, 3, 1, 2); // RGB
        WriteTag(273, 4, 1, pixelOffset);
        WriteTag(277, 3, 1, 4); // RGBA
        WriteTag(278, 4, 1, (uint)h);
        WriteTag(279, 4, 1, (uint)compressed.Length);
        WriteTag(282, 5, 1, xResOffset);
        WriteTag(283, 5, 1, yResOffset);
        WriteTag(338, 3, 1, 2);
        bw.Write((uint)0);

        bw.Write((ushort)8); bw.Write((ushort)8); bw.Write((ushort)8); bw.Write((ushort)8);
        bw.Write(dpiNum); bw.Write(dpiDen);
        bw.Write(dpiNum); bw.Write(dpiDen);
        bw.Write(compressed);

        return ms.ToArray();
    }

    /// <summary>
    /// Standard TIFF 6.0 MSB-first LZW encoder (Clear=256, EOI=257, early bit-width step at 511/1023/2047).
    /// </summary>
    private static byte[] CompressTiffLzw(byte[] input)
    {
        const int clearCode = 256;
        const int eoiCode = 257;
        using var ms = new MemoryStream(Math.Max(64, input.Length / 2));
        uint bitBuf = 0;
        int bitCount = 0;

        void WriteCode(int code, int width)
        {
            bitBuf = (bitBuf << width) | (uint)code;
            bitCount += width;
            while (bitCount >= 8)
            {
                bitCount -= 8;
                ms.WriteByte((byte)((bitBuf >> bitCount) & 0xFF));
            }
        }

        var dict = new Dictionary<int, int>(4096);
        int nextCode = 258;
        int codeWidth = 9;
        WriteCode(clearCode, codeWidth);

        if (input.Length > 0)
        {
            int prefix = input[0];
            for (int i = 1; i < input.Length; i++)
            {
                int k = input[i];
                int key = (prefix << 8) | k;
                if (dict.TryGetValue(key, out int found))
                {
                    prefix = found;
                }
                else
                {
                    WriteCode(prefix, codeWidth);
                    if (nextCode < 4094)
                    {
                        dict[key] = nextCode++;
                        if (nextCode == 511) codeWidth = 10;
                        else if (nextCode == 1023) codeWidth = 11;
                        else if (nextCode == 2047) codeWidth = 12;
                    }
                    else
                    {
                        WriteCode(clearCode, codeWidth);
                        dict.Clear();
                        nextCode = 258;
                        codeWidth = 9;
                    }
                    prefix = k;
                }
            }
            WriteCode(prefix, codeWidth);
        }

        WriteCode(eoiCode, codeWidth);
        if (bitCount > 0)
            ms.WriteByte((byte)((bitBuf << (8 - bitCount)) & 0xFF));

        return ms.ToArray();
    }

    private static byte[] EncodeGif(SKBitmap bitmap)
    {
        using var opaque = FlattenOnWhite(bitmap);
        int w = opaque.Width, h = opaque.Height;

        var palette = new byte[256 * 3];
        int idx = 0;
        for (int r = 0; r < 6; r++)
        for (int g = 0; g < 6; g++)
        for (int b = 0; b < 6; b++)
        {
            palette[idx * 3] = (byte)(r * 51);
            palette[idx * 3 + 1] = (byte)(g * 51);
            palette[idx * 3 + 2] = (byte)(b * 51);
            idx++;
        }
        for (int i = 0; i < 40; i++)
        {
            var v = (byte)(i * 255 / 39);
            palette[idx * 3] = v;
            palette[idx * 3 + 1] = v;
            palette[idx * 3 + 2] = v;
            idx++;
        }

        var indices = new byte[w * h];
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            var c = opaque.GetPixel(x, y);
            int r = (c.Red * 5 + 127) / 255;
            int g = (c.Green * 5 + 127) / 255;
            int b = (c.Blue * 5 + 127) / 255;
            indices[y * w + x] = (byte)(r * 36 + g * 6 + b);
        }

        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms);
        bw.Write("GIF89a"u8);
        bw.Write((ushort)w);
        bw.Write((ushort)h);
        bw.Write((byte)0xF7);
        bw.Write((byte)0);
        bw.Write((byte)0);
        bw.Write(palette);

        bw.Write((byte)0x2C);
        bw.Write((ushort)0); bw.Write((ushort)0);
        bw.Write((ushort)w); bw.Write((ushort)h);
        bw.Write((byte)0);

        bw.Write((byte)8);
        WriteGifLzw(bw, indices);
        bw.Write((byte)0);
        bw.Write((byte)0x3B);
        return ms.ToArray();
    }

    private static void WriteGifLzw(BinaryWriter bw, byte[] indices)
    {
        const int clearCode = 256;
        const int eoiCode = 257;
        var block = new byte[255];
        int blockLen = 0;
        int bitBuf = 0;
        int bitCount = 0;

        void EmitCode(int code, int bits)
        {
            bitBuf |= code << bitCount;
            bitCount += bits;
            while (bitCount >= 8)
            {
                block[blockLen++] = (byte)(bitBuf & 0xFF);
                bitBuf >>= 8;
                bitCount -= 8;
                if (blockLen == 255)
                {
                    bw.Write((byte)255);
                    bw.Write(block, 0, 255);
                    blockLen = 0;
                }
            }
        }

        var dict = new Dictionary<int, int>(4096);
        int nextCode = 258;
        int codeSize = 9;
        EmitCode(clearCode, codeSize);

        if (indices.Length > 0)
        {
            int prefix = indices[0];
            for (int i = 1; i < indices.Length; i++)
            {
                int k = indices[i];
                int key = (prefix << 8) | k;
                if (dict.TryGetValue(key, out int found))
                {
                    prefix = found;
                }
                else
                {
                    EmitCode(prefix, codeSize);
                    if (nextCode < 4096)
                    {
                        dict[key] = nextCode++;
                        if (nextCode > (1 << codeSize) && codeSize < 12) codeSize++;
                    }
                    else
                    {
                        EmitCode(clearCode, codeSize);
                        dict.Clear();
                        nextCode = 258;
                        codeSize = 9;
                    }
                    prefix = k;
                }
            }
            EmitCode(prefix, codeSize);
        }

        EmitCode(eoiCode, codeSize);
        if (bitCount > 0) block[blockLen++] = (byte)(bitBuf & 0xFF);
        if (blockLen > 0)
        {
            bw.Write((byte)blockLen);
            bw.Write(block, 0, blockLen);
        }
    }

    private static byte[] InjectPngPhysChunk(byte[] png, double dpi)
    {
        if (png.Length < 33) return png;
        uint ppm = (uint)Math.Max(1, Math.Round(dpi / 0.0254));
        var chunk = new byte[4 + 4 + 9 + 4];
        BinaryPrimitives.WriteUInt32BigEndian(chunk.AsSpan(0), 9);
        chunk[4] = (byte)'p'; chunk[5] = (byte)'H'; chunk[6] = (byte)'Y'; chunk[7] = (byte)'s';
        BinaryPrimitives.WriteUInt32BigEndian(chunk.AsSpan(8), ppm);
        BinaryPrimitives.WriteUInt32BigEndian(chunk.AsSpan(12), ppm);
        chunk[16] = 1;
        uint crc = Crc32(chunk.AsSpan(4, 13));
        BinaryPrimitives.WriteUInt32BigEndian(chunk.AsSpan(17), crc);

        var output = new byte[png.Length + chunk.Length];
        Buffer.BlockCopy(png, 0, output, 0, 33);
        Buffer.BlockCopy(chunk, 0, output, 33, chunk.Length);
        Buffer.BlockCopy(png, 33, output, 33 + chunk.Length, png.Length - 33);
        return output;
    }

    private static uint Crc32(ReadOnlySpan<byte> data)
    {
        uint crc = 0xFFFFFFFFu;
        foreach (var b in data)
        {
            crc ^= b;
            for (int k = 0; k < 8; k++)
                crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
        }
        return ~crc;
    }
}

/// <summary>
/// Probes Windows Imaging Component (WIC) for an installed HEIF/HEIC encoder via WinRT BitmapEncoder.
/// Returns null cleanly when Microsoft's HEIF Image Extensions codec is not installed.
/// </summary>
internal static class WicHeifEncoder
{
    public static byte[]? TryEncodeHeic(SKBitmap bitmap, double scale)
    {
        try
        {
            return TryEncodeAsync(bitmap, scale).GetAwaiter().GetResult();
        }
        catch
        {
            return null;
        }
    }

    private static async Task<byte[]?> TryEncodeAsync(SKBitmap bitmap, double scale)
    {
        using var ras = new Windows.Storage.Streams.InMemoryRandomAccessStream();
        var encoder = await Windows.Graphics.Imaging.BitmapEncoder.CreateAsync(
            Windows.Graphics.Imaging.BitmapEncoder.HeifEncoderId, ras);

        int w = bitmap.Width, h = bitmap.Height;
        var bgra = new byte[w * h * 4];
        int o = 0;
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            var c = bitmap.GetPixel(x, y);
            bgra[o++] = c.Blue;
            bgra[o++] = c.Green;
            bgra[o++] = c.Red;
            bgra[o++] = c.Alpha;
        }

        double dpi = 72.0 * (scale > 0 ? scale : 1.0);
        encoder.SetPixelData(
            Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8,
            Windows.Graphics.Imaging.BitmapAlphaMode.Premultiplied,
            (uint)w, (uint)h, dpi, dpi, bgra);
        await encoder.FlushAsync();

        ras.Seek(0);
        var bytes = new byte[ras.Size];
        using var reader = new Windows.Storage.Streams.DataReader(ras.GetInputStreamAt(0));
        await reader.LoadAsync((uint)ras.Size);
        reader.ReadBytes(bytes);
        return bytes;
    }
}
