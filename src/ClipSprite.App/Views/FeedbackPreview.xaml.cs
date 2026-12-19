using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using ClipSprite.App.Feedback;
using ClipSprite.Core.Halo;
using ClipSprite.Core.Sprites;
using ClipSprite.Platform.Windows.Overlay;
using ClipSprite.Shell.Feedback;
using ClipSprite.Shell.Settings;
using ClipSprite.Sprites;
using ClipSprite.Sprites.Motion;
using ClipSprite.Sprites.Render;

namespace ClipSprite.App.Views;

/// <summary>Which in-window sample the control draws.</summary>
public enum FeedbackPreviewMode
{
    /// <summary>The 高亮 page: a fake window card with the halo and sprite.</summary>
    Halo,

    /// <summary>The 精灵 page: a fake text line with the sprite beside the selection.</summary>
    Sprite,
}

/// <summary>
/// A fixed 360×200 sample drawn from a settings draft, through the very same
/// composition the real overlay uses (task M2-4H H-5, amended by M2-4J F-7).
/// </summary>
/// <remarks>
/// <para>
/// The sample owns a 360×200 pixel space and draws into it 1:1 (task M2-4J
/// F-7). Every frame is built by <see cref="FeedbackFrameComposer"/> and
/// rendered by <see cref="SkiaSpriteRenderer.ComposeOverlayFrame"/> - the same
/// two calls the real overlay makes - so the only difference between the two
/// pictures is the rectangle the anchor happens to have. The sample used to
/// shrink every linear dimension by a fifth, which made a 16-DIP text row read
/// as a three-pixel smear; the Owner asked for true pixels and this is what
/// that means.
/// </para>
/// <para>
/// One dimension cannot be true: the sprite's gap. A 200 px gap plus a sprite
/// does not fit under a 16 px text row on a 200 px tall canvas, and solving it
/// at the settings' own pixels leaves the slider visibly dead above about 46 %
/// (task M2-4K). The sample therefore scales the gap axis by the room it has -
/// see <see cref="SampleGapPx"/> - and leaves every other number exact.
/// </para>
/// <para>
/// The sprite's own size is the same story once the settings allow up to
/// 480 px (task M2-4K-R1): a 480 px sprite under a 16 px text row leaves the
/// gap slider 8 px of travel, and every size above 140 px would draw the same
/// clamped picture. <see cref="SampleSizeFor"/> therefore caps the sprite at
/// what the canvas holds *after* leaving <see cref="MinSampleGapRoomPx"/> for
/// the gap, so both sliders move on every step; the sprite is marked
/// "已缩小显示" whenever it had to be capped.
/// </para>
/// <para>
/// Nothing here talks to a window, a hook, a capture or a clipboard. The fake
/// window and text line underneath are plain WPF shapes; the halo and the
/// sprite on top are the renderer's own pixels.
/// </para>
/// </remarks>
public sealed partial class FeedbackPreview : UserControl
{
    /// <summary>Every instance has exactly this size; pages may not override it.</summary>
    public const double PreviewWidthDip = 360;
    public const double PreviewHeightDip = 200;

    /// <summary>
    /// The sample window card on the 高亮 page: the whole 360×200 canvas, a
    /// window of exactly the sample's own size (task M2-4J F-7).
    /// </summary>
    public const double CardWidthDip = PreviewWidthDip;
    public const double CardHeightDip = PreviewHeightDip;

    /// <summary>The fake selected text on the 精灵 page: one 16-DIP text row (task M2-4J F-7).</summary>
    public const double TextBarWidthDip = 300;
    public const double TextBarHeightDip = 16;

    /// <summary>The fake window card, in sample pixels.</summary>
    public const double CardLeft = (PreviewWidthDip - CardWidthDip) / 2;
    public const double CardTop = (PreviewHeightDip - CardHeightDip) / 2;

    /// <summary>Width of the fake selection inside the text line.</summary>
    public const double SelectedSegmentWidth = 80;

    /// <summary>Margin between the text bar and the canvas edge, in sample pixels.</summary>
    public const double BarMarginDip = 14;

