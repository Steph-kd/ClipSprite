using ClipSprite.Sprites;
using Xunit;

namespace ClipSprite.Sprites.Tests;

/// <summary>
/// Task M2-4I J-5: an import with no transparent pixel still succeeds, and the
/// result carries a one-time <c>no-alpha</c> warning for the UI to surface.
/// </summary>
public sealed class SpriteAlphaInspectorTests : IDisposable
{
    private readonly string _directory;

    public SpriteAlphaInspectorTests()
    {
        _directory = Path.Combine(Path.GetTempPath(), "m24i-alpha-" + Guid.NewGuid().ToString("N"));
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

    [Fact]
    public void Opaque_png_reports_no_alpha()
    {
        Assert.False(SpriteAlphaInspector.HasAnyTransparency(TestAssets.CreateOpaquePng()));
    }

    [Fact]
    public void Transparent_png_reports_alpha()
    {
        // The standard fixture is a transparent background with an opaque disc,
        // so both the background and the edge answer the threshold question.
        Assert.True(SpriteAlphaInspector.HasAnyTransparency(TestAssets.CreatePng()));
    }

    [Fact]
    public void Import_still_succeeds_for_opaque_png()
    {
        var source = Path.Combine(_directory, "opaque.png");
        File.WriteAllBytes(source, TestAssets.CreateOpaquePng());

        var store = new CustomSpriteStore();
        var result = store.Import(source, _directory);

        // The warning never blocks: the sprite is stored and listed as usual.
        Assert.True(result.IsAccepted, result.Reason);
        Assert.NotNull(result.Sprite);
        Assert.Single(CustomSpriteStore.ListCustom(_directory));
        Assert.Equal("no-alpha", result.Warning);
    }

    [Fact]
    public void Import_of_a_transparent_png_carries_no_warning()
    {
        var source = Path.Combine(_directory, "alpha.png");
        File.WriteAllBytes(source, TestAssets.CreatePng());

        var store = new CustomSpriteStore();
        var result = store.Import(source, _directory);

        Assert.True(result.IsAccepted, result.Reason);
        Assert.Null(result.Warning);
    }
}
