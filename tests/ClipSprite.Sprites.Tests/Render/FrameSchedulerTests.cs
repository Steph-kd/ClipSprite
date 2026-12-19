using ClipSprite.Sprites.Render;
using Xunit;

namespace ClipSprite.Sprites.Tests.Render;

public sealed class FrameSchedulerTests
{
    /// <summary>The three-frame 100/200/300 ms animation the task book asks for.</summary>
    private static readonly IReadOnlyList<SpriteFrame> ThreeFrames =
    [
        Frame(100),
        Frame(200),
        Frame(300),
    ];

    private static SpriteFrame Frame(double milliseconds) =>
        new([0, 0, 0, 0], 1, 1, TimeSpan.FromMilliseconds(milliseconds));

    [Theory]
    [InlineData(0, 0)]
    [InlineData(99, 0)]
    [InlineData(100, 1)]
    [InlineData(299, 1)]
    [InlineData(300, 2)]
    [InlineData(599, 2)]
    public void FrameIndexAt_FollowsTheFrameDelays(long elapsedMs, int expected)
    {
        Assert.Equal(expected, FrameScheduler.FrameIndexAt(ThreeFrames, repetitionCount: -1, elapsedMs));
    }

    [Fact]
    public void FrameIndexAt_SingleFrame_IsAlwaysTheFirst()
    {
        IReadOnlyList<SpriteFrame> still = [Frame(0)];

        Assert.Equal(0, FrameScheduler.FrameIndexAt(still, repetitionCount: 0, elapsedMs: 0));
        Assert.Equal(0, FrameScheduler.FrameIndexAt(still, repetitionCount: 0, elapsedMs: 9999));
    }

    [Fact]
    public void FrameIndexAt_LoopingForever_WrapsAtTheEndOfTheCycle()
    {
        Assert.Equal(0, FrameScheduler.FrameIndexAt(ThreeFrames, repetitionCount: -1, elapsedMs: 600));
        Assert.Equal(1, FrameScheduler.FrameIndexAt(ThreeFrames, repetitionCount: -1, elapsedMs: 700));
    }

    [Fact]
    public void FrameIndexAt_PlayingOnce_HoldsTheLastFrame()
    {
        Assert.Equal(2, FrameScheduler.FrameIndexAt(ThreeFrames, repetitionCount: 0, elapsedMs: 600));
        Assert.Equal(2, FrameScheduler.FrameIndexAt(ThreeFrames, repetitionCount: 0, elapsedMs: 100_000));
    }

    [Fact]
    public void FrameIndexAt_WithRepetitions_RunsTheCycleThatManyMoreTimes()
    {
        // repetitionCount 1 means two full passes, so the animation ends at 1200 ms.
        Assert.Equal(2, FrameScheduler.FrameIndexAt(ThreeFrames, repetitionCount: 1, elapsedMs: 900));
        Assert.Equal(0, FrameScheduler.FrameIndexAt(ThreeFrames, repetitionCount: 1, elapsedMs: 600));
        Assert.Equal(2, FrameScheduler.FrameIndexAt(ThreeFrames, repetitionCount: 1, elapsedMs: 1200));
    }

    [Fact]
    public void FrameIndexAt_NegativeElapsed_IsTheFirstFrame()
    {
        Assert.Equal(0, FrameScheduler.FrameIndexAt(ThreeFrames, repetitionCount: -1, elapsedMs: -50));
    }

    [Fact]
    public void FrameIndexAt_EveryDelayZero_IsTheFirstFrame()
    {
        IReadOnlyList<SpriteFrame> frozen = [Frame(0), Frame(0), Frame(0)];

        Assert.Equal(0, FrameScheduler.FrameIndexAt(frozen, repetitionCount: -1, elapsedMs: 500));
    }

    [Fact]
    public void FrameIndexAt_NoFrames_Throws()
    {
        Assert.Throws<ArgumentException>(() =>
            FrameScheduler.FrameIndexAt([], repetitionCount: 0, elapsedMs: 0));
    }

    [Fact]
    public void CycleMilliseconds_SumsTheDelays()
    {
        Assert.Equal(600, FrameScheduler.CycleMilliseconds(ThreeFrames));
    }

    [Fact]
    public void TotalMilliseconds_Forever_ReportsOneCycleAsTheFloor()
    {
        Assert.Equal(600, FrameScheduler.TotalMilliseconds(ThreeFrames, repetitionCount: -1));
    }

    [Fact]
    public void TotalMilliseconds_CountsEveryRepetition()
    {
        Assert.Equal(600, FrameScheduler.TotalMilliseconds(ThreeFrames, repetitionCount: 0));
        Assert.Equal(1800, FrameScheduler.TotalMilliseconds(ThreeFrames, repetitionCount: 2));
    }
}
