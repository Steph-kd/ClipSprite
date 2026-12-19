using ClipSprite.Shell.Popup;
using Xunit;

namespace ClipSprite.Shell.Tests;

public sealed class HistoryPopupMetricsTests
{
    [Theory]
    [InlineData(1, 56)]
    [InlineData(2, 80)]
    [InlineData(3, 112)]
    [InlineData(0, 56)]
    [InlineData(9, 112)]
    public void RowHeightFollowsThePreviewLineCount(int previewLines, double expected)
    {
        Assert.Equal(expected, HistoryPopupMetrics.RowHeightFor(previewLines));
    }

    /// <summary>
    /// Every preview setting keeps the fixed 392 px list viewport and the
    /// 632 px outer height; only the number of visible rows changes.
    /// </summary>
    /// <remarks>
    /// M2-4B shrinks the list from 560 to 392 to make room for the fixed
    /// 160 px detail pane: 48 search + 392 list + 160 detail + 32 padding.
    /// One-line rows are 56 px (7 rows); two- and three-line rows show 4 and
    /// 3 rows in the same viewport.
    /// </remarks>
    [Theory]
    [InlineData(1, 56, 7, 632)]
    [InlineData(2, 80, 4, 632)]
    [InlineData(3, 112, 3, 632)]
    public void Compute_KeepsPopupHeightConstant(
        int previewLines,
        double rowHeight,
        int visibleRows,
        double popupHeight)
    {
        var metrics = HistoryPopupMetrics.Compute(previewLines, itemCount: 12);

        Assert.Equal(rowHeight, metrics.RowHeight);
        Assert.Equal(visibleRows, metrics.VisibleRows);
        Assert.Equal(392, metrics.ListHeight);
        Assert.Equal(popupHeight, metrics.PopupHeight);
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(1, 1)]
    [InlineData(3, 99)]
    public void PopupHeightDoesNotDependOnItemCount(int previewLines, int itemCount)
    {
        Assert.Equal(632, HistoryPopupMetrics.Compute(previewLines, itemCount).PopupHeight);
    }

    [Fact]
    public void ViewportIsFixedAt392()
    {
        Assert.Equal(392, HistoryPopupMetrics.ListViewportHeight);

        foreach (var lines in new[] { 1, 2, 3 })
        {
            var metrics = HistoryPopupMetrics.Compute(lines, itemCount: 7);
            Assert.Equal(HistoryPopupMetrics.ListViewportHeight, metrics.ListHeight);
            Assert.Equal(632, metrics.PopupHeight);
        }
    }

    [Fact]
    public void DeepHistoryShowsSevenRows()
    {
        var metrics = HistoryPopupMetrics.Compute(previewLines: 1, itemCount: 15);

        Assert.Equal(7, metrics.VisibleRows);
        Assert.Equal(392, metrics.ListHeight);
        Assert.Equal(48 + 392 + 160 + 32, metrics.PopupHeight);
    }

    [Fact]
    public void ShortHistoryKeepsTheSameViewport()
    {
        var empty = HistoryPopupMetrics.Compute(previewLines: 1, itemCount: 0);
        var two = HistoryPopupMetrics.Compute(previewLines: 1, itemCount: 2);

        Assert.Equal(7, empty.VisibleRows);
        Assert.Equal(7, two.VisibleRows);
        Assert.Equal(empty.ListHeight, two.ListHeight);
        Assert.Equal(632, empty.PopupHeight);
    }

    [Fact]
    public void ThreeLinePreviewUsesTheTallerRow()
    {
        var metrics = HistoryPopupMetrics.Compute(previewLines: 3, itemCount: 4);

        Assert.Equal(112, metrics.RowHeight);
        Assert.Equal(3, metrics.VisibleRows);
        Assert.Equal(392, metrics.ListHeight);
        Assert.Equal(632, metrics.PopupHeight);
    }

    [Fact]
    public void WidthIsFixedRegardlessOfContent()
    {
        Assert.Equal(420, HistoryPopupMetrics.Width);
    }
}

