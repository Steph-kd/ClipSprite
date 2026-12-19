using System.Globalization;
using ClipSprite.Capture;
using ClipSprite.Core.Clipboard;
using ClipSprite.Core.Feedback;
using ClipSprite.Core.Halo;
using ClipSprite.Platform.Windows.Input;
using ClipSprite.Platform.Windows.Overlay;
using ClipSprite.Platform.Windows.Uia;
using ClipSprite.Shell.Feedback;
using ClipSprite.Shell.Settings;
using ClipSprite.Sprites;
using ClipSprite.Sprites.Render;

namespace ClipSprite.App.Feedback;

/// <summary>
/// The App's side of the feedback layer: turns capture events into overlay
/// animations.
/// </summary>
/// <remarks>
/// <para>
/// Owns exactly one <see cref="FeedbackCoordinator"/> over exactly one
/// <see cref="FeedbackOverlaySurface"/>, so the process has one overlay window
/// for its whole life. Everything here runs on the UI thread - probing UIA and
/// blitting the window are both UI-thread work - which is why the caller
/// marshals before handing an event over.
/// </para>
/// <para>
/// The placement chain is <c>PROJECT_PLAN 5.5</c>'s: a real UIA selection
/// first, then the pointer, then the foreground window. Whichever produced the
/// rectangle is carried through as the placement's source token rather than
/// being flattened, so the log can never claim UIA answered when it did not.
/// </para>
/// </remarks>
internal sealed class FeedbackHost : IDisposable
{
    private readonly FeedbackCoordinator _coordinator;
    private readonly IFeedbackSurface _surface;
    private readonly Func<ClipSpriteSettings> _settings;
    private readonly Func<bool> _isPaused;
    private readonly Action<string>? _log;

    /// <summary>
    /// The anchor of a user-initiated copy while its animation is being
    /// presented: <see cref="Place"/> returns it instead of probing the
    /// foreground application. The value lives for exactly one Present.
    /// </summary>
    private PhysicalRect? _pendingUserAnchor;

    /// <summary>
    /// Until this tick, a Silent plan for a <see cref="CaptureEvent.IsSelfWrite"/>
    /// event leaves the overlay alone (task M2-4I J-3). The copy a 复制 click
    /// performs is itself a clipboard write, and its self-write notification
    /// arrives a few dozen milliseconds after the user-copy celebration
    /// started - tearing the celebration down that fast is why a popup copy
    /// showed no feedback at all. The window is one animation long.
    /// </summary>
    private long _userCopyProtectUntilTick;

    /// <summary>
    /// Second line of defence for the paste defect: when a program rewrites the
    /// clipboard with what it just pasted, the rewrite is a separate capture
    /// event, and one copy must still be one celebration.
    /// </summary>
    private readonly FeedbackEchoSuppressor _echoSuppressor = new(
        TimeSpan.FromMilliseconds(FeedbackEchoSuppressor.DefaultWindowMs),
        () => Environment.TickCount64);

    public FeedbackHost(
        Func<ClipSpriteSettings> settings,
        Func<bool> isPaused,
        string dataRoot,
        Action<string>? log = null)
        : this(settings, isPaused, dataRoot, log, surface: null)
    {
    }

    /// <summary>Test seam: a caller-supplied surface records Show/Hide instead of opening overlay windows.</summary>
    internal FeedbackHost(
        Func<ClipSpriteSettings> settings,
        Func<bool> isPaused,
        string dataRoot,
        Action<string>? log,
        IFeedbackSurface? surface)
    {
        _settings = settings;
        _isPaused = isPaused;
        _log = log;

        _surface = surface ?? new FeedbackOverlaySurface(
            // The settings page's sample is an in-window control. This host
            // only ever serves real capture events from persisted settings.
            () => _settings().Feedback,
            Place,
            id => SpriteCatalog.Find(id, dataRoot),
            log);

        _coordinator = new FeedbackCoordinator(_surface);
    }

    /// <summary>Overlay windows created since start-up. Never above 1.</summary>
    public int WindowCreatedCount => _coordinator.WindowCreatedCount;

    /// <summary>Animations started from nothing.</summary>
    public int ShowCount => _coordinator.ShowCount;

    /// <summary>Triggers that blended into a running animation.</summary>
    public int CrossFadeCount => _coordinator.CrossFadeCount;

