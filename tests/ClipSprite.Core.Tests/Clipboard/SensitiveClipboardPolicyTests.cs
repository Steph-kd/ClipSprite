using ClipSprite.Core.Clipboard;
using Xunit;

namespace ClipSprite.Core.Tests.Clipboard;

public class SensitiveClipboardPolicyTests
{
    private static ClipboardPrivacySnapshot Snapshot(
        SensitivityMarker exclude = SensitivityMarker.Absent,
        SensitivityMarker viewer = SensitivityMarker.Absent,
        SensitivityMarker history = SensitivityMarker.Absent,
        int historyValue = 0)
        => new(exclude, viewer, history, historyValue);

    [Fact]
    public void No_Marker_Allows()
    {
        var decision = SensitiveClipboardPolicy.Evaluate(Snapshot());

        Assert.True(decision.Allow);
        Assert.Equal("allow", decision.ReasonCode);
    }

    [Fact]
    public void Exclude_From_Monitor_Refuses()
    {
        var decision = SensitiveClipboardPolicy.Evaluate(Snapshot(exclude: SensitivityMarker.Present));

        Assert.False(decision.Allow);
        Assert.Equal("exclude-from-monitor", decision.ReasonCode);
    }

    [Fact]
    public void Viewer_Ignore_Refuses()
    {
        var decision = SensitiveClipboardPolicy.Evaluate(Snapshot(viewer: SensitivityMarker.Present));

        Assert.False(decision.Allow);
        Assert.Equal("viewer-ignore", decision.ReasonCode);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(-1)]
    public void CanIncludeInHistory_With_A_NonZero_Value_Allows(int value)
    {
        var decision = SensitiveClipboardPolicy.Evaluate(
            Snapshot(history: SensitivityMarker.Present, historyValue: value));

        Assert.True(decision.Allow);
        Assert.Equal("allow", decision.ReasonCode);
    }

    [Fact]
    public void CanIncludeInHistory_With_Zero_Refuses()
    {
        var decision = SensitiveClipboardPolicy.Evaluate(
            Snapshot(history: SensitivityMarker.Present, historyValue: 0));

        Assert.False(decision.Allow);
        Assert.Equal("can-include-zero", decision.ReasonCode);
    }

    [Fact]
    public void Unreadable_Exclude_Marker_Refuses_Conservatively()
    {
        var decision = SensitiveClipboardPolicy.Evaluate(Snapshot(exclude: SensitivityMarker.Unreadable));

        Assert.False(decision.Allow);
        Assert.Equal("privacy-marker-unavailable", decision.ReasonCode);
    }

    [Fact]
    public void Unreadable_Viewer_Marker_Refuses_Conservatively()
    {
        var decision = SensitiveClipboardPolicy.Evaluate(Snapshot(viewer: SensitivityMarker.Unreadable));

        Assert.False(decision.Allow);
        Assert.Equal("privacy-marker-unavailable", decision.ReasonCode);
    }

    [Fact]
    public void Unreadable_History_Marker_Refuses_Conservatively()
    {
        var decision = SensitiveClipboardPolicy.Evaluate(Snapshot(history: SensitivityMarker.Unreadable));

        Assert.False(decision.Allow);
        Assert.Equal("privacy-marker-unavailable", decision.ReasonCode);
    }

    [Fact]
    public void Registration_Failure_Outranks_Every_Other_Reason()
    {
        var withFailure = SensitiveClipboardPolicy.Evaluate(Snapshot(
            exclude: SensitivityMarker.RegistrationFailed,
            viewer: SensitivityMarker.Present,
            history: SensitivityMarker.RegistrationFailed));

        Assert.False(withFailure.Allow);
        Assert.Equal("privacy-marker-unavailable", withFailure.ReasonCode);
    }

    [Fact]
    public void Registration_Failure_Wins_Over_Presence_On_The_Same_Marker()
    {
        // Both bits cannot be true at once in a real snapshot, but the policy
        // must still refuse and must still report the stronger reason.
        var decision = SensitiveClipboardPolicy.Evaluate(Snapshot(
            exclude: SensitivityMarker.RegistrationFailed));

        Assert.False(decision.Allow);
        Assert.Equal("privacy-marker-unavailable", decision.ReasonCode);
    }

    [Fact]
    public void Unreadable_Outranks_Present()
    {
        var decision = SensitiveClipboardPolicy.Evaluate(Snapshot(
            exclude: SensitivityMarker.Unreadable,
            viewer: SensitivityMarker.Present));

        Assert.False(decision.Allow);
        Assert.Equal("privacy-marker-unavailable", decision.ReasonCode);
    }

    [Fact]
    public void Exclude_Outranks_Viewer_And_History()
    {
        var decision = SensitiveClipboardPolicy.Evaluate(Snapshot(
            exclude: SensitivityMarker.Present,
            viewer: SensitivityMarker.Present,
            history: SensitivityMarker.Present,
            historyValue: 0));

        Assert.Equal("exclude-from-monitor", decision.ReasonCode);
    }

    [Fact]
    public void Viewer_Outranks_History()
    {
        var decision = SensitiveClipboardPolicy.Evaluate(Snapshot(
            viewer: SensitivityMarker.Present,
            history: SensitivityMarker.Present,
            historyValue: 0));

        Assert.Equal("viewer-ignore", decision.ReasonCode);
    }

    [Fact]
    public void Evaluation_Is_Pure()
    {
        var snapshot = Snapshot(
            exclude: SensitivityMarker.Absent,
            viewer: SensitivityMarker.Absent,
            history: SensitivityMarker.Present,
            historyValue: 7);

        var first = SensitiveClipboardPolicy.Evaluate(snapshot);
        for (var i = 0; i < 1000; i++)
        {
            Assert.Equal(first, SensitiveClipboardPolicy.Evaluate(snapshot));
        }
    }
}
