using ClipSprite.Platform.Windows.Overlay;
using ClipSprite.Shell.Feedback;
using Xunit;

namespace ClipSprite.Shell.Tests.Feedback;

/// <summary>
/// The rectangle the browser provider reports for a web selection is sometimes
/// viewport-relative, which lands the sprite in the top-left corner. These cases
/// pin down what may and may not be trusted.
/// </summary>
public sealed class SelectionRectSanityTests
{
    // A maximized browser: the window starts at the screen origin, so a
    // viewport-relative selection is indistinguishable from a real one by its
    // coordinates alone - only the pointer tells them apart.
    private static readonly PhysicalRect Window = new(0, 0, 1920, 1040);

    private static PhysicalRect Pointer(int left, int top) => new(left, top, 1, 1);

    [Fact]
    public void ARealSelectionUnderThePointerIsTrusted()
    {
        var check = SelectionRectSanity.Check(
            new PhysicalRect(400, 300, 520, 22),
            Window,
            Pointer(500, 310));

        Assert.Equal(SelectionRectVerdict.Trusted, check.Verdict);
        Assert.True(check.Trusted);
        Assert.Equal("trusted", check.Reason);
    }

    [Fact]
    public void AZeroHeightRectangleIsEmpty()
    {
        var check = SelectionRectSanity.Check(new PhysicalRect(10, 10, 100, 0), Window, Pointer(20, 20));

        Assert.Equal(SelectionRectVerdict.Empty, check.Verdict);
    }

    [Fact]
    public void ANegativeRectangleIsEmpty()
        => Assert.Equal(
            SelectionRectVerdict.Empty,
            SelectionRectSanity.Check(new PhysicalRect(10, 10, -4, 20), Window, Pointer(20, 20)).Verdict);

    [Fact]
    public void AOnePixelLineIsTooSmall()
    {
        var check = SelectionRectSanity.Check(new PhysicalRect(400, 300, 120, 1), Window, Pointer(450, 300));

        Assert.Equal(SelectionRectVerdict.TooSmall, check.Verdict);
    }

    [Fact]
    public void ARectangleOutsideTheWindowIsRejected()
    {
        // The provider answered in document coordinates: 0,0 while the window
        // starts 200 px down the screen.
        var window = new PhysicalRect(200, 200, 1200, 700);
        var check = SelectionRectSanity.Check(new PhysicalRect(0, 0, 300, 20), window, Pointer(400, 500));

        Assert.Equal(SelectionRectVerdict.OutsideWindow, check.Verdict);
    }

    [Fact]
    public void TopZeroWithThePointerFarBelowIsTheViewportClamp()
    {
        var check = SelectionRectSanity.Check(
            new PhysicalRect(400, 0, 520, 22),
            Window,
            Pointer(500, 700));

        Assert.Equal(SelectionRectVerdict.ClampedToViewportTop, check.Verdict);
        Assert.Equal("clamped-top", check.Reason);
    }

    [Fact]
    public void LeftZeroWithThePointerFarRightIsTheViewportClamp()
    {
        var check = SelectionRectSanity.Check(
            new PhysicalRect(0, 300, 520, 22),
            Window,
            Pointer(1500, 310));

        Assert.Equal(SelectionRectVerdict.ClampedToViewportLeft, check.Verdict);
        Assert.Equal("clamped-left", check.Reason);
    }

    [Fact]
    public void ASelectionAtTheTopWithThePointerAlsoThereIsTrusted()
    {
        // A toolbar selection: pinned to the top edge, and the pointer is right
        // next to it. The clamp check must not reject this.
        var check = SelectionRectSanity.Check(
            new PhysicalRect(400, 0, 520, 22),
            Window,
            Pointer(500, 8));

        Assert.Equal(SelectionRectVerdict.Trusted, check.Verdict);
    }

    [Fact]
    public void AnUnknownWindowSkipsTheRelativeChecks()
    {
        // No foreground window (desktop focus): only the structural checks can
        // run, and a legal rectangle stays usable.
        var check = SelectionRectSanity.Check(
            new PhysicalRect(400, 0, 520, 22),
            default,
            Pointer(500, 700));

        Assert.Equal(SelectionRectVerdict.Trusted, check.Verdict);
    }

    [Fact]
    public void AnUnknownPointerSkipsTheClampChecks()
    {
        var check = SelectionRectSanity.Check(
            new PhysicalRect(400, 0, 520, 22),
            Window,
            default);

        Assert.Equal(SelectionRectVerdict.Trusted, check.Verdict);
    }

