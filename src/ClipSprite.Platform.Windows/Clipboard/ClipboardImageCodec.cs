using System.Buffers.Binary;
using SkiaSharp;

namespace ClipSprite.Platform.Windows.Clipboard;

/// <summary>What an image read may cost (task book §5.4).</summary>
/// <param name="MaxBytes">Largest PNG the store will keep, and largest source the read accepts.</param>
/// <param name="MaxSidePx">Largest width or height the read accepts.</param>
public readonly record struct ClipboardImageLimits(int MaxBytes, int MaxSidePx)
{
    /// <summary>50 MiB and 16384 px, matching <c>CaptureOptions.MaxItemBytes</c>.</summary>
    public static ClipboardImageLimits Default { get; } = new(52_428_800, 16_384);
}

/// <summary>The outcome of decoding one clipboard image.</summary>
/// <param name="Ok">True when <paramref name="Png"/> holds a re-encoded PNG.</param>
/// <param name="Png">Always PNG, never the source DIB: the store keeps one format.</param>
/// <param name="Width">Decoded width in pixels; 0 when not decoded.</param>
/// <param name="Height">Decoded height in pixels; 0 when not decoded.</param>
/// <param name="SourceBytes">Size of the bytes read off the clipboard, before decoding.</param>
/// <param name="SkipReason">null on success, else one of too-large / too-many-pixels / decode-failed / empty.</param>
public readonly record struct ClipboardImageResult(
    bool Ok,
    byte[]? Png,
    int Width,
    int Height,
    long SourceBytes,
    string? SkipReason);

/// <summary>
/// Turns clipboard image formats into a bounded PNG (task book §5.4).
/// </summary>
/// <remarks>
/// A DIB arrives without the 14-byte BITMAPFILEHEADER that the decoder needs,
/// so <see cref="FromDib"/> synthesises one before decoding; the pixel offset
/// depends on the header size, the bit count and the colour table, which is why
/// it is computed rather than assumed.
///
/// The size checks run on header fields before any pixels are decoded: a
/// malicious header could otherwise ask Skia to allocate gigabytes.
/// </remarks>
public static class ClipboardImageCodec
{
    /// <summary>The 64 MP header-bomb threshold from §5.4.</summary>
    public const long MaxPixels = 64_000_000;

    /// <summary>Size of BITMAPFILEHEADER, which a clipboard DIB omits.</summary>
    public const int BitmapFileHeaderSize = 14;

    /// <summary>Smallest BITMAPINFOHEADER the reader will accept.</summary>
    public const int MinimumDibHeaderSize = 40;

    private const int BI_BITFIELDS = 3;

    public static ClipboardImageResult FromPng(ReadOnlySpan<byte> png, ClipboardImageLimits limits)
    {
        if (png.Length == 0)
        {
            return Skip(0, "empty");
        }

        if (png.Length > limits.MaxBytes)
        {
            return Skip(png.Length, "too-large");
        }

        return Decode(png.ToArray(), png.Length, limits);
    }

    public static ClipboardImageResult FromDib(ReadOnlySpan<byte> dib, ClipboardImageLimits limits)
    {
        if (dib.Length == 0)
        {
            return Skip(0, "empty");
        }

        if (dib.Length > limits.MaxBytes)
        {
            return Skip(dib.Length, "too-large");
        }

        if (dib.Length < MinimumDibHeaderSize)
        {
            return Skip(dib.Length, "decode-failed");
        }

        var headerSize = BinaryPrimitives.ReadInt32LittleEndian(dib[..4]);
        if (headerSize < MinimumDibHeaderSize || headerSize > dib.Length)
        {
            return Skip(dib.Length, "decode-failed");
        }

        var width = BinaryPrimitives.ReadInt32LittleEndian(dib.Slice(4, 4));
        var height = BinaryPrimitives.ReadInt32LittleEndian(dib.Slice(8, 4));
        // A negative height means a top-down DIB; the magnitude is the height.
        if (width <= 0 || height == 0 || (long)width * Math.Abs((long)height) > MaxPixels)
        {
            return Skip(dib.Length, "too-many-pixels");
        }

        var file = new byte[BitmapFileHeaderSize + dib.Length];
        var span = file.AsSpan();
        span[0] = (byte)'B';
        span[1] = (byte)'M';
        BinaryPrimitives.WriteInt32LittleEndian(span[2..6], file.Length);
        BinaryPrimitives.WriteInt32LittleEndian(span[10..14], BitmapFileHeaderSize + PixelOffset(dib, headerSize));
        dib.CopyTo(span[BitmapFileHeaderSize..]);

        return Decode(file, dib.Length, limits);
    }

    /// <summary>
    /// Offset of the pixel array inside the DIB, relative to the DIB's start.
    /// </summary>
    /// <remarks>
    /// Colour tables follow the header: 4 bytes per entry for indexed images,
    /// and three colour masks (12 bytes) for a 40-byte header using BI_BITFIELDS.
    /// A V4/V5 header carries its masks inside the header, so it adds nothing.
    /// </remarks>
    private static int PixelOffset(ReadOnlySpan<byte> dib, int headerSize)
    {
        var bitCount = BinaryPrimitives.ReadInt16LittleEndian(dib.Slice(14, 2));
        var compression = BinaryPrimitives.ReadInt32LittleEndian(dib.Slice(16, 4));
        var coloursUsed = headerSize >= 36 ? BinaryPrimitives.ReadInt32LittleEndian(dib.Slice(32, 4)) : 0;

        if (bitCount <= 8)
        {
            var entries = coloursUsed > 0 ? coloursUsed : 1 << bitCount;
            return headerSize + (entries * 4);
        }

        if (compression == BI_BITFIELDS && headerSize == MinimumDibHeaderSize)
        {
            return headerSize + 12;
        }

        return headerSize;
    }

    private static ClipboardImageResult Decode(byte[] encoded, long sourceBytes, ClipboardImageLimits limits)
    {
        using var data = SKData.CreateCopy(encoded);
        using var codec = SKCodec.Create(data);
        if (codec is null)
        {
            return Skip(sourceBytes, "decode-failed");
        }

        var info = codec.Info;
        if (info.Width <= 0 || info.Height <= 0 || (long)info.Width * info.Height > MaxPixels)
        {
            return Skip(sourceBytes, "too-many-pixels");
        }

        if (info.Width > limits.MaxSidePx || info.Height > limits.MaxSidePx)
        {
            return Skip(sourceBytes, "too-large");
        }

        using var bitmap = SKBitmap.Decode(codec);
        if (bitmap is null || bitmap.Width <= 0 || bitmap.Height <= 0)
        {
            return Skip(sourceBytes, "decode-failed");
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var output = image.Encode(SKEncodedImageFormat.Png, 100);
        if (output is null || output.Size == 0)
        {
            return Skip(sourceBytes, "decode-failed");
        }

        if (output.Size > limits.MaxBytes)
        {
            return Skip(sourceBytes, "too-large");
        }

        return new ClipboardImageResult(true, output.ToArray(), bitmap.Width, bitmap.Height, sourceBytes, null);
    }

    private static ClipboardImageResult Skip(long sourceBytes, string reason)
        => new(false, null, 0, 0, sourceBytes, reason);
}
