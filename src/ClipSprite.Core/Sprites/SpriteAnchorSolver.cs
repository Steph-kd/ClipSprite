namespace ClipSprite.Core.Sprites;

/// <summary>Where the sprite sits relative to the anchor it belongs to.</summary>
/// <remarks>
/// Task M2-4J F-8: the direction the user picked is the direction that is used,
/// always. The order below is only the order the settings page shows the four
/// buttons in; it is no longer a degradation order.
/// </remarks>
public enum SpriteDirection
{
    /// <summary>Below the anchor, horizontally centred.</summary>
    Down = 0,

    /// <summary>Above the anchor, horizontally centred.</summary>
    Up = 1,

    /// <summary>Left of the anchor, vertically centred.</summary>
    Left = 2,

    /// <summary>Right of the anchor, vertically centred.</summary>
    Right = 3,
}

/// <summary>The rectangle a sprite is anchored to, in physical screen pixels.</summary>
public readonly record struct SpriteAnchorRect(int Left, int Top, int Width, int Height)
{
    /// <summary>Right edge, exclusive.</summary>
    public int Right => Left + Width;

    /// <summary>Bottom edge, exclusive.</summary>
    public int Bottom => Top + Height;

    /// <summary>True when the rectangle has no area.</summary>
    public bool IsEmpty => Width <= 0 || Height <= 0;
}

/// <summary>A sprite's rectangle in physical screen pixels.</summary>
public readonly record struct SpriteBox(int Left, int Top, int Width, int Height)
{
    /// <summary>Right edge, exclusive.</summary>
    public int Right => Left + Width;

    /// <summary>Bottom edge, exclusive.</summary>
    public int Bottom => Top + Height;

    /// <summary>True when the rectangle has no area.</summary>
    public bool IsEmpty => Width <= 0 || Height <= 0;

    /// <summary>True when the two rectangles share at least one pixel; touching edges do not count.</summary>
    public bool Intersects(SpriteAnchorRect other) =>
        Left < other.Right && other.Left < Right && Top < other.Bottom && other.Top < Bottom;
}

/// <summary>A screen (or monitor work area) rectangle in physical pixels.</summary>
/// <remarks>
/// Separate from <see cref="SpriteBox"/> on purpose: a box and a screen mean
/// different things and mixing them up would be a silent unit error.
/// </remarks>
public readonly record struct ScreenRect(int Left, int Top, int Width, int Height)
{
    /// <summary>Right edge, exclusive.</summary>
    public int Right => Left + Width;

    /// <summary>Bottom edge, exclusive.</summary>
    public int Bottom => Top + Height;

    /// <summary>True when the rectangle has no area.</summary>
    public bool IsEmpty => Width <= 0 || Height <= 0;

    /// <summary>True when <paramref name="box"/> lies entirely inside this rectangle.</summary>
    public bool Contains(SpriteBox box) =>
        box.Left >= Left && box.Top >= Top && box.Right <= Right && box.Bottom <= Bottom;
}

/// <summary>What <see cref="SpriteAnchorSolver.Solve"/> decided.</summary>
/// <param name="Box">The sprite rectangle in physical screen pixels.</param>
/// <param name="UsedDirection">The direction actually used; always the preferred one (task M2-4J F-8).</param>
/// <param name="PreferredHonored">True only when nothing had to be compressed.</param>
/// <param name="Clamped">True when the wanted gap did not fit, so it was shortened; the direction still never changed.</param>
/// <param name="OverlapsAnchor">
/// Always false: a sprite that covers the text it celebrates is the defect this
/// type exists to prevent, so the solver would rather leave the sprite partly
/// off screen than let it overlap.
/// </param>
public readonly record struct SpriteAnchorResult(
    SpriteBox Box,
    SpriteDirection UsedDirection,
    bool PreferredHonored,
    bool Clamped,
    bool OverlapsAnchor)
{
    /// <summary>
    /// The gap the solver actually used, in pixels (task M2-4J F-8). It is the
    /// wanted gap unless the screen had less room on the preferred axis, in
    /// which case it is that room - never negative.
    /// </summary>
    public int EffectiveGapPx { get; init; }

    /// <summary>True when <see cref="EffectiveGapPx"/> is shorter than the wanted gap.</summary>
    public bool GapCompressed { get; init; }
}

