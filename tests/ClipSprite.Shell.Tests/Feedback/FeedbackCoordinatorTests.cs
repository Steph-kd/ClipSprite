using ClipSprite.Shell.Feedback;
using Xunit;

namespace ClipSprite.Shell.Tests.Feedback;

public sealed class FeedbackCoordinatorTests
{
    /// <summary>Records what the coordinator asked for; creates no window.</summary>
    private sealed class RecordingSurface : IFeedbackSurface
    {
        public bool IsVisible { get; private set; }

        public int WindowsCreated { get; private set; }

        public List<(int Generation, FeedbackPlan Plan, long DurationMs)> Shows { get; } = [];

        public List<(int Generation, FeedbackPlan Plan, long DurationMs, long FadeMs)> Fades { get; } = [];

        public int HideCount { get; private set; }

        public bool Disposed { get; private set; }

        public void Show(int generation, FeedbackPlan plan, long totalDurationMs)
        {
            // One window for the surface's whole life: this is the only place a
            // window would come into existence, and it happens at most once.
            if (WindowsCreated == 0)
            {
                WindowsCreated = 1;
            }

            Shows.Add((generation, plan, totalDurationMs));
            IsVisible = true;
        }

        public void CrossFade(int generation, FeedbackPlan plan, long totalDurationMs, long fadeMs)
        {
            Assert.Equal(1, WindowsCreated);
            Fades.Add((generation, plan, totalDurationMs, fadeMs));
            IsVisible = true;
        }

        public void Hide()
        {
            HideCount++;
            IsVisible = false;
        }

        public int WarmUpCount { get; private set; }

        public void WarmUp()
        {
            // A warm-up is not a show: it may not create a window, may not put
            // anything on screen and may not be counted as either.
            WarmUpCount++;
        }

        public void Dispose() => Disposed = true;
    }

    private static FeedbackPlan Plan => new(true, true, true);

    [Fact]
    public void TheFirstEventCreatesExactlyOneWindow()
    {
        var surface = new RecordingSurface();
        using var coordinator = new FeedbackCoordinator(surface);

        var outcome = coordinator.Present(Plan, nowMs: 0, totalDurationMs: 1200);

        Assert.Equal(FeedbackOutcome.Created, outcome);
        Assert.Equal(1, coordinator.WindowCreatedCount);
        Assert.Equal(1, surface.WindowsCreated);
        Assert.Single(surface.Shows);
        Assert.True(coordinator.IsVisible);
    }

    [Fact]
    public void ASecondEventInsideTheWindowCrossFadesInsteadOfCreating()
    {
        var surface = new RecordingSurface();
        using var coordinator = new FeedbackCoordinator(surface);

        coordinator.Present(Plan, nowMs: 0, totalDurationMs: 1200);
        var outcome = coordinator.Present(Plan, nowMs: 400, totalDurationMs: 1200);

        Assert.Equal(FeedbackOutcome.CrossFaded, outcome);
        Assert.Equal(1, coordinator.WindowCreatedCount);
        Assert.Equal(1, coordinator.CrossFadeCount);
        Assert.Single(surface.Shows);
        Assert.Single(surface.Fades);
        Assert.Equal(FeedbackTiming.CrossFadeMs(1200), surface.Fades[0].FadeMs);
    }

    [Fact]
    public void ASecondEventPastTheWindowRestartsOnTheSameWindow()
    {
        var surface = new RecordingSurface();
        using var coordinator = new FeedbackCoordinator(surface);

        coordinator.Present(Plan, nowMs: 0, totalDurationMs: 1200);
        var outcome = coordinator.Present(Plan, nowMs: 900, totalDurationMs: 1200);

        Assert.Equal(FeedbackOutcome.Restarted, outcome);
        Assert.Equal(1, coordinator.WindowCreatedCount);
        Assert.Equal(2, coordinator.ShowCount);
        Assert.Equal(0, coordinator.CrossFadeCount);
        Assert.Equal(2, surface.Shows.Count);
    }

