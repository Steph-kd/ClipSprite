using ClipSprite.Platform.Windows.Uia;
using ClipSprite.Shell.Feedback;
using Xunit;

namespace ClipSprite.Shell.Tests.Feedback;

/// <summary>
/// The rule for trimming a text provider's paragraph padding, tested against
/// the rectangles and the ink that were actually measured on the machine.
/// </summary>
/// <remarks>
/// <para>
/// Every rectangle below is copied verbatim out of
/// <c>artifacts/audits/task-m2-3-r2/notepad-rects.json</c> (UIA
/// <c>TextPattern.GetBoundingRectangles</c>, 96 dpi, Windows 11 Notepad) and
/// every ink number out of <c>notepad-ink.json</c> (dark-pixel scan of the same
/// text area). They are constants rather than fixtures on purpose: the point of
/// the task is that these exact numbers change behaviour.
/// </para>
/// <para>
/// B-11 (2026-11-19, amendment 2) revised the rule this file tests. The old
/// rule assumed 12 pt whenever the provider stated no font size and cut any
/// taller single-line rectangle down to the 16 px em - which put the halo
/// <i>inside</i> a 33 px browser heading, as the owner's screenshots showed.
/// The rule now trims only with evidence (a stated font size, or sibling lines
/// to take a median from) and never removes more than a quarter of a
/// rectangle's height. The tests that asserted the old numbers are rewritten
/// here rather than deleted; the cost of the new rule is registered as
/// DEBT-SELECTION-INK-1 (a single unknown-size line keeps its padding, so the
/// halo may sit a few pixels high - never inside the glyphs).
/// </para>
/// </remarks>
public sealed class SelectionInkBoundsTests
{
    private const int NotepadDpi = 96;

    /// <summary>What the provider answered for the first line of the document.</summary>
    private static readonly SelectionRect NotepadLine1 = new(65, 171, 405, 33);

    /// <summary>...for the second line, which the owner called correct.</summary>
    private static readonly SelectionRect NotepadLine2 = new(65, 204, 374, 17);

    /// <summary>...for the third line.</summary>
    private static readonly SelectionRect NotepadLine3 = new(65, 221, 353, 17);

    private static readonly SelectionRect[] NotepadWholeDocument =
        [NotepadLine1, NotepadLine2, NotepadLine3];

    /// <summary>Ink top/bottom of each line, in the same coordinates.</summary>
    private static readonly (double Top, double Bottom)[] NotepadInk =
        [(189, 202), (206, 219), (223, 236)];

    private static SelectionRect[] Single(SelectionRect rect) => [rect];

    // --- the measured defect -------------------------------------------------

    [Fact]
    public void Single_line_with_unknown_font_size_is_left_alone()
    {
        // B-11: with no stated font size and no sibling line, nothing justifies
        // a trim. This used to become (65,188,405,16), which is the defect the
        // owner saw on large headings.
        var trimmed = SelectionInkBounds.Trim(Single(NotepadLine1), 0, NotepadDpi);

        Assert.Equal(new SelectionRect(65, 171, 405, 33), trimmed);
    }

    [Fact]
    public void SelectingTheSecondOrThirdLine_changesNothing()
    {
        // The regression guard the task asks for: these two were already right,
        // so the rule must be invisible to them rather than merely tolerable.
        Assert.Equal(NotepadLine2, SelectionInkBounds.Trim(Single(NotepadLine2), 0, NotepadDpi));
        Assert.Equal(NotepadLine3, SelectionInkBounds.Trim(Single(NotepadLine3), 0, NotepadDpi));
    }

    [Fact]
    public void SelectingTheWholeDocument_movesOnlyTheFirstRectanglesTopEdge()
    {
        var trimmed = SelectionInkBounds.TrimAll(NotepadWholeDocument, 0, NotepadDpi);

        // Sibling lines give a 17 px median line box; the first rectangle keeps
        // its bottom edge (204) and loses its top, but only a quarter of its
        // height: target = max(17, 33 x 0.75) = 24.75, so top = 179.25.
        Assert.Equal(
            [
                new SelectionRect(65, 179.25, 405, 24.75),
                NotepadLine2,
                NotepadLine3,
            ],
            trimmed);
    }