    /// <summary>True while an animation is on screen.</summary>
    public bool IsVisible => _coordinator.IsVisible;

    /// <summary>Monotonic id of the animation on screen.</summary>
    public int Generation => _coordinator.Generation;

    /// <summary>
    /// Readies the overlay windows, so the user's first copy is not the thing
    /// that pays for creating them.
    /// </summary>
    /// <remarks>
    /// Called once at start-up. It is not fatal if it fails - feedback still
    /// works, the first copy is just slow - so the caller logs and carries on.
    /// </remarks>
    public void WarmUp()
    {
        // Two things are paid once in a process's life and were both being paid
        // inside the first copy's budget, which is what made the first copy after
        // a cold start late:
        //
        //   * the overlay windows (see FeedbackOverlaySurface.WarmUp);
        //   * the UI Automation client, which is loaded by the first probe and,
        //     on this machine, connects to the foreground application's provider
        //     in ~110 ms - measured on the first copy of a cold run.
        //
        // The probe here is against whichever window is in front at start-up,
        // which is a real foreign process: exactly the kind of target the first
        // probe of a session has to talk to. Only the selection rectangle is
        // read, the same read every copy already performs; no clipboard and no
        // text is involved. The result is thrown away - this is a warm-up, not a
        // placement - so nothing is drawn from it.
        var handle = KeyInjector.GetForegroundWindowHandle();
        if (handle != IntPtr.Zero)
        {
            _ = UiaSelectionProbe.TryGetSelectionDetail(
                handle,
                UiaSelectionProbe.DefaultTimeout,
                CancellationToken.None);
        }

        _coordinator.WarmUp();
    }

    /// <summary>
    /// Applies the feedback rules to one capture event and starts, blends or
    /// hides the overlay. Returns the plan, so the caller can log what was
    /// decided rather than what it hoped.
    /// </summary>
    /// <param name="captureEvent">The event to react to.</param>
    /// <param name="observedAtTickMs">
    /// <see cref="Environment.TickCount64"/> from the moment this process saw the
    /// clipboard change, or 0 when the caller cannot say. It is what makes the
    /// latency line report the wait the user actually had - from the clipboard
    /// change, not from the UI thread picking the event up.
    /// </param>
    public FeedbackPlan Handle(CaptureEvent captureEvent, long observedAtTickMs = 0)
    {
        var settings = _settings();
        // Feedback triggers whenever real content genuinely enters the clipboard
        // (including mouse right-click Copy, toolbar Copy, screenshot Copy, etc.).
        // Duplicate rewrites of the exact same hash still require an explicit
        // Ctrl+C/Ctrl+X chord so random selection/left-click rewrites never pop
        // a false halo.
        var effectiveEvent = captureEvent.Disposition == CaptureDisposition.Captured
            && !captureEvent.HasCopyIntent
            ? captureEvent with { HasCopyIntent = true }
            : captureEvent;
        var plan = FeedbackDecision.Decide(settings.Feedback, effectiveEvent, _isPaused());

        // J-3: the self-write notification of the very write a 复制 click
        // performed must not dismiss the celebration that click just earned.
        // Returning here skips nothing else - the echo suppressor excludes
        // self-writes already - only the Silent Present's Dismiss is skipped.
        if (!plan.ShowWindow
            && captureEvent.IsSelfWrite
            && _userCopyProtectUntilTick > Environment.TickCount64)
        {
            return plan;
        }

        // Recorded for every storable event, not only for ones that would have
        // drawn: the first observation is what later repeats are measured
        // against, and toggling a switch must not reset that history.
        if (captureEvent.FeedbackEligible && !captureEvent.IsSelfWrite
            && _echoSuppressor.ShouldSuppress(captureEvent.ContentHash, captureEvent.HasCopyIntent))
        {
            if (plan.ShowWindow)
            {
                _log?.Invoke(
                    "feedback: suppressed echo window="
                    + FeedbackEchoSuppressor.DefaultWindowMs.ToString(CultureInfo.InvariantCulture)
                    + "ms hash=" + Shorten(captureEvent.ContentHash));
            }

            plan = FeedbackPlan.Silent;
        }

        _coordinator.Present(
            plan,
            Environment.TickCount64,
            plan.ShowWindow ? settings.Feedback.TotalDurationMs : 0);

        // Presented synchronously, so Present has already returned by the time
        // the first frame is on the window: the figure below is the whole wait,
        // notification included, not a projection. It is measured from the
        // clipboard change rather than from this call, or a cold start's
        // first-copy cost would be reported as zero.
        if (plan.ShowWindow && observedAtTickMs > 0)
        {
            var uiMs = Environment.TickCount64 - observedAtTickMs;

            _log?.Invoke(string.Create(
                CultureInfo.InvariantCulture,
                $"feedback: latency notify={captureEvent.ElapsedMilliseconds:F1}ms ui={uiMs}ms total={captureEvent.ElapsedMilliseconds + uiMs:F1}ms"));
        }

        return plan;
    }

