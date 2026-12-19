using ClipSprite.Shell.App;
using Xunit;

namespace ClipSprite.Shell.Tests.App;

/// <summary>
/// The heartbeat holder (task M2-4C, P0-D1): pulse updates the timestamp,
/// StalledForMs grows without pulses, and a later pulse resets the stall.
/// </summary>
public sealed class UiHeartbeatTests
{
    [Fact]
    public void FreshHeartbeat_HasZeroStall()
    {
        var heartbeat = new UiHeartbeat(nowMs: 1_000);
        Assert.Equal(0, heartbeat.StalledForMs(1_000));
        Assert.Equal(1_000, heartbeat.LastPulseMs);
    }

    [Fact]
    public void StalledForMs_GrowsWithNow()
    {
        var heartbeat = new UiHeartbeat(nowMs: 1_000);
        Assert.Equal(500, heartbeat.StalledForMs(1_500));
        Assert.Equal(5_000, heartbeat.StalledForMs(6_000));
    }

    [Fact]
    public void Pulse_ResetsTheStall()
    {
        var heartbeat = new UiHeartbeat(nowMs: 1_000);
        Assert.Equal(5_000, heartbeat.StalledForMs(6_000));

        heartbeat.Pulse();
        var after = Environment.TickCount64;
        Assert.Equal(0, heartbeat.StalledForMs(after));
        Assert.Equal(after, heartbeat.LastPulseMs);
    }

    [Fact]
    public void ClockRollback_NegativeStallIsReportedAsIs()
    {
        // The watchdog clamps; the holder reports the raw difference, so a
        // rollback is visible in logs instead of silently hidden.
        var heartbeat = new UiHeartbeat(nowMs: 2_000);
        Assert.Equal(-500, heartbeat.StalledForMs(1_500));
    }

    [Fact]
    public void Describe_ContainsBothNumbers()
    {
        var heartbeat = new UiHeartbeat(nowMs: 1_000);
        var text = heartbeat.Describe(6_000);
        Assert.Contains("stalledForMs=5000", text, StringComparison.Ordinal);
        Assert.Contains("lastPulse=1000", text, StringComparison.Ordinal);
    }

    [Fact]
    public void PulseInterval_MatchesTaskBook()
    {
        Assert.Equal(500, UiHeartbeat.PulseIntervalMs);
    }
}