    [Fact]
    public void ManyEventsNeverProduceASecondWindow()
    {
        var surface = new RecordingSurface();
        using var coordinator = new FeedbackCoordinator(surface);

        for (var i = 0; i < 40; i++)
        {
            coordinator.Present(Plan, nowMs: i * 130, totalDurationMs: 1200);
        }

        Assert.Equal(1, coordinator.WindowCreatedCount);
        Assert.Equal(1, surface.WindowsCreated);
        Assert.Equal(40, coordinator.ShowCount + coordinator.CrossFadeCount);
    }

    [Fact]
    public void APlanThatShowsNothingHidesAndCreatesNoWindow()
    {
        var surface = new RecordingSurface();
        using var coordinator = new FeedbackCoordinator(surface);

        var outcome = coordinator.Present(FeedbackPlan.Silent, nowMs: 0, totalDurationMs: 1200);

        Assert.Equal(FeedbackOutcome.Silent, outcome);
        Assert.Equal(0, coordinator.WindowCreatedCount);
        Assert.Equal(0, surface.WindowsCreated);
        Assert.Empty(surface.Shows);
        Assert.False(coordinator.IsVisible);
    }

    [Fact]
    public void ASilencedEventHidesARunningOverlay()
    {
        var surface = new RecordingSurface();
        using var coordinator = new FeedbackCoordinator(surface);

        coordinator.Present(Plan, nowMs: 0, totalDurationMs: 1200);
        var outcome = coordinator.Present(FeedbackPlan.Silent, nowMs: 200, totalDurationMs: 1200);

        Assert.Equal(FeedbackOutcome.Silent, outcome);
        Assert.Equal(1, coordinator.HideCount);
        Assert.Equal(1, surface.HideCount);
        Assert.False(coordinator.IsVisible);
        Assert.Equal(1, coordinator.WindowCreatedCount);
    }

    [Fact]
    public void AfterAHideTheNextEventReusesTheWindowWithoutCreatingAnother()
    {
        var surface = new RecordingSurface();
        using var coordinator = new FeedbackCoordinator(surface);

        coordinator.Present(Plan, nowMs: 0, totalDurationMs: 1200);
        coordinator.Present(FeedbackPlan.Silent, nowMs: 100, totalDurationMs: 1200);
        var outcome = coordinator.Present(Plan, nowMs: 200, totalDurationMs: 1200);

        Assert.Equal(FeedbackOutcome.Created, outcome);
        Assert.Equal(1, coordinator.WindowCreatedCount);
        Assert.Equal(1, surface.WindowsCreated);
        Assert.Equal(2, coordinator.ShowCount);
    }

    [Fact]
    public void EveryAnimationGetsItsOwnGeneration()
    {
        var surface = new RecordingSurface();
        using var coordinator = new FeedbackCoordinator(surface);

        coordinator.Present(Plan, nowMs: 0, totalDurationMs: 1200);
        coordinator.Present(Plan, nowMs: 100, totalDurationMs: 1200);
        coordinator.Present(Plan, nowMs: 900, totalDurationMs: 1200);

        // 1 is created, 2 blends into it, 3 restarts the same window because
        // 800 ms had passed since the last trigger.
        Assert.Equal(3, coordinator.Generation);
        Assert.Equal(new[] { 1, 3 }, surface.Shows.Select(s => s.Generation));
        Assert.Equal(new[] { 2 }, surface.Fades.Select(f => f.Generation));
    }

    [Fact]
    public void ASilentPlanDoesNotAdvanceTheGeneration()
    {
        var surface = new RecordingSurface();
        using var coordinator = new FeedbackCoordinator(surface);

        coordinator.Present(Plan, nowMs: 0, totalDurationMs: 1200);
        coordinator.Present(FeedbackPlan.Silent, nowMs: 50, totalDurationMs: 1200);

        Assert.Equal(1, coordinator.Generation);
    }

