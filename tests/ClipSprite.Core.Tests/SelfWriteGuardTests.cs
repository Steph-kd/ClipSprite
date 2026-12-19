using ClipSprite.Core.Clipboard;
using Xunit;

namespace ClipSprite.Core.Tests;

public class SelfWriteGuardTests
{
    private const uint SelfPid = 1111;
    private const uint OtherPid = 2222;

    private long _now = 1_000;
    private long _sequence = 42;

    private SelfWriteGuard CreateGuard(int lifetimeMilliseconds = 1500) =>
        new(TimeSpan.FromMilliseconds(lifetimeMilliseconds), () => _sequence, () => _now);

    // Rule 1 ------------------------------------------------------------------
    [Fact]
    public void NoPendingMarker_DoesNotSuppress()
    {
        var guard = CreateGuard();

        var decision = guard.Evaluate(SelfPid, SelfPid, _sequence + 1);

        Assert.False(decision.Suppress);
        Assert.Equal("no-pending", decision.Reason);
    }

    [Fact]
    public void NoPendingMarker_NullOwner_ReportsForeignNullOwner()
    {
        // S5's shape: the guard is idle and another process writes with a NULL
        // owner. The reason has to say so, not just "no-pending".
        var guard = CreateGuard();

        var decision = guard.Evaluate(0, SelfPid, _sequence + 1);

        Assert.False(decision.Suppress);
        Assert.Equal("foreign-null-owner", decision.Reason);
    }

    // Rule 2 ------------------------------------------------------------------
    [Fact]
    public void PendingMarker_OlderThanLifetime_ExpiresAndDoesNotSuppress()
    {
        var guard = CreateGuard();
        guard.Arm(_sequence);

        _now += 1501;

        var decision = guard.Evaluate(SelfPid, SelfPid, _sequence + 1);

        Assert.False(decision.Suppress);
        Assert.Equal("pending-expired", decision.Reason);
        Assert.False(guard.IsArmed);
    }

    [Fact]
    public void PendingMarker_ExactlyAtLifetime_IsStillLive()
    {
        var guard = CreateGuard();
        guard.Arm(_sequence);

        _now += 1500;

        var decision = guard.Evaluate(OtherPid, SelfPid, _sequence + 1);

        Assert.False(decision.Suppress);
        Assert.Equal("foreign-owner", decision.Reason);
        Assert.True(guard.IsArmed);
    }

    [Fact]
    public void Expiry_ClearsMarker_SoTheNextNotificationIsNoPending()
    {
        var guard = CreateGuard();
        guard.Arm(_sequence);
        _now += 5000;

        _ = guard.Evaluate(SelfPid, SelfPid, _sequence + 1);
        var second = guard.Evaluate(SelfPid, SelfPid, _sequence + 2);

        Assert.Equal("no-pending", second.Reason);
    }

    // Rule 3 ------------------------------------------------------------------
    [Fact]
    public void OwnerIsSelf_SuppressesAndClears()
    {
        var guard = CreateGuard();
        guard.Arm(_sequence);

        var decision = guard.Evaluate(SelfPid, SelfPid, _sequence + 1);

        Assert.True(decision.Suppress);
        Assert.Equal("self-owner", decision.Reason);
        Assert.False(guard.IsArmed);
    }

    [Fact]
    public void OwnerIsSelf_SuppressesEvenWithoutSequenceAdvance()
    {
        var guard = CreateGuard();
        guard.Arm(_sequence);

        var decision = guard.Evaluate(SelfPid, SelfPid, _sequence);

        Assert.True(decision.Suppress);
        Assert.Equal("self-owner", decision.Reason);
    }

    // Rule 4 ------------------------------------------------------------------
    [Fact]
    public void NullOwner_WithSequenceAdvance_IsSuppressedAsSelfNullOwner()
    {
        // A NULL-owner write of our own moves the counter past the armed value;
        // that advance is the only signal that distinguishes it from another
        // application's NULL-owner write.
        var guard = CreateGuard();
        guard.Arm(_sequence);

        var decision = guard.Evaluate(0, SelfPid, _sequence + 1);

        Assert.True(decision.Suppress);
        Assert.Equal("self-null-owner", decision.Reason);
        Assert.False(guard.IsArmed);
    }

    [Fact]
    public void NullOwner_WithoutSequenceSource_IsTreatedAsForeign()
    {
        // Without a sequence source rule 4 cannot run at all, and the safe default
        // is "external": a missed suppression re-reads our own text, a wrong
        // suppression loses another application's.
        var guard = CreateGuard();
        guard.Arm(SelfWriteGuard.UnknownSequence);

        var decision = guard.Evaluate(0, SelfPid, 999);

        Assert.False(decision.Suppress);
        Assert.Equal("foreign-null-owner", decision.Reason);
        Assert.True(guard.IsArmed);
    }

