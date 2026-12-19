using ClipSprite.Core.Halo;
using ClipSprite.Platform.Windows.Overlay;

namespace ClipSprite.Shell.Feedback;

/// <summary>
/// One feedback placement: the overlay rectangle, the copied content's anchor,
/// and - in window mode - the window whose edges get the halo.
/// </summary>
/// <param name="Placed">True when the overlay has a usable rectangle.</param>
/// <param name="Bounds">Overlay window rectangle in physical pixels.</param>
/// <param name="ContentAnchor">
/// The located selection or cursor rectangle in physical pixels. The sprite is
/// centred on it and never moves because of the window halo.
/// </param>
/// <param name="Mode">Selection or window scope.</param>
/// <param name="Edges">Window-mode edges; ignored in selection mode.</param>
/// <param name="DepthPx">Window-mode band depth; ignored in selection mode.</param>
/// <param name="HaloWindowBounds">
/// The clipped foreground window rectangle in window mode, empty otherwise.
/// </param>
/// <param name="Source">
/// The placement path, or <see cref="ForegroundWindowProbe.DwmSource"/> /
/// <see cref="ForegroundWindowProbe.Win32Source"/> in window mode.
/// </param>
/// <param name="Reason">Stable rejection token when no window halo is drawn.</param>
/// <param name="ShowHalo">
/// False when the sprite still appears but the window is ineligible, or when
/// the halo setting is off.
/// </param>
public readonly record struct FeedbackPlacement(
    bool Placed,
    PhysicalRect Bounds,
    PhysicalRect ContentAnchor,
    HaloAnchorMode Mode,
    HaloEdgeMask Edges,
    int DepthPx,
    PhysicalRect HaloWindowBounds,
    string Source,
    string? Reason,
    bool ShowHalo)
{
    /// <summary>A placement that did not happen.</summary>
    public static FeedbackPlacement Unplaced(string source, string reason) =>
        new(false, default, default, HaloAnchorMode.Selection, HaloEdgeMask.All, 0, default, source, reason, false);

    /// <summary>A selection-scoped placement, matching the pre-window behaviour.</summary>
    public static FeedbackPlacement Selection(
        OverlayPlacementResult placement,
        PhysicalRect contentAnchor) =>
        new(
            placement.Placed,
            placement.Bounds,
            contentAnchor,
            HaloAnchorMode.Selection,
            HaloEdgeMask.All,
            0,
            default,
            placement.Source,
            placement.Reason,
            placement.Placed);

    /// <summary>A window-scoped placement with a drawable window halo.</summary>
    public static FeedbackPlacement Window(
        PhysicalRect bounds,
        PhysicalRect contentAnchor,
        PhysicalRect windowBounds,
        HaloEdgeMask edges,
        int depthPx,
        string source) =>
        new(
            true,
            bounds,
            contentAnchor,
            HaloAnchorMode.Window,
            edges,
            depthPx,
            windowBounds,
            source,
            null,
            true);

    /// <summary>A window-scoped placement that can only show the sprite.</summary>
    public static FeedbackPlacement WindowSpriteOnly(
        PhysicalRect bounds,
        PhysicalRect contentAnchor,
        string source,
        string reason) =>
        new(
            true,
            bounds,
            contentAnchor,
            HaloAnchorMode.Window,
            HaloEdgeMask.All,
            0,
            default,
            source,
            reason,
            false);

    /// <summary>
    /// A selection-scoped placement that can only show the sprite: no halo, but
    /// the sprite still anchors where the pointer is (task M2-4I-R1 B-7). The
    /// last ring of the placement chain when neither the UIA selection nor the
    /// pointer element can be trusted - a 48x48 cursor-square halo is exactly
    /// what this replaces.
    /// </summary>
    public static FeedbackPlacement SelectionSpriteOnly(
        PhysicalRect bounds,
        PhysicalRect contentAnchor,
        string source,
        string reason) =>
        new(
            true,
            bounds,
            contentAnchor,
            HaloAnchorMode.Selection,
            HaloEdgeMask.All,
            0,
            default,
            source,
            reason,
            false);
}
