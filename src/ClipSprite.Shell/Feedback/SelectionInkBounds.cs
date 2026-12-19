using ClipSprite.Platform.Windows.Uia;

namespace ClipSprite.Shell.Feedback;

/// <summary>
/// Trims the space a text provider reports *around* a selection's first and
/// last line, so the feedback halo outlines the text instead of the paragraph
/// box it sits in.
/// </summary>
/// <remarks>
/// <para>
/// Measured defect (2026-11-14, Task M2-3-R2, Windows 11 Notepad, evidence in
/// <c>artifacts/audits/task-m2-3-r2/</c>). Selecting the first line of a
/// document made the halo's top edge sit above the text, swallowing the blank
/// line above it; lines 2 and 3 were correct. The provider is the cause, not
/// the halo: for the same document it reported
/// </para>
/// <list type="bullet">
/// <item><description>line 1 <c>(65,171 405x33)</c> - 18 px above the ink, whose top is at y=189,</description></item>
/// <item><description>lines 2 and 3 <c>(65,204 374x17)</c> and <c>(65,221 353x17)</c> - 2 px off, which is what the owner called correct.</description></item>
/// </list>
/// <para>
/// The line pitch is 17 px, so line 1's rectangle is the line box (17) grown
/// upward to the top of the text container (33 = 17 + 16). Every rectangle gets
/// the same halo inflation, so a defect that shows up on line 1 alone cannot
/// come from the inflation - it comes from the rectangle the provider returned,
/// and it is trimmed here rather than by shrinking the halo for everyone.
/// </para>
/// <para>
/// The rule is pure geometry and knows nothing about which program is in front
/// (no process whitelist): one line of text cannot be taller than the line box
/// its font size implies, so a rectangle taller than <see cref="MaxSingleLineBoxEm"/>
/// times the em square is carrying leading or paragraph space, not glyph, and
/// that excess is removed from the edge the selection does not share with
/// another line - the top of the first rectangle, the bottom of the last. Middle
/// rectangles keep their own edges: they do not decide the union.
/// </para>
/// <para>
/// <para>
/// B-11 (amendment 2, 2026-11-19): the guesswork is gone. <see cref="TrimAll"/>
/// trims only when the evidence supports it - a stated font size, or at least
/// two rectangles whose sibling lines give a median height - and never removes
/// more than <see cref="MaxTrimFraction"/> of a rectangle's reported height.
/// The cost is registered as DEBT-SELECTION-INK-1: a single line whose provider
/// states no font size keeps its paragraph padding, so the halo may sit a few
/// pixels high; it never sits inside the glyphs.
/// </para>
/// <para>
/// <see cref="DefaultFontSizePoints"/> covers the case where the provider will
/// not state a font size. Notepad's RichEdit-based provider answers
/// <c>FontSizeAttribute</c> with the UIA <c>NotSupportedAttribute</c> COM
/// object, which the probe correctly reports as "no font size" rather than
/// guessing - so on the very program this rule was written for, the font size
/// has to come from somewhere, and the honest source is a named, documented
/// default rather than a number picked to make one measurement pass.
/// </para>
/// </remarks>
public static class SelectionInkBounds
{
    /// <summary>
    /// Font size assumed when the provider reports none, in points.
    /// </summary>
    /// <remarks>
    /// 12 pt is the conventional default document text size and yields a 16 px
    /// em at 96 dpi, which is the middle of the 14-17 px range that single-line
    /// UI text boxes occupy between 10.5 and 12.75 pt - the rule therefore
    /// stays inside its own 2 px tolerance for any plausible default, instead
    /// of only for the one Notepad happens to use.
    /// </remarks>
    public const double DefaultFontSizePoints = 12.0;

    /// <summary>
    /// How much taller than the em square a rectangle may be and still be a
    /// single line's box.
    /// </summary>
    /// <remarks>
    /// Glyph ink is about 0.95 em and the line box around it is 1.15-1.3 em, so
    /// 1.5 em leaves room for every normal case and only catches rectangles
    /// that are structurally wrong - the measured defect is 33 px against a
    /// 16 px em, 2.06 em. A provider that returns a correct, generously leaded
    /// line box (1.15-1.3 em) is left alone.
    /// </remarks>
    public const double MaxSingleLineBoxEm = 1.5;

    /// <summary>Points per inch, the unit both font sizes and DPI are stated in.</summary>
    private const double PointsPerInch = 72.0;

    /// <summary>
    /// The em square in physical pixels for a font size and DPI, or 0 when the
    /// inputs cannot produce one.
    /// </summary>
    public static double LineBoxPx(double fontSizePoints, int dpi)
    {
        if (dpi <= 0)
        {
            return 0;
        }

        var points = fontSizePoints > 0 ? fontSizePoints : DefaultFontSizePoints;
        return points * dpi / PointsPerInch;
    }

    /// <summary>
    /// Trims a selection's rectangles and returns their union - the rectangle
    /// the halo outlines and the sprite is placed against.
    /// </summary>
    /// <param name="rects">Rectangles the provider returned, in the order it returned them.</param>
    /// <param name="fontSizePoints">Selection font size in points, or 0 when the provider reported none.</param>
    /// <param name="dpi">DPI of the window the rectangles were measured in.</param>
    public static SelectionRect Trim(SelectionRect[] rects, double fontSizePoints, int dpi) =>
        Union(TrimAll(rects, fontSizePoints, dpi));

