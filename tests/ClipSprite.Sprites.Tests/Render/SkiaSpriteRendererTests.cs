using ClipSprite.Sprites.Render;
using SkiaSharp;
using Xunit;

namespace ClipSprite.Sprites.Tests.Render;

public sealed class SkiaSpriteRendererTests
{
    private static readonly SpriteRenderOptions Options =
        new(TargetHeightPx: 48, Opacity: 1.0, PreserveAspectRatio: true);

    private readonly SkiaSpriteRenderer _renderer = new();

    [Fact]
    public void RenderFrame_BuiltInEmoji_HasTheRequestedHeight()
    {
        var result = _renderer.RenderFrame(SpriteCatalog.Default, Options, elapsedMs: 0);

        Assert.Equal(48, result.Height);
        Assert.True(result.Width > 0);
        Assert.True(result.IsConsistent);
        Assert.Equal(SpriteSourceKind.SystemEmoji, result.Source);
    }

    [Fact]
    public void RenderFrame_BuiltInEmoji_DrawsSomething()
    {
        var result = _renderer.RenderFrame(SpriteCatalog.Default, Options, elapsedMs: 0);

        var stats = ColourAnalysis.Analyze(result.BgraPremultiplied, result.Width, result.Height);

        Assert.True(stats.InkPixels > 0, "the emoji rendered as a blank bitmap");
    }

    [Fact]
    public void RenderFrame_ZeroOpacity_IsFullyTransparent()
    {
        var result = _renderer.RenderFrame(
            SpriteCatalog.Default,
            Options with { Opacity = 0.0 },
            elapsedMs: 0);

        var stats = ColourAnalysis.Analyze(result.BgraPremultiplied, result.Width, result.Height);

        Assert.Equal(0, stats.InkPixels);
    }

    [Fact]
    public void RenderFrame_KeepsACustomImagePortrait()
    {
        using var scratch = TempDirectory.Create();
        var sprite = WriteSprite(scratch, "portrait.png", Png(50, 200, SKColors.Green));

        var result = _renderer.RenderFrame(sprite, Options, elapsedMs: 0);

        Assert.Equal(12, result.Width);
        Assert.Equal(48, result.Height);
        Assert.Equal(SpriteSourceKind.CustomImage, result.Source);
    }

    [Fact]
    public void RenderFrame_AnimatedGif_FollowsTheFrameDelays()
    {
        using var scratch = TempDirectory.Create();
        var sprite = WriteSprite(scratch, "party.gif", TestAssets.CreateAnimatedGif());

        Assert.Equal(0, _renderer.RenderFrame(sprite, Options, elapsedMs: 0).FrameIndex);
        Assert.Equal(1, _renderer.RenderFrame(sprite, Options, elapsedMs: 100).FrameIndex);
        Assert.Equal(2, _renderer.RenderFrame(sprite, Options, elapsedMs: 300).FrameIndex);
    }

    [Fact]
    public void RenderFrame_MissingFile_Throws()
    {
        using var scratch = TempDirectory.Create();
        var sprite = new SpriteDefinition(
            "custom-gone",
            SpriteSourceKind.CustomImage,
            "gone.png",
            Path.Combine(scratch.Path, "gone.png"));

        var error = Assert.Throws<SpriteRenderException>(() => _renderer.RenderFrame(sprite, Options, 0));

        Assert.Equal("sprite-file-missing", error.Reason);
    }

    [Fact]
    public void RenderFrame_NotAnImage_Throws()
    {
        using var scratch = TempDirectory.Create();
        var sprite = WriteSprite(scratch, "notes.png", "not a picture"u8.ToArray());

        var error = Assert.Throws<SpriteRenderException>(() => _renderer.RenderFrame(sprite, Options, 0));

        Assert.Equal("sprite-decode-failed", error.Reason);
    }

    [Fact]
    public void RenderFrame_BuiltInWithoutAGlyph_Throws()
    {
        var sprite = new SpriteDefinition("emoji-none", SpriteSourceKind.SystemEmoji, "none", string.Empty);

        var error = Assert.Throws<SpriteRenderException>(() => _renderer.RenderFrame(sprite, Options, 0));

        Assert.Equal("sprite-glyph-missing", error.Reason);
    }

    [Fact]
    public void RenderFrame_OpacityOutsideTheRange_IsClamped()
    {
        var reference = _renderer.RenderFrame(SpriteCatalog.Default, Options, elapsedMs: 0);
        var tooHigh = _renderer.RenderFrame(SpriteCatalog.Default, Options with { Opacity = 4.0 }, elapsedMs: 0);
        var negative = _renderer.RenderFrame(SpriteCatalog.Default, Options with { Opacity = -1.0 }, elapsedMs: 0);

        Assert.Equal(reference.BgraPremultiplied, tooHigh.BgraPremultiplied);
        Assert.Equal(
            0,
            ColourAnalysis.Analyze(negative.BgraPremultiplied, negative.Width, negative.Height).InkPixels);
    }

    private static SpriteDefinition WriteSprite(TempDirectory scratch, string name, byte[] bytes)
    {
        var path = Path.Combine(scratch.Path, name);
        File.WriteAllBytes(path, bytes);

        return new SpriteDefinition("custom-" + name, SpriteSourceKind.CustomImage, name, path);
    }

    private static byte[] Png(int width, int height, SKColor color)
    {
        using var bitmap = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(color);
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100)
            ?? throw new InvalidOperationException("SkiaSharp refused to encode the fixture.");

        return data.ToArray();
    }
}
