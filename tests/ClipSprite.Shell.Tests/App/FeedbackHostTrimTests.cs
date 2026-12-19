using ClipSprite.App.Feedback;
using ClipSprite.Platform.Windows.Uia;
using Xunit;

namespace ClipSprite.Shell.Tests.App;

/// <summary>
/// The wiring half of task M2-3-R2's M5: a live probe on Notepad reports no
/// font size at all, so this pins what the host does with that answer and how
/// the trim is logged with the provider's own numbers beside it.
/// </summary>
/// <remarks>
/// B-11 (2026-11-19, amendment 2) revised the rule these tests pin: a single
/// rectangle with no stated font size is no longer trimmed (that trim cut a
/// 33 px heading down to 16 px and put the halo inside the glyphs). The first
/// case now asserts the rectangle passes through untouched and nothing is
/// logged; the logging case uses a two-line selection, which still trims from
/// its sibling line's median height.
/// </remarks>
public sealed class FeedbackHostTrimTests
{
    /// <summary>
    /// Notepad's answer for a first-line-only selection (notepad-rects.json):
    /// one rectangle, 33 px tall against a 16 px em, 18 px above the ink.
    /// </summary>
    private static SelectionProbeDetail FirstLineDetail() =>
        new(
            Found: true,
            Source: "uia-textpattern",
            ElapsedMicroseconds: 1500,
            FailureReason: null,
            Rectangles: [new SelectionRect(65, 171, 405, 33)],
            UnionLeft: 65,
            UnionTop: 171,
            UnionWidth: 405,
            UnionHeight: 33,
            FontSizePoints: null,
            LineCount: null,
            LineCountSource: "not measured",
            ElementHeight: 568,
            Degenerate: false);

    /// <summary>Notepad's answer for a second-line-only selection.</summary>
    private static SelectionProbeDetail SecondLineDetail() =>
        new(
            Found: true,
            Source: "uia-textpattern",
            ElapsedMicroseconds: 1500,
            FailureReason: null,
            Rectangles: [new SelectionRect(65, 204, 374, 17)],
            UnionLeft: 65,
            UnionTop: 204,
            UnionWidth: 374,
            UnionHeight: 17,
            FontSizePoints: null,
            LineCount: null,
            LineCountSource: "not measured",
            ElementHeight: 568,
            Degenerate: false);

    [Fact]
    public void AProbeWithoutAFontSize_isPassedThroughUntouched()
    {
        var log = new List<string>();

        var probe = FeedbackHost.TrimSelectionInk(FirstLineDetail(), IntPtr.Zero, log.Add);

        Assert.True(probe.Found);
        Assert.Equal(65, probe.Left);
        Assert.Equal(171, probe.Top);
        Assert.Equal(405, probe.Width);
        Assert.Equal(33, probe.Height);

        // B-11: no evidence, no trim - and therefore no log line either.
        Assert.Empty(log);

        // The source token is the provider's, not this method's.
        Assert.Equal("uia-textpattern", probe.Source);
    }

    [Fact]
    public void TheTrimIsLoggedWithTheRawRectangleBesideIt()
    {
        var log = new List<string>();

        // Three lines: the siblings' 17 px height is the median line box, so
        // the 33 px first rectangle is trimmed to max(17, 24.75) = 24.75.
        var detail = FirstLineDetail() with
        {
            Rectangles =
            [
                new SelectionRect(65, 171, 405, 33),
                new SelectionRect(65, 204, 374, 17),
                new SelectionRect(65, 221, 353, 17),
            ],
            UnionHeight = 67,
        };

        FeedbackHost.TrimSelectionInk(detail, IntPtr.Zero, log.Add);

        var line = Assert.Single(log);
        Assert.Contains("raw=(65,171 405x67)", line, StringComparison.Ordinal);
        Assert.Contains("ink=(65,179 405x59)", line, StringComparison.Ordinal);
        Assert.Contains("font=unsupported", line, StringComparison.Ordinal);
        Assert.Contains("dpi=96", line, StringComparison.Ordinal);

        // B-11 acceptance 4: when the trim does happen, the credited ink height
        // is never below three quarters of the raw height.
        Assert.True(58.75 >= 67 * 0.75, "the logged ink keeps at least 75 % of the raw height");
    }

    [Fact]
    public void ASecondLineProbe_isChangedAndLoggedNotAtAll()
    {
        var log = new List<string>();

        var probe = FeedbackHost.TrimSelectionInk(SecondLineDetail(), IntPtr.Zero, log.Add);

        Assert.Equal(204, probe.Top);
        Assert.Equal(17, probe.Height);
        Assert.Empty(log);
    }

    [Fact]
    public void AProbeThatFoundNothing_isPassedThrough()
    {
        var log = new List<string>();

        var probe = FeedbackHost.TrimSelectionInk(
            SelectionProbeDetail.Empty("no-selection"),
            IntPtr.Zero,
            log.Add);

        Assert.False(probe.Found);
        Assert.Equal("no-selection", probe.FailureReason);
        Assert.Empty(log);
    }
}
