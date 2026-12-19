using SkiaSharp;
using Xunit;

namespace ClipSprite.Sprites.Tests;

/// <summary>M2-4B §6.3: the picker decodes a 32 px thumbnail on demand and remembers it.</summary>
public sealed class SpriteThumbnailCacheTests
{
    [Fact]
    public void Get_builtIn_returnsNull_andCachesNothing()
    {
        var cache = new SpriteThumbnailCache();
        var builtIn = SpriteCatalog.BuiltInEmoji[0];

        var png = cache.Get(builtIn);

        Assert.Null(png);
        Assert.Equal(0, cache.Count);
        Assert.Equal(0, cache.Misses);
    }

    [Fact]
    public void Get_custom_returnsA32PixelPng()
    {
        using var scratch = TempDirectory.Create();
        var sprite = Import(scratch);
        var cache = new SpriteThumbnailCache();

        var png = cache.Get(sprite);

        Assert.NotNull(png);
        using var bitmap = SKBitmap.Decode(png);
        Assert.NotNull(bitmap);
        Assert.Equal(32, bitmap!.Width);
        Assert.Equal(32, bitmap.Height);
    }

    [Fact]
    public void TheSecondRead_isAHit()
    {
        using var scratch = TempDirectory.Create();
        var sprite = Import(scratch);
        var cache = new SpriteThumbnailCache();

        var first = cache.Get(sprite);
        var second = cache.Get(sprite);

        Assert.Same(first, second);
        Assert.Equal(1, cache.Misses);
        Assert.Equal(1, cache.Hits);
    }

    [Fact]
    public void Clear_forgetsThePicturesAndTheCounters()
    {
        using var scratch = TempDirectory.Create();
        var sprite = Import(scratch);
        var cache = new SpriteThumbnailCache();
        cache.Get(sprite);
        cache.Get(sprite);

        cache.Clear();

        Assert.Equal(0, cache.Count);
        Assert.Equal(0, cache.Hits);
        Assert.Equal(0, cache.Misses);
    }

    private static SpriteDefinition Import(TempDirectory scratch)
    {
        var path = Path.Combine(scratch.Path, "thumb.png");
        File.WriteAllBytes(path, TestAssets.CreatePng());
        var result = new CustomSpriteStore().Import(path, scratch.Path);
        Assert.True(result.IsAccepted, result.Reason);
        return result.Sprite!;
    }
}
