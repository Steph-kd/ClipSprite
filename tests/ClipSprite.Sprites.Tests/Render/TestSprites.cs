using ClipSprite.Sprites;
using SkiaSharp;

namespace ClipSprite.Sprites.Tests.Render;

/// <summary>
/// A sprite fixture with a known shape: a square that is opaque everywhere, so
/// any assertion about ink landing in (or being erased from) a rectangle reads
/// as "alpha is zero here" rather than "this font drew something subtle".
/// </summary>
internal static class TestSprites
{
    private static readonly Lazy<SpriteDefinition> LazyFace = new(CreateFace);

    /// <summary>A 32 x 32 fully opaque sprite.</summary>
    public static SpriteDefinition Face => LazyFace.Value;

    private static SpriteDefinition CreateFace()
    {
        var scratch = TempDirectory.Create();

        using var bitmap = new SKBitmap(32, 32, SKColorType.Bgra8888, SKAlphaType.Premul);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(new SKColor(0x7A, 0x59, 0xFF, 0xFF));
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100)
            ?? throw new InvalidOperationException("SkiaSharp refused to encode the fixture.");

        // The directory is deliberately left in place: the sprite is read by
        // every test in the class, and the test temp root is cleaned by the
        // harness rather than per fixture.
        var path = Path.Combine(scratch.Path, "face.png");
        File.WriteAllBytes(path, data.ToArray());

        return new SpriteDefinition("custom-face", SpriteSourceKind.CustomImage, "face.png", path);
    }
}
