using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml.Linq;
using ClipSprite.App.Feedback;
using ClipSprite.App.Views;
using ClipSprite.Core.Halo;
using ClipSprite.Core.Sprites;
using ClipSprite.Platform.Windows.Overlay;
using ClipSprite.Platform.Windows.Uia;
using ClipSprite.Shell.Feedback;
using ClipSprite.Shell.Settings;
using ClipSprite.Shell.Tests.App;
using ClipSprite.Sprites;
using ClipSprite.Sprites.Motion;
using ClipSprite.Sprites.Render;
using Xunit;

namespace ClipSprite.Shell.Tests.Feedback;

/// <summary>
/// Task M2-4H H-5: the settings window's sample is the real renderer's frame,
/// not a hand-drawn impression of it.
/// </summary>
/// <remarks>
/// The criterion in the task book is numeric: with the same settings, the
/// sample's halo profile and the real overlay's halo profile must agree within
/// 2/255 at every distance from the anchor's edge. The two differ only in the
/// size and position of the anchor they are drawn around.
/// </remarks>
public sealed class PreviewParityTests
{
    private const string PreviewRelative = @"src\ClipSprite.App\Views\FeedbackPreview.xaml.cs";
    private const string SurfaceRelative = @"src\ClipSprite.App\Feedback\FeedbackOverlaySurface.cs";
    private const string ComposerRelative = @"src\ClipSprite.App\Feedback\FeedbackFrameComposer.cs";
    private const string MainWindowRelative = @"src\ClipSprite.App\MainWindow.xaml";
    private const string ControlsRelative = @"src\ClipSprite.App\Themes\Controls.xaml";

    private static readonly SkiaSpriteRenderer Renderer = new();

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

    private static FeedbackSettings HaloDraft(HaloStyleKindKind style, int intensity) => new(
        HaloAnchor: "selection",
        HaloEnabled: true,
        SpriteEnabled: false,
        HaloStyleId: style.Id,
        HaloIntensityPercent: intensity,
        HaloSpreadPx: 24,
        HaloThicknessPx: 24,
        TotalDurationMs: 1200,
        HaloColorArgb: 0xFFFF7A59);

    /// <summary>A style id and the kind it resolves to, so a test reads plainly.</summary>
    private readonly record struct HaloStyleKindKind(string Id, HaloStyleKind Kind);

    private static FeedbackPreview NewPreview(FeedbackPreviewMode mode) =>
        StaUi.Run(() => new FeedbackPreview { Mode = mode });

    private static byte Alpha(byte[] bgra, int width, int x, int y) => bgra[(((y * width) + x) * 4) + 3];

    /// <summary>The band depth the sample paints, capped the way the geometry caps it.</summary>
    private static int BandDepth(int thicknessPx, int spreadPx) => Math.Min(
        FeedbackFrameComposer.BandDepth(thicknessPx, spreadPx, 360, 200),
        Math.Min(360, 200) / HaloBandGeometry.MaxDepthDivisor);

    /// <summary>
    /// The frame the real overlay path composes for a selection anchor, drawn by
    /// the same renderer the overlay uses.
    /// </summary>
    private static (byte[] Frame, int Width, FeedbackPlacement Placement) RealHaloFrame(FeedbackSettings feedback)
    {
        // Task M2-4J F-7: both frames now draw the settings' own pixel sizes, so
        // the two differ only in where the anchor sits on its screen - the
        // profile at a given distance from the anchor's edge is the same number.
        var anchor = new PhysicalRect(700, 455, 400, 90);

        var placement = ClipSprite.App.Feedback.FeedbackHost.ResolveRealPlacement(
            feedback with { HaloAnchor = "selection" },
            new SelectionProbeResult(true, anchor.Left, anchor.Top, anchor.Width, anchor.Height, "uia-textpattern", 0, null),
            new PhysicalRect(900, 600, 3, 3),
            new PhysicalRect(0, 0, 1800, 1000),
            new PhysicalRect(0, 0, 1800, 1000),
            null,
            null);

        Assert.True(placement.Placed);

        var request = FeedbackFrameComposer.ComposeHalo(new FeedbackFrameComposer.HaloInput(
            feedback,
            placement,
            placement.ContentAnchor,
            placement.Bounds,
            ElapsedMs: 0,
            DurationMs: feedback.TotalDurationMs,
            ShowHalo: true,
            new MotionFrame(1.0, 1.0, 0.0)));

        Assert.NotNull(request);
        var result = Renderer.ComposeOverlayFrame(request!);
        return (result.BgraPremultiplied, result.Width, placement);
    }