    /// <summary>
    /// Trims a selection's rectangles, keeping one rectangle per provider
    /// rectangle. Returned unchanged (a copy) when the inputs cannot justify a
    /// trim.
    /// </summary>
    public static SelectionRect[] TrimAll(SelectionRect[] rects, double fontSizePoints, int dpi)
    {
        if (rects is null || rects.Length == 0)
        {
            return Array.Empty<SelectionRect>();
        }

        var usable = KeepUsableRectangles(rects);
        if (usable.Length == 0)
        {
            return usable;
        }

        // B-11 (amendment 2, 2026-11-19): no trim without evidence.
        // A stated font size gives the em square; several rectangles give a
        // sibling line to measure against; a single rectangle with no stated
        // size gives nothing, so it is returned untouched. The old rule guessed
        // 12 pt here and cut a 33 px heading down to 16 px, putting the halo
        // inside the glyphs.
        double lineBox;
        if (fontSizePoints > 0)
        {
            lineBox = LineBoxPx(fontSizePoints, dpi);
        }
        else if (usable.Length >= 2)
        {
            lineBox = Median(usable);
        }
        else
        {
            return usable;
        }

        if (lineBox <= 0)
        {
            return usable;
        }

        var ceiling = lineBox * MaxSingleLineBoxEm;
        var trimmed = (SelectionRect[])usable.Clone();

        // First rectangle: the provider grows it upward to the top of the text
        // container (the paragraph box), so the excess comes off the top and the
        // bottom edge - which is the next line's top - stays where it was.
        // Never more than a quarter of the reported height: a rectangle that is
        // half empty still has to keep the half that is text.
        var first = trimmed[0];
        if (first.Height > ceiling)
        {
            var target = Math.Max(lineBox, first.Height * (1.0 - MaxTrimFraction));
            trimmed[0] = first with { Top = first.Top + first.Height - target, Height = target };
        }

        // Last rectangle: the same growth downward would come off the bottom.
        // A single-line selection is both first and last, and the observed
        // defect is the upward one, so it is handled once, by the top trim.
        var lastIndex = trimmed.Length - 1;
        if (lastIndex > 0)
        {
            var last = trimmed[lastIndex];
            if (last.Height > ceiling)
            {
                var target = Math.Max(lineBox, last.Height * (1.0 - MaxTrimFraction));
                trimmed[lastIndex] = last with { Height = target };
            }
        }

        return trimmed;
    }

    /// <summary>The largest height a single trim may remove, as a fraction.</summary>
    public const double MaxTrimFraction = 0.25;

    /// <summary>Median height of the usable rectangles.</summary>
    private static double Median(SelectionRect[] rects)
    {
        var heights = new double[rects.Length];
        for (var i = 0; i < rects.Length; i++)
        {
            heights[i] = rects[i].Height;
        }

        Array.Sort(heights);
        var middle = heights.Length / 2;
        return heights.Length % 2 == 1
            ? heights[middle]
            : (heights[middle - 1] + heights[middle]) / 2.0;
    }

    /// <summary>
    /// Drops the rectangles a union of this selection would already have
    /// rejected: the provider's raw answer may include a caret-sized fragment
    /// (measured on Chrome: a 1x14 rectangle a thousand pixels away from the
    /// text), and keeping it would let the trim widen the union instead of
    /// narrowing it. The threshold is the probe's own, so the two cannot drift.
    /// </summary>
    private static SelectionRect[] KeepUsableRectangles(SelectionRect[] rects)
    {
        var kept = new List<SelectionRect>(rects.Length);
        foreach (var rect in rects)
        {
            if (!double.IsFinite(rect.Left) || !double.IsFinite(rect.Top) ||
                !double.IsFinite(rect.Width) || !double.IsFinite(rect.Height))
            {
                continue;
            }

            if (rect.Width < UiaSelectionProbe.MinimumSelectionExtentPx ||
                rect.Height < UiaSelectionProbe.MinimumSelectionExtentPx)
            {
                continue;
            }

            kept.Add(rect);
        }

        return kept.ToArray();
    }

    /// <summary>The bounding rectangle of a set of rectangles, or an empty one.</summary>
    public static SelectionRect Union(SelectionRect[] rects)
    {
        if (rects is null || rects.Length == 0)
        {
            return default;
        }

        var left = rects[0].Left;
        var top = rects[0].Top;
        var right = rects[0].Left + rects[0].Width;
        var bottom = rects[0].Top + rects[0].Height;
        for (var i = 1; i < rects.Length; i++)
        {
            left = Math.Min(left, rects[i].Left);
            top = Math.Min(top, rects[i].Top);
            right = Math.Max(right, rects[i].Left + rects[i].Width);
            bottom = Math.Max(bottom, rects[i].Top + rects[i].Height);
        }

        return new SelectionRect(left, top, right - left, bottom - top);
    }
}