    /// <summary>
    /// Where the text bar sits inside the canvas, in sample pixels (task M2-4J
    /// F-7). The bar makes room for the sprite: for a downward sprite it sits a
    /// fifth of the way down, for an upward sprite a fifth of the way up, and
    /// for a sideways sprite it slides flush against the far edge, which is as
    /// much room as a 300-wide bar leaves in a 360-wide canvas.
    /// </summary>
    public static Rect TextBarFor(SpriteDirection direction) => direction switch
    {
        SpriteDirection.Up => new Rect(
            (PreviewWidthDip - TextBarWidthDip) / 2,
            Math.Round(PreviewHeightDip * 0.86) - (TextBarHeightDip / 2),
            TextBarWidthDip,
            TextBarHeightDip),
        SpriteDirection.Left => new Rect(
            PreviewWidthDip - TextBarWidthDip,
            (PreviewHeightDip - TextBarHeightDip) / 2,
            TextBarWidthDip,
            TextBarHeightDip),
        SpriteDirection.Right => new Rect(
            0,
            (PreviewHeightDip - TextBarHeightDip) / 2,
            TextBarWidthDip,
            TextBarHeightDip),
        _ => new Rect(
            (PreviewWidthDip - TextBarWidthDip) / 2,
            Math.Round(PreviewHeightDip * 0.14) - (TextBarHeightDip / 2),
            TextBarWidthDip,
            TextBarHeightDip),
    };

    /// <summary>The selection inside the bar for a direction (task M2-4J F-7).</summary>
    public static PhysicalRect SelectionFor(SpriteDirection direction)
    {
        var bar = TextBarFor(direction);
        return new PhysicalRect(
            (int)(bar.Left + ((bar.Width - SelectedSegmentWidth) / 2)),
            (int)bar.Top,
            (int)SelectedSegmentWidth,
            (int)bar.Height);
    }

    /// <summary>
    /// The selection on the 精灵 page, in sample pixels: an 80×16 DIP run of
    /// selected text, drawn at its real size. This is the downward-sprite
    /// layout; <see cref="SelectionFor"/> gives the others.
    /// </summary>
    public static readonly PhysicalRect SpriteSelection = SelectionFor(SpriteDirection.Down);

    /// <summary>
    /// The selection on the 高亮 page, in sample pixels. The card covers the
    /// whole canvas, so both pages show the same geometry: the same selection
    /// rectangle, drawn at its real size (task M2-4J F-7).
    /// </summary>
    public static readonly PhysicalRect HaloSelection = SelectionFor(SpriteDirection.Down);

    /// <summary>
    /// The largest sprite the sample draws at true size; a bigger one is scaled
    /// down and the sample says so (task M2-4J F-7). The note carries no
    /// number: a pixel read-out in the sample is what F-9 removes.
    /// </summary>
    public const int MaxSampleSpritePx = 140;

    /// <summary>
    /// The room the sample always leaves for the gap, in sample pixels (task
    /// M2-4K-R1). Without it a big sprite takes the whole 148 px the canvas has
    /// under the text row and the gap slider dies exactly where the Owner found
    /// it dead before: 140 px of sprite leaves 8 px of travel out of 200.
    /// A fifth of the canvas keeps every step of that slider visible.
    /// </summary>
    public const int MinSampleGapRoomPx = 40;

    /// <summary>The note shown when the sprite had to be scaled down to fit.</summary>
    public const string ScaledDownNote = "已缩小显示";

    /// <summary>True when the last draw scaled the sprite down to fit the canvas.</summary>
    public bool LastSpriteWasScaled { get; private set; }

    /// <summary>
    /// The gap the last draw placed the sprite at, in sample pixels (task
    /// M2-4K). Not the settings' own gap: see <see cref="SampleGapPx"/>.
    /// </summary>
    public int LastSampleGapPx { get; private set; }

    /// <summary>
    /// The sprite height the last draw used, in sample pixels (task M2-4K-R1):
    /// the settings' own size when the canvas can hold it, otherwise the largest
    /// that still leaves <see cref="MinSampleGapRoomPx"/> for the gap.
    /// </summary>
    public int SampleSpritePx { get; private set; } = 1;

    /// <summary>The selection the last draw used, in sample pixels.</summary>
    public PhysicalRect LastSelection { get; private set; } = SpriteSelection;

    /// <summary>The text bar the last draw used, in sample pixels.</summary>
    public Rect LastTextBar { get; private set; } = TextBarFor(SpriteDirection.Down);

