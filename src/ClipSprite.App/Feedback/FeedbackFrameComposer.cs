using ClipSprite.Core.Halo;
using ClipSprite.Core.Sprites;
using ClipSprite.Platform.Windows.Overlay;
using ClipSprite.Shell.Feedback;
using ClipSprite.Shell.Settings;
using ClipSprite.Sprites;
using ClipSprite.Sprites.Motion;
using ClipSprite.Sprites.Render;
using SkiaSharp;

namespace ClipSprite.App.Feedback;

/// <summary>
/// The one place an overlay frame is described (task M2-4H H-5).
/// </summary>
/// <remarks>
/// <para>
/// The real overlay and the settings window's sample both build their
/// <see cref="OverlayFrameRequest"/> here, and both hand it to
/// <see cref="SkiaSpriteRenderer.ComposeOverlayFrame"/>. There is no second
/// composition path: an argument about "does the preview look like the real
/// thing" is an argument about whether both callers pass the same rectangles,
/// and nothing else.
/// </para>
/// <para>
/// Everything here is pure arithmetic over physical pixels. The only thing a
/// caller supplies that differs between the two is the anchor's size and
/// position, which is the single difference the task book allows.
/// </para>
/// </remarks>
public static class FeedbackFrameComposer
{
    /// <summary>Room around the sprite's box for the motion's own scale overshoot.</summary>
    public const int SpritePaddingPx = 8;

    /// <summary>Where the sprite comes to rest, and the window that shows it.</summary>
    /// <param name="Box">The resting box of the sprite.</param>
    /// <param name="Window">The rectangle the sprite window covers.</param>
    /// <param name="Direction">The direction the solver settled on.</param>
    /// <param name="Placed">Whether the sprite has anywhere to go at all.</param>
    public readonly record struct SpriteBoxPlan(
        PhysicalRect Box,
        PhysicalRect Window,
        SpriteDirection Direction,
        bool Placed);

    /// <summary>Everything the halo frame needs, in physical pixels.</summary>
    /// <param name="Settings">The feedback settings the frame is drawn from.</param>
    /// <param name="Placement">The placement the frame belongs to.</param>
    /// <param name="Anchor">The selection (or cursor) rectangle.</param>
    /// <param name="Bounds">The overlay window's rectangle.</param>
    /// <param name="ElapsedMs">Time since the animation began.</param>
    /// <param name="DurationMs">The animation's total duration.</param>
    /// <param name="ShowHalo">Whether this frame draws a halo at all.</param>
    /// <param name="Frame">The motion preset's sample at <paramref name="ElapsedMs"/>.</param>
    public readonly record struct HaloInput(
        FeedbackSettings Settings,
        FeedbackPlacement Placement,
        PhysicalRect Anchor,
        PhysicalRect Bounds,
        long ElapsedMs,
        long DurationMs,
        bool ShowHalo,
        MotionFrame Frame);

    /// <summary>Everything the sprite frame needs, in physical pixels.</summary>
    /// <param name="Settings">The feedback settings the frame is drawn from.</param>
    /// <param name="Anchor">The selection (or cursor) rectangle.</param>
    /// <param name="Bounds">The sprite window's rectangle.</param>
    /// <param name="Box">Where the sprite comes to rest.</param>
    /// <param name="ElapsedMs">Time since the animation began.</param>
    /// <param name="Scale">The emergence scale at <paramref name="ElapsedMs"/>.</param>
    /// <param name="Frame">The motion preset's sample at <paramref name="ElapsedMs"/>.</param>
    public readonly record struct SpriteInput(
        FeedbackSettings Settings,
        PhysicalRect Anchor,
        PhysicalRect Bounds,
        PhysicalRect Box,
        long ElapsedMs,
        double Scale,
        MotionFrame Frame);

    /// <summary>
    /// Whether a frame this far into the animation still shows the halo.
    /// "Halo follows the sprite" finishes the outline at 80 % of the duration;
    /// without it the two share one lifetime.
    /// </summary>
    public static bool ShowsHalo(FeedbackSettings settings, FeedbackPlacement placement, long elapsedMs, long durationMs) =>
        (!settings.HaloLinkedToSprite
         || elapsedMs < SettingsDefaults.HaloLinkedDurationFraction * durationMs)
        && (placement.Mode == HaloAnchorMode.Selection || placement.ShowHalo);

