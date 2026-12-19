using System.Buffers.Binary;
using SkiaSharp;

namespace ClipSprite.Platform.Windows.Clipboard;

/// <summary>
/// Builds the <c>CF_DIBV5</c> / <c>CF_DIB</c> payload of an image write (task book §2.7).
/// </summary>
/// <remarks>
/// A program that only understands <c>CF_DIB</c> (Paint, older Office builds) cannot
/// read the registered <c>PNG</c> format, which is why the image has to be published
/// in a device-independent bitmap as well. The DIB is decoded from the very PNG the
/// store holds instead of from a second render, so both blocks cannot drift apart.
///
/// The layout is fixed by the task book: a 124-byte <c>BITMAPV5HEADER</c>,
/// 32 bpp BGRA, <c>BI_BITFIELDS</c>, a positive <c>biHeight</c> (bottom-up rows) and
/// a stride of <c>width * 4</c> - 32 bpp needs no padding.
/// </remarks>
public static class ClipboardDibWriter
{
    /// <summary>Size of <c>BITMAPV5HEADER</c>; the DIB carries no BITMAPFILEHEADER.</summary>
    public const int BitmapV5HeaderSize = 124;

    /// <summary><c>BI_BITFIELDS</c>: the channel masks live in the header.</summary>
    public const int BiBitFields = 3;

    /// <summary><c>LCS_sRGB</c>: the pixel values are sRGB, no colour profile follows.</summary>
    public const uint LcsSrgb = 0x73524742;

    /// <summary><c>LCS_GM_IMAGES</c>: the default intent for photographs.</summary>
    public const uint LcsGmImages = 4;

    /// <summary>Bytes per pixel of the DIB this writer produces.</summary>
    public const int BytesPerPixel = 4;

    /// <summary>
    /// Decodes <paramref name="png"/> and returns a bottom-up 32 bpp BGRA DIB, or
    /// null when the bytes are not a decodable image within the read limits.
    /// </summary>
    public static byte[]? FromPng(ReadOnlySpan<byte> png)
    {
        if (png.IsEmpty)
        {
            return null;
        }

        using var data = SKData.CreateCopy(png.ToArray());
        using var codec = SKCodec.Create(data);
        if (codec is null)
        {
            return null;
        }

        var width = codec.Info.Width;
        var height = codec.Info.Height;
        if (width <= 0 || height <= 0 || (long)width * height > ClipboardImageCodec.MaxPixels)
        {
            return null;
        }

        // Unpremultiplied BGRA is what a DIB consumer expects: GDI blends nothing
        // and reads the channels as stored.
        var info = new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Unpremul);
        using var bitmap = new SKBitmap(info);
        var result = codec.GetPixels(info, bitmap.GetPixels());
        if (result != SKCodecResult.Success && result != SKCodecResult.IncompleteInput)
        {
            return null;
        }

        var stride = width * BytesPerPixel;
        var pixels = stride * height;
        var buffer = new byte[BitmapV5HeaderSize + pixels];

        WriteHeader(buffer.AsSpan(0, BitmapV5HeaderSize), width, height, pixels);

        var source = bitmap.GetPixels();
        var target = BitmapV5HeaderSize;
        for (var row = 0; row < height; row++)
        {
            // A positive biHeight means the first row in the block is the bottom
            // one, so the source rows are copied in reverse.
            var sourceRow = source + ((long)(height - 1 - row) * bitmap.RowBytes);
            var copy = stride;
            unsafe
            {
                new ReadOnlySpan<byte>((void*)sourceRow, copy).CopyTo(buffer.AsSpan(target, copy));
            }

            target += stride;
        }

        return buffer;
    }

    private static void WriteHeader(Span<byte> header, int width, int height, int pixelBytes)
    {
        BinaryPrimitives.WriteInt32LittleEndian(header[0..4], BitmapV5HeaderSize);
        BinaryPrimitives.WriteInt32LittleEndian(header[4..8], width);
        BinaryPrimitives.WriteInt32LittleEndian(header[8..12], height);
        BinaryPrimitives.WriteInt16LittleEndian(header[12..14], 1);
        BinaryPrimitives.WriteInt16LittleEndian(header[14..16], 32);
        BinaryPrimitives.WriteInt32LittleEndian(header[16..20], BiBitFields);
        BinaryPrimitives.WriteInt32LittleEndian(header[20..24], pixelBytes);
        BinaryPrimitives.WriteInt32LittleEndian(header[24..28], 0);
        BinaryPrimitives.WriteInt32LittleEndian(header[28..32], 0);
        BinaryPrimitives.WriteInt32LittleEndian(header[32..36], 0);
        BinaryPrimitives.WriteInt32LittleEndian(header[36..40], 0);

        // Channel masks: the usual BGRA byte order of a 32 bpp DIB.
        BinaryPrimitives.WriteUInt32LittleEndian(header[40..44], 0x00FF0000);
        BinaryPrimitives.WriteUInt32LittleEndian(header[44..48], 0x0000FF00);
        BinaryPrimitives.WriteUInt32LittleEndian(header[48..52], 0x000000FF);
        BinaryPrimitives.WriteUInt32LittleEndian(header[52..56], 0xFF000000);
        BinaryPrimitives.WriteUInt32LittleEndian(header[56..60], LcsSrgb);

        // Endpoints (36 bytes), gamma (12 bytes) and the profile fields stay zero:
        // sRGB needs no explicit endpoint table.
        BinaryPrimitives.WriteUInt32LittleEndian(header[108..112], LcsGmImages);
    }
}