    private static readonly PixelRect FrameBounds =
        new(0, 0, (int)PreviewWidthDip, (int)PreviewHeightDip);

    private readonly SkiaSpriteRenderer _renderer = new(enableCustomFrameCache: true);
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    private WriteableBitmap? _bitmap;
    private byte[]? _frame;
    private long _playStartedMs;
    private long _playDurationMs;
    private bool _playing;

    /// <summary>The draft this control last drew, exposed for verification.</summary>
    public FeedbackSettings LastFeedback { get; private set; } = SettingsDefaults.Current.Feedback;

    /// <summary>True while the emergence animation is on the sample.</summary>
    public bool IsPlaying => _playing;

    /// <summary>How many times <see cref="UpdateAndPlay"/> started the animation (task M2-4I J-1).</summary>
    public int PlayStartCount { get; private set; }

    /// <summary>How many frames this control has rendered, settled or animated.</summary>
    public int RenderCount { get; private set; }

    /// <summary>How many custom-sprite decodes this sample's renderer has run (J-2's cache shows up here).</summary>
    public int RendererDecodeCount => _renderer.DecodeCount;

    /// <summary>The compose time of the most recent frame, in milliseconds.</summary>
    public double LastComposeMs { get; private set; }

    /// <summary><see cref="Environment.TickCount64"/> of the most recent frame render.</summary>
    public long LastRenderTickMs { get; private set; }

    /// <summary>The tick the running animation started at; a test seam for "restarts from t=0".</summary>
    internal long PlayOriginMsForTests => _playStartedMs;

    /// <summary>The duration the running animation was started with; a test seam.</summary>
    internal long PlayDurationMsForTests => _playDurationMs;

    /// <summary>Band rectangles in sample coordinates from the last 高亮 draw.</summary>
    public IReadOnlyList<Rect> LastHaloBands { get; private set; } = [];

    /// <summary>Sprite box in sample coordinates from the last draw.</summary>
    public Rect LastSpriteBox { get; private set; } = Rect.Empty;

    /// <summary>Which sample this instance draws.</summary>
    public FeedbackPreviewMode Mode { get; set; } = FeedbackPreviewMode.Halo;

    /// <summary>The data root custom sprites are resolved against; blank is fine.</summary>
    public string DataRoot { get; set; } = string.Empty;

    /// <summary>Why the last frame could not be drawn, or null when it was.</summary>
    public string? LastFrameError { get; private set; }

    public FeedbackPreview()
    {
        InitializeComponent();
        Width = PreviewWidthDip;
        Height = PreviewHeightDip;
        Update(LastFeedback);
    }

    /// <summary>
    /// Redraws the settled frame once from the draft and never starts the
    /// animation: a slider drag calls this for every step (task M2-4I J-1).
    /// </summary>
    public void Update(FeedbackSettings feedback)
    {
        ArgumentNullException.ThrowIfNull(feedback);
        ApplyDraft(feedback);
        RenderFrame(HoldElapsedMs(feedback));
    }

    /// <summary>
    /// Applies the draft immediately and plays the emergence once from t=0: a
    /// release, a discrete control or a page switch calls this after its
    /// debounce. A running animation is stopped first, so the new values take
    /// effect at once and one call is exactly one play start.
    /// </summary>
    public void UpdateAndPlay(FeedbackSettings feedback)
    {
        ArgumentNullException.ThrowIfNull(feedback);

        if (_playing)
        {
            Stop();
        }

        // Task M2-4K-R1: the draft's scene applies before the animation starts.
        // It used to apply only through the debounced settled redraw, which the
        // window skips while a play is on screen ("the animation already draws
        // the draft's values" - true of the frame, never of the scene). So a
        // direction change moved neither the bar nor the selection for as long
        // as the play ran, and stayed put afterwards until some later redraw;
        // the Owner read that as "方向调了没变，过一会才变".
        ApplyDraft(feedback);

        _playStartedMs = _clock.ElapsedMilliseconds;
        _playDurationMs = Math.Max(1, feedback.TotalDurationMs);
        _playing = true;
        PlayStartCount++;

        // The animation's own first frame, so the picture is the draft's from
        // this call on rather than the previous play's.
        RenderFrame(0);

        CompositionTarget.Rendering -= OnAnimationFrame;
        CompositionTarget.Rendering += OnAnimationFrame;
    }

