using ClipSprite.Core.Sprites;
using Xunit;

namespace ClipSprite.Core.Tests;

/// <summary>
/// The "do not stretch a non-square image" rule.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="SpriteSizing"/> returns a square box, and Task 0.2B-1 drew into it
/// with a plain fill, so a 2:1 screenshot would have been scaled to 1:1 - the
/// audit filed this as F4. These tests pin the aspect ratio, and they do it on
/// the drawn rectangle rather than on the box, because the box is allowed to be
/// square.
/// </para>
/// <para>
/// The ratio assertions allow one pixel of rounding in each direction: a 2:1
/// image fitted into a 100 px box is 100x50, and a 3:2 image is 100x67 with a
/// rounded 66.67. Anything more than a pixel is a stretch, not a rounding.
/// </para>
/// </remarks>
public sealed class SpriteFitTests
{
    [Fact]
    public void Two_to_one_image_is_fitted_by_width_and_not_stretched()
    {
        var fit = SpriteFit.FitWithin(boxWidthPx: 100, boxHeightPx: 100, naturalWidthPx: 200, naturalHeightPx: 100);

        Assert.Equal(100, fit.Width);
        Assert.Equal(50, fit.Height);

        // Letters: 2:1 in, 2:1 out.
        Assert.Equal(2.0, (double)fit.Width / fit.Height, 2);

        // Centred vertically, flush left.
        Assert.Equal(0, fit.X);
        Assert.Equal(25, fit.Y);
    }

    [Fact]
    public void One_to_two_image_is_fitted_by_height_and_not_stretched()
    {
        var fit = SpriteFit.FitWithin(boxWidthPx: 96, boxHeightPx: 96, naturalWidthPx: 50, naturalHeightPx: 100);

        Assert.Equal(48, fit.Width);
        Assert.Equal(96, fit.Height);
        Assert.Equal(0.5, (double)fit.Width / fit.Height, 2);
        Assert.Equal(24, fit.X);
        Assert.Equal(0, fit.Y);
    }

    [Fact]
    public void Square_image_fills_the_box()
    {
        var fit = SpriteFit.FitWithin(boxWidthPx: 64, boxHeightPx: 64, naturalWidthPx: 512, naturalHeightPx: 512);

        Assert.Equal(64, fit.Width);
        Assert.Equal(64, fit.Height);
        Assert.Equal(0, fit.X);
        Assert.Equal(0, fit.Y);
    }

    [Fact]
    public void Wide_image_inside_a_tall_box_keeps_its_ratio()
    {
        // 4:1 into a 1:2 box: width decides, and the leftover height is split
        // evenly instead of being filled.
        var fit = SpriteFit.FitWithin(boxWidthPx: 80, boxHeightPx: 160, naturalWidthPx: 400, naturalHeightPx: 100);

        Assert.Equal(80, fit.Width);
        Assert.Equal(20, fit.Height);
        Assert.Equal(0, fit.X);
        Assert.Equal(70, fit.Y);
        Assert.Equal(4.0, (double)fit.Width / fit.Height, 2);
    }

    [Fact]
    public void Odd_pixel_remainder_is_centred_without_exceeding_the_box()
    {
        var fit = SpriteFit.FitWithin(boxWidthPx: 33, boxHeightPx: 33, naturalWidthPx: 3, naturalHeightPx: 2);

        Assert.True(fit.Width <= 33, $"width={fit.Width}");
        Assert.True(fit.Height <= 33, $"height={fit.Height}");
        Assert.InRange(fit.X, 0, 33 - fit.Width);
        Assert.InRange(fit.Y, 0, 33 - fit.Height);
        Assert.InRange((double)fit.Width / fit.Height, 1.4, 1.6);
    }

    [Theory]
    [InlineData(0, 100, 200, 100)]
    [InlineData(100, 0, 200, 100)]
    [InlineData(100, 100, 0, 100)]
    [InlineData(100, 100, 200, 0)]
    [InlineData(-100, 100, 200, 100)]
    [InlineData(100, 100, -200, 100)]
    public void Unusable_input_falls_back_to_one_pixel_and_is_counted(
        int boxWidth,
        int boxHeight,
        int naturalWidth,
        int naturalHeight)
    {
        // The counter is process-wide and other tests increment it too, so this
        // asserts a delta rather than an absolute value.
        var before = SpriteFit.InvalidInputCount;

        var fit = SpriteFit.FitWithin(boxWidth, boxHeight, naturalWidth, naturalHeight, out var invalidInput);

        Assert.True(invalidInput);
        Assert.Equal(new SpriteFitRect(0, 0, 1, 1), fit);
        Assert.True(SpriteFit.InvalidInputCount > before);
    }

    [Fact]
    public void Non_finite_input_is_rejected_rather_than_propagated()
    {
        // A double can be NaN where an int cannot, and a NaN destination
        // rectangle makes Skia draw nothing at all with no error.
        var before = SpriteFit.InvalidInputCount;
        var fit = SpriteFit.FitWithin(double.NaN, 100, 200, 100, out var invalidInput);

        Assert.True(invalidInput);
        Assert.Equal(new SpriteFitRect(0, 0, 1, 1), fit);
        Assert.True(SpriteFit.InvalidInputCount > before);
    }
}