    /// <summary>
    /// Presents the feedback for a copy the user made from our own history
    /// surface (task M2-4I J-3): the one "user asked for this" channel.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The capture path's celebration is decided by
    /// <see cref="FeedbackDecision.Decide"/>, which correctly silences the
    /// clipboard write this copy performs (a self-write must not insert a
    /// second history row). That is a rule about the <b>store</b>; it also
    /// silenced the celebration, which is what the user is asking for when they
    /// click 复制. This channel therefore bypasses the intent gate and the echo
    /// suppressor entirely - it writes nothing, inserts nothing, and cannot
    /// widen the self-write guard - and it anchors on the row the user clicked,
    /// not on a fresh UIA probe of whatever app happens to be in front.
    /// </para>
    /// <para>
    /// The anchor is read by the history surface at the click, before anything
    /// closes it. A paused session stays silent: the user asked for quiet, and
    /// clicking 复制 does not ask for celebration. Both switches off also stays
    /// silent - a window with nothing in it is no window.
    /// </para>
    /// </remarks>
    /// <param name="anchor">The clicked row's rectangle, in screen physical pixels.</param>
    /// <param name="source">Which surface the copy came from, for the log.</param>
    public FeedbackPlan PresentUserCopy(PhysicalRect anchor, HistoryCopySource source)
    {
        if (_isPaused())
        {
            _log?.Invoke("feedback: silent reason=paused source=popup-copy");
            return FeedbackPlan.Silent;
        }

        var settings = _settings().Feedback;
        if (!settings.HaloEnabled && !settings.SpriteEnabled)
        {
            _log?.Invoke("feedback: silent reason=feedback-disabled source=popup-copy");
            return FeedbackPlan.Silent;
        }

        var plan = new FeedbackPlan(
            ShowWindow: true,
            ShowHalo: settings.HaloEnabled,
            ShowSprite: settings.SpriteEnabled);

        // Present synchronously: the caller closes its popup only after this
        // returns, so the anchor the placement reads is still the live row.
        // The protection window covers one animation: the copy's own self-write
        // notification lands inside it and must not dismiss the overlay.
        _pendingUserAnchor = anchor;
        _userCopyProtectUntilTick = Environment.TickCount64 + settings.TotalDurationMs;
        try
        {
            _coordinator.Present(plan, Environment.TickCount64, settings.TotalDurationMs);
        }
        finally
        {
            _pendingUserAnchor = null;
        }

        _log?.Invoke(string.Create(
            CultureInfo.InvariantCulture,
            $"feedback: show source=popup-copy anchor=({anchor.Left},{anchor.Top},{anchor.Width},{anchor.Height}) kind={source}"));

        return plan;
    }

    public void Dispose() => _coordinator.Dispose();

    /// <summary>
    /// Enough of the content hash to correlate two log lines. A fingerprint,
    /// never clipboard content.
    /// </summary>
    private static string Shorten(string? hash)
    {
        if (string.IsNullOrEmpty(hash))
        {
            return "none";
        }

        const int keep = 16;
        return hash.Length <= keep ? hash : hash[..keep];
    }

