using ClipSprite.Platform.Windows.Overlay;

namespace ClipSprite.Shell.Feedback;

/// <summary>
/// The feedback overlay must never cover the taskbar row or spill off the
/// monitor that owns the copied window (task M2-4F S1).
/// </summary>
/// <remarks>
/// <para>
/// Pure policy: no Win32 calls, no clock, no settings. The caller supplies the
/// requested (padded) overlay rectangle and the monitor's work area (the
/// monitor minus the taskbar) and gets back a rectangle that is guaranteed to
/// lie inside the work area, or an <see cref="IsClampedAway"/> verdict telling
/// it to draw no window halo and show the sprite only.
/// </para>
/// <para>
/// The primary failure this prevents is a maximized window on a 1920x1080
/// screen: the frame is <c>(-8,-8,1928,1040)</c>, the halo pad is 82 px, so the
/// requested overlay is roughly <c>(-90,-90,2108,1212)</c> - larger than the
/// screen and below the work area's bottom. A topmost layered window that large
/// is the suspected trigger of the "taskbar disappears after copy" report.
/// </para>
/// </remarks>
public static class FeedbackWindowBoundsPolicy
{
    /// <summary>
    /// Minimum fraction of the requested area that must survive the clamp for
    /// the window halo to be worth drawing. Below this we show the sprite only
    /// (<c>overlay-clamped-away</c>).
    /// </summary>
    public const double MinimumSurvivingAreaFraction = 0.25;

    /// <summary>The stable log token emitted when the halo is dropped.</summary>
    public const string ClampedAwayReason = "overlay-clamped-away";

    /// <summary>
    /// Clamps <paramref name="requested"/> into <paramref name="workArea"/>.
    /// </summary>
    /// <returns>
    /// The intersection, guaranteed to satisfy <c>Bottom &lt;= workArea.Bottom</c>
    /// and to lie within the work area on all four sides. If the work area is
    /// empty, the intersection is empty, or less than
    /// <see cref="MinimumSurvivingAreaFraction"/> of the requested area
    /// survives, the result carries <see cref="WindowBoundsClampResult.IsClampedAway"/>
    /// and its <see cref="WindowBoundsClampResult.Bounds"/> is empty - the caller
    /// then draws the sprite only.
    /// </returns>
    public static WindowBoundsClampResult Clamp(PhysicalRect requested, PhysicalRect workArea)
    {
        if (requested.IsEmpty || workArea.IsEmpty)
        {
            return new WindowBoundsClampResult(default, true);
        }

        var left = Math.Max(requested.Left, workArea.Left);
        var top = Math.Max(requested.Top, workArea.Top);
        var right = Math.Min(requested.Right, workArea.Right);
        var bottom = Math.Min(requested.Bottom, workArea.Bottom);

        if (right <= left || bottom <= top)
        {
            return new WindowBoundsClampResult(default, true);
        }

        var clamped = new PhysicalRect(left, top, right - left, bottom - top);

        // Guarantee, not best-effort: never reach the taskbar row.
        if (clamped.Bottom > workArea.Bottom)
        {
            clamped = new PhysicalRect(
                clamped.Left,
                clamped.Top,
                clamped.Width,
                workArea.Bottom - clamped.Top);
        }

        var minimumArea = requested.Area * MinimumSurvivingAreaFraction;
        if (clamped.Area < minimumArea)
        {
            return new WindowBoundsClampResult(default, true);
        }

        return new WindowBoundsClampResult(clamped, false);
    }

    /// <summary>True when <paramref name="rect"/> lies wholly inside <paramref name="area"/>.</summary>
    public static bool IsWithin(PhysicalRect rect, PhysicalRect area)
        => !rect.IsEmpty
           && rect.Left >= area.Left
           && rect.Top >= area.Top
           && rect.Right <= area.Right
           && rect.Bottom <= area.Bottom;

    /// <summary>True when the two rectangles share at least one pixel.</summary>
    public static bool Intersects(PhysicalRect a, PhysicalRect b)
        => !a.IsEmpty
           && !b.IsEmpty
           && a.Left < b.Right
           && b.Left < a.Right
           && a.Top < b.Bottom
           && b.Top < a.Bottom;
}

/// <summary>Outcome of <see cref="FeedbackWindowBoundsPolicy.Clamp"/>.</summary>
/// <param name="Bounds">Clamped rectangle; empty when clamped away.</param>
/// <param name="IsClampedAway">True when the halo must be dropped (sprite only).</param>
public readonly record struct WindowBoundsClampResult(PhysicalRect Bounds, bool IsClampedAway);