/// <summary>
/// Places the sprite completely outside the anchor, in one of four directions.
/// </summary>
/// <remarks>
/// <para>
/// Pure arithmetic with no window, no clock and no settings: the demo this
/// product follows puts the sprite beside the selection with a fixed gap, and
/// the only interesting cases are the edges of the screen, which a test can
/// enumerate without a desktop.
/// </para>
/// <para>
/// The gap is measured from the anchor's edge to the sprite's nearest edge,
/// which is the distance the acceptance screenshot measures. Centring along the
/// perpendicular axis uses floor division so the result is the same on either
/// side of the origin; negative coordinates are supported throughout.
/// </para>
/// <para>
/// Task M2-4J F-8: the direction never changes. The preferred side is the only
/// side the solver tries; when the wanted gap does not fit it is shortened to
/// what the space between the anchor and the screen edge allows, down to zero
/// (flush). At zero the sprite is as close to the selection as the model has
/// a word for, and it still sits on the side the user picked - the Owner's
/// defect was a sprite that jumped to another edge when the gap grew.
/// </para>
/// </remarks>
public static class SpriteAnchorSolver
{
    /// <summary>The gap the product ships with, in physical pixels.</summary>
    public const int DefaultGapPx = 12;

    /// <summary>The widest gap the settings accept (task M2-4J F-10: 0-200 px).</summary>
    public const int MaxGapPx = 200;

    /// <summary>The four directions, in the order the settings page shows them.</summary>
    public static IReadOnlyList<SpriteDirection> Order { get; } =
        [SpriteDirection.Down, SpriteDirection.Up, SpriteDirection.Left, SpriteDirection.Right];

    /// <summary>
    /// Places <paramref name="spriteWidthPx"/> x <paramref name="spriteHeightPx"/>
    /// next to <paramref name="anchor"/>, in <paramref name="preferred"/> only.
    /// </summary>
    /// <param name="preferred">The direction to place in; it is never changed.</param>
    /// <param name="spriteWidthPx">Sprite width in physical pixels; at least 1 is used.</param>
    /// <param name="spriteHeightPx">Sprite height in physical pixels; at least 1 is used.</param>
    /// <param name="gapPx">Anchor edge to sprite edge, clamped to <c>[0, 200]</c> and shortened to whatever fits.</param>
    /// <param name="anchor">The selection (or cursor) rectangle in physical pixels.</param>
    /// <param name="workArea">The work area the result should stay inside.</param>
    /// <param name="visualInset">
    /// When true, the returned box is placed at <see cref="VisualGapPx"/> instead
    /// of the raw gap: the glyph's own blank margin is taken out of the distance,
    /// so a gap of 0 % is visually touching the selection (task M2-4H H-5). The
    /// fit test still uses the raw gap, so a sprite that fits keeps its direction.
    /// </param>
    public static SpriteAnchorResult Solve(
        SpriteDirection preferred,
        int spriteWidthPx,
        int spriteHeightPx,
        int gapPx,
        SpriteAnchorRect anchor,
        ScreenRect workArea,
        bool visualInset = false)
    {
        var spriteWidth = spriteWidthPx;
        var spriteHeight = spriteHeightPx;
        var screen = workArea;

        var width = Math.Max(1, spriteWidth);
        var height = Math.Max(1, spriteHeight);
        var gap = Math.Clamp(gapPx, 0, MaxGapPx);

        // Task M2-4J F-8: one side, one gap, shortened to fit - never another
        // side. The room is what the screen leaves between the anchor's edge
        // and its own on the preferred axis, minus the sprite's extent there.
        var room = screen.IsEmpty
            ? gap
            : Math.Max(0, AnchorToEdgeSpace(anchor, preferred, screen) - PrimaryExtent(width, height, preferred));
        var effectiveGap = Math.Min(gap, room);
        var compressed = effectiveGap < gap;

        var placeGap = visualInset ? VisualGapPx(effectiveGap, Math.Max(width, height)) : effectiveGap;
        var box = ClampIntoScreen(Place(anchor, width, height, placeGap, preferred), screen);

        return new SpriteAnchorResult(
            box,
            preferred,
            PreferredHonored: !compressed,
            Clamped: compressed,
            OverlapsAnchor: box.Intersects(anchor))
        {
            EffectiveGapPx = effectiveGap,
            GapCompressed = compressed,
        };
    }

    /// <summary>The sprite's own blank margin, as a fraction of its size.</summary>
    public const double VisualPaddingFraction = 0.09;

    /// <summary>How far the inset may pull the sprite over the anchor.</summary>
    public const double VisualOverlapLimitFraction = 0.12;

    /// <summary>
    /// The gap the sprite is actually drawn at once its own blank margin is
    /// discounted, floored so the sprite can never be pulled more than
    /// <c>12 %</c> of its size over the selection.
    /// </summary>
    /// <param name="gapPx">The gap the user asked for.</param>
    /// <param name="spriteSizePx">The sprite's side in physical pixels.</param>
    public static int VisualGapPx(int gapPx, int spriteSizePx)
    {
        var size = Math.Max(1, Math.Abs(spriteSizePx));
        var padding = (int)Math.Round(size * VisualPaddingFraction, MidpointRounding.AwayFromZero);
        var floor = -(int)Math.Round(size * VisualOverlapLimitFraction, MidpointRounding.AwayFromZero);

        return Math.Max(floor, gapPx - padding);
    }