    [Fact]
    public void EveryMeasuredSelection_keeps_its_bottom_edge_on_the_ink()
    {
        // The part of the old two-pixel criterion that the new rule still owes:
        // the shared bottom edge is exact. The top of a single unknown-size line
        // is allowed to stay high (DEBT-SELECTION-INK-1) - but it must never end
        // up below the ink, which is the failure the owner reported.
        var cases = new (string Name, SelectionRect[] Rects, double InkTop, double InkBottom)[]
        {
            ("line1", [NotepadLine1], NotepadInk[0].Top, NotepadInk[0].Bottom),
            ("line2", [NotepadLine2], NotepadInk[1].Top, NotepadInk[1].Bottom),
            ("line3", [NotepadLine3], NotepadInk[2].Top, NotepadInk[2].Bottom),
            ("lines1-3", NotepadWholeDocument, NotepadInk[0].Top, NotepadInk[2].Bottom),
        };

        foreach (var item in cases)
        {
            var trimmed = SelectionInkBounds.Trim(item.Rects, 0, NotepadDpi);

            Assert.True(
                Math.Abs(trimmed.Top + trimmed.Height - item.InkBottom) <= 2,
                $"{item.Name}: bottom {trimmed.Top + trimmed.Height} is more than 2 px from ink bottom {item.InkBottom}");
            Assert.True(
                trimmed.Top <= item.InkTop,
                $"{item.Name}: top {trimmed.Top} is inside the text (ink top {item.InkTop})");
        }
    }

    [Fact]
    public void TheBeforeNumbers_wouldHaveFailedThatCriterion()
    {
        // Keeps the test above honest: without the trim, line 1 starts 18 px
        // above the ink, so a rule that quietly did nothing could not pass it.
        Assert.Equal(-18, NotepadLine1.Top - NotepadInk[0].Top);
        Assert.True(Math.Abs(NotepadLine1.Top - NotepadInk[0].Top) > 2);
    }

    // --- the shape of the rule ----------------------------------------------

    [Fact]
    public void TheMiddleRectangleOfAMultiLineSelection_keepsItsOwnEdges()
    {
        var trimmed = SelectionInkBounds.TrimAll(NotepadWholeDocument, 0, NotepadDpi);

        Assert.Equal(3, trimmed.Length);
        Assert.Equal(NotepadLine2, trimmed[1]);
    }

    [Fact]
    public void AnInflatedLastRectangle_losesItsBottomEdgeInstead()
    {
        // The same growth defect on the other side of a selection: the union's
        // bottom must come back up, and the first rectangle must stay put.
        // Two rectangles give a 38.5 px median line box, a 57.75 px ceiling and
        // a 45 px cap, so a 60 px last rectangle becomes 45 px from its own top.
        var rects = new SelectionRect[] { NotepadLine2, new(65, 221, 353, 60) };

        Assert.Equal(
            [
                NotepadLine2,
                new SelectionRect(65, 221, 353, 45),
            ],
            SelectionInkBounds.TrimAll(rects, 0, NotepadDpi));
    }

    [Fact]
    public void NoSelection_isAnEmptyRectangle()
    {
        Assert.Equal(default, SelectionInkBounds.Trim([], 0, NotepadDpi));
    }

    [Fact]
    public void AnUnknownDpi_leavesTheRectanglesAlone()
    {
        // Nothing to derive a line box from, so the rule declines rather than
        // trimming against a made-up pixel count.
        Assert.Equal(NotepadLine1, SelectionInkBounds.Trim(Single(NotepadLine1), 0, 0));
    }

    [Fact]
    public void ARectangleAtTheSuspicionCeiling_isLeftAlone()
    {
        // 12 pt at 96 dpi -> a 16 px em and a 24 px ceiling. A provider whose
        // line box is 1.5 em is generous, not broken.
        Assert.Equal(
            new SelectionRect(65, 200, 300, 24),
            SelectionInkBounds.Trim(Single(new SelectionRect(65, 200, 300, 24)), 12, NotepadDpi));

        // A 25 px box is over the ceiling, but the cap still wins: 25 x 0.75 =
        // 18.75, so only 6.25 px come off the top.
        Assert.Equal(
            new SelectionRect(65, 206.25, 300, 18.75),
            SelectionInkBounds.Trim(Single(new SelectionRect(65, 200, 300, 25)), 12, NotepadDpi));
    }

    [Fact]
    public void ACaretSizedFragment_isNotAllowedToWidenTheUnion()
    {
        // Measured on Chrome (see other-apps.json): the selection's rectangle,
        // plus a 1x14 fragment 460 px to its right that the probe's union
        // already rejects. Keeping it would have made the trim report a union
        // bigger than the one the product had before the rule existed - a
        // regression dressed up as a fix.
        var rects = new SelectionRect[]
        {
            new(2167, 111, 250, 14),
            new(2609, 97, 1, 14),
        };

        Assert.Single(SelectionInkBounds.TrimAll(rects, 0, 120));
        Assert.Equal(new SelectionRect(2167, 111, 250, 14), SelectionInkBounds.Trim(rects, 0, 120));
    }

    // --- the font size and the dpi ------------------------------------------

