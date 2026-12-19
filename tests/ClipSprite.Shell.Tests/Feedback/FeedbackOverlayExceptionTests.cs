using ClipSprite.App.Feedback;
using ClipSprite.Core.Halo;
using ClipSprite.Platform.Windows.Overlay;
using ClipSprite.Shell.Feedback;
using ClipSprite.Shell.Settings;
using ClipSprite.Sprites.Render;
using Xunit;

namespace ClipSprite.Shell.Tests.Feedback;

/// <summary>
/// Task M2-4F S1: any exception on the render path must hide BOTH topmost
/// overlay windows, so a throwing renderer can never leave a full-screen
/// topmost window pinned over the taskbar.
/// </summary>
public sealed class FeedbackOverlayExceptionTests
{
    private static readonly FeedbackSettings Settings = new();

    private static FeedbackPlacement PlacedWindow() =>
        FeedbackPlacement.Window(
            new PhysicalRect(100, 100, 200, 120),
            new PhysicalRect(140, 120, 40, 20),
            new PhysicalRect(110, 110, 180, 100),
            HaloEdgeMask.All,
            14,
            "test");

    [Fact]
    public void ThrowingRenderer_HidesBothOverlayWindows()
    {
        var surface = new FeedbackOverlaySurface(
            () => Settings,
            _ => PlacedWindow(),
            _ => null,
            _ => { },
            _ => throw new InvalidOperationException("renderer boom"));

        var log = new List<string>();
        // Use a second surface with a capturing log to prove the failure is
        // disclosed, while the first proves the Hide calls on the real path.
        var surfaceWithLog = new FeedbackOverlaySurface(
            () => Settings,
            _ => PlacedWindow(),
            _ => null,
            line => log.Add(line),
            _ => throw new InvalidOperationException("renderer boom"));

        // Show() -> Begin() -> OnTick() -> RenderHalo() -> injected renderer throws.
        surface.Show(1, new FeedbackPlan(true, true, true), 1200);
        surfaceWithLog.Show(1, new FeedbackPlan(true, true, true), 1200);

        Assert.True(surface.HaloHideCalls >= 1, "halo window must be told to Hide() on render failure");
        Assert.True(surface.SpriteHideCalls >= 1, "sprite window must be told to Hide() on render failure");
        Assert.False(surface.IsVisible);
        Assert.Contains(log, line => line.Contains("render-failed", StringComparison.Ordinal));

        surface.Dispose();
        surfaceWithLog.Dispose();
    }
}
