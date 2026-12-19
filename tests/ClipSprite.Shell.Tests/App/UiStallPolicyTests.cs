using ClipSprite.Shell.App;
using Xunit;

namespace ClipSprite.Shell.Tests.App;

/// <summary>
/// The watchdog decision table (task M2-4C, P0-D4): warn once at 5 s, offer
/// the restart escape while warned and the hourly budget lasts, and never
/// warn twice for one episode.
/// </summary>
public sealed class UiStallPolicyTests
{
    [Fact]
    public void BelowThreshold_IsNone()
    {
        Assert.Equal(UiStallAction.None, UiStallPolicy.Decide(0, alreadyWarned: false, restartsInLastHour: 0));
        Assert.Equal(UiStallAction.None, UiStallPolicy.Decide(4_999, alreadyWarned: false, restartsInLastHour: 0));
    }

    [Fact]
    public void AtThreshold_Unwarned_IsWarn()
    {
        Assert.Equal(UiStallAction.Warn, UiStallPolicy.Decide(5_000, alreadyWarned: false, restartsInLastHour: 0));
    }

    [Fact]
    public void AboveThreshold_Unwarned_IsWarn()
    {
        Assert.Equal(UiStallAction.Warn, UiStallPolicy.Decide(30_000, alreadyWarned: false, restartsInLastHour: 0));
    }

    [Fact]
    public void AlreadyWarned_BelowBudget_IsRecover()
    {
        Assert.Equal(UiStallAction.Recover, UiStallPolicy.Decide(5_000, alreadyWarned: true, restartsInLastHour: 0));
        Assert.Equal(UiStallAction.Recover, UiStallPolicy.Decide(12_345, alreadyWarned: true, restartsInLastHour: 2));
    }

    [Fact]
    public void AlreadyWarned_AtBudget_IsNone()
    {
        // The task book: 上限 3 次/小时，超出只提示不重启.
        Assert.Equal(UiStallAction.None, UiStallPolicy.Decide(6_000, alreadyWarned: true, restartsInLastHour: 3));
    }

    [Fact]
    public void AlreadyWarned_AboveBudget_IsNone()
    {
        Assert.Equal(UiStallAction.None, UiStallPolicy.Decide(60_000, alreadyWarned: true, restartsInLastHour: 4));
    }

    [Fact]
    public void NeverWarned_IsNeverBlockedByTheRestartBudget()
    {
        // The budget caps restart offers, not warnings: a fresh episode must
        // still warn even if the previous hour used the whole budget.
        Assert.Equal(UiStallAction.Warn, UiStallPolicy.Decide(5_000, alreadyWarned: false, restartsInLastHour: 3));
    }

    [Fact]
    public void NegativeStall_IsNone()
    {
        // Clock rollback between the pulse and the check: treat as "not stalled".
        Assert.Equal(UiStallAction.None, UiStallPolicy.Decide(-1, alreadyWarned: false, restartsInLastHour: 0));
    }

    [Fact]
    public void Boundary_ArithmeticIsExact()
    {
        // 4,999.9 truncated to 4,999 by the caller -> None; 5,000 exactly -> Warn.
        Assert.Equal(UiStallAction.None, UiStallPolicy.Decide(4_999, alreadyWarned: true, restartsInLastHour: 0));
        Assert.Equal(UiStallAction.Recover, UiStallPolicy.Decide(5_000, alreadyWarned: true, restartsInLastHour: 0));
    }

    [Fact]
    public void ThresholdConstants_MatchTaskBook()
    {
        Assert.Equal(5_000, UiStallPolicy.WarnThresholdMs);
        Assert.Equal(3, UiStallPolicy.RestartLimitPerHour);
    }
}