    /// <summary>The halo frame, or null when this instant draws no halo.</summary>
    public static OverlayFrameRequest? ComposeHalo(HaloInput input)
    {
        if (!input.ShowHalo)
        {
            return null;
        }

        var settings = input.Settings;
        var selection = input.Placement.Mode == HaloAnchorMode.Selection;
        var bounds = input.Bounds;

        SKRectI content;
        IReadOnlyList<HaloBandRect>? bands = null;
        var inward = false;
        var thickness = settings.HaloThicknessPx;

        if (selection)
        {
            content = ToLocal(input.Anchor, bounds);
        }
        else
        {
            var window = input.Placement.HaloWindowBounds;
            content = ToLocal(window, bounds);
            inward = HaloEdgeText.Parse(settings.HaloEdges) == HaloEdgeMask.All;

            // Task M2-4K: the profile is fed the thickness setting itself, not
            // the band depth. Feeding it the depth inflated the soft core to
            // depth * 0.52 (77 px -> 40 px instead of 14 px -> 7 px), which is
            // why 粗细 barely moved the window halo and the glow read as a wash
            // rather than a band. The depth still decides how far the band is
            // painted - the renderer's own table reads it from
            // HaloProfile.BandDepth - so the two numbers stay separate.
            thickness = settings.HaloThicknessPx;

            if (!inward)
            {
                bands = BuildWindowBands(input.Placement, bounds, settings.HaloSpreadPx);
            }
        }

        return new OverlayFrameRequest(
            bounds.Width,
            bounds.Height,
            content,
            new HaloOptions(
                true,
                settings.HaloColorArgb,
                thickness,
                HaloProfile.CornerRadiusPx(wholeWindow: !selection),
                Opacity: 1.0,
                HaloStyleRegistry.Resolve(settings.HaloStyleId).Kind,
                settings.HaloSpreadPx,
                settings.HaloIntensityPercent),
            Sprite: null,
            new SpriteRenderOptions(
                settings.SpriteTargetHeightPx,
                settings.SpriteOpacity,
                PreserveAspectRatio: true),
            input.ElapsedMs,
            // The halo fades with the animation but does not scale: the demo
            // fades its glow in, it does not grow it out of the text.
            Opacity: input.Frame.Opacity,
            Scale: 1.0,
            OffsetYPx: input.Frame.OffsetYPx,
            HaloBands: bands,
            HaloInward: inward);
    }

    /// <summary>The sprite frame, or null when there is no sprite to show.</summary>
    public static OverlayFrameRequest? ComposeSprite(SpriteInput input, SpriteDefinition? sprite)
    {
        if (sprite is null)
        {
            return null;
        }

        var settings = input.Settings;
        var bounds = input.Bounds;

        return new OverlayFrameRequest(
            bounds.Width,
            bounds.Height,
            ToLocal(input.Anchor, bounds),
            // Halo off: this window exists only for the sprite.
            new HaloOptions(false, settings.HaloColorArgb, 0, 0, 1.0),
            sprite,
            new SpriteRenderOptions(
                settings.SpriteTargetHeightPx,
                settings.SpriteOpacity,
                PreserveAspectRatio: true),
            input.ElapsedMs,
            input.Frame.Opacity,
            input.Scale,
            input.Frame.OffsetYPx,
            HaloBands: null,
            SpriteBox: ToLocal(input.Box, bounds),
            // The anchor is erased out of every sprite frame, so the emerging
            // sprite can never cover the text it sits beside.
            MaskRect: ToLocal(input.Anchor, bounds));
    }

    /// <summary>
    /// Where the sprite goes: fully outside the anchor, in the preferred
    /// direction if it fits, otherwise the first direction that does. The same
    /// solver, the same gap and the same overshoot padding run for the real
    /// overlay and for the sample; only <paramref name="screen"/> differs.
    /// </summary>
    /// <param name="anchor">The selection (or cursor) rectangle.</param>
    /// <param name="settings">The feedback settings.</param>
    /// <param name="screen">The rectangle the sprite must stay inside.</param>
    public static SpriteBoxPlan PlanSprite(PhysicalRect anchor, FeedbackSettings settings, PhysicalRect screen) =>
        PlanSprite(
            anchor,
            settings,
            screen,
            Math.Clamp(
                settings.SpriteTargetHeightPx,
                SettingsDefaults.MinSpriteTargetHeightPx,
                SettingsDefaults.MaxSpriteTargetHeightPx),
            SpritePaddingPx);