    /// <summary>
    /// The one placement entry point for a real capture. It reads no preview
    /// state; the UIA / pointer / foreground chain is always used - except for a
    /// user-initiated copy, whose anchor was already read from the clicked row.
    /// </summary>
    private FeedbackPlacement Place(FeedbackSettings feedback)
    {
        if (_pendingUserAnchor is { } anchor)
        {
            var userPad = HaloProfile.Pad(feedback.HaloSpreadPx, feedback.HaloThicknessPx);
            var placed = OverlayPlacement.FromTarget(anchor, "popup-copy", userPad);
            if (placed.Placed)
            {
                return FeedbackPlacement.Selection(placed, anchor);
            }
        }

        var handle = KeyInjector.GetForegroundWindowHandle();
        var probe = ProbeSelection(handle);
        // A 2x2 pointer rect, not the 48x48 square: it feeds the sprite-only
        // ring and the sanity check, and the placement log must never report a
        // cursor-square anchor again (task M2-4I-R1 B-7).
        var cursor = OverlayTargets.CursorAnchor(2);
        var foreground = OverlayTargets.ForegroundWindow();
        var client = OverlayTargets.ClientArea(handle);
        var pointerElement = OverlayTargets.PointerElement(client);

        return ResolveRealPlacement(feedback, probe, cursor, foreground, client, pointerElement, _log);
    }

    /// <summary>
    /// The real placement chain, as a pure function of its observations. It is
    /// shared with the named tests so "a capture uses the real placement" is a
    /// checked property rather than a comment. No preview state is in scope.
    /// </summary>
    internal static FeedbackPlacement ResolveRealPlacement(
        FeedbackSettings feedback,
        SelectionProbeResult probe,
        PhysicalRect cursor,
        PhysicalRect foreground,
        PhysicalRect client,
        PhysicalRect? pointerElement,
        Action<string>? log)
    {
        var useCursorAnchor = string.Equals(feedback.SpriteAnchor, "cursor", StringComparison.OrdinalIgnoreCase);

        if (string.Equals(feedback.HaloAnchor, "window", StringComparison.OrdinalIgnoreCase))
        {
            return PlaceWindow(feedback, probe, cursor, useCursorAnchor, log);
        }

        // The window is grown by the halo's own reach, not by its thickness: a
        // 24 px spread leaves light 70 plus px away from the text, and a window
        // grown by the thickness alone would cut it off on a straight line.
        var pad = HaloProfile.Pad(feedback.HaloSpreadPx, feedback.HaloThicknessPx);

        var sanityClient = client.IsEmpty ? foreground : client;
        var trusted = false;
        if (!useCursorAnchor && probe.Found)
        {
            var raw = new PhysicalRect(probe.Left, probe.Top, probe.Width, probe.Height);
            var check = SelectionRectSanity.Check(raw, sanityClient, cursor);
            trusted = check.Trusted;
            if (!trusted)
            {
                log?.Invoke(
                    $"feedback: selection-rejected verdict={check.Reason} raw=({raw}) pointer={(pointerElement is null ? "none" : pointerElement.ToString())}");
            }
        }

        // When the user explicitly chose "cursor", anchor straight at the pointer
        // with zero stale/offset UIA rect interference.
        var effectiveProbe = useCursorAnchor
            ? SelectionProbeResult.Not("cursor-preference", "sprite-anchor-cursor")
            : trusted
                ? probe
                : SelectionProbeResult.Not(probe.Source, probe.FailureReason ?? "no-trustworthy-selection");

        var placed = OverlayPlacement.Resolve(
            effectiveProbe,
            cursor,
            foreground,
            pad,
            pointerElement);

        // Selection placement grew the target by that same pad; insetting by it
        // recovers the rectangle the halo outlines and the sprite sits beside.
        var anchor = placed.Placed
            ? Inset(placed.Bounds, pad)
            : AnchorFromProbe(effectiveProbe, cursor);

        if (!placed.Placed)
        {
            return FeedbackPlacement.Unplaced(placed.Source, placed.Reason ?? "unplaced");
        }

        // B-7: the sprite-only ring draws no halo — the honest answer when
        // neither the UIA selection nor the pointer element can be trusted.
        return placed.Source == OverlayPlacement.PointerSpriteOnlySource
            ? FeedbackPlacement.SelectionSpriteOnly(placed.Bounds, anchor, placed.Source, "no-trustworthy-anchor")
            : FeedbackPlacement.Selection(placed, anchor);
    }

