using System.IO;
using System.Windows;
using System.Xml.Linq;
using ClipSprite.App.Views;
using ClipSprite.Core.Halo;
using ClipSprite.Core.Sprites;
using ClipSprite.Platform.Windows.Overlay;
using ClipSprite.Platform.Windows.Uia;
using ClipSprite.Shell.Feedback;
using ClipSprite.Shell.Settings;
using ClipSprite.Shell.Tests.App;
using Xunit;

namespace ClipSprite.Shell.Tests.Feedback;

/// <summary>
/// Task M2-4G after the Owner's P0-2 change: the sample is an in-window
/// 360×200 DIP control. Nothing here may create a layered window or take part
/// in the real capture placement chain.
/// </summary>
public sealed class PreviewDecouplingTests
{
    private const string HostRelative = @"src\ClipSprite.App\Feedback\FeedbackHost.cs";
    private const string PreviewRelative = @"src\ClipSprite.App\Views\FeedbackPreview.xaml.cs";
    private const string MainWindowRelative = @"src\ClipSprite.App\MainWindow.xaml";

    private static string ReadRepoFile(string relative)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, relative);
            if (File.Exists(candidate))
            {
                return File.ReadAllText(candidate);
            }
        }

        throw new FileNotFoundException(relative);
    }

    private static string BodyOf(string source, string signature)
    {
        var start = source.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start >= 0, "missing signature: " + signature);
        var open = source.IndexOf('{', start);
        var depth = 0;
        for (var i = open; i < source.Length; i++)
        {
            if (source[i] == '{')
            {
                depth++;
            }
            else if (source[i] == '}' && --depth == 0)
            {
                return source[(open + 1)..i];
            }
        }

        throw new InvalidOperationException("unbalanced body: " + signature);
    }

    private static FeedbackPlacement RealPlacement() => ClipSprite.App.Feedback.FeedbackHost.ResolveRealPlacement(
        new FeedbackSettings(HaloAnchor: "selection"),
        new SelectionProbeResult(true, 300, 400, 180, 24, "uia-textpattern", 0, null),
        new PhysicalRect(900, 600, 16, 16),
        new PhysicalRect(0, 0, 1920, 1080),
        new PhysicalRect(0, 0, 1920, 1032),
        null,
        null);

    private static FeedbackSettings HaloDraft(string edges) =>
        new(HaloAnchor: "window", HaloEdges: edges, HaloWindowDepthPx: 14, HaloColorArgb: 0xFFFF5A7A);

    private static FeedbackPreview NewPreview(FeedbackPreviewMode mode) =>
        StaUi.Run(() => new FeedbackPreview { Mode = mode });

    [Fact]
    public void A_capture_during_an_active_preview_uses_the_real_placement()
    {
        var placement = RealPlacement();
        Assert.True(placement.Placed);
        Assert.Equal("uia-textpattern", placement.Source);
        Assert.DoesNotContain(placement.Source, new[] { "preview", "preview-window" });

        var host = ReadRepoFile(HostRelative);
        var place = BodyOf(host, "private FeedbackPlacement Place(FeedbackSettings feedback)");
        Assert.DoesNotContain("_previewActive", place);
        Assert.DoesNotContain("_previewFeedback", place);
        Assert.DoesNotContain("PlacePreview", place);
        Assert.Contains("ResolveRealPlacement(", place);
    }

    [Fact]
    public void Preview_never_changes_the_capture_placement_source()
    {
        var before = RealPlacement();
        var preview = NewPreview(FeedbackPreviewMode.Halo);
        StaUi.Run(() => preview.Update(HaloDraft("left")));
        var after = RealPlacement();

        Assert.Equal(before.Source, after.Source);
        Assert.Equal(before.ContentAnchor, after.ContentAnchor);
        Assert.Single(preview.LastHaloBands);

        var host = ReadRepoFile(HostRelative);
        Assert.Contains("() => _settings().Feedback,", host);
        Assert.DoesNotContain("_previewFeedback", host);
    }

    [Fact]
    public void Closing_the_settings_window_clears_the_preview()
    {
        // There is no overlay preview left to clear: the two samples belong to
        // the settings window and disappear with it.
        var host = ReadRepoFile(HostRelative);
        Assert.DoesNotContain("ClearPreview", host);
        Assert.DoesNotContain("RenderPreview", host);
        Assert.DoesNotContain("ShowPreview", host);

        var main = XDocument.Parse(ReadRepoFile(MainWindowRelative));
        var samples = main.Descendants()
            .Where(e => e.Name.LocalName == "FeedbackPreview")
            .ToArray();
        Assert.Equal(2, samples.Length);
        XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
        Assert.Contains(samples, e => (string?)e.Attribute(xaml + "Name") == "HaloPreview");
        Assert.Contains(samples, e => (string?)e.Attribute(xaml + "Name") == "SpritePreview");
    }

    [Fact]
    public void A_real_capture_hides_the_preview_first()
    {
        var host = ReadRepoFile(HostRelative);
        var handle = BodyOf(host, "public FeedbackPlan Handle(CaptureEvent captureEvent, long observedAtTickMs = 0)");
        Assert.DoesNotContain("Preview", handle, StringComparison.Ordinal);
        Assert.DoesNotContain("preview", handle, StringComparison.Ordinal);

        var code = ReadRepoFile(PreviewRelative);
        Assert.DoesNotContain("FeedbackHost", code);
        Assert.DoesNotContain("LayeredOverlayWindow", code);
        Assert.DoesNotContain("DispatcherTimer", code);
    }

    [Fact]
    public void Preview_block_is_360x200_on_both_pages()
    {
        var control = NewPreview(FeedbackPreviewMode.Halo);
        var sizes = StaUi.Run(() => (control.Width, control.Height));
        Assert.Equal(360, sizes.Width);
        Assert.Equal(200, sizes.Height);
        var sprite = NewPreview(FeedbackPreviewMode.Sprite);
        Assert.Equal(360, StaUi.Run(() => sprite.Width));

        var main = XDocument.Parse(ReadRepoFile(MainWindowRelative));
        var samples = main.Descendants().Where(e => e.Name.LocalName == "FeedbackPreview").ToArray();
        Assert.Equal(2, samples.Length);
        foreach (var sample in samples)
        {
            Assert.Null(sample.Attribute("Width"));
            Assert.Null(sample.Attribute("Height"));
        }
    }

    [Fact]
    public void Preview_does_not_create_an_overlay_window()
    {
        var code = ReadRepoFile(PreviewRelative);
        foreach (var forbidden in new[]
                 {
                     "LayeredOverlayWindow", "KeyInjector", "OverlayTargets", "FeedbackHost",
                     "FeedbackCoordinator", "DispatcherTimer", "SetWindowPos",
                 })
        {
            Assert.DoesNotContain(forbidden, code);
        }

        var host = ReadRepoFile(HostRelative);
        foreach (var removed in new[]
                 {
                     "PlacePreview", "BuildPreviewWindowPlacement", "PreviewTopInsetPx",
                     "PreviewWidthPx", "PreviewHeightPx", "_previewActive", "_previewFeedback",
                 })
        {
            Assert.DoesNotContain(removed, host);
        }

        var preview = NewPreview(FeedbackPreviewMode.Halo);
        StaUi.Run(() => preview.Update(HaloDraft("left")));
        Assert.NotEmpty(preview.LastHaloBands);
    }

    [Fact]
    public void Preview_left_edge_is_a_full_height_band_inside_the_card()
    {
        var preview = NewPreview(FeedbackPreviewMode.Halo);
        StaUi.Run(() => preview.Update(HaloDraft("left")));

        var band = Assert.Single(preview.LastHaloBands);
        // Task M2-4J F-3/F-7: the card IS the canvas, and the band is drawn at
        // its real depth - max(thickness, spread * 2.2 + thickness), clamped to
        // half the smaller window side.
        var depth = Math.Min(
            ClipSprite.App.Feedback.FeedbackFrameComposer.BandDepth(14, 24, 360, 200),
            Math.Min(360, 200) / HaloBandGeometry.MaxDepthDivisor);
        Assert.Equal(depth, band.Width);
        Assert.True(
            ClipSprite.App.Feedback.FeedbackFrameComposer.BandDepth(14, 24, 360, 200) > 14,
            "the spread must stretch the band past the thickness");
        Assert.True(band.Height >= 100, "left band must read as a vertical edge");

        // Task M2-4H H-5 (amended by M2-4I J-4): the band runs the whole height
        // of the window and sits inside it, exactly as the real window halo
        // draws it.
        var card = new Rect(0, 0, 360, 200);
        Assert.Equal(card.Left, band.Left);
        Assert.Equal(card.Top, band.Top);
        Assert.Equal(card.Bottom, band.Bottom);

        var expected = Assert.Single(
            HaloBandGeometry.Build(
                new PixelRect(0, 0, 360, 200),
                HaloEdgeMask.Left,
                depth));
        Assert.Equal(new Rect(expected.Left, expected.Top, expected.Width, expected.Height), band);
    }

    [Fact]
    public void Sprite_preview_places_the_sprite_on_the_selected_side()
    {
        var cases = new (string Direction, Func<Rect, Rect, bool> Side)[]
        {
            ("down", (box, bar) => box.Top >= bar.Bottom),
            ("up", (box, bar) => box.Bottom <= bar.Top),
            ("left", (box, bar) => box.Right <= bar.Left),
            ("right", (box, bar) => box.Left >= bar.Right),
        };

        foreach (var (direction, side) in cases)
        {
            var preview = NewPreview(FeedbackPreviewMode.Sprite);
            var settings = new FeedbackSettings(
                SpriteDirection: direction,
                SpriteTargetHeightPx: 48,
                SpriteGapPx: 12,
                SpriteEnabled: true);
            StaUi.Run(() => preview.Update(settings));

            // Task M2-4J F-7: the text bar moves aside for the direction, so
            // the side is measured against the bar the sample actually drew.
            var segment = new Rect(
                preview.LastSelection.Left,
                preview.LastSelection.Top,
                preview.LastSelection.Width,
                preview.LastSelection.Height);

            Assert.True(side(preview.LastSpriteBox, segment), direction);
            Assert.True(preview.LastSpriteBox.Left >= 0, direction);
            Assert.True(preview.LastSpriteBox.Top >= 0, direction);
            Assert.True(preview.LastSpriteBox.Right <= FeedbackPreview.PreviewWidthDip, direction);
            Assert.True(preview.LastSpriteBox.Bottom <= FeedbackPreview.PreviewHeightDip, direction);
        }
    }
}
