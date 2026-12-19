using ClipSprite.Platform.Windows.Clipboard;
using Xunit;

namespace ClipSprite.Platform.Tests.Clipboard;

/// <summary>
/// The open-budget contract (debt-1): ten seconds by default, a 250 ms pause
/// between attempts, and an override variable that is honoured only when it
/// holds a sane number.
/// </summary>
public sealed class ClipboardTestWaitTests
{
    [Fact]
    public void DefaultWait_IsAtLeastTenSeconds()
    {
        Assert.True(
            ClipboardTestWait.DefaultBudgetMilliseconds >= 10_000,
            $"default budget is {ClipboardTestWait.DefaultBudgetMilliseconds} ms");
        Assert.Equal(ClipboardTestWait.DefaultBudgetMilliseconds, ClipboardTestWait.BudgetMilliseconds(null));
    }

    [Fact]
    public void DefaultBudgetAllowsFortyAttempts()
    {
        Assert.Equal(40, ClipboardTestWait.Attempts(ClipboardTestWait.DefaultBudgetMilliseconds));
        Assert.Equal(4, ClipboardTestWait.Attempts(1_000));
        Assert.Equal(1, ClipboardTestWait.Attempts(0));
    }

    [Theory]
    [InlineData("1000", 1_000)]
    [InlineData("60000", 60_000)]
    [InlineData(" 7500 ", 7_500)]
    public void OverrideInsideTheRangeWins(string value, int expected)
    {
        var warnings = new List<string>();

        Assert.Equal(expected, ClipboardTestWait.BudgetMilliseconds(value, warnings.Add));
        Assert.Empty(warnings);
    }

    [Theory]
    [InlineData("999")]
    [InlineData("60001")]
    [InlineData("-1")]
    [InlineData("soon")]
    [InlineData("")]
    public void OverrideOutsideTheRangeFallsBackWithOneWarning(string value)
    {
        var warnings = new List<string>();

        Assert.Equal(ClipboardTestWait.DefaultBudgetMilliseconds, ClipboardTestWait.BudgetMilliseconds(value, warnings.Add));

        if (value.Length == 0)
        {
            Assert.Empty(warnings);
            return;
        }

        Assert.Single(warnings);
        Assert.Contains(ClipboardTestWait.BudgetVariable, warnings[0], StringComparison.Ordinal);
    }

    [Fact]
    public void TryOpenStopsAtTheFirstSuccess()
    {
        var attempts = 0;

        var opened = ClipboardTestWait.TryOpen(
            () =>
            {
                attempts++;
                return attempts == 3;
            },
            environmentValue: null,
            sleep: _ => { });

        Assert.True(opened);
        Assert.Equal(3, attempts);
    }

    [Fact]
    public void TryOpenGivesUpWhenTheBudgetIsSpent()
    {
        var attempts = 0;

        var opened = ClipboardTestWait.TryOpen(
            () =>
            {
                attempts++;
                return false;
            },
            environmentValue: "1000",
            sleep: _ => { });

        Assert.False(opened);
        Assert.Equal(4, attempts);
    }
}