    [Fact]
    public void DismissingTwiceHidesOnce()
    {
        var surface = new RecordingSurface();
        using var coordinator = new FeedbackCoordinator(surface);

        coordinator.Present(Plan, nowMs: 0, totalDurationMs: 1200);
        coordinator.Dismiss();
        coordinator.Dismiss();

        Assert.Equal(1, coordinator.HideCount);
    }

    [Fact]
    public void DisposeIsIdempotentAndReleasesTheSurface()
    {
        var surface = new RecordingSurface();
        var coordinator = new FeedbackCoordinator(surface);

        coordinator.Present(Plan, nowMs: 0, totalDurationMs: 1200);
        coordinator.Dispose();
        coordinator.Dispose();

        Assert.True(surface.Disposed);
        Assert.Throws<ObjectDisposedException>(() => coordinator.Present(Plan, nowMs: 10, totalDurationMs: 1200));
    }

    [Fact]
    public void TheCrossFadeFloorLiftsTheShortestDuration()
    {
        Assert.Equal(80, FeedbackTiming.CrossFadeMs(600));
        Assert.Equal(144, FeedbackTiming.CrossFadeMs(1200));
        Assert.Equal(480, FeedbackTiming.CrossFadeMs(4000));
    }

    [Theory]
    [InlineData(0, 1200, true)]
    [InlineData(599, 1200, true)]
    [InlineData(600, 1200, false)]
    [InlineData(900, 1200, false)]
    [InlineData(299, 600, true)]
    [InlineData(300, 600, false)]
    public void TheReuseWindowIsHalfTheTotalDuration(long elapsed, long total, bool expected)
    {
        Assert.Equal(expected, FeedbackTiming.ShouldReuse(elapsed, total));
    }

    [Fact]
    public void TheWarmUpIsNotAShow()
    {
        var surface = new RecordingSurface();
        using var coordinator = new FeedbackCoordinator(surface);

        coordinator.WarmUp();

        Assert.Equal(1, surface.WarmUpCount);
        Assert.Equal(0, surface.WindowsCreated);
        Assert.Empty(surface.Shows);
        Assert.Empty(surface.Fades);
        Assert.Equal(0, surface.HideCount);
        Assert.False(coordinator.IsVisible);
        Assert.Equal(0, coordinator.WindowCreatedCount);
        Assert.Equal(0, coordinator.ShowCount);
    }

    [Fact]
    public void TheWarmUpMayRunMoreThanOnce()
    {
        var surface = new RecordingSurface();
        using var coordinator = new FeedbackCoordinator(surface);

        coordinator.WarmUp();
        coordinator.WarmUp();

        Assert.Equal(2, surface.WarmUpCount);
        Assert.Equal(0, coordinator.WindowCreatedCount);
    }

    [Fact]
    public void AWarmedUpCoordinatorStillCreatesItsWindowOnTheFirstEvent()
    {
        // The point of the warm-up: the first copy must take the created path,
        // not cross-fade into a window that was never on screen.
        var surface = new RecordingSurface();
        using var coordinator = new FeedbackCoordinator(surface);

        coordinator.WarmUp();

        var outcome = coordinator.Present(Plan, nowMs: 0, totalDurationMs: 1200);

        Assert.Equal(FeedbackOutcome.Created, outcome);
        Assert.Equal(1, coordinator.WindowCreatedCount);
        Assert.Equal(1, coordinator.ShowCount);
        Assert.Empty(surface.Fades);
    }

    [Fact]
    public void TheWarmUpRefusesToRunAfterDispose()
    {
        var surface = new RecordingSurface();
        var coordinator = new FeedbackCoordinator(surface);
        coordinator.Dispose();

        Assert.Throws<ObjectDisposedException>(() => coordinator.WarmUp());
        Assert.Equal(0, surface.WarmUpCount);
    }
}
