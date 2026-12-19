using ClipSprite.Core.Clipboard;
using ClipSprite.Platform.Windows.Clipboard;
using Xunit;

namespace ClipSprite.Platform.Tests;

/// <summary>
/// The retry ladder is what makes S6's capture numbers meaningful: the waiter
/// has to walk exactly the delays the policy declares, and it has to stop
/// inside the budget instead of retrying until the caller gives up.
/// </summary>
public sealed class ClipboardRetryWaiterTests
{
    [Fact]
    public async Task RunAsync_FirstAttemptSucceeds_DoesNotWait()
    {
        var waits = new List<int>();
        var calls = 0;

        var outcome = await ClipboardRetryWaiter.RunAsync(
            () =>
            {
                calls++;
                return true;
            },
            milliseconds =>
            {
                waits.Add(milliseconds);
                return Task.CompletedTask;
            });

        Assert.True(outcome.Success);
        Assert.Equal(1, outcome.Attempts);
        Assert.Equal(0, outcome.WaitedMilliseconds);
        Assert.Equal(1, calls);
        Assert.Empty(waits);
    }

    [Fact]
    public async Task RunAsync_ThirdAttemptSucceeds_WaitsTheFirstTwoDelaysOnly()
    {
        var waits = new List<int>();
        var attempt = 0;

        var outcome = await ClipboardRetryWaiter.RunAsync(
            () => ++attempt >= 3,
            milliseconds =>
            {
                waits.Add(milliseconds);
                return Task.CompletedTask;
            });

        var delays = ClipboardRetryPolicy.DelaysMilliseconds;

        Assert.True(outcome.Success);
        Assert.Equal(3, outcome.Attempts);
        Assert.Equal(new[] { delays[0], delays[1] }, waits);
        Assert.Equal(delays[0] + delays[1], outcome.WaitedMilliseconds);
    }

    [Fact]
    public async Task RunAsync_NeverSucceeds_ExhaustsTheLadderAndReportsBudget()
    {
        var waits = new List<int>();

        var outcome = await ClipboardRetryWaiter.RunAsync(
            () => false,
            milliseconds =>
            {
                waits.Add(milliseconds);
                return Task.CompletedTask;
            });

        var delays = ClipboardRetryPolicy.DelaysMilliseconds;

        Assert.False(outcome.Success);
        Assert.Equal(delays.Length, waits.Count);
        Assert.Equal(delays.Length + 1, outcome.Attempts);
        Assert.Equal(delays.ToArray(), waits);
        Assert.Equal(ClipboardRetryPolicy.TotalBudgetMilliseconds, outcome.WaitedMilliseconds);
    }

    [Fact]
    public async Task RunAsync_BudgetStaysUnderOnePointTwoSeconds()
    {
        // S6 allows a failed read but only inside 1200 ms of total waiting.
        var outcome = await ClipboardRetryWaiter.RunAsync(() => false, _ => Task.CompletedTask);

        Assert.True(outcome.WaitedMilliseconds <= 1200, $"waited {outcome.WaitedMilliseconds} ms");
    }

    [Fact]
    public async Task RunAsync_NullAttempt_Throws()
    {
        await Assert.ThrowsAsync<ArgumentNullException>(
            () => ClipboardRetryWaiter.RunAsync(null!, _ => Task.CompletedTask));
    }

    [Fact]
    public async Task RunAsync_NullWait_Throws()
    {
        await Assert.ThrowsAsync<ArgumentNullException>(
            () => ClipboardRetryWaiter.RunAsync(() => true, null!));
    }
}