    [Fact]
    public void AProviderThatReportsAFontSize_isBelievedRatherThanTheDefault()
    {
        // 11 pt at 96 dpi is a 14.667 px em, so the rectangle is over the 22 px
        // ceiling - but the quarter rule caps the trim: 33 x 0.75 = 24.75 wins
        // over the 14.667 px em, and the bottom edge stays at 204.
        var trimmed = SelectionInkBounds.Trim(Single(NotepadLine1), 11, NotepadDpi);

        Assert.Equal(65, trimmed.Left);
        Assert.Equal(204 - 24.75, trimmed.Top, 3);
        Assert.Equal(24.75, trimmed.Height, 3);
        Assert.True(24.75 > 11 * 96.0 / 72.0, "the cap, not the em, decides here");
    }

    [Fact]
    public void TheLineBoxGrowsWithTheDpi()
    {
        // The provider's rectangles are in the window's physical pixels, so at
        // 150% the same 12 pt selection needs a 24 px line box.
        Assert.Equal(24, SelectionInkBounds.LineBoxPx(0, 144), 3);

        var unchanged = SelectionInkBounds.Trim(Single(new SelectionRect(65, 171, 405, 33)), 12, 144);
        Assert.Equal(new SelectionRect(65, 171, 405, 33), unchanged);

        // 60 px at 12 pt / 144 dpi: over the 36 px ceiling, and the quarter rule
        // (45 px) wins over the 24 px line box.
        var trimmed = SelectionInkBounds.Trim(Single(new SelectionRect(65, 171, 405, 60)), 12, 144);
        Assert.Equal(new SelectionRect(65, 186, 405, 45), trimmed);
    }

    [Fact]
    public void TheDefaultAssumption_isTheConventionalDocumentSize()
    {
        Assert.Equal(12.0, SelectionInkBounds.DefaultFontSizePoints);
        Assert.Equal(16.0, SelectionInkBounds.LineBoxPx(0, 96));
    }

    [Fact]
    public void TheTrimNeverMovesTheUnionUpwards()
    {
        var union = SelectionInkBounds.Trim(NotepadWholeDocument, 0, NotepadDpi);

        Assert.True(union.Top >= SelectionInkBounds.Union(NotepadWholeDocument).Top);
        Assert.Equal(65, union.Left);
        Assert.Equal(405, union.Width);
    }

    // --- B-11 invariants ------------------------------------------------------

    [Fact]
    public void Single_rect_with_unknown_font_size_is_left_alone()
    {
        // The owner's defect, in browser coordinates: a ~20 pt heading whose
        // single-line rectangle is 33 px tall and whose provider states no size.
        var heading = new SelectionRect(120, 240, 640, 33);

        Assert.Equal(heading, SelectionInkBounds.Trim(Single(heading), 0, NotepadDpi));
        Assert.Equal([heading], SelectionInkBounds.TrimAll([heading], 0, NotepadDpi));
    }

    [Fact]
    public void Trim_never_removes_more_than_a_quarter_of_the_reported_height()
    {
        // Every path that can trim: stated size, two lines, and a three-line
        // selection whose first line is the inflated one.
        var cases = new (SelectionRect[] Rects, double Points, int Dpi)[]
        {
            ([new SelectionRect(0, 100, 400, 200)], 8, NotepadDpi),           // tiny stated size, huge rect
            ([new SelectionRect(0, 100, 400, 200)], 40, NotepadDpi),          // large stated size
            ([new SelectionRect(0, 100, 400, 200), new(0, 300, 400, 18)], 0, NotepadDpi),
            ([new SelectionRect(0, 100, 400, 120), new(0, 220, 400, 30), new(0, 250, 400, 30)], 0, NotepadDpi),
        };

        foreach (var item in cases)
        {
            var before = item.Rects;
            var after = SelectionInkBounds.TrimAll(item.Rects, item.Points, item.Dpi);

            Assert.Equal(before.Length, after.Length);
            for (var i = 0; i < before.Length; i++)
            {
                Assert.True(
                    after[i].Height >= (before[i].Height * (1.0 - SelectionInkBounds.MaxTrimFraction)) - 1e-9,
                    $"rect {i}: {before[i].Height} -> {after[i].Height} removed more than a quarter");
                Assert.True(after[i].Height <= before[i].Height, "a trim must never grow a rectangle");
            }
        }
    }

    [Fact]
    public void Multi_rect_selection_uses_the_median_line_height()
    {
        // Heights 40, 18, 20 -> median 20, ceiling 30. The first rectangle is
        // cut to max(20, 40 x 0.75) = 30 - from the siblings, not from the 12 pt
        // default, which would have said 16.
        var rects = new SelectionRect[]
        {
            new(10, 100, 300, 40),
            new(10, 140, 300, 18),
            new(10, 158, 300, 20),
        };

        var trimmed = SelectionInkBounds.TrimAll(rects, 0, NotepadDpi);

        Assert.Equal(30, trimmed[0].Height, 3);
        Assert.Equal(110, trimmed[0].Top, 3); // bottom edge (140) unchanged
        Assert.Equal(rects[1], trimmed[1]);
        Assert.Equal(rects[2], trimmed[2]);
    }
}
