using System.Diagnostics;
using System.Windows.Threading;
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
/// The real overlay: a halo window and a sprite window, both redrawn every
/// frame from the motion engine's sample.
/// </summary>
/// <remarks>
/// <para>
/// Two windows, not one. The halo grows outward from the anchor and the sprite
/// sits entirely outside it, so a single window would have to be big enough for
/// both - which is how the old build ended up covering the whole copied window
/// and dimming the text. Each window now carries only its own pixels: the halo
/// window is the anchor plus the halo's reach, and the sprite window is the
/// anchor plus the sprite's box. Both are topmost, so neither can fall behind an
/// always-on-top window the user is copying from.
/// </para>
/// <para>
/// The sprite window still overlaps the anchor while the sprite emerges, so
/// every sprite frame has the anchor erased out of it. That erase, not the
/// placement arithmetic, is what guarantees the sprite never covers the text.
/// </para>
/// <para>
/// Reuse and cross-fade decisions belong to <see cref="FeedbackCoordinator"/>;
/// this type only draws whatever it is told to draw, when it is told to.
/// </para>
/// </remarks>
internal sealed class FeedbackOverlaySurface : IFeedbackSurface
{
    /// <summary>Roughly one frame at 60 Hz; the tick is what drives the animation.</summary>
    private const int FrameIntervalMs = 16;

    /// <summary>Side of the blank frame the warm-up pushes through the windows.</summary>
    private const int WarmUpSizePx = 8;

    /// <summary>One animation, with everything needed to re-render it at any instant.</summary>
    private sealed record Animation(
        FeedbackPlan Plan,
        SpriteDefinition? Sprite,
        IMotionPreset Preset,
        long OriginMs,
        long DurationMs,
        FeedbackPlacement Placement,
        PhysicalRect HaloBounds,
        PhysicalRect Anchor,
        FeedbackFrameComposer.SpriteBoxPlan SpritePlan,
        FeedbackSettings Settings)
    {
        public PhysicalRect Bounds => HaloBounds;
    }

    private readonly SkiaSpriteRenderer _renderer = new();
    private readonly Func<OverlayFrameRequest, RenderResult> _renderFrame;
    private readonly DispatcherTimer _timer;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly Func<FeedbackSettings> _settings;
    private readonly Func<FeedbackSettings, FeedbackPlacement> _place;
    private readonly Func<string, SpriteDefinition?> _resolveSprite;
    private readonly Action<string>? _log;

    private LayeredOverlayWindow? _haloWindow;
    private LayeredOverlayWindow? _spriteWindow;
    private Animation? _current;
    private Animation? _outgoing;
    private long _fadeFromMs;
    private long _fadeToMs;
    private int _generation;
    private bool _disposed;