    /// <summary>
    /// The same plan with an explicit sprite size and overshoot padding, for
    /// callers that have already scaled their inputs (task M2-4I J-4): the
    /// settings sample solves with the 0.2-scale sprite size, which the
    /// full-size 24 px minimum clamp would otherwise silently undo.
    /// </summary>
    /// <param name="spriteSizePx">The sprite's side in physical pixels, at least 1.</param>
    /// <param name="paddingPx">Room around the box for the motion's scale overshoot.</param>
    public static SpriteBoxPlan PlanSprite(
        PhysicalRect anchor,
        FeedbackSettings settings,
        PhysicalRect screen,
        int spriteSizePx,
        int paddingPx)
    {
        if (anchor.IsEmpty)
        {
            return new SpriteBoxPlan(default, default, SpriteDirection.Down, Placed: false);
        }

        var size = Math.Max(1, spriteSizePx);
        var pad = Math.Max(0, paddingPx);

        var result = SpriteAnchorSolver.Solve(SpriteDirectionText.Parse(settings.SpriteDirection), size, size, settings.SpriteGapPx, new SpriteAnchorRect(anchor.Left, anchor.Top, anchor.Width, anchor.Height), new ScreenRect(screen.Left, screen.Top, screen.Width, screen.Height), visualInset: true);

        var box = new PhysicalRect(result.Box.Left, result.Box.Top, result.Box.Width, result.Box.Height);

        // The window is the union of the anchor and the box, so the emerging
        // sprite is never clipped by its own window, plus room for the motion's
        // scale overshoot.
        var window = Union(box, anchor);
        window = new PhysicalRect(
            window.Left - pad,
            window.Top - pad,
            window.Width + (2 * pad),
            window.Height + (2 * pad));

        return new SpriteBoxPlan(box, window, result.UsedDirection, Placed: true);
    }

    /// <summary>One rectangle in another's coordinate space.</summary>
    public static SKRectI ToLocal(PhysicalRect rect, PhysicalRect origin) =>
        new(
            rect.Left - origin.Left,
            rect.Top - origin.Top,
            rect.Right - origin.Left,
            rect.Bottom - origin.Top);

    /// <summary>The smallest rectangle containing both.</summary>
    public static PhysicalRect Union(PhysicalRect a, PhysicalRect b)
    {
        var left = Math.Min(a.Left, b.Left);
        var top = Math.Min(a.Top, b.Top);
        var right = Math.Max(a.Right, b.Right);
        var bottom = Math.Max(a.Bottom, b.Bottom);

        return new PhysicalRect(left, top, right - left, bottom - top);
    }

    /// <summary>
    /// The window band's depth (task M2-4J F-3):
    /// <c>ceil(max(thickness, spread * 2.2 + thickness))</c>, clamped to half the
    /// smaller window side. <see cref="HaloProfile.BandDepth"/> holds the one
    /// implementation - the band table in the renderer reads the same function,
    /// which cannot call back into this layer.
    /// </summary>
    public static int BandDepth(int thicknessPx, int spreadPx, double windowWidth, double windowHeight) =>
        HaloProfile.BandDepth(thicknessPx, spreadPx, windowWidth, windowHeight);

    /// <summary>
    /// The window-mode bands: one per selected edge, each the full length of the
    /// window, composited at the corners with max by
    /// <see cref="HaloRaster.RenderBands"/>.
    /// </summary>
    public static List<HaloBandRect> BuildWindowBands(
        FeedbackPlacement placement,
        PhysicalRect bounds,
        int spreadPx)
    {
        var window = placement.HaloWindowBounds;
        if (window.IsEmpty)
        {
            return [];
        }

        var depth = BandDepth(placement.DepthPx, spreadPx, window.Width, window.Height);

        var local = new PixelRect(
            window.Left - bounds.Left,
            window.Top - bounds.Top,
            window.Width,
            window.Height);

        var edges = HaloBandGeometry.Normalize(placement.Edges);
        var bands = new List<HaloBandRect>(4);

        foreach (var edge in new[]
                 {
                     HaloEdgeMask.Top, HaloEdgeMask.Bottom, HaloEdgeMask.Left, HaloEdgeMask.Right,
                 })
        {
            if (!edges.HasFlag(edge))
            {
                continue;
            }

            foreach (var rect in HaloBandGeometry.Build(local, edge, depth))
            {
                bands.Add(new HaloBandRect(rect, edge));
            }
        }

        return bands;
    }
}