    [Fact]
    public void TheSampleDrawsOneFramePerSamplePixel()
    {
        var preview = NewPreview(FeedbackPreviewMode.Halo);
        StaUi.Run(() => preview.Update(HaloDraft(new("soft", HaloStyleKind.Soft), 55)));

        Assert.Null(preview.LastFrameError);
        Assert.True(preview.TryGetFrame(out var frame, out var width, out var height));
        Assert.Equal(360, width);
        Assert.Equal(200, height);
        Assert.Equal(360 * 200 * 4, frame.Length);
    }

    [Fact]
    public void TheSampleAndTheRealOverlayCallTheSameComposer()
    {
        var composer = ReadRepoFile(ComposerRelative);
        Assert.Contains("ComposeOverlayFrame", ReadRepoFile(PreviewRelative), StringComparison.Ordinal);
        Assert.Contains("FeedbackFrameComposer.ComposeHalo", ReadRepoFile(PreviewRelative), StringComparison.Ordinal);
        Assert.Contains("FeedbackFrameComposer.ComposeSprite", ReadRepoFile(PreviewRelative), StringComparison.Ordinal);
        Assert.Contains("FeedbackFrameComposer.ComposeHalo", ReadRepoFile(SurfaceRelative), StringComparison.Ordinal);
        Assert.Contains("FeedbackFrameComposer.ComposeSprite", ReadRepoFile(SurfaceRelative), StringComparison.Ordinal);

        // One composer, and it hands every frame to the renderer's own
        // ComposeOverlayFrame.
        Assert.DoesNotContain("System.Windows.Shapes.Rectangle", composer);

        // The old hand-drawn preview shapes and its placeholder are gone.
        var preview = ReadRepoFile(PreviewRelative);
        Assert.DoesNotContain("Ellipse", preview);
        Assert.DoesNotContain("BlurEffect", preview);
    }

    [Theory]
    [InlineData("soft")]
    [InlineData("inner")]
    [InlineData("solid")]
    public void TheHaloProfileAgreesWithTheRealOverlayWithinTwoOfTwoHundredFiftyFive(string styleId)
    {
        var kind = HaloStyleRegistry.Resolve(styleId).Kind;
        var feedback = HaloDraft(new(styleId, kind), 55);

        var preview = NewPreview(FeedbackPreviewMode.Halo);
        StaUi.Run(() => preview.Update(feedback));
        Assert.True(preview.TryGetFrame(out var sample, out var sampleWidth, out _));

        var (real, realWidth, realPlacement) = RealHaloFrame(feedback);
        var realAnchor = FeedbackFrameComposer.ToLocal(realPlacement.ContentAnchor, realPlacement.Bounds);

        var sampleAnchor = FeedbackPreview.HaloSelection;

        // F-7: both frames draw the settings' own pixels, so the same distance
        // from the anchor's edge is the same alpha in both - up to the 8-bit
        // rounding the two rasterisations can differ by.
        for (var distance = 0; distance < 12; distance++)
        {
            var sampleAlpha = Alpha(
                sample,
                sampleWidth,
                sampleAnchor.Left - 1 - distance,
                sampleAnchor.Top + (sampleAnchor.Height / 2));

            var realAlpha = Alpha(
                real,
                realWidth,
                realAnchor.Left - 1 - distance,
                realAnchor.Top + (realAnchor.Height / 2));

            Assert.InRange(sampleAlpha, realAlpha - 2, realAlpha + 2);
        }
    }

