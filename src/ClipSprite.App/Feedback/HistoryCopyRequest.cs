using ClipSprite.Platform.Windows.Overlay;

namespace ClipSprite.App.Feedback;

/// <summary>Where on the history surface a user's copy came from.</summary>
/// <remarks>
/// The feedback is the same for all of them; the token only tells the log (and
/// a test) which surface the anchor was read on.
/// </remarks>
public enum HistoryCopySource
{
    /// <summary>A row body click in the tray's history popup.</summary>
    PopupRow,

    /// <summary>The row's 复制 button in the tray's history popup.</summary>
    PopupCopyButton,

    /// <summary>A row body click on the settings page's embedded panel.</summary>
    EmbeddedRow,

    /// <summary>The row's 复制 button on the settings page's embedded panel.</summary>
    EmbeddedCopyButton,

    /// <summary>Enter on a selected row.</summary>
    Keyboard,
}

/// <summary>One user-initiated copy of a history row, with the anchor it happened on.</summary>
/// <param name="ItemId">The history row's id.</param>
/// <param name="Anchor">
/// The clicked row's rectangle in screen physical pixels, read at the moment of
/// the click - before anything can close the surface the row lives on.
/// </param>
/// <param name="Source">Which surface and which control produced the copy.</param>
public readonly record struct HistoryCopyRequest(long ItemId, PhysicalRect Anchor, HistoryCopySource Source);
