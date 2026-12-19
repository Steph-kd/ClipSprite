using ClipSprite.Capture;
using ClipSprite.Shell.Settings;

namespace ClipSprite.Shell.Feedback;

/// <summary>
/// What one capture event should cause on screen. A value, not a decision
/// procedure, so a dry run can print it and a test can compare it.
/// </summary>
/// <param name="ShowWindow">
/// False means nothing appears at all - not an empty window, not a transparent
/// one. Feedback is opt-in on every path.
/// </param>
/// <param name="ShowHalo">Draw the halo part.</param>
/// <param name="ShowSprite">Draw the sprite part.</param>
public sealed record FeedbackPlan(bool ShowWindow, bool ShowHalo, bool ShowSprite)
{
    /// <summary>The plan that shows nothing. Returned on every suppressed path.</summary>
    public static FeedbackPlan Silent { get; } = new(false, false, false);
}

/// <summary>
/// Decides whether a capture event earns feedback.
/// </summary>
/// <remarks>
/// <para>
/// Every rule below is a silence rule except the last two, because the failure
/// mode that matters is showing a halo for something the user did not do or
/// should not be reminded of. Concretely:
/// </para>
/// <list type="bullet">
///   <item><description>the intent gate found no reason to believe the user
///   asked for this copy (a selection, a paste round-trip, a background tool) -
///   the row is still in history, only the celebration is skipped;</description></item>
///   <item><description>capture is paused now, or was paused when the event
///   happened - the user asked for quiet;</description></item>
///   <item><description>ClipSprite wrote the clipboard itself - the user already
///   saw the copy in their own application;</description></item>
///   <item><description>the privacy inspector refused the contents - nothing was
///   read, so nothing may be celebrated;</description></item>
///   <item><description>anything else ineligible (no text, a read failure, a
///   store failure) - there is no row the halo could point at.</description></item>
/// </list>
/// <para>
/// The first three are checked against the event's own
/// <see cref="CaptureEvent.IsSelfWrite"/> and
/// <see cref="CaptureEvent.PrivacyRefused"/> rather than only against
/// <see cref="CaptureEvent.FeedbackEligible"/>, so the rule holds even for an
/// event whose eligibility flag was set wrongly upstream.
/// </para>
/// </remarks>
public static class FeedbackDecision
{
    /// <summary>
    /// Produces the plan for one capture event.
    /// </summary>
    /// <param name="settings">The user's feedback switches.</param>
    /// <param name="evt">The capture outcome.</param>
    /// <param name="isPaused">
    /// The live pause flag. Passed separately from <paramref name="settings"/>
    /// because a mid-session pause is not written to the config file until the
    /// user saves.
    /// </param>
    public static FeedbackPlan Decide(FeedbackSettings settings, CaptureEvent evt, bool isPaused)
    {
        ArgumentNullException.ThrowIfNull(settings);

        if (!evt.HasCopyIntent
            || isPaused
            || evt.IsPausedSkip
            || evt.IsSelfWrite
            || evt.PrivacyRefused
            || !evt.FeedbackEligible)
        {
            return FeedbackPlan.Silent;
        }

        var halo = settings.HaloEnabled;
        var sprite = settings.SpriteEnabled;

        // Both off is not "a window with nothing in it": it is no window. The
        // overlay must not exist at all, which is also what the screenshot
        // "both off, no window" has to prove.
        if (!halo && !sprite)
        {
            return FeedbackPlan.Silent;
        }

        return new FeedbackPlan(ShowWindow: true, ShowHalo: halo, ShowSprite: sprite);
    }
}
