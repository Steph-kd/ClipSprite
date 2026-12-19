using ClipSprite.Sprites.Motion;
using Xunit;

namespace ClipSprite.Sprites.Tests.Motion;

public sealed class MotionTimelineTests
{
    [Fact]
    public void Normalize_AtStart_IsZero()
    {
        Assert.Equal(0.0, MotionTimeline.Normalize(0, 1200));
    }

    [Fact]
    public void Normalize_NegativeElapsed_IsZero()
    {
        Assert.Equal(0.0, MotionTimeline.Normalize(-50, 1200));
    }

    [Fact]
    public void Normalize_AtTotal_IsOne()
    {
        Assert.Equal(1.0, MotionTimeline.Normalize(1200, 1200));
    }

    [Fact]
    public void Normalize_PastTotal_IsOne()
    {
        Assert.Equal(1.0, MotionTimeline.Normalize(99_999, 1200));
    }

    [Fact]
    public void Normalize_Midpoint_IsHalf()
    {
        Assert.Equal(0.5, MotionTimeline.Normalize(600, 1200), precision: 12);
    }

    /// <summary>
    /// The property the task book calls duration invariance: the same fraction
    /// of the way through the animation is the same normalized time whatever the
    /// animation's total length.
    /// </summary>
    [Theory]
    [InlineData(600)]
    [InlineData(1200)]
    [InlineData(4000)]
    public void Normalize_HalfwayThrough_IsHalf_ForEveryAllowedDuration(int totalDurationMs)
    {
        Assert.Equal(0.5, MotionTimeline.Normalize(totalDurationMs / 2, totalDurationMs), precision: 12);
    }

    [Fact]
    public void ClampDuration_JustBelowMinimum_RaisesTo600()
    {
        Assert.Equal(600, MotionTimeline.ClampDuration(599));
    }

    [Fact]
    public void ClampDuration_JustAboveMaximum_LowersTo4000()
    {
        Assert.Equal(4000, MotionTimeline.ClampDuration(4001));
    }

    [Fact]
    public void ClampDuration_ZeroAndNegative_RaiseToMinimum()
    {
        Assert.Equal(600, MotionTimeline.ClampDuration(0));
        Assert.Equal(600, MotionTimeline.ClampDuration(-10_000));
    }

    [Fact]
    public void Normalize_ShortStoredDuration_BehavesAsTheClampedOne()
    {
        // 599 is stored but 600 is what the animation actually runs at.
        Assert.Equal(
            MotionTimeline.Normalize(300, 600),
            MotionTimeline.Normalize(300, 599));
    }

    [Fact]
    public void Normalize_LongStoredDuration_BehavesAsTheClampedOne()
    {
        // 5000 is stored but 4000 is what the animation actually runs at.
        Assert.Equal(
            MotionTimeline.Normalize(2000, 4000),
            MotionTimeline.Normalize(2000, 5000));
    }

    [Theory]
    [InlineData(-1.0, 0.0)]
    [InlineData(0.0, 0.0)]
    [InlineData(0.5, 0.5)]
    [InlineData(1.0, 1.0)]
    [InlineData(2.0, 1.0)]
    public void ClampNormalized_BringsTheValueIntoRange(double input, double expected)
    {
        Assert.Equal(expected, MotionTimeline.ClampNormalized(input));
    }

    [Fact]
    public void ClampNormalized_NotANumber_IsZero()
    {
        Assert.Equal(0.0, MotionTimeline.ClampNormalized(double.NaN));
    }
}
