using ClipSprite.Platform.Windows.Overlay;

namespace ClipSprite.Shell.Feedback;

/// <summary>
/// Picks the anchor rectangle for a user-initiated copy (task M2-4I-R1 B-8):
/// the first rectangle in priority order that actually has area wins. The
/// order is copy-button → row → panel → hosting window, so clicking the row's
/// 复制 button anchors the celebration on the button itself instead of the
/// whole 488-px-wide row.
/// </summary>
/// <remarks>
/// Lives in Shell rather than Core because its signature speaks
/// <see cref="PhysicalRect"/>, which Core cannot see (Core references no
/// other project and Platform.Windows references Core).
/// </remarks>
public static class HistoryCopyAnchor
{
    /// <summary>
    /// First non-null rectangle with positive width and height wins; all-empty
    /// returns <c>default</c> (zero width and height), which callers treat as
    /// "no anchor".
    /// </summary>
    public static PhysicalRect Choose(
        PhysicalRect? origin,
        PhysicalRect? row,
        PhysicalRect? panel,
        PhysicalRect? window)
    {
        foreach (var candidate in new[] { origin, row, panel, window })
        {
            if (candidate is { } rect && rect.Width > 0 && rect.Height > 0)
            {
                return rect;
            }
        }

        return default;
    }
}
