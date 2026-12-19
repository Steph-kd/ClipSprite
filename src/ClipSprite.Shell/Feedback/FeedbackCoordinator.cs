namespace ClipSprite.Shell.Feedback;

/// <summary>What one call to <see cref="FeedbackCoordinator.Present"/> did.</summary>
public enum FeedbackOutcome
{
    /// <summary>Nothing was shown; any live overlay was hidden.</summary>
    Silent = 0,

    /// <summary>The overlay window was created and the first animation started.</summary>
    Created = 1,

    /// <summary>An animation was already running; it cross-faded into the new one.</summary>
    CrossFaded = 2,

    /// <summary>The previous animation had gone stale; the same window started over.</summary>
    Restarted = 3,
}

/// <summary>
/// The timings that decide whether a new capture reuses the running overlay or
/// starts it over. Pure arithmetic, so both branches are testable without a
/// clock or a window.
/// </summary>
public static class FeedbackTiming
{
    /// <summary>
    /// A new trigger within this fraction of the total duration reuses the
    /// running window. Half the animation is the point where the sequence is
    /// past its reveal and into the hold, so restarting it from the top would
    /// read as a flicker rather than a new event.
    /// </summary>
    public const double ReuseWindowFraction = 0.5;

    /// <summary>How long the cross-fade into the reused window takes, as a fraction of the total.</summary>
    public const double CrossFadeFraction = 0.12;

    /// <summary>
    /// Floor for the cross-fade, so a 600 ms total does not produce a 72 ms
    /// blend that reads as a hard cut.
    /// </summary>
    public const long MinCrossFadeMs = 80;

    /// <summary>True when a trigger this far into the running animation reuses it.</summary>
    public static bool ShouldReuse(long elapsedSinceTriggerMs, long totalDurationMs) =>
        elapsedSinceTriggerMs < ReuseWindowFraction * totalDurationMs;

    /// <summary>Cross-fade length for a given total duration, never below the floor.</summary>
    public static long CrossFadeMs(long totalDurationMs)
    {
        var scaled = (long)Math.Round(
            CrossFadeFraction * totalDurationMs,
            MidpointRounding.AwayFromZero);

        return Math.Max(MinCrossFadeMs, scaled);
    }
}

/// <summary>
/// The thing a coordinator drives: one overlay window, whatever draws into it.
/// </summary>
/// <remarks>
/// Kept this narrow so the coordinator's rules - one window for the process's
/// lifetime, reuse inside the window, hide when silenced - can be tested
/// against a recording fake instead of a real HWND.
/// </remarks>
public interface IFeedbackSurface : IDisposable
{
    /// <summary>True while the surface is actually on screen.</summary>
    bool IsVisible { get; }

    /// <summary>Starts a new animation on the (already existing) window.</summary>
    /// <param name="generation">Monotonic id of this animation; a stale frame from an older generation must be dropped.</param>
    /// <param name="plan">Which parts to draw.</param>
    /// <param name="totalDurationMs">Total time on screen.</param>
    void Show(int generation, FeedbackPlan plan, long totalDurationMs);

    /// <summary>Blends from whatever is on screen into a new animation.</summary>
    /// <param name="generation">Monotonic id of this animation.</param>
    /// <param name="plan">Which parts to draw.</param>
    /// <param name="totalDurationMs">Total time on screen.</param>
    /// <param name="fadeMs">Blend length.</param>
    void CrossFade(int generation, FeedbackPlan plan, long totalDurationMs, long fadeMs);

    /// <summary>Takes the overlay off screen without destroying the window.</summary>
    void Hide();

    /// <summary>
    /// Pays whatever the surface only pays once, before the user's first copy.
    /// </summary>
    /// <remarks>
    /// A warm-up is not a show: nothing may be left on screen, no animation may
    /// start, and the counters a caller reads must not move. It exists because
    /// creating and first showing a layered window costs far more than every
    /// later show, and that cost would otherwise be spent inside the first
    /// animation's own lifetime. Must be safe to call more than once.
    /// </remarks>
    void WarmUp();
}

