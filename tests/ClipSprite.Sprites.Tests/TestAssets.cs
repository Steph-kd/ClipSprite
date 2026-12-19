using SkiaSharp;

namespace ClipSprite.Sprites.Tests;

/// <summary>
/// Builds every test image in code.
/// </summary>
/// <remarks>
/// No image file is checked in and none is downloaded. A binary fixture in the
/// repository is opaque in review (nobody can see what changed when it changes)
/// and, for emoji or icon sets, drags in someone else's licence. PNG/WebP are
/// produced by the same SkiaSharp build the decoder uses; BMP and the animated
/// GIF are written byte by byte below, so the animated-GIF case does not
/// secretly depend on a third-party encoder agreeing with our decoder.
/// </remarks>
internal static class TestAssets
{
    /// <summary>
    /// A PNG with a fully transparent background and an opaque red disc in the
    /// middle, so corner alpha and centre alpha differ.
    /// </summary>
    public static byte[] CreatePng(int size = 64)
    {
        using var bitmap = new SKBitmap(size, size, SKColorType.Bgra8888, SKAlphaType.Premul);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.Transparent);
            using var paint = new SKPaint { Color = SKColors.Red, IsAntialias = true };
            canvas.DrawCircle(size / 2f, size / 2f, size / 4f, paint);
        }

        return Encode(bitmap, SKEncodedImageFormat.Png, 100);
    }

    /// <summary>The same picture as <see cref="CreatePng"/>, encoded as WebP.</summary>
    public static byte[] CreateWebp(int size = 64)
    {
        using var bitmap = new SKBitmap(size, size, SKColorType.Bgra8888, SKAlphaType.Premul);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.Transparent);
            using var paint = new SKPaint { Color = SKColors.Lime, IsAntialias = true };
            canvas.DrawCircle(size / 2f, size / 2f, size / 4f, paint);
        }

        return Encode(bitmap, SKEncodedImageFormat.Webp, 90);
    }

    /// <summary>
    /// A PNG with no transparency at all: every pixel is opaque green (task
    /// M2-4I J-5, the "no-alpha" import case).
    /// </summary>
    public static byte[] CreateOpaquePng(int size = 64)
    {
        using var bitmap = new SKBitmap(size, size, SKColorType.Bgra8888, SKAlphaType.Premul);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.Green);
        }

        return Encode(bitmap, SKEncodedImageFormat.Png, 100);
    }

    /// <summary>
    /// A 24-bit bottom-up BMP filled with solid blue.
    /// </summary>
    /// <remarks>
    /// Hand-written because SkiaSharp encodes PNG/JPEG/WebP only - asking it for
    /// BMP returns no data, which would have looked like a decoder bug. 24-bit
    /// BMP has no alpha channel at all, so every decoded pixel must come back
    /// fully opaque; that is the point of this fixture.
    /// </remarks>
    public static byte[] CreateBmp(int width = 8, int height = 8)
    {
        var rowStride = ((width * 3) + 3) & ~3;
        var pixelBytes = rowStride * height;
        var fileSize = 14 + 40 + pixelBytes;
        var bytes = new byte[fileSize];

        bytes[0] = (byte)'B';
        bytes[1] = (byte)'M';
        WriteUInt32LittleEndian(bytes, 2, (uint)fileSize);
        WriteUInt32LittleEndian(bytes, 10, 54u);
        WriteUInt32LittleEndian(bytes, 14, 40u);
        WriteInt32LittleEndian(bytes, 18, width);
        WriteInt32LittleEndian(bytes, 22, height);
        bytes[26] = 1;
        bytes[28] = 24;
        WriteUInt32LittleEndian(bytes, 34, (uint)pixelBytes);
        WriteInt32LittleEndian(bytes, 38, 2835);
        WriteInt32LittleEndian(bytes, 42, 2835);

        for (var y = 0; y < height; y++)
        {
            var row = 54 + (y * rowStride);
            for (var x = 0; x < width; x++)
            {
                var at = row + (x * 3);
                bytes[at] = 0xFF;      // blue
                bytes[at + 1] = 0x00;  // green
                bytes[at + 2] = 0x00;  // red
            }
        }

        return bytes;
    }

    /// <summary>Frame delays of <see cref="CreateAnimatedGif"/>, in milliseconds.</summary>
    public static readonly int[] GifFrameDelaysMs = [100, 200, 300];

    /// <summary>
    /// A hand-built animated GIF89a: 8x8, three frames, 100/200/300 ms,
    /// NETSCAPE loop count 0 (forever), transparent background index.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Written out byte by byte rather than encoded, because the animated-GIF
    /// decode path is exactly what is under test: using an encoder to produce
    /// the fixture would let an encoder/decoder pair that share a bug agree with
    /// each other while both disagree with the format.
    /// </para>
    /// <para>
    /// The LZW stream uses the "clear before every pixel" form: after a clear
    /// code the dictionary is empty, so the code width stays at its initial
    /// three bits for the whole frame. That keeps this encoder short enough to
    /// check by eye while remaining a valid LZW stream.
    /// </para>
    /// </remarks>
    public static byte[] CreateAnimatedGif()
    {
        const int size = 8;
        var bytes = new List<byte>(256);

        bytes.AddRange("GIF89a"u8.ToArray());

        // Logical screen descriptor: 8x8, global colour table present, 2 entries.
        AddUInt16(bytes, size);
        AddUInt16(bytes, size);
        bytes.Add(0x80);
        bytes.Add(0x00);
        bytes.Add(0x00);

        // Global colour table: 0 = transparent black, 1 = opaque red.
        bytes.AddRange([0x00, 0x00, 0x00]);
        bytes.AddRange([0xFF, 0x00, 0x00]);

        // NETSCAPE2.0 application extension, loop count 0 = loop forever.
        bytes.AddRange([0x21, 0xFF, 0x0B]);
        bytes.AddRange("NETSCAPE2.0"u8.ToArray());
        bytes.AddRange([0x03, 0x01, 0x00, 0x00, 0x00]);

        for (var frame = 0; frame < GifFrameDelaysMs.Length; frame++)
        {
            // Graphic control extension: disposal = 1 (leave in place),
            // transparency on, transparent index 0, delay in 1/100 s.
            bytes.AddRange([0x21, 0xF9, 0x04, 0x05]);
            AddUInt16(bytes, GifFrameDelaysMs[frame] / 10);
            bytes.Add(0x00);
            bytes.Add(0x00);

            // Image descriptor covering the whole logical screen.
            bytes.Add(0x2C);
            AddUInt16(bytes, 0);
            AddUInt16(bytes, 0);
            AddUInt16(bytes, size);
            AddUInt16(bytes, size);
            bytes.Add(0x00);

            bytes.Add(0x02);   // LZW minimum code size
            var lzw = BuildClearEveryPixelLzw(size, frame);
            bytes.Add((byte)lzw.Length);
            bytes.AddRange(lzw);
            bytes.Add(0x00);   // block terminator
        }

        bytes.Add(0x3B);       // trailer
        return [.. bytes];
    }

    private static byte[] BuildClearEveryPixelLzw(int size, int frame)
    {
        const int ClearCode = 4;
        const int EndOfInformation = 5;

        var codes = new List<int>(1 + (size * size * 2) + 1) { ClearCode };
        for (var pixel = 0; pixel < size * size; pixel++)
        {
            codes.Add(ClearCode);

            // Two interior pixels per frame, never a corner, so the corner
            // alpha assertion stays meaningful on every frame.
            var lit = pixel == 9 + frame || pixel == 17 + frame;
            codes.Add(lit ? 1 : 0);
        }

        codes.Add(EndOfInformation);

        var packed = new byte[(codes.Count * 3 + 7) / 8];
        var bit = 0;
        foreach (var code in codes)
        {
            for (var b = 0; b < 3; b++, bit++)
            {
                if ((code & (1 << b)) != 0)
                {
                    packed[bit >> 3] |= (byte)(1 << (bit & 7));
                }
            }
        }

        return packed;
    }

    /// <summary>Decodes an image through SkiaSharp to a PNG byte array.</summary>
    private static byte[] Encode(SKBitmap bitmap, SKEncodedImageFormat format, int quality)
    {
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(format, quality)
            ?? throw new InvalidOperationException($"SkiaSharp refused to encode {format}.");
        return data.ToArray();
    }

    private static void AddUInt16(List<byte> target, int value)
    {
        target.Add((byte)(value & 0xFF));
        target.Add((byte)((value >> 8) & 0xFF));
    }

    private static void WriteUInt32LittleEndian(byte[] target, int offset, uint value)
    {
        target[offset] = (byte)(value & 0xFF);
        target[offset + 1] = (byte)((value >> 8) & 0xFF);
        target[offset + 2] = (byte)((value >> 16) & 0xFF);
        target[offset + 3] = (byte)((value >> 24) & 0xFF);
    }

    private static void WriteInt32LittleEndian(byte[] target, int offset, int value) =>
        WriteUInt32LittleEndian(target, offset, (uint)value);
}