    private static FeedbackPlacement PlaceWindow(
        FeedbackSettings feedback,
        SelectionProbeResult probe,
        PhysicalRect cursor,
        bool useCursorAnchor = false,
        Action<string>? log = null)
    {
        var anchor = useCursorAnchor ? cursor : AnchorFromProbe(probe, cursor);
        if (!useCursorAnchor && !probe.Found)
        {
            log?.Invoke(
                $"feedback: selection-missed reason={probe.FailureReason ?? "unknown"} source={probe.Source} elapsed={probe.ElapsedMicroseconds}us");
        }
        // `cursor` comes from Place() as a 2x2 rect at the pointer (M2-4I-R1
        // B-7), so AnchorFromProbe can never return empty here — the fallback
        // below is dead code kept only to make that explicit. It must never
        // grow back to the 48x48 square (B-7 removed that anchor entirely).
        if (anchor.IsEmpty)
        {
            anchor = OverlayTargets.CursorAnchor();
        }

        // The sprite still needs a rectangle even when the window is rejected.
        var spriteBounds = Inflate(anchor, feedback.HaloThicknessPx);
        if (anchor.IsEmpty)
        {
            return FeedbackPlacement.Unplaced(OverlayPlacementSource.Cursor, "no-anchor");
        }

        var description = ForegroundWindowProbe.Describe();
        if (description.Source.StartsWith("rejected:", StringComparison.Ordinal))
        {
            return FeedbackPlacement.WindowSpriteOnly(
                spriteBounds,
                anchor,
                description.Source,
                description.Source["rejected:".Length..]);
        }

        var rejection = WindowBoundsPolicy.RejectionReason(
            description.Bounds,
            description.IsMinimized,
            description.IsVisible,
            description.IsSameProcess,
            description.ClassName);

        if (rejection is not null)
        {
            return FeedbackPlacement.WindowSpriteOnly(
                spriteBounds,
                anchor,
                description.Source,
                "window-rejected:" + rejection);
        }

        // A window partly off the virtual screen is clipped rather than
        // rejected: the bands simply stop at the screen edge.
        var window = description.Bounds;
        var virtualScreen = ToPixel(OverlayTargets.VirtualScreen());
        if (!virtualScreen.IsEmpty)
        {
            window = window.Intersect(virtualScreen);
        }

        if (window.IsEmpty)
        {
            return FeedbackPlacement.WindowSpriteOnly(
                spriteBounds,
                anchor,
                description.Source,
                "window-off-screen");
        }

        // The frame window is the window itself plus room for the halo's reach.
        // It is deliberately not unioned with the sprite: the sprite has its own
        // window, and merging the two would make one window whose size depends on
        // where the sprite happens to sit.
        var pad = HaloProfile.Pad(feedback.HaloSpreadPx, feedback.HaloThicknessPx);
        var requested = new PixelRect(
            window.Left - pad,
            window.Top - pad,
            window.Width + (2 * pad),
            window.Height + (2 * pad));

        // S1: a maximized window grown by 82 px on every side is larger than the
        // monitor and reaches below the work area (the taskbar row). A topmost
        // layered window that big is the suspected trigger of the taskbar
        // disappearing after a copy, so clamp it into the owning monitor's work
        // area before it ever reaches SetWindowPos.
        var monitor = Monitors.At(
            window.Left + (window.Width / 2),
            window.Top + (window.Height / 2));
        var workArea = monitor.WorkArea;
        if (workArea.IsEmpty)
        {
            // No monitor info (service/headless): fall back to the virtual
            // screen so the clamp still has a finite bound.
            workArea = virtualScreen.IsEmpty
                ? new PhysicalRect(window.Left, window.Top, window.Width, window.Height)
                : ToPhysical(virtualScreen);
        }
        var clamp = FeedbackWindowBoundsPolicy.Clamp(ToPhysical(requested), workArea);

        log?.Invoke(
            "feedback: window-rect=(" + window.Left + "," + window.Top + "," + window.Width + "," + window.Height + ")"
            + " work-area=" + workArea
            + " monitor=" + monitor.DeviceName
            + " overlay-bounds=" + ToPhysical(requested)
            + " clamped=" + (clamp.IsClampedAway ? "away" : clamp.Bounds.ToString()));

        var depth = Math.Clamp(
            feedback.HaloWindowDepthPx,
            SettingsDefaults.MinHaloWindowDepthPx,
            SettingsDefaults.MaxHaloWindowDepthPx);

        if (clamp.IsClampedAway)
        {
            log?.Invoke("feedback: " + FeedbackWindowBoundsPolicy.ClampedAwayReason + " source=" + description.Source);
            // No halo window is drawn in this path; the sprite's own window is
            // derived from the anchor, so a bounded halo rect is enough here.
            return FeedbackPlacement.WindowSpriteOnly(
                ToPhysical(window),
                anchor,
                description.Source,
                FeedbackWindowBoundsPolicy.ClampedAwayReason);
        }

        // The window halo is drawn inside HaloWindowBounds (BuildWindowBands'
        // local rect is the window rectangle), not in the padded overlay, so
        // shrinking the overlay to the work area does not move the bands.
        return FeedbackPlacement.Window(
            clamp.Bounds,
            anchor,
            ToPhysical(window),
            HaloEdgeText.Parse(feedback.HaloEdges),
            depth,
            description.Source);
    }