    /// <summary>
    /// Everything that does not depend on the animation's clock: the draft, the
    /// scene underneath, and the sample's sprite size and gap. Both entry points
    /// go through it, so a settled redraw and a play start cannot disagree about
    /// what the draft looks like.
    /// </summary>
    private void ApplyDraft(FeedbackSettings feedback)
    {
        LastFeedback = feedback;
        LastHaloBands = [];
        LastSpriteBox = Rect.Empty;
        LastSpriteWasScaled = false;
        LastSampleGapPx = 0;
        LastFrameError = null;

        var direction = SpriteDirectionText.Parse(feedback.SpriteDirection);
        LastTextBar = TextBarFor(direction);
        LastSelection = SelectionFor(direction);

        if (Mode == FeedbackPreviewMode.Sprite)
        {
            var requested = Math.Clamp(
                feedback.SpriteTargetHeightPx,
                SettingsDefaults.MinSpriteTargetHeightPx,
                SettingsDefaults.MaxSpriteTargetHeightPx);
            SampleSpritePx = SampleSizeFor(feedback, LastSelection, ToPhysical(FrameBounds), requested);
            LastSpriteWasScaled = requested > SampleSpritePx;
            LastSampleGapPx = SampleGapPx(feedback, LastSelection, ToPhysical(FrameBounds), SampleSpritePx);
        }

        DrawScene(feedback);
    }

    /// <summary>
    /// The frame this control last drew, as premultiplied BGRA - the exact
    /// buffer the real overlay renders, for the parity check.
    /// </summary>
    public bool TryGetFrame(out byte[] bgra, out int width, out int height)
    {
        bgra = _frame ?? [];
        width = _frame is null ? 0 : FrameBounds.Width;
        height = _frame is null ? 0 : FrameBounds.Height;
        return _frame is not null;
    }

    /// <summary>The frame the sample settles on, in milliseconds.</summary>
    private static long HoldElapsedMs(FeedbackSettings feedback) =>
        Math.Max(1, feedback.TotalDurationMs) / 2;

    private void OnAnimationFrame(object? sender, EventArgs e)
    {
        var elapsed = _clock.ElapsedMilliseconds - _playStartedMs;
        if (elapsed >= _playDurationMs)
        {
            Stop();
            RenderFrame(HoldElapsedMs(LastFeedback));
            return;
        }

        RenderFrame(elapsed);
    }

    private void Stop()
    {
        if (!_playing)
        {
            return;
        }

        _playing = false;
        CompositionTarget.Rendering -= OnAnimationFrame;
    }

    private void RenderFrame(long elapsedMs)
    {
        RenderCount++;
        LastRenderTickMs = Environment.TickCount64;
        var composeWatch = Stopwatch.StartNew();

        try
        {
            var request = Mode == FeedbackPreviewMode.Sprite
                ? ComposeSprite(LastFeedback, elapsedMs)
                : ComposeHalo(LastFeedback, elapsedMs);

            if (request is null)
            {
                _frame = null;
                FrameImage.Source = null;
                return;
            }

            var result = _renderer.ComposeOverlayFrame(request);
            _frame = result.BgraPremultiplied;

            if (_bitmap is null
                || _bitmap.PixelWidth != result.Width
                || _bitmap.PixelHeight != result.Height)
            {
                _bitmap = new WriteableBitmap(
                    result.Width,
                    result.Height,
                    96,
                    96,
                    PixelFormats.Pbgra32,
                    null);
                FrameImage.Source = _bitmap;
            }

            _bitmap.WritePixels(
                new Int32Rect(0, 0, result.Width, result.Height),
                result.BgraPremultiplied,
                result.Width * 4,
                0);
        }
        catch (Exception error)
        {
            // The settings window must survive a renderer fault; the reason is
            // kept so a test can tell "drew nothing" from "could not draw".
            LastFrameError = error.GetType().Name + ": " + error.Message;
            _frame = null;
            FrameImage.Source = null;
        }
        finally
        {
            composeWatch.Stop();
            LastComposeMs = composeWatch.Elapsed.TotalMilliseconds;
        }
    }

