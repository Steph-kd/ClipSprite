using ClipSprite.Capture;
using ClipSprite.Shell.Feedback;
using ClipSprite.Shell.Settings;
using Xunit;

namespace ClipSprite.Shell.Tests.Feedback;

public sealed class FeedbackDecisionTests
{
    private static FeedbackSettings BothOn => new(HaloEnabled: true, SpriteEnabled: true);
    private static FeedbackSettings BothOff => new(HaloEnabled: false, SpriteEnabled: false);
    private static FeedbackSettings HaloOnly => new(HaloEnabled: true, SpriteEnabled: false);
    private static FeedbackSettings SpriteOnly => new(HaloEnabled: false, SpriteEnabled: true);

    private static CaptureEvent Event(
        CaptureDisposition disposition = CaptureDisposition.Captured,
        bool feedbackEligible = true,
        bool hasIntent = true,
        string? intentReason = "ctrl-c") =>
        new(disposition, 7, "abc123", "ok", 11.5, feedbackEligible, hasIntent, intentReason);

    [Fact]
    public void AnIntentlessCaptureIsStoredButNeverCelebrated()
    {
        // The owner's defect A: selecting text (or pasting) changes the
        // clipboard, the row is recorded, and nothing may appear on screen.
        var plan = FeedbackDecision.Decide(
            BothOn,
            Event(hasIntent: false, intentReason: "no-intent:window-expired"),
            isPaused: false);

        Assert.Equal(FeedbackPlan.Silent, plan);
        Assert.False(plan.ShowWindow);
    }

    [Fact]
    public void AnIntentlessDuplicateIsAlsoSilent()
    {
        var plan = FeedbackDecision.Decide(
            BothOn,
            Event(CaptureDisposition.DuplicateMovedToFront, hasIntent: false),
            isPaused: false);

        Assert.Equal(FeedbackPlan.Silent, plan);
    }

    [Fact]
    public void AnAnnotatedIntentStillCelebrates()
    {
        var plan = FeedbackDecision.Decide(
            BothOn,
            Event(hasIntent: true, intentReason: "ctrl-x"),
            isPaused: false);

        Assert.Equal(new FeedbackPlan(true, true, true), plan);
    }

    [Fact]
    public void BothSwitchesOnShowsBothParts()
    {
        var plan = FeedbackDecision.Decide(BothOn, Event(), isPaused: false);

        Assert.Equal(new FeedbackPlan(true, true, true), plan);
    }

    [Fact]
    public void HaloAloneShowsOnlyTheHalo()
    {
        var plan = FeedbackDecision.Decide(HaloOnly, Event(), isPaused: false);

        Assert.Equal(new FeedbackPlan(true, true, false), plan);
    }

    [Fact]
    public void SpriteAloneShowsOnlyTheSprite()
    {
        var plan = FeedbackDecision.Decide(SpriteOnly, Event(), isPaused: false);

        Assert.Equal(new FeedbackPlan(true, false, true), plan);
    }

    [Fact]
    public void BothSwitchesOffMeansNoWindowAtAll()
    {
        var plan = FeedbackDecision.Decide(BothOff, Event(), isPaused: false);

        Assert.Equal(FeedbackPlan.Silent, plan);
        Assert.False(plan.ShowWindow);
    }

    [Fact]
    public void PauseSilencesEverythingEvenWhenBothSwitchesAreOn()
    {
        var plan = FeedbackDecision.Decide(BothOn, Event(), isPaused: true);

        Assert.Equal(FeedbackPlan.Silent, plan);
        Assert.False(plan.ShowWindow);
    }

    [Fact]
    public void ASelfWriteIsNeverCelebrated()
    {
        var evt = Event(CaptureDisposition.SkippedSelfWrite);

        var plan = FeedbackDecision.Decide(BothOn, evt, isPaused: false);

        Assert.True(evt.IsSelfWrite);
        Assert.Equal(FeedbackPlan.Silent, plan);
    }