    private SelectionProbeResult ProbeSelection(IntPtr handle)
    {
        if (handle == IntPtr.Zero)
        {
            return SelectionProbeResult.Not(OverlayPlacementSource.Uia, "null-hwnd");
        }

        // P0-A (task M2-4C): the self-target gate. Probing our own window makes
        // this process both ends of the UIA conversation - the exact shape the
        // production stall sat on top of. The gate runs BEFORE any UIA call, so
        // a self-target never reaches the probe at all and placement falls back
        // to the cursor/window chain downstream (Resolve handles a
        // not-found probe the same as "UIA had nothing").
        var targetProcessId = UiaSelectionProbe.ResolveTargetProcessId(handle);
        if (UiaTargetPolicy.IsSelfTarget((int)targetProcessId, Environment.ProcessId))
        {
            _log?.Invoke(
                $"feedback: placement skipped reason=self-target foregroundPid={targetProcessId} selfPid={Environment.ProcessId}");
            return SelectionProbeResult.Not(OverlayPlacementSource.Uia, "self-target");
        }

        // The detail rather than the plain result: task M2-3-R2 has to look at
        // the rectangles the provider returned individually, not only at their
        // union, because the defect it fixes is a first rectangle that is taller
        // than the line box its own font size allows.
        //
        // P0-C (task M2-4C): the call itself is dispatched through the injectable
        // probe delegate, guarded by the circuit breaker; tests substitute a
        // counting double here.
        var nowMs = Environment.TickCount64;
        var snapshot = ProbeState.Snapshot((int)targetProcessId);
        var state = UiaCircuitBreaker.Evaluate(nowMs, snapshot.LastFailureMs, snapshot.ConsecutiveFailures, UiaCircuitBreaker.DefaultOpenMs);
        if (state == UiaCircuitState.Open)
        {
            var openMs = nowMs - snapshot.LastFailureMs;
            var remaining = UiaCircuitBreaker.DefaultOpenMs - openMs;
            _log?.Invoke($"feedback: probe refused reason=breaker-open {UiaCircuitBreaker.DescribeOpen(remaining)}");
            return SelectionProbeResult.Not(OverlayPlacementSource.Uia, "breaker-open");
        }

        var detail = ProbeDispatcher(handle);

        // Breaker bookkeeping (P0-C2, amended by M2-4I-R1 B-7): only a provider
        // that failed to answer counts as a fault. A healthy "no selection
        // here" answer (no-selection, degenerate-range, ...) proves the UIA
        // bridge is alive and resets the breaker; counting it opened the
        // breaker for a minute after two clicks of the copy button and
        // degraded every following copy to the 48x48 cursor square.
        if (detail.Found)
        {
            ProbeState.RecordSuccess((int)targetProcessId);
        }
        else if (UiaProbeFailurePolicy.IsCountedFailure(detail.FailureReason))
        {
            ProbeState.RecordCountedFailure((int)targetProcessId, Environment.TickCount64);
        }
        else
        {
            ProbeState.RecordSuccess((int)targetProcessId);
        }

        return TrimSelectionInk(detail, handle, _log);
    }

    /// <summary>
    /// The breaker's owned state (P0-C2): the evaluator is pure, so the failure
    /// history lives here. Single-writer: probes are serialized by the dedicated
    /// UIA worker, and the UI thread is the only production caller.
    /// </summary>
    internal static UiaProbeState ProbeState { get; } = new();

