using System.Buffers.Binary;
using ClipSprite.Platform.Windows.Clipboard;
using SkiaSharp;
using Xunit;

namespace ClipSprite.Platform.Tests.Clipboard;

/// <summary>
/// §5.4: the clipboard image codec turns PNG or DIB into a bounded, re-encoded
/// PNG, and refuses anything that would cost too much before it decodes pixels.
/// </summary>
public sealed class ClipboardImageCodecTests
{
    private static readonly ClipboardImageLimits Default = ClipboardImageLimits.Default;

    [Fact]
    public void DefaultLimitsAreFiftyMebibytesAnd16384Pixels()
    {
        Assert.Equal(52_428_800, Default.MaxBytes);
        Assert.Equal(16_384, Default.MaxSidePx);
        Assert.Equal(64_000_000, ClipboardImageCodec.MaxPixels);
    }

    [Fact]
    public void EmptyPngIsRejectedAsEmpty()
    {
        var result = ClipboardImageCodec.FromPng([], Default);

        Assert.False(result.Ok);
        Assert.Equal("empty", result.SkipReason);
        Assert.Null(result.Png);
    }

    [Fact]
    public void PngIsDecodedAndReencodedAsPng()
    {
        var result = ClipboardImageCodec.FromPng(Png(3, 2), Default);

        Assert.True(result.Ok);
        Assert.Null(result.SkipReason);
        Assert.Equal(3, result.Width);
        Assert.Equal(2, result.Height);
        Assert.NotNull(result.Png);
        Assert.Equal([0x89, 0x50, 0x4E, 0x47], result.Png![..4]);
    }

    [Fact]
    public void PngRecordsTheSourceByteCount()
    {
        var source = Png(2, 2);

        var result = ClipboardImageCodec.FromPng(source, Default);

        Assert.Equal(source.Length, result.SourceBytes);
    }

    [Fact]
    public void PngOverTheByteLimitIsRejectedWithoutDecoding()
    {
        var result = ClipboardImageCodec.FromPng(Png(8, 8), new ClipboardImageLimits(10, 16_384));

        Assert.False(result.Ok);
        Assert.Equal("too-large", result.SkipReason);
    }

    [Fact]
    public void PngWithASideOverTheLimitIsRejected()
    {
        var result = ClipboardImageCodec.FromPng(Png(4, 4), new ClipboardImageLimits(52_428_800, 2));

        Assert.False(result.Ok);
        Assert.Equal("too-large", result.SkipReason);
    }

    [Fact]
    public void GarbageIsRejectedAsUndecodable()
    {
        var result = ClipboardImageCodec.FromPng(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 }, Default);

        Assert.False(result.Ok);
        Assert.Equal("decode-failed", result.SkipReason);
    }

    [Fact]
    public void EmptyDibIsRejectedAsEmpty()
    {
        var result = ClipboardImageCodec.FromDib([], Default);

        Assert.False(result.Ok);
        Assert.Equal("empty", result.SkipReason);
    }

    [Fact]
    public void DibRoundTripsThroughASynthesisedFileHeader()
    {
        var result = ClipboardImageCodec.FromDib(Dib(2, 2), Default);

        Assert.True(result.Ok);
        Assert.Equal(2, result.Width);
        Assert.Equal(2, result.Height);
        Assert.Equal([0x89, 0x50, 0x4E, 0x47], result.Png![..4]);
    }

    [Fact]
    public void TopDownDibUsesTheMagnitudeOfItsHeight()
    {
        var result = ClipboardImageCodec.FromDib(Dib(2, 2, negativeHeight: true), Default);

        Assert.True(result.Ok);
        Assert.Equal(2, result.Width);
        Assert.Equal(2, result.Height);
    }

    [Fact]
    public void DibShorterThanAHeaderIsUndecodable()
    {
        var result = ClipboardImageCodec.FromDib(new byte[20], Default);

        Assert.False(result.Ok);
        Assert.Equal("decode-failed", result.SkipReason);
    }

    [Fact]
    public void DibWithAnImpossibleHeaderSizeIsUndecodable()
    {
        var dib = Dib(2, 2);
        BinaryPrimitives.WriteInt32LittleEndian(dib.AsSpan(0), 8);

        var result = ClipboardImageCodec.FromDib(dib, Default);

        Assert.False(result.Ok);
        Assert.Equal("decode-failed", result.SkipReason);
    }

    [Fact]
    public void DibWithZeroWidthIsRejectedBeforeDecoding()
    {
        var dib = Dib(2, 2);
        BinaryPrimitives.WriteInt32LittleEndian(dib.AsSpan(4), 0);

        var result = ClipboardImageCodec.FromDib(dib, Default);

        Assert.False(result.Ok);
        Assert.Equal("too-many-pixels", result.SkipReason);
    }

    [Fact]
    public void AHeaderBombIsRejectedFromItsHeaderAlone()
    {
        // 100 000 × 100 000 with no pixel data at all: the guard must trip on
        // the header, not after Skia tries to allocate 40 GB.
        var bomb = new byte[40];
        BinaryPrimitives.WriteInt32LittleEndian(bomb.AsSpan(0), 40);
        BinaryPrimitives.WriteInt32LittleEndian(bomb.AsSpan(4), 100_000);
        BinaryPrimitives.WriteInt32LittleEndian(bomb.AsSpan(8), 100_000);
        BinaryPrimitives.WriteInt16LittleEndian(bomb.AsSpan(12), 1);
        BinaryPrimitives.WriteInt16LittleEndian(bomb.AsSpan(14), 32);

        var result = ClipboardImageCodec.FromDib(bomb, Default);

        Assert.False(result.Ok);
        Assert.Equal("too-many-pixels", result.SkipReason);
        Assert.Null(result.Png);
    }

    [Fact]
    public void DibOverTheByteLimitIsRejectedWithoutDecoding()
    {
        var result = ClipboardImageCodec.FromDib(Dib(4, 4), new ClipboardImageLimits(10, 16_384));

        Assert.False(result.Ok);
        Assert.Equal("too-large", result.SkipReason);
    }

    [Fact]
    public void TwentyFourBitDibDecodes()
    {
        var result = ClipboardImageCodec.FromDib(Dib24(2, 2), Default);

        Assert.True(result.Ok);
        Assert.Equal(2, result.Width);
    }

    private static byte[] Png(int width, int height)
    {
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(SKColors.CornflowerBlue);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private static byte[] Dib(int width, int height, bool negativeHeight = false)
    {
        const int HeaderBytes = 40;
        var stride = width * 4;
        var bytes = new byte[HeaderBytes + (stride * height)];

        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(0), HeaderBytes);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(4), width);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(8), negativeHeight ? -height : height);
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(12), 1);
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(14), 32);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(16), 0);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(20), stride * height);

        for (var index = HeaderBytes; index < bytes.Length; index += 4)
        {
            bytes[index] = 0x20;
            bytes[index + 1] = 0x80;
            bytes[index + 2] = 0xE0;
            bytes[index + 3] = 0xFF;
        }

        return bytes;
    }

    private static byte[] Dib24(int width, int height)
    {
        const int HeaderBytes = 40;
        var stride = ((width * 3) + 3) & ~3;
        var bytes = new byte[HeaderBytes + (stride * height)];

        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(0), HeaderBytes);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(4), width);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(8), height);
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(12), 1);
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(14), 24);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(20), stride * height);

        for (var index = HeaderBytes; index < bytes.Length; index++)
        {
            bytes[index] = (byte)(index % 200);
        }

        return bytes;
    }
}
