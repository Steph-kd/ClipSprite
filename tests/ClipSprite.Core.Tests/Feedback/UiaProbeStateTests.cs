using ClipSprite.Core.Feedback;
using Xunit;

namespace ClipSprite.Core.Tests.Feedback;

/// <summary>
/// Task M2-4I-R1 B-7: breaker state is kept per target process, at most eight
/// targets, least-recently-used evicted.
/// </summary>
public sealed class UiaProbeStateTests
{
    [Fact]
    public void FailuresAreCountedPerTargetProcess()
    {
        var state = new UiaProbeState();

        // Two failures on process 100 would open the breaker for process 100...
        state.RecordCountedFailure(100, nowMs: 10);
        state.RecordCountedFailure(100, nowMs: 20);

        var (lastFailure100, consecutive100) = state.Snapshot(100);
        Assert.Equal(20, lastFailure100);
        Assert.Equal(2, consecutive100);

        // ...but process 200 has its own history: a copy from it must not be
        // degraded by process 100's slowness.
        var (lastFailure200, consecutive200) = state.Snapshot(200);
        Assert.Equal(0, lastFailure200);
        Assert.Equal(0, consecutive200);

        // A success on 100 clears only 100's history.
        state.RecordSuccess(100);
        var (lastFailureAfter, consecutiveAfter) = state.Snapshot(100);
        Assert.Equal(0, lastFailureAfter);
        Assert.Equal(0, consecutiveAfter);
    }

    [Fact]
    public void TheStateKeepsAtMostEightTargets()
    {
        var state = new UiaProbeState();

        for (var pid = 1; pid <= UiaProbeState.MaxTargets; pid++)
        {
            state.RecordCountedFailure(pid, nowMs: pid * 10);
        }

        // Touch pid 1 (its failure count bumps too) so it stays most recently
        // used, then spill with one more: pid 2, the least recently used, is
        // the one evicted.
        state.RecordCountedFailure(1, nowMs: 1000);
        state.RecordCountedFailure(UiaProbeState.MaxTargets + 1, nowMs: 2000);

        var survivedOne = state.Snapshot(1).ConsecutiveFailures >= 2;
        var evictedTwo = state.Snapshot(2).ConsecutiveFailures == 0;
        var survivorCount = 0;
        for (var pid = 1; pid <= UiaProbeState.MaxTargets + 1; pid++)
        {
            if (state.Snapshot(pid).ConsecutiveFailures > 0)
            {
                survivorCount++;
            }
        }

        Assert.True(survivedOne, "the touched target must survive");
        Assert.True(evictedTwo, "the least recently used target must be evicted");
        Assert.Equal(UiaProbeState.MaxTargets, survivorCount);
    }
}