    public FeedbackOverlaySurface(
        Func<FeedbackSettings> settings,
        Func<FeedbackSettings, FeedbackPlacement> place,
        Func<string, SpriteDefinition?> resolveSprite,
        Action<string>? log = null,
        Func<OverlayFrameRequest, RenderResult>? renderFrame = null)
    {
        _settings = settings;
        _place = place;
        _resolveSprite = resolveSprite;
        _log = log;
        _renderFrame = renderFrame ?? _renderer.ComposeOverlayFrame;

        _timer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(FrameIntervalMs),
        };
        _timer.Tick += OnTick;
    }

    /// <summary>Monotonic id of the animation currently drawn.</summary>
    public int Generation => _generation;

    /// <summary>How many frames were pushed to the window; used by the evidence run.</summary>
    public int FramesRendered { get; private set; }

    /// <summary>S1 evidence: how many times each overlay window was told to hide.</summary>
    internal int HaloHideCalls { get; private set; }

    /// <summary>S1 evidence: how many times each overlay window was told to hide.</summary>
    internal int SpriteHideCalls { get; private set; }

    public bool IsVisible => !_disposed
        && ((_haloWindow is { IsVisible: true }) || (_spriteWindow is { IsVisible: true }));

    private LayeredOverlayWindow HaloWindow => _haloWindow ??= new LayeredOverlayWindow();

    private LayeredOverlayWindow SpriteWindow => _spriteWindow ??= new LayeredOverlayWindow();

    public void Show(int generation, FeedbackPlan plan, long totalDurationMs) =>
        Begin(generation, plan, totalDurationMs, fadeMs: 0);

    public void CrossFade(int generation, FeedbackPlan plan, long totalDurationMs, long fadeMs) =>
        Begin(generation, plan, totalDurationMs, fadeMs);

    public void Hide()
    {
        _timer.Stop();
        _current = null;
        _outgoing = null;
        HaloHideCalls++;
        SpriteHideCalls++;
        _haloWindow?.Hide();
        _spriteWindow?.Hide();
    }

    public void WarmUp()
    {
        if (_disposed)
        {
            return;
        }

        var settings = _settings();

        // Two costs are paid only once in a process's life, and both of them
        // were being paid inside the first animation's own lifetime - which is
        // shorter than they are, so the first copy after a cold start showed
        // nothing at all:
        //
        //   * creating a layered window and showing it for the first time
        //     (measured 364-376 ms for the history popup, which is the same kind
        //     of window; every later show is 15-36 ms);
        //   * the first frame through the renderer, which decodes the sprite and
        //     builds Skia's typefaces and layers.
        //
        // Both are done here against a blank 8x8 frame parked off screen, so the
        // work happens without anything ever becoming visible. The frame's
        // pixels are all zero, i.e. fully transparent, so even if the compositor
        // were to catch the window mid-way there is nothing to see.
        var scratch = new PhysicalRect(-32000, -32000, WarmUpSizePx, WarmUpSizePx);
        var blank = new byte[WarmUpSizePx * WarmUpSizePx * 4];

        HaloWindow.Show(scratch, blank, WarmUpSizePx, WarmUpSizePx);
        HaloWindow.Hide();

        // The halo frame exercises the same renderer, and the sprite is resolved
        // through the same catalog call the first real animation would make.
        _ = _renderer.ComposeOverlayFrame(new OverlayFrameRequest(
            WarmUpSizePx,
            WarmUpSizePx,
            new SKRectI(0, 0, WarmUpSizePx, WarmUpSizePx),
            new HaloOptions(
                true,
                settings.HaloColorArgb,
                settings.HaloThicknessPx,
                HaloProfile.CornerRadiusPx(wholeWindow: false),
                Opacity: 1.0,
                HaloStyleRegistry.Resolve(settings.HaloStyleId).Kind,
                settings.HaloSpreadPx,
                settings.HaloIntensityPercent),
            _resolveSprite(settings.SpriteId),
            new SpriteRenderOptions(
                settings.SpriteTargetHeightPx,
                settings.SpriteOpacity,
                PreserveAspectRatio: true),
            0,
            Opacity: 1.0,
            Scale: 1.0,
            OffsetYPx: 0.0));

        SpriteWindow.Show(scratch, blank, WarmUpSizePx, WarmUpSizePx);
        SpriteWindow.Hide();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _timer.Stop();
        _timer.Tick -= OnTick;
        // S1: hide both topmost windows before disposing their handles, so a
        // feedback frame cannot linger over the taskbar during teardown.
        _haloWindow?.Hide();
        _spriteWindow?.Hide();
        _haloWindow?.Dispose();
        _spriteWindow?.Dispose();
    }

    private void Begin(int generation, FeedbackPlan plan, long totalDurationMs, long fadeMs)
    {
        var settings = _settings();
        var placement = _place(settings);

        if (!placement.Placed)
        {
            _log?.Invoke("feedback: no placement (" + placement.Source + "/" + placement.Reason + ")");
            Hide();
            return;
        }

        var anchor = placement.ContentAnchor;
        var spritePlan = PlanSprite(anchor, settings);

        _log?.Invoke(
            "feedback: placement mode=" + (placement.Mode == HaloAnchorMode.Window ? "window" : "selection")
            + " source=" + placement.Source
            + " halo=" + (placement.ShowHalo ? "on" : "off")
            + (placement.Reason is null ? string.Empty : " reason=" + placement.Reason)
            + " anchor=" + anchor
            + " sprite=" + (spritePlan.Placed ? spritePlan.Box.ToString() : "off")
            + " direction=" + spritePlan.Direction);

        var now = _clock.ElapsedMilliseconds;
        var sprite = plan.ShowSprite ? _resolveSprite(settings.SpriteId) : null;

        _outgoing = fadeMs > 0 ? _current : null;
        _fadeFromMs = now;
        _fadeToMs = now + fadeMs;

        _generation = generation;
        _current = new Animation(
            plan,
            sprite,
            MotionPresets.Resolve(settings.MotionPresetId),
            now,
            totalDurationMs,
            placement,
            placement.Bounds,
            anchor,
            spritePlan,
            settings);

        if (_outgoing is not null && _outgoing.Bounds != _current.Bounds)
        {
            // Different rectangles cannot be blended pixel for pixel; the new
            // animation simply starts on the new rectangle.
            _outgoing = null;
        }

        _timer.Start();
        OnTick(this, EventArgs.Empty);
    }

    /// <summary>
    /// Where the sprite goes: fully outside the anchor, in the preferred
    /// direction if it fits, otherwise the first direction that does.
    /// </summary>
    private static FeedbackFrameComposer.SpriteBoxPlan PlanSprite(PhysicalRect anchor, FeedbackSettings settings)
    {
        // Same solver, same gap and same overshoot as the sample in the settings
        // window: only the rectangle it must stay inside is the real screen.
        return FeedbackFrameComposer.PlanSprite(anchor, settings, OverlayTargets.VirtualScreen());
    }

    private void OnTick(object? sender, EventArgs e)
    {
        // S1: any exception on a render/tick path must take BOTH topmost windows
        // down. Without this, a throwing renderer leaves a full-screen topmost
        // layered window pinned over the taskbar until the process exits.
        try
        {
            RenderTick();
        }
        catch (Exception error)
        {
            _log?.Invoke("feedback: render-failed " + error.GetType().Name + ": " + error.Message);
            Hide();
        }
    }

    /// <summary>One animation frame. Kept separate so <see cref="OnTick"/> can guard it.</summary>
    private void RenderTick()
    {
        var current = _current;
        if (current is null)
        {
            return;
        }

        var now = _clock.ElapsedMilliseconds;
        var elapsed = now - current.OriginMs;

        if (elapsed >= current.DurationMs)
        {
            Hide();
            return;
        }

        var haloFrame = RenderHalo(current, elapsed);
        var spriteFrame = RenderSprite(current, elapsed);

        if (_outgoing is { } outgoing && now < _fadeToMs)
        {
            var outgoingElapsed = now - outgoing.OriginMs;
            if (outgoingElapsed < outgoing.DurationMs)
            {
                var weight = _fadeToMs <= _fadeFromMs
                    ? 1.0
                    : Math.Clamp((now - _fadeFromMs) / (double)(_fadeToMs - _fadeFromMs), 0.0, 1.0);

                haloFrame = Blend(haloFrame, RenderHalo(outgoing, outgoingElapsed), weight);
                spriteFrame = Blend(spriteFrame, RenderSprite(outgoing, outgoingElapsed), weight);
            }
        }
        else if (_outgoing is not null && now >= _fadeToMs)
        {
            _outgoing = null;
        }

        if (haloFrame is { } halo)
        {
            HaloWindow.Show(current.HaloBounds, halo.BgraPremultiplied, halo.Width, halo.Height);
        }
        else
        {
            _haloWindow?.Hide();
        }

        if (spriteFrame is { } sprite)
        {
            SpriteWindow.Show(current.SpritePlan.Window, sprite.BgraPremultiplied, sprite.Width, sprite.Height);
        }
        else
        {
            _spriteWindow?.Hide();
        }

        FramesRendered++;
    }

    /// <summary>The halo window's frame, or null when this animation shows no halo.</summary>
    private RenderResult? RenderHalo(Animation animation, long elapsedMs)
    {
        var settings = animation.Settings;

        // "Halo follows the sprite" means the outline is done at 0.8T: the
        // sprite stays to the end, the ring around it finishes first.
        var showHalo = animation.Plan.ShowHalo
            && FeedbackFrameComposer.ShowsHalo(settings, animation.Placement, elapsedMs, animation.DurationMs);

        if (!showHalo)
        {
            return null;
        }

        var frame = animation.Preset.Sample(MotionTimeline.Normalize(elapsedMs, (int)animation.DurationMs));

        var request = FeedbackFrameComposer.ComposeHalo(new FeedbackFrameComposer.HaloInput(
            settings,
            animation.Placement,
            animation.Anchor,
            animation.HaloBounds,
            elapsedMs,
            animation.DurationMs,
            ShowHalo: true,
            frame));

        return request is null ? null : _renderFrame(request);
    }

    /// <summary>The sprite window's frame, or null when there is no sprite to show.</summary>
    private RenderResult? RenderSprite(Animation animation, long elapsedMs)
    {
        if (!animation.Plan.ShowSprite
            || animation.Sprite is not { } sprite
            || !animation.SpritePlan.Placed)
        {
            return null;
        }

        var settings = animation.Settings;
        var bounds = animation.SpritePlan.Window;
        var elapsedNormalized = MotionTimeline.Normalize(elapsedMs, (int)animation.DurationMs);
        var frame = animation.Preset.Sample(elapsedNormalized);

        // §2.3: the sprite starts inside the anchor at 18 % and grows out over
        // the first fifth of the timeline. The preset supplies the settled scale
        // (and the fade / offset); the travel is fixed so every preset emerges
        // from the same place.
        var scale = SpriteEmergence.Scale(elapsedNormalized, frame.Scale);

        var request = FeedbackFrameComposer.ComposeSprite(
            new FeedbackFrameComposer.SpriteInput(
                settings,
                animation.Anchor,
                bounds,
                animation.SpritePlan.Box,
                elapsedMs,
                scale,
                frame),
            sprite);

        return request is null ? null : _renderFrame(request);
    }

    /// <summary>
    /// Linear blend of two premultiplied frames. Premultiplied alpha is what
    /// makes a straight lerp correct here: both buffers already carry their
    /// colour multiplied by their own alpha.
    /// </summary>
    private static RenderResult? Blend(RenderResult? incoming, RenderResult? outgoing, double weight)
    {
        if (incoming is null || outgoing is null)
        {
            return incoming ?? outgoing;
        }

        var a = incoming.BgraPremultiplied;
        var b = outgoing.BgraPremultiplied;
        if (a.Length != b.Length)
        {
            return incoming;
        }

        var mixed = new byte[a.Length];
        for (var i = 0; i < a.Length; i++)
        {
            mixed[i] = (byte)Math.Clamp(
                Math.Round((a[i] * weight) + (b[i] * (1.0 - weight))),
                0.0,
                255.0);
        }

        return incoming with { BgraPremultiplied = mixed };
    }
}
