using ClipSprite.Core.Halo;

namespace ClipSprite.Platform.Windows.Overlay;

/// <summary>
/// Decides whether a foreground window is a sensible thing to draw a window
/// halo around.
/// </summary>
/// <remarks>
/// The desktop, the taskbar and ClipSprite's own windows are not content the
/// user just copied from, so a halo there would be noise. The same goes for a
/// window that is minimised, invisible, or too small to have a meaningful edge.
/// </remarks>
public static class WindowBoundsPolicy
{
    /// <summary>Narrower than this and the halo is not drawn.</summary>
    public const int MinimumWidthPx = 120;

    /// <summary>Shorter than this and the halo is not drawn.</summary>
    public const int MinimumHeightPx = 80;

    /// <summary>Shell windows that own the desktop or the taskbar.</summary>
    public static readonly string[] RejectedClassNames = ["Progman", "WorkerW", "Shell_TrayWnd"];

    /// <summary>Why a window was rejected, as a stable token; null when eligible.</summary>
    public static string? RejectionReason(
        PixelRect bounds,
        bool isMinimized,
        bool isVisible,
        bool isSameProcess,
        string? className)
    {
        if (isMinimized)
        {
            return "minimized";
        }

        if (!isVisible)
        {
            return "invisible";
        }

        if (isSameProcess)
        {
            return "same-process";
        }

        if (!string.IsNullOrWhiteSpace(className)
            && RejectedClassNames.Contains(className, StringComparer.OrdinalIgnoreCase))
        {
            return "shell-class:" + className;
        }

        if (bounds.IsEmpty || bounds.Width < MinimumWidthPx || bounds.Height < MinimumHeightPx)
        {
            return "too-small";
        }

        return null;
    }

    /// <summary>True when a window may carry a window-scoped halo.</summary>
    public static bool IsEligible(
        PixelRect bounds,
        bool isMinimized,
        bool isVisible,
        bool isSameProcess,
        string? className) =>
        RejectionReason(bounds, isMinimized, isVisible, isSameProcess, className) is null;
}
