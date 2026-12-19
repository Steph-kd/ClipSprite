namespace ClipSprite.Shell.Popup;

/// <summary>The computed geometry of one history popup.</summary>
/// <param name="RowHeight">Height of one row, from the preview-line setting.</param>
/// <param name="VisibleRows">Rows that fit the fixed viewport, clamped to 3..7.</param>
/// <param name="ListHeight">Always the fixed viewport height (392).</param>
/// <param name="PopupHeight">
/// ListHeight + search area + detail pane + vertical padding (always 632).
/// </param>
public readonly record struct PopupMetrics(
    double RowHeight,
    int VisibleRows,
    double ListHeight,
    double PopupHeight);

/// <summary>
/// The fixed geometry rules for the history popup (task M2-4B §7.1).
/// </summary>
/// <remarks>
/// <para>
/// M2-4B added a fixed 160 px detail pane and shortened the list to keep the
/// outer height at 632: 48 search + 392 list + 160 detail + 32 padding = 632.
/// The list now shows seven one-line rows instead of ten; a two- or three-line
/// setting still fills the same viewport with fewer rows.
/// </para>
/// <para>
/// The popup must not resize when the preview-line setting changes: it would
/// jump under the pointer that opened it. Only the number of rows visible
/// changes.
/// </para>
/// </remarks>
public static class HistoryPopupMetrics
{
    /// <summary>Rows shown at the one-line setting, which fills the viewport exactly.</summary>
    public const int DefaultVisibleRows = 7;

    /// <summary>Rows reserved even when history is shorter.</summary>
    public const int MinimumVisibleRows = 3;

    /// <summary>Fixed width in device-independent pixels.</summary>
    public const double Width = 420;

    /// <summary>Height of the search area, including its padding.</summary>
    public const double SearchAreaHeight = 48;

    /// <summary>Vertical padding above the list and below it, combined.</summary>
    public const double VerticalPadding = 32;

    /// <summary>Height of the list viewport, independent of the item count.</summary>
    public const double ListViewportHeight = 392;

    /// <summary>Height of the always-visible detail pane.</summary>
    public const double DetailHeight = 160;

    /// <summary>Outer popup height, identical for every preview-line setting.</summary>
    public const double PopupHeightConstant =
        SearchAreaHeight + ListViewportHeight + DetailHeight + VerticalPadding;

    /// <summary>Height of one row at a given preview-line count (1→56, 2→80, 3→112).</summary>
    public static double RowHeightFor(int previewLines) => previewLines switch
    {
        <= 1 => 56,
        2 => 80,
        _ => 112,
    };

    /// <summary>
    /// Computes the metrics for a preview-line setting and item count.
    /// </summary>
    /// <remarks>
    /// <paramref name="itemCount"/> does not change the size: the viewport is
    /// fixed and a short list simply leaves empty space, so the panel never
    /// grows or shrinks as history fills.
    /// </remarks>
    public static PopupMetrics Compute(int previewLines, int itemCount)
    {
        _ = itemCount;

        var rowHeight = RowHeightFor(previewLines);
        var rows = Math.Clamp((int)(ListViewportHeight / rowHeight), MinimumVisibleRows, DefaultVisibleRows);

        return new PopupMetrics(rowHeight, rows, ListViewportHeight, PopupHeightConstant);
    }
}