/// <summary>
/// Owns the feedback layer's single overlay window and decides, for each
/// capture event, whether to create it, reuse it or hide it.
/// </summary>
/// <remarks>
/// The one-window rule is structural rather than enforced by a check: there is
/// exactly one <see cref="IFeedbackSurface"/> instance and no code path that
/// makes a second one, so "two feedback windows at once" is not a state this
/// type can reach. What is left to decide is whether a trigger reuses the
/// running animation (<see cref="FeedbackTiming.ShouldReuse"/>) or starts it
/// over on the same window.
/// </remarks>
public sealed class FeedbackCoordinator : IDisposable
{
    private readonly IFeedbackSurface _surface;
    private bool _hasShown;
    private bool _disposed;
    private long _lastTriggerMs;
    private int _generation;

    /// <summary>Creates a coordinator over the one overlay surface.</summary>
    public FeedbackCoordinator(IFeedbackSurface surface)
    {
        ArgumentNullException.ThrowIfNull(surface);
        _surface = surface;
    }

    /// <summary>True while an animation is on screen.</summary>
    public bool IsVisible => !_disposed && _hasShown && _surface.IsVisible;

    /// <summary>
    /// Readies the surface so the first copy is not the one that pays for it.
    /// </summary>
    /// <remarks>
    /// Deliberately outside the show/hide bookkeeping: a warm-up is not an
    /// animation, so it must not set <see cref="_hasShown"/>, must not count as
    /// a window or a show, and must not make <see cref="IsVisible"/> true -
    /// otherwise the first real capture would cross-fade into a window that was
    /// never on screen.
    /// </remarks>
    public void WarmUp()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _surface.WarmUp();
    }

    /// <summary>How many overlay windows this coordinator has ever created.</summary>
    /// <remarks>Never exceeds 1; it exists so a test can say so out loud.</remarks>
    public int WindowCreatedCount { get; private set; }

    /// <summary>Animations started from nothing (the first one, and any restart).</summary>
    public int ShowCount { get; private set; }

    /// <summary>Triggers that blended into the running animation.</summary>
    public int CrossFadeCount { get; private set; }

    /// <summary>Times the overlay was taken off screen.</summary>
    public int HideCount { get; private set; }

    /// <summary>Monotonic id of the latest animation, or 0 before the first.</summary>
    public int Generation => _generation;

    /// <summary>
    /// Applies a plan at a given instant.
    /// </summary>
    /// <param name="plan">What the decision layer produced.</param>
    /// <param name="nowMs">Monotonic milliseconds; the caller owns the clock.</param>
    /// <param name="totalDurationMs">Total time on screen for this animation.</param>
    public FeedbackOutcome Present(FeedbackPlan plan, long nowMs, long totalDurationMs)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (!plan.ShowWindow)
        {
            Dismiss();
            return FeedbackOutcome.Silent;
        }

        _generation++;

        if (!_hasShown)
        {
            _hasShown = true;
            WindowCreatedCount = 1;
            ShowCount++;
            _lastTriggerMs = nowMs;
            _surface.Show(_generation, plan, totalDurationMs);
            return FeedbackOutcome.Created;
        }

        if (FeedbackTiming.ShouldReuse(nowMs - _lastTriggerMs, totalDurationMs))
        {
            CrossFadeCount++;
            _lastTriggerMs = nowMs;
            _surface.CrossFade(
                _generation,
                plan,
                totalDurationMs,
                FeedbackTiming.CrossFadeMs(totalDurationMs));
            return FeedbackOutcome.CrossFaded;
        }

        ShowCount++;
        _lastTriggerMs = nowMs;
        _surface.Show(_generation, plan, totalDurationMs);
        return FeedbackOutcome.Restarted;
    }

    /// <summary>
    /// Takes the overlay off screen. The window itself is kept, so the next
    /// event does not pay for a recreate.
    /// </summary>
    public void Dismiss()
    {
        if (_disposed || !_hasShown)
        {
            return;
        }

        _hasShown = false;
        HideCount++;
        _surface.Hide();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _hasShown = false;
        _surface.Dispose();
    }
}
