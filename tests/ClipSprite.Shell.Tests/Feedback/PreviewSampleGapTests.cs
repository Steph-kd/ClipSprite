using ClipSprite.App.Views;
using ClipSprite.Core.Sprites;
using ClipSprite.Shell.Settings;
using ClipSprite.Shell.Tests.App;
using Xunit;

namespace ClipSprite.Shell.Tests.Feedback;

/// <summary>
/// Task M2-4K: every step of the 与文字间距 slider moves the sample's sprite.
/// </summary>
/// <remarks>
/// The sample's canvas is 360x200, so a gap of up to 200 px plus a sprite does
/// not fit under a 16 px text row. Solved at the settings' own pixels the gap
/// collides with the canvas edge around 46 % and the sprite stops moving - the
/// defect the prototype shows and the Owner rejected. The sample therefore
/// scales the gap axis by the room it has; these tests pin that it never saturates.
/// </remarks>
public sealed class PreviewSampleGapTests
{
    private static FeedbackSettings SpriteDraft(int spriteHeightPx, int gapPx, string direction = "down") =>
        SettingsDefaults.Current.Feedback with
        {
            SpriteEnabled = true,
            SpriteDirection = direction,
            SpriteTargetHeightPx = spriteHeightPx,
            SpriteGapPx = gapPx,
        };

    private static (int Gap, double Top) Sample(int gapPercent, int spriteHeightPx = 48, string direction = "down")
    {
        var gapPx = FeedbackParameterRanges.SpriteGap.FromPercent(gapPercent);
        return StaUi.Run(() =>
        {
            var preview = new FeedbackPreview { Mode = FeedbackPreviewMode.Sprite };
            preview.Update(SpriteDraft(spriteHeightPx, gapPx, direction));
            return (preview.LastSampleGapPx, preview.LastSpriteBox.Top);
        });
    }

    [Fact]
    public void ZeroPercentTouchesTheSelection()
    {
        // F-10: 0 % is the 1 px floor, and the glyph's own blank margin takes
        // more than that out, so the sprite sits on the selection at 0 %.
        var gapPx = FeedbackParameterRanges.SpriteGap.FromPercent(0);
        Assert.Equal(1, gapPx);

        var box = StaUi.Run(() =>
        {
            var preview = new FeedbackPreview { Mode = FeedbackPreviewMode.Sprite };
            preview.Update(SpriteDraft(48, gapPx));
            return preview.LastSpriteBox;
        });

        var drawn = SpriteAnchorSolver.VisualGapPx(gapPx, 48);
        Assert.True(drawn < 0, $"0 % drew the sprite {drawn} px clear of the text");
        Assert.Equal(FeedbackPreview.SpriteSelection.Bottom + drawn, (int)box.Top);
    }

    [Fact]
    public void OneHundredPercentReachesTheCanvasEdge()
    {
        // 200 px of gap asked for on a 200 px tall canvas: the sample uses the
        // whole room it has rather than stopping at a fraction of it.
        var full = Sample(100);
        var room = FeedbackPreview.PreviewHeightDip
                   - FeedbackPreview.SpriteSelection.Bottom
                   - 48;

        Assert.Equal((int)room, full.Gap);
    }

    [Fact]
    public void EveryTenPercentMovesTheSpriteFurther()
    {
        var gaps = new List<int>();
        var tops = new List<double>();

        for (var percent = 0; percent <= 100; percent += 10)
        {
            var (gap, top) = Sample(percent);
            gaps.Add(gap);
            tops.Add(top);
        }

        for (var index = 1; index < gaps.Count; index++)
        {
            Assert.True(
                gaps[index] > gaps[index - 1],
                $"gap {gaps[index]} at {(index * 10)} % was not past {gaps[index - 1]} at {((index - 1) * 10)} %");
        }

        // The sprite's own resting position moves with the gap, so the picture
        // really does change; a gap that only existed in the settings would not.
        Assert.True(
            tops[^1] - tops[0] > FeedbackPreview.PreviewHeightDip * 0.4,
            $"the sprite travelled {tops[^1] - tops[0]:F0} px across the whole slider");
    }