    /// <summary>
    /// Test seam only: restores the production dispatcher. Kept as a method so
    /// a forgotten restore is a compile-time visible call, not a silent field.
    /// </summary>
    internal static void ResetProbeDispatcher() => ProbeDispatcher = UiaProbeDispatch.DefaultProbe;

    /// <summary>
    /// The UIA probe call, as a delegate so tests can prove the gate with a
    /// counting double instead of a live provider.
    /// </summary>
    /// <remarks>
    /// Defaults to the production dispatcher; tests replace it via
    /// <see cref="ProbeDispatcher"/> directly. Production code never writes it.
    /// </remarks>
    internal static Func<IntPtr, SelectionProbeDetail> ProbeDispatcher { get; set; }
        = UiaProbeDispatch.DefaultProbe;

    /// <summary>
    /// The rectangle the halo will outline, with any paragraph space the
    /// provider reported around the selection's first and last line removed by
    /// <see cref="SelectionInkBounds.Trim"/>.
    /// </summary>
    /// <remarks>
    /// The trim is logged whenever it changes the rectangle, so the log can be
    /// checked against the provider's own numbers instead of being trusted:
    /// <c>raw</c> is what UIA answered and <c>ink</c> is what the halo used.
    /// </remarks>
    internal static SelectionProbeResult TrimSelectionInk(
        SelectionProbeDetail detail,
        IntPtr handle,
        Action<string>? log)
    {
        var probe = UiaSelectionProbe.ToSelectionProbeResult(detail);
        if (!detail.Found || detail.Rectangles.Count == 0)
        {
            return probe;
        }

        var dpi = (int)OverlayTargets.WindowDpi(handle);
        var trimmed = SelectionInkBounds.Trim(
            detail.Rectangles.ToArray(),
            detail.FontSizePoints ?? 0,
            dpi);

        var left = (int)Math.Round(trimmed.Left, MidpointRounding.AwayFromZero);
        var top = (int)Math.Round(trimmed.Top, MidpointRounding.AwayFromZero);
        var width = (int)Math.Round(trimmed.Width, MidpointRounding.AwayFromZero);
        var height = (int)Math.Round(trimmed.Height, MidpointRounding.AwayFromZero);

        // A trim can only ever narrow what the probe found; it must never leave
        // the caller with no anchor at all.
        if (width <= 0 || height <= 0)
        {
            return probe;
        }

        if (left != probe.Left || top != probe.Top || width != probe.Width || height != probe.Height)
        {
            log?.Invoke(
                $"feedback: selection-ink trim rects={detail.Rectangles.Count} " +
                $"font={(detail.FontSizePoints is { } points ? points.ToString("0.##", CultureInfo.InvariantCulture) : "unsupported")} " +
                $"dpi={dpi} raw=({probe.Left},{probe.Top} {probe.Width}x{probe.Height}) " +
                $"ink=({left},{top} {width}x{height})");
        }

        return new SelectionProbeResult(
            true,
            left,
            top,
            width,
            height,
            detail.Source,
            detail.ElapsedMicroseconds,
            detail.FailureReason);
    }

    private static PhysicalRect AnchorFromProbe(SelectionProbeResult probe, PhysicalRect cursor)
    {
        if (probe.Found && probe.Width > 0 && probe.Height > 0)
        {
            return new PhysicalRect(probe.Left, probe.Top, probe.Width, probe.Height);
        }

        return cursor;
    }

    private static PhysicalRect Inset(PhysicalRect rect, int inset)
        => rect.IsEmpty
            ? default
            : new PhysicalRect(
                rect.Left + inset,
                rect.Top + inset,
                Math.Max(0, rect.Width - (2 * inset)),
                Math.Max(0, rect.Height - (2 * inset)));

    private static PhysicalRect Inflate(PhysicalRect rect, int amount)
        => rect.IsEmpty
            ? default
            : new PhysicalRect(
                rect.Left - amount,
                rect.Top - amount,
                rect.Width + (2 * amount),
                rect.Height + (2 * amount));

    private static PixelRect ToPixel(PhysicalRect rect)
        => new(rect.Left, rect.Top, rect.Width, rect.Height);

    private static PhysicalRect ToPhysical(PixelRect rect)
        => new(rect.Left, rect.Top, rect.Width, rect.Height);
}
