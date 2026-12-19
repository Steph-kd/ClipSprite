namespace ClipSprite.Capture;

/// <summary>One capture attempt's outcome, for the trace and for feedback.</summary>
/// <param name="Disposition">What happened.</param>
/// <param name="ItemId">Stored row id, or 0 when nothing was stored.</param>
/// <param name="ContentHash">Fingerprint of the text, or null when no text was read.</param>
/// <param name="Reason">
/// A reason code only: disposition detail, format name, Win32 error or count.
/// Never the clipboard body.
/// </param>
/// <param name="ElapsedMilliseconds">Wall time from notification to event.</param>
/// <param name="FeedbackEligible">True only for <see cref="CaptureDisposition.Captured"/> and
/// <see cref="CaptureDisposition.DuplicateMovedToFront"/>.</param>
/// <param name="HasCopyIntent">
/// Whether the intent gate judged this clipboard change to be something the
/// user asked for (a real Ctrl+C or Ctrl+X inside the window, or - in loose
/// mode - a foreground-owned copy). Defaults to false so a caller that knows
/// nothing about intent can never accidentally celebrate.
/// </param>
/// <param name="IntentReason">
/// A stable token for why the gate answered the way it did
/// (<c>ctrl-c</c>, <c>ctrl-x</c>, <c>no-intent:window-expired</c>, ...). A
/// reason code only, never clipboard content.
/// </param>
public readonly record struct CaptureEvent(
    CaptureDisposition Disposition,
    long ItemId,
    string? ContentHash,
    string Reason,
    double ElapsedMilliseconds,
    bool FeedbackEligible,
    bool HasCopyIntent = false,
    string? IntentReason = null)
{
    /// <summary>
    /// True when this clipboard change was ClipSprite's own write coming back
    /// around. Feedback must stay silent for it: the user saw the copy happen
    /// in their own application and a halo would be reporting an event they
    /// caused and already know about.
    /// </summary>
    /// <remarks>
    /// Derived from <see cref="Disposition"/> rather than stored as its own
    /// field, so the two can never disagree. A computed property takes no part
    /// in record equality, which is what keeps this addition behaviour-neutral
    /// for every existing caller.
    /// </remarks>
    public bool IsSelfWrite => Disposition == CaptureDisposition.SkippedSelfWrite;

    /// <summary>
    /// True when the privacy inspector refused the clipboard contents. Nothing
    /// was read and nothing was stored, so nothing may be celebrated either.
    /// </summary>
    public bool PrivacyRefused => Disposition == CaptureDisposition.SkippedPrivacy;

    /// <summary>
    /// True when capture was paused at the moment the clipboard changed. The
    /// pause is the user asking for quiet, so the event carries no feedback
    /// even if the live pause flag has since been cleared.
    /// </summary>
    public bool IsPausedSkip => Disposition == CaptureDisposition.SkippedPaused;
}
