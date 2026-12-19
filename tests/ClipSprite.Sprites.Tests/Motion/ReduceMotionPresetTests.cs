using ClipSprite.Sprites.Motion;
using Xunit;

namespace ClipSprite.Sprites.Tests.Motion;

public sealed class ReduceMotionPresetTests
{
    [Theory]
    [InlineData(600)]
    [InlineData(1200)]
    [InlineData(4000)]
    public void Sample_NeverScalesAndNeverMoves(int totalDurationMs)
    {
        for (var step = 0; step <= 100; step++)
        {
            var frame = ReduceMotionPreset.Sample(step / 100.0, totalDurationMs);

            Assert.Equal(1.0, frame.Scale);
            Assert.Equal(0.0, frame.OffsetYPx);
        }
    }

    [Theory]
    [InlineData(600)]
    [InlineData(1200)]
    [InlineData(4000)]
    public void Sample_StartsAndEndsFullyTransparent(int totalDurationMs)
    {
        Assert.Equal(0.0, ReduceMotionPreset.Sample(0.0, totalDurationMs).Opacity);
        Assert.Equal(0.0, ReduceMotionPreset.Sample(1.0, totalDurationMs).Opacity);
    }

    [Theory]
    [InlineData(600)]
    [InlineData(1200)]
    [InlineData(4000)]
    public void Sample_IsFullyOpaqueBetweenTheTwoFades(int totalDurationMs)
    {
        Assert.Equal(1.0, ReduceMotionPreset.Sample(0.5, totalDurationMs).Opacity);
    }

    [Theory]
    [InlineData(600)]
    [InlineData(1200)]
    [InlineData(4000)]
    public void Sample_HalfWayThroughTheFadeIn_IsHalfOpaque(int totalDurationMs)
    {
        var edge = ReduceMotionPreset.EdgeFractionFor(totalDurationMs);

        Assert.Equal(0.5, ReduceMotionPreset.Sample(edge / 2.0, totalDurationMs).Opacity, precision: 12);
        Assert.Equal(0.5, ReduceMotionPreset.Sample(1.0 - (edge / 2.0), totalDurationMs).Opacity, precision: 12);
    }

    [Fact]
    public void EdgeFraction_AtTheShortestDuration_IsTheEightyMillisecondFloor()
    {
        // 10% of 600 ms is 60 ms, below the 80 ms floor, so the floor wins.
        Assert.Equal(80.0 / 600.0, ReduceMotionPreset.EdgeFractionFor(600), precision: 12);
    }

    [Fact]
    public void EdgeFraction_AtTheLongestDuration_IsTenPercent()
    {
        Assert.Equal(0.10, ReduceMotionPreset.EdgeFractionFor(4000), precision: 12);
    }

    [Fact]
    public void EdgeFraction_BelowTheShortestDuration_UsesTheClampedDuration()
    {
        Assert.Equal(
            ReduceMotionPreset.EdgeFractionFor(600),
            ReduceMotionPreset.EdgeFractionFor(200));
    }

    [Fact]
    public void For_ReportsTheReduceMotionId()
    {
        Assert.Equal(ReduceMotionPreset.IdValue, ReduceMotionPreset.For(1200).Id);
        Assert.Equal("reduce-motion", ReduceMotionPreset.IdValue);
    }

    [Fact]
    public void For_AgreesWithTheStaticSample()
    {
        var preset = ReduceMotionPreset.For(1200);

        for (var step = 0; step <= 20; step++)
        {
            var t = step / 20.0;
            Assert.Equal(ReduceMotionPreset.Sample(t, 1200), preset.Sample(t));
        }
    }
}
