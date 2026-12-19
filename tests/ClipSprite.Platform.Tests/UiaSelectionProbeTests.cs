using System.Diagnostics;
using ClipSprite.Platform.Windows.Uia;
using Xunit;

namespace ClipSprite.Platform.Tests;

/// <summary>
/// Unit-level contract of <see cref="UiaSelectionProbe"/>.
/// </summary>
/// <remarks>
/// The end-to-end cases (a real selection, and a deliberately hung window that
/// must be abandoned after 150 ms) need a live window and are measured by the
/// spike's <c>uia</c> command; what is checked here is the part that must hold
/// regardless: the probe never throws, never reports a degenerate range as a
/// hit, and always returns within its budget.
/// </remarks>
public sealed class UiaSelectionProbeTests
{
    [Fact]
    public void Null_window_is_rejected_without_starting_a_probe()
    {
        var result = UiaSelectionProbe.TryGetSelectionRect(
            IntPtr.Zero,
            UiaSelectionProbe.DefaultTimeout,
            CancellationToken.None);

        Assert.False(result.Found);
        Assert.Equal("null-hwnd", result.FailureReason);
        Assert.True(result.ElapsedMicroseconds < 50_000, $"elapsed={result.ElapsedMicroseconds}us");
    }

    [Fact]
    public void An_already_cancelled_token_is_reported_as_cancelled()
    {
        using var source = new CancellationTokenSource();
        source.Cancel();

        var result = UiaSelectionProbe.TryGetSelectionRect(
            new IntPtr(0x1234),
            UiaSelectionProbe.DefaultTimeout,
            source.Token);

        Assert.False(result.Found);
        Assert.Equal("cancelled", result.FailureReason);
    }

    [Theory]
    [InlineData(0x0000BAD0)] // arbitrary: not a window on this desktop
    [InlineData(-1)]         // HWND_BROADCAST-ish, definitely not a window
    public void A_window_that_cannot_be_probed_fails_within_the_budget(int rawHandle)
    {
        var stopwatch = Stopwatch.StartNew();

        var result = UiaSelectionProbe.TryGetSelectionRect(
            new IntPtr(rawHandle),
            UiaSelectionProbe.DefaultTimeout,
            CancellationToken.None);

        stopwatch.Stop();

        Assert.False(result.Found);
        Assert.NotNull(result.FailureReason);
        Assert.False(string.IsNullOrWhiteSpace(result.Source));

        // The budget is 150 ms; the task book allows up to 400 ms of total wall
        // clock. Anything beyond that means the wait is not actually bounded.
        Assert.True(stopwatch.ElapsedMilliseconds < 400, $"elapsed={stopwatch.ElapsedMilliseconds}ms");
        Assert.True(result.ElapsedMicroseconds < 400_000, $"reported={result.ElapsedMicroseconds}us");
    }

    [Fact]
    public void A_non_positive_timeout_falls_back_to_the_default_and_still_returns()
    {
        var stopwatch = Stopwatch.StartNew();

        var result = UiaSelectionProbe.TryGetSelectionRect(
            new IntPtr(0x0000BAD0),
            TimeSpan.Zero,
            CancellationToken.None);

        stopwatch.Stop();

        Assert.False(result.Found);
        Assert.True(stopwatch.ElapsedMilliseconds < 400, $"elapsed={stopwatch.ElapsedMilliseconds}ms");
    }

    [Fact]
    public void The_default_timeout_is_the_one_the_task_book_specifies()
    {
        Assert.Equal(150d, UiaSelectionProbe.DefaultTimeout.TotalMilliseconds);
    }

    [Fact]
    public void A_failure_never_carries_a_rectangle()
    {
        var result = UiaSelectionProbe.TryGetSelectionRect(
            new IntPtr(0x0000BAD0),
            UiaSelectionProbe.DefaultTimeout,
            CancellationToken.None);

        Assert.False(result.Found);
        Assert.Equal(0, result.Left);
        Assert.Equal(0, result.Top);
        Assert.Equal(0, result.Width);
        Assert.Equal(0, result.Height);
    }

    [Fact]
    public void Not_produces_a_failure_result_with_the_given_reason()
    {
        var result = SelectionProbeResult.Not("uia-textpattern", "degenerate-range");

        Assert.False(result.Found);
        Assert.Equal("uia-textpattern", result.Source);
        Assert.Equal("degenerate-range", result.FailureReason);
    }
}