    [Fact]
    public void TheSampleDrawsTheSelectedSpriteInsteadOfAPlaceholder()
    {
        var feedback = new FeedbackSettings(
            HaloAnchor: "selection",
            SpriteEnabled: true,
            SpriteId: "emoji-1f680",
            SpriteTargetHeightPx: 76,
            SpriteGapPx: 12,
            SpriteDirection: "down",
            TotalDurationMs: 1200);

        var preview = NewPreview(FeedbackPreviewMode.Sprite);
        StaUi.Run(() => preview.Update(feedback));

        Assert.Null(preview.LastFrameError);
        Assert.True(preview.LastSpriteBox.Width > 0 && preview.LastSpriteBox.Height > 0);

        Assert.True(preview.TryGetFrame(out var frame, out var width, out _));

        var box = preview.LastSpriteBox;
        var lit = 0;
        for (var y = (int)box.Top; y < (int)box.Bottom; y++)
        {
            for (var x = (int)box.Left; x < (int)box.Right; x++)
            {
                if (Alpha(frame, width, x, y) > 0)
                {
                    lit++;
                }
            }
        }

        // F-7: the sample draws the sprite at its real 76 px, so the box holds
        // thousands of painted pixels rather than a smear.
        Assert.True(lit > 1000, $"the sprite box holds {lit} painted pixels");

        // And it is the sprite the draft names, not the default one.
        var rocket = SpriteCatalog.Find("emoji-1f680", string.Empty);
        var smiley = SpriteCatalog.Default;
        Assert.NotEqual(smiley.Id, rocket?.Id);

        var other = NewPreview(FeedbackPreviewMode.Sprite);
        StaUi.Run(() => other.Update(feedback with { SpriteId = smiley.Id }));
        Assert.True(other.TryGetFrame(out var otherFrame, out _, out _));
        Assert.NotEqual(frame, otherFrame);
    }

    [Fact]
    public void IntensityMakesTheHaloDenserInsteadOfWhiter()
    {
        var faint = NewPreview(FeedbackPreviewMode.Halo);
        var strong = NewPreview(FeedbackPreviewMode.Halo);

        StaUi.Run(() => faint.Update(HaloDraft(new("solid", HaloStyleKind.Solid), 30)));
        StaUi.Run(() => strong.Update(HaloDraft(new("solid", HaloStyleKind.Solid), 90)));

        Assert.True(faint.TryGetFrame(out var faintFrame, out var width, out _));
        Assert.True(strong.TryGetFrame(out var strongFrame, out _, out _));

        var anchor = FeedbackPreview.HaloSelection;
        var x = anchor.Left - 1;
        var y = anchor.Top + (anchor.Height / 2);
        var offset = (((y * width) + x) * 4);

        var faintAlpha = faintFrame[offset + 3];
        var strongAlpha = strongFrame[offset + 3];
        Assert.True(strongAlpha > faintAlpha, $"{strongAlpha} vs {faintAlpha}");

        // Premultiplied: the colour-to-alpha ratio is the halo's own colour, so
        // a denser halo carries the same hue at a higher alpha. Whitening would
        // move that ratio toward white instead.
        var faintRatio = faintFrame[offset] / (double)Math.Max(1, (int)faintAlpha);
        var strongRatio = strongFrame[offset] / (double)Math.Max(1, (int)strongAlpha);
        Assert.InRange(strongRatio, faintRatio - 0.05, faintRatio + 0.05);
    }

    [Fact]
    public void TheThicknessChangesTheBandWidthAndNotTheEdgeLength()
    {
        var thin = NewPreview(FeedbackPreviewMode.Halo);
        var thick = NewPreview(FeedbackPreviewMode.Halo);
        // Task M2-4J F-3/F-7: the band is drawn at its real depth,
        // max(thickness, spread * 2.2 + thickness), capped by the band
        // geometry at a quarter of the canvas' shorter side.
        var edges = new FeedbackSettings(
            HaloAnchor: "window",
            HaloEdges: "left",
            HaloWindowDepthPx: 8,
            HaloSpreadPx: 2);

        StaUi.Run(() => thin.Update(edges));
        StaUi.Run(() => thick.Update(edges with { HaloWindowDepthPx = 30 }));

        var thinBand = Assert.Single(thin.LastHaloBands);
        var thickBand = Assert.Single(thick.LastHaloBands);

        Assert.Equal(BandDepth(8, 2), thinBand.Width);
        Assert.Equal(BandDepth(30, 2), thickBand.Width);
        Assert.True(thickBand.Width > thinBand.Width, $"{thinBand.Width} -> {thickBand.Width}");
        Assert.Equal(thinBand.Height, thickBand.Height);
        Assert.Equal(200, thickBand.Height);
    }

