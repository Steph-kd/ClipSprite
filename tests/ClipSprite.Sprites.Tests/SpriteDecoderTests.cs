using Xunit;

namespace ClipSprite.Sprites.Tests;

public sealed class SpriteDecoderTests
{
    [Fact]
    public void Png_DecodesToSinglePremultipliedFrame()
    {
        var sprite = SpriteDecoder.Decode(TestAssets.CreatePng());

        Assert.Equal(SpriteFormat.Png, sprite.Kind);
        Assert.Single(sprite.Frames);
        Assert.Equal(64, sprite.Width);
        Assert.Equal(64, sprite.Height);
        Assert.False(sprite.IsAnimated);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(63, 0)]
    [InlineData(0, 63)]
    [InlineData(63, 63)]
    public void Png_CornersAreFullyTransparent(int x, int y)
    {
        var sprite = SpriteDecoder.Decode(TestAssets.CreatePng());
        var (b, g, r, a) = PixelAt(sprite.Frames[0], x, y);

        Assert.Equal(0, a);
        Assert.Equal(0, r);
        Assert.Equal(0, g);
        Assert.Equal(0, b);
    }

    [Fact]
    public void Png_CentreIsOpaqueRed()
    {
        var sprite = SpriteDecoder.Decode(TestAssets.CreatePng());
        var (b, g, r, a) = PixelAt(sprite.Frames[0], 32, 32);

        Assert.Equal(255, a);
        Assert.Equal(255, r);
        Assert.Equal(0, g);
        Assert.Equal(0, b);
    }

    [Fact]
    public void Png_HashIsLowercaseHexAndStable()
    {
        var bytes = TestAssets.CreatePng();
        var first = SpriteDecoder.Decode(bytes);
        var second = SpriteDecoder.Decode(bytes);

        Assert.Equal(64, first.ContentHash.Length);
        Assert.Equal(first.ContentHash, first.ContentHash.ToLowerInvariant());
        Assert.Equal(first.ContentHash, second.ContentHash);
    }

    [Fact]
    public void DifferentContentProducesDifferentHash()
    {
        var png = SpriteDecoder.Decode(TestAssets.CreatePng());
        var webp = SpriteDecoder.Decode(TestAssets.CreateWebp());

        Assert.NotEqual(png.ContentHash, webp.ContentHash);
    }

    [Fact]
    public void Webp_Decodes()
    {
        var sprite = SpriteDecoder.Decode(TestAssets.CreateWebp());

        Assert.Equal(SpriteFormat.Webp, sprite.Kind);
        Assert.Single(sprite.Frames);
        Assert.True(PixelAt(sprite.Frames[0], 32, 32).A > 200);
    }

    [Fact]
    public void Bmp_DecodesOpaqueBecause24BitHasNoAlpha()
    {
        var sprite = SpriteDecoder.Decode(TestAssets.CreateBmp());

        Assert.Equal(SpriteFormat.Bmp, sprite.Kind);
        Assert.Single(sprite.Frames);
        Assert.Equal(8, sprite.Width);

        foreach (var (x, y) in new[] { (0, 0), (7, 7), (3, 3) })
        {
            Assert.Equal(255, PixelAt(sprite.Frames[0], x, y).A);
        }
    }