    /// <summary>The halo frame for the draft - the real overlay's own composer.</summary>
    private OverlayFrameRequest? ComposeHalo(FeedbackSettings feedback, long elapsedMs)
    {
        var durationMs = Math.Max(1, feedback.TotalDurationMs);
        var preset = MotionPresets.Resolve(feedback.MotionPresetId);
        var frame = preset.Sample(MotionTimeline.Normalize(elapsedMs, (int)durationMs));

        var windowScope = HaloScope(feedback) == HaloAnchorMode.Window;
        var anchor = windowScope ? CardRect() : HaloSelection;
        var placement = windowScope
            ? FeedbackPlacement.Window(
                ToPhysical(FrameBounds),
                anchor,
                CardRect(),
                HaloEdgeText.Parse(feedback.HaloEdges),
                feedback.HaloWindowDepthPx,
                PreviewSource)
            : FeedbackPlacement.Selection(
                OverlayPlacementResult.At(ToPhysical(FrameBounds), PreviewSource),
                anchor);

        LastHaloBands = windowScope
            ? ToRects(FeedbackFrameComposer.BuildWindowBands(
                placement,
                ToPhysical(FrameBounds),
                feedback.HaloSpreadPx))
            : Array.Empty<Rect>();

        return FeedbackFrameComposer.ComposeHalo(new FeedbackFrameComposer.HaloInput(
            feedback,
            placement,
            anchor,
            ToPhysical(FrameBounds),
            elapsedMs,
            durationMs,
            ShowHalo: feedback.HaloEnabled,
            frame));
    }

    /// <summary>The sprite frame for the draft - the real overlay's own composer.</summary>
    private OverlayFrameRequest? ComposeSprite(FeedbackSettings feedback, long elapsedMs)
    {
        var durationMs = Math.Max(1, feedback.TotalDurationMs);
        var preset = MotionPresets.Resolve(feedback.MotionPresetId);
        var frame = preset.Sample(MotionTimeline.Normalize(elapsedMs, (int)durationMs));

        // Task M2-4J F-8: the sample solves with the same solver the real
        // overlay uses, and the direction it picks is the direction that is
        // drawn. The size and the gap are what the canvas can show, prepared in
        // ApplyDraft (M2-4J F-7 for the size, M2-4K for the gap).
        var anchored = feedback with
        {
            SpriteTargetHeightPx = Math.Max(1, SampleSpritePx),
            SpriteGapPx = LastSampleGapPx,
        };
        var anchor = LastSelection;
        var bounds = ToPhysical(FrameBounds);

        var plan = FeedbackFrameComposer.PlanSprite(anchor, anchored, bounds);
        LastSpriteBox = plan.Placed ? ToRect(plan.Box) : Rect.Empty;

        if (!feedback.SpriteEnabled)
        {
            return null;
        }

        var scale = SpriteEmergence.Scale(
            MotionTimeline.Normalize(elapsedMs, (int)durationMs),
            frame.Scale);

        return FeedbackFrameComposer.ComposeSprite(
            new FeedbackFrameComposer.SpriteInput(
                anchored,
                anchor,
                bounds,
                plan.Box,
                elapsedMs,
                scale,
                frame),
            SpriteCatalog.Find(feedback.SpriteId, DataRoot ?? string.Empty));
    }

    private static HaloAnchorMode HaloScope(FeedbackSettings feedback) =>
        string.Equals(feedback.HaloAnchor, "window", StringComparison.OrdinalIgnoreCase)
            ? HaloAnchorMode.Window
            : HaloAnchorMode.Selection;

    private static PhysicalRect CardRect() =>
        new((int)CardLeft, (int)CardTop, (int)CardWidthDip, (int)CardHeightDip);

    private const string PreviewSource = "preview-sample";

    private static PhysicalRect ToPhysical(PixelRect rect) =>
        new(rect.Left, rect.Top, rect.Width, rect.Height);

    private static Rect ToRect(PixelRect rect) => new(rect.Left, rect.Top, rect.Width, rect.Height);

    private static Rect ToRect(PhysicalRect rect) => new(rect.Left, rect.Top, rect.Width, rect.Height);

    private static List<Rect> ToRects(List<HaloBandRect> bands)
    {
        var rects = new List<Rect>(bands.Count);
        foreach (var band in bands)
        {
            rects.Add(ToRect(band.Rect));
        }

        return rects;
    }