    [Fact]
    public void TheGapAtZeroPutsTheSpriteVisuallyAgainstTheSelection()
    {
        var feedback = new FeedbackSettings(
            HaloAnchor: "selection",
            SpriteEnabled: true,
            SpriteTargetHeightPx: 80,
            SpriteGapPx: 0,
            SpriteDirection: "down");

        var preview = NewPreview(FeedbackPreviewMode.Sprite);
        StaUi.Run(() => preview.Update(feedback));

        // 0 % is not zero pixels: the glyph's own 9 % blank margin is taken out
        // of the distance, floored at 12 % of the sprite's size, so the mark
        // itself touches the selection edge. F-7: the sample draws the sprite
        // at its real 80 px, so the inset is the real one.
        var expected = SpriteAnchorSolver.VisualGapPx(0, feedback.SpriteTargetHeightPx);
        Assert.Equal(-7, expected);
        Assert.Equal(
            FeedbackPreview.SpriteSelection.Bottom + expected,
            (int)preview.LastSpriteBox.Top);
    }

    [Fact]
    public void EveryPercentRangeMapsOntoTheDocumentedPixels()
    {
        // Task M2-4J F-11: thickness now spans 2-42 px and spread 2-62 px.
        Assert.Equal(16, FeedbackParameterRanges.HaloThickness.FromPercent(35));
        Assert.Equal(55, FeedbackParameterRanges.HaloThickness.PercentOf(24));
        Assert.Equal(16, FeedbackParameterRanges.HaloSpread.FromPercent(23));
        Assert.Equal(37, FeedbackParameterRanges.HaloSpread.PercentOf(24));
        Assert.Equal(15, FeedbackParameterRanges.SpriteSize.PercentOf(76));

        Assert.Equal(2, FeedbackParameterRanges.HaloThickness.FromPercent(0));
        Assert.Equal(42, FeedbackParameterRanges.HaloThickness.FromPercent(100));
        Assert.Equal(2, FeedbackParameterRanges.HaloSpread.FromPercent(0));
        Assert.Equal(62, FeedbackParameterRanges.HaloSpread.FromPercent(100));

        // Task M2-4K's sprite map was 2-160 px like the prototype's own,
        // `max(2, round(160 * pct / 100))`; task M2-4K-R1 raised the ceiling to
        // 480 px at the Owner's request. Still linear between the ends,
        // 2 + 4.78 * pct, so 30 % is 145 px where the prototype would round to 48.
        Assert.Equal(2, FeedbackParameterRanges.SpriteSize.FromPercent(0));
        Assert.Equal(480, FeedbackParameterRanges.SpriteSize.FromPercent(100));
        Assert.Equal(145, FeedbackParameterRanges.SpriteSize.FromPercent(30));
    }

    [Fact]
    public void ASliderClickMovesTheThumbToThePointAndTheScopeSitsOnTheTitleRow()
    {
        var controls = XDocument.Parse(ReadRepoFile(ControlsRelative));
        XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

        var sliderStyle = controls.Descendants()
            .Single(e => e.Name.LocalName == "Style" && (string?)e.Attribute("TargetType") == "Slider");

        Assert.Contains(
            sliderStyle.Elements(),
            e => e.Name.LocalName == "Setter"
                 && (string?)e.Attribute("Property") == "IsMoveToPointEnabled"
                 && (string?)e.Attribute("Value") == "True");

        var main = XDocument.Parse(ReadRepoFile(MainWindowRelative));
        var scope = main.Descendants()
            .Single(e => e.Name.LocalName == "TextBlock" && (string?)e.Attribute("Text") == "高亮范围");

        // H-6: the title and the segmented buttons share one row.
        var row = scope.Ancestors().First(e => (string?)e.Attribute("Style") is string style
                                                && style.Contains("Row", StringComparison.Ordinal));
        Assert.Contains("Row", (string?)row.Attribute("Style")!, StringComparison.Ordinal);
        Assert.DoesNotContain("RowStacked", (string?)row.Attribute("Style")!, StringComparison.Ordinal);

        var segments = row.Descendants()
            .Where(e => e.Name.LocalName == "RadioButton")
            .ToArray();
        Assert.Equal(2, segments.Length);
        foreach (var segment in segments)
        {
            Assert.Equal("12.5", (string?)segment.Attribute("FontSize"));
            Assert.Equal("84", (string?)segment.Attribute("MinWidth"));
            Assert.Equal("26", (string?)segment.Attribute("Height"));
        }
    }
}