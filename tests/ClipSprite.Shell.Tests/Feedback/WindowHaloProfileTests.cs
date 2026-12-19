using ClipSprite.App.Feedback;
using ClipSprite.Core.Halo;
using ClipSprite.Platform.Windows.Overlay;
using ClipSprite.Shell.Feedback;
using ClipSprite.Shell.Settings;
using ClipSprite.Sprites.Motion;
using ClipSprite.Sprites.Render;
using Xunit;

namespace ClipSprite.Shell.Tests.Feedback;

/// <summary>
/// Task M2-4K: a whole-window halo is drawn from the thickness the user set,
/// not from the band depth the geometry derived from it.
/// </summary>
/// <remarks>
/// Feeding the profile the depth inflated the soft core to
/// <c>spread * 2.2 * 0.52</c> - 40 px instead of 7 px at the defaults - so the
/// thickness slider barely moved the window halo and the glow covered the whole
/// card as a wash. The depth still decides how far the band is painted.
/// </remarks>
public sealed class WindowHaloProfileTests
{
    private static readonly SkiaSpriteRenderer Renderer = new();

    private static readonly PhysicalRect Window = new(0, 0, 400, 300);

    private static FeedbackSettings Draft(int thicknessPx, int spreadPx = 24, int intensity = 55) =>
        SettingsDefaults.Current.Feedback with
        {
            HaloEnabled = true,
            HaloAnchor = "window",
            HaloEdges = "all",
            HaloStyleId = "soft",
            HaloThicknessPx = thicknessPx,
            HaloSpreadPx = spreadPx,
            HaloIntensityPercent = intensity,
        };

    private static OverlayFrameRequest Request(FeedbackSettings settings)
    {
        var placement = FeedbackPlacement.Window(
            Window,
            Window,
            Window,
            HaloEdgeMask.All,
            settings.HaloThicknessPx,
            "task-m2-4k");

        var request = FeedbackFrameComposer.ComposeHalo(new FeedbackFrameComposer.HaloInput(
            settings,
            placement,
            Window,
            Window,
            ElapsedMs: 0,
            DurationMs: settings.TotalDurationMs,
            ShowHalo: true,
            new MotionFrame(1.0, 1.0, 0.0)));

        Assert.NotNull(request);
        return request!;
    }

    [Fact]
    public void TheProfileGetsTheThicknessSettingItself()
    {
        var request = Request(Draft(thicknessPx: 14));

        // The band depth at these settings is ceil(24 * 2.2 + 14) = 67; the
        // profile must still be told 14.
        Assert.Equal(67, HaloProfile.BandDepth(14, 24));
        Assert.Equal(14, request.Halo.ThicknessPx);
        Assert.Equal(24, request.Halo.SpreadPx);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(8)]
    [InlineData(14)]
    [InlineData(42)]
    public void TheThicknessSettingIsWhatTheBandMeasures(int thickness)
    {
        Assert.Equal(thickness, Request(Draft(thickness)).Halo.ThicknessPx);
    }

    [Fact]
    public void AThickerBandReachesFurtherIntoTheWindow()
    {
        var thin = Alpha30(Request(Draft(thicknessPx: 2)));
        var thick = Alpha30(Request(Draft(thicknessPx: 42)));

        // Thirty pixels inside the frame the thin band is nearly out of light
        // (core 1.6 px) while the thick one still carries its tail there.
        Assert.True(thin < 90, $"thickness 2 lit 30 px in at {thin}");
        Assert.True(thick > thin + 40, $"thickness 42 -> {thick} was not clearly past 2 -> {thin}");
    }

    [Fact]
    public void TheGlowFillsInFromTheFrameRatherThanCoveringTheWindowFlat()
    {
        var frame = Request(Draft(thicknessPx: 14));

        var nearEdge = Alpha(frame, 20, 150);
        var middle = Alpha(frame, 200, 150);

        Assert.True(nearEdge > 0, "the band was blank just inside the frame");
        Assert.True(middle < nearEdge / 2, $"the middle {middle} was not darker than the band {nearEdge}");
    }

    private static int Alpha30(OverlayFrameRequest request) => Alpha(request, 30, 150);

    private static int Alpha(OverlayFrameRequest request, int x, int y)
    {
        var result = Renderer.ComposeOverlayFrame(request);
        return result.BgraPremultiplied[(((y * result.Width) + x) * 4) + 3];
    }
}
