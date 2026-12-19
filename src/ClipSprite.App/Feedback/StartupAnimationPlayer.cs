using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using ClipSprite.Platform.Windows.Overlay;
using ClipSprite.Sprites.Motion;
using ClipSprite.Sprites.Render;

namespace ClipSprite.App.Feedback;

/// <summary>
/// Plays the start-up animation over the primary monitor's centre
/// (task M2-4F S8, wired into start-up by R2 B-01; accent + tray landing from
/// amendment 1).
/// </summary>
/// <remarks>
/// <para>
/// It reuses the feedback's pixel-alpha window (<see cref="LayeredOverlayWindow"/>),
/// so the animation is click-through, out of Alt+Tab and never activates: the
/// user's foreground window keeps focus for the whole 1.2 s.
/// </para>
/// <para>
/// Frames are driven by a 16 ms <see cref="DispatcherTimer"/> at
/// <see cref="DispatcherPriority.Render"/>, but time comes from a
/// <see cref="Stopwatch"/>: a late tick draws the frame that is due now rather
/// than stretching the animation, so the duration stays 1200 ms on a busy UI
/// thread. Every failure is swallowed and logged - a decoration must never stop
/// ClipSprite from starting.
/// </para>
/// </remarks>
internal sealed class StartupAnimationPlayer : IDisposable
{
    /// <summary>Timer cadence: one frame per 16 ms (≈60 fps).</summary>
    internal const int FrameIntervalMs = 16;

    /// <summary>Smallest square the animation uses, in physical pixels.</summary>
    internal const int MinimumSidePx = 240;

    /// <summary>Largest square the animation uses, in physical pixels.</summary>
    internal const int MaximumSidePx = 420;

    /// <summary>Fraction of the work area's short side the square occupies.</summary>
    internal const double SideFraction = 0.22;

    /// <summary>Never true: the overlay is WS_EX_NOACTIVATE for its whole life.</summary>
    internal const bool ActivatesForeground = false;

    /// <summary>Environment variable that suppresses the animation.</summary>
    internal const string DisableEnvironmentVariable = "CLIPSPRITE_NO_STARTUP_ANIMATION";

    /// <summary>Normalised time at which the logo has landed and the tray may flash.</summary>
    internal const double LogoLandedAt = StartupFrameComposer.LogoFull;

    /// <summary>Inset from the work-area corner used when the tray rect is unknown.</summary>
    internal const int CornerInset = 48;

    private readonly Action<string>? _log;
    private LayeredOverlayWindow? _window;
    private DispatcherTimer? _timer;
    private Stopwatch? _clock;
    private StartupAnimationPlan? _plan;
    private PhysicalRect _bounds;
    private uint _accent;
    private double _exitX;
    private double _exitY;
    private byte[] _logoPng = [];
    private Action? _onLogoLanded;
    private Func<PhysicalRect?>? _trayTargetProvider;
    private bool _exitResolved;
    private bool _logoLandedFired;
    private bool _disposed;

    public StartupAnimationPlayer(Action<string>? log = null) => _log = log;

    /// <summary>True while frames are being drawn.</summary>
    public bool IsPlaying { get; private set; }

    /// <summary>
    /// Renders the plan over <paramref name="bounds"/> (a square, physical
    /// pixels) in <paramref name="accentArgb"/>, shrinking towards
    /// <paramref name="trayTarget"/>. <paramref name="onLogoLanded"/> fires
    /// once, when the logo reaches full size (t = 0.50). Returns false when it
    /// could not start; the caller carries on.
    /// </summary>
    public bool Play(
        StartupAnimationPlan plan,
        PhysicalRect bounds,
        uint accentArgb,
        PhysicalRect? trayTarget = null,
        Action? onLogoLanded = null,
        Func<PhysicalRect?>? trayTargetProvider = null)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (_disposed || IsPlaying)
        {
            return false;
        }

        if (bounds.Width <= 0 || bounds.Height <= 0)
        {
            _log?.Invoke("startup-animation: invalid-bounds");
            return false;
        }