public sealed class PreviewFormatterTests
{
    [Fact]
    public void EmptyTextFormatsToEmpty()
    {
        Assert.Equal(string.Empty, PreviewFormatter.Format(null, 1, 80));
        Assert.Equal(string.Empty, PreviewFormatter.Format(string.Empty, 1, 80));
    }

    [Fact]
    public void ShortSingleLineIsUnchanged()
    {
        Assert.Equal("你好 world", PreviewFormatter.Format("你好 world", 1, 80));
    }

    [Fact]
    public void LongLineIsCutWithOneEllipsis()
    {
        var text = new string('a', 100);

        var formatted = PreviewFormatter.Format(text, 1, 10);

        Assert.Equal(10, formatted.Length);
        Assert.EndsWith(PreviewFormatter.Ellipsis, formatted, StringComparison.Ordinal);
        Assert.Equal(1, formatted.Split(PreviewFormatter.Ellipsis).Length - 1);
    }

    [Fact]
    public void ExtraLinesAreDroppedWithOneEllipsis()
    {
        var formatted = PreviewFormatter.Format("one\ntwo\nthree\nfour", previewLines: 2, charsPerLine: 80);

        Assert.Equal("one\ntwo" + PreviewFormatter.Ellipsis, formatted);
    }

    [Fact]
    public void ExactlyTheAllowedLinesCarryNoEllipsis()
    {
        Assert.Equal("one\ntwo", PreviewFormatter.Format("one\ntwo", previewLines: 2, charsPerLine: 80));
    }

    [Fact]
    public void ControlCharactersBecomeSpaces()
    {
        var formatted = PreviewFormatter.Format("a\tb\u0001c", 1, 80);

        Assert.Equal("a b c", formatted);
        Assert.DoesNotContain('\t', formatted);
    }

    [Fact]
    public void CountLinesHandlesWindowsNewlines()
    {
        Assert.Equal(1, PreviewFormatter.CountLines(null));
        Assert.Equal(3, PreviewFormatter.CountLines("a\r\nb\rc"));
    }
}

/// <summary>M2-4B §7.3: pinning keeps the popup open without stealing focus.</summary>
public sealed class PopupDeactivatePolicyTests
{
    private static readonly TimeSpan AfterGrace = PopupDeactivatePolicy.TrayClickGrace + TimeSpan.FromMilliseconds(1);

    [Fact]
    public void ATrayClickDeactivation_isIgnored_whetherPinnedOrNot()
    {
        Assert.Equal(
            PopupDeactivateAction.Ignore,
            PopupDeactivatePolicy.Decide(TimeSpan.FromMilliseconds(10), isPinned: false));
        Assert.Equal(
            PopupDeactivateAction.Ignore,
            PopupDeactivatePolicy.Decide(TimeSpan.FromMilliseconds(10), isPinned: true));
    }

    [Fact]
    public void APinnedPopup_staysOpen_whenItLosesActivation()
    {
        Assert.Equal(
            PopupDeactivateAction.StayOpen,
            PopupDeactivatePolicy.Decide(AfterGrace, isPinned: true));
    }

    [Fact]
    public void AnUnpinnedPopup_hides_whenItLosesActivation()
    {
        Assert.Equal(
            PopupDeactivateAction.Hide,
            PopupDeactivatePolicy.Decide(AfterGrace, isPinned: false));
    }

    [Fact]
    public void OnlyTheHideAction_takesThePopupOffScreen()
    {
        Assert.True(PopupDeactivatePolicy.StaysOpen(PopupDeactivateAction.Ignore));
        Assert.True(PopupDeactivatePolicy.StaysOpen(PopupDeactivateAction.StayOpen));
        Assert.False(PopupDeactivatePolicy.StaysOpen(PopupDeactivateAction.Hide));
    }

    [Fact]
    public void TheGraceMatchesWhatTheWindowAdvertises()
    {
        // The window re-exports the constant so the shell keeps one number.
        Assert.Equal(TimeSpan.FromMilliseconds(400), PopupDeactivatePolicy.TrayClickGrace);
    }
}