    /// <summary>
    /// The fake window or text line underneath the sample. Cosmetic only: it is
    /// never part of the frame the renderer produces.
    /// </summary>
    private void DrawScene(FeedbackSettings feedback)
    {
        Scene.Children.Clear();

        var direction = SpriteDirectionText.Parse(feedback.SpriteDirection);
        LastTextBar = TextBarFor(direction);
        LastSelection = SelectionFor(direction);

        if (Mode == FeedbackPreviewMode.Sprite)
        {
            DrawFakeTextLine(Scene, LastTextBar, LastSelection, Highlighted: feedback.SpriteEnabled);
            DrawScaledDownNote();
            return;
        }

        DrawFakeWindow(Scene);

        if (HaloScope(feedback) == HaloAnchorMode.Selection)
        {
            Add(Scene, HaloSelection.Left, HaloSelection.Top, HaloSelection.Width, HaloSelection.Height,
                "#4D2F6FEB");
        }
    }

    /// <summary>
    /// The sprite height the sample draws for a requested one: the settings'
    /// own height while the canvas can hold it (task M2-4J F-7's 1:1 sample),
    /// otherwise the largest height that still leaves
    /// <see cref="MinSampleGapRoomPx"/> for the gap (task M2-4K-R1, after the
    /// ceiling went from 160 px to 480).
    /// </summary>
    /// <param name="feedback">The draft, for its direction.</param>
    /// <param name="anchor">The sample's selection, in sample pixels.</param>
    /// <param name="bounds">The sample's own screen, in sample pixels.</param>
    /// <param name="requestedPx">The height the settings ask for, in pixels.</param>
    public static int SampleSizeFor(
        FeedbackSettings feedback,
        PhysicalRect anchor,
        PhysicalRect bounds,
        int requestedPx)
    {
        ArgumentNullException.ThrowIfNull(feedback);

        // The canvas' room on the chosen side, whatever sprite stands in it:
        // the solver answers with the gap it can still afford, and room + size
        // is that room for every size.
        var room = FreeRoomPx(feedback, anchor, bounds, 1) + 1;
        var maxFit = Math.Max(SettingsDefaults.MinSpriteTargetHeightPx, Math.Min(MaxSampleSpritePx, room - MinSampleGapRoomPx));

        // Map the full settings slider range [Min, Max] proportionally onto
        // [Min, maxFit] when the real maximum exceeds what the 360x200 sample
        // can hold. Otherwise every slider stop above ~22 % draws the exact
        // same clamped size and the slider looks broken.
        const double minReq = SettingsDefaults.MinSpriteTargetHeightPx;
        const double maxReq = SettingsDefaults.MaxSpriteTargetHeightPx;
        var clamped = Math.Clamp(requestedPx, minReq, maxReq);
        var t = (clamped - minReq) / (maxReq - minReq);
        var scaled = (int)Math.Round(minReq + (t * (maxFit - minReq)), MidpointRounding.AwayFromZero);
        return Math.Max(1, Math.Min(maxFit, scaled));
    }

    /// <summary>
    /// The room the sample has on the chosen side for a sprite of a given size,
    /// in sample pixels: the solver's own answer at the widest gap it allows.
    /// </summary>
    public static int FreeRoomPx(
        FeedbackSettings feedback,
        PhysicalRect anchor,
        PhysicalRect bounds,
        int spriteSizePx)
    {
        ArgumentNullException.ThrowIfNull(feedback);

        return SpriteAnchorSolver.Solve(
            SpriteDirectionText.Parse(feedback.SpriteDirection),
            Math.Max(1, spriteSizePx),
            Math.Max(1, spriteSizePx),
            SpriteAnchorSolver.MaxGapPx,
            new SpriteAnchorRect(anchor.Left, anchor.Top, anchor.Width, anchor.Height),
            new ScreenRect(bounds.Left, bounds.Top, bounds.Width, bounds.Height),
            visualInset: false).EffectiveGapPx;
    }