        try
        {
            _plan = plan;
            _bounds = bounds;
            _accent = accentArgb == 0 ? plan.AccentArgb : accentArgb;
            _onLogoLanded = onLogoLanded;
            _logoLandedFired = false;
            _logoPng = LoadLogoPng();

            // The tray icon only exists after _tray.Show(), which runs while the
            // animation is already playing, so the landing target is resolved
            // lazily just before the logo starts travelling.
            _trayTargetProvider = trayTarget is null ? trayTargetProvider : null;
            _exitResolved = trayTarget.HasValue;

            var (offsetX, offsetY) = ExitOffset(bounds, trayTarget, WorkArea());
            _exitX = offsetX;
            _exitY = offsetY;

            _window = new LayeredOverlayWindow("ClipSprite startup animation");
            _clock = Stopwatch.StartNew();
            IsPlaying = true;

            // Frame 0 is the empty one (t = 0 has no ink), so the window is
            // created and shown once before the timer starts: the first visible
            // frame then costs a buffer upload, not window creation.
            RenderFrame(0.0);

            _timer = new DispatcherTimer(DispatcherPriority.Render)
            {
                Interval = TimeSpan.FromMilliseconds(FrameIntervalMs),
            };
            _timer.Tick += OnTick;
            _timer.Start();
            return true;
        }
        catch (Exception error)
        {
            _log?.Invoke("startup-animation: play-failed " + error.GetType().Name + ": " + error.Message);
            Stop(writeLog: false);
            return false;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Stop(writeLog: false);
    }

    private void OnTick(object? sender, EventArgs e)
    {
        var plan = _plan;
        var clock = _clock;
        if (plan is null || clock is null)
        {
            Stop(writeLog: false);
            return;
        }

        try
        {
            var t = clock.Elapsed.TotalMilliseconds / plan.DurationMs;
            if (t >= 1.0)
            {
                RenderFrame(1.0);
                var elapsed = (long)Math.Round(clock.Elapsed.TotalMilliseconds, MidpointRounding.AwayFromZero);
                Stop(writeLog: false);
                _log?.Invoke(string.Create(
                    CultureInfo.InvariantCulture,
                    $"startup-animation: played durationMs={elapsed} accent=#{_accent & 0xFFFFFF:X6}"));
                return;
            }

            if (!_exitResolved && t >= StartupFrameComposer.RingEnd)
            {
                ResolveExitTarget();
            }

            RenderFrame(t);
            if (!_logoLandedFired && t >= LogoLandedAt)
            {
                _logoLandedFired = true;
                try
                {
                    _onLogoLanded?.Invoke();
                }
                catch (Exception error)
                {
                    _log?.Invoke("startup-animation: logo-landed-callback-failed " + error.GetType().Name);
                }
            }
        }
        catch (Exception error)
        {
            _log?.Invoke("startup-animation: frame-failed " + error.GetType().Name);
            Stop(writeLog: false);
        }
    }

    private void Stop(bool writeLog)
    {
        IsPlaying = false;
        try
        {
            _timer?.Stop();
            if (_timer is not null)
            {
                _timer.Tick -= OnTick;
            }
        }
        catch (Exception)
        {
            // Teardown; nothing to recover.
        }

        _timer = null;
        _clock = null;

        try
        {
            _window?.Hide();
            _window?.Dispose();
        }
        catch (Exception)
        {
            // A window that is already gone must not throw out of Dispose.
        }

        _window = null;
        if (writeLog)
        {
            _log?.Invoke("startup-animation: stopped");
        }
    }

    /// <summary>Asks the provider once, just before the logo travels.</summary>
    private void ResolveExitTarget()
    {
        _exitResolved = true;
        var provider = _trayTargetProvider;
        _trayTargetProvider = null;
        if (provider is null)
        {
            return;
        }

        try
        {
            var target = provider();
            var (offsetX, offsetY) = ExitOffset(_bounds, target, WorkArea());
            _exitX = offsetX;
            _exitY = offsetY;
            _log?.Invoke("startup-animation: exit-target source=" + ExitTargetSource(target));
        }
        catch (Exception error)
        {
            _log?.Invoke("startup-animation: exit-target-failed " + error.GetType().Name);
        }
    }

    private void RenderFrame(double t)
    {
        var plan = _plan;
        var window = _window;
        if (plan is null || window is null)
        {
            return;
        }

        var width = _bounds.Width;
        var height = _bounds.Height;
        var particles = StartupParticleSampler.Sample(plan.Seed, t, plan.ReduceMotion);

        // The travel is applied to the window, not to the picture inside it: a
        // 240x240 buffer cannot hold a logo that has moved a few hundred pixels
        // towards the tray, so drawing the offset would clip the logo away at
        // the very moment it is meant to be seen landing. Moving the layered
        // window costs one SetWindowPos per frame and keeps the logo whole.
        var state = StartupFrameComposer.StateAt(Math.Clamp(t, 0.0, 1.0), _exitX, _exitY);
        var pixels = StartupFrameComposer.Compose(
            _logoPng,
            particles,
            width,
            height,
            _accent,
            Math.Clamp(t, 0.0, 1.0));
        var moved = new PhysicalRect(
            _bounds.Left + (int)Math.Round(state.OffsetX, MidpointRounding.AwayFromZero),
            _bounds.Top + (int)Math.Round(state.OffsetY, MidpointRounding.AwayFromZero),
            width,
            height);
        window.Show(moved, pixels, width, height, opacity: 1.0);
    }

