using ClipSprite.Sprites.Render;
using SkiaSharp;
using Xunit;

namespace ClipSprite.Sprites.Tests;

/// <summary>§5.5: a 96 px PNG, or nothing at all.</summary>
public sealed class ThumbnailFactoryTests
{
    [Fact]
    public void MaxSideIs96()
    {
        Assert.Equal(96, ThumbnailFactory.MaxSidePx);
    }

    [Fact]
    public void EmptyInputReturnsNull()
    {
        Assert.Null(ThumbnailFactory.Create([]));
    }

    [Fact]
    public void GarbageReturnsNull()
    {
        Assert.Null(ThumbnailFactory.Create([1, 2, 3, 4, 5, 6, 7, 8, 9]));
    }

    [Fact]
    public void OutputIsPng()
    {
        var thumbnail = ThumbnailFactory.Create(Png(64, 64));

        Assert.NotNull(thumbnail);
        Assert.Equal([0x89, 0x50, 0x4E, 0x47], thumbnail![..4]);
    }

    [Theory]
    [InlineData(64, 64, 96, 96)]
    [InlineData(192, 96, 96, 48)]
    [InlineData(96, 192, 48, 96)]
    [InlineData(384, 96, 96, 24)]
    [InlineData(1, 1, 96, 96)]
    [InlineData(300, 120, 96, 38)]
    public void LongestSideBecomes96(int width, int height, int expectedWidth, int expectedHeight)
    {
        var thumbnail = ThumbnailFactory.Create(Png(width, height));

        Assert.NotNull(thumbnail);
        using var decoded = SKBitmap.Decode(thumbnail!);
        Assert.Equal(expectedWidth, decoded.Width);
        Assert.Equal(expectedHeight, decoded.Height);
    }

    [Fact]
    public void ATinyImageIsNeverZeroPixels()
    {
        var thumbnail = ThumbnailFactory.Create(Png(1, 400));

        Assert.NotNull(thumbnail);
        using var decoded = SKBitmap.Decode(thumbnail!);
        Assert.True(decoded.Width >= 1);
        Assert.Equal(96, decoded.Height);
    }

    [Fact]
    public void TransparencyIsKept()
    {
        var thumbnail = ThumbnailFactory.Create(Png(8, 8, clear: true));

        Assert.NotNull(thumbnail);
        using var decoded = SKBitmap.Decode(thumbnail!);
        Assert.Equal(0, decoded.GetPixel(0, 0).Alpha);
    }

    [Fact]
    public void OpaquePixelsStayOpaque()
    {
        var thumbnail = ThumbnailFactory.Create(Png(8, 8));

        Assert.NotNull(thumbnail);
        using var decoded = SKBitmap.Decode(thumbnail!);
        Assert.Equal(255, decoded.GetPixel(0, 0).Alpha);
    }

    [Fact]
    public void ADecodedThumbnailIsCheapToEncodeAgain()
    {
        // The popup loads these on the UI thread; a 96 px PNG must stay small.
        var thumbnail = ThumbnailFactory.Create(Png(4000, 3000));

        Assert.NotNull(thumbnail);
        Assert.True(thumbnail!.Length < 100_000, "thumbnail was " + thumbnail.Length + " bytes");
    }

    private static byte[] Png(int width, int height, bool clear = false)
    {
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(clear ? SKColors.Transparent : SKColors.OrangeRed);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }
}
