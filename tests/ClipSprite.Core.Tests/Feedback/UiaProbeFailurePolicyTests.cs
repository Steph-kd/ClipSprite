using ClipSprite.Core.Feedback;
using Xunit;

namespace ClipSprite.Core.Tests.Feedback;

/// <summary>
/// Task M2-4I-R1 B-7: only a provider that failed to answer opens the breaker.
/// "There is no selection here" is a healthy answer, not a fault.
/// </summary>
public sealed class UiaProbeFailurePolicyTests
{
    [Theory]
    [InlineData("no-selection")]
    [InlineData("degenerate-range")]
    public void HealthyNoSelectionAnswersAreNotFailures(string reason)
    {
        Assert.False(UiaProbeFailurePolicy.IsCountedFailure(reason));
    }

    [Fact]
    public void NoSelectionIsNotAFailure()
    {
        // The reason a copy-button click produces twice in a row: the probe ran,
        // UIA is alive, there simply is no text selection on screen.
        Assert.False(UiaProbeFailurePolicy.IsCountedFailure("no-selection"));
    }

    [Fact]
    public void DegenerateRangeIsNotAFailure()
    {
        Assert.False(UiaProbeFailurePolicy.IsCountedFailure("degenerate-range"));
    }

    [Theory]
    [InlineData("null-hwnd")]
    [InlineData("cancelled")]
    [InlineData("element-not-available")]
    [InlineData("uia-elevation-mismatch")]
    [InlineData("self-target")]
    [InlineData("breaker-open")]
    [InlineData("")]
    [InlineData(null)]
    public void PolicyRejectionsAndEmptyReasonsAreNotFailures(string? reason)
    {
        Assert.False(UiaProbeFailurePolicy.IsCountedFailure(reason));
    }

    [Fact]
    public void ATimeoutIsAFailure()
    {
        Assert.True(UiaProbeFailurePolicy.IsCountedFailure("timeout"));
    }

    [Fact]
    public void AComFaultIsAFailure()
    {
        Assert.True(UiaProbeFailurePolicy.IsCountedFailure("com:80004005"));
        Assert.True(UiaProbeFailurePolicy.IsCountedFailure("com:80040201"));
    }

    [Fact]
    public void AProbeExceptionIsAFailure()
    {
        Assert.True(UiaProbeFailurePolicy.IsCountedFailure("probe-exception:InvalidOperationException"));
    }

    [Fact]
    public void AProviderFaultIsAFailure()
    {
        Assert.True(UiaProbeFailurePolicy.IsCountedFailure("probe-faulted"));
    }
}
