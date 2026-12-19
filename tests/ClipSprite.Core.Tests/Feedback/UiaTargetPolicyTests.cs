using ClipSprite.Core.Feedback;
using Xunit;

namespace ClipSprite.Core.Tests.Feedback;

/// <summary>
/// The self-target rule, as the task book pins it: only a non-zero target pid
/// that exactly equals our own pid is a self-target; 0 is unknown and every
/// other value (including negatives and extremes) is judged by exact equality.
/// </summary>
public sealed class UiaTargetPolicyTests
{
    [Fact]
    public void ZeroTargetPid_IsUnknownAndNeverSelf()
    {
        Assert.False(UiaTargetPolicy.IsSelfTarget(0, 1234));
        Assert.False(UtaIsSelf(0, 0));
    }

    [Fact]
    public void EqualNonZeroPids_AreSelfTarget()
    {
        Assert.True(UiaTargetPolicy.IsSelfTarget(4196, 4196));
    }

    [Fact]
    public void DifferentPids_AreExternal()
    {
        Assert.False(UiaTargetPolicy.IsSelfTarget(4196, 88));
        Assert.False(UtaIsSelf(88, 4196));
    }

    [Fact]
    public void NegativeTargetPid_IsOnlySelfWhenItEqualsSelfPid()
    {
        // Win32 never returns a negative pid, but the pure contract judges by
        // exact equality: a negative self pid (a test double) against the same
        // negative target still matches, unlike the 0/unknown case.
        Assert.True(UtaIsSelf(-7, -7));
        Assert.False(UtaIsSelf(-7, 7));
    }

    [Fact]
    public void IntMaxValue_FollowsExactEquality()
    {
        Assert.True(UtaIsSelf(int.MaxValue, int.MaxValue));
        Assert.False(UtaIsSelf(int.MaxValue, int.MaxValue - 1));
        Assert.False(UtaIsSelf(int.MaxValue, int.MinValue));
    }

    [Fact]
    public void IntMinValue_FollowsExactEquality()
    {
        Assert.True(UtaIsSelf(int.MinValue, int.MinValue));
        Assert.False(UtaIsSelf(int.MinValue, 0));
    }

    [Fact]
    public void DescribeTarget_NamesUnknownSelfAndExternal()
    {
        var unknown = UiaTargetPolicy.DescribeTarget(0, 1234);
        Assert.Contains("unknown", unknown, StringComparison.Ordinal);
        Assert.Contains("target-pid=0", unknown, StringComparison.Ordinal);
        Assert.Contains("selfPid=1234", unknown, StringComparison.Ordinal);

        var self = UiaTargetPolicy.DescribeTarget(55, 55);
        Assert.StartsWith("self ", self, StringComparison.Ordinal);
        Assert.Contains("targetPid=55", self, StringComparison.Ordinal);
        Assert.Contains("selfPid=55", self, StringComparison.Ordinal);

        var external = UiaTargetPolicy.DescribeTarget(9, 55);
        Assert.StartsWith("external ", external, StringComparison.Ordinal);
        Assert.Contains("targetPid=9", external, StringComparison.Ordinal);
        Assert.Contains("selfPid=55", external, StringComparison.Ordinal);
    }

    /// <summary>Alias so every case goes through the same public entry.</summary>
    private static bool UtaIsSelf(int target, int self) => UiaTargetPolicy.IsSelfTarget(target, self);
}
