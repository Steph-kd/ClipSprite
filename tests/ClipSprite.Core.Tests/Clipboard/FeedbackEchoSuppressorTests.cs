using ClipSprite.Core.Clipboard;
using Xunit;

namespace ClipSprite.Core.Tests.Clipboard;

public sealed class FeedbackEchoSuppressorTests
{
    private const int Window = FeedbackEchoSuppressor.DefaultWindowMs;

    private sealed class Clock
    {
        public long Now { get; set; }

        public long Read() => Now;
    }

    private static FeedbackEchoSuppressor Create(Clock clock)
        => new(TimeSpan.FromMilliseconds(Window), clock.Read);

    [Fact]
    public void TheDocumentedDefaultsAre1500MillisecondsAnd32Entries()
    {
        Assert.Equal(1500, FeedbackEchoSuppressor.DefaultWindowMs);
        Assert.Equal(32, FeedbackEchoSuppressor.Capacity);
    }

    [Fact]
    public void ARepeatOfAnIntentlessCopyIsSuppressed()
    {
        var clock = new Clock { Now = 1_000 };
        var suppressor = Create(clock);

        Assert.False(suppressor.ShouldSuppress("h1", hasIntent: false));
        clock.Now += 400;

        Assert.True(suppressor.ShouldSuppress("h1", hasIntent: false));
    }

    [Fact]
    public void ARepeatIsSuppressedEvenIfTheRepeatItselfCarriesIntent()
    {
        // The paste that rewrites the clipboard can land inside the 500 ms chord
        // window; the first observation is what decides.
        var clock = new Clock { Now = 1_000 };
        var suppressor = Create(clock);

        suppressor.ShouldSuppress("h1", hasIntent: false);
        clock.Now += 200;

        Assert.True(suppressor.ShouldSuppress("h1", hasIntent: true));
    }

    [Fact]
    public void ARepeatOfAnIntendedCopyIsNotSuppressed()
    {
        var clock = new Clock { Now = 1_000 };
        var suppressor = Create(clock);

        Assert.False(suppressor.ShouldSuppress("h1", hasIntent: true));
        clock.Now += 200;

        Assert.False(suppressor.ShouldSuppress("h1", hasIntent: true));
    }

    [Fact]
    public void ARepeatAfterTheWindowIsNotSuppressedAndReArms()
    {
        var clock = new Clock { Now = 1_000 };
        var suppressor = Create(clock);

        suppressor.ShouldSuppress("h1", hasIntent: false);
        clock.Now += Window + 1;

        Assert.False(suppressor.ShouldSuppress("h1", hasIntent: false));

        // The expired observation seeded a new window from the latest sighting.
        clock.Now += 10;
        Assert.True(suppressor.ShouldSuppress("h1", hasIntent: false));
    }

    [Fact]
    public void TheWindowBoundaryItselfStillSuppresses()
    {
        var clock = new Clock { Now = 1_000 };
        var suppressor = Create(clock);

        suppressor.ShouldSuppress("h1", hasIntent: false);
        clock.Now += Window;

        Assert.True(suppressor.ShouldSuppress("h1", hasIntent: false));
    }

    [Fact]
    public void DifferentContentIsIndependent()
    {
        var clock = new Clock { Now = 1_000 };
        var suppressor = Create(clock);

        suppressor.ShouldSuppress("h1", hasIntent: false);

        Assert.False(suppressor.ShouldSuppress("h2", hasIntent: false));
        Assert.Equal(2, suppressor.Count);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void AHashlessEventIsNeverSuppressedAndNeverRecorded(string? hash)
    {
        var clock = new Clock { Now = 1_000 };
        var suppressor = Create(clock);

        Assert.False(suppressor.ShouldSuppress(hash, hasIntent: false));
        Assert.False(suppressor.ShouldSuppress(hash, hasIntent: false));
        Assert.Equal(0, suppressor.Count);
    }

    [Fact]
    public void ABurstOfRewritesIsStillOneCopy()
    {
        var clock = new Clock { Now = 1_000 };
        var suppressor = Create(clock);

        suppressor.ShouldSuppress("h1", hasIntent: false);

        for (var i = 0; i < 5; i++)
        {
            clock.Now += 50;
            Assert.True(suppressor.ShouldSuppress("h1", hasIntent: false));
        }
    }

    [Fact]
    public void TheTableIsBoundedAndEvictsTheOldestFirst()
    {
        var clock = new Clock { Now = 1_000 };
        var suppressor = Create(clock);

        for (var i = 0; i < FeedbackEchoSuppressor.Capacity; i++)
        {
            suppressor.ShouldSuppress($"h{i}", hasIntent: false);
            clock.Now += 1;
        }

        Assert.Equal(FeedbackEchoSuppressor.Capacity, suppressor.Count);

        // One more pushes h0 out; h1 stays.
        suppressor.ShouldSuppress("overflow", hasIntent: false);
        Assert.Equal(FeedbackEchoSuppressor.Capacity, suppressor.Count);

        clock.Now += 10;
        Assert.False(suppressor.ShouldSuppress("h0", hasIntent: false)); // h0 was the oldest
        Assert.True(suppressor.ShouldSuppress("h31", hasIntent: false)); // the newest still suppresses
        Assert.Equal(FeedbackEchoSuppressor.Capacity, suppressor.Count);
    }

    [Fact]
    public void ResetForgetsEverything()
    {
        var clock = new Clock { Now = 1_000 };
        var suppressor = Create(clock);

        suppressor.ShouldSuppress("h1", hasIntent: false);
        suppressor.Reset();

        Assert.Equal(0, suppressor.Count);
        Assert.False(suppressor.ShouldSuppress("h1", hasIntent: false));
    }

    [Fact]
    public void ANegativeWindowIsRejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new FeedbackEchoSuppressor(TimeSpan.FromMilliseconds(-1), () => 0));
    }

    [Fact]
    public void ANullClockIsRejected()
    {
        Assert.Throws<ArgumentNullException>(
            () => new FeedbackEchoSuppressor(TimeSpan.FromMilliseconds(Window), null!));
    }
}