    [Fact]
    public void TheFallbackConstantsAreTheDocumentedOnes()
    {
        Assert.Equal(16, SelectionRectSanity.FallbackAnchorPx);
        Assert.Equal(24, SelectionRectSanity.FallbackClientInsetPx);
        Assert.Equal(3, SelectionRectSanity.PointerDivisor);
        Assert.Equal(2, SelectionRectSanity.MinimumExtentPx);
    }

    [Fact]
    public void ATallerThanWideSelectionIsStillTrusted()
    {
        var check = SelectionRectSanity.Check(
            new PhysicalRect(700, 200, 18, 400),
            Window,
            Pointer(710, 300));

        Assert.Equal(SelectionRectVerdict.Trusted, check.Verdict);
    }

    // ------------------------------------------------------------------
    // M2-4A-R2: the baseline is the CLIENT area, not the frame. These cases
    // use the geometry the independent audit measured on a maximized Chromium
    // window (frame.Top = -8, client.Top = 0) and reproduce the Owner's raw
    // rectangle from the defect report.
    // ------------------------------------------------------------------

    [Fact]
    public void MaximizedBrowserClampedRectIsRejectedAgainstClientArea()
    {
        // Owner's live log line: raw=(478,0 252x34) on a maximized browser.
        // The provider clamped to the client area's top edge (0), so comparing
        // against the client area - not the frame - is what catches it.
        var client = new PhysicalRect(0, 0, 1920, 1032);
        var check = SelectionRectSanity.Check(
            new PhysicalRect(478, 0, 252, 34),
            client,
            Pointer(900, 600));

        Assert.Equal(SelectionRectVerdict.ClampedToViewportTop, check.Verdict);
        Assert.Equal("clamped-top", check.Reason);
    }

    [Fact]
    public void TheSameRectPassesWhenComparedWithTheFrame()
    {
        // Pins the regression: frame.Top is -8 on a maximized window while the
        // provider clamps to 0, so a frame baseline never fires. If this test
        // starts failing, the production call site has swapped back to the
        // frame rectangle.
        var frame = new PhysicalRect(-8, -8, 1936, 1048);
        var check = SelectionRectSanity.Check(
            new PhysicalRect(478, 0, 252, 34),
            frame,
            Pointer(900, 600));

        Assert.Equal(SelectionRectVerdict.Trusted, check.Verdict);
    }

    [Fact]
    public void SelectAllIsNotTreatedAsClamp()
    {
        // Ctrl+A: the selection covers the whole client area and legitimately
        // starts at its origin. The size guard must keep it trusted.
        var client = new PhysicalRect(0, 0, 1920, 1032);
        var check = SelectionRectSanity.Check(
            new PhysicalRect(0, 0, 1920, 1032),
            client,
            Pointer(900, 600));

        Assert.Equal(SelectionRectVerdict.Trusted, check.Verdict);
    }

    [Fact]
    public void AFullWidthFirstLineIsNotTreatedAsClamp()
    {
        // Selecting the first line of a page with the pointer moved away: the
        // rectangle is pinned to the top edge but is full width, so the width
        // guard must keep it trusted.
        var client = new PhysicalRect(0, 0, 1920, 1032);
        var check = SelectionRectSanity.Check(
            new PhysicalRect(0, 0, 1800, 17),
            client,
            Pointer(900, 600));

        Assert.Equal(SelectionRectVerdict.Trusted, check.Verdict);
    }

    [Fact]
    public void AViewportRectAboveANonMaximizedClientIsOutside()
    {
        // A non-maximized window: the client area starts at (108,131), so a
        // viewport-relative rectangle at y=0 lies entirely above it.
        var client = new PhysicalRect(108, 131, 1184, 761);
        var check = SelectionRectSanity.Check(
            new PhysicalRect(200, 0, 300, 20),
            client,
            Pointer(400, 500));

        Assert.Equal(SelectionRectVerdict.OutsideWindow, check.Verdict);
    }

    [Fact]
    public void TheClampGuardDivisorsAreTheDocumentedOnes()
    {
        Assert.Equal(2, SelectionRectSanity.ClampMaxWidthDivisor);
        Assert.Equal(4, SelectionRectSanity.ClampMaxHeightDivisor);
    }
}
