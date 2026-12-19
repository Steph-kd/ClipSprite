using Xunit;

namespace ClipSprite.Sprites.Tests;

public sealed class SpritePlayerTests
{
    private const long Ms = TimeSpan.TicksPerMillisecond;

    [Fact]
    public void ZeroFramesReportsNoFrame()
    {
        var player = new SpritePlayer(Build([], repetitionCount: 0), () => 0);

        Assert.Equal(-1, player.GetFrameIndex());
        Assert.Equal(-1, player.FrameIndexAt(Ms * 10));
        Assert.Equal(0, player.CycleTicks);
        Assert.False(player.IsAnimated);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(50)]
    [InlineData(5_000)]
    public void SingleFrameIsAlwaysFrameZero(long elapsedMs)
    {
        var player = new SpritePlayer(Build([100], repetitionCount: 0), () => 0);

        Assert.Equal(0, player.FrameIndexAt(elapsedMs * Ms));
        Assert.False(player.IsAnimated);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(99, 0)]
    [InlineData(100, 1)]
    [InlineData(299, 1)]
    [InlineData(300, 2)]
    [InlineData(599, 2)]
    [InlineData(600, 0)]
    [InlineData(700, 1)]
    [InlineData(1_201, 0)]
    public void InfiniteAnimationWrapsAround(long elapsedMs, int expectedFrame)
    {
        var player = new SpritePlayer(Build([100, 200, 300], repetitionCount: -1), () => 0);

        Assert.True(player.LoopsForever);
        Assert.Equal(expectedFrame, player.FrameIndexAt(elapsedMs * Ms));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(550, 2)]
    [InlineData(600, 2)]
    [InlineData(60_000, 2)]
    public void FiniteAnimationStopsOnTheLastFrame(long elapsedMs, int expectedFrame)
    {
        var player = new SpritePlayer(Build([100, 200, 300], repetitionCount: 0), () => 0);

        Assert.False(player.LoopsForever);
        Assert.Equal(600 * Ms, player.TotalTicks);
        Assert.Equal(expectedFrame, player.FrameIndexAt(elapsedMs * Ms));
        Assert.Equal(elapsedMs >= 600, player.IsFinishedAt(elapsedMs * Ms));
    }

    [Fact]
    public void RepeatedFiniteAnimationRunsEveryCycle()
    {
        var player = new SpritePlayer(Build([100, 200, 300], repetitionCount: 1), () => 0);

        Assert.Equal(1_200 * Ms, player.TotalTicks);
        Assert.Equal(0, player.FrameIndexAt(0));
        Assert.Equal(0, player.FrameIndexAt(600 * Ms));
        Assert.Equal(2, player.FrameIndexAt(1_200 * Ms));
        Assert.True(player.IsFinishedAt(1_200 * Ms));
    }

    [Fact]
    public void NegativeElapsedClampsToTheFirstFrame()
    {
        var player = new SpritePlayer(Build([100, 200, 300], repetitionCount: -1), () => 0);

        Assert.Equal(0, player.FrameIndexAt(-1));
        Assert.Equal(0, player.FrameIndexAt(-100 * Ms));
    }

    [Fact]
    public void ZeroDurationFrameIsWidenedToOneTickRatherThanSkipped()
    {
        var player = new SpritePlayer(Build([100, 0, 100], repetitionCount: -1), () => 0);

        // Segment boundaries: [0,100ms) -> 0, [100ms,100ms+1tick) -> 1, rest -> 2.
        Assert.Equal(0, player.FrameIndexAt(99 * Ms));
        Assert.Equal(1, player.FrameIndexAt(100 * Ms));
        Assert.Equal(2, player.FrameIndexAt((100 * Ms) + 1));
        Assert.Equal(1, player.Segments[1].DurationTicks);
    }

    [Fact]
    public void FrameIndexIsAFunctionOfElapsedTimeSoSamplingCannotDrift()
    {
        var player = new SpritePlayer(Build([100, 200, 300], repetitionCount: -1), () => 0);

        var mismatches = 0;
        var samples = 0;
        long worstLag = 0;

        // Irregular sampling over 2 s: the reported frame must match the exact
        // schedule every time, because nothing accumulates between calls.
        for (long t = 0; t <= 2_000; t += 7 + ((t / 7) % 5 * 3))
        {
            var expected = Expected(100, 200, 300, t);
            var actual = player.FrameIndexAt(t * Ms);
            samples++;

            if (actual != expected)
            {
                mismatches++;
            }

            var elapsedTicks = t * Ms;
            var cycleStart = elapsedTicks - (elapsedTicks % player.CycleTicks);
            worstLag = Math.Max(worstLag, elapsedTicks - cycleStart - player.Segments[actual].StartTicks);
        }

        Assert.True(samples > 100, $"only {samples} samples were taken.");
        Assert.Equal(0, mismatches);
        Assert.True(worstLag < 300 * Ms, $"worst lag {worstLag / Ms} ms exceeded the longest frame.");
    }

    [Fact]
    public void GetFrameIndexAnchorsOnFirstCallAndFollowsTheInjectedClock()
    {
        long now = 1_000 * Ms;
        var player = new SpritePlayer(Build([100, 200, 300], repetitionCount: -1), () => now);

        Assert.Equal(0, player.GetFrameIndex());

        now += 150 * Ms;
        Assert.Equal(1, player.GetFrameIndex());

        now += 200 * Ms;
        Assert.Equal(2, player.GetFrameIndex());
    }

    [Fact]
    public void ClockJumpingBackwardsReanchorsInsteadOfGoingNegative()
    {
        long now = 1_000 * Ms;
        var player = new SpritePlayer(Build([100, 200, 300], repetitionCount: -1), () => now);

        Assert.Equal(0, player.GetFrameIndex());

        now = 1_450 * Ms;
        Assert.Equal(2, player.GetFrameIndex());

        now = 500 * Ms;
        Assert.Equal(0, player.GetFrameIndex());

        now += 150 * Ms;
        Assert.Equal(1, player.GetFrameIndex());
    }

    [Fact]
    public void RestartRewindsToTheFirstFrame()
    {
        long now = 0;
        var player = new SpritePlayer(Build([100, 200, 300], repetitionCount: -1), () => now);

        Assert.Equal(0, player.GetFrameIndex());

        now = 450 * Ms;
        Assert.Equal(2, player.GetFrameIndex());

        now = 5_000 * Ms;
        player.Restart();
        Assert.Equal(0, player.GetFrameIndex());
    }

    private static int Expected(int d0, int d1, int d2, long elapsedMs)
    {
        var cycle = d0 + d1 + d2;
        var within = (int)(elapsedMs % cycle);
        if (within < d0)
        {
            return 0;
        }

        return within < d0 + d1 ? 1 : 2;
    }

    private static DecodedSprite Build(int[] durationsMs, int repetitionCount)
    {
        var frames = new SpriteFrame[durationsMs.Length];
        for (var i = 0; i < durationsMs.Length; i++)
        {
            frames[i] = new SpriteFrame(new byte[4], 1, 1, TimeSpan.FromMilliseconds(durationsMs[i]));
        }

        return new DecodedSprite(frames, repetitionCount, SpriteFormat.Gif, new string('0', 64));
    }
}