    // ------------------------------------------------------------------
    // Geometry and frame decisions (pure, used by the tests)
    // ------------------------------------------------------------------

    /// <summary>
    /// The square the animation occupies: centred on the primary monitor's
    /// work area, side = 22 % of its short side clamped to [240, 420] px.
    /// False when no monitor can be enumerated.
    /// </summary>
    internal static bool TryResolveBounds(out PhysicalRect bounds, out MonitorDescription monitor)
    {
        var monitors = Monitors.All();
        var primary = monitors.FirstOrDefault(m => m.IsPrimary);
        if (string.IsNullOrEmpty(primary.DeviceName) && monitors.Count > 0)
        {
            primary = monitors[0];
        }

        if (string.IsNullOrEmpty(primary.DeviceName))
        {
            bounds = default;
            monitor = default;
            return false;
        }

        var work = primary.WorkArea;
        var shortSide = Math.Min(work.Width, work.Height);
        var side = (int)Math.Round(shortSide * SideFraction, MidpointRounding.AwayFromZero);
        side = Math.Clamp(side, MinimumSidePx, MaximumSidePx);
        bounds = new PhysicalRect(
            work.Left + ((work.Width - side) / 2),
            work.Top + ((work.Height - side) / 2),
            side,
            side);
        monitor = primary;
        return true;
    }

    /// <summary>The primary monitor's work area, or the screen when unknown.</summary>
    internal static PhysicalRect WorkArea()
    {
        var monitors = Monitors.All();
        var primary = monitors.FirstOrDefault(m => m.IsPrimary);
        if (string.IsNullOrEmpty(primary.DeviceName) && monitors.Count > 0)
        {
            primary = monitors[0];
        }

        return string.IsNullOrEmpty(primary.DeviceName)
            ? new PhysicalRect(0, 0, 1920, 1080)
            : primary.WorkArea;
    }

    /// <summary>
    /// Where the logo ends up, as a pixel offset from the animation square's
    /// centre: the tray icon's centre when it is known, otherwise the work
    /// area's bottom-right corner inset by <see cref="CornerInset"/>.
    /// </summary>
    internal static (double OffsetX, double OffsetY) ExitOffset(
        PhysicalRect bounds,
        PhysicalRect? trayTarget,
        PhysicalRect workArea)
    {
        var centreX = bounds.Left + (bounds.Width / 2.0);
        var centreY = bounds.Top + (bounds.Height / 2.0);
        var target = trayTarget ?? new PhysicalRect(
            workArea.Left + workArea.Width - CornerInset,
            workArea.Top + workArea.Height - CornerInset,
            0,
            0);
        return (
            target.Left + (target.Width / 2.0) - centreX,
            target.Top + (target.Height / 2.0) - centreY);
    }

    /// <summary>"tray" when a real tray rectangle was used, else "corner".</summary>
    internal static string ExitTargetSource(PhysicalRect? trayTarget) =>
        trayTarget.HasValue ? "tray" : "corner";

    /// <summary>Null when the animation may play; otherwise the skip reason.</summary>
    internal static string? SkipReason(bool startupAnnouncement, bool isDiagnostic, string? disableEnvironment)
    {
        if (isDiagnostic)
        {
            return "diagnostic";
        }

        if (string.Equals(disableEnvironment, "1", StringComparison.Ordinal))
        {
            return "env:" + DisableEnvironmentVariable;
        }

        if (!startupAnnouncement)
        {
            return "startup-announcement-off";
        }

        return null;
    }

    /// <summary>The sample times the plan documents, in seconds.</summary>
    internal static IReadOnlyList<double> PlannedFrameTimes(StartupAnimationPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return plan.FrameTimesSeconds;
    }

    /// <summary>The embedded app icon the animation lands on (pack resource).</summary>
    internal static byte[] LoadLogoPng()
    {
        var uri = new Uri("pack://application:,,,/ClipSprite;component/Assets/icon-256.png");
        var resource = Application.GetResourceStream(uri);
        if (resource is null)
        {
            return [];
        }

        using var stream = resource.Stream;
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return memory.ToArray();
    }

    // ------------------------------------------------------------------
    // Rasteriser (kept for the tests; the run-time path goes through the
    // shared composer so diagnostics and the overlay draw the same pixels)
    // ------------------------------------------------------------------

    /// <summary>Draws the particles into a premultiplied BGRA buffer.</summary>
    internal static byte[] Rasterize(
        IReadOnlyList<StartupParticle> particles,
        int width,
        int height,
        uint accentArgb = StartupParticleRenderer.DefaultAccentArgb) =>
        StartupParticleRenderer.Render(particles, width, height, accentArgb);
}
