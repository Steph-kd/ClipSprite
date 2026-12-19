using ClipSprite.Sprites;
using ClipSprite.Sprites.Render;
using Xunit;

namespace ClipSprite.Sprites.Tests.Render;

/// <summary>
/// Task M2-4I J-2: a custom sprite is decoded once per file version, a replaced
/// file forces a re-decode, and the cache holds at most eight entries.
/// </summary>
public sealed class CustomSpriteFrameCacheTests : IDisposable
{
    private readonly string _directory;

    public CustomSpriteFrameCacheTests()
    {
        _directory = Path.Combine(Path.GetTempPath(), "m24i-cache-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_directory);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_directory, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private string WriteSprite(string name, byte[] bytes)
    {
        var path = Path.Combine(_directory, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private static SpriteDefinition CustomAt(string path) =>
        new("custom-test", SpriteSourceKind.CustomImage, "test", path);

    private static SpriteRenderOptions Options(int height = 24) => new(height, 1.0, PreserveAspectRatio: true);

    [Fact]
    public void Custom_sprite_is_decoded_once_per_file_version()
    {
        var path = WriteSprite("sprite.png", TestAssets.CreatePng());
        var renderer = new SkiaSpriteRenderer(enableCustomFrameCache: true);
        var sprite = CustomAt(path);

        for (var render = 0; render < 20; render++)
        {
            _ = renderer.RenderFrame(sprite, Options(), elapsedMs: render * 100);
        }

        Assert.Equal(1, renderer.DecodeCount);
    }

    [Fact]
    public void Replacing_the_file_invalidates_the_cache()
    {
        var path = WriteSprite("sprite.png", TestAssets.CreatePng());
        var renderer = new SkiaSpriteRenderer(enableCustomFrameCache: true);
        var sprite = CustomAt(path);

        _ = renderer.RenderFrame(sprite, Options(), 0);
        Assert.Equal(1, renderer.DecodeCount);

        // A different picture and a fresh last-write time: a new identity, so
        // the stale decode can never be served.
        File.WriteAllBytes(path, TestAssets.CreateOpaquePng());
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(1));

        _ = renderer.RenderFrame(sprite, Options(), 0);

        Assert.Equal(2, renderer.DecodeCount);
    }

    [Fact]
    public void Cache_evicts_the_least_recently_used_entry()
    {
        var cache = new CustomSpriteFrameCache();
        var sprites = new List<DecodedSprite>();
        for (var index = 0; index < CustomSpriteFrameCache.MaxEntries + 1; index++)
        {
            sprites.Add(SpriteDecoder.Decode(TestAssets.CreatePng(size: 8 + index)));
        }

        for (var index = 0; index < sprites.Count; index++)
        {
            cache.Put("key-" + index, sprites[index]);
        }

        Assert.Equal(CustomSpriteFrameCache.MaxEntries, cache.Count);
        // Entry 0 is the oldest and was evicted; entry 1 (the new oldest) and
        // the newest are still there.
        Assert.False(cache.TryGet("key-0", out _));
        Assert.True(cache.TryGet("key-1", out _));
        Assert.True(cache.TryGet("key-" + CustomSpriteFrameCache.MaxEntries, out _));
    }

    [Fact]
    public void TryGet_refreshes_recency_so_a_hit_survives_an_insert()
    {
        var cache = new CustomSpriteFrameCache();
        var first = SpriteDecoder.Decode(TestAssets.CreatePng(size: 8));
        var second = SpriteDecoder.Decode(TestAssets.CreatePng(size: 9));

        cache.Put("first", first);
        for (var index = 0; index < CustomSpriteFrameCache.MaxEntries - 1; index++)
        {
            cache.Put("filler-" + index, second);
        }

        // Touch "first" so it becomes the most recent, then push one more in.
        Assert.True(cache.TryGet("first", out _));
        cache.Put("spill", second);

        Assert.Equal(CustomSpriteFrameCache.MaxEntries, cache.Count);
        Assert.True(cache.TryGet("first", out _), "a refreshed entry must not be the eviction victim");
        Assert.False(cache.TryGet("filler-0", out _), "the untouched filler is the oldest instead");
    }

    [Fact]
    public void Cache_key_changes_when_the_file_grows()
    {
        var path = WriteSprite("sprite.png", TestAssets.CreatePng(size: 16));
        var before = new FileInfo(path);
        var first = CustomSpriteFrameCache.Key(path, before.LastWriteTimeUtc.Ticks, before.Length);

        File.WriteAllBytes(path, TestAssets.CreatePng(size: 32));
        var after = new FileInfo(path);
        var second = CustomSpriteFrameCache.Key(path, after.LastWriteTimeUtc.Ticks, after.Length);

        Assert.NotEqual(first, second);
    }
}