    /// <summary>
    /// The unconstrained box for one direction: centred on the perpendicular
    /// axis and offset by the gap on the primary one.
    /// </summary>
    public static SpriteBox Place(
        SpriteAnchorRect anchor,
        int spriteWidth,
        int spriteHeight,
        int gapPx,
        SpriteDirection direction) => direction switch
    {
        SpriteDirection.Up => new SpriteBox(
            anchor.Left + CentreOffset(anchor.Width, spriteWidth),
            anchor.Top - gapPx - spriteHeight,
            spriteWidth,
            spriteHeight),
        SpriteDirection.Left => new SpriteBox(
            anchor.Left - gapPx - spriteWidth,
            anchor.Top + CentreOffset(anchor.Height, spriteHeight),
            spriteWidth,
            spriteHeight),
        SpriteDirection.Right => new SpriteBox(
            anchor.Right + gapPx,
            anchor.Top + CentreOffset(anchor.Height, spriteHeight),
            spriteWidth,
            spriteHeight),
        _ => new SpriteBox(
            anchor.Left + CentreOffset(anchor.Width, spriteWidth),
            anchor.Bottom + gapPx,
            spriteWidth,
            spriteHeight),
    };

    /// <summary>
    /// Offset that centres <paramref name="target"/> inside
    /// <paramref name="length"/>, floored so it is sign-independent.
    /// </summary>
    private static int CentreOffset(int length, int target) =>
        (int)Math.Floor((length - target) / 2.0);

    /// <summary>The sprite's extent along the direction's primary axis.</summary>
    private static int PrimaryExtent(int spriteWidth, int spriteHeight, SpriteDirection direction) =>
        direction is SpriteDirection.Up or SpriteDirection.Down ? spriteHeight : spriteWidth;

    /// <summary>
    /// Keeps the box inside <paramref name="screen"/>, so a selection near an
    /// edge does not push the sprite off the other side. When the sprite has
    /// nowhere to go - a box bigger than the screen, or no room at zero gap -
    /// the clamp wins over "never overlap": the sprite stays on the side the
    /// user picked (task M2-4J F-8), and the caller learns it happened through
    /// <see cref="SpriteAnchorResult.OverlapsAnchor"/>.
    /// </summary>
    private static SpriteBox ClampIntoScreen(SpriteBox box, ScreenRect screen)
    {
        if (screen.IsEmpty)
        {
            return box;
        }

        return box with
        {
            Left = Math.Clamp(box.Left, screen.Left, Math.Max(screen.Left, screen.Right - box.Width)),
            Top = Math.Clamp(box.Top, screen.Top, Math.Max(screen.Top, screen.Bottom - box.Height)),
        };
    }

    /// <summary>
    /// The distance between the anchor's primary-axis edge and the screen edge
    /// the direction pushes towards: the room the gap can occupy at all.
    /// </summary>
    private static int AnchorToEdgeSpace(SpriteAnchorRect anchor, SpriteDirection direction, ScreenRect screen) =>
        direction switch
        {
            SpriteDirection.Up => anchor.Top - screen.Top,
            SpriteDirection.Left => anchor.Left - screen.Left,
            SpriteDirection.Right => screen.Right - anchor.Right,
            _ => screen.Bottom - anchor.Bottom,
        };
}

/// <summary>
/// The four direction tokens, as the settings file and the settings page spell
/// them. Kept next to the solver so the enum and its strings cannot drift.
/// </summary>
public static class SpriteDirectionText
{
    /// <summary>The tokens the settings accept, in the order the buttons show them.</summary>
    public static readonly IReadOnlyList<string> Tokens =
        ["down", "up", "left", "right"];

    /// <summary>The token for a direction.</summary>
    public static string Format(SpriteDirection direction) =>
        direction switch
        {
            SpriteDirection.Up => "up",
            SpriteDirection.Left => "left",
            SpriteDirection.Right => "right",
            _ => "down",
        };

    /// <summary>
    /// The direction for a token, or <see cref="SpriteDirection.Down"/> for
    /// anything unrecognised - the same "the default is the safest" rule the
    /// rest of the settings use.
    /// </summary>
    public static SpriteDirection Parse(string? text) =>
        text?.Trim().ToLowerInvariant() switch
        {
            "up" => SpriteDirection.Up,
            "left" => SpriteDirection.Left,
            "right" => SpriteDirection.Right,
            _ => SpriteDirection.Down,
        };
}
