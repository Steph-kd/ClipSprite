using ClipSprite.Core.Supervision;
using Xunit;

namespace ClipSprite.Core.Tests.Supervision;

/// <summary>
/// Task M2-4H H-2: the supervisor's decision table, tested without a process.
/// </summary>
public sealed class SupervisorPolicyTests
{
    private const int Threshold = SupervisorContract.StallThresholdMs;

    private static SupervisorDecision Decide(
        bool processAlive = true,
        long heartbeatAgeMs = 1000,
        bool autoRestart = true,
        bool restartRequested = false,
        bool exitRequested = false,
        int restartsInWindow = 0,
        int maxRestarts = SupervisorContract.MaxRestartsPerWindow) =>
        SupervisorPolicy.Decide(
            processAlive,
            heartbeatAgeMs,
            autoRestart,
            restartRequested,
            exitRequested,
            restartsInWindow,
            maxRestarts,
            Threshold);

    [Fact]
    public void AFreshHeartbeatDecidesNothing()
        => Assert.Equal(SupervisorAction.None, Decide(heartbeatAgeMs: 1000).Action);

    [Fact]
    public void TheHeartbeatMayReachTheThresholdWithoutAScene()
    {
        var decision = Decide(heartbeatAgeMs: Threshold);

        Assert.Equal(SupervisorAction.None, decision.Action);
        Assert.Equal(SupervisorPolicy.ReasonAlive, decision.Reason);
    }

    [Fact]
    public void AHeartbeatOlderThanTwentySecondsRestartsTheProcess()
    {
        var decision = Decide(heartbeatAgeMs: Threshold + 1);

        Assert.Equal(SupervisorAction.Restart, decision.Action);
        Assert.Equal(SupervisorPolicy.ReasonStalled, decision.Reason);
    }

    [Fact]
    public void WithAutoRestartOffTheSupervisorOnlyReportsTheStall()
    {
        var decision = Decide(heartbeatAgeMs: Threshold + 5000, autoRestart: false);

        Assert.Equal(SupervisorAction.Detected, decision.Action);
        Assert.Equal(SupervisorPolicy.ReasonAutoRestartOff, decision.Reason);
    }

    [Fact]
    public void TheFourthRestartInsideAnHourIsRefused()
    {
        var allowed = Decide(heartbeatAgeMs: Threshold + 1, restartsInWindow: 2);
        var refused = Decide(heartbeatAgeMs: Threshold + 1, restartsInWindow: 3);

        Assert.Equal(SupervisorAction.Restart, allowed.Action);
        Assert.Equal(SupervisorAction.GiveUp, refused.Action);
        Assert.Equal(SupervisorPolicy.ReasonBudgetSpent, refused.Reason);
    }

    [Fact]
    public void AManualRestartRequestWinsOverAFreshHeartbeat()
    {
        var decision = Decide(heartbeatAgeMs: 0, restartRequested: true);

        Assert.Equal(SupervisorAction.Restart, decision.Action);
        Assert.Equal(SupervisorPolicy.ReasonRestartRequested, decision.Reason);
    }

    [Fact]
    public void AManualRestartRequestIsHonouredEvenWithAutoRestartOff()
    {
        var decision = Decide(heartbeatAgeMs: 0, restartRequested: true, autoRestart: false);

        Assert.Equal(SupervisorAction.Restart, decision.Action);
    }

    [Fact]
    public void AProcessThatExitedEndsTheSupervisorWithoutRestarting()
    {
        var decision = Decide(processAlive: false);

        Assert.Equal(SupervisorAction.ExitNormal, decision.Action);
        Assert.Equal(SupervisorPolicy.ReasonProcessExited, decision.Reason);
    }

    [Fact]
    public void AnExitMarkerEndsTheSupervisorEvenWhileTheProcessIsAlive()
    {
        var decision = Decide(exitRequested: true);

        Assert.Equal(SupervisorAction.ExitSignal, decision.Action);
        Assert.Equal(SupervisorPolicy.ReasonExitMarker, decision.Reason);
    }

    [Fact]
    public void TheRestartWindowCountsOnlyTheLastHour()
    {
        const long now = 10_000_000;

        var recent = SupervisorPolicy.CountInWindow(
            [now - 1000, now - 60_000, now - 3_500_000],
            now,
            windowSeconds: 3600);

        var stale = SupervisorPolicy.CountInWindow(
            [now - 3_600_001, now - 7_000_000],
            now,
            windowSeconds: 3600);

        Assert.Equal(3, recent);
        Assert.Equal(0, stale);
    }

    [Fact]
    public void TheContractMatchesTheTaskBook()
    {
        Assert.Equal(2000, SupervisorContract.PollIntervalMs);
        Assert.Equal(20000, SupervisorContract.StallThresholdMs);
        Assert.Equal(3, SupervisorContract.MaxRestartsPerWindow);
        Assert.Equal(3600, SupervisorContract.WindowSeconds);
        Assert.Equal(5000, SupervisorContract.GracefulExitMs);
        Assert.Equal("heartbeat", SupervisorContract.HeartbeatFileName);
        Assert.Equal("supervisor-restart-", SupervisorContract.RestartReportPrefix);
        Assert.Equal("supervisor-detected-", SupervisorContract.DetectedReportPrefix);
        Assert.Equal("supervisor-give-up.txt", SupervisorContract.GiveUpFileName);
        Assert.Equal("--watch-pid", SupervisorContract.WatchPidSwitch);
        Assert.Equal("--restarted-by-supervisor", SupervisorContract.RestartedBySupervisorSwitch);
        Assert.Equal("--supervisor-pid", SupervisorContract.SupervisorPidSwitch);
    }
}