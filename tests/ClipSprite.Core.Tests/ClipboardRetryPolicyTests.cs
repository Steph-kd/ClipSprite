using ClipSprite.Core.Clipboard;
using Xunit;

namespace ClipSprite.Core.Tests;

public class ClipboardRetryPolicyTests
{
    [Fact]
    public void Delays_AreTheFrozenSequence()
    {
        Assert.Equal([20, 50, 100, 200, 300, 400], ClipboardRetryPolicy.DelaysMilliseconds.ToArray());
    }

    [Fact]
    public void TotalBudget_IsOneThousandAndSeventyMilliseconds()
    {
        Assert.Equal(1070, ClipboardRetryPolicy.TotalBudgetMilliseconds);
    }

    [Fact]
    public void TotalBudget_EqualsSumOfDelays()
    {
        var sum = 0;
        foreach (var delay in ClipboardRetryPolicy.DelaysMilliseconds)
        {
            sum += delay;
        }

        Assert.Equal(sum, ClipboardRetryPolicy.TotalBudgetMilliseconds);
    }
}
