using System.IO;
using System.Windows;
using System.Windows.Controls;
using ClipSprite.App.Feedback;
using ClipSprite.App.Views;
using ClipSprite.Core.Halo;
using ClipSprite.Core.Sprites;
using ClipSprite.Shell.Settings;
using ClipSprite.Shell.Tests.App;
using Xunit;

namespace ClipSprite.Shell.Tests.Feedback;

/// <summary>
/// Task M2-4J F-7/F-9: the settings sample draws the draft at its real size -
/// a 16 DIP text row, the sprite at <c>SpriteTargetHeightPx</c>, the halo at
/// the thickness and spread the user set - and it never shows a pixel figure.
/// </summary>
public sealed class PreviewFidelityTests
{
    private const string PreviewRelative = @"src\ClipSprite.App\Views\FeedbackPreview.xaml.cs";

    private static string PreviewSource()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, PreviewRelative);
            if (File.Exists(candidate))
            {
                return File.ReadAllText(candidate);
            }
        }

        throw new FileNotFoundException(PreviewRelative);
    }

    [Fact]
    public void Preview_uses_the_real_sprite_height()
    {
        var result = StaUi.Run(() =>
        {
            var preview = new FeedbackPreview { Mode = FeedbackPreviewMode.Sprite };

            var small = SettingsDefaults.Current.Feedback with
            {
                SpriteEnabled = true,
                SpriteTargetHeightPx = 72,
                SpriteDirection = "down",
            };

            preview.Update(small);
            var smallHeight = preview.LastSpriteBox.Height;
            var smallScaled = preview.LastSpriteWasScaled;

            var large = small with { SpriteTargetHeightPx = 200 };
            preview.Update(large);

            return (
                smallHeight,
                smallScaled,
                largeHeight: preview.LastSpriteBox.Height,
                largeScaled: preview.LastSpriteWasScaled);
        });

        // 72 px draws at 72 px: no 0.2 factor anywhere.
        Assert.Equal(72, result.smallHeight, 0);
        Assert.False(result.smallScaled);

        // A 200 px sprite cannot fit: the canvas has 148 px under the text row
        // (200 - 52) and the sample keeps 40 of them for the gap (M2-4K-R1), so
        // the tallest it draws is 108 - and says so.
        Assert.Equal(108, result.largeHeight, 0);
        Assert.True(result.largeScaled, "a sprite taller than the canvas must be marked as scaled");
    }

    private static int Capped(int thicknessPx, int spreadPx) => Math.Min(
        FeedbackFrameComposer.BandDepth(thicknessPx, spreadPx, 360, 200),
        Math.Min(360, 200) / HaloBandGeometry.MaxDepthDivisor);

    [Fact]
    public void Preview_does_not_scale_halo_parameters()
    {
        var source = PreviewSource();

        // No scaling helper survives in the sample at all; the 0.2 factor went
        // with it. (0.22 is the bar-position fraction F-7 asks for, so the
        // assertion names the helper rather than the number.)
        Assert.DoesNotContain("ScaleForPreview", source, StringComparison.Ordinal);
        Assert.DoesNotContain("PreviewScaleMap", source, StringComparison.Ordinal);

        var result = StaUi.Run(() =>
        {
            var preview = new FeedbackPreview { Mode = FeedbackPreviewMode.Halo };
            var draft = SettingsDefaults.Current.Feedback with
            {
                HaloAnchor = "window",
                HaloEdges = "left",
                HaloWindowDepthPx = 14,
                HaloSpreadPx = 2,
            };

            preview.Update(draft);
            var thin = Assert.Single(preview.LastHaloBands).Width;

            preview.Update(draft with { HaloSpreadPx = 62 });
            var wide = Assert.Single(preview.LastHaloBands).Width;

            return (thin, wide);
        });

        // The band is the real depth - max(thickness, spread * 2.2 + thickness) -
        // cut by the geometry's quarter-of-the-shorter-side cap, never 0.2 * it.
        Assert.Equal(Capped(14, 2), result.thin);
        Assert.Equal(Capped(14, 62), result.wide);
        Assert.True(result.wide > result.thin, $"the spread did not widen the band: {result.thin} -> {result.wide}");
    }

    [Fact]
    public void Preview_text_bar_is_sixteen_dips()
    {
        var result = StaUi.Run(() =>
        {
            var bars = new List<(string Direction, Rect Bar)>();
            var preview = new FeedbackPreview { Mode = FeedbackPreviewMode.Sprite };

            foreach (var direction in new[] { "down", "up", "left", "right" })
            {
                preview.Update(SettingsDefaults.Current.Feedback with
                {
                    SpriteDirection = direction,
                    SpriteTargetHeightPx = 72,
                });

                bars.Add((direction, preview.LastTextBar));
            }

            return (
                bars,
                height: FeedbackPreview.TextBarHeightDip,
                width: FeedbackPreview.TextBarWidthDip,
                canvas: FeedbackPreview.PreviewHeightDip);
        });

        Assert.Equal(16, result.height, 0);
        Assert.Equal(300, result.width, 0);

        foreach (var (direction, bar) in result.bars)
        {
            Assert.Equal(16, bar.Height, 0);
            Assert.Equal(300, bar.Width, 0);
            Assert.True(bar.Top >= 0 && bar.Bottom <= result.canvas, $"{direction} bar left the canvas: {bar}");
        }

        // The bar yields to the direction: up puts it low, down puts it high.
        var up = result.bars.Single(value => value.Direction == "up").Bar;
        var down = result.bars.Single(value => value.Direction == "down").Bar;
        Assert.True(up.Top > down.Top, $"up {up.Top} should sit below down {down.Top}");
    }

    /// <summary>
    /// F-9: the sample must never print a pixel figure. This scans the source, so
    /// a new label cannot slip in behind a passing screenshot.
    /// </summary>
    [Fact]
    public void Preview_source_has_no_pixel_labels()
    {
        var lines = PreviewSource().Split('\n');

        foreach (var line in lines)
        {
            var trimmed = line.Trim();
            if (trimmed.StartsWith("//", StringComparison.Ordinal))
            {
                continue;
            }

            Assert.DoesNotContain("\" px", trimmed, StringComparison.Ordinal);
            Assert.DoesNotContain(" px\"", trimmed, StringComparison.Ordinal);
            Assert.DoesNotContain("px 值", trimmed, StringComparison.Ordinal);
        }
    }
}