    [Fact]
    public void TheTopOfTheSliderIsNotStuckTheWayThePrototypeIs()
    {
        // The prototype saturates around 46 % at this size: 60 % and 100 % would
        // read the same there. Here every step past the old cliff still moves.
        var sixty = Sample(60);
        var eighty = Sample(80);
        var hundred = Sample(100);

        Assert.True(sixty.Gap < eighty.Gap, $"{sixty.Gap} -> {eighty.Gap}");
        Assert.True(eighty.Gap < hundred.Gap, $"{eighty.Gap} -> {hundred.Gap}");
    }

    [Theory]
    [InlineData("down")]
    [InlineData("up")]
    [InlineData("left")]
    [InlineData("right")]
    public void TheDirectionTheUserPickedIsTheOneTheSampleShows(string direction)
    {
        var zero = StaUi.Run(() =>
        {
            var preview = new FeedbackPreview { Mode = FeedbackPreviewMode.Sprite };
            preview.Update(SpriteDraft(48, 0, direction));
            return preview.LastSpriteBox;
        });

        var full = StaUi.Run(() =>
        {
            var preview = new FeedbackPreview { Mode = FeedbackPreviewMode.Sprite };
            preview.Update(SpriteDraft(48, FeedbackParameterRanges.SpriteGap.FromPercent(100), direction));
            return (Box: preview.LastSpriteBox, Gap: preview.LastSampleGapPx);
        });

        // F-8: the same side at 0 % and at 100 %, and the sprite really moved
        // along that side's axis.
        switch (SpriteDirectionText.Parse(direction))
        {
            case SpriteDirection.Down:
                Assert.True(full.Box.Top > zero.Top, $"{direction}: {zero.Top} -> {full.Box.Top}");
                break;
            case SpriteDirection.Up:
                Assert.True(full.Box.Top < zero.Top, $"{direction}: {zero.Top} -> {full.Box.Top}");
                break;
            case SpriteDirection.Left:
                Assert.True(full.Box.Left < zero.Left, $"{direction}: {zero.Left} -> {full.Box.Left}");
                break;
            default:
                Assert.True(full.Box.Left > zero.Left, $"{direction}: {zero.Left} -> {full.Box.Left}");
                break;
        }

        Assert.True(full.Gap > 20, $"{direction}: only {full.Gap} px of gap at 100 %");
    }

    [Theory]
    [InlineData(2, 146)]
    [InlineData(40, 108)]
    [InlineData(96, 52)]
    [InlineData(140, 40)]
    [InlineData(480, 40)]
    public void OneHundredPercentUsesEveryPixelTheCanvasCanSpare(int size, int expectedGap)
    {
        // Down: the canvas is 200 tall, the text row ends at 52, the sprite takes
        // its own height. What is left is the gap at 100 %. A sprite above 108 px
        // is drawn at 108 (task M2-4K-R1 keeps 40 of the 148 px for the gap), so
        // 140 and 480 both leave exactly those 40.
        var (gap, _) = Sample(100, size);

        Assert.Equal(expectedGap, gap);
    }

    /// <summary>
    /// The sample compresses the gap axis; it must not compress the sprite. A
    /// 96 px sprite is still 96 px at any gap.
    /// </summary>
    [Fact]
    public void TheSpriteKeepsItsOwnSizeWhateverTheGapIs()
    {
        foreach (var percent in new[] { 0, 50, 100 })
        {
            var size = StaUi.Run(() =>
            {
                var preview = new FeedbackPreview { Mode = FeedbackPreviewMode.Sprite };
                preview.Update(SpriteDraft(96, FeedbackParameterRanges.SpriteGap.FromPercent(percent)));
                return preview.LastSpriteBox.Height;
            });

            Assert.Equal(96, size, 0);
        }
    }
}