    [Fact]
    public void AnimatedGif_DecodesThreeFramesWithPerFrameDurations()
    {
        var sprite = SpriteDecoder.Decode(TestAssets.CreateAnimatedGif());

        Assert.Equal(SpriteFormat.Gif, sprite.Kind);
        Assert.Equal(3, sprite.Frames.Count);
        Assert.True(sprite.IsAnimated);

        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(TestAssets.GifFrameDelaysMs[i], (int)sprite.Frames[i].Duration.TotalMilliseconds);
        }
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(7, 0)]
    [InlineData(0, 7)]
    [InlineData(7, 7)]
    public void AnimatedGif_CornersAreTransparentOnEveryFrame(int x, int y)
    {
        var sprite = SpriteDecoder.Decode(TestAssets.CreateAnimatedGif());

        foreach (var frame in sprite.Frames)
        {
            Assert.Equal(0, PixelAt(frame, x, y).A);
        }
    }

    [Fact]
    public void AnimatedGif_KeepsTheLoopForeverSentinel()
    {
        var sprite = SpriteDecoder.Decode(TestAssets.CreateAnimatedGif());

        // The NETSCAPE block says loop count 0, i.e. never stop; the decoder
        // must surface that as a negative count rather than folding it to 0,
        // because "loops forever" and "plays once" drive different behaviour.
        Assert.True(sprite.RepetitionCount < 0, $"expected a negative repetition count, got {sprite.RepetitionCount}.");
        Assert.True(sprite.LoopsForever);
    }

    [Fact]
    public void EveryFrameBufferMatchesItsGeometry()
    {
        var sprite = SpriteDecoder.Decode(TestAssets.CreateAnimatedGif());

        foreach (var frame in sprite.Frames)
        {
            Assert.True(frame.IsConsistent);
            Assert.Equal(frame.Width * 4 * frame.Height, frame.BgraPremultiplied.Length);
        }
    }

    [Fact]
    public void ColourChannelsNeverExceedAlphaAfterPremultiplication()
    {
        var sprite = SpriteDecoder.Decode(TestAssets.CreatePng());

        foreach (var frame in sprite.Frames)
        {
            for (var i = 0; i < frame.BgraPremultiplied.Length; i += 4)
            {
                var alpha = frame.BgraPremultiplied[i + 3];
                for (var channel = 0; channel < 3; channel++)
                {
                    var value = frame.BgraPremultiplied[i + channel];
                    Assert.True(
                        value <= alpha,
                        $"premultiplied channel {channel} = {value} exceeds alpha {alpha} at byte {i}.");
                }
            }
        }
    }

    [Fact]
    public void EmptyPayloadIsRejected()
    {
        var error = Assert.Throws<SpriteDecodeException>(() => SpriteDecoder.Decode(ReadOnlySpan<byte>.Empty));
        Assert.Contains("empty", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void PayloadOverTheByteLimitIsRejected()
    {
        var bytes = TestAssets.CreatePng();

        Assert.Throws<SpriteDecodeException>(() => SpriteDecoder.Decode(bytes, maxBytes: bytes.Length - 1));
    }

    [Fact]
    public void PayloadOverTheSideLimitIsRejected()
    {
        Assert.Throws<SpriteDecodeException>(() => SpriteDecoder.Decode(TestAssets.CreatePng(64), maxSidePx: 32));
    }

    [Fact]
    public void NonImageBytesAreRejected()
    {
        var junk = "this is not an image"u8.ToArray();

        Assert.Throws<SpriteDecodeException>(() => SpriteDecoder.Decode(junk));
    }

    [Fact]
    public void DecodingIsDeterministic()
    {
        var bytes = TestAssets.CreateAnimatedGif();
        var first = SpriteDecoder.Decode(bytes);
        var second = SpriteDecoder.Decode(bytes);

        Assert.Equal(first.Frames.Count, second.Frames.Count);
        for (var i = 0; i < first.Frames.Count; i++)
        {
            Assert.Equal(first.Frames[i].BgraPremultiplied, second.Frames[i].BgraPremultiplied);
            Assert.Equal(first.Frames[i].Duration, second.Frames[i].Duration);
        }
    }

    private static (byte B, byte G, byte R, byte A) PixelAt(SpriteFrame frame, int x, int y)
    {
        var offset = (y * frame.Stride) + (x * 4);
        return (
            frame.BgraPremultiplied[offset],
            frame.BgraPremultiplied[offset + 1],
            frame.BgraPremultiplied[offset + 2],
            frame.BgraPremultiplied[offset + 3]);
    }
}