    [Fact]
    public void SelfWrite_ThroughOurWindowOwner_IsSuppressedRegardlessOfSequence()
    {
        // The supported self-write path: ClipboardWriter writes with the message
        // window as owner, so the owner pid is ours and the sequence value is
        // irrelevant.
        var guard = CreateGuard();
        guard.Arm(_sequence);

        var staleSequence = guard.Evaluate(SelfPid, SelfPid, _sequence);
        var armed = CreateGuard();
        armed.Arm(_sequence);
        var movedSequence = armed.Evaluate(SelfPid, SelfPid, _sequence + 7);

        Assert.Equal("self-owner", staleSequence.Reason);
        Assert.True(movedSequence.Suppress);
        Assert.Equal("self-owner", movedSequence.Reason);
    }

    // Rule 5 ------------------------------------------------------------------
    [Fact]
    public void ForeignNullOwner_WithoutSequenceAdvance_DoesNotSuppressAndKeepsMarker()
    {
        var guard = CreateGuard();
        guard.Arm(_sequence);

        var decision = guard.Evaluate(0, SelfPid, _sequence);

        Assert.False(decision.Suppress);
        Assert.Equal("foreign-null-owner", decision.Reason);
        Assert.True(guard.IsArmed);
    }

    [Fact]
    public void ForeignNullOwner_BehindArmedSequence_DoesNotSuppress()
    {
        var guard = CreateGuard();
        guard.Arm(_sequence);

        var decision = guard.Evaluate(0, SelfPid, _sequence - 1);

        Assert.False(decision.Suppress);
        Assert.Equal("foreign-null-owner", decision.Reason);
        Assert.True(guard.IsArmed);
    }

    [Fact]
    public void ArmedGuard_ClaimsTheNextNullOwnerWrite_WhoeverMadeIt()
    {
        // The accepted cost of rule 4, pinned down so it cannot drift silently: a
        // NULL-owner write that lands while our marker is armed is claimed as ours,
        // because ownership and sequence are all the notification offers. S5 runs
        // with an idle guard for that reason; the residual risk (an external copy
        // inside our own write window) is recorded in the task evidence.
        var guard = CreateGuard();
        guard.Arm(_sequence);

        var decision = guard.Evaluate(0, SelfPid, _sequence + 1);

        Assert.True(decision.Suppress);
        Assert.Equal("self-null-owner", decision.Reason);
    }

    // Rule 6 ------------------------------------------------------------------
    [Fact]
    public void ForeignOwner_DoesNotSuppressAndKeepsMarker()
    {
        var guard = CreateGuard();
        guard.Arm(_sequence);

        var decision = guard.Evaluate(OtherPid, SelfPid, _sequence + 1);

        Assert.False(decision.Suppress);
        Assert.Equal("foreign-owner", decision.Reason);
        Assert.True(guard.IsArmed);
    }

    [Fact]
    public void ForeignWrite_ThenRealSelfWrite_IsStillSuppressed()
    {
        // The whole point of rules 5/6: a foreign write must not consume the
        // marker, or the notification for our own write would trigger feedback.
        var guard = CreateGuard();
        guard.Arm(_sequence);

        var foreign = guard.Evaluate(OtherPid, SelfPid, _sequence + 1);
        var self = guard.Evaluate(SelfPid, SelfPid, _sequence + 2);

        Assert.Equal("foreign-owner", foreign.Reason);
        Assert.True(self.Suppress);
        Assert.Equal("self-owner", self.Reason);
    }

    // Housekeeping ------------------------------------------------------------
    [Fact]
    public void Reset_ReturnsToNoPending()
    {
        var guard = CreateGuard();
        guard.Arm(_sequence);
        guard.Reset();

        var decision = guard.Evaluate(SelfPid, SelfPid, _sequence + 1);

        Assert.False(guard.IsArmed);
        Assert.Equal("no-pending", decision.Reason);
    }

    [Fact]
    public void Arm_ReplacesThePreviousMarker()
    {
        var guard = CreateGuard();
        guard.Arm(_sequence);
        guard.Arm(_sequence + 10);

        // Re-arming keeps the marker pending; what suppresses is the owner, not
        // the sequence value recorded at arm time.
        var foreign = guard.Evaluate(OtherPid, SelfPid, _sequence + 5);
        var self = guard.Evaluate(SelfPid, SelfPid, _sequence + 11);

        Assert.Equal("foreign-owner", foreign.Reason);
        Assert.True(self.Suppress);
        Assert.Equal("self-owner", self.Reason);
    }

    [Fact]
    public void DefaultSequenceProvider_ReportsUnknown()
    {
        var guard = new SelfWriteGuard(SelfWriteGuard.DefaultPendingLifetime);

        Assert.Equal(SelfWriteGuard.UnknownSequence, guard.CurrentSequence());
    }

    [Fact]
    public void DefaultPendingLifetime_Is1500Milliseconds()
    {
        Assert.Equal(1500d, SelfWriteGuard.DefaultPendingLifetime.TotalMilliseconds);
    }

    [Fact]
    public void NonPositiveLifetime_IsRejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new SelfWriteGuard(TimeSpan.Zero));
    }
}
