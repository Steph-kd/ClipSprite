namespace ClipSprite.Capture;

/// <summary>What one clipboard notification turned into.</summary>
public enum CaptureDisposition
{
    /// <summary>A new row was stored.</summary>
    Captured,

    /// <summary>The same content was already stored; its row moved to the front.</summary>
    DuplicateMovedToFront,

    /// <summary>The service was paused; the clipboard was not read.</summary>
    SkippedPaused,

    /// <summary>Our own write caused the notification; the clipboard was not read.</summary>
    SkippedSelfWrite,

    /// <summary>The owner declared the content private; the body was not read.</summary>
    SkippedPrivacy,

    /// <summary>
    /// The clipboard was readable but held no text. Keep for M0 traces only:
    /// since M2-1 an empty read reports <see cref="SkippedNoContent"/>, because
    /// "no text" no longer means "nothing to capture".
    /// </summary>
    [Obsolete("Use SkippedNoContent. Retained so older M0 traces still map to a name.")]
    SkippedNoText,

    /// <summary>The clipboard could not be opened or read within the retry ladder.</summary>
    FailedUnavailable,

    /// <summary>The reader threw; the body could not be obtained.</summary>
    FailedRead,

    /// <summary>Reading succeeded but storing or trimming failed.</summary>
    FailedStore,

    /// <summary>
    /// The clipboard held nothing this product stores: no text, no image, no
    /// file list (or a skipped image / an empty file list).
    /// </summary>
    SkippedNoContent = 9,

    /// <summary>The payload exceeded the per-item cap, so nothing was stored.</summary>
    SkippedTooLarge = 10,
}