    /// <summary>
    /// The settings' gap as the sample can show it: the gap axis scaled down by
    /// the room this canvas actually leaves (task M2-4K).
    /// </summary>
    /// <remarks>
    /// <para>
    /// A gap of up to 200 px plus a sprite cannot fit under a 16 px text row on
    /// a 200 px tall canvas. Solved at the settings' own pixels the gap meets
    /// the canvas edge around 46 % of the slider and the sprite stops moving
    /// from there up - the prototype has exactly that defect and it is the one
    /// the Owner rejected ("与文字间距的调节会受限，调不动").
    /// </para>
    /// <para>
    /// So the sample compresses the gap axis by <c>room / 200</c>: every step of
    /// the slider still moves the sprite, by an amount proportional to the step,
    /// and 0 % still means touching. What the sample keeps exact is what it can:
    /// the sprite's own size, the text row, the direction and the halo. The real
    /// overlay is untouched and still places the sprite at the settings' true
    /// pixels; the compression is a property of a 360x200 sample, not a rule of
    /// the product.
    /// </para>
    /// </remarks>
    /// <param name="feedback">The draft, already cut to the sample's sprite size.</param>
    /// <param name="anchor">The sample's selection, in sample pixels.</param>
    /// <param name="bounds">The sample's own screen, in sample pixels.</param>
    /// <param name="spriteSizePx">The sprite size the sample will draw, in pixels.</param>
    public static int SampleGapPx(
        FeedbackSettings feedback,
        PhysicalRect anchor,
        PhysicalRect bounds,
        int spriteSizePx)
    {
        ArgumentNullException.ThrowIfNull(feedback);

        // The room on the chosen side, read from the solver itself so the
        // sample and the overlay cannot disagree about what "the room" is.
        var room = FreeRoomPx(feedback, anchor, bounds, spriteSizePx);

        var gap = Math.Clamp(feedback.SpriteGapPx, 0, SpriteAnchorSolver.MaxGapPx);
        var scaled = (int)Math.Round(
            gap * (room / (double)SpriteAnchorSolver.MaxGapPx),
            MidpointRounding.AwayFromZero);

        // Rounding may land one pixel past the room; the solver would shorten
        // it anyway, but the sample should not ask for what it cannot show.
        return Math.Clamp(scaled, 0, Math.Max(0, room));
    }

    /// <summary>The "已缩小显示" note, bottom-left, without any pixel figure.</summary>
    private void DrawScaledDownNote()
    {
        if (!LastSpriteWasScaled)
        {
            return;
        }

        var note = new TextBlock
        {
            Text = ScaledDownNote,
            FontSize = 10,
            Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#FF8A8A92")),
            IsHitTestVisible = false,
        };

        Canvas.SetLeft(note, 8);
        Canvas.SetTop(note, PreviewHeightDip - 18);
        Scene.Children.Add(note);
    }

    private static void DrawFakeWindow(Canvas canvas)
    {
        Add(canvas, CardLeft, CardTop, CardWidthDip, CardHeightDip, "#FFFFFFFF", "#FFDDE3EA");
        Add(canvas, CardLeft, CardTop, CardWidthDip, 16, "#FFF1F4F8");
        Add(canvas, CardLeft + 12, CardTop + 26, 150, 8, "#FFE3E8EF");
        Add(canvas, CardLeft + 12, CardTop + 44, CardWidthDip - 60, 8, "#FFE3E8EF");
    }

    private static void DrawFakeTextLine(Canvas canvas, Rect bar, PhysicalRect selection, bool Highlighted)
    {
        Add(canvas, bar.Left, bar.Top, bar.Width, bar.Height, "#FFF1F4F8", "#FFDDE3EA");

        if (Highlighted)
        {
            Add(canvas, selection.Left, selection.Top, selection.Width, selection.Height, "#4D2F6FEB");
        }
    }

    private static void Add(
        Canvas canvas,
        double left,
        double top,
        double width,
        double height,
        string fill,
        string? stroke = null)
    {
        var shape = new Rectangle
        {
            Width = Math.Max(0, width),
            Height = Math.Max(0, height),
            Fill = new SolidColorBrush((Color)ColorConverter.ConvertFromString(fill)),
            SnapsToDevicePixels = true,
        };

        if (stroke is not null)
        {
            shape.Stroke = new SolidColorBrush((Color)ColorConverter.ConvertFromString(stroke));
            shape.StrokeThickness = 1;
        }

        Canvas.SetLeft(shape, left);
        Canvas.SetTop(shape, top);
        canvas.Children.Add(shape);
    }
}