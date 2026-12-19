using ClipSprite.Sprites.Motion;
using ClipSprite.Sprites.Render;
using SkiaSharp;
using Xunit;

namespace ClipSprite.Sprites.Tests.Render;

/// <summary>
/// Task M2-4F-R2 amendment 1: particles and the tray highlight follow the
/// accent colour, and the frame really shows the app icon from t = 0.40 on.
/// </summary>
public sealed class StartupRenderAmendmentTests
{
    /// <summary>A solid 64×64 PNG standing in for the app icon.</summary>
    private static byte[] SolidLogo(byte r = 0x20, byte g = 0x40, byte b = 0xC0)
    {
        using var bitmap = new SKBitmap(64, 64);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(new SKColor(r, g, b));
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private static StartupParticle Dot(float x, float y, float radius, float alpha) =>
        new(x, y, radius, alpha);

    [Fact]
    public void StartupParticleRenderer_uses_the_supplied_accent()
    {
        // #06D6A0 is green-dominant; the old hard-coded #FF7A59 is red-dominant.
        var green = StartupParticleRenderer.Render(
            [Dot(0.5f, 0.5f, 0.4f, 1f)], 64, 64, 0xFF06D6A0);
        var centre = ((32 * 64) + 32) * 4;
        Assert.True(green[centre + 1] > green[centre + 2], "green channel must lead red");
        Assert.True(green[centre + 1] > 0, "green channel must carry ink");

        var orange = StartupParticleRenderer.Render(
            [Dot(0.5f, 0.5f, 0.4f, 1f)], 64, 64, 0xFFFF7A59);
        Assert.True(orange[centre + 2] > orange[centre + 1], "orange accent must be red-dominant");
        Assert.NotEqual(green[centre + 1], orange[centre + 1]);
    }

    [Fact]
    public void StartupParticleRenderer_premultiplies_the_alpha()
    {
        var pixels = StartupParticleRenderer.Render(
            [Dot(0.5f, 0.5f, 0.4f, 0.5f)], 64, 64, 0xFFFF0000);

        var centre = ((32 * 64) + 32) * 4;
        var alpha = pixels[centre + 3];
        Assert.InRange(alpha, 100, 155); // ~0.5 × 255 at the dot's centre

        // Premultiplied: red must not exceed the alpha it is scaled by, and it
        // must be the alpha-scaled 0xFF rather than a flat 0xFF.
        Assert.True(pixels[centre + 2] <= alpha, "red must be premultiplied by alpha");
        Assert.InRange(pixels[centre + 2], alpha - 3, alpha + 3);
    }

    [Fact]
    public void StartupFrameComposer_shows_the_logo_only_from_t0_40()
    {
        var logo = SolidLogo();
        var particles = StartupParticleSampler.Sample(StartupParticleSampler.DefaultSeed, 0.30);

        var early = StartupFrameComposer.ComposeDetailed(logo, particles, 120, 120, 0xFFFF7A59, 0.30);
        Assert.Equal(0, early.Stats.LogoPixels);
        Assert.True(early.Stats.ParticlePixels > 0, "particles are still on screen at t = 0.30");

        var later = StartupFrameComposer.ComposeDetailed(logo, particles, 120, 120, 0xFFFF7A59, 0.50);
        Assert.True(later.Stats.LogoPixels >= 1000, $"logo pixels at t = 0.50 were {later.Stats.LogoPixels}");
        Assert.Equal(0, later.Stats.RingPixels);
    }

    [Fact]
    public void StartupFrameComposer_shrinks_towards_the_tray_target()
    {
        var logo = SolidLogo();
        const double exitX = 240;
        const double exitY = 180;

        var before = StartupFrameComposer.ComposeDetailed(logo, [], 240, 240, 0xFFFF7A59, 0.70, exitX, exitY);
        var after = StartupFrameComposer.ComposeDetailed(logo, [], 240, 240, 0xFFFF7A59, 0.95, exitX, exitY);

        Assert.True(before.Stats.LogoWidth > 0 && after.Stats.LogoWidth > 0);
        Assert.True(
            after.Stats.LogoWidth <= (int)(before.Stats.LogoWidth * 0.6),
            $"shrink was {before.Stats.LogoWidth} -> {after.Stats.LogoWidth}");

        double CentreX(StartupFrameStats s) => s.LogoLeft + (s.LogoWidth / 2.0);
        double CentreY(StartupFrameStats s) => s.LogoTop + (s.LogoHeight / 2.0);
        Assert.True(CentreX(after.Stats) > CentreX(before.Stats), "the logo must move to the right");
        Assert.True(CentreY(after.Stats) > CentreY(before.Stats), "the logo must move down");
    }

    [Fact]
    public void StartupFrameComposer_ring_pulses_once()
    {
        var logo = SolidLogo();

        var atStart = StartupFrameComposer.ComposeDetailed(logo, [], 240, 240, 0xFFFF7A59, 0.50);
        var atPeak = StartupFrameComposer.ComposeDetailed(logo, [], 240, 240, 0xFFFF7A59, 0.675);
        var atEnd = StartupFrameComposer.ComposeDetailed(logo, [], 240, 240, 0xFFFF7A59, 0.85);

        Assert.Equal(0, atStart.Stats.RingPixels);
        Assert.True(atPeak.Stats.RingPixels > 0, "the ring must be visible mid-pulse");
        Assert.Equal(0, atEnd.Stats.RingPixels);
    }

    [Fact]
    public void TrayHighlightIcon_writes_one_entry_per_size_with_the_supplied_accent()
    {
        var logo = SolidLogo();
        int[] sizes = [16, 20, 24, 32];

        var orange = TrayHighlightIcon.Create(logo, 0xFFFF7A59, sizes);
        var green = TrayHighlightIcon.Create(logo, 0xFF06D6A0, sizes);

        // ICONDIR: reserved 0, type 1, count 4.
        Assert.Equal(0, orange[0]);
        Assert.Equal(0, orange[1]);
        Assert.Equal(1, orange[2]);
        Assert.Equal(0, orange[3]);
        Assert.Equal(sizes.Length, orange[4] | (orange[5] << 8));

        // Every entry names its own size in the first two header bytes.
        for (var i = 0; i < sizes.Length; i++)
        {
            var at = 6 + (16 * i);
            Assert.Equal(sizes[i], orange[at]);
            Assert.Equal(sizes[i], orange[at + 1]);
        }

        Assert.NotEqual(
            Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(orange)),
            Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(green)));

        // Deterministic for identical input.
        Assert.Equal(
            Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(orange)),
            Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(TrayHighlightIcon.Create(logo, 0xFFFF7A59, sizes))));
    }
}
