using ClipSprite.App.Feedback;
using ClipSprite.App.Services;
using ClipSprite.Platform.Windows.Overlay;
using Xunit;

namespace ClipSprite.Shell.Tests.Tray;

/// <summary>
/// Amendment 1: the animation lands on the real tray rectangle when there is
/// one, and the highlight icon's file name encodes the accent.
/// </summary>
public sealed class TrayAccentTests
{
    [Fact]
    public void Startup_animation_prefers_the_tray_rect_over_the_corner()
    {
        var bounds = new PhysicalRect(840, 396, 240, 240);
        var workArea = new PhysicalRect(0, 0, 1920, 1040);
        var tray = new PhysicalRect(1686, 1032, 32, 48);

        // Centre of the tray icon (1702, 1056) minus the animation square's
        // centre (960, 516).
        var (offsetX, offsetY) = StartupAnimationPlayer.ExitOffset(bounds, tray, workArea);
        Assert.Equal(742, offsetX, 3);
        Assert.Equal(540, offsetY, 3);
        Assert.Equal("tray", StartupAnimationPlayer.ExitTargetSource(tray));

        // No tray rectangle: the work area's bottom-right corner, inset 48 px
        // (1872, 992) — the same fallback the diagnostic reports as "corner".
        var (cornerX, cornerY) = StartupAnimationPlayer.ExitOffset(bounds, null, workArea);
        Assert.Equal(912, cornerX, 3);
        Assert.Equal(476, cornerY, 3);
        Assert.Equal("corner", StartupAnimationPlayer.ExitTargetSource(null));
    }

    [Fact]
    public void Tray_highlight_file_name_encodes_the_accent_colour()
    {
        Assert.Equal("tray-highlight-06D6A0.ico", BrandIconInstaller.HighlightFileNameFor(0xFF06D6A0));
        Assert.Equal("tray-highlight-FF7A59.ico", BrandIconInstaller.HighlightFileNameFor(0xFFFF7A59));

        // The alpha byte is not part of the name: the same RGB is one file.
        Assert.Equal(
            BrandIconInstaller.HighlightFileNameFor(0x00FF7A59),
            BrandIconInstaller.HighlightFileNameFor(0xFFFF7A59));
    }
}