    [Fact]
    public void APrivacyRefusalIsNeverCelebrated()
    {
        var evt = Event(CaptureDisposition.SkippedPrivacy);

        var plan = FeedbackDecision.Decide(BothOn, evt, isPaused: false);

        Assert.True(evt.PrivacyRefused);
        Assert.Equal(FeedbackPlan.Silent, plan);
    }

    [Theory]
    [InlineData(CaptureDisposition.SkippedPaused)]
    [InlineData(CaptureDisposition.SkippedNoContent)]
    [InlineData(CaptureDisposition.SkippedTooLarge)]
    [InlineData(CaptureDisposition.FailedUnavailable)]
    [InlineData(CaptureDisposition.FailedRead)]
    [InlineData(CaptureDisposition.FailedStore)]
    public void AnIneligibleDispositionIsSilent(CaptureDisposition disposition)
    {
        var evt = Event(disposition, feedbackEligible: false);

        var plan = FeedbackDecision.Decide(BothOn, evt, isPaused: false);

        Assert.Equal(FeedbackPlan.Silent, plan);
    }

    [Theory]
    [InlineData(CaptureDisposition.SkippedPaused)]
    [InlineData(CaptureDisposition.SkippedSelfWrite)]
    [InlineData(CaptureDisposition.SkippedPrivacy)]
    public void TheNamedSilenceRulesDoNotRelyOnTheEligibilityFlag(CaptureDisposition disposition)
    {
        // feedbackEligible: true is deliberately inconsistent here. The three
        // named rules are checked against the disposition itself, so a pipeline
        // bug in the flag cannot turn into a halo the user did not earn.
        var evt = Event(disposition, feedbackEligible: true);

        var plan = FeedbackDecision.Decide(BothOn, evt, isPaused: false);

        Assert.Equal(FeedbackPlan.Silent, plan);
    }

    [Fact]
    public void ADuplicateMovedToFrontIsWorthShowing()
    {
        var plan = FeedbackDecision.Decide(
            BothOn,
            Event(CaptureDisposition.DuplicateMovedToFront),
            isPaused: false);

        Assert.True(plan.ShowWindow);
    }

    [Fact]
    public void AnIneligibleFlagAloneIsEnoughToSilence()
    {
        // Captured, but the pipeline said it is not worth telling the user
        // about. That flag is the pipeline's call and is honoured.
        var evt = Event(CaptureDisposition.Captured, feedbackEligible: false);

        var plan = FeedbackDecision.Decide(BothOn, evt, isPaused: false);

        Assert.Equal(FeedbackPlan.Silent, plan);
    }

    [Fact]
    public void TheTwoOriginFlagsFollowTheDisposition()
    {
        Assert.True(Event(CaptureDisposition.SkippedSelfWrite).IsSelfWrite);
        Assert.False(Event(CaptureDisposition.SkippedSelfWrite).PrivacyRefused);

        Assert.True(Event(CaptureDisposition.SkippedPrivacy).PrivacyRefused);
        Assert.False(Event(CaptureDisposition.SkippedPrivacy).IsSelfWrite);

        Assert.False(Event(CaptureDisposition.Captured).IsSelfWrite);
        Assert.False(Event(CaptureDisposition.Captured).PrivacyRefused);
    }

    [Fact]
    public void SilenceIsTheSameValueOnEverySuppressedPath()
    {
        var plans = new[]
        {
            FeedbackDecision.Decide(BothOff, Event(), isPaused: false),
            FeedbackDecision.Decide(BothOn, Event(), isPaused: true),
            FeedbackDecision.Decide(BothOn, Event(CaptureDisposition.SkippedSelfWrite), isPaused: false),
            FeedbackDecision.Decide(BothOn, Event(CaptureDisposition.SkippedPrivacy), isPaused: false),
        };

        Assert.All(plans, p => Assert.Equal(FeedbackPlan.Silent, p));
        Assert.All(plans, p => Assert.False(p.ShowWindow));
    }
}
