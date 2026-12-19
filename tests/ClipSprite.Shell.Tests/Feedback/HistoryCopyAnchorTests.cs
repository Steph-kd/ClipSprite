using ClipSprite.Platform.Windows.Overlay;
using ClipSprite.Shell.Feedback;
using Xunit;

namespace ClipSprite.Shell.Tests.Feedback;

/// <summary>
/// Task M2-4I-R1 B-8: the copy celebration anchors on the 复制 button when the
/// user clicked it, on the row otherwise, falling back panel → window.
/// (Lives in Shell because PhysicalRect is a Platform.Windows type Core cannot
/// see — reported honestly per the task book §7.)
/// </summary>
public sealed class HistoryCopyAnchorTests
{
    private static readonly PhysicalRect Button = new(600, 220, 28, 28);
    private static readonly PhysicalRect Row = new(400, 210, 488, 70);
    private static readonly PhysicalRect Panel = new(380, 200, 520, 90);
    private static readonly PhysicalRect Window = new(0, 0, 1920, 1080);

    [Fact]
    public void TheButtonRectangleWinsWhenPresent()
    {
        var chosen = HistoryCopyAnchor.Choose(Button, Row, Panel, Window);

        Assert.Equal(Button, chosen);
    }

    [Fact]
    public void TheRowIsUsedWhenThereIsNoButtonRectangle()
    {
        var chosen = HistoryCopyAnchor.Choose(null, Row, Panel, Window);

        Assert.Equal(Row, chosen);
    }

    [Fact]
    public void ThePanelIsUsedWhenTheRowIsMissing()
    {
        var chosen = HistoryCopyAnchor.Choose(null, null, Panel, Window);

        Assert.Equal(Panel, chosen);
    }

    [Fact]
    public void AnEmptyRectangleIsSkipped()
    {
        // A default rect (zero width/height) in the priority chain must not win
        // over a real rectangle further down.
        var chosen = HistoryCopyAnchor.Choose(default, default, Panel, Window);

        Assert.Equal(Panel, chosen);
    }

    [Fact]
    public void AllEmptyReturnsDefault()
    {
        var chosen = HistoryCopyAnchor.Choose(null, default, null, default);

        Assert.Equal(default, chosen);
        Assert.Equal(0, chosen.Width);
        Assert.Equal(0, chosen.Height);
    }
}
