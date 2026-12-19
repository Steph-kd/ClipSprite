using ClipSprite.Core.Feedback;
using Xunit;

namespace ClipSprite.Core.Tests.Feedback;

/// <summary>
/// The breaker rule, exactly as the task book pins it: open at two consecutive
/// failures (or one over-limit call counted as a failure), open window default
/// 60 s, no UIA while open, one probe when the window expires, reset on success.
/// </summary>
public sealed class UiaCircuitBreakerTests
{
    private const int Open = 60_000;

    [Fact]
    public void NoFailureHistory_IsClosed()
    {
        Assert.Equal(UiaCircuitState.Closed, UiaCircuitBreaker.Evaluate(1_000, 0, 0, Open));
    }

    [Fact]
    public void OneConsecutiveFailure_IsClosed()
    {
        Assert.Equal(UiaCircuitState.Closed, UiaCircuitBreaker.Evaluate(2_000, 1_000, 1, Open));
    }

    [Fact]
    public void TwoConsecutiveFailures_OpenImmediately()
    {
        Assert.Equal(UiaCircuitState.Open, UiaCircuitBreaker.Evaluate(1_050, 1_000, 2, Open));
    }

    [Fact]
    public void StaysOpen_JustBeforeWindowExpiry()
    {
        // lastFailure=1000, window=60000 -> expiry at 61000; 60999 is still open.
        Assert.Equal(UiaCircuitState.Open, UiaCircuitBreaker.Evaluate(60_999, 1_000, 2, Open));
    }

    [Fact]
    public void HalfOpen_ExactlyAtWindowExpiry()
    {
        Assert.Equal(UiaCircuitState.HalfOpen, UiaCircuitBreaker.Evaluate(61_000, 1_000, 2, Open));
    }

    [Fact]
    public void HalfOpen_LongAfterWindowExpiry()
    {
        Assert.Equal(UiaCircuitState.HalfOpen, UiaCircuitBreaker.Evaluate(500_000, 1_000, 7, Open));
    }

    [Fact]
    public void ClockRollback_StaysOpen()
    {
        // now earlier than the failure instant: the window cannot have expired
        // at an earlier instant, so the breaker must not half-open.
        Assert.Equal(UiaCircuitState.Open, UiaCircuitBreaker.Evaluate(500, 1_000, 2, Open));
    }

    [Fact]
    public void ClockRollback_AtFailureInstant_IsOpen()
    {
        Assert.Equal(UiaCircuitState.Open, UiaCircuitBreaker.Evaluate(1_000, 1_000, 2, Open));
    }

    [Fact]
    public void CustomOpenWindow_IsRespected()
    {
        // window=2000, failure at 1000 -> expiry at 3000 exactly: half-open.
        Assert.Equal(UiaCircuitState.HalfOpen, UiaCircuitBreaker.Evaluate(3_000, 1_000, 2, 2_000));
        // window=1999 -> expired one ms earlier: half-open as well.
        Assert.Equal(UiaCircuitState.HalfOpen, UiaCircuitBreaker.Evaluate(3_000, 1_000, 2, 1_999));
        // window=2001 -> one ms left: still open.
        Assert.Equal(UiaCircuitState.Open, UiaCircuitBreaker.Evaluate(3_000, 1_000, 2, 2_001));
    }

    [Fact]
    public void ZeroOpenWindow_NeverOpens()
    {
        // Degenerate but part of the contract: expiry at the failure instant
        // itself means the window is gone the moment it opens.
        Assert.Equal(UiaCircuitState.HalfOpen, UiaCircuitBreaker.Evaluate(1_000, 1_000, 2, 0));
    }

    [Fact]
    public void NegativeOpenWindow_BehavesLikeZero()
    {
        Assert.Equal(UiaCircuitState.HalfOpen, UiaCircuitBreaker.Evaluate(1_000, 1_000, 2, -5));
    }

    [Fact]
    public void ManyFailures_LongAgo_StillHalfOpenNotClosed()
    {
        // The evaluator does not forgive failures with age; only the caller's
        // reset-on-success does. Ten failures an hour ago still half-open.
        Assert.Equal(UiaCircuitState.HalfOpen, UiaCircuitBreaker.Evaluate(3_600_000 + 1_000, 1_000, 10, Open));
    }

    [Fact]
    public void DescribeOpen_MatchesTaskBookFormat()
    {
        Assert.Equal("uia: breaker-open until=+60000", UiaCircuitBreaker.DescribeOpen(60_000));
        Assert.Equal("uia: breaker-open until=+120000", UiaCircuitBreaker.DescribeOpen(120_000));
    }

    [Fact]
    public void DefaultOpenMs_IsTenSeconds()
    {
        // 2026-11-21 用户报告：no-selection 被当成故障导致 60 s 内全部降级为
        // 光标方块（B-7）。窗口从 60 s 缩短到 10 s。
        Assert.Equal(10_000, UiaCircuitBreaker.DefaultOpenMs);
        Assert.Equal(2, UiaCircuitBreaker.FailureThreshold);
    }
}
