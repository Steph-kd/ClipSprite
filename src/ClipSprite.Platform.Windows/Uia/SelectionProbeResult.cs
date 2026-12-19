namespace ClipSprite.Platform.Windows.Uia;

/// <summary>
/// Outcome of one UIA selection probe.
/// </summary>
/// <param name="Found">
/// True only when a real, non-degenerate selection rectangle was read. A caret
/// (a degenerate range whose width or height is 0) is reported as
/// <c>Found=false</c>, not as an empty rectangle.
/// </param>
/// <param name="Left">Selection left edge in physical screen pixels.</param>
/// <param name="Top">Selection top edge in physical screen pixels.</param>
/// <param name="Width">Selection width in physical screen pixels.</param>
/// <param name="Height">Selection height in physical screen pixels.</param>
/// <param name="Source">
/// Which UIA path produced the rectangle (<c>uia-textpattern</c>,
/// <c>uia-selectionpattern</c>), or <c>uia</c> when nothing was found.
/// </param>
/// <param name="ElapsedMicroseconds">Wall-clock cost of the whole probe, including the wait.</param>
/// <param name="FailureReason">
/// Null on success. Otherwise a stable token: <c>timeout</c>, <c>cancelled</c>,
/// <c>no-selection</c>, <c>degenerate-range</c>, <c>uia-elevation-mismatch</c>,
/// <c>null-hwnd</c>, <c>element-not-available</c>, <c>probe-faulted</c>, or a
/// <c>com:XXXXXXXX</c> / <c>probe-exception:TypeName</c> form.
/// </param>
public readonly record struct SelectionProbeResult(
    bool Found,
    int Left,
    int Top,
    int Width,
    int Height,
    string Source,
    long ElapsedMicroseconds,
    string? FailureReason)
{
    /// <summary>A failed probe with no rectangle.</summary>
    public static SelectionProbeResult Not(ReadOnlySpan<char> source, ReadOnlySpan<char> reason) =>
        new(false, 0, 0, 0, 0, source.ToString(), 0, reason.ToString());
}

/// <summary>One rectangle a selection reports, in physical screen pixels.</summary>
public readonly record struct SelectionRect(double Left, double Top, double Width, double Height);

/// <summary>
/// Everything the probe could measure about a selection, including the parts
/// ADR-0004 needs and <see cref="SelectionProbeResult"/> does not carry.
/// </summary>
/// <param name="Found">True when a usable union rectangle was read.</param>
/// <param name="Source">Which UIA pattern answered.</param>
/// <param name="ElapsedMicroseconds">Wall-clock cost of the whole probe.</param>
/// <param name="FailureReason">Null on success; otherwise a stable token.</param>
/// <param name="Rectangles">
/// Every rectangle the provider returned for the selection, ununioned. A
/// multi-line selection normally comes back as one rectangle per visual line.
/// </param>
/// <param name="UnionLeft">Left edge of the union of <paramref name="Rectangles"/>.</param>
/// <param name="UnionTop">Top edge of that union.</param>
/// <param name="UnionWidth">Width of that union.</param>
/// <param name="UnionHeight">
/// Height of that union. For a three-line selection this is the whole block;
/// ADR-0004 sizes the sprite from this value.
/// </param>
/// <param name="FontSizePoints">Selection font size in points, when the provider reports one.</param>
/// <param name="LineCount">
/// Visual line count, only when a provider walk actually observed one. UIA does
/// not expose line boundaries through <c>GetBoundingRectangles()</c>, so this is
/// null on every path this probe implements; <see cref="RectangleCount"/> is the
/// number that is actually measured. Never set to a rectangle count.
/// </param>
/// <param name="LineCountSource">
/// How <paramref name="LineCount"/> was obtained, or why it is null. Never a
/// guess: a value the provider would not answer stays null and says so.
/// </param>
/// <param name="ElementHeight">
/// Height of the focused element's bounding rectangle, for the
/// <c>ELEMENT_HEIGHT</c> fallback.
/// </param>
/// <param name="Degenerate">
/// True when rectangles were reported but every one of them was narrower or
/// shorter than <see cref="UiaSelectionProbe.MinimumSelectionExtentPx"/>. Such a
/// selection is a caret, not a selection.
/// </param>
public sealed record SelectionProbeDetail(
    bool Found,
    string Source,
    long ElapsedMicroseconds,
    string? FailureReason,
    IReadOnlyList<SelectionRect> Rectangles,
    double UnionLeft,
    double UnionTop,
    double UnionWidth,
    double UnionHeight,
    double? FontSizePoints,
    int? LineCount,
    string LineCountSource,
    double? ElementHeight,
    bool Degenerate)
{
    /// <summary>
    /// How many rectangles the provider returned for the selection.
    /// </summary>
    /// <remarks>
    /// This is a rectangle count, not a line count: a provider may split one
    /// visual line into several rectangles (a run with mixed formatting, a
    /// trailing space at a line break). ADR-0004 sizes the sprite from the union
    /// height, which does not care how the provider split them. Use this number
    /// wherever the earlier reports said "line count".
    /// </remarks>
    public int RectangleCount => Rectangles.Count;

    /// <summary>An empty detail for a probe that could not run at all.</summary>
    public static SelectionProbeDetail Empty(string reason) =>
        new(false, UiaSelectionProbe.SourceNone, 0, reason, Array.Empty<SelectionRect>(),
            0, 0, 0, 0, null, null, "not measured", null, false);
}
